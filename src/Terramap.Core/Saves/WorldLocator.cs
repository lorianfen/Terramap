using System.Buffers.Binary;
using System.Globalization;
using Microsoft.Win32;
using Terramap.Core.Parser;

namespace Terramap.Core.Saves;

public sealed record WorldSearchRoot(string DirectoryPath, string Label);

public sealed record WorldSaveCandidate(
    string FilePath,
    long Length,
    DateTime LastWriteTimeUtc,
    string SourceLabel,
    uint? WorldVersion,
    bool VersionSupported)
{
    public string FileName => Path.GetFileName(FilePath);
    public string DisplayName => Path.GetFileNameWithoutExtension(FilePath);
    public string VersionText => WorldVersion is uint version
        ? (VersionSupported ? $"世界格式 v{version}" : $"不支持的版本 v{version}")
        : "版本未知";
    public string SizeText => Length >= 1048576
        ? string.Create(CultureInfo.InvariantCulture, $"{Length / 1048576.0:0.0} MB")
        : string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, Length / 1024)} KB");
    public string ModifiedText => LastWriteTimeUtc.ToLocalTime()
        .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    public string DetailsText => $"{SourceLabel} · {VersionText} · {SizeText} · {ModifiedText}";
}

public sealed record WorldSearchResult(
    IReadOnlyList<WorldSearchRoot> Roots,
    IReadOnlyList<WorldSaveCandidate> Worlds,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Finds .wld files only in the usual Terraria save locations (and optionally
/// the folder of the world that is already open). It never scans a whole
/// drive and never writes to a world file.
/// </summary>
public static class WorldLocator
{
    private const string TerrariaAppId = "105600";

    public static IReadOnlyList<WorldSearchRoot> GetKnownWorldRoots(string? additionalDirectory = null)
    {
        var roots = new List<WorldSearchRoot>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? directory, string label)
        {
            if (string.IsNullOrWhiteSpace(directory)) return;
            try
            {
                string fullPath = Path.GetFullPath(directory);
                if (Directory.Exists(fullPath) && seen.Add(fullPath))
                    roots.Add(new WorldSearchRoot(fullPath, label));
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or
                                                  UnauthorizedAccessException or NotSupportedException)
            {
                // An inaccessible optional location must not prevent the other
                // locations from being listed.
            }
        }

        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(documents))
        {
            string terraria = Path.Combine(documents, "My Games", "Terraria");
            Add(Path.Combine(terraria, "Worlds"), "Terraria 存档");
        }

        string? steamRoot = FindSteamRoot();
        if (steamRoot is not null)
        {
            string userData = Path.Combine(steamRoot, "userdata");
            foreach (string accountDirectory in SafeEnumerateDirectories(userData))
            {
                if (!long.TryParse(Path.GetFileName(accountDirectory), NumberStyles.None,
                        CultureInfo.InvariantCulture, out _))
                    continue;

                string remote = Path.Combine(accountDirectory, TerrariaAppId, "remote");
                Add(Path.Combine(remote, "worlds"), "Steam 云存档");
                Add(remote, "Steam 云存档");
            }
        }

        Add(additionalDirectory, "当前世界目录");
        return roots;
    }

    public static WorldSearchResult FindKnownWorlds(string? additionalDirectory = null) =>
        FindWorlds(GetKnownWorldRoots(additionalDirectory));

    public static WorldSaveCandidate DescribeFile(string path, string sourceLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        var info = new FileInfo(fullPath);
        info.Refresh();
        if (!info.Exists) throw new FileNotFoundException("World file was not found.", fullPath);
        (uint? version, bool supported) = ReadVersion(fullPath);
        return new WorldSaveCandidate(fullPath, info.Length, info.LastWriteTimeUtc,
            sourceLabel, version, supported);
    }

    public static WorldSearchResult FindWorlds(IEnumerable<WorldSearchRoot> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);

        var existingRoots = new List<WorldSearchRoot>();
        var warnings = new List<string>();
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (WorldSearchRoot root in roots)
        {
            if (string.IsNullOrWhiteSpace(root.DirectoryPath)) continue;
            string directory;
            try
            {
                directory = Path.GetFullPath(root.DirectoryPath);
            }
            catch (Exception exception) when (exception is ArgumentException or IOException or
                                                  UnauthorizedAccessException or NotSupportedException)
            {
                warnings.Add(exception.Message);
                continue;
            }

            if (!seenRoots.Add(directory)) continue;
            if (!Directory.Exists(directory))
            {
                warnings.Add($"目录不存在：{directory}");
                continue;
            }

            existingRoots.Add(new WorldSearchRoot(directory, root.Label));
        }

        var worlds = new List<WorldSaveCandidate>();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (WorldSearchRoot root in existingRoots)
        {
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root.DirectoryPath, "*.wld",
                        SearchOption.TopDirectoryOnly)
                    .Where(file => file.EndsWith(".wld", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                  System.Security.SecurityException)
            {
                warnings.Add($"{root.DirectoryPath}：{exception.Message}");
                continue;
            }

            try
            {
                foreach (string file in files)
                {
                    try
                    {
                        string fullPath = Path.GetFullPath(file);
                        if (!seenFiles.Add(fullPath)) continue;
                        var info = new FileInfo(fullPath);
                        info.Refresh();
                        if (!info.Exists) continue;
                        (uint? version, bool supported) = ReadVersion(fullPath);
                        worlds.Add(new WorldSaveCandidate(
                            fullPath, info.Length, info.LastWriteTimeUtc, root.Label, version, supported));
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                          ArgumentException or NotSupportedException)
                    {
                        warnings.Add($"{file}：{exception.Message}");
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                                  System.Security.SecurityException)
            {
                warnings.Add($"{root.DirectoryPath}：{exception.Message}");
            }
        }

        WorldSaveCandidate[] ordered = worlds
            .OrderByDescending(world => world.LastWriteTimeUtc)
            .ThenBy(world => world.FilePath, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new WorldSearchResult(existingRoots, ordered, warnings);
    }

    private static (uint? Version, bool Supported) ReadVersion(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            Span<byte> versionBytes = stackalloc byte[4];
            int read = 0;
            while (read < versionBytes.Length)
            {
                int next = stream.Read(versionBytes[read..]);
                if (next == 0) break;
                read += next;
            }

            if (read < versionBytes.Length) return (null, false);
            uint version = BinaryPrimitives.ReadUInt32LittleEndian(versionBytes);
            return (version, WorldVersionProfile.IsSupported(version));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              NotSupportedException)
        {
            return (null, false);
        }
    }

    private static string? FindSteamRoot()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string steamPath && Directory.Exists(steamPath))
                return Path.GetFullPath(steamPath);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              System.Security.SecurityException)
        {
            // Fall through to the usual install folders.
        }

        string[] probableRoots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Steam"),
        ];
        return probableRoots.FirstOrDefault(Directory.Exists);
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string directory)
    {
        try
        {
            return Directory.GetDirectories(directory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
                                              System.Security.SecurityException)
        {
            return [];
        }
    }
}
