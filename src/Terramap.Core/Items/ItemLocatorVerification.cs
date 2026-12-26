using Terramap.Core.Catalogs;
using Terramap.Core.Model;

namespace Terramap.Core.Items;

public sealed record MarkerCountAssertion(string Name, bool Passed, long Expected, long Actual);

/// <summary>
/// Independent acceptance counts. These extra scans run only during export
/// verification; the production locator itself performs one shared scan.
/// </summary>
public static class ItemLocatorVerification
{
    public static IReadOnlyList<MarkerCountAssertion> Verify(
        ItemLocationResult result,
        WorldDocument world,
        OreCatalog oreCatalog)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(oreCatalog);

        // One independent scan counts both predicates. The old two full scans
        // were the dominant cost of `terrascope export`.
        long potPredicateHits = 0;
        long orePredicateHits = 0;
        foreach (TileHit hit in world.Tiles.ScanTiles(cell =>
                     cell.IsActive &&
                     (cell.TileId == TileId28PotSource.PotTileId || oreCatalog.IsOre(cell.TileId))))
        {
            if (hit.Cell.TileId == TileId28PotSource.PotTileId)
                potPredicateHits++;
            else
                orePredicateHits++;
        }

        long chestCoordinateMatches = 0;
        var chestCoordinates = new HashSet<(int X, int Y)>(
            world.Chests.Select(chest => (chest.X, chest.Y)));
        foreach (ItemMarker marker in result.ChestMarkers)
        {
            if (marker.Type == ItemMarkerType.Chest && chestCoordinates.Contains((marker.TileX, marker.TileY)))
                chestCoordinateMatches++;
        }

        long expectedChunks = (long)world.Tiles.ChunkCountX * world.Tiles.ChunkCountY;

        var assertions = new List<MarkerCountAssertion>
        {
            Assertion("pot_markers_equal_active_tileid28_hits",
                potPredicateHits, result.PotMarkers.Count),
            Assertion("ore_markers_equal_ore_predicate_hits",
                orePredicateHits, result.OreMarkers.Count),
            Assertion("chest_markers_equal_chest_section_records",
                world.Chests.Count, result.ChestMarkers.Count),
            Assertion("chest_marker_coordinates_match_chest_section",
                world.Chests.Count, chestCoordinateMatches),
            Assertion("locator_combined_hits_equal_pot_plus_ore",
                result.ScanStats.PotHitCount + result.ScanStats.OreHitCount,
                result.ScanStats.CombinedPredicateHitCount),
            Assertion("locator_decodes_at_most_one_pass_of_chunks",
                expectedChunks, result.ScanStats.DecodedChunksDuringScan,
                atMost: true),
        };

        return assertions;
    }

    private static MarkerCountAssertion Assertion(
        string name,
        long expected,
        long actual,
        bool atMost = false)
    {
        bool passed = atMost ? actual <= expected : actual == expected;
        return new MarkerCountAssertion(name, passed, expected, actual);
    }
}
