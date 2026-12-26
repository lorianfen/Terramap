using System.Globalization;
using System.Text.Json;

namespace Terramap.Core.Catalogs;

/// <summary>
/// Optional TerraMap 1.4.5 map-color profile. The base color arrays are only
/// data; the frame-dependent selection and paint rules live in
/// Terramap.Rendering.TerraMapColorResolver.
/// </summary>
public sealed class TerraMapColorProfile
{
    private TerraMapColorProfile(
        string styleId,
        string displayName,
        string source,
        string terramapCommit,
        string teditCommit,
        string terramapVersion,
        string notes,
        uint?[][] tileColors,
        uint?[][] wallColors,
        uint?[] wallFallbackColors,
        uint[] liquidColors,
        uint[] paintColors)
    {
        StyleId = styleId;
        DisplayName = displayName;
        Source = source;
        TerramapCommit = terramapCommit;
        TeditCommit = teditCommit;
        TerramapVersion = terramapVersion;
        Notes = notes;
        TileColors = tileColors;
        WallColors = wallColors;
        WallFallbackColors = wallFallbackColors;
        LiquidColors = liquidColors;
        PaintColors = paintColors;
    }

    public string StyleId { get; }
    public string DisplayName { get; }
    public string Source { get; }
    public string TerramapCommit { get; }
    public string TeditCommit { get; }
    public string TerramapVersion { get; }
    public string Notes { get; }
    public uint?[][] TileColors { get; }
    public uint?[][] WallColors { get; }
    public uint?[] WallFallbackColors { get; }
    public uint[] LiquidColors { get; }
    public uint[] PaintColors { get; }

    public uint? GetTileColor(int type, int option)
    {
        if ((uint)type >= (uint)TileColors.Length) return null;
        uint?[] options = TileColors[type];
        if (options.Length == 0) return null;
        if ((uint)option < (uint)options.Length && options[option].HasValue) return options[option];
        return options[0];
    }

    public uint? GetWallColor(int wallId, int option)
    {
        if ((uint)wallId >= (uint)WallColors.Length) return null;
        uint?[] options = WallColors[wallId];
        if (options.Length == 0) return null;
        if ((uint)option < (uint)options.Length && options[option].HasValue) return options[option];
        return options[0];
    }

    public uint? GetWallFallbackColor(int wallId) =>
        (uint)wallId < (uint)WallFallbackColors.Length ? WallFallbackColors[wallId] : null;

    public static TerraMapColorProfile Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 1)
                throw new InvalidDataException($"TerraMap color profile '{path}': schemaVersion must be 1.");

            uint?[][] tiles = ReadColorArray(root, "tileColors", path);
            uint?[][] walls = ReadColorArray(root, "wallColors", path);
            uint?[] wallFallback = ReadOptionalColorArray(root, "wallFallbackColors", path);
            uint[] liquids = ReadRequiredColorArray(root, "liquidColors", path);
            uint[] paint = ReadRequiredColorArray(root, "paintColors", path);

            if (tiles.Length != 754 || walls.Length != 367 || wallFallback.Length != 367 ||
                liquids.Length != 4 || paint.Length != 32)
                throw new InvalidDataException(
                    $"TerraMap color profile '{path}': expected 754 tiles, 367 walls, 367 wall fallbacks, " +
                    "4 liquids and 32 paint colors.");

            return new TerraMapColorProfile(
                root.GetProperty("styleId").GetString() ?? throw new InvalidDataException("styleId is required."),
                root.GetProperty("displayName").GetString() ?? "TerraMap 1.4.5",
                root.GetProperty("source").GetString() ?? string.Empty,
                root.GetProperty("terramapCommit").GetString() ?? string.Empty,
                root.GetProperty("teditCommit").GetString() ?? string.Empty,
                root.GetProperty("terramapVersion").GetString() ?? string.Empty,
                root.GetProperty("notes").GetString() ?? string.Empty,
                tiles,
                walls,
                wallFallback,
                liquids,
                paint);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"TerraMap color profile '{path}' is not valid JSON: {exception.Message}", exception);
        }
        catch (InvalidOperationException exception)
        {
            throw new InvalidDataException($"TerraMap color profile '{path}' is missing a required property: {exception.Message}", exception);
        }
    }

    private static uint?[][] ReadColorArray(JsonElement root, string property, string path)
    {
        if (!root.TryGetProperty(property, out JsonElement outer) || outer.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"TerraMap color profile '{path}': {property} array is required.");
        var result = new uint?[outer.GetArrayLength()][];
        int index = 0;
        foreach (JsonElement entry in outer.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException($"TerraMap color profile '{path}': {property}[{index}] must be an array.");
            var colors = new uint?[entry.GetArrayLength()];
            int option = 0;
            foreach (JsonElement color in entry.EnumerateArray())
                colors[option++] = ParseColor(color, path, $"{property}[{index}][{option - 1}]");
            result[index++] = colors;
        }
        return result;
    }

    private static uint?[] ReadOptionalColorArray(JsonElement root, string property, string path)
    {
        if (!root.TryGetProperty(property, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"TerraMap color profile '{path}': {property} array is required.");
        var result = new uint?[array.GetArrayLength()];
        int index = 0;
        foreach (JsonElement color in array.EnumerateArray())
            result[index++] = ParseColor(color, path, $"{property}[{index - 1}]");
        return result;
    }

    private static uint[] ReadRequiredColorArray(JsonElement root, string property, string path)
    {
        if (!root.TryGetProperty(property, out JsonElement array) || array.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException($"TerraMap color profile '{path}': {property} array is required.");
        var result = new uint[array.GetArrayLength()];
        int index = 0;
        foreach (JsonElement color in array.EnumerateArray())
        {
            uint? value = ParseColor(color, path, $"{property}[{index}]");
            result[index++] = value ??
                throw new InvalidDataException($"TerraMap color profile '{path}': {property}[{index - 1}] must not be null.");
        }
        return result;
    }

    private static uint? ParseColor(JsonElement element, string path, string field)
    {
        if (element.ValueKind == JsonValueKind.Null) return null;
        if (element.ValueKind != JsonValueKind.String)
            throw new InvalidDataException($"TerraMap color profile '{path}': {field} must be #RRGGBB or null.");
        string text = element.GetString() ?? string.Empty;
        if (text.Length != 6 ||
            !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb) ||
            rgb > 0xFFFFFF)
            throw new InvalidDataException($"TerraMap color profile '{path}': {field} must be a six-digit RGB value.");
        return 0xFF000000 | rgb;
    }
}
