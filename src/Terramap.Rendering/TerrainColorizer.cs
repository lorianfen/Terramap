using SkiaSharp;
using Terramap.Core.Catalogs;

namespace Terramap.Rendering;

/// <summary>Small shared conversion helper; terrain colors come only from TerraMapColorResolver.</summary>
internal static class TerrainColorizer
{
    public static SKColor ToSkColor(uint argb) =>
        new(Argb.Red(argb), Argb.Green(argb), Argb.Blue(argb), Argb.Alpha(argb));

    /// <summary>ARGB (0xAARRGGBB) to the little-endian RGBA8888 word in SKBitmap memory.</summary>
    public static uint ToRgbaWord(uint argb) =>
        (argb & 0xFF000000u) | ((argb & 0x000000FFu) << 16) |
        (argb & 0x0000FF00u) | ((argb >> 16) & 0x000000FFu);
}
