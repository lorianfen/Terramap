using SkiaSharp;
using Terramap.Core.Catalogs;
using Terramap.Core.Model;

namespace Terramap.Rendering;

/// <summary>Per-frame counters for the last viewport render.</summary>
public sealed record ViewportRenderStats(
    int Width,
    int Height,
    int Scale,
    int OriginX,
    int OriginY,
    int VisibleTileColumns,
    int VisibleTileRows,
    int VisibleTileCount,
    bool FullRedraw,
    bool UsedOverlap,
    int DirtyRegionCount,
    long DirtyPixels,
    long BlittedPixels,
    int TilesRendered,
    int ChunkVisits,
    int StampCacheEntries,
    int StampCacheCapacity,
    int StampCacheHitsThisFrame,
    int StampCacheMissesThisFrame);

/// <summary>
/// Stage 3 CPU viewport renderer.
///
/// A frame is addressed by an integer top-left (OriginX, OriginY) in the
/// scaled world surface. The optional 4-argument RenderViewport overload uses
/// a square frame; the 5-argument overload is the primary one for arbitrary
/// pixel viewports such as 1920x1080. PanBy moves by screen pixels and only
/// redisplays the strips exposed by the move; the overlapping pixels are
/// blitted from the previous frame.
/// </summary>
public sealed class ViewportRenderer : IDisposable
{
    public const int BaseTilePixels = 16;
    public const int DefaultStampCacheCapacity = 512;

    private readonly TileColorTable _colors;
    private readonly IChunkSource _tiles;
    private readonly TerraMapColorResolver _terraMap;
    private readonly int _tilesWide;
    private readonly int _tilesHigh;
    private readonly TileStampCache _stamps;
    private readonly SKPaint _stampPaint = new() { BlendMode = SKBlendMode.Src, IsAntialias = false };
    private readonly SKPaint _fillPaint = new() { BlendMode = SKBlendMode.Src, IsAntialias = false };

    private SKBitmap? _front;
    private SKBitmap? _back;
    private int _frameWidth;
    private int _frameHeight;
    private int _scale;
    private int _originX;
    private int _originY;
    private bool _hasFrame;
    private bool _disposed;

    public ViewportRenderer(
        TileColorTable colors,
        IChunkSource tiles,
        TerraMapColorResolver terraMap,
        int stampCacheCapacity = DefaultStampCacheCapacity)
    {
        _colors = colors ?? throw new ArgumentNullException(nameof(colors));
        _tiles = tiles ?? throw new ArgumentNullException(nameof(tiles));
        _terraMap = terraMap ?? throw new ArgumentNullException(nameof(terraMap));
        if (stampCacheCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(stampCacheCapacity));

        _tilesWide = tiles.Width;
        _tilesHigh = tiles.Height;
        _stamps = new TileStampCache(stampCacheCapacity);
    }

    public ViewportRenderStats? LastStats { get; private set; }

    /// <summary>
    /// Required stage 3 signature. It renders a square frame whose side is
    /// tilesPerScreenWidth * 16 * scale pixels. Use the 5-argument overload for
    /// a non-square frame such as 1920x1080.
    /// </summary>
    public SKImage RenderViewport(int centerTileX, int centerTileY, int tilesPerScreenWidth, int scale)
    {
        if (tilesPerScreenWidth <= 0) throw new ArgumentOutOfRangeException(nameof(tilesPerScreenWidth));
        int side = checked(tilesPerScreenWidth * BaseTilePixels * scale);
        return RenderViewport(centerTileX, centerTileY, side, side, scale);
    }

    /// <summary>Renders a frame centered on the center of the given tile.</summary>
    public SKImage RenderViewport(int centerTileX, int centerTileY, int widthPx, int heightPx, int scale)
    {
        EnsureNotDisposed();
        ValidateFrameSize(widthPx, heightPx, scale);

        int tilePixels = checked(BaseTilePixels * scale);
        long centerX = (long)centerTileX * tilePixels + tilePixels / 2;
        long centerY = (long)centerTileY * tilePixels + tilePixels / 2;
        long originX = centerX - widthPx / 2;
        long originY = centerY - heightPx / 2;

        return RenderAtOrigin(originX, originY, widthPx, heightPx, scale);
    }

