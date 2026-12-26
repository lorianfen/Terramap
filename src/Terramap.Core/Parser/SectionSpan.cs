namespace Terramap.Core.Parser;

public enum WorldSectionKind
{
    FileHeader,
    HeaderFlags,
    Tiles,
    Chests,
    Signs,
    Npcs,
    TileEntities,
    PressurePlates,
    Rooms,
    Bestiary,
    CreativePowers,
    Footer,
}

/// <summary>
/// A half-open [Start, End) byte range. The on-disk pointer at index i is the
/// boundary after the corresponding section; for example pointer[1] is the
/// first byte of tiles and pointer[2] is the first byte after the tile stream.
/// </summary>
public readonly record struct SectionSpan(WorldSectionKind Kind, int Start, int Length)
{
    public int End => checked(Start + Length);
    public override string ToString() => $"{Kind}[{Start}..{End})";
}

public sealed class SectionDirectory
{
    private readonly SectionSpan[] _sections;
    private readonly Dictionary<WorldSectionKind, SectionSpan> _byKind;

    internal SectionDirectory(IEnumerable<SectionSpan> sections, int[] rawPointers, int activePointerCount)
    {
        _sections = sections.ToArray();
        _byKind = _sections.ToDictionary(s => s.Kind);
        RawPointers = Array.AsReadOnly((int[])rawPointers.Clone());
        ActivePointerCount = activePointerCount;
    }

    public IReadOnlyList<SectionSpan> Sections => _sections;

    /// <summary>
    /// All pointer values exactly as stored. Older versions may contain an unused
    /// trailing zero; it is retained here and never used as a file offset.
    /// </summary>
    public IReadOnlyList<int> RawPointers { get; }
    public int ActivePointerCount { get; }

    public SectionSpan this[WorldSectionKind kind] =>
        _byKind.TryGetValue(kind, out var span)
            ? span
            : throw new KeyNotFoundException($"Section {kind} is not present in this version profile.");

    public bool TryGet(WorldSectionKind kind, out SectionSpan span) => _byKind.TryGetValue(kind, out span);
}

