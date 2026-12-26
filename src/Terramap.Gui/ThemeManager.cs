using System.Windows;
using System.Windows.Media;

namespace Terramap.Gui;

/// <summary>
/// Keeps the Fluent light surfaces fixed while taking the user's Windows 10
/// accent colour. Only brushes are replaced; no Windows 11-only Mica or
/// Acrylic APIs are used.
/// </summary>
internal static class ThemeManager
{
    private static readonly Color DefaultAccent = Color.FromRgb(0, 120, 212);
    private const string EmbeddedFontFamilyName = "KingHwaOldSong";
    private const string FallbackFontFamilyName = "Microsoft YaHei UI";

    public static Color Accent { get; private set; } = DefaultAccent;
    public static bool FontFallbackInUse { get; private set; }
    public static string ActiveFontFamilyName { get; private set; } = FallbackFontFamilyName;

    public static void Initialize()
    {
        Color accent = SystemParameters.WindowGlassColor;
        if (accent.A == 0) accent = DefaultAccent;
        accent = Color.FromRgb(accent.R, accent.G, accent.B);
        Accent = accent;

        Color foreground = RelativeLuminance(accent) > 0.46 ? Colors.Black : Colors.White;
        SetBrush("Brush.Accent", accent);
        SetBrush("Brush.AccentHover", Blend(accent, Colors.White, 0.12));
        SetBrush("Brush.AccentPressed", Blend(accent, Colors.Black, 0.12));
        SetBrush("Brush.AccentForeground", foreground);
        SetBrush("Brush.AccentSoft", Color.FromArgb(30, accent.R, accent.G, accent.B));
        SetBrush("Brush.AccentSoftHover", Color.FromArgb(61, accent.R, accent.G, accent.B));
        SetBrush("Brush.AccentSoftPressed", Color.FromArgb(82, accent.R, accent.G, accent.B));
        SetBrush("Brush.AccentBorder", Color.FromArgb(120, accent.R, accent.G, accent.B));
        // Keep the 1-DIP border visibly separate from the button fill for both
        // a dark and a light user accent; an always-darker blend disappears on
        // the former (this machine's accent is nearly black).
        SetBrush("Brush.AccentBorderStrong",
            RelativeLuminance(accent) < 0.18
                ? Blend(accent, Colors.White, 0.42)
                : Blend(accent, Colors.Black, 0.35));
        SetBrush("Brush.FocusRing",
            RelativeLuminance(accent) > 0.45 ? Blend(accent, Colors.Black, 0.55) : accent);

        InitializeFont();
    }

    private static void InitializeFont()
    {
        FontFamily? embedded = LoadEmbeddedFont();
        FontFallbackInUse = embedded is null;
        FontFamily family = embedded ?? new FontFamily(FallbackFontFamilyName);
        Application.Current.Resources["AppFontFamily"] = family;
        ActiveFontFamilyName = FontFallbackInUse ? FallbackFontFamilyName : EmbeddedFontFamilyName;
    }

    private static FontFamily? LoadEmbeddedFont()
    {
        if (string.Equals(Environment.GetEnvironmentVariable("TERRAMAP_FORCE_FONT_FALLBACK"), "1", StringComparison.Ordinal))
            return null;

        try
        {
            var resourceUri = new Uri(
                "pack://application:,,,/Terramap.Gui;component/Assets/Fonts/KingHwaOldSong.ttf",
                UriKind.Absolute);
            var resource = Application.GetResourceStream(resourceUri);
            if (resource is null) return null;
            using (resource.Stream)
            {
                if (resource.Stream.Length == 0) return null;
            }

            var candidate = new FontFamily(
                new Uri("pack://application:,,,/"), "./Assets/Fonts/#KingHwaOldSong");
            foreach (Typeface typeface in candidate.GetTypefaces())
            {
                if (!typeface.TryGetGlyphTypeface(out GlyphTypeface? glyph)) continue;
                foreach (string familyName in glyph.FamilyNames.Values)
                {
                    if (string.Equals(familyName, EmbeddedFontFamilyName, StringComparison.OrdinalIgnoreCase) ||
                        familyName.Contains("京華老宋", StringComparison.Ordinal))
                        return candidate;
                }
            }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Debug.WriteLine($"Embedded font could not be loaded: {exception}");
        }

        return null;
    }

    private static void SetBrush(string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        Application.Current.Resources[key] = brush;
    }

    private static Color Blend(Color from, Color to, double amount)
    {
        return Color.FromRgb(
            (byte)Math.Round(from.R + (to.R - from.R) * amount),
            (byte)Math.Round(from.G + (to.G - from.G) * amount),
            (byte)Math.Round(from.B + (to.B - from.B) * amount));
    }

    private static double RelativeLuminance(Color color)
    {
        static double Linear(byte channel)
        {
            double s = channel / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }
}
