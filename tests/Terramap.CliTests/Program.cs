using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Terramap.CliTests;

internal static class Program
{
    private static int _checks;
    private static string _cliPath = "";
    private static string _repoRoot = "";
    private static string _fixturePath = "";

    public static async Task<int> Main()
    {
        try
        {
            _repoRoot = FindRepoRoot();
            _cliPath = FindCliPath(_repoRoot);
            _fixturePath = Path.Combine(_repoRoot, "tests", "Fixtures", "v1.4.6.2.wld");
            if (!File.Exists(_fixturePath))
                throw new TestFailure($"missing fixture: {_fixturePath}");

            string temporaryDirectory = Path.Combine(Path.GetTempPath(), "terramap-cli-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(temporaryDirectory);
            try
            {
                await RunCliTests(temporaryDirectory);
            }
            finally
            {
                if (Directory.Exists(temporaryDirectory)) Directory.Delete(temporaryDirectory, recursive: true);
            }

            Console.WriteLine($"PASS: {_checks} CLI process checks.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"FAIL after {_checks} CLI checks: {exception}");
            return 1;
        }
    }

    private static async Task RunCliTests(string temporaryDirectory)
    {
        // Help and the single exit-code table: all four commands must advertise
        // exactly the same 0/1/2/3/4/5 meanings, and help itself must exit 0.
        CommandResult topHelp = await RunCliAsync("--help");
        CheckHelp(topHelp, "top-level --help");
        Check(topHelp.Stdout.Contains("--pixels-per-tile", StringComparison.Ordinal), "top help names export --pixels-per-tile");
        Check(topHelp.Stdout.Contains("--zoom", StringComparison.Ordinal), "top help names viewport --zoom");
        Check(topHelp.Stdout.Contains("old --scale option is intentionally rejected", StringComparison.Ordinal),
            "top help explains the removed --scale option");

        CommandResult exportHelp = await RunCliAsync("export", "--help");
        CheckHelp(exportHelp, "export --help");
        Check(exportHelp.Stdout.Contains("NOT viewport zoom", StringComparison.Ordinal), "export help states the unit difference");
        Check(exportHelp.Stdout.Contains("lossless PNG only", StringComparison.Ordinal), "export help says PNG-only");
        Check(!exportHelp.Stdout.Contains("--terramap-colors", StringComparison.Ordinal),
            "export help no longer advertises the removed color-style switch");
        Check(!exportHelp.Stdout.Contains("--quality", StringComparison.Ordinal), "export help no longer offers --quality");
        CommandResult viewportHelp = await RunCliAsync("viewport", "--help");
        CheckHelp(viewportHelp, "viewport --help");
        Check(viewportHelp.Stdout.Contains("unit: screen pixels, NOT tiles", StringComparison.Ordinal),
            "viewport help says pan-dx is screen pixels");
        Check(viewportHelp.Stdout.Contains("always TerraMap dynamic", StringComparison.Ordinal),
            "viewport help says TerraMap dynamic colors are always used");
        Check(viewportHelp.Stdout.Contains("|D| >= width triggers a full-frame redraw", StringComparison.Ordinal),
            "viewport help explains full-redraw threshold");
        CommandResult seedHelp = await RunCliAsync("seed", "--help");
        CheckHelp(seedHelp, "seed --help");
        CommandResult parseHelp = await RunCliAsync("parse", "--help");
        CheckHelp(parseHelp, "parse --help");

        // Old --scale is deliberately not accepted in either command.
        string rejectedPng = Path.Combine(temporaryDirectory, "rejected.png");
        CommandResult exportOldScale = await RunCliAsync(
            "export", _fixturePath, "--output", rejectedPng, "--scale", "1");
        Check(exportOldScale.ExitCode == 2, "export --scale exits 2");
        Check(exportOldScale.Stderr.Contains("--pixels-per-tile", StringComparison.Ordinal),
            "export --scale error points to --pixels-per-tile");
        Check(!File.Exists(rejectedPng), "rejected export writes no image");

        CommandResult viewportOldScale = await RunCliAsync(
            "viewport", _fixturePath, "--center", "2100,600", "--width", "320", "--height", "180",
            "--output", rejectedPng, "--scale", "2");
        Check(viewportOldScale.ExitCode == 2, "viewport --scale exits 2");
        Check(viewportOldScale.Stderr.Contains("--zoom", StringComparison.Ordinal),
            "viewport --scale error points to --zoom");
        Check(!File.Exists(rejectedPng), "rejected viewport writes no image");

        // PNG-only export: JPEG-looking or other extensions are usage errors.
        string exportJpg = Path.Combine(temporaryDirectory, "export.jpg");
        CommandResult exportJpgResult = await RunCliAsync(
            "export", _fixturePath, "--output", exportJpg);
        Check(exportJpgResult.ExitCode == 2, "export .jpg output exits 2");
        Check(exportJpgResult.Stderr.Contains("仅支持 PNG", StringComparison.Ordinal), "export .jpg error says PNG only");
        Check(!File.Exists(exportJpg), "rejected export .jpg writes no file");

        string exportQualityOutput = Path.Combine(temporaryDirectory, "quality-should-not-exist.png");
        CommandResult exportQuality = await RunCliAsync(
            "export", _fixturePath, "--output", exportQualityOutput, "--quality", "94");
        Check(exportQuality.ExitCode == 2, "export --quality exits 2");
        Check(exportQuality.Stderr.Contains("--quality", StringComparison.Ordinal), "export --quality is reported as removed");
        Check(!File.Exists(exportQualityOutput), "rejected export --quality writes no file");

        // Stage 15: a real 1x whole-map export is terrain-only by default and writes no JSON.
        string exportPng = Path.Combine(temporaryDirectory, "export.png");
        string exportReport = Path.Combine(temporaryDirectory, "export.report.json");
        string exportMarkers = Path.Combine(temporaryDirectory, "export.markers.json");
        CommandResult export = await RunCliAsync(
            "export", _fixturePath, "--output", exportPng, "--pixels-per-tile", "1");
        Check(export.ExitCode == 0, "export --pixels-per-tile 1 exits 0");
        Check(export.Stdout.Contains("pixelsPerTile 1", StringComparison.Ordinal), "export summary prints pixelsPerTile");
        Check(File.Exists(exportPng), "export writes the image");
        Check(!File.Exists(exportReport), "default export writes no .report.json");
        Check(!export.Stdout.Contains("Report:", StringComparison.Ordinal),
            "default export prints no Report line");
        Check(!File.Exists(exportMarkers), "Stage 14 export writes no .markers.json manifest");
        Check(!export.Stdout.Contains("Markers:", StringComparison.Ordinal) &&
              !export.Stdout.Contains("worldOreChoice", StringComparison.Ordinal),
            "Stage 14 export stdout no longer prints marker counts or worldOreChoice");
        (uint exportWidth, uint exportHeight) = ReadPngSize(exportPng);
        Check(exportWidth == 4200 && exportHeight == 1200,
            "Stage 14 export PNG is exactly 4200 x 1200 (no legend band)");
        string exportHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(exportPng))).ToLowerInvariant();
        Check(exportHash == "3d20f9c11a6896c3077ea8dc0fe702a4c27028d651dd607d2799f7b87ca56ada",
            "Stage 14 default 1px fixture export hash matches the terrain-only baseline");

        // --report remains an explicit opt-in audit/provenance JSON.
        string exportWithReportPng = Path.Combine(temporaryDirectory, "export-with-report.png");
        CommandResult reportExport = await RunCliAsync(
            "export", _fixturePath, "--output", exportWithReportPng, "--pixels-per-tile", "1",
            "--report", exportReport);
        Check(reportExport.ExitCode == 0 && File.Exists(exportWithReportPng) &&
              File.Exists(exportReport),
            "explicit --report writes the optional report JSON beside the PNG");
        Check(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                  File.ReadAllBytes(exportWithReportPng))).ToLowerInvariant() == exportHash,
            "explicit --report does not change the exported PNG bytes");
        using (JsonDocument report = JsonDocument.Parse(File.ReadAllText(exportReport)))
        {
            JsonElement image = report.RootElement.GetProperty("image");
            Check(image.GetProperty("pixelsPerTile").GetInt32() == 1, "export report has image.pixelsPerTile");
            Check(image.GetProperty("scale").GetInt32() == 1, "export report keeps legacy image.scale alias");
            Check(image.GetProperty("format").GetString() == "png", "export report says image.format is png");
            Check(image.GetProperty("sha256").GetString() == exportHash, "export report image.sha256 matches the PNG");
            Check(image.GetProperty("fileName").GetString() == "export-with-report.png",
                "export report names the PNG it accompanies");
            Check(image.GetProperty("height").GetInt32() ==
                  image.GetProperty("mapPixelHeight").GetInt32(),
                "Stage 14 report height equals mapPixelHeight");
            Check(!image.TryGetProperty("legendBandHeight", out _),
                "Stage 14 report has no image.legendBandHeight field");
            Check(!image.TryGetProperty("jpegQuality", out _), "export report has no jpegQuality field");
            Check(!report.RootElement.TryGetProperty("markers", out _),
                "Stage 14 report has no markers object (and therefore no oreByKind)");
            Check(!report.RootElement.TryGetProperty("legend", out _),
                "Stage 14 report has no legend object");
            Check(!report.RootElement.TryGetProperty("worldOreChoice", out _),
                "Stage 14 report has no worldOreChoice object");
            Check(!File.ReadAllText(exportReport).Contains("oreByKind", StringComparison.Ordinal),
                "Stage 14 report has no oreByKind field");
            Check(report.RootElement.GetProperty("assertions").GetArrayLength() == 6,
                "Stage 14 report keeps six data-layer locator assertions");
            Check(report.RootElement.GetProperty("scan").GetProperty("potHitCount").GetInt32() > 0 &&
                  report.RootElement.GetProperty("scan").GetProperty("oreHitCount").GetInt32() > 0,
                "Stage 14 report keeps ItemLocator scan statistics");
            Check(report.RootElement.GetProperty("tables").GetProperty("tileColorStyle").GetString() ==
                  "terramap-1.4.5-dynamic",
                "default export records the sole TerraMap dynamic color style");
            Check(report.RootElement.GetProperty("tables").GetProperty("tilePaletteId").GetString() ==
                  "terramap-1.4.5-dynamic",
                "default export presentation table also identifies TerraMap dynamic");
        }

        var obsoleteExportOptions = new (string Flag, string OutputName, string[] Values)[]
        {
            ("--no-markers", "no-markers.png", ["--no-markers"]),
            ("--no-legend", "no-legend.png", ["--no-legend"]),
            ("--no-markers-and-no-legend", "both-flags.png", ["--no-markers", "--no-legend"]),
            ("--markers", "markers-flag.png", ["--markers", Path.Combine(temporaryDirectory, "removed.markers.json")]),
        };
        foreach (var (flag, outputName, values) in obsoleteExportOptions)
        {
            string removedPng = Path.Combine(temporaryDirectory, outputName);
            string expectedUnknown = values[0];
            var removedArgs = new List<string>
            {
                "export", _fixturePath, "--output", removedPng, "--pixels-per-tile", "1",
            };
            removedArgs.AddRange(values);
            CommandResult removed = await RunCliAsync(removedArgs.ToArray());
            Check(removed.ExitCode == 2 && !File.Exists(removedPng) &&
                  removed.Stderr.Contains("Unknown option: " + expectedUnknown, StringComparison.Ordinal),
                $"Stage 14 rejects obsolete export option {flag} without writing an image " +
                $"(exit={removed.ExitCode}, exists={File.Exists(removedPng)}, expected={expectedUnknown}, " +
                $"stderr={removed.Stderr.Replace("\r", " ").Replace("\n", " ").Trim()})");
        }
        Check(!File.Exists(exportMarkers),
            "removed --markers path is never created");

        CommandResult removedStyleFlag = await RunCliAsync(
            "export", _fixturePath, "--output", Path.Combine(temporaryDirectory, "should-not-exist.png"),
            "--pixels-per-tile", "1", "--terramap-colors");
        Check(removedStyleFlag.ExitCode == 2 && !File.Exists(
                  Path.Combine(temporaryDirectory, "should-not-exist.png")),
            "removed --terramap-colors flag is rejected and writes nothing");

        // Viewport single-frame PNG (lossless output only).
        string singlePng = Path.Combine(temporaryDirectory, "single.png");
        CommandResult single = await RunCliAsync(
            "viewport", _fixturePath, "--center", "2100,600", "--width", "320", "--height", "180",
            "--zoom", "2", "--output", singlePng);
        Check(single.ExitCode == 0, "viewport single frame exits 0");
        Check(File.Exists(singlePng), "viewport writes single PNG");
        Check(ReadPngSize(singlePng) == (320u, 180u), "viewport single PNG is 320x180");
        Check(single.Stdout.Contains("zoom 2", StringComparison.Ordinal) &&
              single.Stdout.Contains("tile 32px", StringComparison.Ordinal),
            "viewport summary explains zoom 2 as 32 px per tile");

        string jpg = Path.Combine(temporaryDirectory, "frame.jpg");
        CommandResult viewportJpg = await RunCliAsync(
            "viewport", _fixturePath, "--center", "2100,600", "--width", "320", "--height", "180",
            "--zoom", "1", "--output", jpg);
        Check(viewportJpg.ExitCode == 2, "viewport rejects JPEG output");
        Check(!File.Exists(jpg), "viewport JPEG rejection writes no file");

        // Pan sequence: uses screen pixels, writes only the final frame.
        string panPng = Path.Combine(temporaryDirectory, "pan.png");
        CommandResult pan = await RunCliAsync(
            "viewport", _fixturePath, "--center", "2100,600", "--width", "320", "--height", "180",
            "--zoom", "1", "--output", panPng, "--pan-frames", "6", "--pan-dx", "3");
        Check(pan.ExitCode == 0, "viewport pan smoke exits 0");
        Check(File.Exists(panPng) && ReadPngSize(panPng) == (320u, 180u), "pan smoke writes the final 320x180 PNG");
        Check(pan.Stdout.Contains("Pan sequence: frames=6, dx=3 screen px/frame", StringComparison.Ordinal),
            "pan sequence reports screen-pixel dx");
        Check(pan.Stdout.Contains("panFullRedrawFrames=0/6", StringComparison.Ordinal),
            "small pan uses incremental path for all six frames");
        Check(pan.Stdout.Contains("Final frame: fullRedraw=False", StringComparison.Ordinal),
            "small pan final frame is incremental");

        string panFullPng = Path.Combine(temporaryDirectory, "pan-full.png");
        CommandResult panFull = await RunCliAsync(
            "viewport", _fixturePath, "--center", "2100,600", "--width", "320", "--height", "180",
            "--zoom", "1", "--output", panFullPng, "--pan-frames", "1", "--pan-dx", "320");
        Check(panFull.ExitCode == 0, "viewport |dx|>=width smoke exits 0");
        Check(panFull.Stdout.Contains("panFullRedrawFrames=1/1", StringComparison.Ordinal),
            "|dx|>=width reports a pan full redraw");
        Check(panFull.Stdout.Contains("Final frame: fullRedraw=True, overlapPixels=0", StringComparison.Ordinal),
            "|dx|>=width reports fullRedraw=True and overlapPixels=0");

        // Seed B mode: validate then exit 5; invalid input exits 2.
        CommandResult seed = await RunCliAsync("seed", "12345", "--size", "small");
        Check(seed.ExitCode == 5, "valid seed request exits 5");
        Check(seed.Stderr.Contains("not implemented", StringComparison.OrdinalIgnoreCase) &&
              seed.Stderr.Contains("Terraria server", StringComparison.Ordinal),
            "seed explains WorldGen is not implemented and a server-generated .wld is required");
        CommandResult seedInvalid = await RunCliAsync("seed", "12345", "--size", "enormous");
        Check(seedInvalid.ExitCode == 2, "invalid seed --size exits 2");
        CommandResult seedMissing = await RunCliAsync("seed", "12345");
        Check(seedMissing.ExitCode == 2, "seed missing --size exits 2");

        // Regression: a world format/version problem must exit 3, not 4.
        string futureWorld = Path.Combine(temporaryDirectory, "future-version.wld");
        byte[] futureBytes = File.ReadAllBytes(_fixturePath);
        BinaryPrimitives.WriteUInt32LittleEndian(futureBytes.AsSpan(0, 4), 330);
        File.WriteAllBytes(futureWorld, futureBytes);
        CommandResult future = await RunCliAsync("parse", futureWorld);
        Check(future.ExitCode == 3, "unsupported world version exits 3 (world format)");
        Check(future.Stderr.Contains("World format error", StringComparison.Ordinal),
            "unsupported version is reported as World format error");

        string sidecarWorld = Path.Combine(temporaryDirectory, "ignored-sidecar.wld");
        File.Copy(_fixturePath, sidecarWorld);
        File.WriteAllText(Path.ChangeExtension(sidecarWorld, ".twld"), "ignored; no longer read");
        CommandResult sidecarParse = await RunCliAsync("parse", sidecarWorld, "--json");
        Check(sidecarParse.ExitCode == 0, "a leftover .twld file is ignored and does not block .wld parsing");
        using (JsonDocument sidecar = JsonDocument.Parse(sidecarParse.Stdout))
        {
            JsonElement root = sidecar.RootElement;
            Check(!root.TryGetProperty("IsTModLoader", out _) &&
                  !root.TryGetProperty("TModLoaderSupportLevel", out _) &&
                  !root.TryGetProperty("TModLoaderNotice", out _),
                "removed tModLoader fields do not reappear when a .twld is present");
        }
        CommandResult vanillaParse = await RunCliAsync("parse", _fixturePath, "--json");
        using (JsonDocument vanilla = JsonDocument.Parse(vanillaParse.Stdout))
        {
            Check(vanilla.RootElement.GetProperty("SpawnX").GetInt32() == 2105 &&
                  vanilla.RootElement.GetProperty("SpawnY").GetInt32() == 286,
                "parse JSON exposes the world spawn coordinates");
        }

        CommandResult missing = await RunCliAsync("parse", Path.Combine(temporaryDirectory, "missing.wld"));
        Check(missing.ExitCode == 4, "missing world file exits 4 (I/O)");
    }

    private static void CheckHelp(CommandResult result, string label)
    {
        Check(result.ExitCode == 0, $"{label} exits 0");
        string combined = result.Stdout + result.Stderr;
        foreach (string line in new[]
                 {
                     "  0  success",
                     "  1  unexpected internal error or failed verification assertion",
                     "  2  command or argument error",
                     "  3  world file format error (including unsupported versions)",
                     "  4  file I/O or data-table error",
                     "  5  seed: generate a .wld with the Terraria server first",
                 })
        {
            Check(combined.Contains(line, StringComparison.Ordinal), $"{label} contains exit-code row '{line.Trim()}'");
        }
    }

    private static async Task<CommandResult> RunCliAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo
        {
            FileName = _cliPath,
            WorkingDirectory = _repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new TestFailure($"could not start CLI: {_cliPath}");
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return new CommandResult(process.ExitCode, await stdout, await stderr);
    }

    private static (uint Width, uint Height) ReadPngSize(string path)
    {
        byte[] header = File.ReadAllBytes(path);
        if (header.Length < 24 || header[0] != 0x89 || header[1] != 0x50 || header[2] != 0x4E || header[3] != 0x47)
            throw new TestFailure($"not a PNG: {path}");
        return (BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(16, 4)),
            BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(20, 4)));
    }

    private static string FindRepoRoot()
    {
        string[] starts = [Environment.CurrentDirectory, AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
            {
                if (File.Exists(Path.Combine(directory.FullName, "data", "tile-color-table.json")) &&
                    Directory.Exists(Path.Combine(directory.FullName, "tests", "Fixtures")))
                    return directory.FullName;
            }
        }

        throw new TestFailure("could not locate repository root from current directory or test binary directory");
    }

    private static string FindCliPath(string repoRoot)
    {
        string executable = Path.Combine(repoRoot, "src", "Terramap.Cli", "bin", "Release", "net8.0",
            OperatingSystem.IsWindows() ? "terrascope.exe" : "terrascope");
        if (File.Exists(executable)) return executable;

        string dll = Path.Combine(repoRoot, "src", "Terramap.Cli", "bin", "Release", "net8.0", "terrascope.dll");
        if (File.Exists(dll) && File.Exists(Path.Combine(repoRoot, "src", "Terramap.Cli", "bin", "Release", "net8.0", "data", "tile-color-table.json")))
            return dll;

        throw new TestFailure("CLI build output was not found; build src/Terramap.Cli in Release first.");
    }

    private static void Check(bool condition, string description)
    {
        _checks++;
        if (!condition) throw new TestFailure(description);
    }

    private readonly record struct CommandResult(int ExitCode, string Stdout, string Stderr);

    private sealed class TestFailure(string message) : Exception(message);
}
