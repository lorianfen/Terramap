namespace Terramap.Core.Parser;

public class WorldFormatException : Exception
{
    public WorldFormatException(
        long absoluteOffset,
        uint? fileVersion,
        string section,
        string rule,
        string? detail = null,
        Exception? innerException = null)
        : base(BuildMessage(absoluteOffset, fileVersion, section, rule, detail), innerException)
    {
        AbsoluteOffset = absoluteOffset;
        FileVersion = fileVersion;
        Section = section;
        Rule = rule;
        Detail = detail;
    }

    public long AbsoluteOffset { get; }
    public uint? FileVersion { get; }
    public string Section { get; }
    public string Rule { get; }
    public string? Detail { get; }

    private static string BuildMessage(long offset, uint? version, string section, string rule, string? detail)
    {
        string versionText = version.HasValue ? $"v{version.Value}" : "version unknown";
        string tail = string.IsNullOrEmpty(detail) ? string.Empty : $" ({detail})";
        return $"[byte 0x{offset:X8}] {versionText} section={section}: {rule}{tail}";
    }
}

public sealed class UnsupportedWorldVersionException : WorldFormatException
{
    public UnsupportedWorldVersionException(uint detectedVersion, long absoluteOffset, string reason)
        : base(
            absoluteOffset,
            detectedVersion,
            "FileHeader",
            "unsupported world file version",
            $"{reason}. Supported file versions: {WorldVersionProfile.MinSupportedVersion}-{WorldVersionProfile.MaxSupportedVersion} " +
            "(Terraria 1.3.5.3 through 1.4.6.2).")
    {
        DetectedVersion = detectedVersion;
    }

    public uint DetectedVersion { get; }
}

