using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Terramap.Core.Catalogs;
using Terramap.Core.Items;
using Terramap.Core.Model;
using Terramap.Core.Ores;
using Terramap.Core.Parser;
using Terramap.Rendering;
using Terramap.Rendering.Textures;

namespace Terramap.Benchmarks;

/// <summary>Stage7B steady-state measurement of the textured GUI continuous viewport.</summary>
internal static class TextureViewportBenchmark
{
    private const double TextureP95TargetMs = 33.3;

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
            if (string.IsNullOrWhiteSpace(options.World)) throw new ArgumentException("--world PATH is required.");
            if (options.Zooms.Any(zoom => zoom < 0.5 || zoom > 4.0))
                throw new ArgumentException("Texture-mode zooms must be within 0.5..4.");
            string colorPath = options.Colors ?? FindColorTable();
            string dataDirectory = Path.GetDirectoryName(Path.GetFullPath(colorPath))!;
            string? textureDirectory = options.Textures ?? TerrariaTextureLocator.FindImagesDirectory();
            if (textureDirectory is null)
                throw new InvalidOperationException(
                    "Terraria Content/Images was not found; pass --textures <Images> or set TERRAMAP_TEXTURE_DIR.");

            TileColorTable colors = TileColorTable.Load(colorPath);
            TerraMapColorProfile profile = TerraMapColorProfile.Load(
                Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
            TileTextureMetadata metadata = TileTextureMetadata.Load(
                Path.Combine(dataDirectory, "tile-texture-metadata.json"));
            var textures = new TerrariaTextureSet(textureDirectory, metadata);
            WorldDocument document = WorldFileReader.ReadFile(options.World, maxCachedChunks: 100_000);
            var oreCatalog = OreCatalog.Load(Path.Combine(dataDirectory, "ore-catalog.json"));
            var locator = new ItemLocator(colors, oreCatalog, new UnconfirmedOreWorldPolicy());
            ItemLocationResult location = locator.Locate(document);
            var resolver = new TerraMapColorResolver(profile, document.Header, document.Tiles);
            var renderer = new ContinuousViewportRenderer(colors, document.Tiles, resolver, textures);
            int centerX = document.Tiles.Width / 2;
            int centerY = document.Tiles.Height / 2;

            long coldStart = Stopwatch.GetTimestamp();
            using (renderer.Render(centerX, centerY, 1.0, options.Width, options.Height)) { }
            double coldMs = ElapsedMs(coldStart);

            var blocks = new List<BlockResult>();
            var pooled = new List<double>();
            foreach (double zoom in options.Zooms)
            {
                for (int i = 0; i < options.Warmup; i++)
                    using (renderer.Render(centerX, centerY, zoom, options.Width, options.Height)) { }

                double[] times = new double[options.Frames];
                for (int i = 0; i < times.Length; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    using ContinuousViewportFrame frame =
                        renderer.Render(centerX, centerY, zoom, options.Width, options.Height);
                    times[i] = ElapsedMs(start);
                }
                Array.Sort(times);
                blocks.Add(new BlockResult(
                    zoom, times.Length,
                    Percentile(times, 0.50), Percentile(times, 0.95),
                    Percentile(times, 0.99), times[^1]));
                pooled.AddRange(times);
                Console.WriteLine(
                    $"textured zoom {zoom}: p50={Percentile(times, 0.50):F2} " +
                    $"p95={Percentile(times, 0.95):F2} max={times[^1]:F2}");
            }
            pooled.Sort();
            double[] pooledValues = pooled.ToArray();
            var pooledSummary = new Summary(
                Percentile(pooledValues, 0.50), Percentile(pooledValues, 0.95),
                Percentile(pooledValues, 0.99), pooledValues[^1]);
            bool pass = pooledSummary.P95 <= TextureP95TargetMs;
            var report = new
            {
                mode = "Stage7B textured continuous viewport",
                world = options.World,
                worldSize = new[] { document.Tiles.Width, document.Tiles.Height },
                viewport = new[] { options.Width, options.Height },
                frameCountPerZoom = options.Frames,
                warmupFramesPerZoom = options.Warmup,
                markerCount = location.TotalMarkerCount,
                textureDirectory,
                textureCache = new
                {
                    loadedCacheCount = textures.LoadedCacheCount,
                    decodedTextureCount = textures.DecodedTextureCount,
                    failedTextureCount = textures.FailedTextureCount,
                    cachedBytes = textures.CachedBytes,
                    diskLoads = textures.DiskLoads,
                    cacheHits = textures.CacheHits,
                    lastError = textures.LastError,
                },
                coldMs,
                zooms = blocks,
                pooled = pooledSummary,
                targetP95Ms = TextureP95TargetMs,
                pass,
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
            return pass ? 0 : 2;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("TEXTURE BENCHMARK ERROR: " + exception.Message);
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

    private static void PrintHelp()
    {
        Console.WriteLine("Terramap Stage7B textured continuous viewport benchmark");
        Console.WriteLine("Usage: Terramap.Benchmarks --textured --world PATH [options]");
        Console.WriteLine("  --world PATH       desktop .wld to benchmark (required; no world is modified)");
        Console.WriteLine("  --textures PATH    local Terraria Content/Images; default TERRAMAP_TEXTURE_DIR or install discovery");
        Console.WriteLine("  --colors PATH      presentation table JSON (default data/tile-color-table.json)");
        Console.WriteLine("  --width N / --height N  viewport pixels (default 1920x1080)");
        Console.WriteLine("  --frames N         measured frames per zoom (default 60)");
        Console.WriteLine("  --warmup N         warmup frames per zoom (default 12)");
        Console.WriteLine("  --zooms LIST       default 0.5,1,1.37,2,3,4 (all >= 0.5; texture mode)");
        Console.WriteLine("  --output PATH      write JSON benchmark report");
    }

    private sealed record Summary(double P50, double P95, double P99, double Max);
    private sealed record BlockResult(double Zoom, int Frames, double P50, double P95, double P99, double Max);

    private sealed class Options
    {
        public string? World { get; private set; }
        public string? Colors { get; private set; }
        public string? Textures { get; private set; }
        public string? Output { get; private set; }
        public int Width { get; private set; } = 1920;
        public int Height { get; private set; } = 1080;
        public int Frames { get; private set; } = 60;
        public int Warmup { get; private set; } = 12;
        public double[] Zooms { get; private set; } = [0.5, 1.0, 1.37, 2.0, 3.0, 4.0];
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
                    case "--textures":
                        options.Textures = Next(args, ref i, "--textures");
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
                    case "--warmup":
                        options.Warmup = ParseInt(args, ref i, "--warmup");
                        break;
                    case "--zooms":
                        string[] values = Next(args, ref i, "--zooms")
                            .Split(',', StringSplitOptions.RemoveEmptyEntries);
                        options.Zooms = values.Select(value =>
                            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                                ? parsed
                                : throw new ArgumentException($"Invalid zoom '{value}'.")).ToArray();
                        break;
                    default:
                        throw new ArgumentException($"Unknown option: {args[i]}");
                }
            }
            if (!options.Help)
            {
                if (options.Width <= 0 || options.Height <= 0)
                    throw new ArgumentException("Width and height must be positive.");
                if (options.Frames <= 0 || options.Warmup < 0)
                    throw new ArgumentException("Invalid frame counts.");
                if (options.Zooms.Length == 0 || options.Zooms.Any(zoom => zoom < 0.5 || zoom > 4.0))
                    throw new ArgumentException("Texture zooms must be within 0.5..4.");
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
