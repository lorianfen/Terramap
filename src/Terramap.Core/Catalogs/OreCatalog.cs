using System.Text.Json;

namespace Terramap.Core.Catalogs;

public sealed record OreDefinition(int TileId, string Name, string Key, uint Color);

/// <summary>TileId -> local ore marker definition. Ore coordinates come only from tile scans.</summary>
public sealed class OreCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<int, OreDefinition> _byTileId;
    private readonly bool[] _oreTileId;

    private OreCatalog(
        int schemaVersion,
        string catalogId,
        string source,
        IReadOnlyList<string> gameVersions,
        IReadOnlyList<int> worldFileVersions,
        OreDefinition[] ores)
    {
        SchemaVersion = schemaVersion;
        CatalogId = catalogId;
        Source = source;
        GameVersions = gameVersions;
        WorldFileVersions = worldFileVersions;
        Ores = ores;
        _byTileId = ores.ToDictionary(ore => ore.TileId);
        _oreTileId = new bool[ushort.MaxValue + 1];
        foreach (OreDefinition ore in ores) _oreTileId[ore.TileId] = true;
    }

    public int SchemaVersion { get; }
    public string CatalogId { get; }
    public string Source { get; }
    public IReadOnlyList<string> GameVersions { get; }
    public IReadOnlyList<int> WorldFileVersions { get; }
    public IReadOnlyList<OreDefinition> Ores { get; }
    public int Count => Ores.Count;

    public static OreCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        CatalogDto dto;
        try
        {
            using var stream = File.OpenRead(path);
            dto = JsonSerializer.Deserialize<CatalogDto>(stream, JsonOptions)
                ?? throw new InvalidDataException($"Ore catalog '{path}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Ore catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }

        if (dto.SchemaVersion != 1)
            throw new InvalidDataException($"Ore catalog '{path}': unsupported schemaVersion {dto.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(dto.CatalogId))
            throw new InvalidDataException($"Ore catalog '{path}': catalogId is required.");
        if (string.IsNullOrWhiteSpace(dto.Source))
            throw new InvalidDataException($"Ore catalog '{path}': source is required.");
        if (dto.Ores is null)
            throw new InvalidDataException($"Ore catalog '{path}': ores array is required.");

        var seen = new HashSet<int>();
        var ores = new List<OreDefinition>(dto.Ores.Count);
        foreach (OreDto item in dto.Ores)
        {
            if (item.TileId <= 0 || item.TileId > ushort.MaxValue)
                throw new InvalidDataException($"Ore catalog '{path}': tileId {item.TileId} is outside 1..65535.");
            if (item.TileId == 28)
                throw new InvalidDataException($"Ore catalog '{path}': tileId 28 is reserved for pots.");
            if (!seen.Add(item.TileId))
                throw new InvalidDataException($"Ore catalog '{path}': duplicate tileId {item.TileId}.");
            if (string.IsNullOrWhiteSpace(item.Name))
                throw new InvalidDataException($"Ore catalog '{path}': tileId {item.TileId} has an empty name.");
            if (string.IsNullOrWhiteSpace(item.Key))
                throw new InvalidDataException($"Ore catalog '{path}': tileId {item.TileId} has an empty key.");

            uint color = Argb.Parse(item.Argb, $"Ore catalog '{path}' tileId {item.TileId}");
            ores.Add(new OreDefinition(item.TileId, item.Name, item.Key, color));
        }

        return new OreCatalog(
            dto.SchemaVersion,
            dto.CatalogId,
            dto.Source,
            (dto.GameVersions ?? []).ToArray(),
            (dto.WorldFileVersions ?? []).ToArray(),
            ores.ToArray());
    }

    public bool TryGet(int tileId, out OreDefinition? ore) => _byTileId.TryGetValue(tileId, out ore);

    /// <summary>Allocation-free tile-id membership for the 20M-cell scan predicate.</summary>
    public bool IsOre(int tileId) => (uint)tileId < (uint)_oreTileId.Length && _oreTileId[tileId];

    public IReadOnlyCollection<int> TileIds => _byTileId.Keys;

    private sealed class CatalogDto
    {
        public int SchemaVersion { get; set; }
        public string? CatalogId { get; set; }
        public string? Source { get; set; }
        public List<string>? GameVersions { get; set; }
        public List<int>? WorldFileVersions { get; set; }
        public List<OreDto>? Ores { get; set; }
    }

    private sealed class OreDto
    {
        public int TileId { get; set; }
        public string? Name { get; set; }
        public string? Key { get; set; }
        public string? Argb { get; set; }
    }
}