    /// <summary>
    /// Primary smooth-scroll entry point: move the camera by a delta in screen
    /// pixels. Positive X/Y moves the viewport right/down (content shifts
    /// left/up). Only newly exposed strips are re-rendered.
    /// </summary>
    public SKImage PanBy(int deltaScreenX, int deltaScreenY)
    {
        EnsureNotDisposed();
        if (!_hasFrame || _front is null)
            throw new InvalidOperationException("PanBy requires a prior frame from RenderViewport or RenderViewportAtOrigin.");

        long nextX = (long)_originX + deltaScreenX;
        long nextY = (long)_originY + deltaScreenY;
        return RenderAtOrigin(nextX, nextY, _frameWidth, _frameHeight, _scale);
    }

    /// <summary>
    /// Renders with an explicit integer top-left origin in the scaled world
    /// surface. The origin is clamped so the requested viewport stays within
    /// the world whenever the world is at least as large as the viewport.
    /// </summary>
    public SKImage RenderViewportAtOrigin(long originX, long originY, int widthPx, int heightPx, int scale)
    {
        EnsureNotDisposed();
        ValidateFrameSize(widthPx, heightPx, scale);
        return RenderAtOrigin(originX, originY, widthPx, heightPx, scale);
    }

    private SKImage RenderAtOrigin(long requestedOriginX, long requestedOriginY, int widthPx, int heightPx, int scale)
    {
        int tilePixels = checked(BaseTilePixels * scale);
        long worldPixelWidth = checked((long)_tilesWide * tilePixels);
        long worldPixelHeight = checked((long)_tilesHigh * tilePixels);
        long maxOriginX = Math.Max(0, worldPixelWidth - widthPx);
        long maxOriginY = Math.Max(0, worldPixelHeight - heightPx);
        int originX = checked((int)Math.Clamp(requestedOriginX, 0, maxOriginX));
        int originY = checked((int)Math.Clamp(requestedOriginY, 0, maxOriginY));

        bool geometryChanged = _front is null || _frameWidth != widthPx || _frameHeight != heightPx || _scale != scale;
        if (geometryChanged)
        {
            EnsureBuffers(widthPx, heightPx);
            _scale = scale;
            _stamps.SetTileSize(tilePixels);
            _hasFrame = false;
        }

        long stampHitsBefore = _stamps.HitCount;
        long stampMissesBefore = _stamps.MissCount;

        bool incremental = _hasFrame &&
                           _front is not null &&
                           _back is not null &&
                           _frameWidth == widthPx &&
                           _frameHeight == heightPx &&
                           _scale == scale &&
                           Math.Abs(originX - _originX) < widthPx &&
                           Math.Abs(originY - _originY) < heightPx;

        var statsAccumulator = new FrameCounters();
        bool snapshotOnly = incremental && originX == _originX && originY == _originY;

        if (!snapshotOnly)
        {
            SKBitmap back = _back!;
            if (incremental)
            {
                int deltaX = originX - _originX;
                int deltaY = originY - _originY;
                int overlapWidth = widthPx - Math.Abs(deltaX);
                int overlapHeight = heightPx - Math.Abs(deltaY);

                int sourceX = Math.Max(0, deltaX);
                int sourceY = Math.Max(0, deltaY);
                int destinationX = Math.Max(0, -deltaX);
                int destinationY = Math.Max(0, -deltaY);

                if (overlapWidth > 0 && overlapHeight > 0)
                {
                    BlitOverlap(
                        _front!,
                        back,
                        sourceX,
                        sourceY,
                        destinationX,
                        destinationY,
                        overlapWidth,
                        overlapHeight);
                    statsAccumulator.BlittedPixels = (long)overlapWidth * overlapHeight;
                    statsAccumulator.UsedOverlap = true;
                }

                var dirtyRegions = new List<PixelRect>(2);
                if (deltaX > 0)
                    dirtyRegions.Add(new PixelRect(widthPx - deltaX, 0, deltaX, heightPx));
                else if (deltaX < 0)
                    dirtyRegions.Add(new PixelRect(0, 0, -deltaX, heightPx));

                if (deltaY > 0)
                    dirtyRegions.Add(new PixelRect(0, heightPx - deltaY, widthPx, deltaY));
                else if (deltaY < 0)
                    dirtyRegions.Add(new PixelRect(0, 0, widthPx, -deltaY));

                statsAccumulator.DirtyRegionCount = dirtyRegions.Count;
                statsAccumulator.FullRedraw = false;
                using var canvas = new SKCanvas(back);
                foreach (PixelRect region in dirtyRegions)
                {
                    statsAccumulator.DirtyPixels += (long)region.Width * region.Height;
                    DrawTerrainRegion(canvas, region, originX, originY, tilePixels, statsAccumulator);
                }
            }
            else
            {
                var full = new PixelRect(0, 0, widthPx, heightPx);
                statsAccumulator.FullRedraw = true;
                statsAccumulator.DirtyRegionCount = 1;
                statsAccumulator.DirtyPixels = (long)widthPx * heightPx;
                using var canvas = new SKCanvas(back);
                DrawTerrainRegion(canvas, full, originX, originY, tilePixels, statsAccumulator);
            }

            (_front, _back) = (_back, _front);
            _hasFrame = true;
        }
        else
        {
            statsAccumulator.FullRedraw = false;
            statsAccumulator.UsedOverlap = true;
            statsAccumulator.BlittedPixels = (long)widthPx * heightPx;
        }

        _originX = originX;
        _originY = originY;

        (int minX, int minY, int maxX, int maxY) = GetVisibleTileBounds(originX, originY, widthPx, heightPx, tilePixels);
        int columns = maxX >= minX ? maxX - minX + 1 : 0;
        int rows = maxY >= minY ? maxY - minY + 1 : 0;

        LastStats = new ViewportRenderStats(
            widthPx,
            heightPx,
            scale,
            originX,
            originY,
            columns,
            rows,
            columns * rows,
            statsAccumulator.FullRedraw,
            statsAccumulator.UsedOverlap,
            statsAccumulator.DirtyRegionCount,
            statsAccumulator.DirtyPixels,
            statsAccumulator.BlittedPixels,
            statsAccumulator.TilesRendered,
            statsAccumulator.ChunkVisits,
            _stamps.Count,
            _stamps.Capacity,
            checked((int)(_stamps.HitCount - stampHitsBefore)),
            checked((int)(_stamps.MissCount - stampMissesBefore)));

        return Snapshot(_front!);
    }

