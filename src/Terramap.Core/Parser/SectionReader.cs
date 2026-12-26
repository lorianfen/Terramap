using System.Text;

namespace Terramap.Core.Parser;

/// <summary>
/// A BinaryReader confined to one section span. Stream.Position is relative to
/// the span while AbsolutePosition is always the byte offset in the .wld file.
/// </summary>
internal sealed class SectionReader : IDisposable
{
    private readonly MemoryStream _stream;
    private readonly uint _version;

    public SectionReader(byte[] fileBytes, SectionSpan span, uint version)
    {
        Span = span;
        _version = version;
        _stream = new MemoryStream(fileBytes, span.Start, span.Length, writable: false);
        Reader = new BinaryReader(_stream, Encoding.UTF8, leaveOpen: true);
    }

    public SectionSpan Span { get; }
    public uint Version => _version;
    public BinaryReader Reader { get; }
    public long Position => _stream.Position;
    public int Remaining => checked(Span.Length - (int)_stream.Position);
    public long AbsolutePosition => Span.Start + _stream.Position;

    public byte[] ReadBytes(int count, string what)
    {
        if (count < 0 || count > Remaining)
        {
            throw new WorldFormatException(
                AbsolutePosition,
                _version,
                Span.Kind.ToString(),
                $"truncated while reading {what}",
                $"need {count} byte(s), {Remaining} remain in the section");
        }

        var bytes = Reader.ReadBytes(count);
        if (bytes.Length != count)
            throw new WorldFormatException(AbsolutePosition, _version, Span.Kind.ToString(), $"truncated while reading {what}");
        return bytes;
    }

    public void RequireAtEnd(string what)
    {
        if (Remaining == 0) return;

        throw new WorldFormatException(
            AbsolutePosition,
            _version,
            Span.Kind.ToString(),
            $"unexpected bytes after {what}",
            $"{Remaining} byte(s) remain before section end");
    }

    public void Dispose()
    {
        Reader.Dispose();
        _stream.Dispose();
    }
}
