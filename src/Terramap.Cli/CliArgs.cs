using System.Globalization;

namespace Terramap.Cli;

internal static class CliArgs
{
    public static string Value(ReadOnlySpan<string> args, ref int index, string option)
    {
        if (++index >= args.Length)
            throw new ArgumentException($"{option} requires a value");
        return args[index];
    }

    public static int Integer(string text, string option)
    {
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
            throw new ArgumentException($"{option} requires an integer, got '{text}'");
        return value;
    }

    public static (int X, int Y) Coordinates(string text, string errorMessage)
    {
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
            !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
            throw new ArgumentException(errorMessage);
        return (x, y);
    }

    public static string DataPath(string? providedPath, string fileName)
    {
        if (!string.IsNullOrWhiteSpace(providedPath)) return Path.GetFullPath(providedPath);
        string besideExecutable = Path.Combine(AppContext.BaseDirectory, "data", fileName);
        if (File.Exists(besideExecutable)) return besideExecutable;
        string inCurrentDirectory = Path.Combine(Environment.CurrentDirectory, "data", fileName);
        return File.Exists(inCurrentDirectory) ? inCurrentDirectory : besideExecutable;
    }
}
