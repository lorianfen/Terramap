using SkiaSharp;

namespace Terramap.Rendering.Textures;

/// <summary>One source rectangle in a decoded external Terraria texture sheet.</summary>
public readonly record struct TextureSlice(
    DecodedXnbTexture Texture,
    int X,
    int Y,
    int Width,
    int Height);

/// <summary>
/// Lazy, bounded cache of Terraria's installed tile/wall textures. No texture
/// data ships with Terramap: the caller points this at Content/Images from a
/// local game installation. Missing or malformed sheets become per-id color
/// fallbacks and are surfaced through <see cref="FailedTextureCount"/> and
/// <see cref="LastError"/>.
/// </summary>
public sealed class TerrariaTextureSet
{
    public const double TextureMinZoom = 0.5;
    public const int TextureMinPixelsPerTile = 8;
    public const long DefaultMaxCachedBytes = 256L * 1024 * 1024;

    private readonly TileTextureMetadata _metadata;
    private readonly long _maxCachedBytes;
    private readonly object _gate = new();
    private readonly Dictionary<int, LinkedListNode<TextureCacheNode>> _cache = new();
    private readonly LinkedList<TextureCacheNode> _lru = new();
    private readonly HashSet<int> _failedIds = [];
    private readonly Dictionary<string, DecodedXnbTexture> _namedCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _failedNamed = new(StringComparer.OrdinalIgnoreCase);
    private readonly TerramapFramingWorkspace _framingWorkspace = new();
    private long _cachedBytes;
    private int _decodedTextures;
    private int _cacheHits;
    private int _diskLoads;
    private string? _lastError;

