using System.Diagnostics;
using System.IO;

namespace Terramap.Gui.Services;

internal sealed record ExportCliResult(
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool Canceled);

/// <summary>
/// The static export page deliberately reuses the same terrascope export
/// command as the CLI. That keeps image/report output identical and avoids
/// duplicating the locator and report checks in the desktop shell.
/// </summary>
internal static class ExportCliRunner
{
    public static string? FindExecutable()
    {
        string[] candidatePaths = CandidateCliPaths().ToArray();
        return candidatePaths.FirstOrDefault(File.Exists);
    }

    public static string? FindColorTable()
    {
        foreach (string candidate in CandidateColorTablePaths())
        {
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public static async Task<ExportCliResult> RunAsync(
        string executable,
        string worldPath,
        string outputPath,
        int pixelsPerTile,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("export");
        startInfo.ArgumentList.Add(worldPath);
        startInfo.ArgumentList.Add("--output");
        startInfo.ArgumentList.Add(outputPath);
        startInfo.ArgumentList.Add("--pixels-per-tile");
        startInfo.ArgumentList.Add(pixelsPerTile.ToString(System.Globalization.CultureInfo.InvariantCulture));

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 terrascope export 子进程。");
        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch
            {
                // The process may have exited between HasExited and Kill.
            }
        });

        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // The registration kills the process; the readers below finish after it exits.
        }

        string standardOutput = await stdout.ConfigureAwait(false);
        string standardError = await stderr.ConfigureAwait(false);
        if (cancellationToken.IsCancellationRequested && !process.HasExited)
        {
            try
            {
                process.WaitForExit(2_000);
            }
            catch
            {
                // Best effort only; cancellation is already reported below.
            }
        }

        return new ExportCliResult(
            process.HasExited ? process.ExitCode : -1,
            standardOutput,
            standardError,
            cancellationToken.IsCancellationRequested);
    }

    private static IEnumerable<string> CandidateCliPaths()
    {
        foreach (DirectoryInfo directory in AncestorDirectories())
        {
            yield return Path.Combine(directory.FullName, "terrascope.exe");
            yield return Path.Combine(directory.FullName, "artifacts", "stage4", "terrascope.exe");
            yield return Path.Combine(directory.FullName, "src", "Terramap.Cli", "bin", "Release", "net8.0", "terrascope.exe");
        }
    }

    private static IEnumerable<string> CandidateColorTablePaths()
    {
        foreach (DirectoryInfo directory in AncestorDirectories())
        {
            yield return Path.Combine(directory.FullName, "data", "tile-color-table.json");
        }
    }

    private static IEnumerable<DirectoryInfo> AncestorDirectories()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            yield return directory;
    }
}
