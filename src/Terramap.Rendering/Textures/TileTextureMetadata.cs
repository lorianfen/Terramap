using System.Text.Json;

namespace Terramap.Rendering.Textures;

public readonly record struct TextureWrapRule(
    bool Vertical,
    int OffsetIncrement,
    int WrapThreshold,
    int? ConditionalV);

public enum TileFrameAnchor : byte
{
    None,
    Left,
    Right,
    Top,
    Bottom,
}

/// <summary>One tile's TEdit/terramap.cc texture properties plus the small
/// default set used when the upstream table has no explicit entry.</summary>
public sealed class TileTextureProperties
{
    public bool IsFramed { get; init; }
    public bool IsSolid { get; init; }
    public bool CanBlend { get; init; }
    public bool IsStone { get; init; }
    public bool IsGrass { get; init; }
    public int? MergeWith { get; init; }
    public int LargeFrameType { get; init; }
    public int TextureGridWidth { get; init; } = 16;
    public int TextureGridHeight { get; init; } = 16;
    public int FrameGapWidth { get; init; } = 2;
    public int FrameGapHeight { get; init; } = 2;
    public TextureWrapRule? TextureWrap { get; init; }
    public Dictionary<long, TileFrameAnchor>? FrameAnchors { get; init; }

    internal static long FrameKey(int u, int v) =>
        ((long)(uint)(ushort)u << 32) | (uint)(ushort)v;
}

/// <summary>
/// Stage7B texture metadata from the terramap.cc textureLoader bundle
/// (source: TEdit 6ed49c5ec17791d3d8b723d7f89caa738480f61e). Besides texture
/// grid/gap/anchor and wrap rules it carries the site's unframed-tile
/// same/blend framing tables and the wall/gemspark frame lookup tables.
/// No pixels are included: texture sheets remain local to the user's install.
/// </summary>
public sealed class TileTextureMetadata
{
    private readonly TileTextureProperties[] _tiles;
    private readonly bool[] _gemsparkTileIds;
    private readonly bool[] _wallTruncatingTileIds;
    private readonly TextureWrapRule?[] _wrap;

    private TileTextureMetadata(
        TileTextureProperties[] tiles,
        int[][][] baseRules,
        int[][][] blendRules,
        int[][][] grassRules,
        int[][] mergeValidation,
        int[][] wallFrames,
        int[][] gemsparkFrames,
        int[] wallLargeFrames,
        bool[] gemsparkTileIds,
        bool[] wallTruncatingTileIds)
    {
        _tiles = tiles;
        BaseRules = baseRules;
        BlendRules = blendRules;
        GrassRules = grassRules;
        MergeValidation = mergeValidation;
        WallFrames = wallFrames;
        GemsparkFrames = gemsparkFrames;
        WallLargeFrames = wallLargeFrames;
        _gemsparkTileIds = gemsparkTileIds;
        _wallTruncatingTileIds = wallTruncatingTileIds;
        _wrap = new TextureWrapRule?[tiles.Length];
        for (int id = 0; id < tiles.Length; id++) _wrap[id] = tiles[id].TextureWrap;
    }

    public int TileCount => _tiles.Length;
    public TileTextureProperties this[int tileId] =>
        (uint)tileId < (uint)_tiles.Length ? _tiles[tileId] : DefaultProperties;

    public int[][][] BaseRules { get; }
    public int[][][] BlendRules { get; }
    public int[][][] GrassRules { get; }
    public int[][] MergeValidation { get; }
    public int[][] WallFrames { get; }
    public int[][] GemsparkFrames { get; }
    public int[] WallLargeFrames { get; }

    public bool IsGemsparkTile(int tileId) =>
        (uint)tileId < (uint)_gemsparkTileIds.Length && _gemsparkTileIds[tileId];

    public bool TruncatesWalls(int tileId) =>
        (uint)tileId < (uint)_wallTruncatingTileIds.Length && _wallTruncatingTileIds[tileId];

    private static TileTextureProperties DefaultProperties { get; } = new();

    public bool IsFramed(int tileId) => this[tileId].IsFramed;

