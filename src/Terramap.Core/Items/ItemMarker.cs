using System.Text.Json.Serialization;
using Terramap.Core.Catalogs;

namespace Terramap.Core.Items;

public enum ItemMarkerType
{
    Chest,
    Pot,
    Ore,
}

public sealed record ItemMarker(
    ItemMarkerType Type,
    int TileX,
    int TileY,
    string Label,
    uint Color,
    string Source)
{
    [JsonIgnore]
    public string ColorHex => Argb.ToHex(Color);
}

