using System.Globalization;
using System.Text.Json;

namespace Terramap.Core.Catalogs;

/// <summary>
/// Limited, source-backed tile U/V variant names. The current Stage 9 table
/// covers only doors (10/11), chandeliers (34) and statues (105); an unknown
/// variant deliberately falls back to the accepted type-level tile name.
/// </summary>
public sealed class TileStyleNameCatalog
{
    private readonly IReadOnlyDictionary<int, IReadOnlyDictionary<(int U, int V), string>> _styles;

    private TileStyleNameCatalog(
        int schemaVersion,
        string locale,
        IReadOnlyDictionary<int, IReadOnlyDictionary<(int U, int V), string>> styles)
    {
        SchemaVersion = schemaVersion;
        Locale = locale;
        _styles = styles;
    }

    public int SchemaVersion { get; }
    public string Locale { get; }
    public IReadOnlyList<int> TileIds => _styles.Keys.OrderBy(id => id).ToArray();
    public int StyleCount => _styles.Values.Sum(styles => styles.Count);

    public static TileStyleNameCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out JsonElement schemaElement) ||
                !schemaElement.TryGetInt32(out int schemaVersion) ||
                schemaVersion != 1)
                throw new InvalidDataException($"Tile style name catalog '{path}': schemaVersion must be 1.");

            string locale = root.TryGetProperty("locale", out JsonElement localeElement) &&
                            localeElement.ValueKind == JsonValueKind.String
                ? localeElement.GetString() ?? string.Empty
                : string.Empty;
            if (!root.TryGetProperty("styles", out JsonElement stylesElement) ||
                stylesElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Tile style name catalog '{path}': styles object is required.");

            var styles = new Dictionary<int, IReadOnlyDictionary<(int U, int V), string>>();
            foreach (JsonProperty tileProperty in stylesElement.EnumerateObject())
            {
                if (!int.TryParse(tileProperty.Name, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int tileId) || tileId < 0)
                    throw new InvalidDataException(
                        $"Tile style name catalog '{path}': invalid tile id '{tileProperty.Name}'.");
                if (tileProperty.Value.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException(
                        $"Tile style name catalog '{path}': style map for tile {tileId} must be an object.");

                var names = new Dictionary<(int U, int V), string>();
                foreach (JsonProperty frame in tileProperty.Value.EnumerateObject())
                {
                    string[] parts = frame.Name.Split(',');
                    if (parts.Length != 2 ||
                        !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int u) ||
                        !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                        throw new InvalidDataException(
                            $"Tile style name catalog '{path}': invalid U/V key '{frame.Name}' for tile {tileId}.");
                    if (frame.Value.ValueKind != JsonValueKind.String ||
                        string.IsNullOrWhiteSpace(frame.Value.GetString()))
                        throw new InvalidDataException(
                            $"Tile style name catalog '{path}': style {tileId}:{frame.Name} has an empty name.");
                    if (!names.TryAdd((u, v), frame.Value.GetString()!))
                        throw new InvalidDataException(
                            $"Tile style name catalog '{path}': duplicate style {tileId}:{frame.Name}.");
                }
                if (names.Count == 0)
                    throw new InvalidDataException(
                        $"Tile style name catalog '{path}': tile {tileId} has no styles.");
                if (!styles.TryAdd(tileId, names))
                    throw new InvalidDataException(
                        $"Tile style name catalog '{path}': duplicate tile id {tileId}.");
            }
            if (styles.Count == 0)
                throw new InvalidDataException($"Tile style name catalog '{path}': no styles were defined.");
            return new TileStyleNameCatalog(schemaVersion, locale, styles);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Tile style name catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }
    }

    public bool TryGetName(int tileId, short frameU, short frameV, out string name)
    {
        if (_styles.TryGetValue(tileId, out IReadOnlyDictionary<(int U, int V), string>? styles) &&
            styles.TryGetValue((frameU, frameV), out string? styleName))
        {
            name = styleName;
            return true;
        }
        name = string.Empty;
        return false;
    }

    public string ResolveName(TileNameCatalog fallback, int tileId, short frameU, short frameV) =>
        TryGetName(tileId, frameU, frameV, out string? name) ? name : fallback.GetTileName(tileId);
}