    private void DrawTerrainRegion(
        SKCanvas canvas,
        PixelRect region,
        int originX,
        int originY,
        int tilePixels,
        FrameCounters counters)
    {
        if (region.Width <= 0 || region.Height <= 0) return;

        canvas.Save();
        try
        {
            canvas.ClipRect(new SKRect(region.X, region.Y, region.X + region.Width, region.Y + region.Height));

            // Pixels outside the world (only possible when the viewport is
            // larger than the world) get the palette's fallback sky color.
            _fillPaint.Color = TerrainColorizer.ToSkColor(_colors.Fallback.SkyArgb);
            canvas.DrawRect(region.X, region.Y, region.Width, region.Height, _fillPaint);

            int worldScreenX = originX + region.X;
            int worldScreenY = originY + region.Y;
            int endX = originX + region.X + region.Width;
            int endY = originY + region.Y + region.Height;

            if (endX <= 0 || endY <= 0) return;

            int firstTileX = Math.Max(0, worldScreenX / tilePixels);
            int firstTileY = Math.Max(0, worldScreenY / tilePixels);
            int lastTileX = Math.Min(_tilesWide - 1, (endX - 1) / tilePixels);
            int lastTileY = Math.Min(_tilesHigh - 1, (endY - 1) / tilePixels);
            if (firstTileX > lastTileX || firstTileY > lastTileY) return;

            int firstChunkX = firstTileX / TileChunk.Side;
            int firstChunkY = firstTileY / TileChunk.Side;
            int lastChunkX = lastTileX / TileChunk.Side;
            int lastChunkY = lastTileY / TileChunk.Side;

            // Only chunks intersecting the viewport region are requested.
            for (int chunkY = firstChunkY; chunkY <= lastChunkY; chunkY++)
            {
                int tileY0 = Math.Max(firstTileY, chunkY * TileChunk.Side);
                int tileY1 = Math.Min(lastTileY, chunkY * TileChunk.Side + TileChunk.Side - 1);

                for (int chunkX = firstChunkX; chunkX <= lastChunkX; chunkX++)
                {
                    int tileX0 = Math.Max(firstTileX, chunkX * TileChunk.Side);
                    int tileX1 = Math.Min(lastTileX, chunkX * TileChunk.Side + TileChunk.Side - 1);
                    TileChunk chunk = _tiles.GetChunk(chunkX, chunkY);
                    counters.ChunkVisits++;

                    for (int tileY = tileY0; tileY <= tileY1; tileY++)
                    {
                        float destY = tileY * tilePixels - originY;

                        for (int tileX = tileX0; tileX <= tileX1; tileX++)
                        {
                            TileCell cell = chunk[tileX - chunkX * TileChunk.Side, tileY - chunkY * TileChunk.Side];
                            uint color = _terraMap.GetColor(tileX, tileY, cell);
                            SKBitmap stamp = _stamps.Get(color, tilePixels);
                            canvas.DrawBitmap(stamp, tileX * tilePixels - originX, destY, _stampPaint);
                            counters.TilesRendered++;
                        }
                    }
                }
            }
        }
        finally
        {
            canvas.Restore();
        }
    }

