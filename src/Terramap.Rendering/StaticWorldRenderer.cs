using SkiaSharp;
using System.Runtime.InteropServices;
using Terramap.Core.Catalogs;
using Terramap.Core.Model;

namespace Terramap.Rendering;

public sealed class WorldMapRenderResult : IDisposable
{
    internal WorldMapRenderResult(
        SKBitmap bitmap,
        int scale,
        int width,
        int height,
        int mapPixelWidth,
        int mapPixelHeight)
    {
        Bitmap = bitmap;
        Scale = scale;
        Width = width;
        Height = height;
        MapPixelWidth = mapPixelWidth;
        MapPixelHeight = mapPixelHeight;
    }

    public SKBitmap Bitmap { get; }
    public int Scale { get; }
    public int Width { get; }
    public int Height { get; }
    public int MapPixelWidth { get; }
    public int MapPixelHeight { get; }

    public void Dispose() => Bitmap.Dispose();
}

/// <summary>
/// Static map renderer. Stage 14 renders terrain only: no marker overlay,
/// legend band, legend text or ore-choice note is composed into the PNG.
/// </summary>
public sealed class StaticWorldRenderer
{
    public WorldMapRenderResult Render(
        WorldDocument world,
        int scale,
        TerraMapColorProfile terraMapProfile)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (scale is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(scale), scale, "Static export supports scale 1 or 2.");
        ArgumentNullException.ThrowIfNull(terraMapProfile);
        var terraMap = new TerraMapColorResolver(terraMapProfile, world.Header, world.Tiles);

        int mapPixelWidth = checked(world.Header.TilesWide * scale);
        int mapPixelHeight = checked(world.Header.TilesHigh * scale);
        var info = new SKImageInfo(mapPixelWidth, mapPixelHeight, SKColorType.Rgba8888, SKAlphaType.Opaque);
        var bitmap = new SKBitmap(info);
        try
        {
            if (bitmap.RowBytes != mapPixelWidth * 4)
                throw new InvalidOperationException("The SKBitmap row stride is not tightly packed RGBA8888.");
            FillTerrain(bitmap, world, scale, terraMap);
            bitmap.NotifyPixelsChanged();
            return new WorldMapRenderResult(
                bitmap, scale, mapPixelWidth, mapPixelHeight, mapPixelWidth, mapPixelHeight);
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void FillTerrain(
        SKBitmap bitmap,
        WorldDocument world,
        int scale,
        TerraMapColorResolver terraMap)
    {
        int width = world.Header.TilesWide;
        int height = world.Header.TilesHigh;

        void FillChunkRow(int chunkY)
        {
            // Each chunk row writes disjoint bitmap rows, so chunk-row bands are
            // independent. GetPixelSpan is obtained per worker; no span crosses
            // a Parallel.For closure.
            Span<uint> pixels = MemoryMarshal.Cast<byte, uint>(bitmap.GetPixelSpan());
            int pixelStride = bitmap.RowBytes / 4;
            int rows = Math.Min(TileChunk.Side, height - chunkY * TileChunk.Side);
            for (int chunkX = 0; chunkX < world.Tiles.ChunkCountX; chunkX++)
            {
                int columns = Math.Min(TileChunk.Side, width - chunkX * TileChunk.Side);
                TileChunk chunk = world.Tiles.GetChunk(chunkX, chunkY);
                for (int localY = 0; localY < rows; localY++)
                {
                    int worldY = chunkY * TileChunk.Side + localY;
                    for (int localX = 0; localX < columns; localX++)
                    {
                        TileCell cell = chunk[localX, localY];
                        int worldX = chunkX * TileChunk.Side + localX;
                        uint color = TerrainColorizer.ToRgbaWord(terraMap.GetColor(worldX, worldY, cell));
                        int destX = worldX * scale;
                        int destY = worldY * scale;
                        for (int sy = 0; sy < scale; sy++)
                            pixels.Slice((destY + sy) * pixelStride + destX, scale).Fill(color);
                    }
                }
            }
        }

        // Traverse chunk-major so each TileChunk is decoded once. The terrain
        // stack is built bottom-up: sky, liquid (alpha), wall, foreground tile.
        // This produces the agreed top-down priority Tile -> Wall -> Liquid -> Sky.
        int chunkRows = world.Tiles.ChunkCountY;
        if (chunkRows >= 4 && Environment.ProcessorCount > 1 &&
            Environment.GetEnvironmentVariable("TERRAMAP_STATIC_SERIAL") != "1")
            Parallel.For(0, chunkRows, FillChunkRow);
        else
            for (int chunkY = 0; chunkY < chunkRows; chunkY++) FillChunkRow(chunkY);
    }
}
