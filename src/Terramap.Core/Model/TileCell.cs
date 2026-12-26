using System.Runtime.InteropServices;

namespace Terramap.Core.Model;

/// <summary>
/// The compact tile value retained by the stage 1 model.
/// It retains the frame coordinates, paint ids and echo flags needed by the
/// optional TerraMap color rules and the later local-texture pass.
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct TileCell : IEquatable<TileCell>
{
    public ushort TileId;
    public ushort WallId;
    public byte LiquidAmount;
    public LiquidKind Liquid;
    /// <summary>Raw frame U/V in tile-sheet pixels; -1 when the tile type is not framed.</summary>
    public short FrameU;
    public short FrameV;
    /// <summary>Tile paint id (0 = none), used only by optional color styles.</summary>
    public byte TilePaint;
    /// <summary>Wall paint id (0 = none), used only by optional color styles.</summary>
    public byte WallPaint;
    /// <summary>The raw Terraria brick-style/slope bits (header2 bits 4..6).</summary>
    public byte Shape;
    public TileFlags Flags;
    public TileEffects Effects;

    public readonly bool IsActive => (Flags & TileFlags.Active) != 0;

    public readonly bool Equals(TileCell other) =>
        TileId == other.TileId &&
        WallId == other.WallId &&
        LiquidAmount == other.LiquidAmount &&
        Liquid == other.Liquid &&
        FrameU == other.FrameU &&
        FrameV == other.FrameV &&
        TilePaint == other.TilePaint &&
        WallPaint == other.WallPaint &&
        Shape == other.Shape &&
        Flags == other.Flags &&
        Effects == other.Effects;

    public override readonly bool Equals(object? obj) => obj is TileCell other && Equals(other);

    public override readonly int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(TileId);
        hash.Add(WallId);
        hash.Add(LiquidAmount);
        hash.Add(Liquid);
        hash.Add(FrameU);
        hash.Add(FrameV);
        hash.Add(TilePaint);
        hash.Add(WallPaint);
        hash.Add(Shape);
        hash.Add(Flags);
        hash.Add(Effects);
        return hash.ToHashCode();
    }

    public static bool operator ==(TileCell left, TileCell right) => left.Equals(right);
    public static bool operator !=(TileCell left, TileCell right) => !left.Equals(right);
}

[Flags]
public enum TileEffects : byte
{
    None = 0,
    EchoBlock = 1 << 0,
    EchoWall = 1 << 1,
}

[Flags]
public enum TileFlags : byte
{
    None = 0,
    Active = 1 << 0,
    Inactive = 1 << 1,
    Actuator = 1 << 2,
    WireRed = 1 << 3,
    WireBlue = 1 << 4,
    WireGreen = 1 << 5,
    WireYellow = 1 << 6,
}

public enum LiquidKind : byte
{
    None = 0,
    Water = 1,
    Lava = 2,
    Honey = 3,
    // Matches the game/TEdit encoded value; ink bytes 1..3 are base liquids
    // and header3 bit 7 overrides the type with this shimmer marker.
    Shimmer = 8,
}
