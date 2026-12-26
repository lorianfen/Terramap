using System.Text.Json;
using Terramap.Core.Model;

namespace Terramap.Core.Analysis;

public sealed record NearbyBiomeCategory(
    string Key,
    string Name,
    IReadOnlyList<int> TileIds,
    int Threshold,
    bool Approximate,
    bool IsFallback,
    NearbyBiomeAdjustment? Adjustment);

public sealed record NearbyBiomeAdjustment(
    IReadOnlyList<int> OpposingTileIds,
    int OpposingPenalty,
    int SunflowerTileId,
    int SunflowerPenalty,
    int SkyblockThreshold);

public sealed record NearbyBiomeMatch(
    string Key,
    string Name,
    int Count,
    int Threshold,
    bool Approximate,
    bool IsFallback);

public sealed record NearbyBiomeResult(
    IReadOnlyList<NearbyBiomeMatch> Matches,
    int WindowWidth,
    int WindowHeight,
    long WindowTileCount);

/// <summary>
/// Nearby-environment evidence using the Wiki scan box and explicit tile-id
/// thresholds. No rendered color, wall, liquid or sky is consulted. Categories
/// may share evidence (for example purple ice counts for both Snow and
/// Corruption), and compatible categories may match at the same time.
/// </summary>
public sealed class NearbyBiomeCatalog
{
    private readonly NearbyBiomeCategory[] _categories;
    private readonly Dictionary<int, int[]> _categoriesByTile;

    private NearbyBiomeCatalog(
        int schemaVersion,
        int left,
        int right,
        int above,
        int below,
        string sourceTitle,
        int sourceRevision,
        string sourceGameVersion,
        NearbyBiomeCategory[] categories,
        Dictionary<int, int[]> categoriesByTile)
    {
        SchemaVersion = schemaVersion;
        Left = left;
        Right = right;
        Above = above;
        Below = below;
        SourceTitle = sourceTitle;
        SourceRevision = sourceRevision;
        SourceGameVersion = sourceGameVersion;
        _categories = categories;
        _categoriesByTile = categoriesByTile;
    }

    public int SchemaVersion { get; }
    public int Left { get; }
    public int Right { get; }
    public int Above { get; }
    public int Below { get; }
    public int WindowWidth => Left + Right + 1;
    public int WindowHeight => Above + Below + 1;
    public string SourceTitle { get; }
    public int SourceRevision { get; }
    public string SourceGameVersion { get; }
    public IReadOnlyList<NearbyBiomeCategory> Categories => _categories;

    public static NearbyBiomeCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
            JsonElement root = document.RootElement;
            int schemaVersion = RequireInt(root, "schemaVersion", path);
            if (schemaVersion != 2)
                throw new InvalidDataException($"Biome evidence catalog '{path}': schemaVersion must be 2.");

