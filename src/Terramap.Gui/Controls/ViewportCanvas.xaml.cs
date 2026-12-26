using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SkiaSharp;
using Terramap.Core.Catalogs;
using Terramap.Core.Input;
using Terramap.Core.Model;
using Terramap.Rendering;
using Terramap.Rendering.Textures;

namespace Terramap.Gui.Controls;

/// <summary>
/// WPF host for the continuous GUI viewport. The UI thread owns only the
/// camera, mouse input and the latest immutable frame. A single background
/// worker renders the newest request and stale requests are dropped.
/// </summary>
public partial class ViewportCanvas : UserControl
{
    private readonly DispatcherTimer _resizeTimer;
    private readonly DispatcherTimer _renderTimer;
    private readonly DispatcherTimer _zoomSettleTimer;
    private readonly Channel<RenderRequest> _renderRequests;
    private readonly Task _renderLoop;

    private WorldDocument? _document;
    private TileColorTable? _colors;
    private TerraMapColorResolver _terraMap = null!;
    private TerrariaTextureSet? _textures;
    private IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>>? _sparseHighlightPositions;
    private SKImage? _frame;
    private ViewportFrameInfo? _lastInfo;
    private double _zoom = 1.0;
    private double _centerTileX;
    private double _centerTileY;
    private double _fitZoom = 1.0;
    private bool _fitMode;
    private bool _dragging;
    private readonly ClickGestureTracker _clickGesture = new();
    private Point _lastDragPoint;
    private double _dragRemainderX;
    private double _dragRemainderY;
    private bool _loaded;
    private long _sessionId;
    private long _requestSerial;
    private long _latestRequestSerial;
    private long _appliedRequestSerial = -1;
    private CancellationTokenSource? _renderCancellation;
    private TaskCompletionSource<bool>? _pendingFrame;
    private ViewportHoverInfo? _lastHover;
    private HashSet<int>? _highlightedTileIds;
    private long _lastPresentTimestamp;
    private bool _renderQueued;
    private bool _zoomPreviewActive;

