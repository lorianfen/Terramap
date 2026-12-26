using System.Globalization;
using System.Text.Json;

namespace Terramap.Core.Catalogs;

/// <summary>
/// Chinese display names for tile ids. The English names in
/// tile-color-table.json remain the stable source names; this side table is
/// intentionally separate so it can be extended without changing the palette
/// schema.
/// </summary>
public sealed class TileNameCatalog
{
    private readonly IReadOnlyDictionary<int, string> _tiles;

    private TileNameCatalog(int schemaVersion, string locale, IReadOnlyDictionary<int, string> tiles)
    {
        SchemaVersion = schemaVersion;
        Locale = locale;
        _tiles = tiles;
    }

    public int SchemaVersion { get; }
    public string Locale { get; }
    public IReadOnlyDictionary<int, string> Tiles => _tiles;

    public static TileNameCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out JsonElement schemaElement) ||
                !schemaElement.TryGetInt32(out int schemaVersion) ||
                schemaVersion != 1)
                throw new InvalidDataException($"Tile name catalog '{path}': schemaVersion must be 1.");

            string locale = root.TryGetProperty("locale", out JsonElement localeElement) && localeElement.ValueKind == JsonValueKind.String
                ? localeElement.GetString() ?? string.Empty
                : string.Empty;

            if (!root.TryGetProperty("tiles", out JsonElement tilesElement) || tilesElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Tile name catalog '{path}': tiles object is required.");

            var tiles = new Dictionary<int, string>();
            foreach (JsonProperty property in tilesElement.EnumerateObject())
            {
                if (!int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int tileId) || tileId < 0)
                    throw new InvalidDataException($"Tile name catalog '{path}': invalid tile id '{property.Name}'.");
                if (property.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException($"Tile name catalog '{path}': name for tile {tileId} must be a string.");
                string? name = property.Value.GetString();
                if (string.IsNullOrWhiteSpace(name))
                    throw new InvalidDataException($"Tile name catalog '{path}': name for tile {tileId} is empty.");
                tiles.Add(tileId, name);
            }

            if (tiles.Count == 0)
                throw new InvalidDataException($"Tile name catalog '{path}': no tile names were defined.");

            return new TileNameCatalog(schemaVersion, locale, tiles);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Tile name catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }
    }

    public string GetTileName(int tileId) =>
        _tiles.TryGetValue(tileId, out string? name) ? name : $"图格 #{tileId}";
}

