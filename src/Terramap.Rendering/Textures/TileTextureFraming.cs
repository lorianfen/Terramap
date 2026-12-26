using System.Buffers;
using Terramap.Core.Model;

namespace Terramap.Rendering.Textures;

/// <summary>One texture rectangle and its tile-space offset (units are base 16px pixels).</summary>
internal readonly record struct TextureFrame(
    int SourceX,
    int SourceY,
    int Width,
    int Height,
    double OffsetX,
    double OffsetY);

internal readonly record struct TextureDecoration(
    string TextureName,
    int SourceX,
    int SourceY,
    int Width,
    int Height,
    double OffsetX,
    double OffsetY);

internal readonly record struct TileFramingMask(int Same, int Blend, int Strictness);

/// <summary>Per-world rendering scratch reused across frames to keep the
/// neighbor-framing dictionaries/arrays out of the large-object heap.</summary>
internal sealed class TerramapFramingWorkspace
{
    public Dictionary<(int Same, int Blend, byte Strictness, byte FrameNumber), (int Column, int Row)>
        RuleCache { get; } = [];
    public TileFramingMask[] Masks { get; private set; } = [];
    public byte[] MaskValid { get; private set; } = [];

    public void Prepare(int count)
    {
        if (Masks.Length < count)
        {
            Masks = new TileFramingMask[count];
            MaskValid = new byte[count];
        }
        else
        {
            Array.Clear(MaskValid, 0, count);
        }
    }
}

/// <summary>
/// A small tile window (with border) so the terramap.cc neighbor-framing
/// algorithms never go through a locked per-tile store lookup. Out-of-world
/// cells read as empty.
/// </summary>
internal sealed class TextureTileWindow : IDisposable
{
    private TileCell[] _cells;
    private bool _rented;
    public int MinX { get; }
    public int MinY { get; }
    public int Width { get; }
    public int Height { get; }
    public int WorldWidth { get; }
    public int WorldHeight { get; }

    private TextureTileWindow(
        int minX, int minY, int width, int height, int worldWidth, int worldHeight, TileCell[] cells)
    {
        MinX = minX;
        MinY = minY;
        Width = width;
        Height = height;
        WorldWidth = worldWidth;
        WorldHeight = worldHeight;
        _cells = cells;
        _rented = cells.Length != 0;
    }

    public static TextureTileWindow Build(IChunkSource tiles, int minX, int minY, int maxX, int maxY)
    {
        minX = Math.Max(0, minX);
        minY = Math.Max(0, minY);
        maxX = Math.Min(tiles.Width - 1, maxX);
        maxY = Math.Min(tiles.Height - 1, maxY);
        if (minX > maxX || minY > maxY)
            return new TextureTileWindow(0, 0, 0, 0, tiles.Width, tiles.Height, []);
        int width = maxX - minX + 1;
        int height = maxY - minY + 1;
        TileCell[] cells = ArrayPool<TileCell>.Shared.Rent(width * height);
        for (int chunkY = minY / TileChunk.Side; chunkY <= maxY / TileChunk.Side; chunkY++)
        {
            int rowMin = Math.Max(minY, chunkY * TileChunk.Side);
            int rowMax = Math.Min(maxY, chunkY * TileChunk.Side + TileChunk.Side - 1);
            for (int chunkX = minX / TileChunk.Side; chunkX <= maxX / TileChunk.Side; chunkX++)
            {
                int colMin = Math.Max(minX, chunkX * TileChunk.Side);
                int colMax = Math.Min(maxX, chunkX * TileChunk.Side + TileChunk.Side - 1);
                TileChunk chunk = tiles.GetChunk(chunkX, chunkY);
                for (int y = rowMin; y <= rowMax; y++)
                {
                    int destination = (y - minY) * width - minX;
                    int chunkRow = (y & (TileChunk.Side - 1)) * TileChunk.Side;
                    for (int x = colMin; x <= colMax; x++)
                        cells[destination + x] = chunk[(x & (TileChunk.Side - 1)), y & (TileChunk.Side - 1)];
                }
            }
        }
        return new TextureTileWindow(minX, minY, width, height, tiles.Width, tiles.Height, cells);
    }

