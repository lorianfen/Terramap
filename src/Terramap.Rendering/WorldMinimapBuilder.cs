using Terramap.Core.Model;

namespace Terramap.Rendering;

public sealed record WorldMinimapBitmap(int Width, int Height, byte[] Bgra32);

/// <summary>
/// Builds a tiny, static overview from tile-center samples using the same
/// TerraMap dynamic colour resolver as the main viewport. This is not a
/// viewport renderer; it is computed once per loaded world.
/// </summary>
public static class WorldMinimapBuilder
{
    public const int DefaultWidth = 260;
    public const int MinWidth = 64;
    public const int MaxWidth = 512;

    public static WorldMinimapBitmap Build(
        WorldDocument document, TerraMapColorResolver resolver, int targetWidth = DefaultWidth)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(resolver);
        int width = Math.Clamp(targetWidth, MinWidth, MaxWidth);
        int worldWidth = document.Tiles.Width;
        int worldHeight = document.Tiles.Height;
        int height = Math.Clamp(
            (int)Math.Round(width * worldHeight / (double)worldWidth, MidpointRounding.AwayFromZero),
            1, MaxWidth);
        var pixels = new byte[checked(width * height * 4)];

        for (int y = 0; y < height; y++)
        {
            int tileY = Math.Min(worldHeight - 1,
                (int)Math.Floor((y + 0.5) * worldHeight / height));
            for (int x = 0; x < width; x++)
            {
                int tileX = Math.Min(worldWidth - 1,
                    (int)Math.Floor((x + 0.5) * worldWidth / width));
                uint argb = resolver.GetColor(tileX, tileY);
                int offset = (y * width + x) * 4;
                pixels[offset] = (byte)argb;
                pixels[offset + 1] = (byte)(argb >> 8);
                pixels[offset + 2] = (byte)(argb >> 16);
                pixels[offset + 3] = (byte)(argb >> 24);
            }
        }

        return new WorldMinimapBitmap(width, height, pixels);
    }
}
