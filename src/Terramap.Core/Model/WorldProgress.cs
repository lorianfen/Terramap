namespace Terramap.Core.Model;

/// <summary>
/// The early world-progress flags that the current header reader can verify.
/// Later flags (for example the post-HardMode boss and holiday-event flags)
/// are not represented yet; callers must show them as not recorded instead
/// of treating them as false.
/// </summary>
public sealed class WorldProgress
{
    public bool DownedBoss1 { get; init; }
    public bool DownedBoss2 { get; init; }
    public bool DownedBoss3 { get; init; }
    public bool DownedQueenBee { get; init; }
    public bool DownedMechBoss1 { get; init; }
    public bool DownedMechBoss2 { get; init; }
    public bool DownedMechBoss3 { get; init; }
    public bool DownedMechBossAny { get; init; }
    public bool DownedPlantBoss { get; init; }
    public bool DownedGolem { get; init; }
    public bool DownedSlimeKing { get; init; }
    public bool SavedGoblin { get; init; }
    public bool SavedWizard { get; init; }
    public bool SavedMechanic { get; init; }
    public bool DownedGoblins { get; init; }
    public bool DownedClown { get; init; }
    public bool DownedFrost { get; init; }
    public bool DownedPirates { get; init; }
}