    private static void BlitOverlap(
        SKBitmap source,
        SKBitmap destination,
        int sourceX,
        int sourceY,
        int destinationX,
        int destinationY,
        int width,
        int height)
    {
        if (source.RowBytes != destination.RowBytes)
            throw new InvalidOperationException("Screen buffers must have identical row strides.");

        ReadOnlySpan<byte> from = source.GetPixelSpan();
        Span<byte> to = destination.GetPixelSpan();
        int bytesPerRow = width * 4;

        // A straight memory blit of the overlapping region: both buffers are
        // opaque RGBA8888 and never alias, so direction is not a concern.
        for (int row = 0; row < height; row++)
        {
            ReadOnlySpan<byte> sourceRow = from.Slice((sourceY + row) * source.RowBytes + sourceX * 4, bytesPerRow);
            Span<byte> destinationRow = to.Slice((destinationY + row) * destination.RowBytes + destinationX * 4, bytesPerRow);
            sourceRow.CopyTo(destinationRow);
        }
    }

    private (int MinX, int MinY, int MaxX, int MaxY) GetVisibleTileBounds(
        int originX,
        int originY,
        int widthPx,
        int heightPx,
        int tilePixels)
    {
        if (widthPx <= 0 || heightPx <= 0) return (1, 1, 0, 0);

        int minX = originX / tilePixels;
        int minY = originY / tilePixels;
        int maxX = Math.Min(_tilesWide - 1, (originX + widthPx - 1) / tilePixels);
        int maxY = Math.Min(_tilesHigh - 1, (originY + heightPx - 1) / tilePixels);
        if (maxX < 0 || maxY < 0 || minX >= _tilesWide || minY >= _tilesHigh)
            return (1, 1, 0, 0);

        return (Math.Max(0, minX), Math.Max(0, minY), maxX, maxY);
    }

