using Terramap.Core.Ores;

namespace Terramap.Core.Items;

public sealed record OreMarkerSummary(
    int TileId,
    string Name,
    string Key,
    uint Color,
    int Count);

public readonly record struct ItemScanStats(
    int PotHitCount,
    int OreHitCount,
    int CombinedPredicateHitCount,
    long DecodedChunksDuringScan);

public sealed class ItemLocationResult
{
    internal ItemLocationResult(
        ItemMarker[] chestMarkers,
        ItemMarker[] potMarkers,
        ItemMarker[] oreMarkers,
        OreMarkerSummary[] oreKinds,
        OreWorldVerdict worldOreChoice,
        ItemScanStats scanStats,
        string potSourceId,
        string orePolicyId)
    {
        ChestMarkers = chestMarkers;
        PotMarkers = potMarkers;
        OreMarkers = oreMarkers;
        OreKinds = oreKinds;
        WorldOreChoice = worldOreChoice;
        ScanStats = scanStats;
        PotSourceId = potSourceId;
        OrePolicyId = orePolicyId;
        MarkersInOverlayOrder = oreMarkers.Concat(potMarkers).Concat(chestMarkers).ToArray();
    }

    public IReadOnlyList<ItemMarker> ChestMarkers { get; }
    public IReadOnlyList<ItemMarker> PotMarkers { get; }
    public IReadOnlyList<ItemMarker> OreMarkers { get; }
    public IReadOnlyList<OreMarkerSummary> OreKinds { get; }
    public OreWorldVerdict WorldOreChoice { get; }
    public ItemScanStats ScanStats { get; }
    public string PotSourceId { get; }
    public string OrePolicyId { get; }
    public IReadOnlyList<ItemMarker> MarkersInOverlayOrder { get; }
    public int TotalMarkerCount => ChestMarkers.Count + PotMarkers.Count + OreMarkers.Count;
}
