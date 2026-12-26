using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Terramap.Core.Catalogs;
using Terramap.Core.Items;
using Terramap.Core.Model;
using Terramap.Core.Ores;
using Terramap.Core.Parser;
using Terramap.Rendering;

namespace Terramap.Benchmarks;

/// <summary>
/// M2 steady-state measurement of the continuous GUI renderer. Timing covers
/// ContinuousViewportRenderer.Render only (not BitmapSource conversion).
/// </summary>
internal static class ContinuousViewportBenchmark
{
    private const double ZoomP95TargetMs = 16.0;
    private const double FitP95TargetMs = 33.0;
    private const double ColdTargetMs = 1000.0;

    public static int Run(string[] args)
    {
        try
        {
            Options options = Options.Parse(args);
            if (options.Help)
            {
                PrintHelp();
                return 0;
            }
            if (string.IsNullOrWhiteSpace(options.World))
                throw new ArgumentException("--world PATH is required.");

            string colorTablePath = options.Colors ?? FindColorTable();
            TileColorTable colors = TileColorTable.Load(colorTablePath);
            TerraMapColorProfile profile = TerraMapColorProfile.Load(Path.Combine(
                Path.GetDirectoryName(Path.GetFullPath(colorTablePath))!, "terramap-1.4.5-color-profile.json"));
            long worldStart = Stopwatch.GetTimestamp();
            WorldDocument document = WorldFileReader.ReadFile(options.World, maxCachedChunks: 100_000);
            double loadMs = ElapsedMs(worldStart);
            var oreCatalog = OreCatalog.Load(Path.Combine(Path.GetDirectoryName(ResolveColorTable(options.Colors))!, "ore-catalog.json"));
            var locator = new ItemLocator(colors, oreCatalog, new UnconfirmedOreWorldPolicy());
            long markerStart = Stopwatch.GetTimestamp();
            ItemLocationResult location = locator.Locate(document);
            double markerMs = ElapsedMs(markerStart);
            var resolver = new TerraMapColorResolver(profile, document.Header, document.Tiles);
            var renderer = new ContinuousViewportRenderer(colors, document.Tiles, resolver);
            IReadOnlySet<int>? highlightedTileIds = null;
            long highlightedActiveTiles = 0;
            long highlightedTotalTiles = 0;
            if (options.HighlightTop > 0)
            {
                IReadOnlyDictionary<int, long> histogram = TileHistogram.CountActiveTiles(document.Tiles);
                highlightedTileIds = histogram
                    .OrderByDescending(pair => pair.Value)
                    .ThenBy(pair => pair.Key)
                    .Take(options.HighlightTop)
                    .Select(pair => pair.Key)
                    .ToHashSet();
                highlightedActiveTiles = highlightedTileIds.Sum(id => histogram.GetValueOrDefault(id));
                highlightedTotalTiles = histogram.Values.Sum();
            }

            int width = options.Width;
            int height = options.Height;
            int centerX = document.Tiles.Width / 2;
            int centerY = document.Tiles.Height / 2;

            // Cold means the first rendered frame after world parsing, locating
            // and the histogram pass. Chunks are already decoded by those
            // passes; this is the same state in which the GUI starts painting.
            long coldStart = Stopwatch.GetTimestamp();
            using (ContinuousViewportFrame cold = renderer.Render(
                       centerX, centerY, 1.0, width, height,
                       highlightedTileIds: highlightedTileIds))
            {
                double coldMs = ElapsedMs(coldStart);
                double[] zoomTimes = new double[options.Frames * options.Zooms.Length];
                var zoomBlocks = new List<ZoomResult>();
                int at = 0;

                // Warm up JIT and the bitmap/texture paths before the measured
                // steady-state zoom sequence.
                for (int i = 0; i < options.Warmup; i++)
                {
                    using ContinuousViewportFrame warm = renderer.Render(
                        centerX, centerY, 1.0 + (i % 4), width, height,
                        highlightedTileIds: highlightedTileIds);
                }

                int anchorX = width * 37 / 100;
                int anchorY = height * 43 / 100;
                foreach (double zoom in options.Zooms)
                {
                    int blockStart = at;
                    for (int frame = 0; frame < options.Frames; frame++)
                    {
                        (double baseCenterX, double baseCenterY) = ContinuousViewportRenderer.ZoomAboutScreenPoint(
                            centerX, centerY, 1.0, zoom, width, height, anchorX, anchorY);
                        double panPixels = frame * 0.3;
                        double cx = baseCenterX + panPixels / (ContinuousViewportRenderer.BaseTilePixels * zoom);
                        long start = Stopwatch.GetTimestamp();
                        using ContinuousViewportFrame output = renderer.Render(
                            cx, baseCenterY, zoom, width, height,
                            highlightedTileIds: highlightedTileIds);
                        zoomTimes[at++] = ElapsedMs(start);
                    }

                    double[] block = zoomTimes[blockStart..at];
                    Array.Sort(block);
                    zoomBlocks.Add(new ZoomResult(
                        zoom,
                        block.Length,
                        Percentile(block, 0.50),
                        Percentile(block, 0.95),
                        Percentile(block, 0.99),
                        block[^1]));
                }

                Array.Sort(zoomTimes);
                var zoomSummary = new ResultSummary(
                    Percentile(zoomTimes, 0.50),
                    Percentile(zoomTimes, 0.95),
                    Percentile(zoomTimes, 0.99),
                    zoomTimes[^1]);
                // Fit frames are measured as a separate block after zoom warmup.
                double fitZoom = ContinuousViewportRenderer.ComputeFitZoom(
                    document.Tiles.Width, document.Tiles.Height, width, height);
                for (int i = 0; i < 3; i++)
                    using (ContinuousViewportFrame warm = renderer.Render(
                               centerX, centerY, fitZoom, width, height,
                               highlightedTileIds: highlightedTileIds)) { }

                double[] fitTimes = new double[options.FitFrames];
                for (int i = 0; i < fitTimes.Length; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    using ContinuousViewportFrame fit = renderer.Render(
                        centerX, centerY, fitZoom, width, height,
                        highlightedTileIds: highlightedTileIds);
                    fitTimes[i] = ElapsedMs(start);
                }
                Array.Sort(fitTimes);
                var fitSummary = new ResultSummary(
                    Percentile(fitTimes, 0.50),
                    Percentile(fitTimes, 0.95),
                    Percentile(fitTimes, 0.99),
                    fitTimes[^1]);
                bool zoomPass = zoomSummary.P95 <= ZoomP95TargetMs;
                bool fitPass = fitSummary.P95 <= FitP95TargetMs;
                bool coldPass = coldMs <= ColdTargetMs;
                var report = new
                {
                    mode = "continuous M2",
                    world = options.World,
                    worldSize = new[] { document.Tiles.Width, document.Tiles.Height },
                    viewport = new[] { width, height },
                    frameCount = options.Frames,
                    warmupFrames = options.Warmup,
                    fitFrameCount = fitTimes.Length,
                    markerCount = location.TotalMarkerCount,
                    worldLoadMs = loadMs,
                    markerLocateMs = markerMs,
                    coldMs,
                    zoom = new
                    {
                        pooled = zoomSummary,
                        blocks = zoomBlocks,
                    },
                    fitZoom,
                    fit = fitSummary,
                    highlight = new
                    {
                        mode = highlightedTileIds is null ? "off" : "top-tile-ids",
                        topTileIdCount = highlightedTileIds?.Count ?? 0,
                        tileIds = highlightedTileIds?.OrderBy(id => id).ToArray() ?? [],
                        selectedActiveTiles = highlightedActiveTiles,
                        totalActiveTiles = highlightedTotalTiles,
                        selectedActiveCoverage = highlightedTotalTiles == 0
                            ? 0.0
                            : (double)highlightedActiveTiles / highlightedTotalTiles,
                        minBorderPixels = ContinuousViewportRenderer.HighlightMinBorderPixels,
                        maxBorderPixels = ContinuousViewportRenderer.HighlightMaxBorderPixels,
                        haloPixels = ContinuousViewportRenderer.HighlightHaloPixels,
                        locatorMaxTilePixels = ContinuousViewportRenderer.HighlightLocatorMaxTilePixels,
                        sparseCountThreshold = ContinuousViewportRenderer.HighlightSparseCountThreshold,
                        desaturation = ContinuousViewportRenderer.HighlightDesaturation,
                        whiteMix = ContinuousViewportRenderer.HighlightWhiteMix,
                    },
                    targets = new
                    {
                        zoomP95Ms = ZoomP95TargetMs,
                        fitP95Ms = FitP95TargetMs,
                        coldMs = ColdTargetMs,
                        zoomPass,
                        fitPass,
                        coldPass,
                        allPass = zoomPass && fitPass && coldPass,
                    },
                };

                string json = JsonSerializer.Serialize(report, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                });
                if (options.Output is not null)
                {
                    string? directory = Path.GetDirectoryName(options.Output);
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    File.WriteAllText(options.Output, json + Environment.NewLine);
                }
                Console.WriteLine(json);
                return zoomPass && fitPass && coldPass ? 0 : 2;
            }
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("CONTINUOUS BENCHMARK ERROR: " + exception.Message);
            return 1;
        }
    }

    private static double Percentile(double[] sorted, double percentile)
    {
        if (sorted.Length == 0) throw new ArgumentException("No samples.", nameof(sorted));
        int index = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }

    private static double ElapsedMs(long startTimestamp) =>
        (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;

    private static string FindColorTable()
    {
        string besideExecutable = Path.Combine(AppContext.BaseDirectory, "data", "tile-color-table.json");
        if (File.Exists(besideExecutable)) return besideExecutable;
        string inCurrentDirectory = Path.Combine(Environment.CurrentDirectory, "data", "tile-color-table.json");
        if (File.Exists(inCurrentDirectory)) return inCurrentDirectory;
        throw new FileNotFoundException("tile-color-table.json was not found; pass --colors <path>.");
    }

    private static string ResolveColorTable(string? colors) => colors ?? FindColorTable();

    private static void PrintHelp()
    {
        Console.WriteLine("Terramap M2 continuous viewport benchmark");
        Console.WriteLine("Usage: Terramap.Benchmarks --continuous --world PATH [options]");
        Console.WriteLine("  --world PATH       desktop .wld to benchmark (required; no world is modified)");
        Console.WriteLine("  --width N          viewport width in pixels (default 1920)");
        Console.WriteLine("  --height N         viewport height in pixels (default 1080)");
        Console.WriteLine("  --frames N         frames per zoom block (default 60)");
        Console.WriteLine("  --fit-frames N     measured fit frames (default 30)");
        Console.WriteLine("  --warmup N         warmup frames before steady-state measurement (default 12)");
        Console.WriteLine("  --zooms LIST       comma-separated integer/continuous zooms (default 1,1.37,2,3,4)");
        Console.WriteLine("  --highlight-top N  highlight the N most common active TileIds for a selection stress run");
        Console.WriteLine("  --colors PATH      TileColorTable JSON");
        Console.WriteLine("  --output PATH      write a JSON benchmark report");
    }

    private sealed record ResultSummary(double P50, double P95, double P99, double Max);
    private sealed record ZoomResult(double Zoom, int Frames, double P50, double P95, double P99, double Max);

    private sealed class Options
    {
        public string? World { get; private set; }
        public string? Colors { get; private set; }
        public string? Output { get; private set; }
        public int Width { get; private set; } = 1920;
        public int Height { get; private set; } = 1080;
        public int Frames { get; private set; } = 60;
        public int FitFrames { get; private set; } = 30;
        public int Warmup { get; private set; } = 12;
        public int HighlightTop { get; private set; }
        public double[] Zooms { get; private set; } = [1.0, 1.37, 2.0, 3.0, 4.0];
        public bool Help { get; private set; }

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-h":
                    case "--help":
                        options.Help = true;
                        break;
                    case "--world":
                        options.World = Next(args, ref i, "--world");
                        break;
                    case "--colors":
                        options.Colors = Next(args, ref i, "--colors");
                        break;
                    case "--output":
                        options.Output = Next(args, ref i, "--output");
                        break;
                    case "--width":
                        options.Width = ParseInt(args, ref i, "--width");
                        break;
                    case "--height":
                        options.Height = ParseInt(args, ref i, "--height");
                        break;
                    case "--frames":
                        options.Frames = ParseInt(args, ref i, "--frames");
                        break;
                    case "--fit-frames":
                        options.FitFrames = ParseInt(args, ref i, "--fit-frames");
                        break;
                    case "--warmup":
                        options.Warmup = ParseInt(args, ref i, "--warmup");
                        break;
                    case "--zooms":
                        string[] values = Next(args, ref i, "--zooms").Split(',', StringSplitOptions.RemoveEmptyEntries);
                        options.Zooms = values.Select(value =>
                            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                                ? parsed
                                : throw new ArgumentException($"Invalid zoom '{value}'.")).ToArray();
                        break;
                    case "--highlight-top":
                        options.HighlightTop = ParseInt(args, ref i, "--highlight-top");
                        break;
                    default:
                        throw new ArgumentException($"Unknown option: {args[i]}");
                }
            }

            if (!options.Help)
            {
                if (options.Width <= 0 || options.Height <= 0) throw new ArgumentException("Width and height must be positive.");
                if (options.Frames <= 0 || options.FitFrames <= 0 || options.Warmup < 0) throw new ArgumentException("Invalid frame counts.");
                if (options.Zooms.Length == 0 || options.Zooms.Any(zoom => zoom < 1.0 || zoom > 4.0))
                    throw new ArgumentException("Zooms must be within 1..4.");
                if (options.HighlightTop < 0) throw new ArgumentException("--highlight-top must be zero or positive.");
            }
            return options;
        }

        private static string Next(string[] args, ref int index, string option)
        {
            if (++index >= args.Length) throw new ArgumentException($"{option} requires a value.");
            return args[index];
        }

        private static int ParseInt(string[] args, ref int index, string option)
        {
            string value = Next(args, ref index, option);
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                throw new ArgumentException($"{option} requires an integer.");
            return parsed;
        }
    }
}
