using Terramap.Core.Catalogs;
using Terramap.Core.Model;

namespace Terramap.Core.Search;

public sealed record ChestItemGroup(
    int ItemId,
    string Name,
    int TotalStack,
    int ChestCount,
    IReadOnlyList<int> ChestIndices);

/// <summary>
/// An in-memory index over the occupied slots of WorldDocument.Chests.
/// It is intentionally independent from the tile store and never writes.
/// </summary>
public sealed class ChestItemIndex
{
    private readonly IReadOnlyList<Chest> _chests;
    private readonly Dictionary<int, ChestItemGroup> _byItemId;

    private ChestItemIndex(IReadOnlyList<Chest> chests, Dictionary<int, ChestItemGroup> byItemId)
    {
        _chests = chests;
        _byItemId = byItemId;
        Items = byItemId.Values.OrderByDescending(item => item.TotalStack)
            .ThenBy(item => item.Name, StringComparer.Ordinal).ToArray();
    }

    public IReadOnlyList<ChestItemGroup> Items { get; }

    public static ChestItemIndex Build(IReadOnlyList<Chest> chests, ItemNameCatalog names)
    {
        ArgumentNullException.ThrowIfNull(chests);
        ArgumentNullException.ThrowIfNull(names);

        var stacks = new Dictionary<int, Dictionary<int, int>>();
        for (int chestIndex = 0; chestIndex < chests.Count; chestIndex++)
        {
            foreach (ChestItem item in chests[chestIndex].Items)
            {
                if (item.Stack <= 0) continue;
                if (!stacks.TryGetValue(item.ItemId, out Dictionary<int, int>? byChest))
                {
                    byChest = [];
                    stacks[item.ItemId] = byChest;
                }

                byChest[chestIndex] = byChest.GetValueOrDefault(chestIndex) + item.Stack;
            }
        }

        var groups = new Dictionary<int, ChestItemGroup>(stacks.Count);
        foreach (KeyValuePair<int, Dictionary<int, int>> item in stacks)
        {
            int[] indices = item.Value.Keys
                .OrderBy(index => chests[index].Y)
                .ThenBy(index => chests[index].X)
                .ToArray();
            int total = 0;
            foreach (int stack in item.Value.Values) total = checked(total + stack);
            groups[item.Key] = new ChestItemGroup(
                item.Key, names.GetItemName(item.Key), total, indices.Length, indices);
        }

        return new ChestItemIndex(chests, groups);
    }

    public IReadOnlyList<ChestItemGroup> Search(string? query, int limit = 60)
    {
        if (string.IsNullOrWhiteSpace(query) || limit <= 0) return [];
        string term = query.Trim();
        bool numeric = int.TryParse(term,
            System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out int itemId);
        return Items
            .Where(item => item.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                           (numeric && item.ItemId == itemId))
            .Take(limit)
            .ToArray();
    }

    public ChestItemGroup? GetByItemId(int itemId) =>
        _byItemId.TryGetValue(itemId, out ChestItemGroup? group) ? group : null;

    public int ChestCount => _chests.Count;
}
