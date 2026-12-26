using System.IO;
using System.Text.Json;
using Terramap.Core.Model;

namespace Terramap.Gui.Services;

internal sealed record WorldHistoryEntry(
    string FilePath,
    string WorldName,
    Guid WorldGuid,
    uint FileVersion,
    int TilesWide,
    int TilesHigh,
    long FileSizeBytes,
    bool IsFavorite,
    DateTimeOffset LastOpenedUtc);

/// <summary>
/// Stores the last verified local texture root plus the recent/favourite world
/// list. A green build with a terramap.portable marker writes beside the
/// executable; decoded game pixels are intentionally never stored there.
/// The schema is still version 1 and older texture-only files are accepted.
/// </summary>
internal sealed class TextureSettingsStore
{
    private const int MaxRecentNonFavorite = 20;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _primaryPath;
    private readonly string _fallbackPath;
    private readonly bool _portable;
    private readonly List<WorldHistoryEntry> _recentWorlds = [];

    private TextureSettingsStore(string primaryPath, string fallbackPath, bool portable)
    {
        _primaryPath = primaryPath;
        _fallbackPath = fallbackPath;
        _portable = portable;
    }

    public string? TextureRoot { get; private set; }
    public string SettingsPath { get; private set; } = string.Empty;
    public string? Warning { get; private set; }
    public IReadOnlyList<WorldHistoryEntry> RecentWorlds => _recentWorlds;
    public bool IsPortable => _portable;

    public static TextureSettingsStore Load()
    {
        string baseDirectory = AppContext.BaseDirectory;
        string localDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Terramap");
        bool portable = File.Exists(Path.Combine(baseDirectory, "terramap.portable"));
        string? overridePath = Environment.GetEnvironmentVariable("TERRAMAP_SETTINGS_PATH");
        var store = !string.IsNullOrWhiteSpace(overridePath)
            ? new TextureSettingsStore(Path.GetFullPath(overridePath), Path.GetFullPath(overridePath), portable)
            : new TextureSettingsStore(
                portable ? Path.Combine(baseDirectory, "portable-data", "settings.json")
                         : Path.Combine(localDirectory, "settings.json"),
                Path.Combine(localDirectory, "settings.json"),
                portable);
        store.ReadBestAvailable();
        return store;
    }

    public bool TrySaveTextureRoot(string root, out string? warning)
    {
        string? previous = TextureRoot;
        TextureRoot = root;
        if (TryPersist(out warning)) return true;
        TextureRoot = previous;
        return false;
    }