    public void Dispose()
    {
        if (!_rented) return;
        _rented = false;
        TileCell[] cells = _cells;
        _cells = [];
        ArrayPool<TileCell>.Shared.Return(cells);
    }

    public bool Contains(int x, int y) =>
        x >= MinX && y >= MinY && x < MinX + Width && y < MinY + Height;

    public TileCell CellAt(int x, int y) =>
        Contains(x, y) ? _cells[(y - MinY) * Width + x - MinX] : default;

    public bool HasTile(int x, int y)
    {
        if (!Contains(x, y)) return false;
        TileCell cell = _cells[(y - MinY) * Width + x - MinX];
        return cell.IsActive || (cell.Flags & TileFlags.Inactive) != 0;
    }

    public int TileTypeAt(int x, int y) => HasTile(x, y) ? CellAt(x, y).TileId : -1;
}

/// <summary>
/// C# port of the terramap.cc textureLoader framing functions:
/// unframed same/blend rules (P/N/M), gemspark self-framing (I), framed/wrap
/// selection (L/R), wall seam framing (z), wall truncation, and the tree
/// branch/top decorations (B). It intentionally follows the site's basic-frame
/// logic, not TEdit's heavier large-sprite editor renderer.
/// </summary>
internal sealed class TerramapTextureFraming
{
    private static readonly int[][] BlockFaces =
    [
        [1, 1, 1, 1], [0, 1, 1, 1], [0, 1, 0, 1],
        [0, 0, 1, 1], [1, 1, 0, 0], [1, 0, 1, 0],
    ];
    private static readonly (int Dx, int Dy, int Bit)[] Offsets =
    [
        (1, 0, 1), (0, -1, 16), (-1, 0, 256), (0, 1, 4096),
        (1, -1, 65536), (-1, -1, 1048576), (-1, 1, 16777216), (1, 1, 268435456),
    ];
    private static readonly int[][] Phlebas = [[2, 4, 2], [1, 3, 1], [2, 2, 4], [1, 1, 3]];
    private static readonly int[][] Lazure = [[1, 3], [2, 4]];
    private static readonly int[][] CenterWall = [[2, 0, 0], [0, 1, 4], [0, 3, 0]];

    private readonly TileTextureMetadata _metadata;
    private readonly TextureTileWindow _world;
    private readonly bool[] _importance;
    private readonly TileFramingMask[] _masks;
    private readonly byte[] _maskValid;
    private readonly Dictionary<(int Same, int Blend, byte Strictness, byte FrameNumber), (int Column, int Row)>
        _ruleCache;

    public TerramapTextureFraming(
        TileTextureMetadata metadata, TextureTileWindow world, bool[] importance,
        TerramapFramingWorkspace? workspace = null)
    {
        _metadata = metadata;
        _world = world;
        _importance = importance;
        int maskCount = world.Width * world.Height;
        if (workspace is null)
        {
            _masks = new TileFramingMask[maskCount];
            _maskValid = new byte[maskCount];
            _ruleCache = [];
        }
        else
        {
            workspace.Prepare(maskCount);
            _masks = workspace.Masks;
            _maskValid = workspace.MaskValid;
            _ruleCache = workspace.RuleCache;
        }
    }

    public bool IsImportant(int tileId) =>
        (uint)tileId < (uint)_importance.Length && _importance[tileId];

    public bool TryResolveTile(int x, int y, out TextureFrame frame)
    {
        frame = default;
        int type = _world.TileTypeAt(x, y);
        if (type < 0) return false;
        TileTextureProperties properties = _metadata[type];
        if (IsImportant(type))
        {
            TileCell cell = _world.CellAt(x, y);
            (int sourceX, int sourceY) = WrapAndSpecial(type, cell.FrameU, cell.FrameV);
            (double offsetX, double offsetY) = AnchorOffset(type, cell.FrameU, cell.FrameV);
            frame = new TextureFrame(sourceX, sourceY,
                properties.TextureGridWidth, properties.TextureGridHeight, offsetX, offsetY);
            return true;
        }

        (int column, int row) = _metadata.IsGemsparkTile(type)
            ? GemsparkFrame(x, y, type)
            : AutoFrame(x, y, type);
        frame = new TextureFrame(
            column * (properties.TextureGridWidth + properties.FrameGapWidth),
            row * (properties.TextureGridHeight + properties.FrameGapHeight),
            properties.TextureGridWidth, properties.TextureGridHeight, 0, 0);
        return true;
    }

