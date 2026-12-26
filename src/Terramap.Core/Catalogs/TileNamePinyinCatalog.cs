using System.Globalization;
using System.Text.Json;

namespace Terramap.Core.Catalogs;

/// <summary>
/// Checked-in, tone-less Hanyu Pinyin sort keys for the Chinese tile names.
/// Keeping this as data makes name ordering independent of the OS collation.
/// </summary>
public sealed class TileNamePinyinCatalog
{
    private readonly IReadOnlyDictionary<int, string> _keys;

    private TileNamePinyinCatalog(int schemaVersion, string locale, IReadOnlyDictionary<int, string> keys)
    {
        SchemaVersion = schemaVersion;
        Locale = locale;
        _keys = keys;
    }

    public int SchemaVersion { get; }
    public string Locale { get; }
    public IReadOnlyDictionary<int, string> Keys => _keys;

    public static TileNamePinyinCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out JsonElement schemaElement) ||
                !schemaElement.TryGetInt32(out int schemaVersion) ||
                schemaVersion != 1)
                throw new InvalidDataException(
                    $"Tile pinyin catalog '{path}': schemaVersion must be 1.");

            string locale = root.TryGetProperty("locale", out JsonElement localeElement) &&
                            localeElement.ValueKind == JsonValueKind.String
                ? localeElement.GetString() ?? string.Empty
                : string.Empty;

            if (!root.TryGetProperty("tiles", out JsonElement tilesElement) ||
                tilesElement.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException(
                    $"Tile pinyin catalog '{path}': tiles object is required.");

            var keys = new Dictionary<int, string>();
            foreach (JsonProperty property in tilesElement.EnumerateObject())
            {
                if (!int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture,
                        out int tileId) || tileId < 0)
                    throw new InvalidDataException(
                        $"Tile pinyin catalog '{path}': invalid tile id '{property.Name}'.");
                if (property.Value.ValueKind != JsonValueKind.String)
                    throw new InvalidDataException(
                        $"Tile pinyin catalog '{path}': sort key for tile {tileId} must be a string.");
                string key = property.Value.GetString() ?? string.Empty;
                if (key.Length == 0)
                    throw new InvalidDataException(
                        $"Tile pinyin catalog '{path}': sort key for tile {tileId} is empty.");
                keys.Add(tileId, key);
            }

            if (keys.Count == 0)
                throw new InvalidDataException(
                    $"Tile pinyin catalog '{path}': no pinyin keys were defined.");
            return new TileNamePinyinCatalog(schemaVersion, locale, keys);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Tile pinyin catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }
    }

    public bool TryGetKey(int tileId, out string key) => _keys.TryGetValue(tileId, out key!);

    public string GetKey(int tileId) =>
        _keys.TryGetValue(tileId, out string? key)
            ? key
            : throw new KeyNotFoundException($"No pinyin sort key for tile {tileId}.");
}

public enum TileLegendSortField
{
    Count,
    Name,
}

/// <summary>
/// Total order for the map-colour legend. Chinese-leading names are ordered
/// by their full tone-less pinyin key; non-Han-leading names follow in a
/// case-insensitive ordinal group. Name is the only tie-breaker for count.
/// </summary>
public static class TileLegendOrdering
{
    public static IReadOnlyList<T> Sort<T>(
        IEnumerable<T> source,
        TileLegendSortField field,
        Func<T, int> tileId,
        Func<T, string> name,
        Func<T, long> count,
        Func<T, string> pinyinKey)
    {
        ArgumentNullException.ThrowIfNull(source);
        IEnumerable<T> ordered = field switch
        {
            TileLegendSortField.Name => OrderByName(source, tileId, name, pinyinKey),
            TileLegendSortField.Count => OrderByCount(source, tileId, name, count, pinyinKey),
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
        return ordered.ToList();
    }

    private static IOrderedEnumerable<T> OrderByCount<T>(
        IEnumerable<T> source,
        Func<T, int> tileId,
        Func<T, string> name,
        Func<T, long> count,
        Func<T, string> pinyinKey)
    {
        IOrderedEnumerable<T> ordered = source.OrderByDescending(count);
        return ThenByName(ordered, tileId, name, pinyinKey);
    }

    private static IEnumerable<T> OrderByName<T>(
        IEnumerable<T> source,
        Func<T, int> tileId,
        Func<T, string> name,
        Func<T, string> pinyinKey)
    {
        IOrderedEnumerable<T> ordered = source.OrderBy(item =>
            IsChineseLeadingName(name(item)) ? 0 : 1);
        return ThenByName(ordered, tileId, name, pinyinKey);
    }

    private static IOrderedEnumerable<T> ThenByName<T>(
        IOrderedEnumerable<T> source,
        Func<T, int> tileId,
        Func<T, string> name,
        Func<T, string> pinyinKey)
    {
        return source
            .ThenBy(item => IsChineseLeadingName(name(item)) ? 0 : 1)
            .ThenBy(item => NameSortKey(name(item), pinyinKey(item)), StringComparer.OrdinalIgnoreCase)
            .ThenBy(name, StringComparer.Ordinal)
            .ThenBy(tileId);
    }

    private static string NameSortKey(string displayName, string pinyinKey) =>
        IsChineseLeadingName(displayName) ? pinyinKey : displayName;

    public static bool IsChineseLeadingName(string displayName)
    {
        ArgumentNullException.ThrowIfNull(displayName);
        if (displayName.Length == 0) return false;
        char first = displayName[0];
        return first is >= '\u3400' and <= '\u4DBF' or
               >= '\u4E00' and <= '\u9FFF' or
               >= '\uF900' and <= '\uFAFF';
    }
}
