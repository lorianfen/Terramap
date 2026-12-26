using System.Text.Json;

namespace Terramap.Core.Catalogs;

/// <summary>ItemId -> display-name lookup loaded from a replaceable JSON catalog.</summary>
public sealed class ItemCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<int, string> _items;

    private ItemCatalog(
        int schemaVersion,
        string catalogId,
        string source,
        IReadOnlyList<string> gameVersions,
        IReadOnlyList<int> worldFileVersions,
        Dictionary<int, string> items)
    {
        SchemaVersion = schemaVersion;
        CatalogId = catalogId;
        Source = source;
        GameVersions = gameVersions;
        WorldFileVersions = worldFileVersions;
        _items = items;
    }

    public int SchemaVersion { get; }
    public string CatalogId { get; }
    public string Source { get; }
    public IReadOnlyList<string> GameVersions { get; }
    public IReadOnlyList<int> WorldFileVersions { get; }
    public int Count => _items.Count;
    public IReadOnlyDictionary<int, string> Items => _items;

    public static ItemCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        CatalogDto dto;
        try
        {
            using var stream = File.OpenRead(path);
            dto = JsonSerializer.Deserialize<CatalogDto>(stream, JsonOptions)
                ?? throw new InvalidDataException($"Item catalog '{path}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Item catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }

        if (dto.SchemaVersion != 1)
            throw new InvalidDataException($"Item catalog '{path}': unsupported schemaVersion {dto.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(dto.CatalogId))
            throw new InvalidDataException($"Item catalog '{path}': catalogId is required.");
        if (string.IsNullOrWhiteSpace(dto.Source))
            throw new InvalidDataException($"Item catalog '{path}': source is required.");
        if (dto.Items is null)
            throw new InvalidDataException($"Item catalog '{path}': items array is required.");

        var items = new Dictionary<int, string>(dto.Items.Count);
        foreach (ItemDto item in dto.Items)
        {
            if (item.Id < 0)
                throw new InvalidDataException($"Item catalog '{path}': negative item id {item.Id}.");
            if (string.IsNullOrWhiteSpace(item.Name))
                throw new InvalidDataException($"Item catalog '{path}': item {item.Id} has an empty name.");
            if (!items.TryAdd(item.Id, item.Name))
                throw new InvalidDataException($"Item catalog '{path}': duplicate item id {item.Id}.");
        }

        return new ItemCatalog(
            dto.SchemaVersion,
            dto.CatalogId,
            dto.Source,
            (dto.GameVersions ?? []).ToArray(),
            (dto.WorldFileVersions ?? []).ToArray(),
            items);
    }

    public bool TryGetName(int itemId, out string name) => _items.TryGetValue(itemId, out name!);

    public string NameOrFallback(int itemId) =>
        _items.TryGetValue(itemId, out string? name) ? name : $"Item #{itemId}";

    private sealed class CatalogDto
    {
        public int SchemaVersion { get; set; }
        public string? CatalogId { get; set; }
        public string? Source { get; set; }
        public List<string>? GameVersions { get; set; }
        public List<int>? WorldFileVersions { get; set; }
        public List<ItemDto>? Items { get; set; }
    }

    private sealed class ItemDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
    }
}

