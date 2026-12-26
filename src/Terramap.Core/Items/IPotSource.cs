using Terramap.Core.Catalogs;
using Terramap.Core.Model;

namespace Terramap.Core.Items;

/// <summary>
/// Pot marker source. Implementations receive the shared scan results; they do
/// not run their own tile scan. A future source may ignore the scan results
/// and use WorldDocument entities instead.
/// </summary>
public interface IPotSource
{
    string Id { get; }

    IReadOnlyList<ItemMarker> Locate(ItemLocationContext context);
}

public sealed class ItemLocationContext
{
    internal ItemLocationContext(
        WorldDocument world,
        TileColorTable colors,
        IReadOnlyList<TileHit> potHits,
        IReadOnlyList<TileHit> oreHits)
    {
        World = world;
        Colors = colors;
        PotHits = potHits;
        OreHits = oreHits;
    }

    public WorldDocument World { get; }
    public TileColorTable Colors { get; }

    /// <summary>Active TileId 28 hits from the shared single scan.</summary>
    public IReadOnlyList<TileHit> PotHits { get; }
    public IReadOnlyList<TileHit> OreHits { get; }
}