    public TerrariaTextureSet(
        string imagesDirectory,
        TileTextureMetadata metadata,
        long maxCachedBytes = DefaultMaxCachedBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagesDirectory);
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        if (maxCachedBytes <= 0) throw new ArgumentOutOfRangeException(nameof(maxCachedBytes));
        ImagesDirectory = Path.GetFullPath(imagesDirectory);
        _maxCachedBytes = maxCachedBytes;
        HasUsableDirectory =
            File.Exists(Path.Combine(ImagesDirectory, "Tiles_0.xnb")) ||
            File.Exists(Path.Combine(ImagesDirectory, "Tiles_0.png"));
    }

    public string ImagesDirectory { get; }
    public TileTextureMetadata Metadata => _metadata;
    internal TerramapFramingWorkspace FramingWorkspace => _framingWorkspace;
    public bool HasUsableDirectory { get; }
    public int LoadedCacheCount { get { lock (_gate) return _cache.Count; } }
    public int DecodedTextureCount { get { lock (_gate) return _decodedTextures; } }
    public int FailedTextureCount { get { lock (_gate) return _failedIds.Count; } }
    public long CachedBytes { get { lock (_gate) return _cachedBytes; } }
    public int CacheHits { get { lock (_gate) return _cacheHits; } }
    public int DiskLoads { get { lock (_gate) return _diskLoads; } }
    public string? LastError { get { lock (_gate) return _lastError; } }

    public bool IsTextureMode(double zoom) =>
        HasUsableDirectory && zoom * ContinuousViewportRenderer.BaseTilePixels >= TextureMinPixelsPerTile - 1e-9;

    /// <summary>Slice an exact atlas rectangle after the caller applied the
    /// terramap.cc framing rules (frame option, auto-connect, wall seam, etc).</summary>
    public bool TryGetTileSliceAt(int tileId, int u, int v, int width, int height, out TextureSlice slice)
    {
        slice = default;
        DecodedXnbTexture? texture = GetOrLoad(tileId, wall: false);
        if (texture is null) return false;
        if (u < 0 || v < 0 || width <= 0 || height <= 0 ||
            u + width > texture.Width || v + height > texture.Height)
        {
            RecordFailure(Key(tileId, false),
                $"Tiles_{tileId}: frame ({u},{v},{width},{height}) is outside {texture.Width}x{texture.Height}");
            return false;
        }
        slice = new TextureSlice(texture, u, v, width, height);
        return true;
    }

    public bool TryGetWallSliceAt(int wallId, int u, int v, int width, int height, out TextureSlice slice)
    {
        slice = default;
        DecodedXnbTexture? texture = GetOrLoad(wallId, wall: true);
        if (texture is null) return false;
        if (u < 0 || v < 0 || width <= 0 || height <= 0 ||
            u + width > texture.Width || v + height > texture.Height)
        {
            RecordFailure(Key(wallId, true),
                $"Wall_{wallId}: frame ({u},{v},{width},{height}) is outside {texture.Width}x{texture.Height}");
            return false;
        }
        slice = new TextureSlice(texture, u, v, width, height);
        return true;
    }

    public bool TryGetNamedSlice(string baseName, int u, int v, int width, int height, out TextureSlice slice)
    {
        slice = default;
        if (!TryGetNamedTexture(baseName, out DecodedXnbTexture? texture)) return false;
        if (u < 0 || v < 0 || width <= 0 || height <= 0 ||
            u + width > texture!.Width || v + height > texture.Height) return false;
        slice = new TextureSlice(texture, u, v, width, height);
        return true;
    }

    /// <summary>Loads a named texture (Item_*, Liquid_*, Tree_*) through the same bounded cache.</summary>
    public bool TryGetNamedTexture(string baseName, out DecodedXnbTexture? texture)
    {
        lock (_gate)
        {
            if (_namedCache.TryGetValue(baseName, out texture)) return true;
            if (_failedNamed.Contains(baseName))
            {
                texture = null;
                return false;
            }
        }
        if (texture is null)
        {
            lock (_gate)
            {
                if (_failedNamed.Contains(baseName)) return false;
                if (_namedCache.TryGetValue(baseName, out texture)) { }
            }
            if (texture is null)
            {
                string png = Path.Combine(ImagesDirectory, baseName + ".png");
                string xnb = Path.Combine(ImagesDirectory, baseName + ".xnb");
                string? path = File.Exists(png) ? png : File.Exists(xnb) ? xnb : null;
                if (path is null)
                {
                    lock (_gate) _failedNamed.Add(baseName);
                    return false;
                }
                try
                {
                    using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                    texture = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                        ? DecodePng(stream)
                        : XnbTextureReader.Read(Path.GetFileName(path), stream);
                    lock (_gate)
                    {
                        _namedCache[baseName] = texture;
                        _decodedTextures++;
                        _diskLoads++;
                    }
                }
                catch (Exception exception) when (exception is not OutOfMemoryException)
                {
                    lock (_gate)
                    {
                        _failedNamed.Add(baseName);
                        _lastError = $"{Path.GetFileName(path)}: {exception.Message}";
                    }
                    return false;
                }
            }
        }
        return true;
    }

    private DecodedXnbTexture? GetOrLoad(int id, bool wall)
    {
        int key = Key(id, wall);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out LinkedListNode<TextureCacheNode>? cached))
            {
                _cacheHits++;
                _lru.Remove(cached);
                _lru.AddFirst(cached);
                return cached.Value.Texture;
            }
            if (_failedIds.Contains(key)) return null;
        }

        string baseName = wall ? $"Wall_{id}" : $"Tiles_{id}";
        string png = Path.Combine(ImagesDirectory, baseName + ".png");
        string xnb = Path.Combine(ImagesDirectory, baseName + ".xnb");
        string? path = File.Exists(png) ? png : File.Exists(xnb) ? xnb : null;
        if (path is null)
        {
            RecordFailure(key, $"缺少 {baseName}.xnb");
            return null;
        }

        DecodedXnbTexture? texture;
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            texture = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                ? DecodePng(stream)
                : XnbTextureReader.Read(Path.GetFileName(path), stream);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            RecordFailure(key, $"{Path.GetFileName(path)}: {exception.Message}");
            return null;
        }

        lock (_gate)
        {
            _decodedTextures++;
            _diskLoads++;
            var node = new LinkedListNode<TextureCacheNode>(new TextureCacheNode(texture));
            _cache[key] = node;
            _lru.AddFirst(node);
            _cachedBytes += texture.Rgba.LongLength;
            while (_cachedBytes > _maxCachedBytes && _lru.Last is { } oldest)
            {
                _lru.RemoveLast();
                long size = oldest.Value.Texture.Rgba.LongLength;
                _cachedBytes -= size;
                foreach (KeyValuePair<int, LinkedListNode<TextureCacheNode>> pair in _cache)
                {
                    if (!ReferenceEquals(pair.Value, oldest)) continue;
                    _cache.Remove(pair.Key);
                    break;
                }
            }
        }
        return texture;
    }

    private void RecordFailure(int key, string message)
    {
        lock (_gate)
        {
            _failedIds.Add(key);
            _lastError = message;
        }
    }

    private static int Key(int id, bool wall) => wall ? 0x40000000 | id : id;

    private static DecodedXnbTexture DecodePng(Stream stream)
    {
        using SKBitmap decoded = SKBitmap.Decode(stream) ?? throw new InvalidDataException("invalid PNG");
        if (decoded.Width <= 0 || decoded.Height <= 0 || (long)decoded.Width * decoded.Height > 32L * 1024 * 1024)
            throw new InvalidDataException("invalid PNG dimensions");
        var rgba = new byte[checked(decoded.Width * decoded.Height * 4)];
        int offset = 0;
        for (int y = 0; y < decoded.Height; y++)
        {
            for (int x = 0; x < decoded.Width; x++)
            {
                SKColor color = decoded.GetPixel(x, y);
                int alpha = color.Alpha;
                // DecodedXnbTexture uses XNA's premultiplied RGBA convention.
                rgba[offset++] = (byte)((color.Red * alpha + 127) / 255);
                rgba[offset++] = (byte)((color.Green * alpha + 127) / 255);
                rgba[offset++] = (byte)((color.Blue * alpha + 127) / 255);
                rgba[offset++] = (byte)alpha;
            }
        }
        XnbTextureReader.ApplyTransparency(rgba);
        return new DecodedXnbTexture(decoded.Width, decoded.Height, rgba);
    }

    private sealed record TextureCacheNode(DecodedXnbTexture Texture);
}