    public void RecordWorldOpened(WorldDocument document, string worldPath, DateTimeOffset openedAt)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(worldPath);
        WorldHeader header = document.Header;
        int existingIndex = FindIndex(header.WorldGuid, worldPath);
        bool isFavorite = existingIndex >= 0 && _recentWorlds[existingIndex].IsFavorite;
        var entry = new WorldHistoryEntry(
            Path.GetFullPath(worldPath), header.WorldName, header.WorldGuid, header.FileVersion,
            header.TilesWide, header.TilesHigh, new FileInfo(worldPath).Length, isFavorite, openedAt);
        if (existingIndex >= 0) _recentWorlds.RemoveAt(existingIndex);
        _recentWorlds.Insert(0, entry);
        TrimNonFavorites();
        TryPersist(out string? warning);
        if (warning is not null) Warning = warning;
    }

    public void SetFavorite(WorldDocument document, string worldPath, bool favorite, DateTimeOffset updatedAt)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(worldPath);
        WorldHeader header = document.Header;
        int index = FindIndex(header.WorldGuid, worldPath);
        if (index >= 0)
        {
            _recentWorlds[index] = _recentWorlds[index] with { IsFavorite = favorite };
        }
        else
        {
            _recentWorlds.Insert(0, new WorldHistoryEntry(
                Path.GetFullPath(worldPath), header.WorldName, header.WorldGuid, header.FileVersion,
                header.TilesWide, header.TilesHigh, new FileInfo(worldPath).Length, favorite, updatedAt));
        }

        TryPersist(out string? warning);
        if (warning is not null) Warning = warning;
    }

    private int FindIndex(Guid worldGuid, string worldPath)
    {
        string fullPath;
        try { fullPath = Path.GetFullPath(worldPath); }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            fullPath = worldPath;
        }

        return _recentWorlds.FindIndex(entry => entry.WorldGuid == worldGuid ||
                                                string.Equals(entry.FilePath, fullPath,
                                                    StringComparison.OrdinalIgnoreCase));
    }

    private void TrimNonFavorites()
    {
        int nonFavorites = 0;
        _recentWorlds.RemoveAll(entry => !entry.IsFavorite && ++nonFavorites > MaxRecentNonFavorite);
    }

    private bool TryPersist(out string? warning)
    {
        warning = null;
        try
        {
            WriteAtomic(_primaryPath);
            SettingsPath = _primaryPath;
            Warning = null;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (!string.Equals(_primaryPath, _fallbackPath, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    WriteAtomic(_fallbackPath);
                    SettingsPath = _fallbackPath;
                    warning = "程序目录不可写，设置已改存到本机用户配置；它不会随绿色文件夹拷贝。";
                    Warning = warning;
                    return true;
                }
                catch (Exception fallbackException) when (fallbackException is IOException or UnauthorizedAccessException)
                {
                }
            }
            warning = $"无法保存设置（{exception.Message}）；本次会话仍可使用。";
            Warning = warning;
            return false;
        }
    }

    private void ReadBestAvailable()
    {
        string? firstError = null;
        string[] paths = new[] { _primaryPath, _fallbackPath }
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (string path in paths)
        {
            if (!File.Exists(path)) continue;
            SettingsPath = path;
            try
            {
                SettingsDto? dto = JsonSerializer.Deserialize<SettingsDto>(
                    File.ReadAllText(path), JsonOptions);
                if (dto?.SchemaVersion == 1)
                {
                    TextureRoot = string.IsNullOrWhiteSpace(dto.TextureRoot) ? null : dto.TextureRoot;
                    _recentWorlds.Clear();
                    foreach (WorldHistoryDto history in dto.RecentWorlds ?? [])
                    {
                        if (string.IsNullOrWhiteSpace(history.FilePath) ||
                            string.IsNullOrWhiteSpace(history.WorldName) ||
                            history.WorldGuid == Guid.Empty) continue;
                        _recentWorlds.Add(new WorldHistoryEntry(
                            history.FilePath, history.WorldName, history.WorldGuid, history.FileVersion,
                            history.TilesWide, history.TilesHigh, history.FileSizeBytes,
                            history.IsFavorite, history.LastOpenedUtc));
                    }
                    return;
                }
                firstError ??= "设置的 schemaVersion 不受支持";
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
            {
                firstError ??= $"读取设置失败（{exception.Message}）";
            }
        }
        SettingsPath = _primaryPath;
        Warning = firstError;
    }

    private void WriteAtomic(string path)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            var dto = new SettingsDto
            {
                SchemaVersion = 1,
                TextureRoot = TextureRoot,
                RecentWorlds = _recentWorlds.Select(entry => new WorldHistoryDto
                {
                    FilePath = entry.FilePath,
                    WorldName = entry.WorldName,
                    WorldGuid = entry.WorldGuid,
                    FileVersion = entry.FileVersion,
                    TilesWide = entry.TilesWide,
                    TilesHigh = entry.TilesHigh,
                    FileSizeBytes = entry.FileSizeBytes,
                    IsFavorite = entry.IsFavorite,
                    LastOpenedUtc = entry.LastOpenedUtc,
                }).ToList(),
            };
            File.WriteAllText(temporary, JsonSerializer.Serialize(dto, JsonOptions));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private sealed class SettingsDto
    {
        public int SchemaVersion { get; set; }
        public string? TextureRoot { get; set; }
        public List<WorldHistoryDto>? RecentWorlds { get; set; }
    }

    private sealed class WorldHistoryDto
    {
        public string? FilePath { get; set; }
        public string? WorldName { get; set; }
        public Guid WorldGuid { get; set; }
        public uint FileVersion { get; set; }
        public int TilesWide { get; set; }
        public int TilesHigh { get; set; }
        public long FileSizeBytes { get; set; }
        public bool IsFavorite { get; set; }
        public DateTimeOffset LastOpenedUtc { get; set; }
    }
}