    private SKImage Snapshot(SKBitmap bitmap)
    {
        var info = new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Opaque);
        return SKImage.FromPixelCopy(info, bitmap.GetPixelSpan(), bitmap.RowBytes);
    }

    private void EnsureBuffers(int widthPx, int heightPx)
    {
        if (_front is not null && _back is not null && _frameWidth == widthPx && _frameHeight == heightPx)
            return;

        _front?.Dispose();
        _back?.Dispose();

        var info = new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Opaque);
        _front = new SKBitmap(info);
        _back = new SKBitmap(info);
        _frameWidth = widthPx;
        _frameHeight = heightPx;
        _hasFrame = false;
    }

    private static void ValidateFrameSize(int widthPx, int heightPx, int scale)
    {
        if (widthPx <= 0) throw new ArgumentOutOfRangeException(nameof(widthPx));
        if (heightPx <= 0) throw new ArgumentOutOfRangeException(nameof(heightPx));
        if (scale is < 1 or > 4) throw new ArgumentOutOfRangeException(nameof(scale), scale, "Viewport scale must be 1..4.");
    }

    private void EnsureNotDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(ViewportRenderer));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _front?.Dispose();
        _back?.Dispose();
        _stampPaint.Dispose();
        _fillPaint.Dispose();
        _stamps.Dispose();
    }

    private readonly record struct PixelRect(int X, int Y, int Width, int Height);

    private sealed class FrameCounters
    {
        public bool FullRedraw;
        public bool UsedOverlap;
        public int DirtyRegionCount;
        public long DirtyPixels;
        public long BlittedPixels;
        public int TilesRendered;
        public int ChunkVisits;
    }

    /// <summary>
    /// A bounded cache of solid-color tile stamps. The stage 3 renderer is
    /// deliberately approximate (U/V is not used), so every tile cell reduces
    /// to one final ARGB value at the current scale; SkiaSharp blits that cached
    /// tile stamp only for visible/dirty cells.
    /// </summary>
    private sealed class TileStampCache : IDisposable
    {
        private readonly int _capacity;
        private readonly Dictionary<uint, LinkedListNode<Entry>> _lookup = [];
        private readonly LinkedList<Entry> _lru = [];
        private int _tileSize;
        private bool _disposed;
        private long _hitCount;
        private long _missCount;

        public TileStampCache(int capacity)
        {
            _capacity = capacity;
        }

        public int Capacity => _capacity;
        public int Count => _lookup.Count;
        public long HitCount => _hitCount;
        public long MissCount => _missCount;

        public void SetTileSize(int tileSize)
        {
            if (_tileSize == tileSize) return;
            Clear();
            _tileSize = tileSize;
        }

        public SKBitmap Get(uint argb, int tileSize)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(TileStampCache));
            if (_tileSize != tileSize) SetTileSize(tileSize);

            if (_lookup.TryGetValue(argb, out LinkedListNode<Entry>? existing))
            {
                _hitCount++;
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return existing.Value.Bitmap;
            }

            _missCount++;
            var bitmap = new SKBitmap(new SKImageInfo(tileSize, tileSize, SKColorType.Rgba8888, SKAlphaType.Opaque));
            using (var canvas = new SKCanvas(bitmap))
            {
                canvas.Clear(TerrainColorizer.ToSkColor(argb));
            }

            var entry = new Entry(argb, bitmap);
            var node = new LinkedListNode<Entry>(entry);
            _lookup.Add(argb, node);
            _lru.AddFirst(node);

            while (_lookup.Count > _capacity)
            {
                LinkedListNode<Entry> last = _lru.Last!;
                _lru.RemoveLast();
                _lookup.Remove(last.Value.Argb);
                last.Value.Bitmap.Dispose();
            }

            return bitmap;
        }

        private void Clear()
        {
            foreach (Entry entry in _lru)
                entry.Bitmap.Dispose();
            _lookup.Clear();
            _lru.Clear();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Clear();
        }

        private sealed record Entry(uint Argb, SKBitmap Bitmap);
    }
}
