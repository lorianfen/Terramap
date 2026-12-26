using System.Text.Json;
using SkiaSharp;

namespace Terramap.Cli;

internal static class AtomicFile
{
    public static void WriteJson<T>(string path, T value, JsonSerializerOptions options) =>
        Write(path, stream => JsonSerializer.Serialize(stream, value, options), 64 * 1024);

    public static void WritePng(SKImage image, string path) =>
        Write(path, stream =>
        {
            using SKData data = image.Encode(SKEncodedImageFormat.Png, 100)
                ?? throw new InvalidOperationException("SkiaSharp did not produce PNG data for the viewport frame.");
            data.SaveTo(stream);
        }, 1024 * 1024);

    private static void Write(string path, Action<FileStream> write, int bufferSize)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        string temporaryPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var stream = new FileStream(
                       temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize))
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }
}
