using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Terramap.Core.Catalogs;
using Terramap.Core.Items;
using Terramap.Core.Model;
using Terramap.Core.Ores;
using Terramap.Core.Parser;
using Terramap.Core.Saves;
using Terramap.Rendering;

namespace Terramap.Cli;

internal static class ExportCommand
{
    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static int Run(ReadOnlySpan<string> args)
    {
        string? worldPath = null;
        string? outputPath = null;
        string? itemsPath = null;
        string? colorsPath = null;
        string? oresPath = null;
        string? reportPath = null;
        int pixelsPerTile = 2;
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
                case "--output":
                    outputPath = CliArgs.Value(args, ref i, "--output");
                    break;
                case "--pixels-per-tile":
                    pixelsPerTile = CliArgs.Integer(CliArgs.Value(args, ref i, "--pixels-per-tile"), "--pixels-per-tile");
                    break;
                case "--scale":
                    throw new ArgumentException(
                        "The old --scale option is not accepted. Use --pixels-per-tile for export " +
                        "(pixels per tile; this is not viewport --zoom).");
                case "--quality":
                    throw new ArgumentException("--quality has been removed; PNG is lossless and needs no quality setting.");
                case "--items":
                    itemsPath = CliArgs.Value(args, ref i, "--items");
                    break;
                case "--colors":
                    colorsPath = CliArgs.Value(args, ref i, "--colors");
                    break;
                case "--ores":
                    oresPath = CliArgs.Value(args, ref i, "--ores");
                    break;
                case "--report":
                    reportPath = CliArgs.Value(args, ref i, "--report");
                    break;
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

        if (worldPath is null) throw new ArgumentException("export requires a .wld path");
        if (outputPath is null) throw new ArgumentException("export requires --output <map.png>");
        if (pixelsPerTile is not (1 or 2))
            throw new ArgumentException("--pixels-per-tile must be 1 or 2 for static map export.");

        string fullOutputPath = Path.GetFullPath(outputPath);
        string extension = Path.GetExtension(fullOutputPath).ToLowerInvariant();
        if (extension != ".png")
            throw new ArgumentException("仅支持 PNG；--output 必须使用 .png 扩展名。");

        string outputDirectory = Path.GetDirectoryName(fullOutputPath) ?? Environment.CurrentDirectory;
        string outputStem = Path.GetFileNameWithoutExtension(fullOutputPath);
        string? fullReportPath = reportPath is null ? null : Path.GetFullPath(reportPath);

        if (fullReportPath is not null &&
            string.Equals(fullOutputPath, fullReportPath, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("--output and --report must be different files.");

        ItemCatalog itemCatalog = ItemCatalog.Load(CliArgs.DataPath(itemsPath, "item-catalog.json"));
        string colorTablePath = CliArgs.DataPath(colorsPath, "tile-color-table.json");
        TileColorTable colors = TileColorTable.Load(colorTablePath);
        TerraMapColorProfile terraMapProfile = TerraMapColorProfile.Load(Path.Combine(
            Path.GetDirectoryName(colorTablePath) ?? AppContext.BaseDirectory,
            "terramap-1.4.5-color-profile.json"));
        OreCatalog oreCatalog = OreCatalog.Load(CliArgs.DataPath(oresPath, "ore-catalog.json"));

        WorldDocument document = WorldFileReader.ReadFile(worldPath);
        LegacyTerramapFileCleanup.DeleteLegacyMarkerManifestForOutput(fullOutputPath, document.Header);
        if (fullReportPath is null)
            LegacyTerramapFileCleanup.DeleteLegacyReportForOutput(fullOutputPath, document.Header);
        var locator = new ItemLocator(colors, oreCatalog, new UnconfirmedOreWorldPolicy());
        ItemLocationResult location = locator.Locate(document);
        IReadOnlyList<MarkerCountAssertion> assertions =
            ItemLocatorVerification.Verify(location, document, oreCatalog);

        if (assertions.Any(assertion => !assertion.Passed))
        {
            string details = string.Join("; ", assertions
                .Where(assertion => !assertion.Passed)
                .Select(assertion => $"{assertion.Name}: expected {assertion.Expected}, got {assertion.Actual}"));
            throw new InvalidOperationException($"Locator verification failed: {details}");
        }

        int imageWidth;
        int imageHeight;
        int mapPixelWidth;
        int mapPixelHeight;

        using (WorldMapRenderResult rendered = new StaticWorldRenderer().Render(
                   document, pixelsPerTile, terraMapProfile))
        {
            WorldMapExporter.Save(rendered, fullOutputPath);
            imageWidth = rendered.Width;
            imageHeight = rendered.Height;
            mapPixelWidth = rendered.MapPixelWidth;
            mapPixelHeight = rendered.MapPixelHeight;
        }

        string imageSha256;
        long imageBytes;
        using (FileStream imageStream = File.OpenRead(fullOutputPath))
        {
            imageSha256 = Convert.ToHexString(SHA256.HashData(imageStream)).ToLowerInvariant();
            imageBytes = imageStream.Length;
        }
        long peakWorkingSetBytes = Process.GetCurrentProcess().PeakWorkingSet64;

        if (fullReportPath is not null)
            {
            var report = new
            {
                schemaVersion = 1,
                tool = "Terramap 1.1",
                generatedUtc = DateTime.UtcNow,
                world = new
                {
                    title = document.Header.WorldName,
                    fileVersion = document.Header.FileVersion,
                    tilesWide = document.Header.TilesWide,
                    tilesHigh = document.Header.TilesHigh,
                    gameMode = document.Header.GameMode,
                    isCrimson = document.Header.IsCrimson,
                },
                image = new
                {
                    fileName = Path.GetFileName(fullOutputPath),
                    format = "png",
                    pixelsPerTile,
                    // Legacy field name from the early report format; for export it also
                    // means pixels per tile (never viewport zoom).
                    scale = pixelsPerTile,
                    width = imageWidth,
                    height = imageHeight,
                    mapPixelWidth,
                    mapPixelHeight,
                    bytes = imageBytes,
                    sha256 = imageSha256,
                },
                tables = new
                {
                    itemCatalogId = itemCatalog.CatalogId,
                    itemCount = itemCatalog.Count,
                    tilePaletteId = colors.PaletteId,
                    tileColorStyle = terraMapProfile.StyleId,
                    tileColorCount = colors.TileCount,
                    wallColorCount = colors.WallCount,
                    approximateColors = colors.Approximate,
                    oreCatalogId = oreCatalog.CatalogId,
                    oreKindCount = oreCatalog.Count,
                },
                scan = new
                {
                    predicate = "IsActive && (TileId == 28 || OreCatalog.Contains(TileId))",
                    scannedTiles = (long)document.Header.TilesWide * document.Header.TilesHigh,
                    chunkCount = (long)document.Tiles.ChunkCountX * document.Tiles.ChunkCountY,
                    potHitCount = location.ScanStats.PotHitCount,
                    oreHitCount = location.ScanStats.OreHitCount,
                    combinedPredicateHitCount = location.ScanStats.CombinedPredicateHitCount,
                    decodedChunksDuringLocatorScan = location.ScanStats.DecodedChunksDuringScan,
                    potSourceId = location.PotSourceId,
                },
                runtime = new
                {
                    peakWorkingSetBytes,
                    peakWorkingSetMiB = Math.Round(peakWorkingSetBytes / 1048576.0, 1),
                },
                assertions,
            };

            AtomicFile.WriteJson(fullReportPath, report, ReportJsonOptions);
            Console.WriteLine($"Report: {fullReportPath}");
        }

        Console.WriteLine($"Wrote {fullOutputPath} ({imageWidth}x{imageHeight}, png, pixelsPerTile {pixelsPerTile}).");
        foreach (MarkerCountAssertion assertion in assertions)
            Console.WriteLine($"ASSERT {assertion.Name}: {(assertion.Passed ? "PASS" : "FAIL")} (expected {assertion.Expected}, actual {assertion.Actual})");

        return ExitCodes.Success;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: terrascope export <file.wld> --output <map.png> [options]");
        Console.WriteLine("  --pixels-per-tile <1|2>  export pixels per tile (default 2); NOT viewport zoom");
        Console.WriteLine("                             --pixels-per-tile 2 => 2x2 px per tile");
        Console.WriteLine("                             --pixels-per-tile is the only spelling; old --scale is rejected");
        Console.WriteLine("  --items <json>      replace the ItemCatalog JSON");
        Console.WriteLine("  --colors <json>     replace the tile color table JSON used by the locator/report; terrain is always TerraMap dynamic");
        Console.WriteLine("  --ores <json>       replace the OreCatalog JSON");
        Console.WriteLine("  --report <json>     optional audit report path; export writes no JSON by default");
        Console.WriteLine();
        Console.WriteLine("PNG contains terrain only: no Chest/Pot/Ore markers, legend band, legend text or ore-choice note.");
        Console.WriteLine("No .markers.json manifest is written; old --markers/--no-markers/--no-legend options are not accepted.");
        Console.WriteLine("export writes lossless PNG only.");
        Console.WriteLine("Use viewport --zoom for the live viewport's 16*zoom pixel tile grid.");
        Console.WriteLine();
        ExitCodes.PrintTable();
    }
}
