using Terramap.Core.Catalogs;
using Terramap.Core.Model;

namespace Terramap.Rendering;

/// <summary>
/// Port of TerraMap's full dynamic map-color rules (1.4.5 snapshot):
/// tile frame/context options, tile and wall paint hue blending, echo blending
/// and per-layer backgrounds. This is the sole, always-on terrain color path.
/// </summary>
public sealed class TerraMapColorResolver
{
    private const double BeachDistance = 380.0;

    private static readonly bool[] Varies = BuildSet(
        5, 15, 19, 21, 26, 27, 28, 31, 51, 80, 82, 83, 84, 89, 105, 129, 133, 134, 137, 149, 160,
        165, 178, 184, 185, 186, 187, 227, 240, 242, 419, 420, 423, 428, 440, 441, 453, 457, 467, 468,
        493, 518, 519, 529, 530, 548, 560, 572, 591, 597, 627, 628, 647, 648, 649, 650, 653, 692, 693,
        694, 695, 696, 697);
    private static readonly bool[] TreeTrunk = BuildSet(5, 72, 583, 584, 585, 586, 587, 588, 589, 596, 616, 634);
    private static readonly bool[] Corrupt = BuildSet(23, 661, 25, 112, 163, 398, 400, 636);
    private static readonly bool[] Crimson = BuildSet(199, 662, 203, 234, 200, 399, 401, 205);
    private static readonly bool[] Hallow = BuildSet(109, 492, 117, 116, 164, 402, 403, 115);
    private static readonly bool[] Solid = BuildRanges(
        "0-2,6-10,19,22-23,25,30,37-41,43-48,51,53-54,56-60,63-68,70,75-76,107-109,111-112,116-123,127,130,137-138,140," +
        "145-148,150-164,166-170,175-177,179-183,188-200,202-204,206,208,211,221-226,229-230,232,234-235,239,248-253," +
        "255-268,272-274,284,311-313,315,321-322,325-329,336,340-348,350-353,357,365-371,379-381,383-385,387-388,396-404," +
        "407-409,415-418,421-422,426-427,430-439,446-451,458-460,472-474,476-479,481-484,492,495-496,498,500-503,507-508," +
        "512-517,534-537,539-541,546,557,562-563,566,618,625-628,633,635,641,659,661-662,664,666-692,708,711-719,722," +
        "726-732,734-750");

    private readonly TerraMapColorProfile _profile;
    private readonly IChunkSource _tiles;
    private readonly int _width;
    private readonly int _height;
    private readonly uint _version;
    private readonly bool _remix;
    private readonly double _worldSurfaceY;
    private readonly double _rockLayerY;
    private readonly double _hellLayerY;
    private readonly bool[] _frameImportant;
    private readonly uint[] _layerColors;

    public TerraMapColorResolver(TerraMapColorProfile profile, WorldHeader header, IChunkSource tiles)
        : this(profile, header.TilesWide, header.TilesHigh, header.FileVersion,
            header.WorldSurfaceY, header.RockLayerY, header.HellLayerY,
            (header.SeedFlags & WorldSeedFlags.RemixWorld) != 0, tiles)
    {
        _frameImportant = header.FrameImportant;
    }

    public TerraMapColorResolver(
        TerraMapColorProfile profile,
        int width,
        int height,
        uint version,
        double worldSurfaceY,
        double rockLayerY,
        double hellLayerY,
        bool remixWorld,
        IChunkSource tiles)
    {
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _tiles = tiles ?? throw new ArgumentNullException(nameof(tiles));
        _width = width;
        _height = height;
        _version = version;
        _remix = remixWorld;
        _worldSurfaceY = worldSurfaceY;
        _rockLayerY = rockLayerY;
        _hellLayerY = hellLayerY;
        _frameImportant = [];
        _layerColors = new uint[Math.Max(0, _height)];
        for (int y = 0; y < _height; y++)
            _layerColors[y] = ToArgb(ComputeLayerColor(y));
    }

