using System.Globalization;
using System.Text.Json;
using Terramap.Core.Model;

namespace Terramap.Core.Catalogs;

public readonly record struct SkyStop(double Depth, uint Argb);

/// <summary>
/// Piecewise-linear sky colors keyed by normalized depth:
/// depth = tileY / (TilesHigh - 1), clamped to [0, 1].
/// </summary>
public sealed class SkyColorTable
{
    private readonly SkyStop[] _stops;

    internal SkyColorTable(SkyStop[] stops)
    {
        _stops = stops;
    }

    public IReadOnlyList<SkyStop> Stops => _stops;

    public uint Sample(int tileY, int tilesHigh)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tilesHigh);
        if ((uint)tileY >= (uint)tilesHigh)
            throw new ArgumentOutOfRangeException(nameof(tileY));

        double depth = tilesHigh <= 1 ? 0.0 : (double)tileY / (tilesHigh - 1);
        return Sample(depth);
    }

    public uint Sample(double depth)
    {
        if (double.IsNaN(depth)) throw new ArgumentOutOfRangeException(nameof(depth));

        depth = Math.Clamp(depth, 0.0, 1.0);
        if (_stops.Length == 0) throw new InvalidOperationException("Sky color table has no stops.");

        if (depth <= _stops[0].Depth) return _stops[0].Argb;
        for (int i = 1; i < _stops.Length; i++)
        {
            if (depth > _stops[i].Depth) continue;
            SkyStop low = _stops[i - 1];
            SkyStop high = _stops[i];
            double t = (depth - low.Depth) / (high.Depth - low.Depth);
            return Argb.Lerp(low.Argb, high.Argb, t);
        }

        return _stops[^1].Argb;
    }
}

public sealed record MarkerRadiusPair(int Scale1, int Scale2)
{
    public int ForScale(int scale) => scale switch
    {
        1 => Scale1,
        2 => Scale2,
            _ => throw new ArgumentOutOfRangeException(nameof(scale), scale, "Scale must be 1 or 2."),
    };
}

public enum MarkerShape
{
    Square,
    Diamond,
    Circle,
}

public sealed record FilledMarkerStyle(
    MarkerShape Shape,
    uint FillArgb,
    uint OutlineArgb,
    int OutlinePixels,
    MarkerRadiusPair Radius);

public sealed record OreMarkerStyle(
    uint OutlineArgb,
    int OutlinePixels,
    MarkerRadiusPair Radius);

public sealed record LegendStyle(
    uint BackgroundArgb,
    uint TextArgb,
    uint MutedTextArgb,
    string FontFamily,
    int FontSizePx,
    int PaddingPx,
    int SwatchGapPx,
    int EntryGapPx,
    int RowGapPx,
    int SwatchRadiusPx,
    string? NoteText);

public sealed record PaletteFallback(
    uint TileArgb,
    uint WallArgb,
    uint LiquidArgb,
    uint SkyArgb);

