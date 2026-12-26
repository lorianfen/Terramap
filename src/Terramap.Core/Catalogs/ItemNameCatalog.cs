using System.Globalization;
using System.Text.Json;

namespace Terramap.Core.Catalogs;

/// <summary>
/// ItemId -> Chinese display-name lookup. Item ids remain the stable key; the
/// English item catalog is retained separately as source data.
/// </summary>
public sealed class ItemNameCatalog
{
    private readonly IReadOnlyDictionary<int, string> _items;

    private ItemNameCatalog(int schemaVersion, string locale, IReadOnlyDictionary<int, string> items)
    {
        SchemaVersion = schemaVersion;
        Locale = locale;
        _items = items;
    }

    public int SchemaVersion { get; }
    public string Locale { get; }
    public IReadOnlyDictionary<int, string> Items => _items;
    public int Count => _items.Count;

    public static ItemNameCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out JsonElement schemaElement) ||
                !schemaElement.TryGetInt32(out int schemaVersion) ||
                schemaVersion != 1)
                throw new InvalidDataException($"Item name catalog '{path}': schemaVersion must be 1.");

            string locale = root.TryGetProperty("locale", out JsonElement localeElement) &&
                            localeElement.ValueKind == JsonValueKind.String
                ? localeElement.GetString() ?? string.Empty
                : string.Empty;
            if (!root.TryGetProperty("items", out JsonElement itemsElement) ||
                itemsElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Item name catalog '{path}': items object is required.");

            var items = new Dictionary<int, string>();
            foreach (JsonProperty property in itemsElement.EnumerateObject())
            {
                if (!int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int itemId) || itemId < 0)
                    throw new InvalidDataException(
                        $"Item name catalog '{path}': invalid item id '{property.Name}'.");
                if (property.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException(
                        $"Item name catalog '{path}': name for item {itemId} must be a string.");
                string? name = property.Value.GetString();
                if (string.IsNullOrWhiteSpace(name))
                    throw new InvalidDataException($"Item name catalog '{path}': name for item {itemId} is empty.");
                items.Add(itemId, name);
            }

            if (items.Count == 0)
                throw new InvalidDataException($"Item name catalog '{path}': no item names were defined.");
            return new ItemNameCatalog(schemaVersion, locale, items);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Item name catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }
    }

    public bool TryGetName(int itemId, out string name) => _items.TryGetValue(itemId, out name!);

    public string GetItemName(int itemId) =>
        _items.TryGetValue(itemId, out string? name) ? name : $"物品 #{itemId}";
}