    public static TileTextureMetadata Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = document.RootElement;
        if (!root.TryGetProperty("schemaVersion", out JsonElement schema) || schema.GetInt32() != 2)
            throw new InvalidDataException("Tile texture metadata schemaVersion must be 2.");
        int count = root.TryGetProperty("tileCount", out JsonElement countElement)
            ? countElement.GetInt32()
            : 754;
        if (count <= 0 || count > 4096) throw new InvalidDataException("Tile texture metadata has an invalid tileCount.");

        var tiles = new TileTextureProperties[count];
        for (int id = 0; id < count; id++) tiles[id] = new TileTextureProperties();
        foreach (JsonProperty property in root.GetProperty("tiles").EnumerateObject())
        {
            if (!int.TryParse(property.Name, out int id) || (uint)id >= (uint)count)
                throw new InvalidDataException($"Tile texture metadata has an invalid tile id '{property.Name}'.");
            JsonElement value = property.Value;
            int width = 16;
            int height = 16;
            if (value.TryGetProperty("textureGrid", out JsonElement grid) &&
                grid.ValueKind == JsonValueKind.Array && grid.GetArrayLength() == 2)
            {
                int candidateWidth = grid[0].GetInt32();
                int candidateHeight = grid[1].GetInt32();
                if (candidateWidth > 0 && candidateWidth <= 512) width = candidateWidth;
                if (candidateHeight > 0 && candidateHeight <= 512) height = candidateHeight;
            }
            int gapWidth = 2;
            int gapHeight = 2;
            if (value.TryGetProperty("frameGap", out JsonElement gap) &&
                gap.ValueKind == JsonValueKind.Array && gap.GetArrayLength() == 2)
            {
                gapWidth = gap[0].GetInt32();
                gapHeight = gap[1].GetInt32();
            }
            int? mergeWith = null;
            if (value.TryGetProperty("mergeWith", out JsonElement merge) &&
                merge.ValueKind != JsonValueKind.Null)
                mergeWith = merge.GetInt32();
            TextureWrapRule? wrap = null;
            if (value.TryGetProperty("textureWrap", out JsonElement wrapElement) &&
                wrapElement.ValueKind == JsonValueKind.Object)
            {
                string axis = wrapElement.GetProperty("axis").GetString() ?? "";
                if (axis is not ("U" or "V"))
                    throw new InvalidDataException($"Tile {id} has an unknown textureWrap axis '{axis}'.");
                int offset = wrapElement.GetProperty("offsetIncrement").GetInt32();
                int threshold = wrapElement.GetProperty("wrapThreshold").GetInt32();
                if (offset <= 0 || threshold <= 0)
                    throw new InvalidDataException($"Tile {id} has an invalid textureWrap rule.");
                int? conditional = wrapElement.TryGetProperty("conditionalV", out JsonElement conditionalElement)
                    ? conditionalElement.GetInt32()
                    : null;
                wrap = new TextureWrapRule(axis == "V", offset, threshold, conditional);
            }
            Dictionary<long, TileFrameAnchor>? anchors = null;
            if (value.TryGetProperty("frameAnchors", out JsonElement anchorElement) &&
                anchorElement.ValueKind == JsonValueKind.Object)
            {
                anchors = [];
                foreach (JsonProperty anchorProperty in anchorElement.EnumerateObject())
                {
                    string[] parts = anchorProperty.Name.Split(',');
                    if (parts.Length != 2 ||
                        !int.TryParse(parts[0], out int anchorU) ||
                        !int.TryParse(parts[1], out int anchorV))
                        throw new InvalidDataException($"Tile {id} has an invalid frame anchor '{anchorProperty.Name}'.");
                    TileFrameAnchor anchor = anchorProperty.Value.GetString() switch
                    {
                        "Left" => TileFrameAnchor.Left,
                        "Right" => TileFrameAnchor.Right,
                        "Top" => TileFrameAnchor.Top,
                        "Bottom" => TileFrameAnchor.Bottom,
                        _ => TileFrameAnchor.None,
                    };
                    anchors[TileTextureProperties.FrameKey(anchorU, anchorV)] = anchor;
                }
            }
            tiles[id] = new TileTextureProperties
            {
                IsFramed = value.TryGetProperty("isFramed", out JsonElement framed) && framed.GetBoolean(),
                IsSolid = value.TryGetProperty("isSolid", out JsonElement solid) && solid.GetBoolean(),
                CanBlend = value.TryGetProperty("canBlend", out JsonElement blend) && blend.GetBoolean(),
                IsStone = value.TryGetProperty("isStone", out JsonElement stone) && stone.GetBoolean(),
                IsGrass = value.TryGetProperty("isGrass", out JsonElement grass) && grass.GetBoolean(),
                MergeWith = mergeWith,
                LargeFrameType = value.TryGetProperty("largeFrameType", out JsonElement large)
                    ? large.GetInt32()
                    : 0,
                TextureGridWidth = width,
                TextureGridHeight = height,
                FrameGapWidth = gapWidth,
                FrameGapHeight = gapHeight,
                TextureWrap = wrap,
                FrameAnchors = anchors,
            };
        }