    public TerraMapColorProfile Profile => _profile;
    /// <summary>The world file's tile-frame importance bitmap (terramap.cc calls it importance).</summary>
    public bool[] FrameImportant => _frameImportant;

    public uint GetSkyColor(int y) =>
        (uint)y < (uint)_layerColors.Length ? _layerColors[y] : 0xFF000000;

    public uint GetColor(int x, int y) => GetColor(x, y, _tiles.GetTile(x, y));

    public uint GetColor(int x, int y, in TileCell cell)
    {
        Rgb? blockColor = null;
        if (cell.IsActive || (cell.Flags & TileFlags.Inactive) != 0)
        {
            int type = cell.TileId;
            uint? tileColor = (uint)type < (uint)Varies.Length && Varies[type]
                ? GetTileMapColor(x, y, type, cell)
                : _profile.GetTileColor(type, 0);
            if (tileColor.HasValue)
            {
                uint raw = tileColor.Value;
                int tilePaint = type == 160 ? 0 : cell.TilePaint;
                if (tilePaint != 0 && (uint)tilePaint < (uint)_profile.PaintColors.Length)
                    blockColor = BlendHue(raw, _profile.PaintColors[tilePaint]);
                else
                    blockColor = Rgb.FromArgb(raw);
            }
        }

        bool echoBlock = (cell.Effects & TileEffects.EchoBlock) != 0;
        if (blockColor.HasValue && !echoBlock) return ToArgb(blockColor.Value);

        Rgb color;
        if (cell.Liquid != LiquidKind.None)
        {
            int liquidIndex = cell.Liquid switch
            {
                LiquidKind.Water => 0,
                LiquidKind.Lava => 1,
                LiquidKind.Honey => 2,
                LiquidKind.Shimmer => 3,
                _ => 0,
            };
            color = Rgb.FromArgb(_profile.LiquidColors[liquidIndex]);
        }
        else
        {
            Rgb? wallColor = null;
            if (cell.WallId != 0)
            {
                uint? baseWall = _profile.GetWallColor(cell.WallId, 0);
                if (!baseWall.HasValue || baseWall.Value == 0xFF000000)
                    baseWall = _profile.GetWallFallbackColor(cell.WallId);
                if (baseWall.HasValue)
                {
                    uint rawWall = baseWall.Value;
                    int wallPaint = cell.WallPaint;
                    if (wallPaint != 0 && (uint)wallPaint < (uint)_profile.PaintColors.Length)
                        wallColor = BlendHue(rawWall, _profile.PaintColors[wallPaint]);
                    else
                        wallColor = Rgb.FromArgb(rawWall);
                }
            }

            if (wallColor.HasValue)
            {
                bool echoWall = (cell.Effects & TileEffects.EchoWall) != 0;
                color = echoWall
                    ? BlendColor(Rgb.FromArgb(GetSkyColor(y)), wallColor.Value, 0.1)
                    : wallColor.Value;
            }
            else
            {
                color = Rgb.FromArgb(GetSkyColor(y));
            }
        }

        if (blockColor.HasValue) color = BlendColor(color, blockColor.Value, 0.15);
        return ToArgb(color);
    }

    private uint? GetTileMapColor(int x, int y, int type, in TileCell cell)
    {
        switch (type)
        {
            case 5:
                return _profile.GetTileColor(5, IsMushroomTree(x, y, cell) ? 1 : 0);
            case 51:
            case 697:
                if ((x + y) % 2 == 0) return null;
                break;
            case 19:
                if (cell.FrameV == 864) return null;
                break;
            case 184:
                if (Div(cell.FrameU, 22) == 10) type = 627;
                break;
        }
        return _profile.GetTileColor(type, GetTileBaseOption(x, y, type, cell));
    }

