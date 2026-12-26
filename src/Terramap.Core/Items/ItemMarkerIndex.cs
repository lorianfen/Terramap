namespace Terramap.Core.Items;

/// <summary>
/// Read-only spatial lookup over the markers returned by ItemLocator. Markers
/// are grouped by 64-tile chunk for viewport queries and by tile for point
/// picks. Later overlay-order entries (chest after pot after ore) win a tile
/// collision.
/// </summary>
public sealed class ItemMarkerIndex
{
    private readonly Dictionary<long, ItemMarker[]> _byChunk;
    private readonly Dictionary<long, ItemMarker> _byTile;

    public ItemMarkerIndex(IReadOnlyList<ItemMarker> markers)
    {
        ArgumentNullException.ThrowIfNull(markers);
        var chunks = new Dictionary<long, List<ItemMarker>>();
        _byTile = new Dictionary<long, ItemMarker>(markers.Count);

        foreach (ItemMarker marker in markers)
        {
            long chunkKey = ChunkKey(marker.TileX >> 6, marker.TileY >> 6);
            if (!chunks.TryGetValue(chunkKey, out List<ItemMarker>? list))
            {
                list = new List<ItemMarker>();
                chunks.Add(chunkKey, list);
            }
            list.Add(marker);
            _byTile[TileKey(marker.TileX, marker.TileY)] = marker;
        }

        _byChunk = chunks.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
        Count = markers.Count;
    }

    public int Count { get; }

    public static ItemMarkerIndex From(ItemLocationResult location)
    {
        ArgumentNullException.ThrowIfNull(location);
        return new ItemMarkerIndex(location.MarkersInOverlayOrder);
    }

    public List<ItemMarker> QueryVisible(int minX, int minY, int maxX, int maxY)
    {
        var result = new List<ItemMarker>();
        if (minX > maxX || minY > maxY) return result;

        for (int chunkY = minY >> 6; chunkY <= maxY >> 6; chunkY++)
        {
            for (int chunkX = minX >> 6; chunkX <= maxX >> 6; chunkX++)
            {
                if (!_byChunk.TryGetValue(ChunkKey(chunkX, chunkY), out ItemMarker[]? chunk)) continue;
                foreach (ItemMarker marker in chunk)
                {
                    if ((uint)(marker.TileX - minX) <= (uint)(maxX - minX) &&
                        (uint)(marker.TileY - minY) <= (uint)(maxY - minY))
                        result.Add(marker);
                }
            }
        }

        return result;
    }

    public ItemMarker? GetAt(int tileX, int tileY) =>
        _byTile.TryGetValue(TileKey(tileX, tileY), out ItemMarker? marker) ? marker : null;

    private static long ChunkKey(int chunkX, int chunkY) => ((long)chunkY << 32) | (uint)chunkX;

    private static long TileKey(int tileX, int tileY) => ((long)tileY << 32) | (uint)tileX;
}

