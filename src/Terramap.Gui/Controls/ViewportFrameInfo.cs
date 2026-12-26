namespace Terramap.Gui.Controls;

public sealed record ViewportFrameInfo(
    int WidthPx,
    int HeightPx,
    double CenterTileX,
    double CenterTileY,
    double Zoom,
    double TilePixels,
    double FitZoom,
    double MaximumZoom,
    int VisibleTileMinX,
    int VisibleTileMinY,
    int VisibleTileMaxX,
    int VisibleTileMaxY,
    int VisibleTileColumns,
    int VisibleTileRows,
    long VisibleTileCount,
    int TilesSampled,
    int ChunkVisits,
    double FrameMilliseconds,
    bool IsFitZoom,
    bool TextureRenderingEnabled,
    int TexturedTileCells,
    int TexturedWallCells,
    int TextureFallbackCells);

/// <summary>Diagnostic timing for one frame that actually reached the WPF canvas.</summary>
public sealed record ViewportInteractionSample(
    long RequestId,
    double QueueMilliseconds,
    double RenderMilliseconds,
    double BitmapMilliseconds,
    double ApplyMilliseconds,
    double EndToEndMilliseconds,
    double IntervalSincePreviousPresentMilliseconds,
    double Zoom,
    int WidthPx,
    int HeightPx,
    int RenderScalePercent);