        int[][][][] rules = ParseRules(root.GetProperty("rules"));
        var metadata = new TileTextureMetadata(
            tiles,
            rules[0],
            rules[1],
            rules[2],
            ParseIntMatrix(root.GetProperty("mergeValidation")),
            ParseIntMatrix(root.GetProperty("wallFrames")),
            ParseGemspark(root.GetProperty("gemsparkFrames")),
            ParseWallLargeFrames(root.GetProperty("wallLargeFrames"), count),
            ParseTileIdSet(root.GetProperty("gemsparkTileIds"), count),
            ParseTileIdSet(root.GetProperty("wallTruncatingTileIds"), count));
        if (metadata.BaseRules.Length != 16 || metadata.BlendRules.Length != 16 ||
            metadata.GrassRules.Length != 16 || metadata.WallFrames.Length != 20 ||
            metadata.WallFrames.Any(row => row.Length != 8) ||
            metadata.MergeValidation.Length != 22 ||
            metadata.MergeValidation.Any(row => row.Length != 16))
            throw new InvalidDataException("Tile texture metadata framing table dimensions are invalid.");
        return metadata;
    }

    private static int[][][][] ParseRules(JsonElement rules)
    {
        string[] names = ["baseRules", "blendRules", "grassRules"];
        var result = new int[3][][][];
        for (int index = 0; index < names.Length; index++)
        {
            JsonElement table = rules.GetProperty(names[index]);
            result[index] = new int[table.GetArrayLength()][][];
            int bucket = 0;
            foreach (JsonElement list in table.EnumerateArray())
            {
                int rowCount = list.GetArrayLength();
                var rows = new int[rowCount][];
                int rowIndex = 0;
                foreach (JsonElement row in list.EnumerateArray())
                    rows[rowIndex++] = row.EnumerateArray().Select(item => item.GetInt32()).ToArray();
                result[index][bucket++] = rows;
            }
        }
        return result;
    }

    private static int[][] ParseIntMatrix(JsonElement matrix)
    {
        var result = new int[matrix.GetArrayLength()][];
        int index = 0;
        foreach (JsonElement row in matrix.EnumerateArray())
            result[index++] = row.EnumerateArray().Select(item => item.GetInt32()).ToArray();
        return result;
    }

    private static int[][] ParseGemspark(JsonElement map)
    {
        int maximum = 0;
        foreach (JsonProperty property in map.EnumerateObject())
            if (int.TryParse(property.Name, out int key)) maximum = Math.Max(maximum, key);
        var result = new int[maximum + 1][];
        foreach (JsonProperty property in map.EnumerateObject())
        {
            if (!int.TryParse(property.Name, out int key)) continue;
            result[key] = property.Value.EnumerateArray().Select(item => item.GetInt32()).ToArray();
        }
        return result;
    }

    private static int[] ParseWallLargeFrames(JsonElement map, int count)
    {
        var result = new int[Math.Max(count, 367)];
        foreach (JsonProperty property in map.EnumerateObject())
            if (int.TryParse(property.Name, out int id) && (uint)id < (uint)result.Length)
                result[id] = property.Value.GetInt32();
        return result;
    }

    private static bool[] ParseTileIdSet(JsonElement set, int count)
    {
        var result = new bool[count];
        foreach (JsonElement item in set.EnumerateArray())
        {
            int id = item.GetInt32();
            if ((uint)id < (uint)count) result[id] = true;
        }
        return result;
    }
}