    private int GetTileBaseOption(int x, int y, int type, in TileCell cell)
    {
        int frameX = cell.FrameU;
        int frameY = cell.FrameV;
        switch (type)
        {
            case 89:
                return Div(frameX, 54) switch { 0 or 21 or 23 => 0, 43 => 2, _ => 1 };
            case 160:
            case 627:
            case 628:
            case 692:
                return (x + y) % 9;
            case 80:
                return GetCactusOption(x, y, frameX, frameY);
            case 529:
            {
                (int corrupt, int crimson, int hallowed, int max) =
                    GetBiomeInfluence(x, x, y + 1, y + 1);
                if (corrupt == 0 && crimson == 0 && hallowed == 0)
                    return x < BeachDistance || x > _width - BeachDistance ? 1 : 0;
                if (hallowed == max) return 2;
                return crimson != max ? 4 : 3;
            }
            case 530:
            {
                int groundY = y - Div(frameY % 36, 18) + 2;
                int left = x - Div(frameX % 54, 18);
                (int corrupt, int crimson, int hallowed, int max) =
                    GetBiomeInfluence(left, left + 3, groundY, groundY);
                if (corrupt == 0 && crimson == 0 && hallowed == 0) return 0;
                if (hallowed == max) return 1;
                return crimson != max ? 3 : 2;
            }
            case 19:
                return Div(frameY, 18) == 48 ? 1 : 0;
            case 15:
            {
                int style = Div(frameY, 40);
                return style == 1 || style == 20 ? 1 : 0;
            }
            case 518:
            case 519:
                return Div(frameY, 18);
            case 572:
                return Div(frameY, 36);
            case 21:
            case 441:
                return Div(frameX, 36) switch
                {
                    1 or 2 or 10 or 13 or 15 => 1,
                    3 or 4 => 2,
                    6 => 3,
                    11 or 17 => 4,
                    _ => 0,
                };
            case 467:
            case 468:
            {
                int style = Div(frameX, 36);
                if (style <= 11) return style;
                return style switch
                {
                    12 or 13 or 15 or 18 => 10,
                    14 or 17 => 7,
                    16 => 3,
                    _ => 12,
                };
            }
            case 560:
            {
                int style = Div(frameX, 36);
                return style >= 0 && style <= 2 ? style : 0;
            }
            case 28:
            case 653:
                if (frameY < 144) return 0;
                if (frameY < 252) return 1;
                if (frameY < 360 || (frameY >= 900 && frameY < 1008)) return 2;
                if (frameY < 468) return 3;
                if (frameY < 576) return 4;
                if (frameY < 684) return 5;
                if (frameY < 792) return 6;
                if (frameY < 900) return 8;
                if (frameY < 1008) return 7;
                if (frameY < 1116) return 0;
                if (frameY < 1224) return 3;
                return 7;
            case 27:
                return frameY < 34 ? 1 : 0;
            case 31:
            case 696:
                return frameX >= 36 ? 1 : 0;
            case 26:
            case 695:
                return frameX >= 54 ? 1 : 0;
            case 137:
                return Div(frameY, 18) switch
                {
                    1 or 2 or 3 or 4 => 1,
                    5 => 2,
                    _ => 0,
                };
            case 82:
            case 83:
            case 84:
                return Math.Min(Div(frameX, 18), 6);
            case 591:
                return Div(frameX, 36);
            case 105:
                if (frameX >= 1548 && frameX <= 1654) return 1;
                if (frameX >= 1656 && frameX <= 1798) return 2;
                return 0;
            case 133:
                return frameX < 52 ? 0 : 1;
            case 134:
                return frameX < 28 ? 0 : 1;
            case 149:
                return y % 3;
            case 165:
            case 693:
            case 694:
                if (frameX < 54) return 0;
                if (frameX < 106) return 1;
                if (frameX >= 216) return 1;
                if (frameX < 162) return 2;
                return 3;
            case 178:
                return Math.Min(Div(frameX, 18), 6);
            case 184:
                return frameX < 242 ? Div(frameX, 22) : 0;
            case 650:
                return SmallPileOption(Div(frameX, 18));
            case 649:
                return MediumPileOption(Div(frameX, 36) + (Div(frameY, 18) - 1) * 18);
            case 185:
                if (frameY < 18) return SmallPileOption(Div(frameX, 18));
                return MediumPileOption(Div(frameX, 36) + (Div(frameY, 18) - 1) * 18);
            case 186:
            case 647:
            {
                int n = Div(frameX, 54);
                if (n < 7) return 2;
                if (n < 22 || n == 33 || n == 34 || n == 35) return 0;
                if (n < 25) return 1;
                if (n == 25) return 5;
                if (n < 32) return 3;
                return 0;
            }
            case 187:
            case 648:
            {
                int n = Div(frameX, 54) + Div(frameY, 36) * 36;
                if (n < 3 || n == 14 || n == 15 || n == 16) return 0;
                if (n < 6) return 6;
                if (n < 9) return 7;
                if (n < 18) return 4;
                if (n < 23) return 8;
                if (n < 25) return 0;
                if (n < 29) return 1;
                if (n < 47) return 0;
                if (n < 50) return 1;
                if (n < 52) return 10;
                if (n < 55) return 2;
                return 0;
            }
            case 227:
                return Div(frameX, 34);
            case 129:
                return frameX >= 324 ? 1 : 0;
            case 240:
            {
                int n = Div(frameX, 54) + Div(frameY, 54) * 36;
                if ((n >= 0 && n <= 11) || (n >= 47 && n <= 53) || n == 72 || n == 73 || n == 75) return 0;
                if ((n >= 12 && n <= 15) || (n >= 18 && n <= 35) || (n >= 63 && n <= 71) || n == 74 ||
                    (n >= 76 && n <= 100)) return 1;
                if (n == 16 || n == 17) return 2;
                if (n >= 41 && n <= 45) return 3;
                if (n == 46) return 4;
                return 0;
            }
            case 242:
                return Div(frameX, 106) == 0 && Div(frameY, 72) >= 22 && Div(frameY, 72) <= 24 ? 1 : 0;
            case 440:
                return Math.Min(Div(frameX, 54), 6);
            case 457:
                return Math.Min(Div(frameX, 36), 4);
            case 453:
                return Math.Min(Div(frameX, 36), 2);
            case 419:
                return Math.Min(Div(frameX, 18), 2);
            case 428:
                return Math.Min(Div(frameY, 18), 3);
            case 420:
                return Math.Min(Div(frameY, 18), 5);
            case 423:
                return Math.Min(Div(frameY, 18), 6);
            case 493:
                return Math.Min(Div(frameX, 18), 5);
            case 548:
                return Div(frameX, 54) < 7 ? 0 : 1;
            case 597:
            {
                int kind = Div(frameX, 54);
                return kind >= 0 && kind <= 10 ? kind : 0;
            }
            default:
                return 0;
        }
    }