    public ViewportCanvas()
    {
        InitializeComponent();
        _resizeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(70),
        };
        _resizeTimer.Tick += OnResizeTimerTick;
        _renderTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(10),
        };
        _renderTimer.Tick += OnRenderTimerTick;
        _zoomSettleTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _zoomSettleTimer.Tick += OnZoomSettleTimerTick;

        _renderRequests = Channel.CreateUnbounded<RenderRequest>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = true,
            AllowSynchronousContinuations = false,
        });
        _renderLoop = Task.Run(RenderLoopAsync);
        MouseLeave += OnHoverMouseLeave;
        Cursor = Cursors.Hand;
    }

    public event EventHandler<ViewportFrameInfo>? FrameRendered;
    public event EventHandler<ViewportInteractionSample>? FramePresented;
    public event EventHandler<Exception>? RenderFailed;
    public event EventHandler<ViewportHoverInfo?>? HoverChanged;
    public event EventHandler<ViewportHoverInfo?>? HoverClicked;
    public event EventHandler? SpawnPointUnavailable;

    public ViewportFrameInfo? LastFrameInfo => _lastInfo;
    public bool HasWorld => _document is not null;
    public double Zoom => _zoom;
    public double FitZoom => _fitZoom;

    private double MaximumZoom => Math.Max(ContinuousViewportRenderer.MaximumZoom, _fitZoom);

    /// <summary>Opens a new session, resets the camera to the world centre and schedules its first frame.</summary>
    public void Open(
        WorldDocument document,
        TileColorTable colors,
        TerraMapColorResolver terraMap,
        double initialZoom = 1.0,
        TerrariaTextureSet? textures = null)
    {
        ReleaseSession();
        _document = document;
        _colors = colors;
        _terraMap = terraMap ?? throw new ArgumentNullException(nameof(terraMap));
        _textures = textures;
        _highlightedTileIds = null;
        _sparseHighlightPositions = null;
        _centerTileX = document.Tiles.Width / 2.0;
        _centerTileY = document.Tiles.Height / 2.0;
        _sessionId++;
        _zoom = initialZoom;
        _fitMode = false;
        UpdateFitZoom();
        _zoom = Math.Clamp(_zoom, _fitZoom, MaximumZoom);

        if (_loaded && ActualWidth > 1 && ActualHeight > 1)
            ScheduleRender();
    }

    /// <summary>Re-applies the fit camera and schedules a frame after the surface has a usable size.</summary>
    public void FitToWindow()
    {
        if (_document is null || !_loaded || ActualWidth <= 1 || ActualHeight <= 1) return;
        UpdateFitZoom();
        _zoom = _fitZoom;
        _centerTileX = _document.Tiles.Width / 2.0;
        _centerTileY = _document.Tiles.Height / 2.0;
        _fitMode = true;
        ScheduleRender();
    }

    /// <summary>Called after the map page becomes visible again. Refreshes the frame if something changed.</summary>
    public void RefreshForVisibility()
    {
        if (_document is null || !_loaded || ActualWidth <= 1 || ActualHeight <= 1) return;
        UpdateFitZoom();
        if (_fitMode)
        {
            _zoom = _fitZoom;
            _centerTileX = _document.Tiles.Width / 2.0;
            _centerTileY = _document.Tiles.Height / 2.0;
        }
        else
        {
            _zoom = Math.Clamp(_zoom, _fitZoom, MaximumZoom);
        }

        GetRenderDimensions(out int width, out int height, out _);
        bool geometryChanged = _lastInfo is null || _lastInfo.WidthPx != width || _lastInfo.HeightPx != height;
        if (geometryChanged || _appliedRequestSerial != _latestRequestSerial)
            ScheduleRender();
    }

    /// <summary>Sets a zoom preset. Without an anchor, the viewport centre stays fixed.</summary>
    public void SetZoom(double zoom)
    {
        SetZoom(zoom, anchorDip: null);
    }

    private void SetZoom(double zoom, Point? anchorDip)
    {
        if (_document is null || !_loaded || ActualWidth <= 1 || ActualHeight <= 1) return;
        if (!double.IsFinite(zoom)) return;
        zoom = Math.Clamp(zoom, _fitZoom, MaximumZoom);
        if (Math.Abs(zoom - _zoom) < 1e-12) return;

        GetRenderDimensions(out int width, out int height, out DpiScale dpi);
        double screenX, screenY;
        if (anchorDip is Point anchor)
        {
            screenX = anchor.X * dpi.DpiScaleX;
            screenY = anchor.Y * dpi.DpiScaleY;
        }
        else
        {
            screenX = width / 2.0;
            screenY = height / 2.0;
        }

        (_centerTileX, _centerTileY) = ContinuousViewportRenderer.ZoomAboutScreenPoint(
            _centerTileX, _centerTileY, _zoom, zoom, width, height, screenX, screenY);
        _zoom = zoom;
        _fitMode = false;
        ScheduleRender();
    }

    /// <summary>Zooms by a multiplicative factor; the supplied DIP position is the screen anchor.</summary>
    public void ZoomBy(double factor, Point? anchorDip)
    {
        if (!double.IsFinite(factor) || factor <= 0) return;
        SetZoom(_zoom * factor, anchorDip);
    }

    public void Recenter()
    {
        if (_document is null) return;
        _centerTileX = _document.Tiles.Width / 2.0;
        _centerTileY = _document.Tiles.Height / 2.0;
        _fitMode = false;
        ScheduleRender();
    }

    /// <summary>Centres the world's saved spawn tile at exactly 1x zoom.</summary>
    public bool GoToSpawn()
    {
        if (_document is not { } document || !document.Header.HasValidSpawnPoint) return false;
        CenterOnTile(document.Header.SpawnX, document.Header.SpawnY);
        SetZoom(1.0);
        return true;
    }

    /// <summary>Centres a searched tile and ensures it is at least 1x.</summary>
    public void CenterOnTile(int tileX, int tileY)
    {
        if (_document is null) return;
        UpdateFitZoom();
        _centerTileX = tileX + 0.5;
        _centerTileY = tileY + 0.5;
        _zoom = Math.Clamp(Math.Max(_zoom, 1.0), _fitZoom, MaximumZoom);
        _fitMode = false;
        ScheduleRender();
    }

    /// <summary>Centres a tile for minimap navigation without changing the current zoom.</summary>
    public void CenterOnTilePreservingZoom(int tileX, int tileY)
    {
        if (_document is null) return;
        UpdateFitZoom();
        _centerTileX = tileX + 0.5;
        _centerTileY = tileY + 0.5;
        _zoom = Math.Clamp(_zoom, _fitZoom, MaximumZoom);
        _fitMode = false;
        ScheduleRender();
    }

    /// <summary>Maps a DIP point in this viewport to the currently displayed tile.</summary>
    public bool TryGetTileAtDipPoint(Point point, out int tileX, out int tileY)
    {
        tileX = -1;
        tileY = -1;
        if (_document is null || _lastInfo is null ||
            _lastInfo.WidthPx <= 0 || _lastInfo.HeightPx <= 0)
            return false;
        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        int pixelX = (int)Math.Floor(point.X * dpi.DpiScaleX);
        int pixelY = (int)Math.Floor(point.Y * dpi.DpiScaleY);
        if (pixelX < 0 || pixelY < 0 ||
            pixelX >= _lastInfo.WidthPx || pixelY >= _lastInfo.HeightPx)
            return false;
        (int pickedX, int pickedY, _, _) = ContinuousViewportRenderer.PickTileAtPixel(
            _lastInfo.CenterTileX, _lastInfo.CenterTileY, _lastInfo.Zoom,
            _lastInfo.WidthPx, _lastInfo.HeightPx, pixelX, pixelY);
        if ((uint)pickedX >= (uint)_document.Tiles.Width || (uint)pickedY >= (uint)_document.Tiles.Height)
            return false;
        tileX = pickedX;
        tileY = pickedY;
        return true;
    }

    /// <summary>Replaces the foreground-tile selection used for map highlighting.</summary>
    public void SetHighlightedTileIds(
        IEnumerable<int>? tileIds,
        IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>>? sparsePositions = null)
    {
        int[] selected = tileIds?.Distinct().OrderBy(id => id).ToArray() ?? [];
        if (selected.Length == 0)
        {
            if (_highlightedTileIds is null && _sparseHighlightPositions is null) return;
            _highlightedTileIds = null;
            _sparseHighlightPositions = null;
        }
        else
        {
            var next = new HashSet<int>(selected);
            IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>>? nextSparse =
                sparsePositions is { Count: > 0 } ? sparsePositions : null;
            if (_highlightedTileIds is not null && _highlightedTileIds.SetEquals(next))
            {
                _sparseHighlightPositions = nextSparse;
                return;
            }
            _highlightedTileIds = next;
            _sparseHighlightPositions = nextSparse;
        }
        ScheduleRender();
    }

    /// <summary>Swaps the local texture set without changing the camera or selection.</summary>
    public void SetTextures(TerrariaTextureSet? textures)
    {
        _textures = textures;
        ScheduleRender();
    }

    public void SaveCurrentFrame(string path)
    {
        if (_frame is null) throw new InvalidOperationException("There is no rendered viewport frame to save.");

        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        string temporaryPath = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using SKData data = _frame.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidOperationException("SkiaSharp did not produce PNG data.");
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                data.SaveTo(stream);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    /// <summary>Returns a detached copy of the latest composited viewport frame.</summary>
    public SKBitmap? SnapshotCurrentFrame() => _frame is null ? null : SKBitmap.FromImage(_frame);

    /// <summary>
    /// Waits until the newest requested frame has been displayed. Smoke tests
    /// use this instead of assuming that the worker has already completed.
    /// </summary>
    public Task WaitForCurrentFrameAsync()
    {
        if (_document is null) return Task.CompletedTask;
        if (!_renderQueued && _lastInfo is not null && _appliedRequestSerial == _latestRequestSerial)
            return Task.CompletedTask;

        _pendingFrame ??= new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ScheduleRender();
        return _pendingFrame.Task;
    }

    /// <summary>Cancels pending work and releases the Skia frame when a window closes or a new world opens.</summary>
    public void ReleaseSession()
    {
        _resizeTimer.Stop();
        _renderTimer.Stop();
        _zoomSettleTimer.Stop();
        _renderQueued = false;
        _zoomPreviewActive = false;
        _dragging = false;
        _clickGesture.Cancel();
        _renderCancellation?.Cancel();
        _renderCancellation = null;
        _sessionId++;
        _latestRequestSerial = 0;
        _appliedRequestSerial = -1;
        _pendingFrame?.TrySetCanceled();
        _pendingFrame = null;

        FrameImage.Source = null;
        _frame?.Dispose();
        _frame = null;
        _document = null;
        _colors = null;
        _lastInfo = null;
        _zoom = 1.0;
        _centerTileX = 0;
        _centerTileY = 0;
        _fitZoom = 1.0;
        _fitMode = false;
        _lastHover = null;
        _highlightedTileIds = null;
        _sparseHighlightPositions = null;
        _lastPresentTimestamp = 0;
        HoverChanged?.Invoke(this, null);
        Cursor = Cursors.Hand;
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        if (_document is not null)
        {
            UpdateFitZoom();
            if (ActualWidth > 1 && ActualHeight > 1)
            {
                if (_fitMode) FitToWindow();
                else
                {
                    _zoom = Math.Clamp(_zoom, _fitZoom, MaximumZoom);
                    ScheduleRender();
                }
            }
        }
        else if (IsVisible && ActualWidth > 1 && ActualHeight > 1)
        {
            ScheduleRender();
        }
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_document is null || !_loaded) return;
        if (ActualWidth <= 1 || ActualHeight <= 1) return;
        _resizeTimer.Stop();
        _resizeTimer.Start();
    }

    private void OnResizeTimerTick(object? sender, EventArgs e)
    {
        _resizeTimer.Stop();
        if (_document is null || !_loaded || !IsVisible || ActualWidth <= 1 || ActualHeight <= 1) return;

        UpdateFitZoom();
        if (_fitMode)
        {
            _zoom = _fitZoom;
            _centerTileX = _document.Tiles.Width / 2.0;
            _centerTileY = _document.Tiles.Height / 2.0;
        }
        else
        {
            _zoom = Math.Clamp(_zoom, _fitZoom, MaximumZoom);
        }

        ScheduleRender();
    }

    private void UpdateFitZoom()
    {
        if (_document is null) return;
        GetRenderDimensions(out int width, out int height, out _);
        _fitZoom = ContinuousViewportRenderer.ComputeFitZoom(_document.Tiles.Width, _document.Tiles.Height, width, height);
    }

    private void GetRenderDimensions(out int width, out int height, out DpiScale dpi)
    {
        dpi = VisualTreeHelper.GetDpi(this);
        width = Math.Max(1, (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX));
        height = Math.Max(1, (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY));
    }

    private void ScheduleRender()
    {
        if (_document is null || _colors is null || !_loaded || ActualWidth <= 1 || ActualHeight <= 1) return;
        _renderQueued = true;
        if (_renderTimer.IsEnabled) return;
        _renderTimer.Start();
    }

    private void OnRenderTimerTick(object? sender, EventArgs e)
    {
        _renderTimer.Stop();
        if (!_renderQueued) return;
        _renderQueued = false;
        ScheduleRenderNow();
    }

    private void OnZoomSettleTimerTick(object? sender, EventArgs e)
    {
        _zoomSettleTimer.Stop();
        if (!_zoomPreviewActive) return;
        _zoomPreviewActive = false;
        ScheduleRender();
    }

    private void ScheduleRenderNow()
    {
        if (_document is null || _colors is null || !_loaded || ActualWidth <= 1 || ActualHeight <= 1) return;
        GetRenderDimensions(out int width, out int height, out DpiScale dpi);

        _renderCancellation?.Cancel();
        _renderCancellation = new CancellationTokenSource();
        long requestId = ++_requestSerial;
        _latestRequestSerial = requestId;
        var request = new RenderRequest(
            requestId,
            _sessionId,
            Stopwatch.GetTimestamp(),
            _document,
            _colors,
            _terraMap,
            _textures,
            _centerTileX,
            _centerTileY,
            _zoom,
            width,
            height,
            dpi.DpiScaleX,
            dpi.DpiScaleY,
            _fitZoom,
            MaximumZoom,
            _fitMode,
            _highlightedTileIds,
            _sparseHighlightPositions,
            (_dragging || _zoomPreviewActive) && _zoom >= 1.0 ? 50 : 100,
            _renderCancellation.Token);
        _renderRequests.Writer.TryWrite(request);
    }

    private async Task RenderLoopAsync()
    {
        try
        {
            while (await _renderRequests.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                RenderRequest? latest = null;
                while (_renderRequests.Reader.TryRead(out RenderRequest? candidate))
                    latest = candidate;
                if (latest is null || latest.CancellationToken.IsCancellationRequested) continue;

                CompletedRender completed;
                try
                {
                    double queueMilliseconds = ElapsedMs(latest.ScheduledTimestamp);
                    completed = RenderOne(latest, queueMilliseconds);
                }
                catch (OperationCanceledException)
                {
                    continue;
                }
                catch (Exception exception)
                {
                    await Dispatcher.InvokeAsync(() => HandleRenderFailure(latest, exception));
                    continue;
                }

                await Dispatcher.InvokeAsync(() => ApplyCompletedRender(latest, completed));
            }
        }
        catch (ChannelClosedException)
        {
        }
    }

    private CompletedRender RenderOne(RenderRequest request, double queueMilliseconds)
    {
        var renderer = new ContinuousViewportRenderer(
            request.Colors, request.Document.Tiles, request.TerraMap, request.Textures);
        double outputScale = Math.Clamp(request.RenderScalePercent, 50, 100) / 100.0;
        int renderWidth = Math.Max(1, (int)Math.Round(request.WidthPx * outputScale));
        int renderHeight = Math.Max(1, (int)Math.Round(request.HeightPx * outputScale));
        double renderZoom = request.Zoom * renderWidth / request.WidthPx;
        long start = Stopwatch.GetTimestamp();
        ContinuousViewportFrame frame = renderer.Render(
            request.CenterTileX,
            request.CenterTileY,
            renderZoom,
            renderWidth,
            renderHeight,
            request.CancellationToken,
            request.HighlightedTileIds,
            request.SparseHighlightPositions);
        double elapsedMs = ElapsedMs(start);

        try
        {
            long bitmapStart = Stopwatch.GetTimestamp();
            BitmapSource bitmap = ToBitmapSource(frame.Image, renderWidth, renderHeight, request.DpiX, request.DpiY);
            double bitmapMilliseconds = ElapsedMs(bitmapStart);
            ContinuousViewportStats stats = frame.Stats;
            int columns = stats.VisibleTileCount == 0 ? 0 : stats.VisibleTileMaxX - stats.VisibleTileMinX + 1;
            int rows = stats.VisibleTileCount == 0 ? 0 : stats.VisibleTileMaxY - stats.VisibleTileMinY + 1;
            var info = new ViewportFrameInfo(
                request.WidthPx,
                request.HeightPx,
                stats.CenterTileX,
                stats.CenterTileY,
                request.Zoom,
                request.Zoom * ContinuousViewportRenderer.BaseTilePixels,
                request.FitZoom,
                request.MaximumZoom,
                stats.VisibleTileMinX,
                stats.VisibleTileMinY,
                stats.VisibleTileMaxX,
                stats.VisibleTileMaxY,
                columns,
                rows,
                stats.VisibleTileCount,
                stats.TilesSampled,
                stats.ChunkVisits,
                elapsedMs,
                request.IsFitZoom,
                stats.TextureRenderingEnabled,
                stats.TexturedTileCells,
                stats.TexturedWallCells,
                stats.TextureFallbackCells);
            return new CompletedRender(
                request.RequestId, frame.Image, bitmap, info,
                queueMilliseconds, elapsedMs, bitmapMilliseconds);
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    private void ApplyCompletedRender(RenderRequest request, CompletedRender completed)
    {
        if (_document is null || request.SessionId != _sessionId ||
            request.RequestId <= _appliedRequestSerial)
        {
            completed.Image.Dispose();
            return;
        }

        bool isLatest = request.RequestId == _latestRequestSerial;
        long applyStart = Stopwatch.GetTimestamp();
        SKImage? oldFrame = _frame;
        _frame = completed.Image;
        FrameImage.Source = completed.Bitmap;
        oldFrame?.Dispose();
        _lastInfo = completed.Info;
        _appliedRequestSerial = request.RequestId;

        FrameRendered?.Invoke(this, _lastInfo);
        if (IsMouseOver && !_dragging)
            UpdateHoverFromPoint(Mouse.GetPosition(this));
        if (isLatest)
        {
            TaskCompletionSource<bool>? pending = _pendingFrame;
            _pendingFrame = null;
            pending?.TrySetResult(true);
        }
        double applyMilliseconds = ElapsedMs(applyStart);
        double interval = _lastPresentTimestamp == 0
            ? double.NaN
            : ElapsedMs(_lastPresentTimestamp);
        _lastPresentTimestamp = applyStart;
        FramePresented?.Invoke(this, new ViewportInteractionSample(
            request.RequestId,
            completed.QueueMilliseconds,
            completed.RenderMilliseconds,
            completed.BitmapMilliseconds,
            applyMilliseconds,
            ElapsedMs(request.ScheduledTimestamp),
            interval,
            request.Zoom,
            request.WidthPx,
            request.HeightPx,
            request.RenderScalePercent));
    }

    private void HandleRenderFailure(RenderRequest request, Exception exception)
    {
        if (request.RequestId != _latestRequestSerial) return;
        TaskCompletionSource<bool>? pending = _pendingFrame;
        _pendingFrame = null;
        pending?.TrySetException(exception);
        Debug.WriteLine(exception);
        RenderFailed?.Invoke(this, exception);
    }

    private void PanByPixels(double deltaPixelsX, double deltaPixelsY)
    {
        if (_document is null || !_loaded) return;
        double scale = ContinuousViewportRenderer.BaseTilePixels * _zoom;
        _centerTileX += deltaPixelsX / scale;
        _centerTileY += deltaPixelsY / scale;
        _fitMode = false;
        ScheduleRender();
    }

#if SMOKE_TESTS
    /// <summary>Developer test hook that follows the same path as a mouse-move pan.</summary>
    public void PanByPixelsForSmoke(double deltaPixelsX, double deltaPixelsY) =>
        PanByPixels(deltaPixelsX, deltaPixelsY);

    public void BeginDragInteractionForSmoke()
    {
        _clickGesture.Cancel();
        _dragging = true;
    }

    public void EndDragInteractionForSmoke()
    {
        _clickGesture.Cancel();
        _dragging = false;
        ScheduleRender();
    }
#endif

    private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_document is null) return;
        Focus();
        Point point = e.GetPosition(this);
        _clickGesture.Press(point.X, point.Y);
        _dragging = false;
        _lastDragPoint = point;
        _dragRemainderX = 0;
        _dragRemainderY = 0;
        CaptureMouse();
        Cursor = Cursors.Hand;
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_document is null) return;
        Point point = e.GetPosition(this);
        if (_clickGesture.IsPressed)
        {
            _clickGesture.Move(point.X, point.Y);
            if (_clickGesture.IsDragging)
            {
                if (!_dragging)
                {
                    _dragging = true;
                    Cursor = Cursors.SizeAll;
                    _lastHover = null;
                    HoverChanged?.Invoke(this, null);
                }

                Vector delta = point - _lastDragPoint;
                _lastDragPoint = point;

                DpiScale dpi = VisualTreeHelper.GetDpi(this);
                _dragRemainderX += -delta.X * dpi.DpiScaleX;
                _dragRemainderY += -delta.Y * dpi.DpiScaleY;
                int dx = (int)_dragRemainderX;
                int dy = (int)_dragRemainderY;
                _dragRemainderX -= dx;
                _dragRemainderY -= dy;
                if (dx != 0 || dy != 0) PanByPixels(dx, dy);
            }
            else
            {
                _lastDragPoint = point;
            }
        }

        if (!_dragging)
            UpdateHoverFromPoint(point);
    }

    private void OnHoverMouseLeave(object sender, MouseEventArgs e)
    {
        if (_lastHover is null) return;
        _lastHover = null;
        HoverChanged?.Invoke(this, null);
    }

    private void UpdateHoverFromPoint(Point point)
    {
        if (_document is null || _lastInfo is null) return;

        DpiScale dpi = VisualTreeHelper.GetDpi(this);
        int pixelX = (int)Math.Floor(point.X * dpi.DpiScaleX);
        int pixelY = (int)Math.Floor(point.Y * dpi.DpiScaleY);
        if (pixelX < 0 || pixelY < 0 ||
            pixelX >= _lastInfo.WidthPx || pixelY >= _lastInfo.HeightPx)
        {
            if (_lastHover is not null)
            {
                _lastHover = null;
                HoverChanged?.Invoke(this, null);
            }
            return;
        }

        (int tileX, int tileY, double fractionX, double fractionY) =
            ContinuousViewportRenderer.PickTileAtPixel(
                _lastInfo.CenterTileX, _lastInfo.CenterTileY, _lastInfo.Zoom,
                _lastInfo.WidthPx, _lastInfo.HeightPx, pixelX, pixelY);
        if ((uint)tileX >= (uint)_document.Tiles.Width || (uint)tileY >= (uint)_document.Tiles.Height)
        {
            if (_lastHover is not null)
            {
                _lastHover = null;
                HoverChanged?.Invoke(this, null);
            }
            return;
        }

        var next = new ViewportHoverInfo(tileX, tileY, fractionX, fractionY);
        if (next == _lastHover) return;
        _lastHover = next;
        HoverChanged?.Invoke(this, next);
    }

    private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        Point point = e.GetPosition(this);
        bool wasClick = _clickGesture.Release();
        _dragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = Cursors.Hand;
        if (IsMouseOver) UpdateHoverFromPoint(point);
        if (wasClick) HoverClicked?.Invoke(this, _lastHover);
        ScheduleRender();
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        _clickGesture.Cancel();
        _dragging = false;
        Cursor = Cursors.Hand;
        if (IsMouseOver)
            UpdateHoverFromPoint(Mouse.GetPosition(this));
        ScheduleRender();
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_document is null) return;
        _zoomPreviewActive = true;
        _zoomSettleTimer.Stop();
        _zoomSettleTimer.Start();
        double factor = Math.Pow(1.2, e.Delta / 120.0);
        ZoomBy(factor, e.GetPosition(this));
        e.Handled = true;
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_document is null) return;
        switch (e.Key)
        {
            case Key.Left:
                PanByPixels(-64, 0);
                e.Handled = true;
                break;
            case Key.Right:
                PanByPixels(64, 0);
                e.Handled = true;
                break;
            case Key.Up:
                PanByPixels(0, -64);
                e.Handled = true;
                break;
            case Key.Down:
                PanByPixels(0, 64);
                e.Handled = true;
                break;
            case Key.Add:
            case Key.OemPlus:
                SetZoom(_zoom * 1.25);
                e.Handled = true;
                break;
            case Key.Subtract:
            case Key.OemMinus:
                SetZoom(_zoom / 1.25);
                e.Handled = true;
                break;
            case Key.F:
                FitToWindow();
                e.Handled = true;
                break;
            case Key.Home:
                if (!GoToSpawn())
                    SpawnPointUnavailable?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                break;
        }
    }

    private static BitmapSource ToBitmapSource(
        SKImage image,
        int width,
        int height,
        double dpiScaleX,
        double dpiScaleY)
    {
        // The renderer already produced packed opaque RGBA. Swap R/B directly
        // instead of drawing through a second SKBitmap/SKCanvas (two full copies).
        using SKPixmap pixmap = image.PeekPixels()
            ?? throw new InvalidOperationException("The rendered viewport image has no pixel data.");
        ReadOnlySpan<byte> rgba = pixmap.GetPixelSpan();
        byte[] pixels = new byte[checked(width * height * 4)];
        for (int offset = 0; offset < pixels.Length; offset += 4)
        {
            pixels[offset] = rgba[offset + 2];
            pixels[offset + 1] = rgba[offset + 1];
            pixels[offset + 2] = rgba[offset];
            pixels[offset + 3] = rgba[offset + 3];
        }
        BitmapSource source = BitmapSource.Create(
            width,
            height,
            96 * dpiScaleX,
            96 * dpiScaleY,
            PixelFormats.Bgra32,
            palette: null,
            pixels,
            width * 4);
        source.Freeze();
        return source;
    }

    private static double ElapsedMs(long start) =>
        (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;

    private sealed record RenderRequest(
        long RequestId,
        long SessionId,
        long ScheduledTimestamp,
        WorldDocument Document,
        TileColorTable Colors,
        TerraMapColorResolver TerraMap,
        TerrariaTextureSet? Textures,
        double CenterTileX,
        double CenterTileY,
        double Zoom,
        int WidthPx,
        int HeightPx,
        double DpiX,
        double DpiY,
        double FitZoom,
        double MaximumZoom,
        bool IsFitZoom,
        IReadOnlySet<int>? HighlightedTileIds,
        IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>>? SparseHighlightPositions,
        int RenderScalePercent,
        CancellationToken CancellationToken);

    private sealed record CompletedRender(
        long RequestId,
        SKImage Image,
        BitmapSource Bitmap,
        ViewportFrameInfo Info,
        double QueueMilliseconds,
        double RenderMilliseconds,
        double BitmapMilliseconds);
}
