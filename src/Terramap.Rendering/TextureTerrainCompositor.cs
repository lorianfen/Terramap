using System.Runtime.CompilerServices;
using Terramap.Core.Model;
using Terramap.Rendering.Textures;

namespace Terramap.Rendering;

internal readonly record struct TextureCompositionResult(
    int TexturedTileCells,
    int TexturedWallCells,
    int FallbackCells);

/// <summary>
/// Stage7B texture renderer for the GUI continuous viewport. The pass order
/// and framing follow terramap.cc's textureLoader: sky/layers → walls → liquids
/// → tiles/decorations. It uses installed XNB sheets, nearest-neighbor sampling,
/// the companion tile/wall same/blend framing tables, slopes (shape clipping),
/// anchored texture grids, paint tint and echo/actuated alpha. Missing sheets
/// fall back to the TerraMap dynamic colors.
/// </summary>
internal static class TextureTerrainCompositor
{
    private readonly record struct PendingDecoration(
        int X, int Y, TextureDecoration Decoration, int PaintId, byte ExtraAlpha);

    public static TextureCompositionResult Composite(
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
        IChunkSource tiles,
        TerraMapColorResolver terraMap,
        TerrariaTextureSet textures,
        CancellationToken cancellationToken)
    {
        TileTextureMetadata metadata = textures.Metadata;
        const int border = 3;
        using TextureTileWindow window = TextureTileWindow.Build(
            tiles, visibleMinX - border, visibleMinY - border,
            visibleMaxX + border, visibleMaxY + border);
        var framing = new TerramapTextureFraming(
            metadata, window, terraMap.FrameImportant, textures.FramingWorkspace);
        double tilePixels = 16.0 * zoom;

        FillSky(pixels, widthPx, heightPx, centerBaseY, zoom, tiles.Height, terraMap);

        int texturedTiles = 0;
        int texturedWalls = 0;
        int fallbackCells = 0;
        // Pass order matters for overlapping 2x2 wall seams and anchored tiles.
        for (int tileX = visibleMinX; tileX <= visibleMaxX; tileX++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double tileLeft = widthPx / 2.0 + (tileX * 16.0 - centerBaseX) * zoom;
            for (int tileY = visibleMinY; tileY <= visibleMaxY; tileY++)
            {
                TileCell cell = window.CellAt(tileX, tileY);
                if (cell.WallId == 0) continue;
                double tileTop = heightPx / 2.0 + (tileY * 16.0 - centerBaseY) * zoom;
                if (!framing.TryResolveWall(tileX, tileY, cell.WallId, out TextureFrame wallFrame) ||
                    !textures.TryGetWallSliceAt(cell.WallId, wallFrame.SourceX, wallFrame.SourceY,
                        wallFrame.Width, wallFrame.Height, out TextureSlice wallSlice))
                {
                    fallbackCells++;
                    TileCell wallBelow = cell;
                    wallBelow.Flags &= ~(TileFlags.Active | TileFlags.Inactive);
                    FillTileRect(pixels, widthPx, heightPx, tileX, tileY, centerBaseX, centerBaseY, zoom,
                        TerrainColorizer.ToRgbaWord(terraMap.GetColor(tileX, tileY, wallBelow)));
                    continue;
                }
                DrawSprite(pixels, widthPx, heightPx,
                    tileLeft + wallFrame.OffsetX * zoom, tileTop + wallFrame.OffsetY * zoom,
                    wallFrame.Width * zoom, wallFrame.Height * zoom,
                    wallSlice, cell.WallPaint, terraMap.Profile.PaintColors,
                    (cell.Effects & TileEffects.EchoWall) != 0 ? (byte)51 : (byte)255,
                    shape: 0, shapeLeft: 0, shapeTop: 0, shapeSize: 0);
                texturedWalls++;
            }
        }

        // terramap.cc draws liquids after walls with globalAlpha 0.65. The
        // texture is the optional enhancement; missing sheets use the dynamic
        // liquid color. The height is limited to LiquidAmount/255.
        for (int tileX = visibleMinX; tileX <= visibleMaxX; tileX++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double tileLeft = widthPx / 2.0 + (tileX * 16.0 - centerBaseX) * zoom;
            for (int tileY = visibleMinY; tileY <= visibleMaxY; tileY++)
            {
                TileCell cell = window.CellAt(tileX, tileY);
                if (cell.Liquid == LiquidKind.None || cell.LiquidAmount == 0) continue;
                double tileTop = heightPx / 2.0 + (tileY * 16.0 - centerBaseY) * zoom;
                string? liquidName = cell.Liquid switch
                {
                    LiquidKind.Water => "Liquid_0",
                    LiquidKind.Lava => "Liquid_1",
                    LiquidKind.Honey => "Liquid_11",
                    LiquidKind.Shimmer => "Liquid_14",
                    _ => null,
                };
                double amount = cell.LiquidAmount / 255.0;
                if (liquidName is not null &&
                    textures.TryGetNamedSlice(liquidName, 0, 0, 16, 16, out TextureSlice liquidSlice))
                {
                    DrawSprite(pixels, widthPx, heightPx,
                        tileLeft, tileTop + tilePixels * (1.0 - amount),
                        tilePixels, tilePixels * amount,
                        liquidSlice, paintId: 0, terraMap.Profile.PaintColors, extraAlpha: 166,
                        shape: 0, shapeLeft: 0, shapeTop: 0, shapeSize: 0);
                }
                else
                {
                    fallbackCells++;
                    FillTileRect(pixels, widthPx, heightPx, tileX, tileY, centerBaseX, centerBaseY, zoom,
                        TerrainColorizer.ToRgbaWord(terraMap.GetColor(tileX, tileY, cell)));
                }
            }
        }

        var decorations = new List<PendingDecoration>();
        for (int tileX = visibleMinX; tileX <= visibleMaxX; tileX++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            double tileLeft = widthPx / 2.0 + (tileX * 16.0 - centerBaseX) * zoom;
            for (int tileY = visibleMinY; tileY <= visibleMaxY; tileY++)
            {
                TileCell cell = window.CellAt(tileX, tileY);
                bool present = cell.IsActive || (cell.Flags & TileFlags.Inactive) != 0;
                if (!present) continue;
                double tileTop = heightPx / 2.0 + (tileY * 16.0 - centerBaseY) * zoom;
                byte alpha = (cell.Effects & TileEffects.EchoBlock) != 0
                    ? (byte)51
                    : (cell.Flags & TileFlags.Inactive) != 0 ? (byte)115 : (byte)255;
                if (framing.TryGetDecoration(tileX, tileY, out TextureDecoration decoration))
                {
                    // The canopy/branch replaces the tile sheet for tree-top
                    // cells and is drawn only after the whole tile pass.
                    decorations.Add(new PendingDecoration(tileX, tileY, decoration, cell.TilePaint, alpha));
                    continue;
                }
                if (!framing.TryResolveTile(tileX, tileY, out TextureFrame frame) ||
                    !textures.TryGetTileSliceAt(cell.TileId, frame.SourceX, frame.SourceY,
                        frame.Width, frame.Height, out TextureSlice tileSlice))
                {
                    fallbackCells++;
                    FillTileRect(pixels, widthPx, heightPx, tileX, tileY, centerBaseX, centerBaseY, zoom,
                        TerrainColorizer.ToRgbaWord(terraMap.GetColor(tileX, tileY, cell)));
                    continue;
                }
                int shape = !framing.IsImportant(cell.TileId) && cell.Shape is >= 1 and <= 5
                    ? cell.Shape : 0;
                DrawSprite(pixels, widthPx, heightPx,
                    tileLeft + frame.OffsetX * zoom, tileTop + frame.OffsetY * zoom,
                    frame.Width * zoom, frame.Height * zoom,
                    tileSlice, cell.TilePaint, terraMap.Profile.PaintColors, alpha,
                    shape, tileLeft, tileTop, tilePixels);
                texturedTiles++;
            }
        }

        foreach (PendingDecoration item in decorations)
        {
            TextureDecoration decoration = item.Decoration;
            if (!textures.TryGetNamedSlice(decoration.TextureName,
                    decoration.SourceX, decoration.SourceY, decoration.Width, decoration.Height,
                    out TextureSlice decorationSlice))
            {
                fallbackCells++;
                continue;
            }
            double tileLeft = widthPx / 2.0 + (item.X * 16.0 - centerBaseX) * zoom;
            double tileTop = heightPx / 2.0 + (item.Y * 16.0 - centerBaseY) * zoom;
            DrawSprite(pixels, widthPx, heightPx,
                tileLeft + decoration.OffsetX * zoom, tileTop + decoration.OffsetY * zoom,
                decoration.Width * zoom, decoration.Height * zoom,
                decorationSlice, item.PaintId, terraMap.Profile.PaintColors, item.ExtraAlpha,
                shape: 0, shapeLeft: 0, shapeTop: 0, shapeSize: 0);
            texturedTiles++;
        }

        return new TextureCompositionResult(texturedTiles, texturedWalls, fallbackCells);
    }