    private int GetCactusOption(int x, int y, int frameX, int frameY)
    {
        int cx = x;
        if (frameX == 36) cx--;
        if (frameX == 54) cx++;
        if (frameX == 108) cx = frameY != 18 ? cx + 1 : cx - 1;
        if (!InWorld(cx, y, 2)) return 0;
        bool foundCactus = GetTypeAt(cx, y) == 80 && IsActiveAt(cx, y);
        int ty = y;
        while (!IsActiveAt(cx, ty) || !SolidAt(GetTypeAt(cx, ty)) || !foundCactus)
        {
            if (GetTypeAt(cx, ty) == 80 && IsActiveAt(cx, ty)) foundCactus = true;
            if (ty + 1 > y + 20 || !InWorld(cx, ty + 1, 2)) break;
            ty++;
        }
        if (!IsActiveAt(cx, ty)) return 0;
        return GetTypeAt(cx, ty) switch
        {
            112 => 1,
            116 => 2,
            234 => 3,
            _ => 0,
        };
    }

    private (int Corrupt, int Crimson, int Hallow, int Max) GetBiomeInfluence(
        int startX, int endX, int startY, int endY)
    {
        int corrupt = 0, crimson = 0, hallowed = 0;
        for (int i = Math.Max(startX, 0); i <= endX && i < _width; i++)
        {
            for (int j = Math.Max(startY, 0); j <= endY && j < _height; j++)
            {
                int type = GetTypeAt(i, j);
                if (At(Corrupt, type)) corrupt++;
                if (At(Crimson, type)) crimson++;
                if (At(Hallow, type)) hallowed++;
            }
        }
        return (corrupt, crimson, hallowed, Math.Max(corrupt, Math.Max(crimson, hallowed)));
    }

