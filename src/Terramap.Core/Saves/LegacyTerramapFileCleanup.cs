using System.Text.Json;
using Terramap.Core.Model;

namespace Terramap.Core.Saves;

/// <summary>
/// Removes files written by the retired right-click-note and export-marker
/// features. Only our two exact note-sidecar suffixes and marker manifests
/// whose schema/world fingerprint matches are touched; no wildcard deletion
/// outside the opened world's directory or a chosen export target occurs.
/// </summary>
public sealed record LegacyTerramapCleanupResult(
    int NoteSidecarsDeleted,
    int MarkerManifestsDeleted,
    int FailedDeletes);

public static class LegacyTerramapFileCleanup
{
    public const string NoteSidecarSuffix = ".terramap-notes.json";
    public const string NoteBackupSuffix = ".terramap-notes.bak.json";

    public static LegacyTerramapCleanupResult CleanupForWorld(
        string worldPath, WorldHeader header)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(worldPath);
        ArgumentNullException.ThrowIfNull(header);

        int sidecars = 0;
        int manifests = 0;
        int failed = 0;
        foreach (string path in new[] { worldPath + NoteSidecarSuffix, worldPath + NoteBackupSuffix })
        {
            if (!File.Exists(path)) continue;
            if (TryDelete(path)) sidecars++;
            else failed++;
        }

        string? directory = Path.GetDirectoryName(Path.GetFullPath(worldPath));
        if (string.IsNullOrEmpty(directory)) return new(sidecars, manifests, failed);
        IEnumerable<string> candidates;
        try
        {
            candidates = Directory.EnumerateFiles(directory, "*.markers.json", SearchOption.TopDirectoryOnly)
                .ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(sidecars, manifests, failed + 1);
        }

        foreach (string path in candidates)
        {
            if (!IsOurMarkerManifest(path, header)) continue;
            if (TryDelete(path)) manifests++;
            else failed++;
        }
        return new(sidecars, manifests, failed);
    }

    public static bool DeleteLegacyMarkerManifestForOutput(string outputPath, WorldHeader header)
    {
        string path = Path.ChangeExtension(Path.GetFullPath(outputPath), ".markers.json");
        return File.Exists(path) && IsOurMarkerManifest(path, header) && TryDelete(path);
    }

    public static bool DeleteLegacyReportForOutput(string outputPath, WorldHeader header)
    {
        string fullOutputPath = Path.GetFullPath(outputPath);
        string path = Path.ChangeExtension(fullOutputPath, ".report.json");
        return File.Exists(path) && IsOurReport(path, fullOutputPath, header) && TryDelete(path);
    }

    private static bool IsOurReport(string path, string outputPath, WorldHeader header)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("schemaVersion", out JsonElement version) ||
                version.ValueKind != JsonValueKind.Number || version.GetInt32() != 1 ||
                !root.TryGetProperty("tool", out JsonElement tool) ||
                tool.ValueKind != JsonValueKind.String ||
                !(tool.GetString() ?? string.Empty).StartsWith("Terramap", StringComparison.Ordinal) ||
                !root.TryGetProperty("world", out JsonElement world) ||
                world.ValueKind != JsonValueKind.Object ||
                !world.TryGetProperty("title", out JsonElement title) ||
                !string.Equals(title.GetString(), header.WorldName, StringComparison.Ordinal) ||
                !world.TryGetProperty("tilesWide", out JsonElement wide) ||
                wide.GetInt32() != header.TilesWide ||
                !world.TryGetProperty("tilesHigh", out JsonElement high) ||
                high.GetInt32() != header.TilesHigh ||
                !root.TryGetProperty("image", out JsonElement image) ||
                image.ValueKind != JsonValueKind.Object ||
                !image.TryGetProperty("fileName", out JsonElement fileName) ||
                !string.Equals(fileName.GetString(), Path.GetFileName(outputPath),
                    StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    private static bool IsOurMarkerManifest(string path, WorldHeader header)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("schemaVersion", out JsonElement version) ||
                version.ValueKind != JsonValueKind.Number || version.GetInt32() != 1 ||
                !root.TryGetProperty("world", out JsonElement world) ||
                world.ValueKind != JsonValueKind.Object ||
                !world.TryGetProperty("title", out JsonElement title) ||
                title.ValueKind != JsonValueKind.String ||
                !string.Equals(title.GetString(), header.WorldName, StringComparison.Ordinal) ||
                !world.TryGetProperty("tilesWide", out JsonElement wide) ||
                wide.GetInt32() != header.TilesWide ||
                !world.TryGetProperty("tilesHigh", out JsonElement high) ||
                high.GetInt32() != header.TilesHigh ||
                !root.TryGetProperty("markers", out JsonElement markers) ||
                markers.ValueKind != JsonValueKind.Array)
                return false;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              JsonException or InvalidOperationException or FormatException)
        {
            return false;
        }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
