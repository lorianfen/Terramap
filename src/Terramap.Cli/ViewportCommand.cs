using System.Diagnostics;
using SkiaSharp;
using Terramap.Core.Catalogs;
using Terramap.Core.Model;
using Terramap.Core.Parser;
using Terramap.Rendering;

namespace Terramap.Cli;

internal static class ViewportCommand
{
    public static int Run(ReadOnlySpan<string> args)
    {
        string? worldPath = null;
        string? centerText = null;
        string? outputPath = null;
        string? colorsPath = null;
        int? width = null;
        int? height = null;
        int? zoom = null;
        int? panFrames = null;
        int? panDx = null;
        bool help = false;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    help = true;
                    break;
                case "--center":
                    centerText = CliArgs.Value(args, ref i, "--center");
                    break;
                case "--width":
                    width = CliArgs.Integer(CliArgs.Value(args, ref i, "--width"), "--width");
                    break;
                case "--height":
                    height = CliArgs.Integer(CliArgs.Value(args, ref i, "--height"), "--height");
                    break;
                case "--zoom":
                    zoom = CliArgs.Integer(CliArgs.Value(args, ref i, "--zoom"), "--zoom");
                    break;
                case "--output":
                    outputPath = CliArgs.Value(args, ref i, "--output");
                    break;
                case "--colors":
                    colorsPath = CliArgs.Value(args, ref i, "--colors");
                    break;
                case "--pan-frames":
                    panFrames = CliArgs.Integer(CliArgs.Value(args, ref i, "--pan-frames"), "--pan-frames");
                    break;
                case "--pan-dx":
                    panDx = CliArgs.Integer(CliArgs.Value(args, ref i, "--pan-dx"), "--pan-dx");
                    break;
                case "--scale":
                    throw new ArgumentException(
                        "The old --scale option is not accepted for viewport. Use --zoom " +
                        "(1..4; each tile is 16*zoom pixels).");
                default:
                    if (arg.StartsWith('-'))
                        throw new ArgumentException($"Unknown option: {arg}");
                    if (worldPath != null)
                        throw new ArgumentException($"Unexpected positional argument: {arg}");
                    worldPath = arg;
                    break;
            }
        }

        if (help)
        {
            PrintHelp();
            return ExitCodes.Success;
        }

        if (worldPath is null) throw new ArgumentException("viewport requires a .wld path");
        if (centerText is null) throw new ArgumentException("viewport requires --center X,Y (tile coordinates)");
        if (width is null) throw new ArgumentException("viewport requires --width W in pixels");
        if (height is null) throw new ArgumentException("viewport requires --height H in pixels");
        if (zoom is null) throw new ArgumentException("viewport requires --zoom 1..4");
        if (outputPath is null) throw new ArgumentException("viewport requires --output frame.png");
        if (width <= 0) throw new ArgumentException("--width must be positive");
        if (height <= 0) throw new ArgumentException("--height must be positive");
        if (zoom is < 1 or > 4) throw new ArgumentException("--zoom must be in 1..4");

        (int centerTileX, int centerTileY) = CliArgs.Coordinates(
            centerText, "--center expects integer tile coordinates in the form X,Y, for example 5000,1500");
        if (!string.Equals(Path.GetExtension(outputPath), ".png", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("viewport --output must be a .png file (viewport output is lossless PNG only)");
        if ((panFrames is null) != (panDx is null))
            throw new ArgumentException("--pan-frames and --pan-dx must be supplied together");
        if (panFrames is not null)
        {
            if (panFrames < 1) throw new ArgumentException("--pan-frames must be >= 1");
            if (panDx == 0) throw new ArgumentException("--pan-dx must be a non-zero integer screen-pixel delta");
        }

        string fullOutputPath = Path.GetFullPath(outputPath);
        string colorTablePath = CliArgs.DataPath(colorsPath, "tile-color-table.json");
        TileColorTable colors = TileColorTable.Load(colorTablePath);
        WorldDocument document = WorldFileReader.ReadFile(worldPath);
        TerraMapColorProfile terraMapProfile = TerraMapColorProfile.Load(Path.Combine(
            Path.GetDirectoryName(colorTablePath) ?? AppContext.BaseDirectory,
            "terramap-1.4.5-color-profile.json"));
        var terraMap = new TerraMapColorResolver(terraMapProfile, document.Header, document.Tiles);
        if ((uint)centerTileX >= (uint)document.Header.TilesWide ||
            (uint)centerTileY >= (uint)document.Header.TilesHigh)
        {
            throw new ArgumentException(
                $"--center {centerTileX},{centerTileY} is outside the world " +
                $"(0..{document.Header.TilesWide - 1}, 0..{document.Header.TilesHigh - 1})");
        }

        using var renderer = new ViewportRenderer(colors, document.Tiles, terraMap);
        SKImage image = renderer.RenderViewport(centerTileX, centerTileY, width.Value, height.Value, zoom.Value);
        ViewportRenderStats finalStats = renderer.LastStats!;
        double[]? panTimes = null;
        int panFullRedrawCount = 0;

        if (panFrames is not null)
        {
            int frames = panFrames.Value;
            int dx = panDx!.Value;
            panTimes = new double[frames];
            image.Dispose();
            image = null!;

            for (int i = 0; i < frames; i++)
            {
                long start = Stopwatch.GetTimestamp();
                SKImage next = renderer.PanBy(dx, 0);
                ViewportRenderStats frameStats = renderer.LastStats!;
                panTimes[i] = ElapsedMs(start, Stopwatch.GetTimestamp());
                if (frameStats.FullRedraw) panFullRedrawCount++;

                if (i == frames - 1)
                {
                    finalStats = frameStats;
                    image = next;
                }
                else
                {
                    next.Dispose();
                }
            }
        }

        try
        {
            AtomicFile.WritePng(image, fullOutputPath);
        }
        finally
        {
            image.Dispose();
        }

        int tilePixels = ViewportRenderer.BaseTilePixels * zoom.Value;
        Console.WriteLine(
            $"Wrote {fullOutputPath} ({finalStats.Width}x{finalStats.Height} PNG, zoom {zoom.Value}, " +
            $"tile {tilePixels}px, center ({centerTileX},{centerTileY}), origin ({finalStats.OriginX},{finalStats.OriginY})).");

        if (panTimes is null)
        {
            Console.WriteLine($"Viewport frame: fullRedraw={finalStats.FullRedraw}, overlapPixels={finalStats.BlittedPixels}, " +
                              $"dirtyPixels={finalStats.DirtyPixels}, tilesRendered={finalStats.TilesRendered}, " +
                              $"visibleTiles={finalStats.VisibleTileCount}, chunkVisits={finalStats.ChunkVisits}.");
        }
        else if (panFrames is int frameCount && panDx is int dxValue)
        {
            double[] sorted = (double[])panTimes.Clone();
            Array.Sort(sorted);
            Console.WriteLine(
            $"Pan sequence: frames={frameCount}, dx={dxValue} screen px/frame " +
                $"(|dx| >= width triggers full redraw={(Math.Abs(dxValue) >= width.Value ? "true" : "false")}); " +
                $"PanBy ms min={sorted[0]:F3} p50={Percentile(sorted, 0.50):F3} p95={Percentile(sorted, 0.95):F3} " +
                $"p99={Percentile(sorted, 0.99):F3} max={sorted[^1]:F3}; panFullRedrawFrames={panFullRedrawCount}/{frameCount}.");
            Console.WriteLine(
                $"Final frame: fullRedraw={finalStats.FullRedraw}, overlapPixels={finalStats.BlittedPixels}, " +
                $"dirtyPixels={finalStats.DirtyPixels}, tilesRendered={finalStats.TilesRendered}, " +
                $"visibleTiles={finalStats.VisibleTileCount}, chunkVisits={finalStats.ChunkVisits}.");
        }

        return ExitCodes.Success;
    }

    private static double ElapsedMs(long start, long end) =>
        (end - start) * 1000.0 / Stopwatch.Frequency;

    private static double Percentile(double[] sorted, double percentile)
    {
        int index = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: terrascope viewport <file.wld> --center X,Y --width W --height H --zoom S --output frame.png [options]");
        Console.WriteLine("  --center X,Y         tile coordinates; the viewport is centered on that tile's center");
        Console.WriteLine("  --width W            viewport width in pixels");
        Console.WriteLine("  --height H           viewport height in pixels");
        Console.WriteLine("  --zoom S             integer 1..4; tile = 16*zoom px (zoom 2 => 32 px per tile)");
        Console.WriteLine("                       this is NOT export --pixels-per-tile (2 = 2px per tile)");
        Console.WriteLine("  --output frame.png   single-frame PNG output (lossless only; other formats rejected)");
        Console.WriteLine("  --pan-frames N       optional pan sequence: after the first frame call PanBy N times; only the final frame is saved");
        Console.WriteLine("  --pan-dx D           screen-pixel delta per PanBy call; must be paired with --pan-frames, D must be non-zero");
        Console.WriteLine("                       unit: screen pixels, NOT tiles; |D| >= width triggers a full-frame redraw");
        Console.WriteLine("  --colors <json>      replace presentation JSON (legend/markers); terrain is always TerraMap dynamic");
        Console.WriteLine();
        Console.WriteLine("PanBy moves the viewport right for positive D; existing pixels are overlap-blitted and only new strips redraw.");
        Console.WriteLine("Old --scale is not accepted. Exit 2 is returned for this and other usage/argument errors.");
        Console.WriteLine();
        ExitCodes.PrintTable();
    }
}
