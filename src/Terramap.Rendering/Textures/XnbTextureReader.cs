using System.Runtime.CompilerServices;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;

namespace Terramap.Rendering.Textures;

/// <summary>
/// A decoded RGBA texture read directly from Terraria's installed XNB files.
/// Pixel bytes are in R,G,B,A order and retain the XNA premultiplied alpha
/// convention. The decoded texture is only a runtime cache entry; it is never
/// copied into the repository or into a published artifact.
/// </summary>
public sealed class DecodedXnbTexture
{
    public DecodedXnbTexture(int width, int height, byte[] rgba)
    {
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }
}

/// <summary>
/// Reads a Terraria Texture2D XNB through MonoGame's own ContentReader/XNB
/// decompression. The small UnsafeAccessor bridge follows TEdit.TexturePacks.
/// The reader is headless and does not create a GPU device.
/// </summary>
public static class XnbTextureReader
{
    private const long MaxPixels = 32L * 1024 * 1024;
    private static readonly object LzxInitialization = new();
    private static volatile bool _lzxReady;

    public static DecodedXnbTexture Read(string name, Stream input)
    {
        using var manager = new ContentManager(new GameServiceContainer());
        using var header = new BinaryReader(input, System.Text.Encoding.UTF8, leaveOpen: true);
        using ContentReader reader = Open(manager, name, input, header);
        if (reader.Read7BitEncodedInt() != 1 ||
            !reader.ReadString().StartsWith("Microsoft.Xna.Framework.Content.Texture2DReader,", StringComparison.Ordinal))
            throw new InvalidDataException($"Not a Texture2D: {name}");

        reader.ReadInt32();
        if (reader.Read7BitEncodedInt() != 0 || reader.Read7BitEncodedInt() != 1 ||
            reader.ReadInt32() != (int)SurfaceFormat.Color)
            throw new InvalidDataException($"Unsupported texture format: {name}");

        int width = reader.ReadInt32();
        int height = reader.ReadInt32();
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels ||
            reader.ReadInt32() < 1 || reader.ReadInt32() != width * height * 4)
            throw new InvalidDataException($"Invalid dimensions: {name} ({width}x{height})");

        var pixels = new byte[checked(width * height * 4)];
        reader.BaseStream.ReadExactly(pixels);
        ApplyTransparency(pixels);
        return new DecodedXnbTexture(width, height, pixels);
    }

    private static ContentReader Open(
        ContentManager manager,
        string name,
        Stream input,
        BinaryReader header)
    {
        if (_lzxReady) return ReadXnb(manager, name, input, header, null);
        lock (LzxInitialization)
        {
            long start = input.Position;
            input.Position = start + 5;
            bool lzx = (header.ReadByte() & 0x80) != 0;
            input.Position = start;
            ContentReader reader = ReadXnb(manager, name, input, header, null);
            if (lzx) _lzxReady = true;
            return reader;
        }
    }

    internal static void ApplyTransparency(Span<byte> pixels)
    {
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            bool magenta = pixels[i] == 255 && pixels[i + 1] == 0 && pixels[i + 2] == 255 &&
                           pixels[i + 3] == 255;
            bool key = pixels[i] == 247 && pixels[i + 1] == 119 && pixels[i + 2] == 249 &&
                       pixels[i + 3] == 255;
            if (!magenta && !key) continue;
            pixels[i] = 0;
            pixels[i + 1] = 0;
            pixels[i + 2] = 0;
            pixels[i + 3] = 0;
        }
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "GetContentReaderFromXnb")]
    private static extern ContentReader ReadXnb(
        ContentManager manager,
        string name,
        Stream input,
        BinaryReader reader,
        Action<IDisposable>? register);
}
