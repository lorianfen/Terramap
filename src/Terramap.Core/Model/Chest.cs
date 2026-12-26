namespace Terramap.Core.Model;

public sealed class Chest
{
    public Chest(int x, int y, string name, int maxItems, IReadOnlyList<ChestItem> items)
    {
        X = x;
        Y = y;
        Name = name;
        MaxItems = maxItems;
        Items = items;
    }

    public int X { get; }
    public int Y { get; }
    public string Name { get; }
    public int MaxItems { get; }

    /// <summary>Only occupied slots are materialized; Slot preserves the original slot index.</summary>
    public IReadOnlyList<ChestItem> Items { get; }
}

public sealed record ChestItem(int Slot, int ItemId, int Stack, byte Prefix);