    public bool TryResolveWall(int x, int y, int wallId, out TextureFrame frame)
    {
        frame = default;
        if (wallId <= 0) return false;
        if (x <= 0 || y <= 0 || x >= _world.WorldWidth - 1 || y >= _world.WorldHeight - 1)
        {
            frame = new TextureFrame(0, 0, 32, 32, -8, -8);
            return true;
        }

        bool WallNeighbor(int nx, int ny)
        {
            int type = _world.TileTypeAt(nx, ny);
            return _world.CellAt(nx, ny).WallId > 0 || _metadata.TruncatesWalls(type);
        }

        int mask = (WallNeighbor(x, y - 1) ? 1 : 0) |
                   (WallNeighbor(x - 1, y) ? 2 : 0) |
                   (WallNeighbor(x + 1, y) ? 4 : 0) |
                   (WallNeighbor(x, y + 1) ? 8 : 0);
        if (mask == 15) mask += CenterWall[x % 3][y % 3];
        int largeType = (uint)wallId < (uint)_metadata.WallLargeFrames.Length
            ? _metadata.WallLargeFrames[wallId]
            : 0;
        int variant = FrameNumber(x, y, largeType) * 2;
        int[] selected = _metadata.WallFrames[mask];
        frame = new TextureFrame(selected[variant] * 36, selected[variant + 1] * 36,
            32, 32, -8, -8);
        return true;
    }

    public bool TryGetDecoration(int x, int y, out TextureDecoration decoration)
    {
        decoration = default;
        if (_world.TileTypeAt(x, y) != 5) return false;
        TileCell cell = _world.CellAt(x, y);
        if (cell.FrameV < 198) return false;
        int variant = x % 3;
        if (cell.FrameU == 22)
        {
            decoration = new TextureDecoration("Tree_Tops_0", variant * 82, 0, 80, 80, -32, -64);
            return true;
        }
        if (cell.FrameU == 44)
        {
            decoration = new TextureDecoration("Tree_Branches_0", 0, variant * 42, 40, 40, -24, -12);
            return true;
        }
        if (cell.FrameU == 66)
        {
            decoration = new TextureDecoration("Tree_Branches_0", 42, variant * 42, 40, 40, 0, -12);
            return true;
        }
        return false;
    }

    private (int Column, int Row) AutoFrame(int x, int y, int type)
    {
        TileTextureProperties properties = _metadata[type];
        int large = properties.LargeFrameType;
        int strictness = properties.IsGrass ? 2 : properties.MergeWith is >= 0 ? 1 : 0;
        int d = FrameNumber(x, y, large);
        TileFramingMask current = GetMask(x, y);

        int[] cardinalMasks = [4, 8, 1, 2];
        int same = current.Same;
        for (int i = 0; i < 4; i++)
        {
            (int dx, int dy, int bit) = Offsets[i];
            int nx = x + dx;
            int ny = y + dy;
            int neighborType = _world.TileTypeAt(nx, ny);
            if ((current.Same & bit) == 0 || !MergeCompatible(type, neighborType)) continue;
            TileFramingMask neighbor = GetMask(nx, ny);
            (int column, int row) = FrameFromRules(
                neighbor.Same, neighbor.Blend, neighbor.Strictness,
                FrameNumber(nx, ny, _metadata[neighborType].LargeFrameType));
            int permitted = row >= 0 && row < _metadata.MergeValidation.Length &&
                            column >= 0 && column < _metadata.MergeValidation[row].Length
                ? _metadata.MergeValidation[row][column]
                : 15;
            if ((permitted & cardinalMasks[i]) == 0) same &= ~bit;
        }
        (int resultColumn, int resultRow) =
            FrameFromRules(same, current.Blend, strictness, d);
        return (resultColumn, resultRow);
    }

