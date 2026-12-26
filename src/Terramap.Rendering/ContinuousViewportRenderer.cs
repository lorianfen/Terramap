using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using SkiaSharp;
using Terramap.Core.Catalogs;
using Terramap.Core.Model;
using Terramap.Rendering.Textures;

namespace Terramap.Rendering;

public sealed record ContinuousViewportStats(
    int WidthPx,
    int HeightPx,
    double Zoom,
    double CenterTileX,
    double CenterTileY,
    int VisibleTileMinX,
    int VisibleTileMinY,
    int VisibleTileMaxX,
    int VisibleTileMaxY,
    long VisibleTileCount,
    int TilesSampled,
    int ChunkVisits,
    bool TextureRenderingEnabled,
    int TexturedTileCells,
    int TexturedWallCells,
    int TextureFallbackCells);

public sealed class ContinuousViewportFrame : IDisposable
{
    public ContinuousViewportFrame(SKImage image, ContinuousViewportStats stats)
    {
        Image = image;
        Stats = stats;
    }

    public SKImage Image { get; }
    public ContinuousViewportStats Stats { get; }

    public void Dispose() => Image.Dispose();
}

/// <summary>
/// The GUI viewport path. It samples each output pixel at its centre through
/// the continuous camera and writes the chosen tile directly into the output
/// bitmap (nearest-neighbour). It deliberately has no stamp cache.
/// </summary>
public sealed class ContinuousViewportRenderer
{
    public const int BaseTilePixels = 16;
    public const double MaximumZoom = 4.0;
    public const double HighlightDesaturation = 1.0;
    public const double HighlightWhiteMix = 0.30;
    public const int HighlightWhiteLevel = 230;
    public const int HighlightMinBorderPixels = 2;
    public const int HighlightMaxBorderPixels = 4;
    public const int HighlightHaloPixels = 1;
    public const double HighlightLocatorMaxTilePixels = 2.0;
    public const int HighlightSparseCountThreshold = 256;
    public const int HighlightLocatorCorePixels = 3;
    public static readonly SKColor HighlightOutlineColor = new(255, 59, 48, 255);
    public static readonly SKColor HighlightDarkHaloColor = new(16, 16, 16, 255);
    public static readonly SKColor HighlightLightHaloColor = new(255, 255, 255, 255);

    public static int GetHighlightBorderPixels(double zoom) =>
        Math.Clamp((int)Math.Floor(zoom) + 1, HighlightMinBorderPixels, HighlightMaxBorderPixels);

    private readonly TileColorTable _colors;
    private readonly IChunkSource _tiles;
    private readonly TerraMapColorResolver _terraMap;
    private readonly TerrariaTextureSet? _textures;
    private readonly int _tilesWide;
    private readonly int _tilesHigh;

    public ContinuousViewportRenderer(
        TileColorTable colors,
        IChunkSource tiles,
        TerraMapColorResolver terraMap,
        TerrariaTextureSet? textures = null)
    {
        _colors = colors ?? throw new ArgumentNullException(nameof(colors));
        _tiles = tiles ?? throw new ArgumentNullException(nameof(tiles));
        _terraMap = terraMap ?? throw new ArgumentNullException(nameof(terraMap));
        _textures = textures;
        _tilesWide = tiles.Width;
        _tilesHigh = tiles.Height;
    }

    public TileColorTable Colors => _colors;
    public TerrariaTextureSet? Textures => _textures;

    public static double ComputeFitZoom(int tilesWide, int tilesHigh, int widthPx, int heightPx)
    {
        if (tilesWide <= 0 || tilesHigh <= 0)
            throw new ArgumentOutOfRangeException(nameof(tilesWide), "Tile dimensions must be positive.");
        if (widthPx <= 0 || heightPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(widthPx), "Viewport dimensions must be positive.");
        return Math.Min(
            widthPx / (tilesWide * (double)BaseTilePixels),
            heightPx / (tilesHigh * (double)BaseTilePixels));
    }

    public static (double TileX, double TileY) WorldAtScreenPoint(
        double centerTileX, double centerTileY, double zoom,
        int widthPx, int heightPx, double screenX, double screenY)
    {
        double scale = BaseTilePixels * zoom;
        return (
            centerTileX + (screenX - widthPx / 2.0) / scale,
            centerTileY + (screenY - heightPx / 2.0) / scale);
    }

    /// <summary>Maps a mouse pixel (its centre is sampled) to the tile drawn there.</summary>
    public static (int TileX, int TileY, double FractionX, double FractionY) PickTileAtPixel(
        double centerTileX, double centerTileY, double zoom,
        int widthPx, int heightPx, int pixelX, int pixelY)
    {
        (double worldX, double worldY) = WorldAtScreenPoint(
            centerTileX, centerTileY, zoom, widthPx, heightPx, pixelX + 0.5, pixelY + 0.5);
        int tileX = (int)Math.Floor(worldX);
        int tileY = (int)Math.Floor(worldY);
        return (tileX, tileY, worldX - tileX, worldY - tileY);
    }

    /// <summary>Screen coordinate (continuous pixels) of a tile's centre.</summary>
    public static (double X, double Y) ProjectTileCenter(
        int tileX, int tileY, double centerTileX, double centerTileY, double zoom,
        int widthPx, int heightPx)
    {
        double scale = BaseTilePixels * zoom;
        return (
            (tileX + 0.5 - centerTileX) * scale + widthPx / 2.0,
            (tileY + 0.5 - centerTileY) * scale + heightPx / 2.0);
    }

