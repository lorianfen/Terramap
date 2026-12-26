using System.Globalization;
using System.Text.Json;

namespace Terramap.Core.Catalogs;

/// <summary>
/// Chinese display names for walls, ore labels and chest labels. The English
/// text in the generated data tables remains the stable data key.
/// </summary>
public sealed class DisplayNameCatalog
{
    private readonly IReadOnlyDictionary<int, string> _walls;
    private readonly IReadOnlyDictionary<string, string> _ores;
    private readonly IReadOnlyDictionary<string, string> _chests;

    private DisplayNameCatalog(
        int schemaVersion,
        string locale,
        Dictionary<int, string> walls,
        Dictionary<string, string> ores,
        Dictionary<string, string> chests)
    {
        SchemaVersion = schemaVersion;
        Locale = locale;
        _walls = walls;
        _ores = ores;
        _chests = chests;
    }

    public int SchemaVersion { get; }
    public string Locale { get; }
    public IReadOnlyDictionary<int, string> Walls => _walls;
    public IReadOnlyDictionary<string, string> Ores => _ores;
    public IReadOnlyDictionary<string, string> Chests => _chests;

    public static DisplayNameCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (!root.TryGetProperty("schemaVersion", out JsonElement schemaElement) ||
                !schemaElement.TryGetInt32(out int schemaVersion) ||
                schemaVersion != 1)
                throw new InvalidDataException($"Display name catalog '{path}': schemaVersion must be 1.");

            string locale = root.TryGetProperty("locale", out JsonElement localeElement) &&
                            localeElement.ValueKind == JsonValueKind.String
                ? localeElement.GetString() ?? string.Empty
                : string.Empty;

            Dictionary<int, string> walls = ReadWalls(root, path);
            Dictionary<string, string> ores = ReadNames(root, "ores", path);
            Dictionary<string, string> chests = ReadNames(root, "chests", path);
            return new DisplayNameCatalog(schemaVersion, locale, walls, ores, chests);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Display name catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }
    }

    public string GetWallName(int wallId) =>
        _walls.TryGetValue(wallId, out string? name) ? name : $"墙 #{wallId}";

    public string GetOreName(string englishName) =>
        _ores.TryGetValue(englishName, out string? name) ? name : "矿石";

    public string GetChestName(string? label)
    {
        if (string.IsNullOrWhiteSpace(label) || string.Equals(label, "Chest", StringComparison.OrdinalIgnoreCase))
            return "箱子";
        if (_chests.TryGetValue(label, out string? name)) return name;
        return label.Any(ch => ch >= 0x2E80) ? label : "箱子";
    }

    private static Dictionary<int, string> ReadWalls(JsonElement root, string path)
    {
        if (!root.TryGetProperty("walls", out JsonElement wallsElement) || wallsElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Display name catalog '{path}': walls object is required.");
        var walls = new Dictionary<int, string>();
        foreach (JsonProperty property in wallsElement.EnumerateObject())
        {
            if (!int.TryParse(property.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out int wallId) ||
                wallId < 0 || wallId > ushort.MaxValue)
                throw new InvalidDataException($"Display name catalog '{path}': invalid wall id '{property.Name}'.");
            string name = RequireName(property, path, $"wall {wallId}");
            walls.Add(wallId, name);
        }
        if (walls.Count == 0)
            throw new InvalidDataException($"Display name catalog '{path}': no wall names were defined.");
        return walls;
    }

    private static Dictionary<string, string> ReadNames(JsonElement root, string section, string path)
    {
        if (!root.TryGetProperty(section, out JsonElement element) || element.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException($"Display name catalog '{path}': {section} object is required.");
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.IsNullOrWhiteSpace(property.Name))
                throw new InvalidDataException($"Display name catalog '{path}': {section} has an empty key.");
            names.Add(property.Name, RequireName(property, path, $"{section} '{property.Name}'"));
        }
        if (names.Count == 0)
            throw new InvalidDataException($"Display name catalog '{path}': no {section} names were defined.");
        return names;
    }

    private static string RequireName(JsonProperty property, string path, string description)
    {
        string? name = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString() : null;
        return !string.IsNullOrWhiteSpace(name)
            ? name!
            : throw new InvalidDataException($"Display name catalog '{path}': {description} must be a non-empty string.");
    }
}