            if (!root.TryGetProperty("window", out JsonElement window) || window.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException($"Biome evidence catalog '{path}': window object is required.");
            int left = RequireInt(window, "left", path);
            int right = RequireInt(window, "right", path);
            int above = RequireInt(window, "above", path);
            int below = RequireInt(window, "below", path);
            if (left < 0 || right < 0 || above < 0 || below < 0 ||
                left > 1000 || right > 1000 || above > 1000 || below > 1000)
                throw new InvalidDataException($"Biome evidence catalog '{path}': invalid scan window.");

            string sourceTitle = string.Empty;
            int sourceRevision = 0;
            string sourceGameVersion = string.Empty;
            if (root.TryGetProperty("source", out JsonElement source) && source.ValueKind == JsonValueKind.Object)
            {
                sourceTitle = OptionalString(source, "title");
                sourceRevision = OptionalInt(source, "revision");
                sourceGameVersion = OptionalString(source, "gameVersion");
            }

            if (!root.TryGetProperty("categories", out JsonElement categoriesElement) ||
                categoriesElement.ValueKind != JsonValueKind.Array ||
                categoriesElement.GetArrayLength() == 0)
                throw new InvalidDataException($"Biome evidence catalog '{path}': categories array is required.");

            var categories = new List<NearbyBiomeCategory>();
            var categoriesByTile = new Dictionary<int, List<int>>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonElement categoryElement in categoriesElement.EnumerateArray())
            {
                string key = RequireString(categoryElement, "key", path);
                string name = RequireString(categoryElement, "name", path);
                if (!keys.Add(key))
                    throw new InvalidDataException($"Biome evidence catalog '{path}': duplicate category key '{key}'.");
                bool approximate = OptionalBool(categoryElement, "approximate");
                bool fallback = OptionalBool(categoryElement, "fallback");
                int threshold = OptionalInt(categoryElement, "threshold");
                if (fallback)
                {
                    if (threshold != 0)
                        throw new InvalidDataException($"Biome evidence catalog '{path}': fallback category '{key}' cannot have a threshold.");
                }
                else if (threshold <= 0)
                {
                    throw new InvalidDataException($"Biome evidence catalog '{path}': category '{key}' needs a positive threshold.");
                }
                if (!categoryElement.TryGetProperty("tileIds", out JsonElement idsElement) ||
                    idsElement.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException($"Biome evidence catalog '{path}': category '{key}' needs a tileIds array.");

                var ids = new List<int>();
                var seenIds = new HashSet<int>();
                foreach (JsonElement idElement in idsElement.EnumerateArray())
                {
                    if (idElement.ValueKind != JsonValueKind.Number || !idElement.TryGetInt32(out int tileId) ||
                        tileId < 0 || tileId > ushort.MaxValue)
                        throw new InvalidDataException($"Biome evidence catalog '{path}': invalid tile id in category '{key}'.");
                    if (!seenIds.Add(tileId))
                        throw new InvalidDataException($"Biome evidence catalog '{path}': duplicate tile id {tileId} in category '{key}'.");
                    ids.Add(tileId);
                }
                if (!fallback && ids.Count == 0)
                    throw new InvalidDataException($"Biome evidence catalog '{path}': category '{key}' has no tile ids.");

                NearbyBiomeAdjustment? adjustment = null;
                if (categoryElement.TryGetProperty("adjustment", out JsonElement adjustmentElement) &&
                    adjustmentElement.ValueKind == JsonValueKind.Object)
                {
                    var opposingIds = new List<int>();
                    if (adjustmentElement.TryGetProperty("opposingTileIds", out JsonElement opposingElement))
                    {
                        if (opposingElement.ValueKind != JsonValueKind.Array)
                            throw new InvalidDataException(
                                $"Biome evidence catalog '{path}': category '{key}' adjustment.opposingTileIds must be an array.");
                        foreach (JsonElement idElement in opposingElement.EnumerateArray())
                        {
                            if (!idElement.TryGetInt32(out int opposingId) || opposingId < 0 || opposingId > ushort.MaxValue)
                                throw new InvalidDataException(
                                    $"Biome evidence catalog '{path}': invalid opposing tile id in category '{key}'.");
                            opposingIds.Add(opposingId);
                        }
                    }
                    int opposingPenalty = OptionalInt(adjustmentElement, "opposingPenalty");
                    int sunflowerId = OptionalInt(adjustmentElement, "sunflowerTileId");
                    int sunflowerPenalty = OptionalInt(adjustmentElement, "sunflowerPenalty");
                    int skyblockThreshold = OptionalInt(adjustmentElement, "skyblockThreshold");
                    if (opposingPenalty < 0 || sunflowerPenalty < 0 || skyblockThreshold < 0)
                        throw new InvalidDataException(
                            $"Biome evidence catalog '{path}': category '{key}' has a negative adjustment.");
                    adjustment = new NearbyBiomeAdjustment(
                        opposingIds.AsReadOnly(), opposingPenalty, sunflowerId, sunflowerPenalty, skyblockThreshold);
                }

                int categoryIndex = categories.Count;
                foreach (int tileId in ids)
                {
                    if (!categoriesByTile.TryGetValue(tileId, out List<int>? owners))
                    {
                        owners = [];
                        categoriesByTile.Add(tileId, owners);
                    }
                    owners.Add(categoryIndex);
                }
                categories.Add(new NearbyBiomeCategory(
                    key, name, ids.AsReadOnly(), threshold, approximate, fallback, adjustment));
            }

            if (categories.Count(category => category.IsFallback) > 1)
                throw new InvalidDataException($"Biome evidence catalog '{path}': at most one fallback category is allowed.");

            return new NearbyBiomeCatalog(
                schemaVersion, left, right, above, below, sourceTitle, sourceRevision, sourceGameVersion,
                categories.ToArray(),
                categoriesByTile.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()));
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Biome evidence catalog '{path}' is not valid JSON: {exception.Message}", exception);
        }
    }

    public NearbyBiomeResult Classify(
        IChunkSource tiles, int centerTileX, int centerTileY, bool skyblockWorld = false)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        if ((uint)centerTileX >= (uint)tiles.Width || (uint)centerTileY >= (uint)tiles.Height)
            return new NearbyBiomeResult([], WindowWidth, WindowHeight, 0);

        int minX = Math.Max(0, centerTileX - Left);
        int maxX = Math.Min(tiles.Width - 1, centerTileX + Right);
        int minY = Math.Max(0, centerTileY - Above);
        int maxY = Math.Min(tiles.Height - 1, centerTileY + Below);
        int[] counts = new int[_categories.Length];
        var tileCounts = new Dictionary<int, int>();

        int firstChunkX = minX / TileChunk.Side;
        int firstChunkY = minY / TileChunk.Side;
        int lastChunkX = maxX / TileChunk.Side;
        int lastChunkY = maxY / TileChunk.Side;
        for (int chunkY = firstChunkY; chunkY <= lastChunkY; chunkY++)
        {
            int yStart = Math.Max(minY, chunkY * TileChunk.Side);
            int yEnd = Math.Min(maxY, chunkY * TileChunk.Side + TileChunk.Side - 1);
            for (int chunkX = firstChunkX; chunkX <= lastChunkX; chunkX++)
            {
                int xStart = Math.Max(minX, chunkX * TileChunk.Side);
                int xEnd = Math.Min(maxX, chunkX * TileChunk.Side + TileChunk.Side - 1);
                TileChunk chunk = tiles.GetChunk(chunkX, chunkY);
                for (int y = yStart; y <= yEnd; y++)
                {
                    int localY = y & (TileChunk.Side - 1);
                    for (int x = xStart; x <= xEnd; x++)
                    {
                        TileCell cell = chunk[x & (TileChunk.Side - 1), localY];
                        if (!cell.IsActive) continue;
                        tileCounts[cell.TileId] = tileCounts.TryGetValue(cell.TileId, out int count) ? count + 1 : 1;
                        if (!_categoriesByTile.TryGetValue(cell.TileId, out int[]? owners)) continue;
                        foreach (int categoryIndex in owners) counts[categoryIndex]++;
                    }
                }
            }
        }

        var matches = new List<NearbyBiomeMatch>();
        NearbyBiomeCategory? fallback = null;
        for (int index = 0; index < _categories.Length; index++)
        {
            NearbyBiomeCategory category = _categories[index];
            if (category.IsFallback)
            {
                fallback = category;
                continue;
            }
            int required = category.Threshold;
            NearbyBiomeAdjustment? adjustment = category.Adjustment;
            if (adjustment is not null)
            {
                if (skyblockWorld && adjustment.SkyblockThreshold > 0)
                    required = adjustment.SkyblockThreshold;
                if (adjustment.SunflowerPenalty > 0 && adjustment.SunflowerTileId >= 0)
                    required += tileCounts.GetValueOrDefault(adjustment.SunflowerTileId) * adjustment.SunflowerPenalty;
                if (adjustment.OpposingPenalty > 0)
                {
                    int opposing = 0;
                    foreach (int tileId in adjustment.OpposingTileIds)
                        opposing += tileCounts.GetValueOrDefault(tileId);
                    required += opposing * adjustment.OpposingPenalty;
                }
            }
            if (counts[index] < required) continue;
            matches.Add(new NearbyBiomeMatch(
                category.Key, category.Name, counts[index], required,
                category.Approximate, category.IsFallback));
        }
        if (matches.Count == 0 && fallback is not null)
        {
            matches.Add(new NearbyBiomeMatch(
                fallback.Key, fallback.Name, 0, 0, fallback.Approximate, fallback.IsFallback));
        }

        long windowTileCount = (long)(maxX - minX + 1) * (maxY - minY + 1);
        return new NearbyBiomeResult(matches, WindowWidth, WindowHeight, windowTileCount);
    }

    private static string RequireString(JsonElement element, string property, string path) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!
            : throw new InvalidDataException($"Biome evidence catalog '{path}': '{property}' must be a non-empty string.");

    private static string OptionalString(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int RequireInt(JsonElement element, string property, string path) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetInt32(out int number)
            ? number
            : throw new InvalidDataException($"Biome evidence catalog '{path}': '{property}' must be an integer.");

    private static int OptionalInt(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.TryGetInt32(out int number)
            ? number
            : 0;

    private static bool OptionalBool(JsonElement element, string property) =>
        element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.True;
}
