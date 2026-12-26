using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using SkiaSharp;
using Terramap.Core.Catalogs;
using Terramap.Core.Model;
using Terramap.Rendering;

namespace Terramap.Benchmarks;

internal static class Program
{
    private const int DefaultWorldSide = 10_000;
    private const int DefaultWidth = 1920;
    private const int DefaultHeight = 1080;
    private const int DefaultScale = 2;
    private const int DefaultFrames = 900;
    private const int DefaultWarmup = 60;
    private const double TargetP95Ms = 16.0;

    public static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0 && string.Equals(args[0], "--continuous", StringComparison.Ordinal))
                return ContinuousViewportBenchmark.Run(args.Skip(1).ToArray());
            if (args.Length > 0 && string.Equals(args[0], "--textured", StringComparison.Ordinal))
                return TextureViewportBenchmark.Run(args.Skip(1).ToArray());

            var options = Options.Parse(args);
            if (options.Help)
            {
                PrintHelp();
                return 0;
            }

            string colorPath = options.Colors
                ?? FindDefaultColorTable();
            TileColorTable colors = TileColorTable.Load(colorPath);
            TerraMapColorProfile profile = TerraMapColorProfile.Load(Path.Combine(
                Path.GetDirectoryName(Path.GetFullPath(colorPath))!, "terramap-1.4.5-color-profile.json"));

            long setupStart = Stopwatch.GetTimestamp();
            SyntheticWorld synthetic = BuildSyntheticWorld(options.WorldSide);
            double setupMs = ElapsedMs(setupStart, Stopwatch.GetTimestamp());

            int centerTileX = options.WorldSide / 2;
            int centerTileY = (int)(options.WorldSide * 0.33);
            var resolver = new TerraMapColorResolver(profile, options.WorldSide, options.WorldSide,
                329, options.WorldSide * 0.35, options.WorldSide * 0.55, options.WorldSide * 0.8,
                false, synthetic.Tiles);

            using var renderer = new ViewportRenderer(colors, synthetic.Tiles, resolver);

            long coldStart = Stopwatch.GetTimestamp();
            SKImage coldImage = renderer.RenderViewport(centerTileX, centerTileY, options.Width, options.Height, options.Scale);
            double coldMs = ElapsedMs(coldStart, Stopwatch.GetTimestamp());
            ViewportRenderStats coldStats = renderer.LastStats!;
            coldImage.Dispose();
            long decodedAfterCold = synthetic.Tiles.DecodedChunkCount;

            // Warm up the scroll path; these frames are intentionally excluded
            // from the steady-state percentile figures.
            for (int i = 0; i < options.WarmupFrames; i++)
                renderer.PanBy(1, 0).Dispose();

            int measuredGc0Start = GC.CollectionCount(0);
            int measuredGc1Start = GC.CollectionCount(1);
            int measuredGc2Start = GC.CollectionCount(2);
            long decodedChunksBeforeMeasured = synthetic.Tiles.DecodedChunkCount;
            var slowFrames = new List<SlowFrame>();
            long totalStampCacheHits = 0;
            long totalStampCacheMisses = 0;

            var frameTimes = new double[options.Frames];
            double totalTilesRendered = 0;
            double totalChunkVisits = 0;
            double totalDirtyPixels = 0;
            double totalBlittedPixels = 0;
            double totalDirtyRegions = 0;
            bool allIncremental = true;
            bool allOverlap = true;
            int finalVisibleTileCount = 0;

            for (int i = 0; i < options.Frames; i++)
            {
                int gc0Before = GC.CollectionCount(0);
                int gc1Before = GC.CollectionCount(1);
                int gc2Before = GC.CollectionCount(2);
                long decodedBefore = synthetic.Tiles.DecodedChunkCount;
                long start = Stopwatch.GetTimestamp();
                SKImage frame = renderer.PanBy(1, 0);
                ViewportRenderStats stats = renderer.LastStats!;
                frame.Dispose();
                frameTimes[i] = ElapsedMs(start, Stopwatch.GetTimestamp());
                int gc0Delta = GC.CollectionCount(0) - gc0Before;
                int gc1Delta = GC.CollectionCount(1) - gc1Before;
                int gc2Delta = GC.CollectionCount(2) - gc2Before;
                long decodedDelta = synthetic.Tiles.DecodedChunkCount - decodedBefore;

                if (frameTimes[i] > TargetP95Ms)
                {
                    slowFrames.Add(new SlowFrame(
                        i,
                        frameTimes[i],
                        gc0Delta,
                        gc1Delta,
                        gc2Delta,
                        decodedDelta,
                        stats.StampCacheMissesThisFrame,
                        stats.TilesRendered,
                        stats.DirtyPixels));
                }

                allIncremental &= !stats.FullRedraw;
                allOverlap &= stats.UsedOverlap;
                allIncremental &= stats.DirtyRegionCount == 1;
                allIncremental &= stats.TilesRendered < stats.VisibleTileCount;
                totalTilesRendered += stats.TilesRendered;
                totalChunkVisits += stats.ChunkVisits;
                totalDirtyPixels += stats.DirtyPixels;
                totalBlittedPixels += stats.BlittedPixels;
                totalDirtyRegions += stats.DirtyRegionCount;
                totalStampCacheHits += stats.StampCacheHitsThisFrame;
                totalStampCacheMisses += stats.StampCacheMissesThisFrame;
                finalVisibleTileCount = stats.VisibleTileCount;
            }

            int measuredGc0 = GC.CollectionCount(0) - measuredGc0Start;
            int measuredGc1 = GC.CollectionCount(1) - measuredGc1Start;
            int measuredGc2 = GC.CollectionCount(2) - measuredGc2Start;
            long decodedChunksAfterMeasured = synthetic.Tiles.DecodedChunkCount;
            long decodedChunksDuringMeasured = decodedChunksAfterMeasured - decodedChunksBeforeMeasured;

            double[] sorted = (double[])frameTimes.Clone();
            Array.Sort(sorted);
            double p50 = Percentile(sorted, 0.50);
            double p95 = Percentile(sorted, 0.95);
            double p99 = Percentile(sorted, 0.99);
            double mean = sorted.Average();
            bool meetsP95Target = p95 <= TargetP95Ms;
            long totalChunks = (long)synthetic.Tiles.ChunkCountX * synthetic.Tiles.ChunkCountY;

            var assertions = new[]
            {
                new { name = "cold_frame_is_full_redraw", passed = coldStats.FullRedraw },
                new { name = "cold_frame_decodes_only_visible_chunks", passed = decodedAfterCold > 0 && decodedAfterCold < totalChunks },
                new { name = "every_measured_scroll_frame_is_incremental", passed = allIncremental },
                new { name = "every_measured_scroll_frame_uses_overlap_blit", passed = allOverlap },
                new { name = "measured_scroll_frames_redraw_fewer_tiles_than_visible", passed = allIncremental },
                new { name = "steady_state_p95_within_16ms", passed = meetsP95Target },
            };

            var report = new
            {
                schemaVersion = 1,
                tool = "Terramap stage 3 viewport benchmark",
                generatedUtc = DateTime.UtcNow,
                environment = new
                {
                    framework = RuntimeInformation.FrameworkDescription,
                    os = RuntimeInformation.OSDescription,
                    architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                    processorCount = Environment.ProcessorCount,
                    processorIdentifier = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
                    is64BitProcess = Environment.Is64BitProcess,
                },
                world = new
                {
                    width = options.WorldSide,
                    height = options.WorldSide,
                    setupMs,
                    chunks = totalChunks,
                    note = "in-memory synthetic terrain backed by the real compressed ChunkedTileStore; no 10,000x10,000 .wld file is written",
                },
                viewport = new
                {
                    width = options.Width,
                    height = options.Height,
                    scale = options.Scale,
                    tilePixels = ViewportRenderer.BaseTilePixels * options.Scale,
                    panScreenPixelsPerFrameX = 1,
                    panScreenPixelsPerFrameY = 0,
                    measuredFrames = options.Frames,
                    warmupFrames = options.WarmupFrames,
                    targetP95Ms = TargetP95Ms,
                },
                coldFrame = new
                {
                    milliseconds = coldMs,
                    stats = coldStats,
                    decodedChunksAfterFrame = decodedAfterCold,
                },
                steadyState = new
                {
                    meanMs = mean,
                    p50Ms = p50,
                    p95Ms = p95,
                    p99Ms = p99,
                    minMs = sorted[0],
                    maxMs = sorted[^1],
                    meets16msP95Target = meetsP95Target,
                    averageTilesRendered = totalTilesRendered / options.Frames,
                    averageChunkVisits = totalChunkVisits / options.Frames,
                    averageDirtyPixels = totalDirtyPixels / options.Frames,
                    averageBlittedPixels = totalBlittedPixels / options.Frames,
                    averageDirtyRegions = totalDirtyRegions / options.Frames,
                    visibleTileCount = finalVisibleTileCount,
                    decodedChunksTotal = synthetic.Tiles.DecodedChunkCount,
                },
                countersDuringMeasured = new
                {
                    gcGen0Collections = measuredGc0,
                    gcGen1Collections = measuredGc1,
                    gcGen2Collections = measuredGc2,
                    decodedChunksBeforeMeasured,
                    decodedChunksAfterMeasured,
                    decodedChunksDuringMeasured,
                    stampCacheHits = totalStampCacheHits,
                    stampCacheMisses = totalStampCacheMisses,
                    framesOver16Ms = slowFrames.Count,
                },
                slowFrames,
                assertions,
                allAssertionsPassed = assertions.All(assertion => assertion.passed),
            };

            var jsonOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };

            if (options.Output != null)
            {
                string fullPath = Path.GetFullPath(options.Output);
                string? directory = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(fullPath, JsonSerializer.Serialize(report, jsonOptions) + Environment.NewLine, new System.Text.UTF8Encoding(false));
                Console.WriteLine($"Wrote benchmark report: {fullPath}");
            }

            Console.WriteLine(
                $"Viewport {options.Width}x{options.Height} @ {options.Scale}x; " +
                $"cold={coldMs:F2}ms; steady-state frames={options.Frames}; " +
                $"mean={mean:F3}ms p50={p50:F3}ms p95={p95:F3}ms p99={p99:F3}ms; " +
                $"average tiles drawn/frame={totalTilesRendered / options.Frames:F1} of {finalVisibleTileCount} visible; " +
                $"passed={report.allAssertionsPassed}");
            Console.WriteLine(
                $"Measured-window counters: GC={measuredGc0}/{measuredGc1}/{measuredGc2}, " +
                $"decodedChunksDelta={decodedChunksDuringMeasured}, stampCacheMisses={totalStampCacheMisses}, " +
                $"framesOver16={slowFrames.Count}");

            foreach (var assertion in assertions)
                Console.WriteLine($"ASSERT {assertion.name}: {(assertion.passed ? "PASS" : "FAIL")}");

            if (!report.allAssertionsPassed) return 1;
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine("BENCHMARK ERROR: " + exception.Message);
            return 1;
        }
    }

    private static SyntheticWorld BuildSyntheticWorld(int side)
    {
        if (side <= 0 || side > 20_000) throw new ArgumentOutOfRangeException(nameof(side));

        int chunkCount = (side + TileChunk.Side - 1) / TileChunk.Side;
        var compressed = new byte[chunkCount * chunkCount][];
        var surface = new int[side];

        for (int x = 0; x < side; x++)
        {
            surface[x] = 3200
                         + (int)(260.0 * Math.Sin(x / 620.0))
                         + (int)(70.0 * Math.Sin(x / 97.0));
        }

        var cells = new TileCell[TileChunk.Side * TileChunk.Side];
        for (int chunkY = 0; chunkY < chunkCount; chunkY++)
        {
            int rows = Math.Min(TileChunk.Side, side - chunkY * TileChunk.Side);
            for (int chunkX = 0; chunkX < chunkCount; chunkX++)
            {
                int columns = Math.Min(TileChunk.Side, side - chunkX * TileChunk.Side);
                Array.Clear(cells);

                for (int localY = 0; localY < rows; localY++)
                {
                    int y = chunkY * TileChunk.Side + localY;
                    int rowOffset = localY * TileChunk.Side;
                    for (int localX = 0; localX < columns; localX++)
                    {
                        int x = chunkX * TileChunk.Side + localX;
                        int depth = y - surface[x];
                        if (depth < 0) continue;

                        ushort tileId;
                        if (depth < 8) tileId = 2;       // grass
                        else if (depth < 140) tileId = 0; // dirt
                        else tileId = (ushort)(1 + ((y / 900) % 3 == 0 ? 0 : (y / 900) % 3));

                        cells[rowOffset + localX] = new TileCell
                        {
                            TileId = tileId,
                            WallId = (ushort)(depth > 40 ? 1 : 0),
                            Liquid = LiquidKind.None,
                            Flags = TileFlags.Active,
                        };
                    }
                }

                compressed[chunkY * chunkCount + chunkX] = ChunkCodec.Compress(cells);
            }
        }

        return new SyntheticWorld(new ChunkedTileStore(side, side, chunkCount, chunkCount, compressed), chunkCount);
    }

    private static double ElapsedMs(long startTimestamp, long endTimestamp) =>
        (endTimestamp - startTimestamp) * 1000.0 / Stopwatch.Frequency;

    private static double Percentile(double[] sorted, double percentile)
    {
        if (sorted.Length == 0) throw new ArgumentException("No samples.", nameof(sorted));
        int index = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }

    private static string FindDefaultColorTable()
    {
        string besideExecutable = Path.Combine(AppContext.BaseDirectory, "data", "tile-color-table.json");
        if (File.Exists(besideExecutable)) return besideExecutable;

        string inCurrentDirectory = Path.Combine(Environment.CurrentDirectory, "data", "tile-color-table.json");
        if (File.Exists(inCurrentDirectory)) return inCurrentDirectory;

        throw new FileNotFoundException("tile-color-table.json was not found; pass --colors <path>.");
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Terramap stage 3 viewport benchmark");
        Console.WriteLine("Usage: Terramap.Benchmarks [options]");
        Console.WriteLine("  --world-side N   synthetic world dimension (default 10000)");
        Console.WriteLine("  --width N        viewport width in pixels (default 1920)");
        Console.WriteLine("  --height N       viewport height in pixels (default 1080)");
        Console.WriteLine("  --scale N        integer viewport scale 1..4 (default 2)");
        Console.WriteLine("  --frames N       measured steady-state frames (default 900)");
        Console.WriteLine("  --warmup N       warmup frames (default 60)");
        Console.WriteLine("  --colors PATH    TileColorTable JSON");
        Console.WriteLine("  --output PATH    write a JSON benchmark report");
        Console.WriteLine("  --continuous     run the M2 continuous GUI renderer benchmark; requires --world PATH");
    }

    private sealed record SyntheticWorld(ChunkedTileStore Tiles, int ChunkCount);

    private sealed record SlowFrame(
        int Frame,
        double Milliseconds,
        int GcGen0,
        int GcGen1,
        int GcGen2,
        long DecodedChunkDelta,
        int StampCacheMisses,
        int TilesRendered,
        long DirtyPixels);

    private sealed class Options
    {
        public int WorldSide { get; private set; } = DefaultWorldSide;
        public int Width { get; private set; } = DefaultWidth;
        public int Height { get; private set; } = DefaultHeight;
        public int Scale { get; private set; } = DefaultScale;
        public int Frames { get; private set; } = DefaultFrames;
        public int WarmupFrames { get; private set; } = DefaultWarmup;
        public string? Colors { get; private set; }
        public string? Output { get; private set; }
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
                    case "--world-side":
                        options.WorldSide = ParseInt(args, ref i, "--world-side");
                        break;
                    case "--width":
                        options.Width = ParseInt(args, ref i, "--width");
                        break;
                    case "--height":
                        options.Height = ParseInt(args, ref i, "--height");
                        break;
                    case "--scale":
                        options.Scale = ParseInt(args, ref i, "--scale");
                        break;
                    case "--frames":
                        options.Frames = ParseInt(args, ref i, "--frames");
                        break;
                    case "--warmup":
                        options.WarmupFrames = ParseInt(args, ref i, "--warmup");
                        break;
                    case "--colors":
                        options.Colors = Next(args, ref i, "--colors");
                        break;
                    case "--output":
                        options.Output = Next(args, ref i, "--output");
                        break;
                    default:
                        throw new ArgumentException($"Unknown option: {args[i]}");
                }
            }

            if (!options.Help)
            {
                if (options.Width <= 0 || options.Height <= 0) throw new ArgumentException("Width and height must be positive.");
                if (options.Scale is < 1 or > 4) throw new ArgumentException("Scale must be 1..4.");
                if (options.Frames <= 0 || options.WarmupFrames < 0) throw new ArgumentException("Invalid frame counts.");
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
