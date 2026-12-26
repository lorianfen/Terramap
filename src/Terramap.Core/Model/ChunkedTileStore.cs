using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Terramap.Core.Model;

/// <summary>
/// World tiles are held as compressed 64 x 64 pages. A small LRU cache holds
/// decoded pages so random tile queries never expand the whole world into a
/// two-dimensional array.
/// </summary>
public sealed class ChunkedTileStore : IChunkSource
{
    public const int DefaultMaxCachedChunks = 64;

    private readonly byte[][] _compressed;
    private readonly int _maxCachedChunks;
    private readonly object _gate = new();
    private readonly Dictionary<int, LinkedListNode<CacheEntry>> _cache = [];
    private readonly LinkedList<CacheEntry> _lru = [];
    private long _decodedChunkCount;

    static ChunkedTileStore()
    {
        if (Marshal.SizeOf<TileCell>() != 15)
            throw new InvalidOperationException("TileCell must remain exactly 15 bytes.");
    }

    internal ChunkedTileStore(
        int width,
        int height,
        int chunkCountX,
        int chunkCountY,
        byte[][] compressedChunks,
        int maxCachedChunks = DefaultMaxCachedChunks)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (chunkCountX != (width + TileChunk.Side - 1) / TileChunk.Side)
            throw new ArgumentException("Invalid horizontal chunk count.", nameof(chunkCountX));
        if (chunkCountY != (height + TileChunk.Side - 1) / TileChunk.Side)
            throw new ArgumentException("Invalid vertical chunk count.", nameof(chunkCountY));
        if (compressedChunks.Length != chunkCountX * chunkCountY)
            throw new ArgumentException("Chunk payload count does not match its dimensions.", nameof(compressedChunks));
        if (maxCachedChunks <= 0) throw new ArgumentOutOfRangeException(nameof(maxCachedChunks));

        Width = width;
        Height = height;
        ChunkCountX = chunkCountX;
        ChunkCountY = chunkCountY;
        _compressed = compressedChunks;
        _maxCachedChunks = maxCachedChunks;
    }

    public int Width { get; }
    public int Height { get; }
    public int ChunkSize => TileChunk.Side;
    public int ChunkCountX { get; }
    public int ChunkCountY { get; }

    /// <summary>Number of chunks decompressed by this store so far; useful for scan tests.</summary>
    public long DecodedChunkCount => Interlocked.Read(ref _decodedChunkCount);

    public TileCell GetTile(int tileX, int tileY)
    {
        if ((uint)tileX >= (uint)Width) throw new ArgumentOutOfRangeException(nameof(tileX));
        if ((uint)tileY >= (uint)Height) throw new ArgumentOutOfRangeException(nameof(tileY));

        var chunk = GetChunk(tileX >> 6, tileY >> 6);
        return chunk[tileX & 63, tileY & 63];
    }

    public IEnumerable<TileHit> ScanTiles(Func<TileCell, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);

        // Traversal order is chunkY -> chunkX -> localY -> localX. It is for
        // cache locality only and is unrelated to the file's x-major tile
        // order. It carries no semantic meaning; sort results after the scan.
        for (int chunkY = 0; chunkY < ChunkCountY; chunkY++)
        {
            int rows = Math.Min(TileChunk.Side, Height - chunkY * TileChunk.Side);
            for (int chunkX = 0; chunkX < ChunkCountX; chunkX++)
            {
                int columns = Math.Min(TileChunk.Side, Width - chunkX * TileChunk.Side);
                TileChunk chunk = GetChunk(chunkX, chunkY);
                int originX = chunkX * TileChunk.Side;
                int originY = chunkY * TileChunk.Side;

                for (int localY = 0; localY < rows; localY++)
                {
                    for (int localX = 0; localX < columns; localX++)
                    {
                        TileCell cell = chunk[localX, localY];
                        if (predicate(cell))
                            yield return new TileHit(originX + localX, originY + localY, cell);
                    }
                }
            }
        }
    }

    public TileChunk GetChunk(int chunkX, int chunkY)
    {
        if ((uint)chunkX >= (uint)ChunkCountX) throw new ArgumentOutOfRangeException(nameof(chunkX));
        if ((uint)chunkY >= (uint)ChunkCountY) throw new ArgumentOutOfRangeException(nameof(chunkY));

        int index = chunkX + chunkY * ChunkCountX;
        lock (_gate)
        {
            if (_cache.TryGetValue(index, out var existing))
            {
                _lru.Remove(existing);
                _lru.AddFirst(existing);
                return existing.Value!.Chunk;
            }

            var cells = ChunkCodec.Decode(_compressed[index], TileChunk.Side * TileChunk.Side);
            Interlocked.Increment(ref _decodedChunkCount);
            var entry = new CacheEntry(index, new TileChunk(cells));
            var node = new LinkedListNode<CacheEntry>(entry);
            _lru.AddFirst(node);
            _cache[index] = node;

            while (_cache.Count > _maxCachedChunks)
            {
                var oldest = _lru.Last!;
                _lru.RemoveLast();
                _cache.Remove(oldest.Value.Index);
            }

            return entry.Chunk;
        }
    }

    private sealed class CacheEntry(int index, TileChunk chunk)
    {
        public int Index { get; } = index;
        public TileChunk Chunk { get; } = chunk;
    }
}

internal static class ChunkCodec
{
    public static byte[] Compress(TileCell[] cells)
    {
        var raw = MemoryMarshal.AsBytes(cells.AsSpan());
        using var output = new MemoryStream(Math.Min(raw.Length, 4096));
        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write(raw);
        }

        return output.ToArray();
    }

    public static TileCell[] Decode(byte[] compressed, int cellCount)
    {
        var cells = new TileCell[cellCount];
        var raw = MemoryMarshal.AsBytes(cells.AsSpan());
        using var input = new MemoryStream(compressed, writable: false);
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        inflate.ReadExactly(raw);
        if (inflate.ReadByte() != -1)
            throw new InvalidDataException("A compressed tile chunk expands beyond its fixed size.");
        return cells;
    }
}