    private bool IsMushroomTree(int x, int y, in TileCell cell)
    {
        (int bottomX, int bottomY) = GetTreeBottom(x, y, cell);
        return InWorld(bottomX, bottomY) && IsActiveAt(bottomX, bottomY) &&
               GetTypeAt(bottomX, bottomY) == 70;
    }

    private (int X, int Y) GetTreeBottom(int x, int y, in TileCell cell)
    {
        int frameCol = Div(cell.FrameU, 22);
        int frameRow = Div(cell.FrameV, 22);
        if (frameCol == 3 && frameRow <= 2) x++;
        else if (frameCol == 4 && frameRow >= 3 && frameRow <= 5) x--;
        else if (frameCol == 1 && frameRow >= 6 && frameRow <= 8) x--;
        else if (frameCol == 2 && frameRow >= 6 && frameRow <= 8) x++;
        else if (frameCol == 2 && frameRow >= 9) x++;
        else if (frameCol == 3 && frameRow >= 9) x--;
        if (x < 0 || x >= _width) return (x, y);
        while (y < _height - 1 &&
               (!IsActiveAt(x, y) || At(TreeTrunk, GetTypeAt(x, y)) || GetTypeAt(x, y) == 72))
            y++;
        return (x, y);
    }

    private static int SmallPileOption(int n)
    {
        if (n < 6 || n == 28 || n == 29 || n == 30 || n == 31 || n == 32) return 0;
        if (n < 12 || n == 33 || n == 34 || n == 35) return 1;
        if (n < 28) return 2;
        if (n < 48) return 3;
        if (n < 54) return 4;
        if (n < 72) return 0;
        if (n == 72) return 1;
        if (n < 78) return 11;
        return 0;
    }

    private static int MediumPileOption(int n)
    {
        if (n < 6 || n == 19 || n == 20 || n == 21 || n == 22 || n == 23 || n == 24 || n == 33 ||
            n == 38 || n == 39 || n == 40) return 0;
        if (n < 16) return 2;
        if (n < 19 || n == 31 || n == 32) return 1;
        if (n < 31) return 3;
        if (n < 38) return 4;
        if (n < 59) return 0;
        if (n < 62) return 1;
        if (n < 65) return 11;
        return 0;
    }

    private bool InWorld(int x, int y, int fluff = 0) =>
        x >= fluff && x < _width - fluff && y >= fluff && y < _height - fluff;

    private TileCell CellAt(int x, int y) => _tiles.GetTile(x, y);

    private bool IsActiveAt(int x, int y)
    {
        TileCell cell = CellAt(x, y);
        return cell.IsActive && (cell.Flags & TileFlags.Inactive) == 0;
    }

    private int GetTypeAt(int x, int y) => CellAt(x, y).TileId;

    private static bool SolidAt(int type) => At(Solid, type);

    private static bool At(bool[] set, int id) => (uint)id < (uint)set.Length && set[id];

    private static int Div(int value, int divisor) => value / divisor;

    private Rgb BlendHue(uint baseColor, uint tint)
    {
        (double bh, double bs, double bv) = RgbToHsv(baseColor);
        (double th, double ts, double _) = RgbToHsv(tint);
        (double r, double g, double b) = HsvToRgb(th, ts == 0 ? 0 : bs, bv);
        return BlendColorF(new Rgb(r, g, b), Rgb.FromArgb(tint), 0.3);
    }

    private static Rgb BlendColor(Rgb baseColor, Rgb tint, double strength) =>
        BlendColorF(baseColor, tint, strength);