    private TileFramingMask GetMask(int x, int y)
    {
        int ix = x - _world.MinX;
        int iy = y - _world.MinY;
        if ((uint)ix >= (uint)_world.Width || (uint)iy >= (uint)_world.Height)
            return default;
        int index = iy * _world.Width + ix;
        if (_maskValid[index] != 0) return _masks[index];

        int type = _world.TileTypeAt(x, y);
        if (type < 0)
        {
            _maskValid[index] = 1;
            return default;
        }
        TileTextureProperties properties = _metadata[type];
        int same = 0;
        int blend = 0;
        foreach ((int dx, int dy, int bit) in Offsets)
        {
            int neighborType = _world.TileTypeAt(x + dx, y + dy);
            if (neighborType < 0) continue;
            if (properties.MergeWith == -1)
            {
                if (bit is 1 or 16 or 256 or 4096) same |= bit;
            }
            else if (properties.IsStone)
            {
                if (_metadata[neighborType].IsStone) same |= bit;
            }
            else if (type == neighborType || MergeCompatible(type, neighborType))
            {
                same |= bit;
            }
            if (properties.MergeWith is int mergeWith && mergeWith >= 0 && neighborType == mergeWith)
                blend |= bit;
        }
        var mask = new TileFramingMask(
            same, blend, properties.IsGrass ? 2 : properties.MergeWith is >= 0 ? 1 : 0);
        _masks[index] = mask;
        _maskValid[index] = 1;
        return mask;
    }

    private bool MergeCompatible(int left, int right)
    {
        if (left < 0 || right < 0) return false;
        int? leftMerge = _metadata[left].MergeWith;
        int? rightMerge = _metadata[right].MergeWith;
        return rightMerge == left || leftMerge == right ||
               (leftMerge.HasValue && rightMerge.HasValue && leftMerge == rightMerge);
    }

    private (int Column, int Row) FrameFromRules(
        int same, int blend, int strictness, int largeFrameType)
    {
        int index = (same & 1) + ((same & 16) >> 3) + ((same & 256) >> 6) + ((same & 4096) >> 9);
        var key = (same, blend, (byte)strictness, (byte)Math.Min(largeFrameType, 2));
        if (_ruleCache.TryGetValue(key, out (int Column, int Row) cached)) return cached;
        int[][][] table = strictness == 2 ? _metadata.GrassRules
            : strictness == 1 ? _metadata.BlendRules : _metadata.BaseRules;
        int[][] candidates = table[index];
        foreach (int[] rule in candidates)
            if (MatchesRule(rule, same, blend, strictness == 2))
            {
                int offset = 4 + Math.Min(2, largeFrameType) * 2;
                var match = (rule[offset], rule[offset + 1]);
                _ruleCache[key] = match;
                return match;
            }
        var fallback = strictness == 2
            ? FrameFromRules(same | blend, blend, 0, largeFrameType)
            : (0, 0);
        _ruleCache[key] = fallback;
        return fallback;
    }

    private static bool MatchesRule(int[] rule, int same, int blend, bool strict)
    {
        uint c = ((uint)rule[0] << 16) & 286326784u;
        if (((uint)same & ((uint)rule[1] << 16) & 286326784u) != 0 ||
            ((uint)blend & (uint)rule[3]) != 0 ||
            (((uint)rule[2] & 4369u) != 0 && ((uint)rule[2] & 4369u) != ((uint)blend & 4369u)))
            return false;
        if (!strict)
            return ((uint)same & c) == c &&
                   ((uint)blend & (uint)rule[2] & 286326784u) == ((uint)rule[2] & 286326784u);
        for (ulong bit = 65536; bit <= 268435456; bit *= 16)
        {
            ulong ruleBit = c & bit;
            ulong blendBit = (uint)rule[2] & bit;
            if (ruleBit != 0 && blendBit != 0)
            {
                if ((((ulong)(uint)same | (uint)blend) & bit) == 0) return false;
            }
            else if ((ruleBit != 0 && ((ulong)(uint)same & bit) == 0) ||
                     (blendBit != 0 && ((ulong)(uint)blend & bit) == 0))
                return false;
        }
        return true;
    }

