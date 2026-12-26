using Terramap.Core.Parser;

namespace Terramap.Core.Model;

public sealed class WorldDocument
{
    internal WorldDocument(
        RawHeader rawHeader,
        WorldHeader header,
        SectionDirectory directory,
        ChunkedTileStore tiles,
        IReadOnlyList<Chest> chests,
        IReadOnlyList<Sign> signs,
        IReadOnlyList<Npc> npcs,
        IReadOnlyList<MobSpawn> mobs,
        IReadOnlyList<int> shimmeredTownNpcIds,
        WorldSourceInfo source)
    {
        RawHeader = rawHeader;
        Header = header;
        Directory = directory;
        Tiles = tiles;
        Chests = chests;
        Signs = signs;
        Npcs = npcs;
        Mobs = mobs;
        ShimmeredTownNpcIds = shimmeredTownNpcIds;
        Source = source;
    }

    /// <summary>The immutable original bytes [0, end-of-file-header), including its pointers.</summary>
    public RawHeader RawHeader { get; }
    public WorldHeader Header { get; }
    public SectionDirectory Directory { get; }
    public ChunkedTileStore Tiles { get; }
    public IReadOnlyList<Chest> Chests { get; }
    public IReadOnlyList<Sign> Signs { get; }
    public IReadOnlyList<Npc> Npcs { get; }
    public IReadOnlyList<MobSpawn> Mobs { get; }
    public IReadOnlyList<int> ShimmeredTownNpcIds { get; }
    public WorldSourceInfo Source { get; }
}

public sealed class RawHeader
{
    private readonly byte[] _bytes;

    public RawHeader(ReadOnlySpan<byte> bytes)
    {
        _bytes = bytes.ToArray();
    }

    public int Length => _bytes.Length;
    public ReadOnlyMemory<byte> Bytes => _bytes;

    public ReadOnlySpan<byte> Slice(int offset, int length)
    {
        if ((uint)offset > (uint)_bytes.Length || (uint)length > (uint)(_bytes.Length - offset))
            throw new ArgumentOutOfRangeException(nameof(offset));
        return _bytes.AsSpan(offset, length);
    }
}