    private static Rgb BlendColorF(Rgb baseColor, Rgb tint, double strength) => new(
        baseColor.R + JsRound(strength * (tint.R - baseColor.R)),
        baseColor.G + JsRound(strength * (tint.G - baseColor.G)),
        baseColor.B + JsRound(strength * (tint.B - baseColor.B)));

    private static double JsRound(double value) => Math.Floor(value + 0.5);

    private static (double H, double S, double V) RgbToHsv(uint argb)
    {
        double r = ((argb >> 16) & 0xFF) / 255.0;
        double g = ((argb >> 8) & 0xFF) / 255.0;
        double b = (argb & 0xFF) / 255.0;
        double v = Math.Max(r, Math.Max(g, b));
        double diff = v - Math.Min(r, Math.Min(g, b));
        if (diff == 0) return (0, 0, JsRound(v * 100));

        double s = diff / v;
        double DiffC(double c) => (v - c) / 6.0 / diff + 0.5;
        double h;
        if (v == r) h = DiffC(b) - DiffC(g);
        else if (v == g) h = 1.0 / 3.0 + DiffC(r) - DiffC(b);
        else h = 2.0 / 3.0 + DiffC(g) - DiffC(r);
        if (h < 0) h += 1;
        else if (h > 1) h -= 1;
        return (JsRound(h * 360.0), JsRound(s * 100.0), JsRound(v * 100.0));
    }

    private static (double R, double G, double B) HsvToRgb(double hue, double saturation, double value)
    {
        double h = hue / 60.0;
        double s = saturation / 100.0;
        double v = value / 100.0;
        int hi = ((int)Math.Floor(h) % 6 + 6) % 6;
        double f = h - Math.Floor(h);
        double p = 255.0 * v * (1.0 - s);
        double q = 255.0 * v * (1.0 - s * f);
        double t = 255.0 * v * (1.0 - s * (1.0 - f));
        v *= 255.0;
        (double r, double g, double b) = hi switch
        {
            0 => (v, t, p),
            1 => (q, v, p),
            2 => (p, v, t),
            3 => (p, q, v),
            4 => (t, p, v),
            _ => (v, p, q),
        };
        return (JsRound(r), JsRound(g), JsRound(b));
    }

    private Rgb ComputeLayerColor(int y)
    {
        if (y < _worldSurfaceY)
        {
            if (_remix) return new Rgb(0, 0, 0);
            if (_version < 315) return Rgb.FromArgb(0xFF84AAF8);
            return BlendColor(
                new Rgb(55, 58, 248),
                new Rgb(150, 180, 251),
                y / _worldSurfaceY);
        }
        if (y < _rockLayerY) return new Rgb(88, 61, 46);
        if (y < _hellLayerY) return new Rgb(74, 67, 60);
        return new Rgb(0, 0, 0);
    }

    private static uint ToArgb(Rgb color) =>
        (0xFFu << 24) |
        ((uint)ClampByte(color.R) << 16) |
        ((uint)ClampByte(color.G) << 8) |
        ClampByte(color.B);

    private static byte ClampByte(double value)
    {
        if (!double.IsFinite(value)) return 0;
        int rounded = (int)Math.Round(value, MidpointRounding.ToEven);
        return (byte)Math.Clamp(rounded, 0, 255);
    }

    private static bool[] BuildSet(params int[] ids)
    {
        var set = new bool[754];
        foreach (int id in ids)
            if ((uint)id < (uint)set.Length) set[id] = true;
        return set;
    }

    private static bool[] BuildRanges(string ranges)
    {
        var set = new bool[754];
        foreach (string range in ranges.Split(','))
        {
            string[] parts = range.Split('-');
            int start = int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture);
            int end = parts.Length == 1 ? start : int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
            for (int id = start; id <= end && id < set.Length; id++) set[id] = true;
        }
        return set;
    }

    /// <summary>Double-channel RGB used by the original HSV/paint blends.</summary>
    private readonly record struct Rgb(double R, double G, double B)
    {
        public static Rgb FromArgb(uint argb) =>
            new((argb >> 16) & 0xFF, (argb >> 8) & 0xFF, argb & 0xFF);
    }
}