    public static (int X, int Y) ProjectTileCenterPixel(
        int tileX, int tileY, double centerTileX, double centerTileY, double zoom,
        int widthPx, int heightPx)
    {
        (double x, double y) = ProjectTileCenter(
            tileX, tileY, centerTileX, centerTileY, zoom, widthPx, heightPx);
        return ((int)Math.Floor(x), (int)Math.Floor(y));
    }

    /// <summary>
    /// Returns the camera centre that keeps the world point under a screen
    /// coordinate fixed while changing zoom. No edge clamp is applied: an
    /// anchor near a world edge may intentionally leave background visible.
    /// </summary>
    public static (double CenterTileX, double CenterTileY) ZoomAboutScreenPoint(
        double oldCenterTileX, double oldCenterTileY, double oldZoom,
        double newZoom, int widthPx, int heightPx, double screenX, double screenY)
    {
        (double anchorX, double anchorY) = WorldAtScreenPoint(
            oldCenterTileX, oldCenterTileY, oldZoom, widthPx, heightPx, screenX, screenY);
        double newScale = BaseTilePixels * newZoom;
        return (
            anchorX - (screenX - widthPx / 2.0) / newScale,
            anchorY - (screenY - heightPx / 2.0) / newScale);
    }

    public ContinuousViewportFrame Render(
        double centerTileX,
        double centerTileY,
        double zoom,
        int widthPx,
        int heightPx,
        CancellationToken cancellationToken = default,
        IReadOnlySet<int>? highlightedTileIds = null,
        IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>>? highlightSparsePositions = null)
    {
        if (!double.IsFinite(centerTileX) || !double.IsFinite(centerTileY) || !double.IsFinite(zoom) || zoom <= 0)
            throw new ArgumentOutOfRangeException(nameof(zoom), "Camera values must be finite and zoom positive.");
        if (widthPx <= 0 || heightPx <= 0)
            throw new ArgumentOutOfRangeException(nameof(widthPx), "Viewport dimensions must be positive.");

        double centerBaseX = centerTileX * BaseTilePixels;
        double centerBaseY = centerTileY * BaseTilePixels;
        long totalPixels = (long)widthPx * heightPx;
        if (totalPixels > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(widthPx), "Viewport bitmap is too large.");

        (int visibleMinX, int visibleMaxX, int visibleMinY, int visibleMaxY, long visibleCount) =
            GetVisibleTileBounds(centerTileX, centerTileY, zoom, widthPx, heightPx);

        using var bitmap = new SKBitmap(new SKImageInfo(widthPx, heightPx, SKColorType.Rgba8888, SKAlphaType.Opaque));
        Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(bitmap.GetPixelSpan());
        pixels.Fill(TerrainColorizer.ToRgbaWord(_colors.Fallback.SkyArgb));

        int sampled = 0;
        int chunkVisits = 0;
        bool textureRenderingEnabled = false;
        int texturedTileCells = 0;
        int texturedWallCells = 0;
        int textureFallbackCells = 0;
        bool textureMode = visibleCount > 0 && _textures is not null && _textures.IsTextureMode(zoom);

        // Texture mode rebuilds the frame in terramap.cc pass order inside
        // TextureTerrainCompositor. The flat dynamic-color sampling below
        // would be immediately overwritten, so do not spend the CPU on it.
        if (visibleCount > 0 && !textureMode)
        {
            if (zoom * BaseTilePixels >= 1.0)
            {
                (sampled, chunkVisits) = RenderTileRuns(
                    pixels, widthPx, heightPx, centerBaseX, centerBaseY, zoom,
                    visibleMinX, visibleMinY, visibleMaxX, visibleMaxY, cancellationToken);
            }
            else if (zoom * BaseTilePixels < 2.0)
            {
                (sampled, chunkVisits) = RenderLowZoomSamples(
                    pixels, widthPx, heightPx, centerBaseX, centerBaseY, zoom,
                    visibleMinX, visibleMinY, visibleMaxX, visibleMaxY, cancellationToken);
            }
            else
            {
                int chunkMinX = visibleMinX / TileChunk.Side;
                int chunkMaxX = visibleMaxX / TileChunk.Side;
                int chunkMinY = visibleMinY / TileChunk.Side;
                int chunkMaxY = visibleMaxY / TileChunk.Side;
                var chunkColors = new uint[TileChunk.Side * TileChunk.Side];
                var chunkColorValid = new bool[TileChunk.Side * TileChunk.Side];
                var tileXs = new int[widthPx];
                var tileYs = new int[heightPx];
                for (int px = 0; px < widthPx; px++)
                    tileXs[px] = (int)Math.Floor((centerBaseX + (px + 0.5 - widthPx / 2.0) / zoom) / BaseTilePixels);
                for (int py = 0; py < heightPx; py++)
                    tileYs[py] = (int)Math.Floor((centerBaseY + (py + 0.5 - heightPx / 2.0) / zoom) / BaseTilePixels);

                for (int chunkY = chunkMinY; chunkY <= chunkMaxY; chunkY++)
                {
                    int chunkTileMinY = chunkY * TileChunk.Side;
                    int chunkTileMaxY = Math.Min(_tilesHigh, chunkTileMinY + TileChunk.Side);
                    for (int chunkX = chunkMinX; chunkX <= chunkMaxX; chunkX++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();

                        int chunkTileMinX = chunkX * TileChunk.Side;
                        int chunkTileMaxX = Math.Min(_tilesWide, chunkTileMinX + TileChunk.Side);
                        int tileMinX = Math.Max(visibleMinX, chunkTileMinX);
                        int tileMaxX = Math.Min(visibleMaxX + 1, chunkTileMaxX);
                        int tileMinY = Math.Max(visibleMinY, chunkTileMinY);
                        int tileMaxY = Math.Min(visibleMaxY + 1, chunkTileMaxY);
                        if (tileMinX >= tileMaxX || tileMinY >= tileMaxY) continue;

                        TileChunk chunk = _tiles.GetChunk(chunkX, chunkY);
                        chunkVisits++;
                        Array.Clear(chunkColorValid);

                        (int xStart, int xEnd) = PixelRangeForTileRange(
                            tileMinX, tileMaxX, centerBaseX, zoom, widthPx);
                        (int yStart, int yEnd) = PixelRangeForTileRange(
                            tileMinY, tileMaxY, centerBaseY, zoom, heightPx);

                        for (int py = yStart; py < yEnd; py++)
                        {
                            int tileY = tileYs[py];
                            if (tileY < tileMinY || tileY >= tileMaxY) continue;

                            int localY = tileY - chunkTileMinY;
                            int pixelIndex = py * widthPx + xStart;

                            for (int px = xStart; px < xEnd; px++, pixelIndex++)
                            {
                                int tileX = tileXs[px];
                                if (tileX < tileMinX || tileX >= tileMaxX) continue;

                                int localX = tileX - chunkTileMinX;
                                int cacheIndex = localY * TileChunk.Side + localX;
                                uint color = chunkColors[cacheIndex];
                                if (!chunkColorValid[cacheIndex])
                                {
                                    TileCell cell = chunk[localX, localY];
                                    color = TerrainColorizer.ToRgbaWord(_terraMap.GetColor(tileX, tileY, cell));
                                    chunkColors[cacheIndex] = color;
                                    chunkColorValid[cacheIndex] = true;
                                    sampled++;
                                }

                                pixels[pixelIndex] = color;
                            }
                        }
                    }
                }
            }
        }

        if (textureMode)
        {
            TextureCompositionResult textureResult = TextureTerrainCompositor.Composite(
                pixels, widthPx, heightPx, centerBaseX, centerBaseY, zoom,
                visibleMinX, visibleMinY, visibleMaxX, visibleMaxY,
                _tiles, _terraMap, _textures!, cancellationToken);
            textureRenderingEnabled = true;
            texturedTileCells = textureResult.TexturedTileCells;
            texturedWallCells = textureResult.TexturedWallCells;
            textureFallbackCells = textureResult.FallbackCells;
            sampled = (int)Math.Min(int.MaxValue, visibleCount);
            chunkVisits = (visibleMaxX / TileChunk.Side - visibleMinX / TileChunk.Side + 1) *
                          (visibleMaxY / TileChunk.Side - visibleMinY / TileChunk.Side + 1);
        }

        if (highlightedTileIds is { Count: > 0 } && visibleCount > 0)
        {
            ApplyHighlightModulation(
                pixels, widthPx, heightPx, centerBaseX, centerBaseY, zoom,
                highlightedTileIds, highlightSparsePositions, cancellationToken);
        }

        SKImage image = SKImage.FromPixelCopy(bitmap.Info, bitmap.GetPixelSpan(), bitmap.RowBytes);
        var stats = new ContinuousViewportStats(
            widthPx,
            heightPx,
            zoom,
            centerTileX,
            centerTileY,
            visibleMinX,
            visibleMinY,
            visibleMaxX,
            visibleMaxY,
            visibleCount,
            sampled,
            chunkVisits,
            textureRenderingEnabled,
            texturedTileCells,
            texturedWallCells,
            textureFallbackCells);
        return new ContinuousViewportFrame(image, stats);
    }