    private static void FillSky(
        Span<uint> pixels, int widthPx, int heightPx, double centerBaseY, double zoom,
        int worldHeight, TerraMapColorResolver terraMap)
    {
        for (int py = 0; py < heightPx; py++)
        {
            double tileY = (centerBaseY + (py + 0.5 - heightPx / 2.0) / zoom) / 16.0;
            int row = Math.Clamp((int)Math.Floor(tileY), 0, Math.Max(0, worldHeight - 1));
            pixels.Slice(py * widthPx, widthPx).Fill(TerrainColorizer.ToRgbaWord(terraMap.GetSkyColor(row)));
        }
    }

    private static void FillTileRect(
        Span<uint> pixels, int widthPx, int heightPx, int tileX, int tileY,
        double centerBaseX, double centerBaseY, double zoom, uint color)
    {
        (int xStart, int xEnd) = ExactPixelRangeForTileRange(tileX, tileX + 1, centerBaseX, zoom, widthPx);
        (int yStart, int yEnd) = ExactPixelRangeForTileRange(tileY, tileY + 1, centerBaseY, zoom, heightPx);
        for (int py = yStart; py < yEnd; py++)
            pixels.Slice(py * widthPx + xStart, xEnd - xStart).Fill(color);
    }

    private static void DrawSprite(
        Span<uint> pixels, int widthPx, int heightPx,
        double destLeft, double destTop, double destWidth, double destHeight,
        TextureSlice slice, int paintId, uint[] paintColors, byte extraAlpha,
        int shape, double shapeLeft, double shapeTop, double shapeSize)
    {
        if (destWidth <= 0 || destHeight <= 0 || extraAlpha == 0) return;
        int xStart = Math.Max(0, (int)Math.Floor(destLeft));
        int xEnd = Math.Min(widthPx, (int)Math.Ceiling(destLeft + destWidth));
        int yStart = Math.Max(0, (int)Math.Floor(destTop));
        int yEnd = Math.Min(heightPx, (int)Math.Ceiling(destTop + destHeight));
        if (xStart >= xEnd || yStart >= yEnd) return;

        byte[] rgba = slice.Texture.Rgba;
        int imageWidth = slice.Texture.Width;
        bool tint = paintId > 0 && paintId != 31 && (uint)paintId < (uint)paintColors.Length;
        int tintR = 0;
        int tintG = 0;
        int tintB = 0;
        double tintAmount = 0.8;
        if (tint)
        {
            uint paint = paintColors[paintId];
            tintR = (int)((paint >> 16) & 0xFF);
            tintG = (int)((paint >> 8) & 0xFF);
            tintB = (int)(paint & 0xFF);
            tintAmount = paintId > 12 && paintId < 25 ? 1.0 : 0.8;
        }
        double inverseWidth = 1.0 / destWidth;
        double inverseHeight = 1.0 / destHeight;
        int spanWidth = xEnd - xStart;
        Span<int> sourceXs = spanWidth <= 1024 ? stackalloc int[spanWidth] : new int[spanWidth];
        for (int i = 0; i < spanWidth; i++)
            sourceXs[i] = slice.X + Math.Clamp(
                (int)((xStart + i + 0.5 - destLeft) * inverseWidth * slice.Width),
                0, slice.Width - 1);

        // Most terrain cells are unpainted, fully opaque and not slopes.
        // Keep that path free of per-pixel tint/shape branches; the general
        // path below handles paint, echo/actuated alpha and clipped shapes.
        if (!tint && extraAlpha == 255 && shape == 0)
        {
            ref byte rgbaBase = ref rgba[0];
            for (int py = yStart; py < yEnd; py++)
            {
                double fractionY = (py + 0.5 - destTop) * inverseHeight;
                int sy = slice.Y + Math.Clamp((int)(fractionY * slice.Height), 0, slice.Height - 1);
                int sourceRow = sy * imageWidth;
                ref uint rowBase = ref pixels[py * widthPx + xStart];
                for (int i = 0; i < spanWidth; i++)
                {
                    int source = (sourceRow + sourceXs[i]) * 4;
                    int alpha = Unsafe.Add(ref rgbaBase, source + 3);
                    if (alpha == 0) continue;
                    int red = Unsafe.Add(ref rgbaBase, source);
                    int green = Unsafe.Add(ref rgbaBase, source + 1);
                    int blue = Unsafe.Add(ref rgbaBase, source + 2);
                    ref uint destination = ref Unsafe.Add(ref rowBase, i);
                    if (alpha == 255)
                    {
                        destination = 0xFF000000u | ((uint)blue << 16) | ((uint)green << 8) | (uint)red;
                        continue;
                    }
                    uint inverse = (uint)(255 - alpha);
                    uint destRed = destination & 0xFF;
                    uint destGreen = (destination >> 8) & 0xFF;
                    uint destBlue = (destination >> 16) & 0xFF;
                    uint outRed = (uint)red + (destRed * inverse + 127) / 255;
                    uint outGreen = (uint)green + (destGreen * inverse + 127) / 255;
                    uint outBlue = (uint)blue + (destBlue * inverse + 127) / 255;
                    if (outRed > 255) outRed = 255;
                    if (outGreen > 255) outGreen = 255;
                    if (outBlue > 255) outBlue = 255;
                    destination = 0xFF000000u | (outBlue << 16) | (outGreen << 8) | outRed;
                }
            }
            return;
        }

        for (int py = yStart; py < yEnd; py++)
        {
            double fractionY = (py + 0.5 - destTop) * inverseHeight;
            int sy = slice.Y + Math.Clamp((int)(fractionY * slice.Height), 0, slice.Height - 1);
            int sourceRow = sy * imageWidth;
            double localY = shape != 0 ? (py + 0.5 - shapeTop) / shapeSize : 0;
            int rowStart = py * widthPx + xStart;
            for (int i = 0; i < spanWidth; i++)
            {
                if (shape != 0 &&
                    !ShapeCovers(shape, (xStart + i + 0.5 - shapeLeft) / shapeSize, localY)) continue;
                int source = (sourceRow + sourceXs[i]) * 4;
                int alpha = rgba[source + 3];
                if (alpha == 0) continue;
                int red = rgba[source];
                int green = rgba[source + 1];
                int blue = rgba[source + 2];
                if (tint)
                {
                    if (paintId == 30)
                    {
                        red = alpha - red;
                        green = alpha - green;
                        blue = alpha - blue;
                    }
                    else
                    {
                        int peak = Math.Max(red, Math.Max(green, blue));
                        double old = 1.0 - tintAmount;
                        red = (int)Math.Round(red * old + peak * tintR / 255.0 * tintAmount);
                        green = (int)Math.Round(green * old + peak * tintG / 255.0 * tintAmount);
                        blue = (int)Math.Round(blue * old + peak * tintB / 255.0 * tintAmount);
                    }
                }
                if (extraAlpha != 255)
                {
                    alpha = (alpha * extraAlpha + 127) / 255;
                    red = (red * extraAlpha + 127) / 255;
                    green = (green * extraAlpha + 127) / 255;
                    blue = (blue * extraAlpha + 127) / 255;
                }
                if (alpha == 0) continue;
                ref uint destination = ref pixels[rowStart + i];
                if (alpha == 255)
                {
                    destination = 0xFF000000u | ((uint)blue << 16) | ((uint)green << 8) | (uint)red;
                }
                else
                {
                    uint inverse = (uint)(255 - alpha);
                    uint destRed = destination & 0xFF;
                    uint destGreen = (destination >> 8) & 0xFF;
                    uint destBlue = (destination >> 16) & 0xFF;
                    uint outRed = (uint)Math.Min(255, red + ((destRed * inverse + 127) / 255));
                    uint outGreen = (uint)Math.Min(255, green + ((destGreen * inverse + 127) / 255));
                    uint outBlue = (uint)Math.Min(255, blue + ((destBlue * inverse + 127) / 255));
                    destination = 0xFF000000u | (outBlue << 16) | (outGreen << 8) | outRed;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool ShapeCovers(int shape, double u, double v)
    {
        return shape switch
        {
            1 => v >= 0.5,
            2 => u <= v,
            3 => u + v >= 1.0,
            4 => u + v <= 1.0,
            5 => u >= v,
            _ => true,
        };
    }

    private static (int Start, int EndExclusive) ExactPixelRangeForTileRange(
        int tileMinInclusive, int tileMaxExclusive,
        double centerBase, double zoom, int viewportPixels)
    {
        double startDouble = viewportPixels / 2.0 + (tileMinInclusive * 16.0 - centerBase) * zoom - 0.5;
        double endDouble = viewportPixels / 2.0 + (tileMaxExclusive * 16.0 - centerBase) * zoom - 0.5;
        int start = Math.Clamp((int)Math.Ceiling(startDouble - 1e-9), 0, viewportPixels);
        int end = Math.Clamp((int)Math.Ceiling(endDouble - 1e-9), 0, viewportPixels);
        return end < start ? (start, start) : (start, end);
    }
}
