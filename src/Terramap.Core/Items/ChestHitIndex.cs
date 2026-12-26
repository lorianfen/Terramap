using Terramap.Core.Model;

namespace Terramap.Core.Items;

/// <summary>A valid Chests-section record and the tile rectangle it occupies.</summary>
public sealed record ChestHit(
    int RecordIndex,
    Chest Chest,
    int AnchorX,
    int AnchorY,
    int Width,
    int Height)
{
    public bool Contains(int tileX, int tileY) =>
        (uint)(tileX - AnchorX) < (uint)Width &&
        (uint)(tileY - AnchorY) < (uint)Height;

    public IEnumerable<(int X, int Y)> Tiles()
    {
        for (int y = AnchorY; y < AnchorY + Height; y++)
            for (int x = AnchorX; x < AnchorX + Width; x++)
                yield return (x, y);
    }
}

/// <summary>
/// Whole-container tile hit index. The Chests-section (X,Y) is the top-left
/// anchor. Vanilla 21/441/467/468 chests occupy 2x2 and tile 88 dressers
/// occupy 3x2. Every covered tile resolves to the same record; when two
/// rectangles overlap, the later Chests-section record wins without merging
/// either inventory.
/// </summary>
public sealed class ChestHitIndex
{
    private readonly Dictionary<long, ChestHit> _byTile;
    private readonly IReadOnlyList<ChestHit> _hits;

    private ChestHitIndex(
        Dictionary<long, ChestHit> byTile,
        IReadOnlyList<ChestHit> hits,
        int invalidBoundsCount,
        int unsupportedFootprintCount,
        int invalidOccupancyCount)
    {
        _byTile = byTile;
        _hits = hits;
        InvalidBoundsCount = invalidBoundsCount;
        UnsupportedFootprintCount = unsupportedFootprintCount;
        InvalidOccupancyCount = invalidOccupancyCount;
    }

    public IReadOnlyList<ChestHit> Hits => _hits;
    public int Count => _hits.Count;
    public int CoveredTileCount => _byTile.Count;
    public int InvalidBoundsCount { get; }
    public int UnsupportedFootprintCount { get; }
    public int InvalidOccupancyCount { get; }
    public int SkippedRecordCount =>
        InvalidBoundsCount + UnsupportedFootprintCount + InvalidOccupancyCount;

    public static bool TryGetFootprint(ushort tileId, out int width, out int height)
    {
        switch (tileId)
        {
            case 21:
            case 441:
            case 467:
            case 468:
                width = 2;
                height = 2;
                return true;
            case 88:
                width = 3;
                height = 2;
                return true;
            default:
                width = 0;
                height = 0;
                return false;
        }
    }

    public static ChestHitIndex Build(WorldDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return Build(document.Chests, document.Tiles.Width, document.Tiles.Height,
            (x, y) => document.Tiles.GetTile(x, y));
    }

    internal static ChestHitIndex Build(
        IReadOnlyList<Chest> chests,
        int worldWidth,
        int worldHeight,
        Func<int, int, TileCell> cellAt)
    {
        ArgumentNullException.ThrowIfNull(chests);
        ArgumentNullException.ThrowIfNull(cellAt);
        var byTile = new Dictionary<long, ChestHit>();
        var hits = new List<ChestHit>(chests.Count);
        int invalidBounds = 0;
        int unsupportedFootprint = 0;
        int invalidOccupancy = 0;
        for (int recordIndex = 0; recordIndex < chests.Count; recordIndex++)
        {
            Chest chest = chests[recordIndex];
            if (chest.X < 0 || chest.Y < 0 || chest.X >= worldWidth || chest.Y >= worldHeight)
            {
                invalidBounds++;
                continue;
            }

            TileCell anchor = cellAt(chest.X, chest.Y);
            if (!anchor.IsActive || !TryGetFootprint(anchor.TileId, out int width, out int height))
            {
                unsupportedFootprint++;
                continue;
            }
            if (chest.X + width > worldWidth || chest.Y + height > worldHeight)
            {
                invalidBounds++;
                continue;
            }

            bool occupied = true;
            foreach ((int x, int y) in new ChestHit(recordIndex, chest, chest.X, chest.Y, width, height).Tiles())
            {
                TileCell cell = cellAt(x, y);
                if (!cell.IsActive || cell.TileId != anchor.TileId)
                {
                    occupied = false;
                    break;
                }
            }
            if (!occupied)
            {
                invalidOccupancy++;
                continue;
            }

            var hit = new ChestHit(recordIndex, chest, chest.X, chest.Y, width, height);
            hits.Add(hit);
            foreach ((int x, int y) in hit.Tiles())
                byTile[TileKey(x, y)] = hit; // later Chests-section record wins
        }
        return new ChestHitIndex(byTile, hits, invalidBounds, unsupportedFootprint, invalidOccupancy);
    }

    public ChestHit? GetAt(int tileX, int tileY) =>
        _byTile.TryGetValue(TileKey(tileX, tileY), out ChestHit? hit) ? hit : null;

    private static long TileKey(int tileX, int tileY) => ((long)tileY << 32) | (uint)tileX;
}
