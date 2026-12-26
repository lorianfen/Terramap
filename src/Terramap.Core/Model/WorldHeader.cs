namespace Terramap.Core.Model;

public sealed class WorldHeader
{
    public required uint FileVersion { get; init; }
    public required uint FileRevision { get; init; }
    public required bool IsFavorite { get; init; }
    public required string HeaderMagic { get; init; }
    public required bool IsChineseHeader { get; init; }

    public required string WorldName { get; init; }
    public required string Seed { get; init; }
    public required ulong WorldGeneratorVersion { get; init; }
    public required Guid WorldGuid { get; init; }
    public required int WorldId { get; init; }

    public required int LeftWorld { get; init; }
    public required int RightWorld { get; init; }
    public required int TopWorld { get; init; }
    public required int BottomWorld { get; init; }
    public required int TilesWide { get; init; }
    public required int TilesHigh { get; init; }
    public required int SpawnX { get; init; }
    public required int SpawnY { get; init; }
    public required double WorldSurfaceY { get; init; }
    public required double RockLayerY { get; init; }
    public required double HellLayerY { get; init; }
    public bool HasValidSpawnPoint =>
        IsValidSpawnCoordinate(SpawnX, SpawnY, TilesWide, TilesHigh);

    public static bool IsValidSpawnCoordinate(int spawnX, int spawnY, int tilesWide, int tilesHigh) =>
        spawnX > 0 && spawnY > 0 && spawnX < tilesWide && spawnY < tilesHigh;
    /// <summary>The world file's per-tile-id frame-important bitmap. Used by the texture framer.</summary>
    public bool[] FrameImportant { get; internal set; } = [];

    /// <summary>0 = Classic, 1 = Expert, 2 = Master, 3 = Journey.</summary>
    public required int GameMode { get; init; }
    public required bool IsCrimson { get; init; }
    public required bool IsHardMode { get; init; }
    public WorldProgress Progress { get; init; } = new();
    public required WorldSeedFlags SeedFlags { get; init; }
    public required long CreationTimeRaw { get; init; }
    public required long? LastPlayedRaw { get; init; }

    /// <summary>A verified game-version label, when this exact world format has a known fixture.</summary>
    public string? KnownGameVersion { get; init; }

    public string DifficultyName => GameMode switch
    {
        0 => "Classic",
        1 => "Expert",
        2 => "Master",
        3 => "Journey",
        _ => $"Mode {GameMode}",
    };

    public string EvilName => IsCrimson ? "Crimson" : "Corruption";
}

[Flags]
public enum WorldSeedFlags : ushort
{
    None = 0,
    DrunkWorld = 1 << 0,
    GoodWorld = 1 << 1,
    TenthAnniversaryWorld = 1 << 2,
    DontStarveWorld = 1 << 3,
    NotTheBeesWorld = 1 << 4,
    RemixWorld = 1 << 5,
    NoTrapsWorld = 1 << 6,
    ZenithWorld = 1 << 7,
    SkyblockWorld = 1 << 8,
}
