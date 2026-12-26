namespace Terramap.Gui.Controls;

public sealed record ViewportHoverInfo(
    int TileX,
    int TileY,
    double FractionX,
    double FractionY);