    private (int Column, int Row) GemsparkFrame(int x, int y, int type)
    {
        int[] FacesAt(int nx, int ny)
        {
            if (_world.TileTypeAt(nx, ny) != type) return [0, 0, 0, 0];
            int shape = _world.CellAt(nx, ny).Shape;
            return (uint)shape < (uint)BlockFaces.Length ? BlockFaces[shape] : BlockFaces[0];
        }
        int[] self = FacesAt(x, y);
        int[] north = FacesAt(x, y - 1);
        int[] west = FacesAt(x - 1, y);
        int[] east = FacesAt(x + 1, y);
        int[] south = FacesAt(x, y + 1);
        int mask = 0;
        if (self[0] != 0 && north[3] != 0) mask |= 1;
        if (self[1] != 0 && west[2] != 0) mask |= 2;
        if (self[2] != 0 && east[1] != 0) mask |= 4;
        if (self[3] != 0 && south[0] != 0) mask |= 8;
        if ((mask & 3) == 3 && north[1] != 0 && west[0] != 0)
        {
            int[] corner = FacesAt(x - 1, y - 1);
            if (corner[2] != 0 && corner[3] != 0) mask |= 16;
        }
        if ((mask & 5) == 5 && north[2] != 0 && east[0] != 0)
        {
            int[] corner = FacesAt(x + 1, y - 1);
            if (corner[1] != 0 && corner[3] != 0) mask |= 32;
        }
        if ((mask & 10) == 10 && south[1] != 0 && west[3] != 0)
        {
            int[] corner = FacesAt(x - 1, y + 1);
            if (corner[2] != 0 && corner[0] != 0) mask |= 64;
        }
        if ((mask & 12) == 12 && south[2] != 0 && east[3] != 0)
        {
            int[] corner = FacesAt(x + 1, y + 1);
            if (corner[1] != 0 && corner[0] != 0) mask |= 128;
        }
        if ((uint)mask >= (uint)_metadata.GemsparkFrames.Length ||
            _metadata.GemsparkFrames[mask] is not int[] frame) return (1, 1);
        int variant = Math.Min(2, FrameNumber(x, y, _metadata[type].LargeFrameType)) * 2;
        return (frame[variant], frame[variant + 1]);
    }

    private (int U, int V) WrapAndSpecial(int type, int u, int v)
    {
        u = Math.Max(0, u);
        v = Math.Max(0, v);
        if (_metadata[type].TextureWrap is TextureWrapRule wrap && wrap.WrapThreshold > 0 &&
            (wrap.ConditionalV is null || wrap.ConditionalV == v))
        {
            if (wrap.Vertical)
            {
                int count = v / wrap.WrapThreshold;
                v %= wrap.WrapThreshold;
                u += count * wrap.OffsetIncrement;
            }
            else
            {
                int count = u / wrap.WrapThreshold;
                u %= wrap.WrapThreshold;
                v += count * wrap.OffsetIncrement;
            }
        }
        if (type == 144) v = 0;
        if (type == 406)
        {
            int part = v / 54;
            if (part == 1) v = v % 54 + 56;
            else if (part == 2) v = v % 54 + 336;
        }
        if (type == 658)
        {
            int part = v / 54;
            if (part == 1) v = v % 54 + 540;
            else if (part == 2) v = v % 54 + 1080;
        }
        if (type == 733)
        {
            u = u % 54 + (v < 54 ? 54 : 0);
            v %= 54;
        }
        return (u, v);
    }

    private (double X, double Y) AnchorOffset(int type, int frameU, int frameV)
    {
        TileTextureProperties properties = _metadata[type];
        TileFrameAnchor anchor = TileFrameAnchor.None;
        if (properties.FrameAnchors is not null &&
            properties.FrameAnchors.TryGetValue(TileTextureProperties.FrameKey(frameU, frameV), out anchor))
        {
        }
        double x = anchor switch
        {
            TileFrameAnchor.Left => 0,
            TileFrameAnchor.Right => 16 - properties.TextureGridWidth,
            _ => (16 - properties.TextureGridWidth) / 2.0,
        };
        double y = anchor switch
        {
            TileFrameAnchor.Top => 0,
            TileFrameAnchor.Bottom => 16 - properties.TextureGridHeight,
            _ => (16 - properties.TextureGridHeight) / 2.0,
        };
        return (x, y);
    }

    private static int FrameNumber(int x, int y, int largeFrameType)
    {
        return largeFrameType switch
        {
            1 => Phlebas[y % 4][x % 3] - 1,
            2 => Lazure[x % 2][y % 2] - 1,
            _ => (x * 7 + y * 11) % 3,
        };
    }

}
