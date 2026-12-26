using System.Text;
using System.Text.RegularExpressions;
using System.Security;
using Microsoft.Win32;

namespace Terramap.Rendering.Textures;

public sealed record TerrariaTextureDiscovery(
    string? ImagesDirectory,
    string Source,
    string? Warning);

/// <summary>
/// Finds a local Terraria install's Content/Images directory. No game files
/// are bundled or copied: explicit overrides come first, then a remembered
/// verified path, then Steam's registry/library list, then bounded common paths.
/// </summary>
public static class TerrariaTextureLocator
{
    public const string EnvironmentVariable = "TERRAMAP_TEXTURE_ROOT";
    public const string LegacyEnvironmentVariable = "TERRAMAP_TEXTURE_DIR";
    public const string DisableEnvironmentVariable = "TERRAMAP_DISABLE_TEXTURES";
    public const string AutoDiscoveryEnvironmentVariable = "TERRAMAP_TEXTURE_AUTODISCOVERY";
    private static readonly Regex VdfPathPattern = new(
        "\"path\"\\s+\"((?:[^\"\\\\]|\\\\.)+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex VdfInstallDirPattern = new(
        "\"installdir\"\\s+\"([^\"]+)\"", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string? FindImagesDirectory() => Discover(null).ImagesDirectory;

    public static TerrariaTextureDiscovery Discover(string? rememberedRoot)
    {
        if (IsDisabled())
            return new TerrariaTextureDiscovery(null, "disabled", null);

        string? warning = null;
        if (TryEnvironmentPath(EnvironmentVariable, out string? imagesDirectory))
            return new TerrariaTextureDiscovery(imagesDirectory, EnvironmentVariable, null);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvironmentVariable)))
            warning = $"{EnvironmentVariable} 指向的目录不可用";

        if (TryEnvironmentPath(LegacyEnvironmentVariable, out imagesDirectory))
            return new TerrariaTextureDiscovery(imagesDirectory, LegacyEnvironmentVariable, warning);
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(LegacyEnvironmentVariable)))
            warning = JoinWarning(warning, $"{LegacyEnvironmentVariable} 指向的目录不可用");

        if (TryNormalize(rememberedRoot, out string remembered))
            return new TerrariaTextureDiscovery(remembered, "remembered", warning);
        if (!string.IsNullOrWhiteSpace(rememberedRoot))
            warning = JoinWarning(warning, "上次保存的纹理目录已失效，已跳过");

        string? autoDiscovery = Environment.GetEnvironmentVariable(AutoDiscoveryEnvironmentVariable);
        if (autoDiscovery == "0" || string.Equals(autoDiscovery, "false", StringComparison.OrdinalIgnoreCase))
            return new TerrariaTextureDiscovery(null, "automatic-disabled", warning);

        string[] steamCandidates;
        try
        {
            steamCandidates = SteamCandidates().ToArray();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SecurityException)
        {
            steamCandidates = [];
            warning = JoinWarning(warning, "无法读取 Steam 注册表/库列表");
        }
        foreach (string candidate in steamCandidates)
        {
            if (TryNormalize(candidate, out string normalized))
                return new TerrariaTextureDiscovery(normalized, "steam", warning);
        }
        foreach (string candidate in CandidateSteamRoots())
        {
            if (!TryNormalize(Path.Combine(candidate, "steamapps", "common", "Terraria"), out string normalized))
                continue;
            return new TerrariaTextureDiscovery(normalized, "common", warning);
        }

        return new TerrariaTextureDiscovery(null, "not-found", warning);
    }

    public static bool IsDisabled()
    {
        string? disabled = Environment.GetEnvironmentVariable(DisableEnvironmentVariable);
        return disabled == "1" || string.Equals(disabled, "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Normalizes an install root, a Content directory, or Content/Images itself.</summary>
    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string full = Path.GetFullPath(path);
            foreach (string candidate in new[]
                     {
                         full,
                         Path.Combine(full, "Images"),
                         Path.Combine(full, "Content", "Images"),
                     })
            {
                if (!File.Exists(Path.Combine(candidate, "Tiles_0.xnb")) &&
                    !File.Exists(Path.Combine(candidate, "Tiles_0.png"))) continue;
                normalized = candidate;
                return true;
            }
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
        }
        return false;
    }

    private static bool TryEnvironmentPath(string variable, out string? imagesDirectory)
    {
        string? value = Environment.GetEnvironmentVariable(variable);
        if (TryNormalize(value, out string normalized))
        {
            imagesDirectory = normalized;
            return true;
        }
        imagesDirectory = null;
        return false;
    }

    private static string JoinWarning(string? existing, string next) =>
        string.IsNullOrEmpty(existing) ? next : existing + "；" + next;

    private static IEnumerable<string> SteamCandidates()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string steamRoot in SteamRegistryRoots())
        {
            if (string.IsNullOrWhiteSpace(steamRoot)) continue;
            var libraryRoots = new List<string> { steamRoot };
            libraryRoots.AddRange(LibraryRootsFromVdf(Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf")));
            foreach (string libraryRoot in libraryRoots)
            {
                if (!seen.Add(libraryRoot)) continue;
                foreach (string install in InstallDirectoriesInLibrary(libraryRoot))
                {
                    if (!seen.Add(install)) continue;
                    if (TryNormalize(install, out string images))
                    {
                        yield return images;
                        yield break;
                    }
                }
            }
        }
    }

    private static IEnumerable<string> SteamRegistryRoots()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (RegistryView view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            using RegistryKey baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
            using RegistryKey? installKey = baseKey.OpenSubKey(@"SOFTWARE\Valve\Steam");
            if (installKey?.GetValue("InstallPath") is string installPath && !string.IsNullOrWhiteSpace(installPath))
                yield return installPath;
        }

        using RegistryKey? currentUser = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
        if (currentUser?.GetValue("SteamPath") is string steamPath && !string.IsNullOrWhiteSpace(steamPath))
            yield return steamPath;
        if (currentUser?.GetValue("SteamExe") is string steamExe && !string.IsNullOrWhiteSpace(steamExe))
        {
            string? directory = null;
            try
            {
                directory = Path.GetDirectoryName(steamExe);
            }
            catch (ArgumentException)
            {
            }
            if (!string.IsNullOrWhiteSpace(directory)) yield return directory;
        }
    }

    private static IEnumerable<string> LibraryRootsFromVdf(string vdfPath)
    {
        string text;
        try
        {
            if (!File.Exists(vdfPath)) yield break;
            text = File.ReadAllText(vdfPath, Encoding.UTF8);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        foreach (Match match in VdfPathPattern.Matches(text))
        {
            string path = Regex.Unescape(match.Groups[1].Value).Replace("\\\\", "\\");
            if (!string.IsNullOrWhiteSpace(path)) yield return path;
        }
    }

    private static IEnumerable<string> InstallDirectoriesInLibrary(string libraryRoot)
    {
        string common = Path.Combine(libraryRoot, "steamapps", "common");
        string? manifestName = null;
        try
        {
            string manifestPath = Path.Combine(libraryRoot, "steamapps", "appmanifest_105600.acf");
            if (File.Exists(manifestPath))
            {
                Match match = VdfInstallDirPattern.Match(File.ReadAllText(manifestPath, Encoding.UTF8));
                if (match.Success) manifestName = Regex.Unescape(match.Groups[1].Value);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        if (!string.IsNullOrWhiteSpace(manifestName)) yield return Path.Combine(common, manifestName);
        yield return Path.Combine(common, "Terraria");
    }

    private static IEnumerable<string> CandidateSteamRoots()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(List<string> list, string? path)
        {
            if (!string.IsNullOrWhiteSpace(path) && seen.Add(path)) list.Add(path);
        }

        var candidates = new List<string>();
        Add(candidates, Path.Combine(Environment.GetEnvironmentVariable("ProgramFiles") ?? string.Empty, "Steam"));
        string? programFilesX86 = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
        if (!string.IsNullOrWhiteSpace(programFilesX86))
            Add(candidates, Path.Combine(programFilesX86, "Steam"));
        string? programFiles = Environment.GetEnvironmentVariable("ProgramFiles");
        if (!string.IsNullOrWhiteSpace(programFiles))
        {
            Add(candidates, Path.Combine(programFiles, "SteamLibrary"));
        }
        Add(candidates, @"C:\Steam");
        Add(candidates, @"C:\SteamLibrary");
        try
        {
            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady) continue;
                string root = drive.RootDirectory.FullName;
                Add(candidates, Path.Combine(root, "Steam"));
                Add(candidates, Path.Combine(root, "SteamLibrary"));
                Add(candidates, Path.Combine(root, "Program Files", "Steam"));
                Add(candidates, Path.Combine(root, "Program Files (x86)", "Steam"));
                Add(candidates, Path.Combine(root, "Program Files", "SteamLibrary"));
                Add(candidates, Path.Combine(root, "Program Files (x86)", "SteamLibrary"));
            }
        }
        catch (IOException)
        {
        }
        foreach (string candidate in candidates) yield return candidate;
    }
}