    /// <summary>
    /// Selected foreground tiles keep their colour/texture. Every other final
    /// terrain pixel is desaturated by 70% and mixed 30% with #E6E6E6. A red
    /// two-output-pixel contour is drawn on the union boundary. Runs after
    /// both terrain paths and before the marker overlay.
    /// </summary>
    private void ApplyHighlightModulation(
        Span<uint> pixels,
        int widthPx,
        int heightPx,
        double centerBaseX,
        double centerBaseY,
        double zoom,
        IReadOnlySet<int> highlightedTileIds,
        IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>>? highlightSparsePositions,
        CancellationToken cancellationToken)
    {
        if (zoom >= 0.5)
        {
            ApplyHighlightAtTileScale(
                pixels, widthPx, heightPx, centerBaseX, centerBaseY, zoom,
                highlightedTileIds, cancellationToken);
            return;
        }

        bool[] selectedIds = ArrayPool<bool>.Shared.Rent(ushort.MaxValue + 1);
        int[] tileXs = ArrayPool<int>.Shared.Rent(widthPx);
        byte[]? mask = null;
        try
        {
            Array.Clear(selectedIds, 0, ushort.MaxValue + 1);
            foreach (int tileId in highlightedTileIds)
            {
                if ((uint)tileId <= ushort.MaxValue) selectedIds[tileId] = true;
            }

            for (int px = 0; px < widthPx; px++)
                tileXs[px] = (int)Math.Floor((centerBaseX + (px + 0.5 - widthPx / 2.0) / zoom) / BaseTilePixels);

            int area = checked(widthPx * heightPx);
            mask = ArrayPool<byte>.Shared.Rent(area);
            for (int py = 0; py < heightPx; py++)
            {
                if ((py & 31) == 0) cancellationToken.ThrowIfCancellationRequested();
                int tileY = (int)Math.Floor((centerBaseY + (py + 0.5 - heightPx / 2.0) / zoom) / BaseTilePixels);
                bool rowInWorld = (uint)tileY < (uint)_tilesHigh;
                int chunkY = tileY >> 6;
                int localY = tileY & 63;
                int rowOffset = py * widthPx;
                int lastChunkX = int.MinValue;
                TileChunk? chunk = null;
                for (int px = 0; px < widthPx; px++)
                {
                    int tileX = tileXs[px];
                    bool keep = false;
                    if (rowInWorld && (uint)tileX < (uint)_tilesWide)
                    {
                        int chunkX = tileX >> 6;
                        if (chunkX != lastChunkX)
                        {
                            chunk = _tiles.GetChunk(chunkX, chunkY);
                            lastChunkX = chunkX;
                        }
                        TileCell cell = chunk![tileX & 63, localY];
                        keep = cell.IsActive && selectedIds[cell.TileId];
                    }
                    int offset = rowOffset + px;
                    mask[offset] = keep ? (byte)1 : (byte)0;
                    if (!keep) pixels[offset] = ApplyGrayWhite(pixels[offset]);
                }
            }

            uint redWord = PackRgba(HighlightOutlineColor.Red, HighlightOutlineColor.Green,
                HighlightOutlineColor.Blue, HighlightOutlineColor.Alpha);
            var boundaryIndices = new List<int>(Math.Min(area, 4096));
            for (int py = 0; py < heightPx; py++)
            {
                if ((py & 31) == 0) cancellationToken.ThrowIfCancellationRequested();
                int rowOffset = py * widthPx;
                for (int px = 0; px < widthPx; px++)
                {
                    int offset = rowOffset + px;
                    if (mask[offset] != 1) continue;
                    bool boundary = false;
                    if (px == 0)
                        boundary = !IsNeighborSelected(mask, widthPx, heightPx, px - 1, py, selectedIds,
                            centerBaseX, centerBaseY, zoom);
                    else if (mask[offset - 1] == 0)
                        boundary = true;
                    if (!boundary)
                    {
                        if (px == widthPx - 1)
                            boundary = !IsNeighborSelected(mask, widthPx, heightPx, px + 1, py,
                                selectedIds, centerBaseX, centerBaseY, zoom);
                        else if (mask[offset + 1] == 0)
                            boundary = true;
                    }
                    if (!boundary)
                    {
                        if (py == 0)
                            boundary = !IsNeighborSelected(mask, widthPx, heightPx, px, py - 1,
                                selectedIds, centerBaseX, centerBaseY, zoom);
                        else if (mask[offset - widthPx] == 0)
                            boundary = true;
                    }
                    if (!boundary)
                    {
                        if (py == heightPx - 1)
                            boundary = !IsNeighborSelected(mask, widthPx, heightPx, px, py + 1,
                                selectedIds, centerBaseX, centerBaseY, zoom);
                        else if (mask[offset + widthPx] == 0)
                            boundary = true;
                    }
                    if (!boundary) continue;
                    pixels[offset] = redWord;
                    mask[offset] = 2;
                    boundaryIndices.Add(offset);
                }
            }

            CompleteHighlightContour(pixels, mask, widthPx, heightPx, boundaryIndices,
                GetHighlightBorderPixels(zoom));
            ApplySparseHighlightLocators(
                pixels, widthPx, heightPx, centerBaseX, centerBaseY, zoom,
                selectedIds, highlightSparsePositions, cancellationToken);
        }
        finally
        {
            ArrayPool<int>.Shared.Return(tileXs);
            ArrayPool<bool>.Shared.Return(selectedIds);
            if (mask is not null) ArrayPool<byte>.Shared.Return(mask);
        }
    }

