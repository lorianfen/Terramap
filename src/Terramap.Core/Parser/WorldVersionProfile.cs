namespace Terramap.Core.Parser;

/// <summary>
/// Capability thresholds for the desktop V2 world format. Field-level gates are
/// kept here so the section decoders can share one version-driven profile.
/// Derived from TEdit's public World.FileV2 reader (commit 543a84..., main 2026-12-22).
/// </summary>
public sealed class WorldVersionProfile
{
    public const uint MinSupportedVersion = 194;
    public const uint MaxSupportedVersion = 329;

    private static readonly IReadOnlyDictionary<uint, string> KnownGameVersions =
        new Dictionary<uint, string>
        {
            [194] = "1.3.5.3",
            [225] = "1.4.0.1",
            [226] = "1.4.0.2",
            [227] = "1.4.0.3",
            [228] = "1.4.0.4",
            [230] = "1.4.0.5",
            [232] = "1.4.1",
            [233] = "1.4.1.1",
            [234] = "1.4.1.2",
            [235] = "1.4.2",
            [236] = "1.4.2.1",
            [237] = "1.4.2.2",
            [238] = "1.4.2.3",
            [242] = "1.4.3",
            [243] = "1.4.3.1",
            [244] = "1.4.3.2",
            [245] = "1.4.3.3",
            [246] = "1.4.3.4",
            [247] = "1.4.3.5",
            [248] = "1.4.3.6",
            [270] = "1.4.4.1",
            [271] = "1.4.4.2",
            [272] = "1.4.4.3",
            [273] = "1.4.4.4",
            [315] = "1.4.5.0",
            [318] = "1.4.5.5",
            [329] = "1.4.6.2",
        };

    private WorldVersionProfile(uint version)
    {
        Version = version;
        KnownGameVersion = KnownGameVersions.TryGetValue(version, out var gameVersion) ? gameVersion : null;
        ActivePointerCount = version >= 220 ? 11 : version >= 210 ? 10 : 9;
    }

    public uint Version { get; }
    public string? KnownGameVersion { get; }

    /// <summary>Number of entries in the pointer array that terminate actual sections.</summary>
    public int ActivePointerCount { get; }
    public bool HasBestiary => Version >= 210;
    public bool HasCreativePowers => Version >= 220;
    public bool HasChestPerChestCapacity => Version >= 294;
    public bool HasTileHeader4 => Version >= 269;
    public bool HasShimmer => Version >= 269;
    public bool HasHighWallByte => Version >= 222;
    public bool HasLastPlayed => Version >= 284;
    public bool HasNpcShimmerList => Version >= 268;
    public bool HasNpcVariation => Version >= 213;
    public bool HasNpcHomelessDespawn => Version >= 315;

    public static bool IsSupported(uint version) => version is >= MinSupportedVersion and <= MaxSupportedVersion;

    public static WorldVersionProfile ForSupported(uint version)
    {
        if (!IsSupported(version))
            throw new ArgumentOutOfRangeException(nameof(version), version, "This version has no version profile.");
        return new WorldVersionProfile(version);
    }
}