public sealed class TileColorTable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<int, uint> _tiles;
    private readonly Dictionary<int, uint> _walls;
    private readonly Dictionary<LiquidKind, uint> _liquids;

    private TileColorTable(
        int schemaVersion,
        string paletteId,
        bool approximate,
        string source,
        IReadOnlyList<string> gameVersions,
        IReadOnlyList<int> worldFileVersions,
        Dictionary<int, string> tileNames,
        Dictionary<int, uint> tiles,
        Dictionary<int, string> wallNames,
        Dictionary<int, uint> walls,
        Dictionary<LiquidKind, uint> liquids,
        SkyColorTable sky,
        FilledMarkerStyle chestMarker,
        FilledMarkerStyle potMarker,
        OreMarkerStyle oreMarker,
        LegendStyle legend,
        PaletteFallback fallback)
    {
        SchemaVersion = schemaVersion;
        PaletteId = paletteId;
        Approximate = approximate;
        Source = source;
        GameVersions = gameVersions;
        WorldFileVersions = worldFileVersions;
        TileNames = tileNames;
        _tiles = tiles;
        WallNames = wallNames;
        _walls = walls;
        _liquids = liquids;
        Sky = sky;
        ChestMarker = chestMarker;
        PotMarker = potMarker;
        OreMarker = oreMarker;
        Legend = legend;
        Fallback = fallback;
    }

    public int SchemaVersion { get; }
    public string PaletteId { get; }
    public bool Approximate { get; }
    public string Source { get; }
    public IReadOnlyList<string> GameVersions { get; }
    public IReadOnlyList<int> WorldFileVersions { get; }
    public IReadOnlyDictionary<int, string> TileNames { get; }
    public IReadOnlyDictionary<int, uint> Tiles => _tiles;
    public IReadOnlyDictionary<int, string> WallNames { get; }
    public IReadOnlyDictionary<int, uint> Walls => _walls;
    public IReadOnlyDictionary<LiquidKind, uint> Liquids => _liquids;
    public SkyColorTable Sky { get; }
    public FilledMarkerStyle ChestMarker { get; }
    public FilledMarkerStyle PotMarker { get; }
    public OreMarkerStyle OreMarker { get; }
    public LegendStyle Legend { get; }
    public PaletteFallback Fallback { get; }
    public int TileCount => _tiles.Count;
    public int WallCount => _walls.Count;

    public static TileColorTable Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        TableDto dto;
        try
        {
            using var stream = File.OpenRead(path);
            dto = JsonSerializer.Deserialize<TableDto>(stream, JsonOptions)
                ?? throw new InvalidDataException($"Tile color table '{path}' is empty.");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException($"Tile color table '{path}' is not valid JSON: {exception.Message}", exception);
        }

        if (dto.SchemaVersion != 1)
            throw new InvalidDataException($"Tile color table '{path}': unsupported schemaVersion {dto.SchemaVersion}.");
        if (string.IsNullOrWhiteSpace(dto.PaletteId))
            throw new InvalidDataException($"Tile color table '{path}': paletteId is required.");
        if (string.IsNullOrWhiteSpace(dto.Source))
            throw new InvalidDataException($"Tile color table '{path}': source is required.");
        if (dto.Tiles is null || dto.Walls is null)
            throw new InvalidDataException($"Tile color table '{path}': tiles and walls arrays are required.");

        var tiles = BuildColorMap(dto.Tiles, $"tile in '{path}'", out Dictionary<int, string> tileNames);
        var walls = BuildColorMap(dto.Walls, $"wall in '{path}'", out Dictionary<int, string> wallNames);

        var liquids = new Dictionary<LiquidKind, uint>();
        foreach (LiquidDto? liquid in dto.Liquids ?? [])
        {
            if (!Enum.TryParse(liquid.Kind, ignoreCase: true, out LiquidKind kind) || kind == LiquidKind.None)
                throw new InvalidDataException($"Tile color table '{path}': unknown liquid kind '{liquid.Kind}'.");
            uint color = Argb.Parse(liquid.Argb, $"liquid {liquid.Kind} in '{path}'");
            if (!liquids.TryAdd(kind, color))
                throw new InvalidDataException($"Tile color table '{path}': duplicate liquid kind '{liquid.Kind}'.");
        }

        if (dto.Sky is null || dto.Sky.Count < 2)
            throw new InvalidDataException($"Tile color table '{path}': sky needs at least two control points.");
        var stops = new List<SkyStop>(dto.Sky.Count);
        foreach (SkyDto stop in dto.Sky)
        {
            if (double.IsNaN(stop.Depth) || stop.Depth < 0.0 || stop.Depth > 1.0)
                throw new InvalidDataException($"Tile color table '{path}': sky depth {stop.Depth} is outside [0,1].");
            if (stops.Count > 0 && stop.Depth <= stops[^1].Depth)
                throw new InvalidDataException($"Tile color table '{path}': sky depths must be strictly increasing.");
            stops.Add(new SkyStop(stop.Depth, Argb.Parse(stop.Argb, $"sky stop at depth {stop.Depth} in '{path}'")));
        }
        if (stops[0].Depth != 0.0 || stops[^1].Depth != 1.0)
            throw new InvalidDataException($"Tile color table '{path}': sky stops must run from depth 0 to depth 1.");

        if (dto.Markers?.Chest is null || dto.Markers.Pot is null || dto.Markers.Ore is null)
            throw new InvalidDataException($"Tile color table '{path}': markers.chest, markers.pot and markers.ore are required.");

        if (dto.Legend is null || dto.Fallback is null)
            throw new InvalidDataException($"Tile color table '{path}': legend and fallback sections are required.");

        FilledMarkerStyle chestMarker = ParseFilledMarker(dto.Markers.Chest, MarkerShape.Square, path, "markers.chest");
        FilledMarkerStyle potMarker = ParseFilledMarker(dto.Markers.Pot, MarkerShape.Diamond, path, "markers.pot");
        OreMarkerStyle oreMarker = new(
            Argb.Parse(dto.Markers.Ore.OutlineArgb, $"markers.ore.outlineArgb in '{path}'"),
            CheckNonNegative(dto.Markers.Ore.OutlinePixels, $"markers.ore.outlinePixels in '{path}'"),
            ParseRadius(dto.Markers.Ore.RadiusByScale, path, "markers.ore.radiusByScale"));

        LegendStyle legend = ParseLegend(dto.Legend, path);
        var fallback = new PaletteFallback(
            Argb.Parse(dto.Fallback.TileArgb, $"fallback.tileArgb in '{path}'"),
            Argb.Parse(dto.Fallback.WallArgb, $"fallback.wallArgb in '{path}'"),
            Argb.Parse(dto.Fallback.LiquidArgb, $"fallback.liquidArgb in '{path}'"),
            Argb.Parse(dto.Fallback.SkyArgb, $"fallback.skyArgb in '{path}'"));

        return new TileColorTable(
            dto.SchemaVersion,
            dto.PaletteId,
            dto.Approximate,
            dto.Source,
            (dto.GameVersions ?? []).ToArray(),
            (dto.WorldFileVersions ?? []).ToArray(),
            tileNames,
            tiles,
            wallNames,
            walls,
            liquids,
            new SkyColorTable(stops.ToArray()),
            chestMarker,
            potMarker,
            oreMarker,
            legend,
            fallback);
    }

    public uint GetTileColor(int tileId) => _tiles.TryGetValue(tileId, out uint color) ? color : Fallback.TileArgb;

    public uint GetWallColor(int wallId) => _walls.TryGetValue(wallId, out uint color) ? color : Fallback.WallArgb;

    public uint GetLiquidColor(LiquidKind kind) =>
        _liquids.TryGetValue(kind, out uint color) ? color : Fallback.LiquidArgb;

    public uint GetSkyColor(int tileY, int tilesHigh)
    {
        try
        {
            return Sky.Sample(tileY, tilesHigh);
        }
        catch (ArgumentOutOfRangeException)
        {
            return Fallback.SkyArgb;
        }
    }

    private static Dictionary<int, uint> BuildColorMap(
        List<ColorEntryDto> list,
        string what,
        out Dictionary<int, string> names)
    {
        if (list.Count == 0)
            throw new InvalidDataException($"Tile color table has no {what} entries.");

        var colors = new Dictionary<int, uint>(list.Count);
        names = new Dictionary<int, string>(list.Count);
        foreach (ColorEntryDto entry in list)
        {
            if (entry.Id < 0 || entry.Id > ushort.MaxValue)
                throw new InvalidDataException($"Invalid {what}: id {entry.Id} is outside 0..65535.");
            if (!colors.TryAdd(entry.Id, Argb.Parse(entry.Argb, $"{what} {entry.Id}")))
                throw new InvalidDataException($"Duplicate {what}: id {entry.Id}.");
            if (!string.IsNullOrWhiteSpace(entry.Name))
                names[entry.Id] = entry.Name;
        }

        return colors;
    }

    private static FilledMarkerStyle ParseFilledMarker(FilledStyleDto dto, MarkerShape shape, string path, string field)
    {
        return new FilledMarkerStyle(
            shape,
            Argb.Parse(dto.Argb, $"{field}.argb in '{path}'"),
            Argb.Parse(dto.OutlineArgb, $"{field}.outlineArgb in '{path}'"),
            CheckNonNegative(dto.OutlinePixels, $"{field}.outlinePixels in '{path}'"),
            ParseRadius(dto.RadiusByScale, path, $"{field}.radiusByScale"));
    }

    private static MarkerRadiusPair ParseRadius(Dictionary<string, int>? values, string path, string field)
    {
        if (values is null || !values.TryGetValue("1", out int scale1) || !values.TryGetValue("2", out int scale2))
            throw new InvalidDataException($"'{path}': {field} must define scales \"1\" and \"2\".");
        if (values.Count != 2)
            throw new InvalidDataException($"'{path}': {field} may only define scales \"1\" and \"2\".");
        if (scale1 < 0 || scale2 < 0 || scale1 > 128 || scale2 > 128)
            throw new InvalidDataException($"'{path}': {field} radii must be in 0..128.");
        return new MarkerRadiusPair(scale1, scale2);
    }

    private static LegendStyle ParseLegend(LegendDto dto, string path)
    {
        if (string.IsNullOrWhiteSpace(dto.FontFamily))
            throw new InvalidDataException($"Tile color table '{path}': legend.fontFamily is required.");

        int fontSize = CheckRange(dto.FontSizePx, 4, 128, $"legend.fontSizePx in '{path}'");
        int swatchRadius = CheckRange(dto.SwatchRadiusPx, 0, 128, $"legend.swatchRadiusPx in '{path}'");
        string? note = string.IsNullOrWhiteSpace(dto.NoteText) ? null : dto.NoteText.Trim();

        return new LegendStyle(
            Argb.Parse(dto.BackgroundArgb, $"legend.backgroundArgb in '{path}'"),
            Argb.Parse(dto.TextArgb, $"legend.textArgb in '{path}'"),
            Argb.Parse(dto.MutedTextArgb, $"legend.mutedTextArgb in '{path}'"),
            dto.FontFamily,
            fontSize,
            CheckNonNegative(dto.PaddingPx, $"legend.paddingPx in '{path}'"),
            CheckNonNegative(dto.SwatchGapPx, $"legend.swatchGapPx in '{path}'"),
            CheckNonNegative(dto.EntryGapPx, $"legend.entryGapPx in '{path}'"),
            CheckNonNegative(dto.RowGapPx, $"legend.rowGapPx in '{path}'"),
            swatchRadius,
            note);
    }

    private static int CheckNonNegative(int value, string field)
    {
        if (value < 0) throw new InvalidDataException($"{field} must not be negative.");
        return value;
    }

    private static int CheckRange(int value, int min, int max, string field)
    {
        if (value < min || value > max)
            throw new InvalidDataException($"{field} must be in {min}..{max}.");
        return value;
    }

    private sealed class TableDto
    {
        public int SchemaVersion { get; set; }
        public string? PaletteId { get; set; }
        public bool Approximate { get; set; }
        public string? Source { get; set; }
        public List<string>? GameVersions { get; set; }
        public List<int>? WorldFileVersions { get; set; }
        public List<ColorEntryDto>? Tiles { get; set; }
        public List<ColorEntryDto>? Walls { get; set; }
        public List<LiquidDto>? Liquids { get; set; }
        public List<SkyDto>? Sky { get; set; }
        public MarkersDto? Markers { get; set; }
        public LegendDto? Legend { get; set; }
        public FallbackDto? Fallback { get; set; }
    }

    private sealed class ColorEntryDto
    {
        public int Id { get; set; }
        public string? Name { get; set; }
        public string? Argb { get; set; }
    }

    private sealed class LiquidDto
    {
        public string? Kind { get; set; }
        public string? Argb { get; set; }
    }

    private sealed class SkyDto
    {
        public double Depth { get; set; }
        public string? Argb { get; set; }
    }

    private sealed class MarkersDto
    {
        public FilledStyleDto? Chest { get; set; }
        public FilledStyleDto? Pot { get; set; }
        public OreStyleDto? Ore { get; set; }
    }

    private sealed class FilledStyleDto
    {
        public string? Argb { get; set; }
        public string? OutlineArgb { get; set; }
        public int OutlinePixels { get; set; }
        public Dictionary<string, int>? RadiusByScale { get; set; }
    }

    private sealed class OreStyleDto
    {
        public string? OutlineArgb { get; set; }
        public int OutlinePixels { get; set; }
        public Dictionary<string, int>? RadiusByScale { get; set; }
    }

    private sealed class LegendDto
    {
        public string? BackgroundArgb { get; set; }
        public string? TextArgb { get; set; }
        public string? MutedTextArgb { get; set; }
        public string? FontFamily { get; set; }
        public int FontSizePx { get; set; }
        public int PaddingPx { get; set; }
        public int SwatchGapPx { get; set; }
        public int EntryGapPx { get; set; }
        public int RowGapPx { get; set; }
        public int SwatchRadiusPx { get; set; }
        public string? NoteText { get; set; }
    }

    private sealed class FallbackDto
    {
        public string? TileArgb { get; set; }
        public string? WallArgb { get; set; }
        public string? LiquidArgb { get; set; }
        public string? SkyArgb { get; set; }
    }
}
