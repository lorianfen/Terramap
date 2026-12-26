using System.Globalization;

namespace Terramap.Core.Catalogs;

/// <summary>Helpers for Terramap's #AARRGGBB colors stored as little uint values.</summary>
public static class Argb
{
    public static uint Parse(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidDataException($"{field}: missing ARGB color");

        string raw = text.Trim();
        if (raw.StartsWith('#')) raw = raw[1..];
        if (raw.Length == 6) raw = "FF" + raw; // convenience: opaque #RRGGBB
        if (raw.Length != 8 || !uint.TryParse(raw, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint value))
            throw new InvalidDataException($"{field}: expected #AARRGGBB, found '{text}'");
        return value;
    }

    public static string ToHex(uint argb) => $"#{argb:X8}";

    public static byte Alpha(uint argb) => (byte)(argb >> 24);
    public static byte Red(uint argb) => (byte)(argb >> 16);
    public static byte Green(uint argb) => (byte)(argb >> 8);
    public static byte Blue(uint argb) => (byte)argb;

    public static uint Pack(byte alpha, byte red, byte green, byte blue) =>
        ((uint)alpha << 24) | ((uint)red << 16) | ((uint)green << 8) | blue;

    /// <summary>Straight-alpha src-over compositing. Inputs/output are #AARRGGBB.</summary>
    public static uint Over(uint source, uint destination)
    {
        uint sourceAlpha = Alpha(source);
        if (sourceAlpha == 0) return destination;
        if (sourceAlpha == 255) return source;

        uint destinationAlpha = Alpha(destination);
        if (destinationAlpha == 255)
        {
            uint inverse = 255 - sourceAlpha;
            return Pack(
                255,
                (byte)((Red(source) * sourceAlpha + Red(destination) * inverse + 127) / 255),
                (byte)((Green(source) * sourceAlpha + Green(destination) * inverse + 127) / 255),
                (byte)((Blue(source) * sourceAlpha + Blue(destination) * inverse + 127) / 255));
        }

        double sa = sourceAlpha / 255.0;
        double da = destinationAlpha / 255.0;
        double outA = sa + da * (1.0 - sa);
        if (outA <= 0.0) return 0;

        byte Channel(byte s, byte d) => (byte)Math.Clamp(
            Math.Round((s * sa + d * da * (1.0 - sa)) / outA), 0, 255);

        return Pack(
            (byte)Math.Clamp(Math.Round(outA * 255.0), 0, 255),
            Channel(Red(source), Red(destination)),
            Channel(Green(source), Green(destination)),
            Channel(Blue(source), Blue(destination)));
    }

    public static uint Lerp(uint from, uint to, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        byte Blend(byte a, byte b) => (byte)Math.Clamp(Math.Round(a + (b - a) * t), 0, 255);
        return Pack(
            Blend(Alpha(from), Alpha(to)),
            Blend(Red(from), Red(to)),
            Blend(Green(from), Green(to)),
            Blend(Blue(from), Blue(to)));
    }
}

