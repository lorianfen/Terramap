using SkiaSharp;

namespace Terramap.Rendering;

public static class WorldMapExporter
{
    public static void Save(WorldMapRenderResult map, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        string fullPath = Path.GetFullPath(outputPath);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        string temporaryPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1024 * 1024))
            {
                // Encode writes the compressed stream directly from the existing
                // bitmap instead of materializing another full-size image or a
                // large in-memory SKData copy.
                if (!map.Bitmap.Encode(stream, SKEncodedImageFormat.Png, 100))
                    throw new InvalidOperationException("SkiaSharp did not produce encoded image data.");
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}
