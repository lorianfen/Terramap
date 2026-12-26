using Terramap.Core.Catalogs;
using Terramap.Core.Model;
using Terramap.Core.Ores;

namespace Terramap.Core.Items;

public sealed class ItemLocator
{
    private readonly TileColorTable _colors;
    private readonly OreCatalog _oreCatalog;
    private readonly IOreWorldPolicy _oreWorldPolicy;
    private readonly IPotSource _potSource;

    public ItemLocator(
        TileColorTable colors,
        OreCatalog oreCatalog,
        IOreWorldPolicy oreWorldPolicy,
        IPotSource? potSource = null)
    {
        _colors = colors ?? throw new ArgumentNullException(nameof(colors));
        _oreCatalog = oreCatalog ?? throw new ArgumentNullException(nameof(oreCatalog));
        _oreWorldPolicy = oreWorldPolicy ?? throw new ArgumentNullException(nameof(oreWorldPolicy));
        _potSource = potSource ?? new TileId28PotSource();
    }

    public ItemLocationResult Locate(WorldDocument world)
    {
        ArgumentNullException.ThrowIfNull(world);

        long decodedBefore = world.Tiles.DecodedChunkCount;
        var potHits = new List<TileHit>();
        var oreHits = new List<TileHit>();
        int combinedHits = 0;

        // One full scan feeds both Pot and Ore. The predicate is the union of
        // their candidate TileIds; classification happens inside this loop.
        foreach (TileHit hit in world.Tiles.ScanTiles(cell =>
                     cell.IsActive &&
                     (cell.TileId == TileId28PotSource.PotTileId || _oreCatalog.IsOre(cell.TileId))))
        {
            combinedHits++;
            if (hit.Cell.TileId == TileId28PotSource.PotTileId)
                potHits.Add(hit);
            else
                oreHits.Add(hit);
        }

        long decodedDuringScan = world.Tiles.DecodedChunkCount - decodedBefore;
        var context = new ItemLocationContext(world, _colors, potHits, oreHits);

        IReadOnlyList<ItemMarker> potSourceMarkers = _potSource.Locate(context)
            ?? throw new InvalidOperationException($"Pot source '{_potSource.Id}' returned null.");

        // ScanTiles order is cache-local only. All marker lists are sorted by
        // coordinates after the scan and have no relationship to that order.
        var potMarkers = potSourceMarkers
            .OrderBy(marker => marker.TileY)
            .ThenBy(marker => marker.TileX)
            .ThenBy(marker => marker.Source, StringComparer.Ordinal)
            .ToArray();

        uint chestColor = _colors.ChestMarker.FillArgb;
        var chestMarkers = world.Chests
            .Select(chest => new ItemMarker(
                ItemMarkerType.Chest,
                chest.X,
                chest.Y,
                string.IsNullOrWhiteSpace(chest.Name) ? "Chest" : chest.Name,
                chestColor,
                "ChestSection"))
            .OrderBy(marker => marker.TileY)
            .ThenBy(marker => marker.TileX)
            .ThenBy(marker => marker.Label, StringComparer.Ordinal)
            .ToArray();

        var oreCounts = new Dictionary<int, int>();
        var oreMarkers = new List<ItemMarker>(oreHits.Count);
        foreach (TileHit hit in oreHits)
        {
            if (!_oreCatalog.TryGet(hit.Cell.TileId, out OreDefinition? definition) || definition is null)
                continue;

            oreMarkers.Add(new ItemMarker(
                ItemMarkerType.Ore,
                hit.X,
                hit.Y,
                definition.Name,
                definition.Color,
                $"tile:{definition.TileId}"));
            oreCounts[definition.TileId] = oreCounts.GetValueOrDefault(definition.TileId) + 1;
        }

        var sortedOreMarkers = oreMarkers
            .OrderBy(marker => marker.TileY)
            .ThenBy(marker => marker.TileX)
            .ThenBy(marker => marker.Source, StringComparer.Ordinal)
            .ToArray();

        var oreKinds = _oreCatalog.Ores
            .Where(ore => oreCounts.ContainsKey(ore.TileId))
            .Select(ore => new OreMarkerSummary(
                ore.TileId,
                ore.Name,
                ore.Key,
                ore.Color,
                oreCounts[ore.TileId]))
            .ToArray();

        OreWorldVerdict verdict = _oreWorldPolicy.Evaluate(world.Header);
        verdict = OreWorldPolicyGate.ApplyVersionGate(verdict, world.Header.FileVersion);

        var scanStats = new ItemScanStats(
            potHits.Count,
            oreHits.Count,
            combinedHits,
            decodedDuringScan);

        return new ItemLocationResult(
            chestMarkers,
            potMarkers,
            sortedOreMarkers,
            oreKinds,
            verdict,
            scanStats,
            _potSource.Id,
            _oreWorldPolicy.PolicyId);
    }
}
