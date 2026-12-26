using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Terramap.Core.Model;
using Terramap.Core.Parser;
using Terramap.Core.Saves;

namespace Terramap.Cli;

internal static class Program
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            if (args.Length == 0)
            {
                PrintUsage();
                return ExitCodes.Usage;
            }

            if (args[0] is "-h" or "--help")
            {
                PrintUsage();
                return ExitCodes.Success;
            }

            return args[0].ToLowerInvariant() switch
            {
                "parse" => RunParse(args.AsSpan(1)),
                "export" => ExportCommand.Run(args.AsSpan(1)),
                "viewport" => ViewportCommand.Run(args.AsSpan(1)),
                "seed" => SeedCommand.Run(args.AsSpan(1)),
                _ => UnknownCommand(args[0]),
            };
        }
        catch (WorldFormatException exception)
        {
            Console.Error.WriteLine($"World format error: {exception.Message}");
            return ExitCodes.WorldFormat;
        }
        catch (FileNotFoundException exception)
        {
            Console.Error.WriteLine($"File not found: {exception.Message}");
            return ExitCodes.IoOrData;
        }
        catch (InvalidDataException exception)
        {
            Console.Error.WriteLine($"Invalid data: {exception.Message}");
            return ExitCodes.IoOrData;
        }
        catch (IOException exception)
        {
            Console.Error.WriteLine($"I/O error: {exception.Message}");
            return ExitCodes.IoOrData;
        }
        catch (UnauthorizedAccessException exception)
        {
            Console.Error.WriteLine($"Access denied: {exception.Message}");
            return ExitCodes.IoOrData;
        }
        catch (Exception exception) when (exception is ArgumentException or FormatException or OverflowException)
        {
            Console.Error.WriteLine($"Invalid argument: {exception.Message}");
            return ExitCodes.Usage;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Error: {exception.Message}");
            return ExitCodes.Unexpected;
        }
    }

    private static int RunParse(ReadOnlySpan<string> args)
    {
        string? path = null;
        bool asJson = false;
        bool dumpChests = false;
        bool help = false;
        string? tileQuery = null;
        int? limit = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    help = true;
                    break;
                case "--json":
                    asJson = true;
                    break;
                case "--chests":
                    dumpChests = true;
                    break;
                case "--tile":
                    if (++i >= args.Length) throw new ArgumentException("--tile requires X,Y");
                    tileQuery = args[i];
                    break;
                case "--limit":
                    if (++i >= args.Length) throw new ArgumentException("--limit requires a positive integer");
                    limit = int.Parse(args[i], NumberStyles.Integer, CultureInfo.InvariantCulture);
                    if (limit <= 0) throw new ArgumentException("--limit must be positive");
                    break;
                default:
                    if (arg.StartsWith('-'))
                        throw new ArgumentException($"Unknown option: {arg}");
                    if (path != null)
                        throw new ArgumentException($"Unexpected positional argument: {arg}");
                    path = arg;
                    break;
            }
        }

        if (help)
        {
            PrintParseHelp();
            return ExitCodes.Success;
        }

        if (path == null)
            throw new ArgumentException("parse requires a .wld path");
        if (dumpChests && tileQuery != null)
            throw new ArgumentException("Use either --chests or --tile, not both in the same invocation");

        WorldDocument document = WorldFileReader.ReadFile(path);
        if (dumpChests)
        {
            IEnumerable<object> chests = document.Chests
                .Take(limit ?? int.MaxValue)
                .Select(chest => new
                {
                    chest.X,
                    chest.Y,
                    chest.Name,
                    chest.MaxItems,
                    Items = chest.Items.Select(item => new { item.Slot, item.ItemId, item.Stack, item.Prefix }).ToArray(),
                });
            Console.WriteLine(JsonSerializer.Serialize(chests, JsonOptions));
            return ExitCodes.Success;
        }

        if (tileQuery != null)
        {
            var (x, y) = CliArgs.Coordinates(tileQuery, "--tile expects integer coordinates in the form X,Y, for example 5000,1500");
            TileCell tile = document.Tiles.GetTile(x, y);
            if (asJson)
            {
                var tileReport = new
                {
                    X = x,
                    Y = y,
                    tile.IsActive,
                    TileId = tile.TileId,
                    WallId = tile.WallId,
                    LiquidAmount = tile.LiquidAmount,
                    LiquidType = tile.Liquid.ToString(),
                    tile.Shape,
                    Flags = tile.Flags.ToString(),
                };
                Console.WriteLine(JsonSerializer.Serialize(tileReport, JsonOptions));
            }
            else
            {
                Console.WriteLine($"Tile ({x},{y})");
                Console.WriteLine($"  IsActive: {tile.IsActive}");
                Console.WriteLine($"  TileId: {tile.TileId}");
                Console.WriteLine($"  WallId: {tile.WallId}");
                Console.WriteLine($"  LiquidAmount: {tile.LiquidAmount}");
                Console.WriteLine($"  LiquidType: {tile.Liquid}");
                Console.WriteLine($"  Shape: {tile.Shape}");
                Console.WriteLine($"  Flags: {tile.Flags}");
            }

            return ExitCodes.Success;
        }

        if (asJson)
        {
            Console.WriteLine(JsonSerializer.Serialize(BuildSummary(document), JsonOptions));
            return ExitCodes.Success;
        }

        PrintSummary(document);
        return ExitCodes.Success;
    }

    private static object BuildSummary(WorldDocument document)
    {
        WorldHeader header = document.Header;
        WorldSourceInfo source = document.Source;

        return new
        {
            // The names through IsCorrupt mirror TEdit WorldHeaderInfo properties.
            Title = header.WorldName,
            Version = header.FileVersion,
            TilesWide = header.TilesWide,
            TilesHigh = header.TilesHigh,
            SpawnX = header.SpawnX,
            SpawnY = header.SpawnY,
            LastSave = source.LastWriteTimeUtc,
            FileSizeBytes = source.FileSizeBytes,
            FilePath = source.FilePath,
            IsFavorite = header.IsFavorite,
            IsCrimson = header.IsCrimson,
            GameMode = header.GameMode,
            IsHardMode = header.IsHardMode,
            Seed = header.Seed,
            IsCorrupt = false,

            // Terramap additions.
            KnownGameVersion = header.KnownGameVersion,
            Difficulty = header.DifficultyName,
            EvilBiome = header.EvilName,
            SizeCategory = SizeCategory(header.TilesWide, header.TilesHigh),
            GameModeText = header.DifficultyName,
            TerrariaVersionText = header.KnownGameVersion ?? $"v{header.FileVersion}",
            SeedFlags = header.SeedFlags.ToString(),
            FileRevision = header.FileRevision,
            WorldId = header.WorldId,
            WorldGuid = header.WorldGuid,
            WorldGeneratorVersion = header.WorldGeneratorVersion,
            RawHeaderBytes = document.RawHeader.Length,
            SectionPointerCount = document.Directory.RawPointers.Count,
            ActiveSectionPointerCount = document.Directory.ActivePointerCount,
            SectionPointers = document.Directory.RawPointers,
            Chests = document.Chests.Count,
            Signs = document.Signs.Count,
            Npcs = document.Npcs.Count,
            Mobs = document.Mobs.Count,
            ShimmeredTownNpcs = document.ShimmeredTownNpcIds.Count,
        };
    }

    private static void PrintSummary(WorldDocument document)
    {
        WorldHeader header = document.Header;
        WorldSourceInfo source = document.Source;

        Console.WriteLine($"Title: {header.WorldName}");
        Console.WriteLine($"Version: {header.FileVersion}");
        if (header.KnownGameVersion != null)
            Console.WriteLine($"KnownGameVersion: {header.KnownGameVersion}");
        Console.WriteLine($"TilesWide: {header.TilesWide}");
        Console.WriteLine($"TilesHigh: {header.TilesHigh}");
        Console.WriteLine($"SpawnX: {header.SpawnX}");
        Console.WriteLine($"SpawnY: {header.SpawnY}");
        if (source.LastWriteTimeUtc is { } lastSave)
            Console.WriteLine($"LastSave: {lastSave.ToString("O", CultureInfo.InvariantCulture)}");
        Console.WriteLine($"FileSizeBytes: {source.FileSizeBytes}");
        if (source.FilePath != null)
            Console.WriteLine($"FilePath: {source.FilePath}");
        Console.WriteLine($"IsFavorite: {header.IsFavorite}");
        Console.WriteLine($"IsCrimson: {header.IsCrimson}");
        Console.WriteLine($"GameMode: {header.GameMode}");
        Console.WriteLine($"IsHardMode: {header.IsHardMode}");
        Console.WriteLine($"Seed: {header.Seed}");
        Console.WriteLine("IsCorrupt: False");
        Console.WriteLine($"Difficulty: {header.DifficultyName}");
        Console.WriteLine($"EvilBiome: {header.EvilName}");
        Console.WriteLine($"SizeCategory: {SizeCategory(header.TilesWide, header.TilesHigh)}");
        Console.WriteLine($"GameModeText: {header.DifficultyName}");
        Console.WriteLine($"TerrariaVersionText: {header.KnownGameVersion ?? $"v{header.FileVersion}"}");
        Console.WriteLine($"SeedFlags: {header.SeedFlags}");
        Console.WriteLine($"WorldId: {header.WorldId}");
        Console.WriteLine($"WorldGuid: {header.WorldGuid}");
        Console.WriteLine($"WorldGeneratorVersion: {header.WorldGeneratorVersion}");
        Console.WriteLine($"FileRevision: {header.FileRevision}");
        Console.WriteLine($"Chests: {document.Chests.Count}");
        Console.WriteLine($"Signs: {document.Signs.Count}");
        Console.WriteLine($"NPCs: {document.Npcs.Count}");
        Console.WriteLine($"Mobs: {document.Mobs.Count}");
        Console.WriteLine($"RawHeaderBytes: {document.RawHeader.Length}");
        Console.WriteLine($"SectionPointerCount: {document.Directory.RawPointers.Count}");
        Console.WriteLine($"ActiveSectionPointerCount: {document.Directory.ActivePointerCount}");
        Console.WriteLine($"SectionPointers: {string.Join(", ", document.Directory.RawPointers)}");
    }

    private static string SizeCategory(int width, int height) => (width, height) switch
    {
        (4200, 1200) => "Small",
        (6400, 1800) => "Medium",
        (8400, 2400) => "Large",
        _ => "Custom",
    };

    private static void PrintUsage()
    {
        Console.WriteLine("Terramap 1.1 - world parser, static map export and viewport");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  terrascope parse <file.wld> [--json]");
        Console.WriteLine("  terrascope parse <file.wld> --chests [--limit N]");
        Console.WriteLine("  terrascope parse <file.wld> --tile X,Y [--json]");
        Console.WriteLine("  terrascope export <file.wld> --output map.png --pixels-per-tile 2");
        Console.WriteLine("  terrascope export <file.wld> --output map.png --pixels-per-tile 1");
        Console.WriteLine("  terrascope viewport <file.wld> --center 5000,1500 --width 1920 --height 1080 --zoom 2 --output frame.png");
        Console.WriteLine("  terrascope seed <seed> --size small");
        Console.WriteLine();
        Console.WriteLine("Supported world file versions: 194 (1.3.5.3) through 329 (1.4.6.2).");
        Console.WriteLine("Units: export --pixels-per-tile is 1-2 px per tile; viewport --zoom is 1-4, tile = 16*zoom px.");
        Console.WriteLine("The old --scale option is intentionally rejected (export uses --pixels-per-tile; viewport uses --zoom).");
        Console.WriteLine("Terrain colors always use TerraMap 1.4.5 full dynamic map-color rules (the only color style).");
        Console.WriteLine();
        ExitCodes.PrintTable();
    }

    private static void PrintParseHelp()
    {
        Console.WriteLine("Usage: terrascope parse <file.wld> [options]");
        Console.WriteLine("  --json          emit the header summary as JSON");
        Console.WriteLine("  --chests        emit parsed chests as JSON (X, Y, Name, MaxItems, Items[])");
        Console.WriteLine("  --limit N       limit the number of chests emitted by --chests");
        Console.WriteLine("  --tile X,Y      query one tile by tile coordinates");
        Console.WriteLine("Tile queries use tile coordinates; --tile X,Y does not use pixel scale.");
        Console.WriteLine();
        ExitCodes.PrintTable();
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Unknown command '{command}'.");
        PrintUsage();
        return ExitCodes.Usage;
    }
}
