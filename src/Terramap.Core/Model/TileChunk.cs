namespace Terramap.Core.Model;

/// <summary>A fixed 64 x 64 tile page. Coordinates are local and row-major.</summary>
public sealed class TileChunk
{
    public const int Side = 64;
    internal readonly TileCell[] Cells;

    internal TileChunk(TileCell[] cells)
    {
        if (cells.Length != Side * Side)
            throw new ArgumentException($"A tile chunk must contain {Side * Side} cells.", nameof(cells));

        Cells = cells;
    }

    public TileCell this[int localX, int localY]
    {
        get
        {
            if ((uint)localX >= Side) throw new ArgumentOutOfRangeException(nameof(localX));
            if ((uint)localY >= Side) throw new ArgumentOutOfRangeException(nameof(localY));
            return Cells[(localY << 6) + localX];
        }
    }

    public ReadOnlySpan<TileCell> GetRow(int localY)
    {
        if ((uint)localY >= Side) throw new ArgumentOutOfRangeException(nameof(localY));
        return Cells.AsSpan(localY << 6, Side);
    }
}

public interface IChunkSource
{
    int Width { get; }
    int Height { get; }
    int ChunkSize { get; }
    int ChunkCountX { get; }
    int ChunkCountY { get; }

    TileCell GetTile(int tileX, int tileY);
    TileChunk GetChunk(int chunkX, int chunkY);

    /// <summary>
    /// Visits matching tiles in chunk-major traversal order
    /// (chunkY, chunkX, localY, localX). Each chunk is fetched once per scan.
    /// This order is for cache locality only and has no semantic meaning;
    /// callers that need deterministic ordering must sort results after the scan.
    /// </summary>
    IEnumerable<TileHit> ScanTiles(Func<TileCell, bool> predicate);
}

public readonly record struct TileHit(int X, int Y, TileCell Cell);