    /// <summary>
    /// Fast path for zoom >= 0.5: each tile covers at least eight pixels, so
    /// selected spans, gray pixels and border strips are drawn by tile runs
    /// instead of scanning every pixel for a TileId lookup and contour test.
    /// </summary>
    private void ApplyHighlightAtTileScale(
        Span<uint> pixels,
        int widthPx,
        int heightPx,
        double centerBaseX,
        double centerBaseY,
        double zoom,
        IReadOnlySet<int> highlightedTileIds,
        CancellationToken cancellationToken)
    {
        int area = checked(widthPx * heightPx);
        int[] tileXs = ArrayPool<int>.Shared.Rent(widthPx);
        byte[] mask = ArrayPool<byte>.Shared.Rent(area);
        try
        {
            for (int px = 0; px < widthPx; px++)
                tileXs[px] = (int)Math.Floor(
                    (centerBaseX + (px + 0.5 - widthPx / 2.0) / zoom) / BaseTilePixels);

            // These ranges are built with the exact same pixel-centre expression
            // as PickTileAtPixel; do not switch them to ExactPixelRangeForTileRange,
            // whose floating-point rounding can move a borderline pixel by one tile.
            var xRanges = new Dictionary<int, (int Start, int End)>();
            for (int px = 0; px < widthPx; px++)
            {
                int tileX = tileXs[px];
                xRanges[tileX] = xRanges.TryGetValue(tileX, out (int Start, int End) range)
                    ? (range.Start, px + 1)
                    : (px, px + 1);
            }

            var yRanges = new Dictionary<int, (int Start, int End)>();
            for (int py = 0; py < heightPx; py++)
            {
                int tileY = (int)Math.Floor(
                    (centerBaseY + (py + 0.5 - heightPx / 2.0) / zoom) / BaseTilePixels);
                yRanges[tileY] = yRanges.TryGetValue(tileY, out (int Start, int End) range)
                    ? (range.Start, py + 1)
                    : (py, py + 1);
            }
            mask.AsSpan(0, area).Clear();
            var tileSelected = new HashSet<long>();
            foreach (var yEntry in yRanges)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int tileY = yEntry.Key;
                foreach (var xEntry in xRanges)
                {
                    int tileX = xEntry.Key;
                    bool selected = false;
                    if ((uint)tileY < (uint)_tilesHigh && (uint)tileX < (uint)_tilesWide)
                    {
                        TileCell cell = _tiles.GetTile(tileX, tileY);
                        selected = cell.IsActive && highlightedTileIds.Contains(cell.TileId);
                    }

                    if (selected)
                    {
                        tileSelected.Add(TileKey(tileX, tileY));
                        for (int py = yEntry.Value.Start; py < yEntry.Value.End; py++)
                        {
                            mask.AsSpan(py * widthPx + xEntry.Value.Start,
                                xEntry.Value.End - xEntry.Value.Start).Fill(1);
                        }
                    }
                    else
                    {
                        for (int py = yEntry.Value.Start; py < yEntry.Value.End; py++)
                        {
                            int rowOffset = py * widthPx;
                            for (int px = xEntry.Value.Start; px < xEntry.Value.End; px++)
                                pixels[rowOffset + px] = ApplyGrayWhite(pixels[rowOffset + px]);
                        }
                    }
                }
            }
            uint redWord = PackRgba(HighlightOutlineColor.Red, HighlightOutlineColor.Green,
                HighlightOutlineColor.Blue, HighlightOutlineColor.Alpha);
            var frontier = new List<int>(Math.Min(area, 4096));
            foreach (long key in tileSelected)
            {
                int tileX = (int)(key & 0xFFFFFFFF);
                int tileY = (int)(key >> 32);
                (int xStart, int xEnd) = xRanges[tileX];
                (int yStart, int yEnd) = yRanges[tileY];
                if (!IsHighlightedTile(tileX - 1, tileY, tileSelected, highlightedTileIds))
                    FillHighlightBoundaryRect(pixels, mask, widthPx, heightPx, xStart,
                        Math.Min(xStart + 1, xEnd), yStart, yEnd, redWord, frontier);
                if (!IsHighlightedTile(tileX + 1, tileY, tileSelected, highlightedTileIds))
                    FillHighlightBoundaryRect(pixels, mask, widthPx, heightPx,
                        Math.Max(xStart, xEnd - 1), xEnd, yStart, yEnd, redWord, frontier);
                if (!IsHighlightedTile(tileX, tileY - 1, tileSelected, highlightedTileIds))
                    FillHighlightBoundaryRect(pixels, mask, widthPx, heightPx, xStart, xEnd,
                        yStart, Math.Min(yStart + 1, yEnd), redWord, frontier);
                if (!IsHighlightedTile(tileX, tileY + 1, tileSelected, highlightedTileIds))
                    FillHighlightBoundaryRect(pixels, mask, widthPx, heightPx, xStart, xEnd,
                        Math.Max(yStart, yEnd - 1), yEnd, redWord, frontier);
            }
            CompleteHighlightContour(pixels, mask, widthPx, heightPx, frontier,
                GetHighlightBorderPixels(zoom));
        }
        finally
        {
            ArrayPool<int>.Shared.Return(tileXs);
            ArrayPool<byte>.Shared.Return(mask);
        }
    }

    private bool IsHighlightedTile(
        int tileX,
        int tileY,
        HashSet<long> visibleSelected,
        IReadOnlySet<int> highlightedTileIds)
    {
        if (tileX < 0 || tileY < 0 || tileX >= _tilesWide || tileY >= _tilesHigh) return false;
        if (visibleSelected.Contains(TileKey(tileX, tileY))) return true;
        TileCell cell = _tiles.GetTile(tileX, tileY);
        return cell.IsActive && highlightedTileIds.Contains(cell.TileId);
    }

    private static long TileKey(int tileX, int tileY) => ((long)tileY << 32) | (uint)tileX;

    private static void FillHighlightBoundaryRect(
        Span<uint> pixels,
        byte[] mask,
        int widthPx,
        int heightPx,
        int xStart,
        int xEnd,
        int yStart,
        int yEnd,
        uint color,
        List<int> frontier)
    {
        int left = Math.Clamp(xStart, 0, widthPx);
        int right = Math.Clamp(xEnd, 0, widthPx);
        int top = Math.Clamp(yStart, 0, heightPx);
        int bottom = Math.Clamp(yEnd, 0, heightPx);
        if (left >= right || top >= bottom) return;
        for (int py = top; py < bottom; py++)
        {
            for (int px = left; px < right; px++)
            {
                int offset = py * widthPx + px;
                if (mask[offset] != 1) continue;
                pixels[offset] = color;
                mask[offset] = 2;
                frontier.Add(offset);
            }
        }
    }

    private static void CompleteHighlightContour(
        Span<uint> pixels,
        byte[] mask,
        int widthPx,
        int heightPx,
        List<int> boundary,
        int borderThickness)
    {
        uint redWord = PackRgba(HighlightOutlineColor.Red, HighlightOutlineColor.Green,
            HighlightOutlineColor.Blue, HighlightOutlineColor.Alpha);
        List<int> frontier = boundary;
        for (int layer = 1; layer < borderThickness; layer++)
        {
            var next = new List<int>();
            foreach (int offset in frontier)
            {
                int px = offset % widthPx;
                int py = offset / widthPx;
                if (px > 0) AddBandPixel(offset - 1, pixels, mask, redWord, next);
                if (px + 1 < widthPx) AddBandPixel(offset + 1, pixels, mask, redWord, next);
                if (py > 0) AddBandPixel(offset - widthPx, pixels, mask, redWord, next);
                if (py + 1 < heightPx) AddBandPixel(offset + widthPx, pixels, mask, redWord, next);
            }
            frontier = next;
            if (frontier.Count == 0) break;
        }

        uint darkWord = PackRgba(HighlightDarkHaloColor.Red, HighlightDarkHaloColor.Green,
            HighlightDarkHaloColor.Blue, HighlightDarkHaloColor.Alpha);
        uint lightWord = PackRgba(HighlightLightHaloColor.Red, HighlightLightHaloColor.Green,
            HighlightLightHaloColor.Blue, HighlightLightHaloColor.Alpha);
        var darkFrontier = new List<int>();
        foreach (int offset in boundary)
        {
            int px = offset % widthPx;
            int py = offset / widthPx;
            if (px > 0) AddHaloPixel(offset - 1, pixels, mask, darkWord, 4, darkFrontier);
            if (px + 1 < widthPx) AddHaloPixel(offset + 1, pixels, mask, darkWord, 4, darkFrontier);
            if (py > 0) AddHaloPixel(offset - widthPx, pixels, mask, darkWord, 4, darkFrontier);
            if (py + 1 < heightPx) AddHaloPixel(offset + widthPx, pixels, mask, darkWord, 4, darkFrontier);
        }
        foreach (int offset in darkFrontier)
        {
            int px = offset % widthPx;
            int py = offset / widthPx;
            if (px > 0) AddHaloPixel(offset - 1, pixels, mask, lightWord, 5, null);
            if (px + 1 < widthPx) AddHaloPixel(offset + 1, pixels, mask, lightWord, 5, null);
            if (py > 0) AddHaloPixel(offset - widthPx, pixels, mask, lightWord, 5, null);
            if (py + 1 < heightPx) AddHaloPixel(offset + widthPx, pixels, mask, lightWord, 5, null);
        }
    }

    private static void AddHaloPixel(
        int offset,
        Span<uint> pixels,
        byte[] mask,
        uint color,
        byte state,
        List<int>? frontier)
    {
        if (mask[offset] != 0) return;
        pixels[offset] = color;
        mask[offset] = state;
        frontier?.Add(offset);
    }

    private static void AddBandPixel(
        int offset,
        Span<uint> pixels,
        byte[] mask,
        uint color,
        List<int> next)
    {
        if (mask[offset] != 1) return;
        pixels[offset] = color;
        mask[offset] = 3;
        next.Add(offset);
    }

    /// <summary>
    /// Below two pixels per tile a normal mask contour cannot make a one-cell
    /// selection visible: the cell can be smaller than one sampled pixel.
    /// Sparse selected ids therefore get fixed-size locator symbols at their
    /// real tile centres. The positions come from the world histogram pass,
    /// not from screen sampling.
    /// </summary>
    private void ApplySparseHighlightLocators(
        Span<uint> pixels,
        int widthPx,
        int heightPx,
        double centerBaseX,
        double centerBaseY,
        double zoom,
        bool[] selectedTileIds,
        IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>>? sparsePositions,
        CancellationToken cancellationToken)
    {
        if (sparsePositions is not { Count: > 0 } ||
            zoom * BaseTilePixels >= HighlightLocatorMaxTilePixels)
            return;

        double centerTileX = centerBaseX / BaseTilePixels;
        double centerTileY = centerBaseY / BaseTilePixels;
        uint darkWord = PackRgba(HighlightDarkHaloColor.Red, HighlightDarkHaloColor.Green,
            HighlightDarkHaloColor.Blue, HighlightDarkHaloColor.Alpha);
        uint lightWord = PackRgba(HighlightLightHaloColor.Red, HighlightLightHaloColor.Green,
            HighlightLightHaloColor.Blue, HighlightLightHaloColor.Alpha);
        var symbols = new List<(int Px, int Py, uint Fill)>();
        foreach ((int tileId, IReadOnlyList<(int X, int Y)> positions) in sparsePositions)
        {
            if ((uint)tileId > ushort.MaxValue || !selectedTileIds[tileId]) continue;
            uint? terraColor = _terraMap.Profile.GetTileColor(tileId, 0);
            uint fill = TerrainColorizer.ToRgbaWord(terraColor ?? _colors.GetTileColor(tileId));
            foreach ((int tileX, int tileY) in positions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                (int px, int py) = ProjectTileCenterPixel(
                    tileX, tileY, centerTileX, centerTileY, zoom, widthPx, heightPx);
                symbols.Add((px, py, fill));
            }
        }

        DrawLocatorLayer(pixels, widthPx, heightPx, symbols, 3, lightWord);
        DrawLocatorLayer(pixels, widthPx, heightPx, symbols, 2, darkWord);
        DrawLocatorLayer(pixels, widthPx, heightPx, symbols, 1, 0);
    }

    private static void DrawLocatorLayer(
        Span<uint> pixels,
        int widthPx,
        int heightPx,
        IReadOnlyList<(int Px, int Py, uint Fill)> symbols,
        int radius,
        uint fixedColor)
    {
        int outer = HighlightLocatorCorePixels / 2 + 2;
        foreach ((int centerX, int centerY, uint fill) in symbols)
        {
            uint color = fixedColor != 0 ? fixedColor : fill;
            int left = Math.Max(0, centerX - outer);
            int right = Math.Min(widthPx - 1, centerX + outer);
            int top = Math.Max(0, centerY - outer);
            int bottom = Math.Min(heightPx - 1, centerY + outer);
            for (int py = top; py <= bottom; py++)
            {
                for (int px = left; px <= right; px++)
                {
                    int dx = px - centerX;
                    int dy = py - centerY;
                    int layer = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    bool inLayer = radius == 1
                        ? layer <= HighlightLocatorCorePixels / 2
                        : layer == radius;
                    if (inLayer) pixels[py * widthPx + px] = color;
                }
            }
        }
    }

    private bool IsNeighborSelected(
        byte[] mask,
        int widthPx,
        int heightPx,
        int pixelX,
        int pixelY,
        bool[] selectedTileIds,
        double centerBaseX,
        double centerBaseY,
        double zoom)
    {
        if ((uint)pixelX < (uint)widthPx && (uint)pixelY < (uint)heightPx)
            return mask[pixelY * widthPx + pixelX] != 0;

        int tileX = (int)Math.Floor((centerBaseX + (pixelX + 0.5 - widthPx / 2.0) / zoom) / BaseTilePixels);
        int tileY = (int)Math.Floor((centerBaseY + (pixelY + 0.5 - heightPx / 2.0) / zoom) / BaseTilePixels);
        if (tileX < 0 || tileY < 0 || tileX >= _tilesWide || tileY >= _tilesHigh) return false;
        TileCell cell = _tiles.GetTile(tileX, tileY);
        return cell.IsActive && selectedTileIds[cell.TileId];
    }

    private static uint ApplyGrayWhite(uint color)
    {
        int red = (int)(color & 0xFFu);
        int green = (int)((color >> 8) & 0xFFu);
        int blue = (int)((color >> 16) & 0xFFu);
        // 8-bit Rec.601 luma, then 100% desaturation and 30% #E6E6E6 mix:
        // 0.70*Y + 0.30*230.
        int luma = (54 * red + 183 * green + 19 * blue + 128) >> 8;
        int baseTone = 70 * luma + 6900;
        return PackRgba(
            (byte)((baseTone + 50) / 100),
            (byte)((baseTone + 50) / 100),
            (byte)((baseTone + 50) / 100),
            255);
    }

    private static uint PackRgba(byte red, byte green, byte blue, byte alpha) =>
        ((uint)alpha << 24) | ((uint)blue << 16) | ((uint)green << 8) | red;

    private (int MinX, int MaxX, int MinY, int MaxY, long Count) GetVisibleTileBounds(
        double centerTileX, double centerTileY, double zoom, int widthPx, int heightPx)
    {
        double left = centerTileX + (0.5 - widthPx / 2.0) / (BaseTilePixels * zoom);
        double right = centerTileX + (widthPx - 0.5 - widthPx / 2.0) / (BaseTilePixels * zoom);
        double top = centerTileY + (0.5 - heightPx / 2.0) / (BaseTilePixels * zoom);
        double bottom = centerTileY + (heightPx - 0.5 - heightPx / 2.0) / (BaseTilePixels * zoom);
        int minX = Math.Max(0, (int)Math.Floor(left));
        int maxX = Math.Min(_tilesWide - 1, (int)Math.Floor(right));
        int minY = Math.Max(0, (int)Math.Floor(top));
        int maxY = Math.Min(_tilesHigh - 1, (int)Math.Floor(bottom));
        if (minX > maxX || minY > maxY)
            return (0, -1, 0, -1, 0);

        long count = (long)(maxX - minX + 1) * (maxY - minY + 1);
        return (minX, maxX, minY, maxY, count);
    }

    private (int Sampled, int ChunkVisits) RenderTileRuns(
        Span<uint> pixels,
        int widthPx,
        int heightPx,
        double centerBaseX,
        double centerBaseY,
        double zoom,
        int visibleMinX,
        int visibleMinY,
        int visibleMaxX,
        int visibleMaxY,
        CancellationToken cancellationToken)
    {
        int sampled = 0;
        int chunkVisits = 0;
        for (int chunkY = visibleMinY / TileChunk.Side; chunkY <= visibleMaxY / TileChunk.Side; chunkY++)
        {
            int chunkTileMinY = chunkY * TileChunk.Side;
            int chunkTileMaxY = Math.Min(_tilesHigh, chunkTileMinY + TileChunk.Side);
            for (int chunkX = visibleMinX / TileChunk.Side; chunkX <= visibleMaxX / TileChunk.Side; chunkX++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int chunkTileMinX = chunkX * TileChunk.Side;
                int chunkTileMaxX = Math.Min(_tilesWide, chunkTileMinX + TileChunk.Side);
                int tileMinX = Math.Max(visibleMinX, chunkTileMinX);
                int tileMaxX = Math.Min(visibleMaxX + 1, chunkTileMaxX);
                int tileMinY = Math.Max(visibleMinY, chunkTileMinY);
                int tileMaxY = Math.Min(visibleMaxY + 1, chunkTileMaxY);
                if (tileMinX >= tileMaxX || tileMinY >= tileMaxY) continue;

                TileChunk chunk = _tiles.GetChunk(chunkX, chunkY);
                chunkVisits++;
                for (int tileY = tileMinY; tileY < tileMaxY; tileY++)
                {
                    (int yStart, int yEnd) = ExactPixelRangeForTileRange(
                        tileY, tileY + 1, centerBaseY, zoom, heightPx);
                    if (yStart >= yEnd) continue;

                    int localY = tileY - chunkTileMinY;
                    for (int tileX = tileMinX; tileX < tileMaxX; tileX++)
                    {
                        (int xStart, int xEnd) = ExactPixelRangeForTileRange(
                            tileX, tileX + 1, centerBaseX, zoom, widthPx);
                        if (xStart >= xEnd) continue;

                        TileCell cell = chunk[tileX - chunkTileMinX, localY];
                        uint color = TerrainColorizer.ToRgbaWord(_terraMap.GetColor(tileX, tileY, cell));
                        sampled++;
                        for (int py = yStart; py < yEnd; py++)
                            pixels.Slice(py * widthPx + xStart, xEnd - xStart).Fill(color);
                    }
                }
            }
        }

        return (sampled, chunkVisits);
    }

    private (int Sampled, int ChunkVisits) RenderLowZoomSamples(
        Span<uint> pixels,
        int widthPx,
        int heightPx,
        double centerBaseX,
        double centerBaseY,
        double zoom,
        int visibleMinX,
        int visibleMinY,
        int visibleMaxX,
        int visibleMaxY,
        CancellationToken cancellationToken)
    {
        int firstChunkX = visibleMinX / TileChunk.Side;
        int firstChunkY = visibleMinY / TileChunk.Side;
        int chunkColumns = visibleMaxX / TileChunk.Side - firstChunkX + 1;
        int chunkRows = visibleMaxY / TileChunk.Side - firstChunkY + 1;
        var chunks = new TileChunk[chunkColumns * chunkRows];
        int chunkVisits = 0;
        for (int chunkY = firstChunkY; chunkY < firstChunkY + chunkRows; chunkY++)
        {
            for (int chunkX = firstChunkX; chunkX < firstChunkX + chunkColumns; chunkX++)
            {
                chunks[(chunkY - firstChunkY) * chunkColumns + chunkX - firstChunkX] =
                    _tiles.GetChunk(chunkX, chunkY);
                chunkVisits++;
            }
        }

        var tileXs = new int[widthPx];
        var tileYs = new int[heightPx];
        int validColumns = 0;
        int validRows = 0;
        for (int px = 0; px < widthPx; px++)
        {
            tileXs[px] = (int)Math.Floor((centerBaseX + (px + 0.5 - widthPx / 2.0) / zoom) / BaseTilePixels);
            if ((uint)tileXs[px] < (uint)_tilesWide) validColumns++;
        }
        for (int py = 0; py < heightPx; py++)
        {
            tileYs[py] = (int)Math.Floor((centerBaseY + (py + 0.5 - heightPx / 2.0) / zoom) / BaseTilePixels);
            if ((uint)tileYs[py] < (uint)_tilesHigh) validRows++;
        }

        int pixelCount = checked(widthPx * heightPx);
        uint[] words = ArrayPool<uint>.Shared.Rent(pixelCount);
        try
        {
            Span<uint> target = words.AsSpan(0, pixelCount);
            pixels.CopyTo(target);
            var parallelOptions = new ParallelOptions { CancellationToken = cancellationToken };
            Parallel.For(0, heightPx, parallelOptions, py =>
            {
                int tileY = tileYs[py];
                if ((uint)tileY >= (uint)_tilesHigh) return;
                int chunkRow = tileY >> 6;
                int localY = tileY & 63;
                int rowOffset = py * widthPx;
                for (int px = 0; px < widthPx; px++)
                {
                    int tileX = tileXs[px];
                    if ((uint)tileX >= (uint)_tilesWide) continue;
                    TileChunk chunk = chunks[(chunkRow - firstChunkY) * chunkColumns + (tileX >> 6) - firstChunkX];
                    words[rowOffset + px] = TerrainColorizer.ToRgbaWord(
                        _terraMap.GetColor(tileX, tileY, chunk[tileX & 63, localY]));
                }
            });
            target.CopyTo(pixels);
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(words);
        }

        return (validColumns * validRows, chunkVisits);
    }

    private static (int Start, int EndExclusive) ExactPixelRangeForTileRange(
        int tileMinInclusive, int tileMaxExclusive,
        double centerBase, double zoom, int viewportPixels)
    {
        double startDouble = viewportPixels / 2.0 + (tileMinInclusive * BaseTilePixels - centerBase) * zoom - 0.5;
        double endDouble = viewportPixels / 2.0 + (tileMaxExclusive * BaseTilePixels - centerBase) * zoom - 0.5;
        int start = Math.Clamp((int)Math.Ceiling(startDouble - 1e-9), 0, viewportPixels);
        int end = Math.Clamp((int)Math.Ceiling(endDouble - 1e-9), 0, viewportPixels);
        return end < start ? (start, start) : (start, end);
    }

    private static (int Start, int EndExclusive) PixelRangeForTileRange(
        int tileMinInclusive, int tileMaxExclusive,
        double centerBase, double zoom, int viewportPixels)
    {
        double startDouble = viewportPixels / 2.0 + (tileMinInclusive * BaseTilePixels - centerBase) * zoom - 0.5;
        double endDouble = viewportPixels / 2.0 + (tileMaxExclusive * BaseTilePixels - centerBase) * zoom - 0.5;
        int start = Math.Clamp((int)Math.Floor(startDouble), 0, viewportPixels);
        int end = Math.Clamp((int)Math.Ceiling(endDouble), 0, viewportPixels);
        return end < start ? (start, start) : (start, end);
    }

}
