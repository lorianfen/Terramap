using Terramap.Core.Model;

namespace Terramap.Core.Items;

/// <summary>Stage 2 Pot source: active TileId 28 only; no loot prediction.</summary>
public sealed class TileId28PotSource : IPotSource
{
    public const int PotTileId = 28;
    public string Id => "tile-id-28";

    public IReadOnlyList<ItemMarker> Locate(ItemLocationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        uint color = context.Colors.PotMarker.FillArgb;
        var markers = new List<ItemMarker>(context.PotHits.Count);
        foreach (TileHit hit in context.PotHits)
        {
            markers.Add(new ItemMarker(
                ItemMarkerType.Pot,
                hit.X,
                hit.Y,
                "Pot",
                color,
                $"tile:{PotTileId}"));
        }

        return markers;
    }
}
