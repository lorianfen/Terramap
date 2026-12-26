namespace Terramap.Cli;

/// <summary>The single source of truth for CLI process exit codes.</summary>
internal static class ExitCodes
{
    public const int Success = 0;
    public const int Unexpected = 1;
    public const int Usage = 2;
    public const int WorldFormat = 3;
    public const int IoOrData = 4;
    public const int SeedRequiresServer = 5;

    public static void PrintTable(TextWriter? writer = null)
    {
        TextWriter output = writer ?? Console.Out;
        output.WriteLine("Exit codes:");
        output.WriteLine($"  {Success}  success");
        output.WriteLine($"  {Unexpected}  unexpected internal error or failed verification assertion");
        output.WriteLine($"  {Usage}  command or argument error");
        output.WriteLine($"  {WorldFormat}  world file format error (including unsupported versions)");
        output.WriteLine($"  {IoOrData}  file I/O or data-table error");
        output.WriteLine($"  {SeedRequiresServer}  seed: generate a .wld with the Terraria server first");
    }
}

