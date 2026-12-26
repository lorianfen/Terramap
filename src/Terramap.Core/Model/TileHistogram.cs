namespace Terramap.Core.Model;

public sealed record TileHistogramResult(
    IReadOnlyDictionary<int, long> Counts,
    IReadOnlyDictionary<int, IReadOnlyList<(int X, int Y)>> SparsePositions);

/// <summary>
/// Counts active foreground tiles per tile id for the GUI color legend. It is
/// a single read-only pass over the chunk store; it never uses rendered colors
/// to infer a category.
/// </summary>
public static class TileHistogram
{
    public static IReadOnlyDictionary<int, long> CountActiveTiles(IChunkSource tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var counts = new Dictionary<int, long>();

        for (int chunkY = 0; chunkY < tiles.ChunkCountY; chunkY++)
        {
            int rows = Math.Min(TileChunk.Side, tiles.Height - chunkY * TileChunk.Side);
            for (int chunkX = 0; chunkX < tiles.ChunkCountX; chunkX++)
            {
                int columns = Math.Min(TileChunk.Side, tiles.Width - chunkX * TileChunk.Side);
                TileChunk chunk = tiles.GetChunk(chunkX, chunkY);

                for (int localY = 0; localY < rows; localY++)
                {
                    for (int localX = 0; localX < columns; localX++)
                    {
                        TileCell cell = chunk[localX, localY];
                        if (!cell.IsActive) continue;

                        int tileId = cell.TileId;
                        counts[tileId] = counts.TryGetValue(tileId, out long count) ? count + 1 : 1;
                    }
                }
            }
        }

        return counts;
    }

    /// <summary>
    /// Counts active tiles and remembers the exact positions of sparse ids
    /// (at most <paramref name="sparseThreshold"/> occurrences in the whole
    /// world). Complete sets only; sparse ids never retain an incomplete list.
    /// </summary>
    public static TileHistogramResult CountActiveTilesWithSparsePositions(
        IChunkSource tiles, int sparseThreshold)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        if (sparseThreshold < 1) throw new ArgumentOutOfRangeException(nameof(sparseThreshold));
        var counts = new Dictionary<int, long>();
        var positions = new Dictionary<int, List<(int X, int Y)>>();

        for (int chunkY = 0; chunkY < tiles.ChunkCountY; chunkY++)
        {
            int rows = Math.Min(TileChunk.Side, tiles.Height - chunkY * TileChunk.Side);
            for (int chunkX = 0; chunkX < tiles.ChunkCountX; chunkX++)
            {
                int columns = Math.Min(TileChunk.Side, tiles.Width - chunkX * TileChunk.Side);
                TileChunk chunk = tiles.GetChunk(chunkX, chunkY);
                int originX = chunkX * TileChunk.Side;
                int originY = chunkY * TileChunk.Side;
                for (int localY = 0; localY < rows; localY++)
                {
                    for (int localX = 0; localX < columns; localX++)
                    {
                        TileCell cell = chunk[localX, localY];
                        if (!cell.IsActive) continue;

                        int tileId = cell.TileId;
                        long count = counts.TryGetValue(tileId, out long existing) ? existing + 1 : 1;
                        counts[tileId] = count;
                        if (count > sparseThreshold) continue;

                        if (!positions.TryGetValue(tileId, out List<(int X, int Y)>? list))
                        {
                            list = new List<(int X, int Y)>(Math.Min(sparseThreshold, 8));
                            positions.Add(tileId, list);
                        }
                        list.Add((originX + localX, originY + localY));
                    }
                }
            }
        }

        Dictionary<int, IReadOnlyList<(int X, int Y)>> sparse = positions
            .Where(pair => counts[pair.Key] <= sparseThreshold)
            .ToDictionary(pair => pair.Key, pair => (IReadOnlyList<(int X, int Y)>)pair.Value);
        return new TileHistogramResult(counts, sparse);
    }
}
