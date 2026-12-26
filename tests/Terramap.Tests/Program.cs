using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using SkiaSharp;
using Terramap.Core.Analysis;
using Terramap.Core.Catalogs;
using Terramap.Core.Input;
using Terramap.Core.Items;
using Terramap.Core.Model;
using Terramap.Core.Ores;
using Terramap.Core.Parser;
using Terramap.Core.Saves;
using Terramap.Core.Search;
using Terramap.Rendering;
using Terramap.Rendering.Textures;

namespace Terramap.Tests;

internal static class Program
{
    private const string FixtureDirectoryArgument = "--fixtures";
    private static int _checks;

    private static readonly FixtureCase[] FixtureCases =
    [
        new("v1.3.5.3.wld", 194, "v1.3.5.3", 4200, 1200, "286938816", 0, false, 167, 0, 2, 0,
            2_683_578, 1_315_289, 304_852, 158_897_429, 0x75657d7258eda1adUL),
        new("v1.4.4.4.wld", 273, "1444", 4200, 1200, "1444", 3, false, 168, 0, 2, 0,
            2_722_346, 1_262_902, 281_487, 171_890_512, 0xeabb5676e2662503UL),
        new("v1.4.5.5.wld", 318, "1455", 4200, 1200, "1525319986", 0, false, 184, 0, 2, 0,
            2_645_603, 1_173_710, 268_352, 175_852_271, 0x381710a1b581427fUL),
        new("v1.4.6.2.wld", 329, "1462", 4200, 1200, "1755764419", 0, true, 174, 0, 2, 0,
            2_671_985, 1_129_058, 300_554, 188_075_081, 0xe4da58c7ec278f40UL),
    ];

    public static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);

        try
        {
            string fixtureDirectory = FindFixtureDirectory(args);
            foreach (FixtureCase testCase in FixtureCases)
                RunFixtureCase(Path.Combine(fixtureDirectory, testCase.FileName), testCase);

            RunBufferImmutabilityTest(Path.Combine(fixtureDirectory, "v1.4.6.2.wld"));
            RunFileSourceTest(Path.Combine(fixtureDirectory, "v1.4.4.4.wld"));
            RunCorruptionTests(fixtureDirectory);
            RunOptionalUserWorldTest();
            string dataDirectory = Path.GetFullPath(Path.Combine(fixtureDirectory, "..", "..", "data"));
            RunStage2FixtureTests(fixtureDirectory, dataDirectory);
            RunMinimapBuilderTests(fixtureDirectory, dataDirectory);
            RunOptionalUserWorldStage2Test(dataDirectory);
            RunNearbyBiomeTests(dataDirectory);
            RunDisplayNameTests(dataDirectory);
            RunTileLegendSortingTests(dataDirectory);
            RunWorldLocatorTests();
            RunChestItemIndexTests(dataDirectory);
            RunLegacyCleanupTests();
            RunStage9NameAndInteractionTests(fixtureDirectory, dataDirectory);
            RunTerraMapColorTests(fixtureDirectory, dataDirectory);
            RunTextureRenderingTests(fixtureDirectory, dataDirectory);
            RunTextureLocatorTests();
            RunViewportTests(fixtureDirectory, dataDirectory);
            RunContinuousViewportTests(fixtureDirectory, dataDirectory);

            Console.WriteLine($"PASS: {_checks} checks on fixture, corruption, locator and rendering cases.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"FAIL after {_checks} checks: {exception}");
            return 1;
        }
    }

    private static void RunFixtureCase(string path, FixtureCase expected)
    {
        byte[] bytes = File.ReadAllBytes(path);
        WorldDocument document = WorldFileReader.Read(bytes);
        WorldHeader header = document.Header;

        Check(header.FileVersion == expected.Version, $"{expected.FileName}: file version");
        Check(header.WorldName == expected.Title, $"{expected.FileName}: title");
        Check(header.TilesWide == expected.Width && header.TilesHigh == expected.Height, $"{expected.FileName}: dimensions");
        Check(header.Seed == expected.Seed, $"{expected.FileName}: seed");
        Check(header.GameMode == expected.GameMode, $"{expected.FileName}: game mode");
        Check(header.IsCrimson == expected.IsCrimson, $"{expected.FileName}: evil flag");
        Check(!header.IsHardMode, $"{expected.FileName}: hardmode flag");
        Check(!header.Progress.DownedBoss1 && !header.Progress.DownedBoss2 &&
              !header.Progress.DownedBoss3 && !header.Progress.DownedQueenBee &&
              !header.Progress.DownedMechBoss1 && !header.Progress.DownedMechBoss2 &&
              !header.Progress.DownedMechBoss3 && !header.Progress.DownedMechBossAny &&
              !header.Progress.DownedPlantBoss && !header.Progress.DownedGolem &&
              !header.Progress.DownedSlimeKing && !header.Progress.DownedGoblins &&
              !header.Progress.DownedClown && !header.Progress.DownedFrost &&
              !header.Progress.DownedPirates && !header.Progress.SavedGoblin &&
              !header.Progress.SavedWizard && !header.Progress.SavedMechanic,
            $"{expected.FileName}: early world-progress flags parsed from header");
        Check(header.DifficultyName == GameModeName(expected.GameMode), $"{expected.FileName}: difficulty string");
        Check(header.EvilName == (expected.IsCrimson ? "Crimson" : "Corruption"), $"{expected.FileName}: evil string");

        Check(document.Chests.Count == expected.Chests, $"{expected.FileName}: chest count ({document.Chests.Count} != {expected.Chests})");
        Check(document.Signs.Count == expected.Signs, $"{expected.FileName}: sign count");
        Check(document.Npcs.Count == expected.Npcs, $"{expected.FileName}: town NPC count");
        Check(document.Mobs.Count == expected.Mobs, $"{expected.FileName}: mob count");
        Check(header.HasValidSpawnPoint, $"{expected.FileName}: parsed world spawn point is usable");
        Check(document.Npcs.All(npc => NpcProfessionCatalog.GetProfessionName(npc.SpriteId) is not null),
            $"{expected.FileName}: every town NPC has a Chinese profession name");

        Check(document.Directory.Sections[0].Start == 0, $"{expected.FileName}: directory starts at zero");
        Check(document.Directory.Sections[^1].End == bytes.Length, $"{expected.FileName}: final section ends at EOF");
        for (int i = 1; i < document.Directory.Sections.Count; i++)
        {
            Check(document.Directory.Sections[i].Start == document.Directory.Sections[i - 1].End,
                $"{expected.FileName}: section {i} is contiguous");
        }

        Check(document.RawHeader.Length == document.Directory[WorldSectionKind.FileHeader].End,
            $"{expected.FileName}: raw header length");
        Check(document.RawHeader.Slice(4, 7).SequenceEqual("relogic"u8), $"{expected.FileName}: raw header preserves magic");
        Check(document.RawHeader.Length > 0 && document.RawHeader.Bytes.Length == document.RawHeader.Length,
            $"{expected.FileName}: raw header view");

        Check(document.Chests.All(chest =>
                chest.MaxItems >= 0 &&
                chest.Items.All(item => item.Stack > 0 && item.Slot >= 0 && item.Slot < chest.MaxItems) &&
                chest.Items.Select(item => item.Slot).Distinct().Count() == chest.Items.Count),
            $"{expected.FileName}: chest slots and stacks");
        Check(document.Npcs.All(npc => npc.DisplayName != null), $"{expected.FileName}: NPC display names");

        TileScan scan = ScanAllTiles(document);
        Check(scan.Active == expected.Active, $"{expected.FileName}: active tile count ({scan.Active} != {expected.Active})");
        Check(scan.Walls == expected.Walls, $"{expected.FileName}: wall tile count ({scan.Walls} != {expected.Walls})");
        Check(scan.Liquid == expected.Liquid, $"{expected.FileName}: liquid tile count ({scan.Liquid} != {expected.Liquid})");
        Check(scan.TileIdSum == expected.TileIdSum, $"{expected.FileName}: tile id sum ({scan.TileIdSum} != {expected.TileIdSum})");
        Console.WriteLine(
            $"INFO {expected.FileName}: shape={scan.ShapeSum}, flags={scan.FlagsSum}, liquidAmount={scan.LiquidAmountSum}, " +
            $"liquidType={scan.LiquidTypeSum}, wallId={scan.WallIdSum}");
        Check(scan.Hash == expected.TileHash, $"{expected.FileName}: tile FNV-1a hash ({scan.Hash:x16} != {expected.TileHash:x16})");

        // Any-coordinate query must agree with the chunk page from which it came.
        (int X, int Y)[] samples =
        [
            (0, 0),
            (expected.Width - 1, expected.Height - 1),
            (expected.Width / 2, expected.Height / 2),
            (expected.Width / 3, expected.Height / 3),
        ];
        foreach (var (x, y) in samples)
        {
            TileCell direct = document.Tiles.GetTile(x, y);
            TileCell fromChunk = document.Tiles.GetChunk(x >> 6, y >> 6)[x & 63, y & 63];
            Check(direct == fromChunk, $"{expected.FileName}: tile ({x},{y}) agrees with its chunk");
        }

        ExpectArgumentOutOfRange(() => document.Tiles.GetTile(-1, 0), $"{expected.FileName}: negative tile x");
        ExpectArgumentOutOfRange(() => document.Tiles.GetTile(expected.Width, 0), $"{expected.FileName}: tile x at width");
    }

    private static void RunBufferImmutabilityTest(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        WorldDocument document = WorldFileReader.Read(bytes);
        byte[] copyOfRaw = document.RawHeader.Bytes.ToArray();
        bytes[4] = (byte)'X';
        bytes[100] ^= 0xFF;
        Check(document.RawHeader.Bytes.Span.SequenceEqual(copyOfRaw), "raw header is an immutable copy");
        Check(document.Tiles.GetTile(100, 100) == WorldFileReader.Read(File.ReadAllBytes(path)).Tiles.GetTile(100, 100),
            "tile store is independent of caller byte-array mutation");
    }

    private static void RunFileSourceTest(string path)
    {
        WorldDocument fromFile = WorldFileReader.ReadFile(path);
        var file = new FileInfo(path);
        Check(fromFile.Source.FilePath == file.FullName, "ReadFile stores the full path");
        Check(fromFile.Source.FileSizeBytes == file.Length, "ReadFile stores file size");
        Check(fromFile.Source.LastWriteTimeUtc == file.LastWriteTimeUtc, "ReadFile stores last-write UTC");
    }

    private static void RunCorruptionTests(string fixtureDirectory)
    {
        string path329 = Path.Combine(fixtureDirectory, "v1.4.6.2.wld");
        byte[] valid = File.ReadAllBytes(path329);
        WorldDocument original = WorldFileReader.Read(valid);

        var futureVersion = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(futureVersion.AsSpan(0, 4), 330);
        WorldFormatException future = ExpectFormat(() => WorldFileReader.Read(futureVersion), "future version");
        Check(future is UnsupportedWorldVersionException, "future version uses UnsupportedWorldVersionException");
        Check(future.AbsoluteOffset == 0 && future.FileVersion == 330, "future version reports version offset and value");

        var oldVersion = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(oldVersion.AsSpan(0, 4), 193);
        WorldFormatException old = ExpectFormat(() => WorldFileReader.Read(oldVersion), "version below 194");
        Check(old is UnsupportedWorldVersionException && old.AbsoluteOffset == 0, "old version reports unsupported at offset 0");

        var compressed = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(compressed.AsSpan(0, 4), 0x01AA227E);
        WorldFormatException console = ExpectFormat(() => WorldFileReader.Read(compressed), "console-compressed file");
        Check(console.Section == "FileHeader" && console.Rule.Contains("console", StringComparison.OrdinalIgnoreCase),
            "console compressed magic has a clear error");

        var badMagic = (byte[])valid.Clone();
        badMagic[4] = (byte)'X';
        WorldFormatException magic = ExpectFormat(() => WorldFileReader.Read(badMagic), "bad magic");
        Check(magic.AbsoluteOffset == 4 && magic.Section == "FileHeader", "bad magic reports byte 4");

        var wrongType = (byte[])valid.Clone();
        wrongType[11] = 1;
        WorldFormatException fileType = ExpectFormat(() => WorldFileReader.Read(wrongType), "wrong file type");
        Check(fileType.AbsoluteOffset == 11 && fileType.Rule.Contains("world", StringComparison.OrdinalIgnoreCase),
            "wrong file type reports byte 11");

        var truncatedHeader = valid[..60];
        WorldFormatException truncated = ExpectFormat(() => WorldFileReader.Read(truncatedHeader), "truncated pointer table");
        Check(truncated.AbsoluteOffset == 60 && truncated.Section == "FileHeader",
            $"truncated pointer table reports byte 60, got {truncated.AbsoluteOffset}");

        var tooFewPointers = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt16LittleEndian(tooFewPointers.AsSpan(24, 2), 5);
        WorldFormatException pointerCount = ExpectFormat(() => WorldFileReader.Read(tooFewPointers), "too few active pointers");
        Check(pointerCount.AbsoluteOffset == 24 && pointerCount.Rule.Contains("too small", StringComparison.Ordinal),
            "too few pointers reports section count at byte 24");

        var outOfRange = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(outOfRange.AsSpan(26 + 2 * 4, 4), valid.Length + 100);
        WorldFormatException pointer = ExpectFormat(() => WorldFileReader.Read(outOfRange), "out-of-range pointer");
        Check(pointer.AbsoluteOffset == 26 + 2 * 4 && pointer.Rule.Contains("out of bounds", StringComparison.Ordinal),
            "out-of-range pointer reports the pointer-table element offset");

        var notIncreasing = (byte[])valid.Clone();
        int pointer3 = original.Directory.RawPointers[3];
        BinaryPrimitives.WriteInt32LittleEndian(notIncreasing.AsSpan(26 + 4 * 4, 4), pointer3);
        WorldFormatException order = ExpectFormat(() => WorldFileReader.Read(notIncreasing), "non-increasing pointers");
        Check(order.AbsoluteOffset == 26 + 4 * 4 && order.Rule.Contains("not strictly increasing", StringComparison.Ordinal),
            "non-increasing pointers report the offending pointer");

        byte[] valid194 = File.ReadAllBytes(Path.Combine(fixtureDirectory, "v1.3.5.3.wld"));
        var badTrailingPointer = (byte[])valid194.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(badTrailingPointer.AsSpan(26 + 9 * 4, 4), 12345);
        WorldFormatException trailing = ExpectFormat(() => WorldFileReader.Read(badTrailingPointer), "nonzero unused pointer");
        Check(trailing.AbsoluteOffset == 26 + 9 * 4 && trailing.Rule.Contains("trailing", StringComparison.Ordinal),
            "nonzero unused v194 pointer is rejected");

        int tilesStart = original.Directory.RawPointers[1];
        int tilesEnd = original.Directory.RawPointers[2];
        var shortTiles = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(shortTiles.AsSpan(26 + 2 * 4, 4), tilesEnd - 10);
        WorldFormatException tilesTruncated = ExpectFormat(() => WorldFileReader.Read(shortTiles), "truncated tile section");
        Check(tilesTruncated.Section == "Tiles" && tilesTruncated.AbsoluteOffset == tilesEnd - 10,
            $"truncated tiles report new boundary, got {tilesTruncated.AbsoluteOffset}");

        var trailingTiles = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(trailingTiles.AsSpan(26 + 2 * 4, 4), tilesEnd + 1);
        WorldFormatException tilesLeftover = ExpectFormat(() => WorldFileReader.Read(trailingTiles), "tile section leftover");
        Check(tilesLeftover.Section == "Tiles" && tilesLeftover.Rule.Contains("unexpected bytes", StringComparison.Ordinal) &&
              tilesLeftover.AbsoluteOffset == tilesEnd,
            $"tile leftovers report the original section boundary, got {tilesLeftover.AbsoluteOffset}");

        int chestsEnd = original.Directory.RawPointers[3];
        var shortChests = (byte[])valid.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(shortChests.AsSpan(26 + 3 * 4, 4), chestsEnd - 1);
        WorldFormatException chestsTruncated = ExpectFormat(() => WorldFileReader.Read(shortChests), "truncated chest section");
        Check(chestsTruncated.Section == "Chests", $"chest truncation is reported in Chests, got {chestsTruncated.Section}");

        int footerStart = original.Directory.RawPointers[^1];
        var badFooter = (byte[])valid.Clone();
        badFooter[footerStart] = 0;
        WorldFormatException footer = ExpectFormat(() => WorldFileReader.Read(badFooter), "invalid footer flag");
        Check(footer.Section == "Footer" && footer.AbsoluteOffset == footerStart, "invalid footer reports footer start");
    }

    private static void RunOptionalUserWorldTest()
    {
        string? path = Environment.GetEnvironmentVariable("TERRAMAP_USER_WORLD");
        if (string.IsNullOrWhiteSpace(path))
        {
            Console.WriteLine("INFO: TERRAMAP_USER_WORLD is not set; external world validation was skipped.");
            return;
        }

        if (!File.Exists(path))
            throw new TestFailure($"TERRAMAP_USER_WORLD does not exist: {path}");

        WorldDocument document = WorldFileReader.ReadFile(path);
        Check(document.Header.FileVersion == 329, "external world is version 329");
        Check(document.Header.TilesWide == 8400 && document.Header.TilesHigh == 2400, "external world dimensions");
        Check(document.Header.GameMode == 0 && !document.Header.IsCrimson && !document.Header.IsHardMode,
            "external world difficulty and evil fields");
        Check(document.Header.Progress.DownedBoss1 && document.Header.Progress.DownedSlimeKing &&
              !document.Header.Progress.DownedBoss2 && !document.Header.Progress.DownedGolem &&
              !document.Header.Progress.DownedGoblins && !document.Header.Progress.SavedGoblin &&
              !document.Header.Progress.DownedFrost && !document.Header.Progress.SavedMechanic,
            "external world exposes parsed early progress flags without guessing later ones");
        Check(document.Header.SpawnX == 4196 && document.Header.SpawnY == 407,
            "external world exposes its world spawn point for the 出生点 button");
        Check(WorldHeader.IsValidSpawnCoordinate(4196, 407, 8400, 2400) &&
              !WorldHeader.IsValidSpawnCoordinate(0, 0, 8400, 2400) &&
              !WorldHeader.IsValidSpawnCoordinate(8400, 407, 8400, 2400) &&
              !WorldHeader.IsValidSpawnCoordinate(4196, -1, 8400, 2400),
            "zero, negative and out-of-range spawn coordinates are treated as unavailable");
        Check(document.Chests.Count == 513 && document.Signs.Count == 35 && document.Npcs.Count == 12 && document.Mobs.Count == 0,
            "external world section record counts");
        Check(document.Npcs.All(npc => NpcProfessionCatalog.GetProfessionName(npc.SpriteId) is not null),
            "external world town NPC ids all map to Chinese professions");

        TileScan scan = ScanAllTiles(document);
        Check(scan.Active == 11_044_425, "external world active tile count");
        Check(scan.Walls == 4_372_456, "external world wall count");
        Check(scan.Liquid == 905_670, "external world liquid count");
        Check(scan.TileIdSum == 622_380_542, "external world tile id sum");
        Check(scan.Hash == 0x15038e36887d570eUL, "external world tile FNV-1a hash");
        Console.WriteLine("INFO: external 1.4.6.2 world validation passed.");
    }

    private static TileScan ScanAllTiles(WorldDocument document)
    {
        ulong hash = 14695981039346656037UL;
        long active = 0;
        long walls = 0;
        long liquid = 0;
        long tileIdSum = 0;
        long shapeSum = 0;
        long flagsSum = 0;
        long liquidAmountSum = 0;
        long liquidTypeSum = 0;
        long wallIdSum = 0;
        IChunkSource source = document.Tiles;

        // Hash in the file's column-major tile order (x outer, y inner), matching
        // the independent Python reference decoder. One chunk column is retained
        // at a time; evicted cache nodes remain valid for the duration of the band.
        for (int chunkX = 0; chunkX < source.ChunkCountX; chunkX++)
        {
            var band = new TileChunk[source.ChunkCountY];
            for (int chunkY = 0; chunkY < source.ChunkCountY; chunkY++)
                band[chunkY] = source.GetChunk(chunkX, chunkY);

            int columns = Math.Min(TileChunk.Side, source.Width - chunkX * TileChunk.Side);
            for (int localX = 0; localX < columns; localX++)
            {
                for (int chunkY = 0; chunkY < source.ChunkCountY; chunkY++)
                {
                    TileChunk chunk = band[chunkY];
                    int rows = Math.Min(TileChunk.Side, source.Height - chunkY * TileChunk.Side);
                    for (int localY = 0; localY < rows; localY++)
                    {
                        TileCell cell = chunk[localX, localY];

                        // Match struct.pack("<HHBBBB", ...) used by the independent reference decoder.
                        hash = MixByte(hash, (byte)(cell.TileId & 0xFF));
                        hash = MixByte(hash, (byte)(cell.TileId >> 8));
                        hash = MixByte(hash, (byte)(cell.WallId & 0xFF));
                        hash = MixByte(hash, (byte)(cell.WallId >> 8));
                        hash = MixByte(hash, cell.LiquidAmount);
                        hash = MixByte(hash, (byte)cell.Liquid);
                        hash = MixByte(hash, cell.Shape);
                        hash = MixByte(hash, (byte)cell.Flags);

                        if (cell.IsActive)
                        {
                            active++;
                            tileIdSum += cell.TileId;
                        }

                        if (cell.WallId != 0) walls++;
                        if (cell.Liquid != LiquidKind.None) liquid++;
                        shapeSum += cell.Shape;
                        flagsSum += (byte)cell.Flags;
                        liquidAmountSum += cell.LiquidAmount;
                        liquidTypeSum += (byte)cell.Liquid;
                        wallIdSum += cell.WallId;
                    }
                }
            }
        }

        return new TileScan(hash, active, walls, liquid, tileIdSum, shapeSum, flagsSum, liquidAmountSum, liquidTypeSum, wallIdSum);
    }

    private static ulong MixByte(ulong hash, byte value)
    {
        unchecked
        {
            hash ^= value;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    private static void RunStage2FixtureTests(string fixtureDirectory, string dataDirectory)
    {
        Check(Directory.Exists(dataDirectory), "stage 2 data directory exists");

        ItemCatalog items = ItemCatalog.Load(Path.Combine(dataDirectory, "item-catalog.json"));
        TileColorTable colors = TileColorTable.Load(Path.Combine(dataDirectory, "tile-color-table.json"));
        TerraMapColorProfile profile = TerraMapColorProfile.Load(
            Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
        OreCatalog ores = OreCatalog.Load(Path.Combine(dataDirectory, "ore-catalog.json"));

        Check(items.SchemaVersion == 1 && items.CatalogId == "tedit-items-1.4.6.2", "item catalog identity");
        Check(items.Count == 6170, "item catalog count");
        Check(items.TryGetName(1, out string? itemName) && itemName == "Iron Pickaxe", "item catalog id 1");
        Check(items.TryGetName(12, out string? copperItem) && copperItem == "Copper Ore", "item catalog id 12");
        Check(items.NameOrFallback(999999) == "Item #999999", "item catalog fallback");
        Check(items.WorldFileVersions.Contains(329), "item catalog declares version 329");

        Check(colors.PaletteId == "terramap-1.4.5-dynamic" && profile.StyleId == colors.PaletteId,
            "the sole default style is TerraMap 1.4.5 dynamic");
        Check(colors.Approximate, "tile presentation table is marked approximate");
        Check(colors.TileCount == 754 && colors.WallCount == 367,
            "TerraMap dynamic option presentation still carries 754 tile and 367 wall rows");
        Check(colors.GetTileColor(0) == 0xFF976B4B, "dirt TerraMap option0 presentation color");
        Check(colors.GetWallColor(1) == 0xFF343434, "stone wall TerraMap option0 presentation color");
        Check(colors.GetTileColor(147) == 0xFFD3ECF1 && colors.GetTileColor(148) == 0xFFD3ECF1 &&
              colors.GetTileColor(161) == 0xFF90C3E8 && colors.GetTileColor(162) == 0xFFB8DBF0 &&
              colors.GetTileColor(206) == 0xFF7CAFC9 && colors.GetTileColor(160) == 0xFFFF4C4C,
            "presentation table is TerraMap 1.4.5 option0 (snow/ice/rainbow), not TEdit v3");
        Check(colors.GetLiquidColor(LiquidKind.Water) == 0xFF093DBF &&
              colors.GetLiquidColor(LiquidKind.Lava) == 0xFFFD2003 &&
              colors.GetLiquidColor(LiquidKind.Honey) == 0xFFFEC214 &&
              colors.GetLiquidColor(LiquidKind.Shimmer) == 0xFFA17FFF,
            "TerraMap liquid colors are the sole liquid colors");
        Check(colors.ChestMarker.Radius.ForScale(2) == 2, "chest marker radius read from presentation table");
        Check(colors.PotMarker.Radius.ForScale(2) == 2, "pot marker radius read from presentation table");
        Check(colors.OreMarker.Radius.ForScale(2) == 1, "ore marker radius read from presentation table");
        Check(colors.Sky.Stops.Count == 2 && colors.Sky.Stops[0].Argb == 0xFF000000,
            "legacy flat sky field is an unused neutral placeholder");

        Check(ores.Count == 20, "ore catalog count");
        Check(ores.Ores.Select(ore => ore.TileId).Distinct().Count() == 20, "ore tile ids are distinct");
        Check(ores.TryGet(7, out OreDefinition? copper) && copper is not null && copper.Name == "Copper Ore",
            "ore catalog Copper mapping");
        Check(!ores.TryGet(28, out _), "pot tile 28 is not an ore");
        Check(ores.Ores.All(ore => Argb.Alpha(ore.Color) == 255), "ore marker colors are opaque");

        TileNameCatalog names = TileNameCatalog.Load(Path.Combine(dataDirectory, "tile-names-zh.json"));
        Check(names.SchemaVersion == 1 && names.Locale == "zh-CN", "Chinese tile-name catalog identity");
        Check(names.GetTileName(147) == "雪块" && names.GetTileName(161) == "冰块" &&
              names.GetTileName(60) == "丛林草块" && names.GetTileName(25) == "黑檀石块" &&
              names.GetTileName(23) == "腐化草块", "Chinese names for representative tiles");
        Check(names.GetTileName(999999) == "图格 #999999", "Chinese tile-name fallback for unknown ids");

        byte[] worldBytes = File.ReadAllBytes(Path.Combine(fixtureDirectory, "v1.4.6.2.wld"));
        WorldDocument document = WorldFileReader.Read(worldBytes);
        Check(document.Tiles.DecodedChunkCount == 0, "fresh parse has not decompressed chunks");

        var locator = new ItemLocator(colors, ores, new UnconfirmedOreWorldPolicy());
        ItemLocationResult location = locator.Locate(document);

        long chunkCount = (long)document.Tiles.ChunkCountX * document.Tiles.ChunkCountY;
        Check(chunkCount == 1254, "fixture chunk count");
        Check(document.Tiles.DecodedChunkCount == chunkCount, "single locator pass decodes every chunk once");
        Check(location.ScanStats == new ItemScanStats(15808, 70617, 86425, 1254), "locator scan statistics");
        Check(location.ChestMarkers.Count == 174, "fixture chest marker count");
        Check(location.PotMarkers.Count == 15808, "fixture pot marker count");
        Check(location.OreMarkers.Count == 70617, "fixture ore marker count");
        Check(location.TotalMarkerCount == 86599, "fixture total marker count");
        Check(location.PotSourceId == "tile-id-28", "default Pot source id");
        Check(location.OrePolicyId == "unconfirmed", "default ore policy id");
        Check(location.WorldOreChoice.Status == OreWorldVerdictStatus.Unconfirmed, "v329 world ore choice is Unconfirmed");
        Check(location.WorldOreChoice.OreFamily is null, "Unconfirmed verdict carries no ore family");
        Check(location.WorldOreChoice.ReasonCode == "NoVerifiedConstants", "v329 unconfirmed reason");

        Check(location.OreKinds.Select(kind => kind.Name).SequenceEqual(new[]
        {
            "Copper Ore", "Gold Ore", "Hellstone Ore", "Lead Ore", "Tungsten Ore", "Crimtane Ore",
        }), "actual ore kinds for fixture");
        Check(location.OreKinds.Select(kind => kind.Count).SequenceEqual(new[]
        {
            15040, 5398, 28091, 12842, 8850, 396,
        }), "per-kind ore marker counts");
        Check(location.OreKinds.Sum(kind => kind.Count) == location.OreMarkers.Count, "ore kind counts sum to ore markers");

        Check(IsSortedByYThenX(location.ChestMarkers), "chest markers sorted after scan");
        Check(IsSortedByYThenX(location.PotMarkers), "pot markers sorted after scan");
        Check(IsSortedByYThenX(location.OreMarkers), "ore markers sorted after scan");
        Check(location.PotMarkers.All(marker => marker.Label == "Pot" && marker.Source == "tile:28"), "pot marker labels");
        Check(location.PotMarkers.All(marker => marker.Color == colors.PotMarker.FillArgb), "pot marker palette color");
        Check(location.ChestMarkers.All(marker => marker.Color == colors.ChestMarker.FillArgb), "chest marker palette color");
        Check(location.MarkersInOverlayOrder.Select(marker => marker.Type).Distinct().SequenceEqual(new[]
        {
            ItemMarkerType.Ore, ItemMarkerType.Pot, ItemMarkerType.Chest,
        }), "marker overlay order is Ore, Pot, Chest");

        var chestCoordinateSet = document.Chests.Select(chest => (chest.X, chest.Y)).ToHashSet();
        var chestMarkerSet = location.ChestMarkers.Select(marker => (marker.TileX, marker.TileY)).ToHashSet();
        Check(chestCoordinateSet.SetEquals(chestMarkerSet), "chest marker coordinates equal ChestSection coordinates");

        IReadOnlyList<MarkerCountAssertion> assertions = ItemLocatorVerification.Verify(location, document, ores);
        Check(assertions.Count == 6, "six independent marker count assertions");
        Check(assertions.All(assertion => assertion.Passed), "independent marker count assertions pass");
        Check(assertions.Single(assertion => assertion.Name == "pot_markers_equal_active_tileid28_hits").Expected == 15808,
            "independent Pot predicate count");
        Check(assertions.Single(assertion => assertion.Name == "ore_markers_equal_ore_predicate_hits").Expected == 70617,
            "independent Ore predicate count");
        Check(assertions.Single(assertion => assertion.Name == "locator_decodes_at_most_one_pass_of_chunks").Actual == 1254,
            "locator chunk decode count assertion");

        WorldDocument version194 = WorldFileReader.Read(File.ReadAllBytes(Path.Combine(fixtureDirectory, "v1.3.5.3.wld")));
        OreWorldVerdict oldVerdict = new UnconfirmedOreWorldPolicy().Evaluate(version194.Header);
        Check(oldVerdict.Status == OreWorldVerdictStatus.Unconfirmed && oldVerdict.OreFamily is null,
            "version 194 default verdict is Unconfirmed");
        Check(oldVerdict.ReasonCode == "VersionBelow279", "version 194 reason code");

        var syntheticConfirmed = new OreWorldVerdict(
            OreWorldVerdictStatus.Confirmed, "Copper", "synthetic", "test");
        OreWorldVerdict gated = OreWorldPolicyGate.ApplyVersionGate(syntheticConfirmed, 194);
        Check(gated.Status == OreWorldVerdictStatus.Unconfirmed && gated.OreFamily is null &&
              gated.ReasonCode == "VersionBelow279", "application gate blocks confirmed verdict before version 279");
        OreWorldVerdict allowed = OreWorldPolicyGate.ApplyVersionGate(syntheticConfirmed, 329);
        Check(allowed.Status == OreWorldVerdictStatus.Confirmed && allowed.OreFamily == "Copper",
            "application gate allows confirmed verdict at version 329");

        RunScanOrderTest(worldBytes, document.Tiles.ChunkCountX, document.Tiles.ChunkCountY);
        RunRendererTests(document, location, colors, ores, profile);
    }

    private static void RunScanOrderTest(byte[] worldBytes, int chunkCountX, int chunkCountY)
    {
        WorldDocument document = WorldFileReader.Read(worldBytes);
        long previousKey = -1;
        long hitCount = 0;
        bool strictlyIncreasing = true;

        foreach (TileHit hit in document.Tiles.ScanTiles(_ => true))
        {
            long key = ((((long)(hit.Y >> 6) * chunkCountX + (hit.X >> 6)) << 12)
                        | (uint)(((hit.Y & 63) << 6) | (hit.X & 63)));
            if (key <= previousKey) strictlyIncreasing = false;
            previousKey = key;
            hitCount++;
        }

        Check(hitCount == 4200L * 1200, "ScanTiles visits every tile exactly once");
        Check(strictlyIncreasing, "ScanTiles visits chunks in chunkY -> chunkX -> localY -> localX order");
        Check(document.Tiles.DecodedChunkCount == (long)chunkCountX * chunkCountY,
            "full ScanTiles pass decompresses each chunk once");
    }

    private static void RunRendererTests(
        WorldDocument document,
        ItemLocationResult location,
        TileColorTable colors,
        OreCatalog ores,
        TerraMapColorProfile profile)
    {
        DisplayNameCatalog displayNames = DisplayNameCatalog.Load(
            Path.Combine(AppContext.BaseDirectory, "data", "object-names-zh.json"));
        var resolver = new TerraMapColorResolver(profile, document.Header, document.Tiles);
        var markerCoordinates = location.MarkersInOverlayOrder
            .Select(marker => (marker.TileX, marker.TileY))
            .ToHashSet();

        (int X, int Y, TileCell Cell)? active = FindClearCell(document, markerCoordinates, 3,
            cell => cell.IsActive && cell.Liquid == LiquidKind.None);
        (int X, int Y, TileCell Cell)? wall = FindClearCell(document, markerCoordinates, 3,
            cell => !cell.IsActive && cell.WallId != 0 && cell.Liquid == LiquidKind.None);
        (int X, int Y, TileCell Cell)? sky = FindClearCell(document, markerCoordinates, 3,
            cell => !cell.IsActive && cell.WallId == 0 && cell.Liquid == LiquidKind.None);
        (int X, int Y, TileCell Cell)? liquid = FindClearCell(document, markerCoordinates, 3,
            cell => !cell.IsActive && cell.WallId == 0 && cell.Liquid != LiquidKind.None && cell.LiquidAmount > 0);

        Check(active is not null, "found clear active tile for 2x mapping probe");
        Check(wall is not null, "found clear wall-only cell for 2x mapping probe");
        Check(sky is not null, "found clear sky cell for 2x mapping probe");
        if (liquid is not { } liquidHit)
            throw new TestFailure("found clear liquid cell for 2x mapping probe");

        var terrainProbes = new (string Kind, int X, int Y, TileCell Cell)[]
        {
            ("active", active!.Value.X, active.Value.Y, active.Value.Cell),
            ("wall", wall!.Value.X, wall.Value.Y, wall.Value.Cell),
            ("sky", sky!.Value.X, sky.Value.Y, sky.Value.Cell),
            ("liquid", liquidHit.X, liquidHit.Y, liquidHit.Cell),
        };
        Check(terrainProbes.Any(probe => probe.Kind == "sky"), "cross-pipeline probes include a sky tile");

        using (WorldMapRenderResult rendered = new StaticWorldRenderer().Render(document, 2, profile))
        {
            Check(rendered.Scale == 2, "renderer scale 2");
            Check(rendered.Width == 8400, "2x map width");
            Check(rendered.MapPixelHeight == 2400, "2x map tile-pixel height");
            Check(rendered.Height == rendered.MapPixelHeight,
                "Stage 14 2x export height equals map pixel height (no legend band)");
            Check(rendered.Height == 2400, "Stage 14 2x export is 8400x2400");
            Check(rendered.Width == rendered.MapPixelWidth,
                "M1 export PNG has no right-side tile color sidebar at 2x");
            Check(rendered.Bitmap.GetPixel(0, 0) == ToSkColor(resolver.GetColor(0, 0)),
                "Stage 14 2x export starts at terrain, not a legend band");

            CheckTileBlock2(rendered, active!.Value.X, active.Value.Y,
                resolver.GetColor(active.Value.X, active.Value.Y, active.Value.Cell), "2x active tile");
            CheckTileBlock2(rendered, wall!.Value.X, wall.Value.Y,
                resolver.GetColor(wall.Value.X, wall.Value.Y, wall.Value.Cell), "2x wall-only tile");
            CheckTileBlock2(rendered, sky!.Value.X, sky.Value.Y,
                resolver.GetColor(sky.Value.X, sky.Value.Y, sky.Value.Cell), "2x sky-only tile");
            CheckTileBlock2(rendered, liquidHit.X, liquidHit.Y,
                resolver.GetColor(liquidHit.X, liquidHit.Y, liquidHit.Cell), "2x liquid dynamic color");

            ItemMarker chestMarker = location.ChestMarkers[0];
            int chestCenterX = chestMarker.TileX * 2 + 1;
            int chestCenterY = chestMarker.TileY * 2 + 1;
            Check(rendered.Bitmap.GetPixel(chestCenterX, chestCenterY) ==
                  ToSkColor(resolver.GetColor(chestMarker.TileX, chestMarker.TileY)),
                "Stage 14 2x export omits the chest marker overlay");

            string static2xPng = Path.Combine(Path.GetTempPath(), $"terramap-test-{Guid.NewGuid():N}.png");
            try
            {
                WorldMapExporter.Save(rendered, static2xPng);
                using SKBitmap staticPng = SKBitmap.Decode(static2xPng)
                    ?? throw new TestFailure("could not decode stage 2 static PNG for cross-pipeline check");
                CheckCrossPipelineTerrainColors(document, colors, resolver, staticPng, 0, 2, terrainProbes);
            }
            finally
            {
                if (File.Exists(static2xPng)) File.Delete(static2xPng);
            }
        }

        using (WorldMapRenderResult rendered1 = new StaticWorldRenderer().Render(document, 1, profile))
        {
            Check(rendered1.Width == 4200 && rendered1.MapPixelHeight == 1200, "1x map pixel dimensions");
            Check(rendered1.Height == rendered1.MapPixelHeight, "Stage 14 1x export height equals map pixel height");
            Check(rendered1.Width == rendered1.MapPixelWidth,
                "M1 export PNG has no right-side tile color sidebar at 1x");
            Check(rendered1.Bitmap.GetPixel(0, 0) == ToSkColor(resolver.GetColor(0, 0)),
                "Stage 14 1x export starts at terrain, not a legend band");
            CheckTilePixel1(rendered1, active!.Value.X, active.Value.Y,
                resolver.GetColor(active.Value.X, active.Value.Y, active.Value.Cell), "1x active tile");

            ItemMarker chest = location.ChestMarkers[0];
            Check(rendered1.Bitmap.GetPixel(chest.TileX, chest.TileY) ==
                  ToSkColor(resolver.GetColor(chest.TileX, chest.TileY)),
                "Stage 14 1x export omits the chest marker overlay");

            string pngPath = Path.Combine(Path.GetTempPath(), $"terramap-test-{Guid.NewGuid():N}.png");
            try
            {
                WorldMapExporter.Save(rendered1, pngPath);
                byte[] png = File.ReadAllBytes(pngPath);
                Check(png.Length > 1000 && png[0] == 0x89 && png[1] == 0x50 && png[2] == 0x4E && png[3] == 0x47,
                    "PNG writer emits a real PNG");
                using SKBitmap staticPng = SKBitmap.Decode(pngPath)
                    ?? throw new TestFailure("could not decode stage 2 static 1x PNG for cross-pipeline check");
                CheckCrossPipelineTerrainColors(
                    document, colors, resolver, staticPng, 0, 1, terrainProbes);
            }
            finally
            {
                if (File.Exists(pngPath)) File.Delete(pngPath);
            }
        }
    }

    private static void CheckTileBlock2(WorldMapRenderResult rendered, int tileX, int tileY, uint argb, string label)
    {
        SKColor expected = ToSkColor(argb);
        int x0 = tileX * 2;
        int y0 = tileY * 2;
        for (int dy = 0; dy < 2; dy++)
        {
            for (int dx = 0; dx < 2; dx++)
            {
                Check(rendered.Bitmap.GetPixel(x0 + dx, y0 + dy) == expected,
                    $"{label} at ({tileX},{tileY}) covers 2x2 pixels at ({x0 + dx},{y0 + dy})");
            }
        }
    }

    private static void CheckTilePixel1(WorldMapRenderResult rendered, int tileX, int tileY, uint argb, string label)
    {
        Check(rendered.Bitmap.GetPixel(tileX, tileY) == ToSkColor(argb),
            $"{label} at ({tileX},{tileY}) maps to one pixel at y={tileY}");
    }

    /// <summary>
    /// Stage 4 end-to-end color consistency: a marker-free terrain tile is read
    /// from the lossless static PNG and from a real viewport frame. Sky samples
    /// use the world height normalization; liquid samples compare the final
    /// composited RGBA, not the raw liquid ARGB.
    /// </summary>
    private static void CheckCrossPipelineTerrainColors(
        WorldDocument document,
        TileColorTable colors,
        TerraMapColorResolver resolver,
        SKBitmap staticPng,
        int bandHeight,
        int pixelsPerTile,
        (string Kind, int X, int Y, TileCell Cell)[] probes)
    {
        int zoom = pixelsPerTile;
        const int viewportWidth = 320;
        const int viewportHeight = 180;
        int tilePixels = ViewportRenderer.BaseTilePixels * zoom;

        using var renderer = new ViewportRenderer(colors, document.Tiles, resolver);
        foreach ((string kind, int x, int y, TileCell cell) in probes)
        {
            using SKImage viewportImage = renderer.RenderViewport(x, y, viewportWidth, viewportHeight, zoom);
            ViewportRenderStats stats = renderer.LastStats!;
            using SKBitmap viewportBitmap = SKBitmap.FromImage(viewportImage);

            int viewportX = x * tilePixels - stats.OriginX + tilePixels / 2;
            int viewportY = y * tilePixels - stats.OriginY + tilePixels / 2;
            (int staticX, int staticY) = StaticTerrainSamplePoint(x, y, pixelsPerTile, bandHeight);

            SKColor staticColor = staticPng.GetPixel(staticX, staticY);
            SKColor viewportColor = viewportBitmap.GetPixel(viewportX, viewportY);
            Check(staticColor == viewportColor,
                $"cross-pipeline {kind} RGBA at ({x},{y}) matches static {pixelsPerTile}px/tile and viewport zoom {zoom}");
            Check(staticColor.Alpha == 255,
                $"cross-pipeline {kind} sample is fully composited RGBA");

            if (kind == "sky")
            {
                Check(staticColor == ToSkColor(resolver.GetColor(x, y, cell)),
                    "cross-pipeline sky sample uses TerraMap layer colors");
            }

            if (kind == "liquid")
            {
                Check(staticColor == ToSkColor(resolver.GetColor(x, y, cell)),
                    "cross-pipeline liquid sample uses TerraMap liquid rules");
            }
        }

        Console.WriteLine(
            $"INFO: cross-pipeline RGBA parity passed for {probes.Length} terrain probes " +
            $"(active/wall/sky/liquid) at static {pixelsPerTile}px/tile vs viewport zoom {zoom}.");
    }

    /// <summary>
    /// Pixel center inside a tile in the static PNG. At 1x the tile is one pixel
    /// at (x, y+bandH); at 2x the integer center is (2x+1, 2y+bandH+1), matching
    /// the stage 3 marker anchor convention.
    /// </summary>
    private static (int X, int Y) StaticTerrainSamplePoint(int tileX, int tileY, int pixelsPerTile, int bandHeight)
    {
        return pixelsPerTile switch
        {
            1 => (tileX, tileY + bandHeight),
            2 => (tileX * 2 + 1, tileY * 2 + bandHeight + 1),
            _ => throw new ArgumentOutOfRangeException(nameof(pixelsPerTile)),
        };
    }

    private static SKColor ToSkColor(uint argb) =>
        new(Argb.Red(argb), Argb.Green(argb), Argb.Blue(argb), Argb.Alpha(argb));

    private static double Cie76(uint first, uint second)
    {
        (double l1, double a1, double b1) = ToLab(first);
        (double l2, double a2, double b2) = ToLab(second);
        double dl = l1 - l2, da = a1 - a2, db = b1 - b2;
        return Math.Sqrt(dl * dl + da * da + db * db);
    }

    private static (double L, double A, double B) ToLab(uint argb)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        double r = Linear(Argb.Red(argb));
        double g = Linear(Argb.Green(argb));
        double b = Linear(Argb.Blue(argb));
        double x = (r * 0.4124 + g * 0.3576 + b * 0.1805) / 0.95047;
        double y = r * 0.2126 + g * 0.7152 + b * 0.0722;
        double z = (r * 0.0193 + g * 0.1192 + b * 0.9505) / 1.08883;

        static double Pivot(double value) =>
            value > 0.008856 ? Math.Cbrt(value) : 7.787 * value + 16.0 / 116.0;

        double fx = Pivot(x), fy = Pivot(y), fz = Pivot(z);
        return (116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz));
    }

    private static (int X, int Y, TileCell Cell)? FindClearCell(
        WorldDocument document,
        HashSet<(int X, int Y)> markerCoordinates,
        int clearance,
        Func<TileCell, bool> predicate)
    {
        for (int chunkY = 0; chunkY < document.Tiles.ChunkCountY; chunkY++)
        {
            int rows = Math.Min(TileChunk.Side, document.Header.TilesHigh - chunkY * TileChunk.Side);
            for (int chunkX = 0; chunkX < document.Tiles.ChunkCountX; chunkX++)
            {
                int columns = Math.Min(TileChunk.Side, document.Header.TilesWide - chunkX * TileChunk.Side);
                TileChunk chunk = document.Tiles.GetChunk(chunkX, chunkY);
                for (int localY = 0; localY < rows; localY++)
                {
                    for (int localX = 0; localX < columns; localX++)
                    {
                        TileCell cell = chunk[localX, localY];
                        if (!predicate(cell)) continue;
                        int x = chunkX * TileChunk.Side + localX;
                        int y = chunkY * TileChunk.Side + localY;
                        if (IsFarFromMarkers(x, y, markerCoordinates, clearance))
                            return (x, y, cell);
                    }
                }
            }
        }

        return null;
    }

    private static bool IsFarFromMarkers(
        int x,
        int y,
        HashSet<(int X, int Y)> markerCoordinates,
        int clearance)
    {
        for (int dy = -clearance; dy <= clearance; dy++)
        {
            for (int dx = -clearance; dx <= clearance; dx++)
            {
                if (markerCoordinates.Contains((x + dx, y + dy))) return false;
            }
        }

        return true;
    }

    private static bool IsSortedByYThenX(IReadOnlyList<ItemMarker> markers)
    {
        for (int i = 1; i < markers.Count; i++)
        {
            ItemMarker previous = markers[i - 1];
            ItemMarker current = markers[i];
            if (current.TileY < previous.TileY) return false;
            if (current.TileY == previous.TileY && current.TileX < previous.TileX) return false;
        }

        return true;
    }

    private static void RunOptionalUserWorldStage2Test(string dataDirectory)
    {
        string? path = Environment.GetEnvironmentVariable("TERRAMAP_USER_WORLD");
        if (string.IsNullOrWhiteSpace(path))
        {
            Console.WriteLine("INFO: TERRAMAP_USER_WORLD is not set; stage 2 external world validation was skipped.");
            return;
        }

        if (!File.Exists(path))
            throw new TestFailure($"TERRAMAP_USER_WORLD does not exist: {path}");

        var items = ItemCatalog.Load(Path.Combine(dataDirectory, "item-catalog.json"));
        var colors = TileColorTable.Load(Path.Combine(dataDirectory, "tile-color-table.json"));
        var ores = OreCatalog.Load(Path.Combine(dataDirectory, "ore-catalog.json"));
        _ = items;

        WorldDocument document = WorldFileReader.ReadFile(path);
        var locator = new ItemLocator(colors, ores, new UnconfirmedOreWorldPolicy());
        ItemLocationResult location = locator.Locate(document);

        Check(document.Tiles.DecodedChunkCount == 5016, "user world locator single-pass chunk decode count");
        Check(location.ScanStats == new ItemScanStats(59436, 310980, 370416, 5016), "user world locator scan statistics");
        Check(location.ChestMarkers.Count == 513, "user world chest marker count");
        Check(location.PotMarkers.Count == 59436, "user world pot marker count");
        Check(location.OreMarkers.Count == 310980, "user world ore marker count");
        Check(location.TotalMarkerCount == 370929, "user world total marker count");
        Check(location.WorldOreChoice.Status == OreWorldVerdictStatus.Unconfirmed &&
              location.WorldOreChoice.OreFamily is null &&
              location.WorldOreChoice.ReasonCode == "NoVerifiedConstants",
            "user world worldOreChoice is Unconfirmed and does not label an ore family");
        Check(location.OreKinds.Select(kind => kind.Name).SequenceEqual(new[]
        {
            "Silver Ore", "Demonite Ore", "Hellstone Ore", "Tin Ore", "Lead Ore", "Platinum Ore",
        }), "user world actual ore kinds");
        Check(IsSortedByYThenX(location.PotMarkers) && IsSortedByYThenX(location.OreMarkers) &&
              IsSortedByYThenX(location.ChestMarkers), "user world markers sorted after scan");

        IReadOnlyList<MarkerCountAssertion> assertions = ItemLocatorVerification.Verify(location, document, ores);
        Check(assertions.All(assertion => assertion.Passed), "user world independent marker assertions pass");
        Check(assertions.Single(assertion => assertion.Name == "pot_markers_equal_active_tileid28_hits").Expected == 59436,
            "user world independent Pot count");
        Check(assertions.Single(assertion => assertion.Name == "ore_markers_equal_ore_predicate_hits").Expected == 310980,
            "user world independent Ore count");

        TileNameCatalog names = TileNameCatalog.Load(Path.Combine(dataDirectory, "tile-names-zh.json"));
        IReadOnlyDictionary<int, long> histogram = TileHistogram.CountActiveTiles(document.Tiles);
        Check(histogram.Count == 206, "user world actual active tile category count is 206");
        Check(histogram.Values.Sum() == 11044425, "user world active tile total matches histogram");
        Check(histogram.All(pair => names.Tiles.ContainsKey(pair.Key)),
            "user world every actual active tile id has a Chinese display name");
        Check(histogram.GetValueOrDefault(161) == 370099 && histogram.GetValueOrDefault(147) == 156918,
            "user world Ice Block and Snow Block histogram counts");

        ChestHitIndex chestHits = ChestHitIndex.Build(document);
        Check(chestHits.Count == 513 && chestHits.CoveredTileCount == 2066 &&
              chestHits.SkippedRecordCount == 0, "user world has 513 whole-container hit rectangles");
        Check(chestHits.Hits.Count(hit => hit.Width == 2 && hit.Height == 2) == 506 &&
              chestHits.Hits.Count(hit => hit.Width == 3 && hit.Height == 2) == 7,
            "user world includes 506 2x2 chests and 7 3x2 dressers");
        Check(chestHits.Hits.All(hit => hit.Tiles().All(cell =>
                ReferenceEquals(chestHits.GetAt(cell.X, cell.Y), hit))),
            "user world every covered chest/dresser tile resolves to the same record");

        Console.WriteLine("INFO: external 1.4.6.2 world stage 2 validation passed.");
    }

    private static void RunTextureLocatorTests()
    {
        string root = Path.Combine(Path.GetTempPath(), "terramap-locator-" + Guid.NewGuid().ToString("N"));
        string? oldRoot = Environment.GetEnvironmentVariable(TerrariaTextureLocator.EnvironmentVariable);
        string? oldLegacy = Environment.GetEnvironmentVariable(TerrariaTextureLocator.LegacyEnvironmentVariable);
        string? oldDisabled = Environment.GetEnvironmentVariable(TerrariaTextureLocator.DisableEnvironmentVariable);
        string? oldAuto = Environment.GetEnvironmentVariable(TerrariaTextureLocator.AutoDiscoveryEnvironmentVariable);
        try
        {
            string install = Path.Combine(root, "Terraria");
            string images = Path.Combine(install, "Content", "Images");
            Directory.CreateDirectory(images);
            File.WriteAllBytes(Path.Combine(images, "Tiles_0.xnb"), []);

            Check(TerrariaTextureLocator.TryNormalize(install, out string fromInstall) &&
                  string.Equals(fromInstall, images, StringComparison.OrdinalIgnoreCase),
                "texture locator accepts an installation root");
            Check(TerrariaTextureLocator.TryNormalize(Path.Combine(install, "Content"), out _),
                "texture locator accepts a Content directory");
            Check(TerrariaTextureLocator.TryNormalize(images, out _),
                "texture locator accepts Content/Images itself");
            Check(!TerrariaTextureLocator.TryNormalize(root, out _),
                "texture locator rejects a directory without Tiles_0");

            Environment.SetEnvironmentVariable(TerrariaTextureLocator.DisableEnvironmentVariable, "1");
            Check(TerrariaTextureLocator.Discover(null) is { ImagesDirectory: null, Source: "disabled" },
                "TERRAMAP_DISABLE_TEXTURES disables all texture discovery");

            Environment.SetEnvironmentVariable(TerrariaTextureLocator.DisableEnvironmentVariable, null);
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.EnvironmentVariable, install);
            TerrariaTextureDiscovery rootDiscovery = TerrariaTextureLocator.Discover(null);
            Check(rootDiscovery.Source == TerrariaTextureLocator.EnvironmentVariable &&
                  string.Equals(rootDiscovery.ImagesDirectory, images, StringComparison.OrdinalIgnoreCase),
                "TERRAMAP_TEXTURE_ROOT takes precedence and accepts an install root");

            Environment.SetEnvironmentVariable(TerrariaTextureLocator.EnvironmentVariable, null);
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.LegacyEnvironmentVariable, images);
            Check(TerrariaTextureLocator.Discover(null).Source == TerrariaTextureLocator.LegacyEnvironmentVariable,
                "the legacy TERRAMAP_TEXTURE_DIR name still resolves Content/Images");

            Environment.SetEnvironmentVariable(
                TerrariaTextureLocator.EnvironmentVariable, Path.Combine(root, "missing"));
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.LegacyEnvironmentVariable, null);
            TerrariaTextureDiscovery remembered = TerrariaTextureLocator.Discover(install);
            Check(remembered.Source == "remembered" && remembered.Warning is { Length: > 0 },
                "an invalid override is reported and the verified remembered path is used next");

            Environment.SetEnvironmentVariable(TerrariaTextureLocator.EnvironmentVariable, null);
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.AutoDiscoveryEnvironmentVariable, "0");
            Check(TerrariaTextureLocator.Discover(null) is { ImagesDirectory: null, Source: "automatic-disabled" },
                "automatic discovery can be disabled without disabling explicit or remembered paths");
        }
        finally
        {
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.EnvironmentVariable, oldRoot);
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.LegacyEnvironmentVariable, oldLegacy);
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.DisableEnvironmentVariable, oldDisabled);
            Environment.SetEnvironmentVariable(TerrariaTextureLocator.AutoDiscoveryEnvironmentVariable, oldAuto);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void RunNearbyBiomeTests(string dataDirectory)
    {
        NearbyBiomeCatalog catalog = NearbyBiomeCatalog.Load(Path.Combine(dataDirectory, "biome-evidence.json"));
        Check(catalog.SchemaVersion == 2, "nearby biome uses evidence schema v2");
        Check(catalog.Left == 84 && catalog.Right == 84 && catalog.Above == 62 && catalog.Below == 61,
            "nearby biome uses the Wiki scan distances (84,84,62,61)");
        Check(catalog.WindowWidth == 169 && catalog.WindowHeight == 124,
            "nearby biome scan box is 169x124");
        Check(catalog.SourceRevision == 1037454 && catalog.SourceGameVersion == "1.4.5.8",
            "nearby biome records its Wiki revision and source game version");
        Check(catalog.Categories.Count == 15, "nearby biome loads the current 15 categories");
        NearbyBiomeCategory snow = catalog.Categories.Single(category => category.Key == "snow");
        Check(snow.Threshold == 1500 && !snow.Approximate && !snow.IsFallback,
            "snow uses the Wiki 1500 tile threshold");
        Check(catalog.Categories.Single(category => category.Key == "granite").Approximate,
            "granite without an official numeric criterion is marked approximate");
        Check(catalog.Categories.Single(category => category.Key == "forest").IsFallback,
            "forest is the default fallback rather than a tile count");

        foreach (string key in new[] { "snow", "desert", "corruption", "crimson", "hallow", "jungle", "mushroom" })
        {
            NearbyBiomeCategory category = catalog.Categories.Single(item => item.Key == key);
            var belowGrid = new GridChunkSource(169, 124);
            FillActive(belowGrid, 0, (ushort)category.TileIds[0], category.Threshold - 1);
            NearbyBiomeResult below = catalog.Classify(belowGrid, 84, 62);
            Check(!below.Matches.Any(match => match.Key == key), $"{key} rejects threshold - 1");

            var atGrid = new GridChunkSource(169, 124);
            FillActive(atGrid, 0, (ushort)category.TileIds[0], category.Threshold);
            NearbyBiomeResult at = catalog.Classify(atGrid, 84, 62);
            Check(at.Matches.Any(match => match.Key == key && match.Count == category.Threshold),
                $"{key} accepts exactly its Wiki threshold");
        }

        var overlapGrid = new GridChunkSource(169, 124);
        FillActive(overlapGrid, 0, 163, 1500);
        NearbyBiomeResult overlap = catalog.Classify(overlapGrid, 84, 62);
        Check(overlap.Matches.Any(match => match.Key == "snow" && match.Count == 1500) &&
              overlap.Matches.Any(match => match.Key == "corruption" && match.Count == 1500),
            "overlapping evidence lets compatible Snow and Corruption categories match together");

        var skyblockGrid = new GridChunkSource(169, 124);
        FillActive(skyblockGrid, 0, 147, 300);
        Check(!catalog.Classify(skyblockGrid, 84, 62).Matches.Any(match => match.Key == "snow"),
            "normal worlds require the full Snow threshold");
        Check(catalog.Classify(skyblockGrid, 84, 62, skyblockWorld: true)
                  .Matches.Any(match => match.Key == "snow" && match.Threshold == 300 && match.Count == 300),
            "Skyblock worlds use the Wiki 300 tile Snow threshold");

        var hallowPenaltyGrid = new GridChunkSource(169, 124);
        FillActive(hallowPenaltyGrid, 0, 23, 300);
        FillActive(hallowPenaltyGrid, 300, 109, 3);
        Check(!catalog.Classify(hallowPenaltyGrid, 84, 62).Matches.Any(match => match.Key == "corruption"),
            "opposing Hallow tiles raise the Corruption requirement by one each");
        FillActive(hallowPenaltyGrid, 303, 23, 3);
        Check(catalog.Classify(hallowPenaltyGrid, 84, 62).Matches.Any(match =>
                  match.Key == "corruption" && match.Threshold == 303 && match.Count == 303),
            "Corruption matches exactly after the opposing-tile adjustment");

        var approximateGrid = new GridChunkSource(169, 124);
        FillActive(approximateGrid, 0, 368, 635);
        NearbyBiomeResult approximate = catalog.Classify(approximateGrid, 84, 62);
        Check(approximate.Matches.Single(match => match.Key == "granite").Approximate,
            "granite match is labelled approximate in the result");

        var edgeGrid = new GridChunkSource(200, 124);
        for (int y = 0; y < 124; y++) SetActive(edgeGrid, 168, y, 147);
        FillActiveInColumns(edgeGrid, 0, 167, 147, 1376);
        Check(catalog.Classify(edgeGrid, 84, 62).Matches.Any(match => match.Key == "snow" && match.Count == 1500),
            "nearby biome window includes tile x = centre + 84");
        edgeGrid = new GridChunkSource(200, 124);
        FillActiveInColumns(edgeGrid, 0, 168, 147, 1500);
        for (int y = 0; y < 124; y++) SetActive(edgeGrid, 169, y, 147);
        Check(catalog.Classify(edgeGrid, 84, 62).Matches.Any(match =>
                  match.Key == "snow" && match.Count == 1500),
            "nearby biome window excludes tile x = centre + 85");

        var fallbackGrid = new GridChunkSource(169, 124);
        for (int i = 0; i < 1000; i++)
        {
            fallbackGrid.SetCell(i % 169, i / 169, new TileCell
            {
                WallId = 1,
                Liquid = LiquidKind.Water,
                LiquidAmount = 255,
            });
        }
        NearbyBiomeResult fallback = catalog.Classify(fallbackGrid, 84, 62);
        Check(fallback.Matches.Count == 1 && fallback.Matches[0].Key == "forest" && fallback.Matches[0].IsFallback,
            "walls and liquids do not vote; the no-evidence result is the explicit default");
    }

    private static void FillActive(GridChunkSource grid, int startIndex, ushort tileId, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int index = startIndex + i;
            grid.SetCell(index % grid.Width, index / grid.Width, new TileCell
            {
                TileId = tileId,
                Flags = TileFlags.Active,
            });
        }
    }

    private static void FillActiveInColumns(
        GridChunkSource grid, int minX, int maxX, ushort tileId, int count)
    {
        int filled = 0;
        for (int y = 0; y < grid.Height && filled < count; y++)
        {
            for (int x = minX; x <= maxX && filled < count; x++)
            {
                SetActive(grid, x, y, tileId);
                filled++;
            }
        }
    }

    private static void SetActive(GridChunkSource grid, int x, int y, ushort tileId) =>
        grid.SetCell(x, y, new TileCell { TileId = tileId, Flags = TileFlags.Active });

    private static void RunDisplayNameTests(string dataDirectory)
    {
        DisplayNameCatalog names = DisplayNameCatalog.Load(Path.Combine(dataDirectory, "object-names-zh.json"));
        OreCatalog ores = OreCatalog.Load(Path.Combine(dataDirectory, "ore-catalog.json"));
        Check(names.SchemaVersion == 1 && names.Locale == "zh-CN", "Chinese object display-name catalog identity");
        Check(ores.Ores.All(ore => names.Ores.ContainsKey(ore.Name) && names.GetOreName(ore.Name) != "矿石"),
            "every ore catalog name has a Chinese display name");
        Check(names.GetOreName("Copper Ore") == "铜矿" && names.GetOreName("Gold Ore") == "金矿",
            "Copper Ore and Gold Ore Chinese display names");
        Check(names.GetChestName("Chest") == "箱子" && names.GetChestName("Gold Chest") == "金箱" &&
              names.GetChestName("Trapped Gold Chest") == "陷阱金箱",
            "Chest and Gold Chest Chinese display names");
        Check(names.GetChestName("矿物") == "矿物", "Chinese custom chest labels are preserved");
        Check(names.GetWallName(82) == "圆盘墙" && names.GetWallName(99999) == "墙 #99999",
            "wall names are Chinese with an id fallback");
    }

    private static void RunStage9NameAndInteractionTests(string fixtureDirectory, string dataDirectory)
    {
        TileColorTable colors = TileColorTable.Load(Path.Combine(dataDirectory, "tile-color-table.json"));
        TileNameCatalog tileNames = TileNameCatalog.Load(Path.Combine(dataDirectory, "tile-names-zh.json"));
        DisplayNameCatalog objectNames = DisplayNameCatalog.Load(Path.Combine(dataDirectory, "object-names-zh.json"));
        ItemCatalog englishItems = ItemCatalog.Load(Path.Combine(dataDirectory, "item-catalog.json"));
        ItemNameCatalog itemNames = ItemNameCatalog.Load(Path.Combine(dataDirectory, "item-names-zh.json"));
        TileStyleNameCatalog styleNames = TileStyleNameCatalog.Load(
            Path.Combine(dataDirectory, "tile-style-names-zh.json"));

        Check(tileNames.Tiles.Count == 754, "Stage 9 covers all 754 tile ids");
        Check(colors.Tiles.Keys.All(tileNames.Tiles.ContainsKey), "every palette tile id has a Chinese name");
        Check(tileNames.GetTileName(2) == "草块" && tileNames.GetTileName(337) == "文字雕像" &&
              tileNames.GetTileName(408) == "夜明矿" && tileNames.GetTileName(625) == "霓虹苔藓块" &&
              tileNames.GetTileName(706) == "回声泰拉魔刃神龛", "new curated tile names are loaded");
        Check(objectNames.Walls.Count == 367, "Stage 9 covers all 367 wall ids");
        Check(colors.Walls.Keys.All(objectNames.Walls.ContainsKey), "every palette wall id has a Chinese name");
        Check(objectNames.GetWallName(0) == "天空" && objectNames.GetWallName(350) == "不可破坏墙" &&
              objectNames.GetWallName(367) == "墙 #367", "new wall names and the unknown-id fallback");

        Check(itemNames.Count == 6170 && itemNames.Items.Keys.ToHashSet().SetEquals(englishItems.Items.Keys),
            "Stage 9 covers every item catalog id with a Chinese name");
        Check(itemNames.GetItemName(1) == "铁镐" && itemNames.GetItemName(29) == "生命水晶" &&
              itemNames.GetItemName(73) == "金币" && itemNames.GetItemName(106) == "铜吊灯",
            "official Chinese item names are loaded by numeric item id");
        Check(itemNames.GetItemName(3705) == "占位新宝箱 1" && itemNames.GetItemName(3853) == "乏味弓" &&
              itemNames.GetItemName(6143) == "效果占位物品", "reviewed placeholder names for five unlocalized items");
        Check(itemNames.GetItemName(999999) == "物品 #999999", "Chinese item-name fallback for unknown ids");

        Check(styleNames.StyleCount == 653 && styleNames.TileIds.SequenceEqual([10, 11, 34, 105]),
            "limited U/V table is scoped to door, chandelier and statue tile ids");
        Check(styleNames.TryGetName(10, 0, 0, out string woodenDoorClosed) &&
              woodenDoorClosed == "木门（关闭）", "closed wooden door U/V name");
        Check(styleNames.TryGetName(11, 36, 0, out string woodenDoorOpen) &&
              woodenDoorOpen == "木门（打开）", "open wooden door U/V name");
        Check(styleNames.TryGetName(34, 0, 108, out string goldChandelierOn) &&
              goldChandelierOn == "金吊灯（亮）" &&
              styleNames.TryGetName(34, 54, 108, out string goldChandelierOff) &&
              goldChandelierOff == "金吊灯（灭）", "chandelier U/V state names");
        Check(styleNames.TryGetName(105, 0, 0, out string armorStatue) && armorStatue == "盔甲雕像" &&
              styleNames.TryGetName(105, 0, 162, out string mirroredArmorStatue) &&
              mirroredArmorStatue == "盔甲雕像", "statue U/V orientation aliases");
        Check(!styleNames.TryGetName(10, 1000, 1000, out _) &&
              styleNames.ResolveName(tileNames, 10, 1000, 1000) == "门（关闭）",
            "unknown U/V falls back to the type-level name, not a guessed style");

        var gesture = new ClickGestureTracker();
        gesture.Press(100, 100);
        gesture.Move(103.9, 100);
        Check(gesture.IsPressed && !gesture.IsDragging && gesture.IsClickCandidate,
            "pointer motion below 4 DIP remains a click candidate");
        Check(gesture.Release(), "release below the threshold produces a click");
        gesture.Press(100, 100);
        gesture.Move(104, 100);
        Check(gesture.IsDragging && !gesture.Release(), "motion at 4 DIP becomes a drag, not a click");
        gesture.Press(100, 100);
        gesture.Move(103, 103);
        Check(gesture.IsDragging, "diagonal motion is measured by Euclidean distance");
        gesture.Cancel();
        Check(!gesture.IsPressed && !gesture.IsDragging, "cancelled gestures do not emit clicks");

        WorldDocument fixture = WorldFileReader.ReadFile(Path.Combine(fixtureDirectory, "v1.4.6.2.wld"));
        ChestHitIndex hitIndex = ChestHitIndex.Build(fixture);
        Check(hitIndex.Count == 174 && hitIndex.CoveredTileCount == 704 &&
              hitIndex.SkippedRecordCount == 0 && hitIndex.InvalidOccupancyCount == 0,
            "fixture chest hit index has 174 recorded rectangles");
        Check(hitIndex.Hits.Count(hit => hit.Width == 2 && hit.Height == 2) == 170 &&
              hitIndex.Hits.Count(hit => hit.Width == 3 && hit.Height == 2) == 4,
            "fixture includes both 2x2 chests and 3x2 dressers");
        Check(hitIndex.Hits.All(hit => hit.Tiles().All(cell =>
                ReferenceEquals(hitIndex.GetAt(cell.X, cell.Y), hit))),
            "every covered chest/dresser tile resolves to the same record");
        Check(hitIndex.GetAt(-1, 0) is null && hitIndex.GetAt(0, -1) is null,
            "chest hit lookup rejects out-of-world coordinates");

        Chest[] overlapChests =
        [
            new Chest(2, 2, "first", 40, []),
            new Chest(3, 3, "second", 40, []),
        ];
        ChestHitIndex overlap = ChestHitIndex.Build(overlapChests, 10, 10,
            (_, _) => new TileCell { TileId = 21, Flags = TileFlags.Active });
        Check(overlap.GetAt(2, 2)?.RecordIndex == 0 && overlap.GetAt(3, 3)?.RecordIndex == 1 &&
              overlap.GetAt(4, 4)?.RecordIndex == 1,
            "overlapping chest rectangles deterministically use the later record without merging");
        Check(overlap.GetAt(2, 2)?.Chest.Name == "first" && overlap.GetAt(3, 3)?.Chest.Name == "second",
            "overlap lookup keeps each record's own inventory");

        ChestHitIndex incomplete = ChestHitIndex.Build(
            [new Chest(0, 0, string.Empty, 40, [])], 4, 4,
            (x, y) => new TileCell
            {
                TileId = 21,
                Flags = x == 1 && y == 1 ? TileFlags.None : TileFlags.Active,
            });
        Check(incomplete.Count == 0 && incomplete.InvalidOccupancyCount == 1 &&
              incomplete.CoveredTileCount == 0,
            "a chest record with an inactive footprint cell is not expanded into a whole-container hit zone");
    }

    private static void RunTerraMapColorTests(string fixtureDirectory, string dataDirectory)
    {
        TerraMapColorProfile profile = TerraMapColorProfile.Load(
            Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
        Check(profile.StyleId == "terramap-1.4.5-dynamic" &&
              profile.TileColors.Length == 754 && profile.WallColors.Length == 367 &&
              profile.LiquidColors.Length == 4 && profile.PaintColors.Length == 32,
            "TerraMap dynamic profile identity and row counts");
        Check(profile.GetTileColor(30, 0) == 0xFF976B4B &&
              profile.GetTileColor(21, 0) == 0xFFAE815C &&
              profile.GetTileColor(147, 0) == 0xFFD3ECF1 &&
              profile.GetWallColor(1, 0) == 0xFF343434 &&
              profile.GetWallFallbackColor(21) == 0xFF365962,
            "TerraMap profile samples: wood, chests, snow, wall base and corrected wall fallback RGB");

        WorldDocument fixture = WorldFileReader.ReadFile(Path.Combine(fixtureDirectory, "v1.4.6.2.wld"));
        WorldHeader fixtureHeader = fixture.Header;
        double expectedHell = ((fixtureHeader.TilesHigh - 230) - fixtureHeader.WorldSurfaceY) / 6.0;
        expectedHell = expectedHell * 6.0 + fixtureHeader.WorldSurfaceY - 5.0;
        Check(fixtureHeader.WorldSurfaceY > 0 && fixtureHeader.RockLayerY > fixtureHeader.WorldSurfaceY &&
              Math.Abs(fixtureHeader.HellLayerY - expectedHell) < 1e-9,
            "retained world surface/rock/hell layer boundaries follow TerraMap's formula");
        Check(fixtureHeader.WorldSurfaceY == 337.0 && fixtureHeader.RockLayerY == 649.0,
            "v1.4.6.2 fixture retains exact surface and rock boundary values");
        int frameRetained = 0;
        for (int chunkY = 0; chunkY < fixture.Tiles.ChunkCountY; chunkY++)
        {
            int rows = Math.Min(TileChunk.Side, fixture.Tiles.Height - chunkY * TileChunk.Side);
            for (int chunkX = 0; chunkX < fixture.Tiles.ChunkCountX; chunkX++)
            {
                int columns = Math.Min(TileChunk.Side, fixture.Tiles.Width - chunkX * TileChunk.Side);
                TileChunk frameChunk = fixture.Tiles.GetChunk(chunkX, chunkY);
                for (int localY = 0; localY < rows; localY++)
                {
                    for (int localX = 0; localX < columns; localX++)
                    {
                        TileCell frameCell = frameChunk[localX, localY];
                        if (frameCell.FrameU != -1 || frameCell.FrameV != -1) frameRetained++;
                    }
                }
            }
        }
        Check(frameRetained == 83501, "v1.4.6.2 fixture retains 83,501 tile frame U/V pairs from the parser");

        using JsonDocument oracle = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(fixtureDirectory, "terramap-dynamic-oracle.json")));
        int totalCells = 0;
        foreach (JsonElement dataset in oracle.RootElement.GetProperty("datasets").EnumerateArray())
        {
            string name = dataset.GetProperty("name").GetString() ?? "terramap oracle";
            int width = dataset.GetProperty("width").GetInt32();
            int height = dataset.GetProperty("height").GetInt32();
            var grid = new GridChunkSource(width, height);
            int cellIndex = 0;
            foreach (JsonElement cellJson in dataset.GetProperty("cells").EnumerateArray())
            {
                int[] values = cellJson.EnumerateArray().Select(value => value.GetInt32()).ToArray();
                // The JS oracle emits its cells in Terraria's column-major order.
                int x = cellIndex / height;
                int y = cellIndex % height;
                grid.SetCell(x, y, new TileCell
                {
                    TileId = (ushort)values[0],
                    WallId = (ushort)values[1],
                    Flags = (TileFlags)values[2],
                    FrameU = (short)values[3],
                    FrameV = (short)values[4],
                    TilePaint = (byte)values[5],
                    WallPaint = (byte)values[6],
                    Effects = (TileEffects)values[7],
                    Liquid = (LiquidKind)values[8],
                });
                cellIndex++;
            }

            var header = new WorldHeader
            {
                FileVersion = dataset.GetProperty("version").GetUInt32(),
                FileRevision = 0,
                IsFavorite = false,
                HeaderMagic = "synthetic",
                IsChineseHeader = false,
                WorldName = "synthetic",
                Seed = string.Empty,
                WorldGeneratorVersion = 0,
                WorldGuid = Guid.Empty,
                WorldId = 0,
                LeftWorld = 0,
                RightWorld = width - 1,
                TopWorld = 0,
                BottomWorld = height - 1,
                    TilesWide = width,
                    TilesHigh = height,
                    SpawnX = width / 2,
                    SpawnY = height / 2,
                    WorldSurfaceY = dataset.GetProperty("worldSurfaceY").GetDouble(),
                RockLayerY = dataset.GetProperty("rockLayerY").GetDouble(),
                HellLayerY = dataset.GetProperty("hellLayerY").GetDouble(),
                GameMode = 0,
                IsCrimson = false,
                IsHardMode = false,
                SeedFlags = dataset.GetProperty("remix").GetInt32() != 0
                    ? WorldSeedFlags.RemixWorld
                    : WorldSeedFlags.None,
                CreationTimeRaw = 1,
                LastPlayedRaw = null,
                KnownGameVersion = null,
            };
            var resolver = new TerraMapColorResolver(profile, header, grid);
            uint[] expected = dataset.GetProperty("expected").EnumerateArray()
                .Select(value => Convert.ToUInt32(value.GetString(), 16))
                .ToArray();
            int mismatches = 0;
            string firstMismatch = string.Empty;
            uint hash = 2166136261u;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    uint actual = resolver.GetColor(x, y, grid.GetTile(x, y));
                    uint wanted = expected[y * width + x];
                    if (actual != wanted)
                    {
                        mismatches++;
                        if (firstMismatch.Length == 0)
                            firstMismatch = $"({x},{y}) actual {actual:X8} wanted {wanted:X8}";
                    }
                    unchecked
                    {
                        hash = (hash ^ actual) * 16777619u;
                    }
                }
            }
            Check(mismatches == 0, $"TerraMap JS oracle {name}: {width * height} cells match" +
                (mismatches == 0 ? string.Empty : $" (first mismatch {firstMismatch})"));
            uint wantedHash = Convert.ToUInt32(dataset.GetProperty("gnuHash").GetString(), 16);
            Check(hash == wantedHash, $"TerraMap JS oracle {name}: aggregate color hash matches");
            totalCells += width * height;
        }
        Check(totalCells == 22400, "TerraMap JS oracle covers 22,400 randomized cells across three versions");
    }

    private static void RunTextureFramingOracleTests(string fixtureDirectory, TileTextureMetadata metadata)
    {
        string path = Path.Combine(fixtureDirectory, "terramap-texture-framing-oracle.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        JsonElement root = document.RootElement;
        int width = root.GetProperty("width").GetInt32();
        int height = root.GetProperty("height").GetInt32();
        Check(root.GetProperty("schemaVersion").GetInt32() == 1 && width == 64 && height == 40,
            "terramap.cc texture-framing oracle has the expected randomized grid");

        JsonElement[] cells = root.GetProperty("cells").EnumerateArray().ToArray();
        JsonElement[] tileFrames = root.GetProperty("tileFrames").EnumerateArray().ToArray();
        JsonElement[] wallFrames = root.GetProperty("wallFrames").EnumerateArray().ToArray();
        JsonElement[] decorations = root.GetProperty("decorations").EnumerateArray().ToArray();
        bool[] importance = root.GetProperty("importance").EnumerateArray()
            .Select(item => item.GetInt32() != 0).ToArray();
        Check(cells.Length == width * height && tileFrames.Length == width * height &&
              wallFrames.Length == width * height && decorations.Length == width * height,
            "terramap.cc texture-framing oracle has row-major grid arrays");

        var grid = new GridChunkSource(width, height);
        for (int index = 0; index < cells.Length; index++)
        {
            JsonElement cell = cells[index];
            grid.SetCell(index % width, index / width, new TileCell
            {
                TileId = (ushort)cell[0].GetInt32(),
                Flags = cell[1].GetInt32() != 0 ? TileFlags.Active : TileFlags.None,
                Shape = (byte)cell[2].GetInt32(),
                FrameU = (short)cell[3].GetInt32(),
                FrameV = (short)cell[4].GetInt32(),
                WallId = (ushort)cell[5].GetInt32(),
            });
        }

        TextureTileWindow window = TextureTileWindow.Build(grid, -3, -3, width + 2, height + 2);
        var framing = new TerramapTextureFraming(metadata, window, importance);
        int tileMismatches = 0;
        int wallMismatches = 0;
        int decorationMismatches = 0;
        int tileChecked = 0;
        int wallChecked = 0;
        int decorationChecked = 0;
        string firstMismatch = string.Empty;

        void Mismatch(string detail)
        {
            if (firstMismatch.Length == 0) firstMismatch = detail;
        }

        for (int index = 0; index < cells.Length; index++)
        {
            int x = index % width;
            int y = index / width;
            bool present = cells[index][1].GetInt32() != 0;
            int wallId = cells[index][5].GetInt32();

            bool foundTile = framing.TryResolveTile(x, y, out TextureFrame tileFrame);
            if (tileFrames[index].ValueKind == JsonValueKind.Null)
            {
                if (foundTile)
                {
                    tileMismatches++;
                    Mismatch($"tile ({x},{y}) unexpectedly resolved");
                }
            }
            else
            {
                tileChecked++;
                JsonElement expected = tileFrames[index];
                if (!foundTile || tileFrame.SourceX != expected[0].GetInt32() ||
                    tileFrame.SourceY != expected[1].GetInt32() ||
                    tileFrame.Width != expected[2].GetInt32() ||
                    tileFrame.Height != expected[3].GetInt32())
                {
                    tileMismatches++;
                    Mismatch($"tile ({x},{y}) got {(foundTile ? tileFrame : default)} expected {expected} present={present}");
                }
            }

            bool foundWall = framing.TryResolveWall(x, y, wallId, out TextureFrame wallFrame);
            if (wallFrames[index].ValueKind == JsonValueKind.Null)
            {
                if (foundWall)
                {
                    wallMismatches++;
                    Mismatch($"wall ({x},{y}) unexpectedly resolved");
                }
            }
            else
            {
                wallChecked++;
                JsonElement expected = wallFrames[index];
                if (!foundWall || wallFrame.SourceX != expected[0].GetInt32() ||
                    wallFrame.SourceY != expected[1].GetInt32() ||
                    wallFrame.Width != expected[2].GetInt32() ||
                    wallFrame.Height != expected[3].GetInt32())
                {
                    wallMismatches++;
                    Mismatch($"wall ({x},{y}) got {(foundWall ? wallFrame : default)} expected {expected}");
                }
            }

            bool foundDecoration = framing.TryGetDecoration(x, y, out TextureDecoration decoration);
            if (decorations[index].ValueKind == JsonValueKind.Null)
            {
                if (foundDecoration)
                {
                    decorationMismatches++;
                    Mismatch($"decoration ({x},{y}) unexpectedly resolved");
                }
            }
            else
            {
                JsonElement expected = decorations[index][0];
                decorationChecked++;
                if (!foundDecoration || decoration.TextureName != expected[0].GetString() ||
                    decoration.SourceX != expected[1].GetInt32() || decoration.SourceY != expected[2].GetInt32() ||
                    decoration.Width != expected[3].GetInt32() || decoration.Height != expected[4].GetInt32() ||
                    decoration.OffsetX != expected[5].GetInt32() || decoration.OffsetY != expected[6].GetInt32())
                {
                    decorationMismatches++;
                    Mismatch($"decoration ({x},{y}) got {(foundDecoration ? decoration : default)} expected {expected}");
                }
            }
        }

        Check(tileMismatches == 0,
            $"terramap.cc R/P/I framing oracle: {tileChecked} tile frames match {firstMismatch}");
        Check(wallMismatches == 0,
            $"terramap.cc z wall framing oracle: {wallChecked} wall frames match {firstMismatch}");
        Check(decorationMismatches == 0 && decorationChecked == 8,
            $"terramap.cc B decoration oracle: {decorationChecked} tree frames match {firstMismatch}");
    }

    private static void RunTileLegendSortingTests(string dataDirectory)
    {
        TileNameCatalog names = TileNameCatalog.Load(Path.Combine(dataDirectory, "tile-names-zh.json"));
        TileNamePinyinCatalog pinyin = TileNamePinyinCatalog.Load(
            Path.Combine(dataDirectory, "tile-name-pinyin-zh.json"));
        Check(names.Tiles.Count == 754 && pinyin.Keys.Count == 754 &&
              names.Tiles.Keys.All(id => pinyin.Keys.ContainsKey(id)),
            "tile pinyin data covers all 754 Chinese tile names");
        Check(pinyin.Keys.Values.All(key => key.Length > 0 &&
              key.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9')),
            "tile pinyin keys are non-empty lower-case ASCII letters/digits without punctuation");
        Check(!TileLegendOrdering.IsChineseLeadingName("TNT桶") &&
              !TileLegendOrdering.IsChineseLeadingName("CRT巨石") &&
              TileLegendOrdering.IsChineseLeadingName("䴙䴘笼") &&
              TileLegendOrdering.IsChineseLeadingName("箱子"),
            "name sorting classifies Chinese-leading names separately from non-Han-leading names");

        var rows = new List<(int TileId, string Name, long Count, string Key)>
        {
            (2, names.GetTileName(2), 7, pinyin.GetKey(2)),
            (0, names.GetTileName(0), 5, pinyin.GetKey(0)),
            (1, names.GetTileName(1), 2, pinyin.GetKey(1)),
            (654, names.GetTileName(654), 2, pinyin.GetKey(654)),
            (720, names.GetTileName(720), 2, pinyin.GetKey(720)),
        };
        IReadOnlyList<(int TileId, string Name, long Count, string Key)> countOrder =
            TileLegendOrdering.Sort(rows, TileLegendSortField.Count,
                row => row.TileId, row => row.Name, row => row.Count, row => row.Key);
        Check(countOrder.Select(row => row.TileId).SequenceEqual([2, 0, 1, 720, 654]),
            "count sort is descending; equal counts use pinyin order, Chinese before non-Chinese, then TileId");
        IReadOnlyList<(int TileId, string Name, long Count, string Key)> nameOrder =
            TileLegendOrdering.Sort(rows, TileLegendSortField.Name,
                row => row.TileId, row => row.Name, row => row.Count, row => row.Key);
        Check(nameOrder.Select(row => row.TileId).SequenceEqual([2, 1, 0, 720, 654]),
            "name sort is full pinyin order, and non-Chinese names are placed after all Chinese names");

        var samePinyin = new List<(int TileId, string Name, long Count, string Key)>
        {
            (99, "同音", 1, "tongyin"),
            (4, "同音", 1, "tongyin"),
            (7, "同音", 1, "tongyin"),
        };
        IReadOnlyList<(int TileId, string Name, long Count, string Key)> ties =
            TileLegendOrdering.Sort(samePinyin, TileLegendSortField.Name,
                row => row.TileId, row => row.Name, row => row.Count, row => row.Key);
        Check(ties.Select(row => row.TileId).SequenceEqual([4, 7, 99]),
            "equal pinyin and display name fall back to TileId ascending");

        var allRows = names.Tiles
            .Select(pair => (TileId: pair.Key, Name: pair.Value, Count: 0L, Key: pinyin.GetKey(pair.Key)))
            .ToList();
        IReadOnlyList<(int TileId, string Name, long Count, string Key)> allNames =
            TileLegendOrdering.Sort(allRows, TileLegendSortField.Name,
                row => row.TileId, row => row.Name, row => row.Count, row => row.Key);
        Check(allNames.Take(2).Select(row => row.TileId).SequenceEqual([624, 700]) &&
              allNames[^2].TileId == 720 && allNames[^1].TileId == 654,
            "full 754-name pinyin order starts with 阿比盖尔 names and ends with the two non-Chinese names");
        var chineseRows = allNames.Where(row => TileLegendOrdering.IsChineseLeadingName(row.Name)).ToList();
        Check(chineseRows.Select(row => row.Key)
                .SequenceEqual(chineseRows.Select(row => row.Key).OrderBy(key => key, StringComparer.Ordinal)),
            "the full pinyin order is a non-decreasing complete tone-less pinyin key sequence");
    }

    private static void RunTextureRenderingTests(string fixtureDirectory, string dataDirectory)
    {
        TileColorTable colors = TileColorTable.Load(Path.Combine(dataDirectory, "tile-color-table.json"));
        TerraMapColorProfile profile = TerraMapColorProfile.Load(
            Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
        TileTextureMetadata metadata = TileTextureMetadata.Load(
            Path.Combine(dataDirectory, "tile-texture-metadata.json"));
        Check(metadata.TileCount == 754 && metadata.IsFramed(21) && !metadata.IsFramed(147),
            "Stage7B texture metadata loads all tile ids with framing flags");
        RunTextureFramingOracleTests(fixtureDirectory, metadata);
        WorldDocument parsedWorld = WorldFileReader.ReadFile(
            Path.Combine(fixtureDirectory, "v1.4.6.2.wld"), maxCachedChunks: 16);
        Check(parsedWorld.Header.FrameImportant.Length >= 754 &&
              parsedWorld.Header.FrameImportant[21],
            "WorldHeader retains the world file's tile-frame importance bitmap for texture framing");

        string directory = Path.Combine(Path.GetTempPath(), $"terramap-texture-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            void SavePng(string name, int width, int height, Func<int, int, SKColor> pixel)
            {
                using var bitmap = new SKBitmap(width, height);
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                        bitmap.SetPixel(x, y, pixel(x, y));
                using SKImage image = SKImage.FromBitmap(bitmap);
                using SKData data = image.Encode(SKEncodedImageFormat.Png, 100)
                    ?? throw new TestFailure("synthetic PNG encoding failed");
                File.WriteAllBytes(Path.Combine(directory, name), data.ToArray());
            }

            SavePng("Tiles_147.png", 16, 16, (_, _) => new SKColor(200, 80, 20, 255));
            SavePng("Tiles_21.png", 16, 16, (_, _) => new SKColor(20, 40, 60, 255));
            SavePng("Wall_1.png", 72, 72, (_, _) => new SKColor(40, 180, 70, 255));
            SavePng("Tiles_0.png", 16, 16, (x, _) =>
                x < 8 ? new SKColor(0, 200, 255, 255) : new SKColor(0, 0, 0, 0));
            SavePng("Tiles_148.png", 16, 16, (x, y) => x == 8 && y == 8
                ? new SKColor(255, 0, 0, 128)
                : new SKColor(0, 0, 0, 0));
            // Unframed auto-connect uses frames up to row 21; fill all cells
            // with one synthetic color so every chosen frame is observable.
            SavePng("Tiles_164.png", 450, 450, (_, _) => new SKColor(100, 150, 200, 255));
            SavePng("Liquid_0.png", 16, 16, (_, _) => new SKColor(0, 128, 255, 255));

            var textures = new TerrariaTextureSet(directory, metadata);
            Check(textures.HasUsableDirectory && textures.IsTextureMode(0.5) &&
                  !textures.IsTextureMode(0.49), "texture set is active from 0.5x (8 px/tile), not below");
            Check(textures.TryGetTileSliceAt(147, 0, 0, 16, 16, out TextureSlice snowSlice) &&
                  snowSlice.X == 0 && snowSlice.Y == 0 && snowSlice.Width == 16 && snowSlice.Height == 16,
                "an explicitly resolved tile frame can be sliced from its synthetic sheet");
            Check(textures.TryGetTileSliceAt(21, 0, 0, 16, 16, out TextureSlice chestSlice) && chestSlice.Width == 16,
                "framed tile frame slicing succeeds");
            Check(textures.TryGetWallSliceAt(1, 36, 36, 32, 32, out TextureSlice wallSlice) &&
                  wallSlice.X == 36 && wallSlice.Y == 36 && wallSlice.Width == 32 && wallSlice.Height == 32,
                "wall frame slicing accepts the 32x32 seam rectangle");

            var grid = new GridChunkSource(8, 8);
            void Set(int x, int y, TileCell cell) => grid.SetCell(x, y, cell);
            Set(0, 0, new TileCell { TileId = 147, Flags = TileFlags.Active });
            Set(1, 0, new TileCell { TileId = 21, FrameU = 0, FrameV = 0, Flags = TileFlags.Active });
            Set(2, 0, new TileCell { TileId = 2, Flags = TileFlags.Active });
            Set(3, 0, new TileCell { TileId = 147, TilePaint = 1, Flags = TileFlags.Active });
            Set(4, 1, new TileCell { TileId = 0, Flags = TileFlags.Active });
            Set(5, 0, new TileCell { TileId = 0, WallId = 1, Flags = TileFlags.Active });
            Set(6, 0, new TileCell { WallId = 1 });
            Set(7, 0, new TileCell { WallId = 1, Liquid = LiquidKind.Water, LiquidAmount = 255 });
            Set(0, 1, new TileCell { TileId = 147, WallId = 1, Flags = TileFlags.Active });
            Set(2, 1, new TileCell { TileId = 148, Flags = TileFlags.Active });

            bool[] frameImportant = Enumerable.Range(0, metadata.TileCount)
                .Select(metadata.IsFramed).ToArray();
            foreach (int forcedFramedId in new[] { 0, 2, 147, 148 }) frameImportant[forcedFramedId] = true;
            var header = new WorldHeader
            {
                FileVersion = 329,
                FileRevision = 0,
                IsFavorite = false,
                HeaderMagic = "synthetic-textures",
                IsChineseHeader = false,
                WorldName = "texture-test",
                Seed = string.Empty,
                WorldGeneratorVersion = 0,
                WorldGuid = Guid.Empty,
                WorldId = 0,
                LeftWorld = 0,
                RightWorld = 7,
                TopWorld = 0,
                BottomWorld = 7,
                    TilesWide = 8,
                    TilesHigh = 8,
                    SpawnX = 4,
                    SpawnY = 4,
                    WorldSurfaceY = 2.5,
                RockLayerY = 4.5,
                HellLayerY = 6.5,
                GameMode = 0,
                IsCrimson = false,
                IsHardMode = false,
                SeedFlags = WorldSeedFlags.None,
                CreationTimeRaw = 1,
                LastPlayedRaw = null,
                KnownGameVersion = null,
                FrameImportant = frameImportant,
            };
            var resolver = new TerraMapColorResolver(profile, header, grid);
            var flatRenderer = new ContinuousViewportRenderer(colors, grid, resolver);
            var textureRenderer = new ContinuousViewportRenderer(colors, grid, resolver, textures);
            using ContinuousViewportFrame flatFrame = flatRenderer.Render(4, 4, 1.0, 128, 128);
            using ContinuousViewportFrame textureFrame = textureRenderer.Render(4, 4, 1.0, 128, 128);
            using SKBitmap flatBitmap = SKBitmap.FromImage(flatFrame.Image);
            using SKBitmap textureBitmap = SKBitmap.FromImage(textureFrame.Image);
            Check(textureFrame.Stats.TextureRenderingEnabled && !flatFrame.Stats.TextureRenderingEnabled &&
                  textureFrame.Stats.TexturedTileCells == 7 && textureFrame.Stats.TexturedWallCells == 4 &&
                  textureFrame.Stats.TextureFallbackCells == 1,
                $"texture render path reports tile/wall/fallback counts " +
                $"(got {textureFrame.Stats.TexturedTileCells}/{textureFrame.Stats.TexturedWallCells}/" +
                $"{textureFrame.Stats.TextureFallbackCells})");
            Check(textureBitmap.GetPixel(0 * 16 + 8, 0 * 16 + 8) == new SKColor(200, 80, 20, 255) &&
                  textureBitmap.GetPixel(1 * 16 + 8, 0 * 16 + 8) == new SKColor(20, 40, 60, 255),
                "opaque tile textures replace the dynamic colors at zoom 1");
            Check(textureBitmap.GetPixel(4 * 16 + 8, 1 * 16 + 8) ==
                  ToSkColor(resolver.GetSkyColor(1)),
                "transparent unframed tile pixel shows the dynamic layer below without a wall");
            Check(textureBitmap.GetPixel(5 * 16 + 8, 0 * 16 + 8) == new SKColor(40, 180, 70, 255) &&
                  textureBitmap.GetPixel(6 * 16 + 8, 0 * 16 + 8) == new SKColor(40, 180, 70, 255),
                "wall texture shows behind transparent tile pixels and in wall-only cells");
            Check(textureBitmap.GetPixel(0 * 16 + 8, 1 * 16 + 8) == new SKColor(200, 80, 20, 255),
                "opaque tile texture covers a textured wall underneath");
            uint baseArgb = resolver.GetSkyColor(1);
            int inverseAlpha = 255 - 128;
            byte blendedRed = (byte)Math.Min(255, 128 + (((int)((baseArgb >> 16) & 0xFF) * inverseAlpha + 127) / 255));
            byte blendedGreen = (byte)Math.Min(255, ((int)((baseArgb >> 8) & 0xFF) * inverseAlpha + 127) / 255);
            byte blendedBlue = (byte)Math.Min(255, ((int)(baseArgb & 0xFF) * inverseAlpha + 127) / 255);
            Check(textureBitmap.GetPixel(2 * 16 + 8, 1 * 16 + 8) ==
                  ToSkColor(Argb.Pack(255, blendedRed, blendedGreen, blendedBlue)),
                "semi-transparent premultiplied texture pixels alpha-blend over the dynamic layer");
            Check(textureBitmap.GetPixel(3 * 16 + 8, 0 * 16 + 8) == new SKColor(200, 16, 4, 255),
                "painted tile texture uses the terramap.cc paint tint instead of flat dynamic color");
            Check(textureBitmap.GetPixel(2 * 16 + 8, 0 * 16 + 8) == flatBitmap.GetPixel(2 * 16 + 8, 0 * 16 + 8),
                "a missing tile texture keeps the dynamic-color fallback");
            Check(textureBitmap.GetPixel(7 * 16 + 8, 0 * 16 + 8) == new SKColor(14, 146, 190, 255),
                "liquid uses the terramap.cc Liquid_0 sprite with 0.65 alpha over the textured wall");
            using ContinuousViewportFrame textureHighlighted = textureRenderer.Render(
                4, 4, 1.0, 128, 128, highlightedTileIds: new HashSet<int> { 147 });
            using SKBitmap textureHighlightedBitmap = SKBitmap.FromImage(textureHighlighted.Image);
            Check(textureHighlighted.Stats.TextureRenderingEnabled &&
                  textureHighlightedBitmap.GetPixel(0 * 16 + 8, 0 * 16 + 8) == new SKColor(200, 80, 20, 255),
                "texture path keeps a selected tile's pixels original under the highlight");
            Check(textureHighlightedBitmap.GetPixel(1 * 16 + 8, 0 * 16 + 8) ==
                  NeutralizeForHighlight(new SKColor(20, 40, 60, 255)),
                "texture path applies the same gray-white transform to an unselected tile");
            Check(textureHighlightedBitmap.GetPixel(15, 8) == ContinuousViewportRenderer.HighlightOutlineColor &&
                  textureHighlightedBitmap.GetPixel(14, 8) == ContinuousViewportRenderer.HighlightOutlineColor,
                "texture path draws the same two-pixel #FFFF3B30 outline");

            var featureGrid = new GridChunkSource(8, 8);
            featureGrid.SetCell(2, 2, new TileCell
            {
                TileId = 164, Shape = 2, Flags = TileFlags.Active,
            });
            featureGrid.SetCell(6, 2, new TileCell
            {
                TileId = 147, FrameU = 0, FrameV = 0, Flags = TileFlags.Active,
                Effects = TileEffects.EchoBlock,
            });
            var featureResolver = new TerraMapColorResolver(profile, header, featureGrid);
            var featureRenderer = new ContinuousViewportRenderer(colors, featureGrid, featureResolver, textures);
            using ContinuousViewportFrame featureFrame = featureRenderer.Render(4, 4, 1.0, 128, 128);
            using SKBitmap featureBitmap = SKBitmap.FromImage(featureFrame.Image);
            Check(featureBitmap.GetPixel(2 * 16 + 8, 2 * 16 + 8) == new SKColor(100, 150, 200, 255) &&
                  featureBitmap.GetPixel(2 * 16 + 14, 2 * 16 + 2) ==
                  ToSkColor(featureResolver.GetSkyColor(2)),
                "unframed auto-connected tile selects a valid frame and clips slope shape outside the triangle");

            uint echoBase = featureResolver.GetSkyColor(2);
            byte echoRed = (byte)Math.Min(255, 40 +
                (((int)((echoBase >> 16) & 0xFF) * (255 - 51) + 127) / 255));
            byte echoGreen = (byte)Math.Min(255, 16 +
                (((int)((echoBase >> 8) & 0xFF) * (255 - 51) + 127) / 255));
            byte echoBlue = (byte)Math.Min(255, 4 +
                (((int)(echoBase & 0xFF) * (255 - 51) + 127) / 255));
            Check(featureFrame.Stats.TexturedTileCells == 2 &&
                  featureBitmap.GetPixel(6 * 16 + 8, 2 * 16 + 8) ==
                  ToSkColor(Argb.Pack(255, echoRed, echoGreen, echoBlue)),
                "echo tile texture is drawn at 0.2 alpha, matching terramap.cc");

            var anchorGrid = new GridChunkSource(1, 1);
            anchorGrid.SetCell(0, 0, new TileCell
            {
                TileId = 4, FrameU = 0, FrameV = 0, Flags = TileFlags.Active,
            });
            bool[] anchorImportance = new bool[metadata.TileCount];
            anchorImportance[4] = true;
            using TextureTileWindow anchorWindow = TextureTileWindow.Build(anchorGrid, 0, 0, 0, 0);
            var anchorFraming = new TerramapTextureFraming(metadata, anchorWindow, anchorImportance);
            Check(anchorFraming.TryResolveTile(0, 0, out TextureFrame anchoredFrame) &&
                  anchoredFrame.OffsetX == -2 && anchoredFrame.OffsetY == -4 &&
                  anchoredFrame.Width == 20 && anchoredFrame.Height == 20,
                "framed 20x20 tile uses its stored frame anchor offset (bottom anchor)");

            using ContinuousViewportFrame belowThresholdTextured =
                textureRenderer.Render(4, 4, 0.49, 128, 128);
            using ContinuousViewportFrame belowThresholdFlat = flatRenderer.Render(4, 4, 0.49, 128, 128);
            Check(!belowThresholdTextured.Stats.TextureRenderingEnabled &&
                  HashImage(belowThresholdTextured.Image) == HashImage(belowThresholdFlat.Image),
                "below 0.5x texture rendering is disabled and equals the dynamic-color image");
            using ContinuousViewportFrame atThreshold = textureRenderer.Render(4, 4, 0.5, 128, 128);
            Check(atThreshold.Stats.TextureRenderingEnabled && atThreshold.Stats.TexturedTileCells > 0,
                "texture rendering switches on exactly at zoom 0.5");
            Check(textures.FailedTextureCount >= 1 && textures.LastError is not null,
                "a missing tile texture is recorded as a visible fallback error");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void RunViewportTests(string fixtureDirectory, string dataDirectory)
    {
        TileColorTable colors = TileColorTable.Load(Path.Combine(dataDirectory, "tile-color-table.json"));

        byte[] bytes = File.ReadAllBytes(Path.Combine(fixtureDirectory, "v1.4.6.2.wld"));
        WorldDocument document = WorldFileReader.Read(bytes);
        TerraMapColorProfile profile = TerraMapColorProfile.Load(
            Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
        var resolver = new TerraMapColorResolver(profile, document.Header, document.Tiles);
        long totalChunks = (long)document.Tiles.ChunkCountX * document.Tiles.ChunkCountY;
        const int width = 640;
        const int height = 360;
        const int scale = 2;
        const int centerTileX = 2100;
        const int centerTileY = 600;

        using (var renderer = new ViewportRenderer(colors, document.Tiles, resolver))
        {
            Check(renderer.LastStats is null, "viewport has no stats before its first frame");
            using SKImage coldImage = renderer.RenderViewport(centerTileX, centerTileY, width, height, scale);
            ViewportRenderStats coldStats = renderer.LastStats!;
            long decodedAfterCold = document.Tiles.DecodedChunkCount;

            Check(coldStats.FullRedraw && !coldStats.UsedOverlap, "cold viewport frame is a full redraw");
            Check(coldStats.Width == width && coldStats.Height == height && coldStats.Scale == scale, "viewport dimensions");
            // The viewport is not tile-aligned at the edges: 20 full columns and
            // 11 full rows plus the two partial edge columns / rows.
            Check(coldStats.VisibleTileColumns == 21 && coldStats.VisibleTileRows == 13,
                $"viewport visible tile bounds, got {coldStats.VisibleTileColumns}x{coldStats.VisibleTileRows}");
            Check(coldStats.VisibleTileCount == 273, "viewport visible tile count includes partial edge tiles");
            Check(coldStats.ChunkVisits == decodedAfterCold, "cold frame decodes exactly the visible chunks once");
            Check(decodedAfterCold > 0 && decodedAfterCold < totalChunks / 100,
                $"viewport touches only a small subset of world chunks ({decodedAfterCold} of {totalChunks})");
            Check(coldStats.TilesRendered == coldStats.VisibleTileCount, "cold frame draws one stamp per visible tile");

            using SKBitmap coldBitmap = SKBitmap.FromImage(coldImage);
            Check(coldBitmap.Width == width && coldBitmap.Height == height, "returned viewport image size");
            TileCell centerCell = document.Tiles.GetTile(centerTileX, centerTileY);
            uint expectedCenter = resolver.GetColor(centerTileX, centerTileY, centerCell);
            int tilePixels = ViewportRenderer.BaseTilePixels * scale;
            int centerPixelX = centerTileX * tilePixels - coldStats.OriginX + tilePixels / 2;
            int centerPixelY = centerTileY * tilePixels - coldStats.OriginY + tilePixels / 2;
            Check(coldBitmap.GetPixel(centerPixelX, centerPixelY) == ToSkColor(expectedCenter),
                "viewport draws the expected terrain color at the center tile");

            ulong coldHash = HashImage(coldImage);

            using (SKImage noopImage = renderer.PanBy(0, 0))
            {
                ViewportRenderStats noop = renderer.LastStats!;
                Check(!noop.FullRedraw && noop.UsedOverlap && noop.DirtyRegionCount == 0 && noop.TilesRendered == 0,
                    "zero-pixel pan is a no-op with an overlap hit");
                Check(HashImage(noopImage) == coldHash, "zero-pixel pan returns identical pixels");
            }

            (int DeltaX, int DeltaY)[] pans = [(37, -23), (-54, 17), (11, 7), (-4, -9)];
            foreach ((int deltaX, int deltaY) in pans)
            {
                using SKImage movedImage = renderer.PanBy(deltaX, deltaY);
                ViewportRenderStats moved = renderer.LastStats!;
                Check(!moved.FullRedraw, $"pan ({deltaX},{deltaY}) is incremental");
                Check(moved.UsedOverlap, $"pan ({deltaX},{deltaY}) blits overlap");
                Check(moved.DirtyRegionCount >= 1 && moved.DirtyRegionCount <= 2, "pan dirty region count");
                Check(moved.TilesRendered < moved.VisibleTileCount, "pan redraws fewer tiles than the full viewport");
                Check(HashImage(movedImage) == RenderFreshViewportHash(document, colors, resolver, moved, width, height, scale),
                    $"pan ({deltaX},{deltaY}) matches a fresh full redraw at the same origin");

                (int expectedDirtyRegionCount, long expectedDirtyPixels, long expectedBlittedPixels) =
                    ExpectedPanCounts(moved, deltaX, deltaY, width, height);
                Check(moved.DirtyPixels == expectedDirtyPixels, $"pan ({deltaX},{deltaY}) dirty pixel count");
                Check(moved.BlittedPixels == expectedBlittedPixels, $"pan ({deltaX},{deltaY}) blitted pixel count");
                Check(moved.DirtyRegionCount == expectedDirtyRegionCount, $"pan ({deltaX},{deltaY}) dirty region count");
            }

            Check(HashImage(coldImage) == coldHash, "previously returned SKImage snapshots remain unchanged");
        }

        foreach (int candidateScale in new[] { 1, 2, 3, 4 })
        {
            using var renderer = new ViewportRenderer(colors, document.Tiles, resolver);
            using SKImage image = renderer.RenderViewport(centerTileX, centerTileY, 320, 180, candidateScale);
            ViewportRenderStats stats = renderer.LastStats!;
            using SKBitmap bitmap = SKBitmap.FromImage(image);
            int tilePixels = ViewportRenderer.BaseTilePixels * candidateScale;

            Check(bitmap.Width == 320 && bitmap.Height == 180, $"scale {candidateScale} image dimensions");
            Check(stats.Scale == candidateScale && stats.VisibleTileCount > 0, $"scale {candidateScale} stats");
            TileCell cell = document.Tiles.GetTile(centerTileX, centerTileY);
            uint expected = resolver.GetColor(centerTileX, centerTileY, cell);
            int px = centerTileX * tilePixels - stats.OriginX + tilePixels / 2;
            int py = centerTileY * tilePixels - stats.OriginY + tilePixels / 2;
            Check(bitmap.GetPixel(px, py) == ToSkColor(expected), $"scale {candidateScale} 16-base pixel grid color");
        }

        using (var squareRenderer = new ViewportRenderer(colors, document.Tiles, resolver))
        using (SKImage square = squareRenderer.RenderViewport(centerTileX, centerTileY, 10, 2))
        {
            using SKBitmap squareBitmap = SKBitmap.FromImage(square);
            Check(squareBitmap.Width == 320 && squareBitmap.Height == 320,
                "required 4-argument RenderViewport overload returns 10*16*2 square image");
        }

        Console.WriteLine("INFO: stage 3 viewport visibility, blit/incremental correctness, scales 1..4 and integer grid passed.");
    }

    private static void RunContinuousViewportTests(string fixtureDirectory, string dataDirectory)
    {
        TileColorTable colors = TileColorTable.Load(Path.Combine(dataDirectory, "tile-color-table.json"));
        byte[] bytes = File.ReadAllBytes(Path.Combine(fixtureDirectory, "v1.4.6.2.wld"));
        WorldDocument document = WorldFileReader.Read(bytes);
        TerraMapColorProfile profile = TerraMapColorProfile.Load(
            Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
        var resolver = new TerraMapColorResolver(profile, document.Header, document.Tiles);
        const int width = 640;
        const int height = 360;
        const int centerTileX = 2100;
        const int centerTileY = 600;

        double fitZoom = ContinuousViewportRenderer.ComputeFitZoom(4200, 1200, width, height);
        Check(Math.Abs(fitZoom - width / (4200.0 * 16.0)) < 1e-12 && fitZoom > 0 && fitZoom < 1,
            "continuous fit zoom = min(width/tileWidth, height/tileHeight) and can be below 1");

        var renderer = new ContinuousViewportRenderer(colors, document.Tiles, resolver);
        
        using (ContinuousViewportFrame fit = renderer.Render(2100, 600, fitZoom, width, height))
        {
            ContinuousViewportStats stats = fit.Stats;
            (double left, double top) = ContinuousViewportRenderer.WorldAtScreenPoint(
                2100, 600, fitZoom, width, height, 0, 0);
            (double right, double bottom) = ContinuousViewportRenderer.WorldAtScreenPoint(
                2100, 600, fitZoom, width, height, width, height);
            Check(Math.Abs(left) < 1e-9 && Math.Abs(right - 4200) < 1e-9 && top <= 0 && bottom >= 1200,
                "continuous fit zoom covers the complete fixture world extent");
            Check(stats.VisibleTileMinX <= 5 && stats.VisibleTileMaxX >= 4195 &&
                  stats.VisibleTileMinY == 0 && stats.VisibleTileMaxY == 1199 &&
                  stats.VisibleTileCount >= 4200L * 1200L * 99 / 100,
                "continuous fit view samples all rows and all but the sub-pixel edge columns");
            Check(stats.ChunkVisits == 66 * 19, "continuous fit view touches every fixture chunk exactly once");
            Check(ContinuousViewportRenderer.MaximumZoom == 4.0, "continuous GUI maximum zoom is 4x");
            using SKBitmap fitBitmap = SKBitmap.FromImage(fit.Image);
            foreach ((int px, int py) in new[] { (0, 180), (100, 180), (320, 180), (639, 180), (300, 90), (300, 270) })
            {
                (int tileX, int tileY, _, _) = ContinuousViewportRenderer.PickTileAtPixel(
                    2100, 600, fitZoom, width, height, px, py);
                uint expected = resolver.GetColor(tileX, tileY, document.Tiles.GetTile(tileX, tileY));
                Check(fitBitmap.GetPixel(px, py) == ToSkColor(expected),
                    $"continuous low-zoom pixel-centre sample ({px},{py})");
            }
        }

        double oldCenterX = 2100.37, oldCenterY = 600.61, oldZoom = 1.13;
        const double anchorPixelX = 413.25, anchorPixelY = 157.75;
        (double anchorX, double anchorY) = ContinuousViewportRenderer.WorldAtScreenPoint(
            oldCenterX, oldCenterY, oldZoom, width, height, anchorPixelX, anchorPixelY);
        double newZoom = 2.57;
        (double newCenterX, double newCenterY) = ContinuousViewportRenderer.ZoomAboutScreenPoint(
            oldCenterX, oldCenterY, oldZoom, newZoom, width, height, anchorPixelX, anchorPixelY);
        (double afterX, double afterY) = ContinuousViewportRenderer.WorldAtScreenPoint(
            newCenterX, newCenterY, newZoom, width, height, anchorPixelX, anchorPixelY);
        Check(Math.Abs(afterX - anchorX) < 1e-9 && Math.Abs(afterY - anchorY) < 1e-9,
            "continuous wheel zoom keeps the world point under the mouse anchor fixed");

        foreach (int scale in new[] { 1, 2, 3, 4 })
        {
            using var integerRenderer = new ViewportRenderer(colors, document.Tiles, resolver);
            using SKImage integerImage = integerRenderer.RenderViewport(centerTileX, centerTileY, width, height, scale);
            var continuousRenderer = new ContinuousViewportRenderer(colors, document.Tiles, resolver);
            using ContinuousViewportFrame continuous = continuousRenderer.Render(
                centerTileX + 0.5, centerTileY + 0.5, scale, width, height);
            Check(HashImage(continuous.Image) == HashImage(integerImage),
                $"continuous zoom {scale} equals integer viewport at the same centered camera");
        }

        const double fractionalZoom = 1.37;
        renderer = new ContinuousViewportRenderer(colors, document.Tiles, resolver);
        using (ContinuousViewportFrame fractional = renderer.Render(2100.73, 600.21, fractionalZoom, width, height))
        {
            using SKBitmap bitmap = SKBitmap.FromImage(fractional.Image);
            foreach ((int px, int py) in new[] { (0, 0), (1, 1), (17, 23), (width / 2, height / 2), (width - 19, height - 23), (width - 1, height - 1) })
            {
                (int tileX, int tileY, _, _) = ContinuousViewportRenderer.PickTileAtPixel(
                    2100.73, 600.21, fractionalZoom, width, height, px, py);
                uint expected = resolver.GetColor(tileX, tileY, document.Tiles.GetTile(tileX, tileY));
                Check(bitmap.GetPixel(px, py) == ToSkColor(expected),
                    $"continuous nearest-neighbour pixel-center sample ({px},{py})");
            }
        }

        var marker = new ItemMarker(ItemMarkerType.Chest, centerTileX, centerTileY, "Chest", colors.ChestMarker.FillArgb, "test");
        ItemMarker[] markers = [marker];
        var markerIndex = new ItemMarkerIndex(markers);
        Check(markerIndex.QueryVisible(centerTileX, centerTileY, centerTileX, centerTileY).SequenceEqual(markers) &&
              markerIndex.GetAt(centerTileX, centerTileY) == marker,
            "marker index finds a marker by visible bounds and by tile");
        Check(markerIndex.QueryVisible(centerTileX + 1, centerTileY, centerTileX + 2, centerTileY).Count == 0 &&
              markerIndex.GetAt(centerTileX + 1, centerTileY) is null,
            "marker index rejects out-of-range tiles");
        foreach (double markerZoom in new[] { 1.0, fractionalZoom, 2.0, 4.0 })
        {
            renderer = new ContinuousViewportRenderer(colors, document.Tiles, resolver);
            using ContinuousViewportFrame withMarker = renderer.Render(
                2100.73, 600.21, markerZoom, width, height);
            using SKBitmap bitmap = SKBitmap.FromImage(withMarker.Image);
            (int mx, int my) = ContinuousViewportRenderer.ProjectTileCenterPixel(
                centerTileX, centerTileY, 2100.73, 600.21, markerZoom, width, height);
            (int pickedX, int pickedY, _, _) = ContinuousViewportRenderer.PickTileAtPixel(
                2100.73, 600.21, markerZoom, width, height, mx, my);
            uint expected = resolver.GetColor(pickedX, pickedY, document.Tiles.GetTile(pickedX, pickedY));
            Check(bitmap.GetPixel(mx, my) == ToSkColor(expected) &&
                  bitmap.GetPixel(mx, my) != ToSkColor(marker.Color),
                $"continuous zoom {markerZoom} has no Chest/Pot/Ore marker overlay");
        }

        RunHighlightModulationTests(document, colors, resolver, renderer);
        RunHighlightLocatorTests(document, colors, resolver, renderer);
        Console.WriteLine("INFO: continuous camera, fit zoom, fractional nearest-neighbour, zoom anchor, marker data, Stage 11 highlight modulation and integer parity passed.");
    }

    private static void RunHighlightModulationTests(
        WorldDocument document,
        TileColorTable colors,
        TerraMapColorResolver resolver,
        ContinuousViewportRenderer renderer)
    {
        const int width = 640;
        const int height = 360;
        const double zoom = 1.0;
        (int selectedTileX, int selectedTileY) = FindActiveTile(document, 2100, 600);
        TileCell centerCell = document.Tiles.GetTile(selectedTileX, selectedTileY);
        double centerX = selectedTileX + 0.73;
        double centerY = selectedTileY + 0.21;
        var selected = new HashSet<int> { centerCell.TileId };

        bool[] BuildSelectionMask(double cameraZoom, HashSet<int> ids)
        {
            var mask = new bool[width * height];
            for (int py = 0; py < height; py++)
            {
                for (int px = 0; px < width; px++)
                {
                    int tileX = (int)Math.Floor((centerX * ContinuousViewportRenderer.BaseTilePixels +
                                                 (px + 0.5 - width / 2.0) / cameraZoom) /
                                                ContinuousViewportRenderer.BaseTilePixels);
                    int tileY = (int)Math.Floor((centerY * ContinuousViewportRenderer.BaseTilePixels +
                                                 (py + 0.5 - height / 2.0) / cameraZoom) /
                                                ContinuousViewportRenderer.BaseTilePixels);
                    TileCell cell = document.Tiles.GetTile(tileX, tileY);
                    mask[py * width + px] = cell.IsActive && ids.Contains(cell.TileId);
                }
            }
            return mask;
        }

        SKColor outline = ContinuousViewportRenderer.HighlightOutlineColor;
        Check(outline == new SKColor(255, 59, 48, 255) &&
              ContinuousViewportRenderer.HighlightDarkHaloColor == new SKColor(16, 16, 16, 255) &&
              ContinuousViewportRenderer.HighlightLightHaloColor == new SKColor(255, 255, 255, 255) &&
              ContinuousViewportRenderer.GetHighlightBorderPixels(1.0) == 2 &&
              ContinuousViewportRenderer.GetHighlightBorderPixels(1.37) == 2 &&
              ContinuousViewportRenderer.GetHighlightBorderPixels(2.0) == 3 &&
              ContinuousViewportRenderer.GetHighlightBorderPixels(3.0) == 4 &&
              ContinuousViewportRenderer.GetHighlightBorderPixels(4.0) == 4 &&
              ContinuousViewportRenderer.HighlightDesaturation == 1.0 &&
              ContinuousViewportRenderer.HighlightWhiteMix == 0.30 &&
              ContinuousViewportRenderer.HighlightHaloPixels == 1,
            "Stage 11 highlight constants are 2..4 px red, dark+light 1 px halos and 100% desaturation");

        using (ContinuousViewportFrame normalFrame = renderer.Render(centerX, centerY, zoom, width, height))
        using (ContinuousViewportFrame emptyFrame = renderer.Render(
                   centerX, centerY, zoom, width, height, highlightedTileIds: new HashSet<int>()))
            Check(HashImage(normalFrame.Image) == HashImage(emptyFrame.Image),
                "an empty highlight selection leaves the frame byte-identical");

        foreach (double testZoom in new[] { 1.0, 2.0, 4.0 })
        {
            bool[] selectionMask = BuildSelectionMask(testZoom, selected);
            using ContinuousViewportFrame baseFrame = renderer.Render(centerX, centerY, testZoom, width, height);
            using ContinuousViewportFrame highlightedFrame = renderer.Render(
                centerX, centerY, testZoom, width, height, highlightedTileIds: selected);
            using SKBitmap baseBitmap = SKBitmap.FromImage(baseFrame.Image);
            using SKBitmap highlightedBitmap = SKBitmap.FromImage(highlightedFrame.Image);
            HighlightExpectation evaluation = EvaluateHighlightFrame(
                baseBitmap, highlightedBitmap, selectionMask, width, height,
                ContinuousViewportRenderer.GetHighlightBorderPixels(testZoom), margin: 10);
            Check(evaluation.Mismatches == 0,
                $"Stage 11 highlight at {testZoom}x: selected interior original, other pixels fully desaturated + 30% #E6E6E6, red border and dark/light outer halos: " +
                evaluation.FirstMismatch);
            Check(evaluation.SelectedInterior > 0 && evaluation.NeutralPixels > 0 &&
                  evaluation.RedPixels > 0 && evaluation.DarkHaloPixels > 0 &&
                  evaluation.LightHaloPixels > 0,
                $"Stage 11 highlight at {testZoom}x covers selected interior, neutral background, red border and both halo colors");
            if (testZoom == zoom)
                Check(HashImage(baseFrame.Image) != HashImage(highlightedFrame.Image),
                    "a non-empty highlight changes the viewport frame");
        }

        // A union of adjacent TileIds has no inner red line and no per-tile border.
        bool[] zoomOneMask = BuildSelectionMask(zoom, selected);
        int secondSelectedId = 0;
        for (int py = 4; py < height - 4 && secondSelectedId == 0; py++)
        {
            for (int px = 4; px < width - 5; px++)
            {
                if (!zoomOneMask[py * width + px]) continue;
                int tileX = (int)Math.Floor((centerX * ContinuousViewportRenderer.BaseTilePixels +
                                             (px + 0.5 - width / 2.0) / zoom) /
                                            ContinuousViewportRenderer.BaseTilePixels);
                int tileY = (int)Math.Floor((centerY * ContinuousViewportRenderer.BaseTilePixels +
                                             (py + 0.5 - height / 2.0) / zoom) /
                                            ContinuousViewportRenderer.BaseTilePixels);
                int nextTileX = (int)Math.Floor((centerX * ContinuousViewportRenderer.BaseTilePixels +
                                                  (px + 1.5 - width / 2.0) / zoom) /
                                                 ContinuousViewportRenderer.BaseTilePixels);
                TileCell first = document.Tiles.GetTile(tileX, tileY);
                TileCell second = document.Tiles.GetTile(nextTileX, tileY);
                if (second.IsActive && first.TileId != second.TileId) secondSelectedId = second.TileId;
            }
        }
        Check(secondSelectedId != 0, "highlight union test finds adjacent selected TileIds");
        if (secondSelectedId != 0)
        {
            var unionSelected = new HashSet<int> { centerCell.TileId, secondSelectedId };
            bool[] unionMask = BuildSelectionMask(zoom, unionSelected);
            using ContinuousViewportFrame unionBase = renderer.Render(centerX, centerY, zoom, width, height);
            using ContinuousViewportFrame unionFrame = renderer.Render(
                centerX, centerY, zoom, width, height, highlightedTileIds: unionSelected);
            using SKBitmap unionBaseBitmap = SKBitmap.FromImage(unionBase.Image);
            using SKBitmap unionBitmap = SKBitmap.FromImage(unionFrame.Image);
            HighlightExpectation unionEvaluation = EvaluateHighlightFrame(
                unionBaseBitmap, unionBitmap, unionMask, width, height,
                ContinuousViewportRenderer.GetHighlightBorderPixels(zoom), margin: 10);
            Check(unionEvaluation.Mismatches == 0,
                "multiple selected TileIds use one union contour and outside halo without a red internal border: " +
                unionEvaluation.FirstMismatch);
        }
    }

    private readonly record struct HighlightExpectation(
        int Mismatches,
        string FirstMismatch,
        int SelectedInterior,
        int NeutralPixels,
        int RedPixels,
        int DarkHaloPixels,
        int LightHaloPixels);

    private static HighlightExpectation EvaluateHighlightFrame(
        SKBitmap baseBitmap,
        SKBitmap highlightedBitmap,
        bool[] selectedMask,
        int width,
        int height,
        int borderThickness,
        int margin)
    {
        int area = width * height;
        var initialBoundary = new List<int>();
        var redMask = new bool[area];
        for (int py = 1; py < height - 1; py++)
        {
            for (int px = 1; px < width - 1; px++)
            {
                int index = py * width + px;
                if (!selectedMask[index]) continue;
                if (selectedMask[index - 1] && selectedMask[index + 1] &&
                    selectedMask[index - width] && selectedMask[index + width]) continue;
                redMask[index] = true;
                initialBoundary.Add(index);
            }
        }

        List<int> frontier = initialBoundary;
        for (int layer = 1; layer < borderThickness; layer++)
        {
            var next = new List<int>();
            foreach (int index in frontier)
            {
                int px = index % width;
                int py = index / width;
                void Add(int neighbor)
                {
                    if (!selectedMask[neighbor] || redMask[neighbor]) return;
                    redMask[neighbor] = true;
                    next.Add(neighbor);
                }
                if (px > 0) Add(index - 1);
                if (px + 1 < width) Add(index + 1);
                if (py > 0) Add(index - width);
                if (py + 1 < height) Add(index + width);
            }
            frontier = next;
            if (frontier.Count == 0) break;
        }

        var darkMask = new bool[area];
        var darkFrontier = new List<int>();
        foreach (int index in initialBoundary)
        {
            int px = index % width;
            int py = index / width;
            void Add(int neighbor)
            {
                if (selectedMask[neighbor] || darkMask[neighbor]) return;
                darkMask[neighbor] = true;
                darkFrontier.Add(neighbor);
            }
            if (px > 0) Add(index - 1);
            if (px + 1 < width) Add(index + 1);
            if (py > 0) Add(index - width);
            if (py + 1 < height) Add(index + width);
        }

        var lightMask = new bool[area];
        foreach (int index in darkFrontier)
        {
            int px = index % width;
            int py = index / width;
            void Add(int neighbor)
            {
                if (selectedMask[neighbor] || darkMask[neighbor] || lightMask[neighbor]) return;
                lightMask[neighbor] = true;
            }
            if (px > 0) Add(index - 1);
            if (px + 1 < width) Add(index + 1);
            if (py > 0) Add(index - width);
            if (py + 1 < height) Add(index + width);
        }

        int mismatches = 0;
        int selectedInterior = 0;
        int neutralPixels = 0;
        int redPixels = 0;
        int darkHaloPixels = 0;
        int lightHaloPixels = 0;
        string firstMismatch = string.Empty;
        for (int py = margin; py < height - margin; py++)
        {
            for (int px = margin; px < width - margin; px++)
            {
                int index = py * width + px;
                SKColor normalPixel = baseBitmap.GetPixel(px, py);
                SKColor expected = normalPixel;
                if (redMask[index])
                {
                    expected = ContinuousViewportRenderer.HighlightOutlineColor;
                    redPixels++;
                }
                else if (darkMask[index])
                {
                    expected = ContinuousViewportRenderer.HighlightDarkHaloColor;
                    darkHaloPixels++;
                }
                else if (lightMask[index])
                {
                    expected = ContinuousViewportRenderer.HighlightLightHaloColor;
                    lightHaloPixels++;
                }
                else if (selectedMask[index])
                {
                    selectedInterior++;
                }
                else
                {
                    expected = NeutralizeForHighlight(normalPixel);
                    neutralPixels++;
                }

                SKColor actual = highlightedBitmap.GetPixel(px, py);
                if (actual == expected) continue;
                mismatches++;
                if (firstMismatch.Length == 0)
                    firstMismatch = $"{px},{py} expected={expected} actual={actual} " +
                                    $"selected={selectedMask[index]} red={redMask[index]} " +
                                    $"dark={darkMask[index]} light={lightMask[index]} border={borderThickness}";
            }
        }
        return new HighlightExpectation(mismatches, firstMismatch, selectedInterior, neutralPixels,
            redPixels, darkHaloPixels, lightHaloPixels);
    }

    private static void RunHighlightLocatorTests(
        WorldDocument document,
        TileColorTable colors,
        TerraMapColorResolver resolver,
        ContinuousViewportRenderer renderer)
    {
        const int width = 640;
        const int height = 360;
        double fitZoom = ContinuousViewportRenderer.ComputeFitZoom(4200, 1200, width, height);
        Check(fitZoom * ContinuousViewportRenderer.BaseTilePixels <
              ContinuousViewportRenderer.HighlightLocatorMaxTilePixels,
            "fixture fit zoom is below the locator threshold of 2 px per tile");

        TileHistogramResult histogram = TileHistogram.CountActiveTilesWithSparsePositions(
            document.Tiles, ContinuousViewportRenderer.HighlightSparseCountThreshold);
        if (!histogram.SparsePositions.TryGetValue(656, out IReadOnlyList<(int X, int Y)>? sparsePositions) ||
            sparsePositions is null || sparsePositions.Count != 2)
            throw new TestFailure("The fixture no longer has the expected two-cell sparse tile 656.");
        IReadOnlyList<(int X, int Y)> firstPositions = sparsePositions;
        Check(histogram.SparsePositions.All(pair => pair.Value.Count == histogram.Counts[pair.Key]),
            "sparse histogram keeps complete position lists for every sparse id");

        var singleSelected = new HashSet<int> { 656 };
        var singleSparse = new Dictionary<int, IReadOnlyList<(int X, int Y)>> { [656] = firstPositions };
        using ContinuousViewportFrame singleFrame = renderer.Render(
            2100, 600, fitZoom, width, height,
            highlightedTileIds: singleSelected, highlightSparsePositions: singleSparse);
        using SKBitmap singleBitmap = SKBitmap.FromImage(singleFrame.Image);
        uint? firstTerra = resolver.Profile.GetTileColor(656, 0);
        SKColor firstFill = ToSkColor(firstTerra ?? colors.GetTileColor(656));
        SKColor darkHalo = ContinuousViewportRenderer.HighlightDarkHaloColor;
        SKColor lightHalo = ContinuousViewportRenderer.HighlightLightHaloColor;
        foreach ((int tileX, int tileY) in firstPositions)
        {
            (int cx, int cy) = ContinuousViewportRenderer.ProjectTileCenterPixel(
                tileX, tileY, 2100, 600, fitZoom, width, height);
            Check(singleBitmap.GetPixel(cx, cy) == firstFill,
                $"fit sparse locator tile 656 at ({tileX},{tileY}) has its legend-colour core");
            Check(singleBitmap.GetPixel(cx + 2, cy) == darkHalo &&
                  singleBitmap.GetPixel(cx + 3, cy) == lightHalo &&
                  singleBitmap.GetPixel(cx, cy + 2) == darkHalo &&
                  singleBitmap.GetPixel(cx, cy + 3) == lightHalo,
                $"fit sparse locator tile 656 at ({tileX},{tileY}) has dark and light outer rings");
        }

        var unionSelected = new HashSet<int> { 656, 574, 668 };
        var unionSparse = unionSelected.ToDictionary(id => id,
            id => histogram.SparsePositions[id]);
        using ContinuousViewportFrame unionFrame = renderer.Render(
            2100, 600, fitZoom, width, height,
            highlightedTileIds: unionSelected, highlightSparsePositions: unionSparse);
        using SKBitmap unionBitmap = SKBitmap.FromImage(unionFrame.Image);
        foreach (int tileId in unionSelected)
        {
            uint? terraColor = resolver.Profile.GetTileColor(tileId, 0);
            SKColor expectedFill = ToSkColor(terraColor ?? colors.GetTileColor(tileId));
            foreach ((int tileX, int tileY) in unionSparse[tileId])
            {
                (int cx, int cy) = ContinuousViewportRenderer.ProjectTileCenterPixel(
                    tileX, tileY, 2100, 600, fitZoom, width, height);
                Check(unionBitmap.GetPixel(cx, cy) == expectedFill,
                    $"fit multi-sparse locator {tileId} at ({tileX},{tileY}) keeps its own legend-colour core");
            }
        }
        Check(unionSelected.Select(id =>
                ToSkColor(resolver.Profile.GetTileColor(id, 0) ?? colors.GetTileColor(id))).Distinct().Count() == 3,
            "three sparse selected TileIds have distinct legend colours for the multi-sparse locator check");

        // The locator is a low-zoom fallback only; passing the same sparse data at 1x must not change pixels.
        using ContinuousViewportFrame noLocatorAtOne = renderer.Render(
            2100, 600, 1.0, width, height, highlightedTileIds: unionSelected);
        using ContinuousViewportFrame locatorAtOne = renderer.Render(
            2100, 600, 1.0, width, height,
            highlightedTileIds: unionSelected, highlightSparsePositions: unionSparse);
        Check(HashImage(noLocatorAtOne.Image) == HashImage(locatorAtOne.Image),
            "sparse locator symbols are not applied at zoom 1 where the normal outline is visible");
    }

    private static SKColor NeutralizeForHighlight(SKColor color)
    {
        int luma = (54 * color.Red + 183 * color.Green + 19 * color.Blue + 128) >> 8;
        byte neutral = (byte)((70 * luma + 6950) / 100);
        return new SKColor(neutral, neutral, neutral, color.Alpha);
    }

    private static (int X, int Y) FindActiveTile(WorldDocument document, int startX, int startY)
    {
        for (int radius = 0; radius < 100; radius++)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    int x = startX + dx;
                    int y = startY + dy;
                    if (x < 0 || y < 0 || x >= document.Tiles.Width || y >= document.Tiles.Height) continue;
                    if (document.Tiles.GetTile(x, y).IsActive) return (x, y);
                }
            }
        }
        throw new TestFailure("No active tile found around the highlight-test centre.");
    }

    private static ulong RenderFreshViewportHash(
        WorldDocument document,
        TileColorTable colors,
        TerraMapColorResolver resolver,
        ViewportRenderStats stats,
        int width,
        int height,
        int scale)
    {
        using var referenceRenderer = new ViewportRenderer(colors, document.Tiles, resolver);
        using SKImage reference = referenceRenderer.RenderViewportAtOrigin(stats.OriginX, stats.OriginY, width, height, scale);
        Check(referenceRenderer.LastStats!.FullRedraw, "fresh reference frame is a full redraw");
        return HashImage(reference);
    }

    private static (int Regions, long DirtyPixels, long BlittedPixels) ExpectedPanCounts(
        ViewportRenderStats stats,
        int deltaX,
        int deltaY,
        int width,
        int height)
    {
        int regions = 0;
        long dirty = 0;
        if (deltaX != 0)
        {
            regions++;
            dirty += (long)Math.Abs(deltaX) * height;
        }

        if (deltaY != 0)
        {
            regions++;
            dirty += (long)Math.Abs(deltaY) * width;
        }

        long blitted = (long)(width - Math.Abs(deltaX)) * (height - Math.Abs(deltaY));
        return (regions, dirty, blitted);
    }

    private static ulong HashImage(SKImage image)
    {
        using SKBitmap bitmap = SKBitmap.FromImage(image);
        ReadOnlySpan<byte> bytes = bitmap.GetPixelSpan();
        ulong hash = 14695981039346656037UL;
        foreach (byte value in bytes)
        {
            unchecked
            {
                hash ^= value;
                hash *= 1099511628211UL;
            }
        }

        return hash;
    }

    private static WorldFormatException ExpectFormat(Action action, string label)
    {
        try
        {
            action();
        }
        catch (WorldFormatException exception)
        {
            _checks++;
            return exception;
        }

        throw new TestFailure($"{label}: expected WorldFormatException");
    }

    private static void ExpectArgumentOutOfRange(Action action, string label)
    {
        try
        {
            action();
        }
        catch (ArgumentOutOfRangeException)
        {
            _checks++;
            return;
        }

        throw new TestFailure($"{label}: expected ArgumentOutOfRangeException");
    }

    private static void Check(bool condition, string description)
    {
        _checks++;
        if (!condition) throw new TestFailure(description);
    }

    private static string GameModeName(int gameMode) => gameMode switch
    {
        0 => "Classic",
        1 => "Expert",
        2 => "Master",
        3 => "Journey",
        _ => $"Mode {gameMode}",
    };

    private static string FindFixtureDirectory(string[] args)
    {
        string? explicitDirectory = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == FixtureDirectoryArgument && i + 1 < args.Length)
                explicitDirectory = args[++i];
        }

        string? fromEnvironment = Environment.GetEnvironmentVariable("TERRAMAP_FIXTURES");
        string? candidate = explicitDirectory ?? fromEnvironment;
        if (candidate != null)
        {
            candidate = Path.GetFullPath(candidate);
            if (Directory.Exists(candidate)) return candidate;
            throw new TestFailure($"Fixture directory does not exist: {candidate}");
        }

        string[] starts = [Directory.GetCurrentDirectory(), AppContext.BaseDirectory];
        foreach (string start in starts)
        {
            for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
            {
                candidate = Path.Combine(directory.FullName, "tests", "Fixtures");
                if (Directory.Exists(candidate)) return candidate;
            }
        }

        throw new TestFailure("Could not find tests/Fixtures. Pass --fixtures <directory> or set TERRAMAP_FIXTURES.");
    }

    private sealed record FixtureCase(
        string FileName,
        uint Version,
        string Title,
        int Width,
        int Height,
        string Seed,
        int GameMode,
        bool IsCrimson,
        int Chests,
        int Signs,
        int Npcs,
        int Mobs,
        long Active,
        long Walls,
        long Liquid,
        long TileIdSum,
        ulong TileHash);

    private readonly record struct TileScan(
        ulong Hash,
        long Active,
        long Walls,
        long Liquid,
        long TileIdSum,
        long ShapeSum,
        long FlagsSum,
        long LiquidAmountSum,
        long LiquidTypeSum,
        long WallIdSum);

    private sealed class GridChunkSource : IChunkSource
    {
        private readonly TileCell[] _cells;

        public GridChunkSource(int width, int height)
        {
            Width = width;
            Height = height;
            _cells = new TileCell[width * height];
        }

        public int Width { get; }
        public int Height { get; }
        public int ChunkSize => TileChunk.Side;
        public int ChunkCountX => (Width + TileChunk.Side - 1) / TileChunk.Side;
        public int ChunkCountY => (Height + TileChunk.Side - 1) / TileChunk.Side;

        public void SetCell(int x, int y, TileCell cell) => _cells[y * Width + x] = cell;

        public TileCell GetTile(int tileX, int tileY) => _cells[tileY * Width + tileX];

        public TileChunk GetChunk(int chunkX, int chunkY)
        {
            var cells = new TileCell[TileChunk.Side * TileChunk.Side];
            for (int localY = 0; localY < TileChunk.Side; localY++)
            {
                int y = chunkY * TileChunk.Side + localY;
                if (y >= Height) break;
                for (int localX = 0; localX < TileChunk.Side; localX++)
                {
                    int x = chunkX * TileChunk.Side + localX;
                    if (x >= Width) break;
                    cells[(localY << 6) + localX] = _cells[y * Width + x];
                }
            }
            return new TileChunk(cells);
        }

        public IEnumerable<TileHit> ScanTiles(Func<TileCell, bool> predicate)
        {
            for (int y = 0; y < Height; y++)
            {
                for (int x = 0; x < Width; x++)
                {
                    TileCell cell = _cells[y * Width + x];
                    if (predicate(cell)) yield return new TileHit(x, y, cell);
                }
            }
        }
    }

    private static void RunWorldLocatorTests()
    {
        string baseDirectory = Path.Combine(Path.GetTempPath(),
            "terramap-world-locator-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(baseDirectory);
        try
        {
            string terrariaDirectory = Path.Combine(baseDirectory, "TerrariaWorlds");
            string extraDirectory = Path.Combine(baseDirectory, "ExtraWorlds");
            Directory.CreateDirectory(terrariaDirectory);
            Directory.CreateDirectory(extraDirectory);

            string newer = Path.Combine(terrariaDirectory, "Newer.wld");
            string older = Path.Combine(terrariaDirectory, "Older.wld");
            string gamma = Path.Combine(extraDirectory, "Gamma.wld");
            WriteWorldVersion(newer, 329);
            WriteWorldVersion(older, 123);
            WriteWorldVersion(gamma, 318);
            File.SetLastWriteTimeUtc(newer, new DateTime(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(older, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(gamma, new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc));
            File.WriteAllBytes(Path.Combine(terrariaDirectory, "Ignore.wld.bak"),
                [0x15, 0x01, 0x00, 0x00]);

            WorldSearchRoot[] roots =
            [
                new(terrariaDirectory, "测试存档"),
                new(extraDirectory, "外部存档"),
                new(terrariaDirectory, "重复目录"),
                new(Path.Combine(baseDirectory, "missing"), "缺失目录"),
            ];
            WorldSearchResult result = WorldLocator.FindWorlds(roots);
            Check(result.Roots.Count == 2, "world locator: existing roots deduplicated");
            Check(result.Worlds.Count == 3, "world locator: lists only .wld files");
            Check(result.Worlds.Select(candidate => candidate.FileName)
                    .SequenceEqual(["Newer.wld", "Gamma.wld", "Older.wld"]),
                "world locator: newest modification time first");
            Check(result.Worlds[0].WorldVersion == 329 && result.Worlds[0].VersionSupported,
                "world locator: supported format version is read");
            Check(result.Worlds[2].WorldVersion == 123 && !result.Worlds[2].VersionSupported,
                "world locator: unsupported format version is marked");
            Check(result.Worlds[0].SourceLabel == "测试存档" &&
                  result.Worlds[1].SourceLabel == "外部存档",
                "world locator: source labels follow the root");
            Check(result.Worlds.All(candidate => !candidate.FilePath.EndsWith(".bak",
                      StringComparison.OrdinalIgnoreCase)) &&
                  result.Worlds.All(candidate => File.Exists(candidate.FilePath)),
                "world locator: excludes .wld.bak and reports existing files");
            Check(result.Warnings.Any(warning => warning.Contains("目录不存在",
                      StringComparison.Ordinal)),
                "world locator: missing root yields a warning without throwing");
            Check(WorldLocator.GetKnownWorldRoots(baseDirectory).Any(root =>
                      root.DirectoryPath == Path.GetFullPath(baseDirectory) &&
                      root.Label == "当前世界目录"),
                "world locator: current world directory is an additional known root");

            WorldSearchResult repeated = WorldLocator.FindWorlds(
            [
                new WorldSearchRoot(terrariaDirectory, "A"),
                new WorldSearchRoot(terrariaDirectory, "B"),
            ]);
            Check(repeated.Worlds.Count == 2, "world locator: repeated root is scanned once");
        }
        finally
        {
            try { Directory.Delete(baseDirectory, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static void WriteWorldVersion(string path, uint version)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, version);
        File.WriteAllBytes(path, bytes.ToArray());
    }

    private static void RunChestItemIndexTests(string dataDirectory)
    {
        ItemNameCatalog names = ItemNameCatalog.Load(Path.Combine(dataDirectory, "item-names-zh.json"));
        Chest[] chests =
        [
            new Chest(10, 20, string.Empty, 40,
                [new ChestItem(0, 29, 2, 0), new ChestItem(1, 8, 10, 0)]),
            new Chest(50, 20, string.Empty, 40,
                [new ChestItem(0, 29, 3, 0), new ChestItem(1, 29, 4, 0)]),
            new Chest(80, 100, string.Empty, 40, []),
        ];
        ChestItemIndex index = ChestItemIndex.Build(chests, names);
        ChestItemGroup life = index.GetByItemId(29) ?? throw new TestFailure("chest item index has 生命水晶");
        Check(life.Name == "生命水晶" && life.TotalStack == 9 && life.ChestCount == 2,
            "chest item index groups stack and distinct chest count");
        Check(life.ChestIndices.SequenceEqual([0, 1]),
            "chest item index preserves chest order");
        Check(index.GetByItemId(8)?.TotalStack == 10,
            "chest item index includes other occupied item slots");
        Check(index.GetByItemId(999999) is null,
            "chest item index omits items not present in chests");
        Check(index.Search("生命水晶").Count == 1 && index.Search("生命水晶")[0].ItemId == 29,
            "chest item index searches Chinese item name");
        Check(index.Search("29").Any(item => item.ItemId == 29),
            "chest item index also accepts numeric item id");
        Check(index.Search("不存在的物品").Count == 0,
            "chest item index returns empty for no match");
        Check(index.Items.All(item => item.ChestCount == item.ChestIndices.Count) &&
              index.Items.Sum(item => item.TotalStack) == 19,
            "chest item index totals equal all occupied stacks");
    }

    private static void RunLegacyCleanupTests()
    {
        string directory = Path.Combine(
            Path.GetTempPath(), "terramap-legacy-cleanup-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            Guid worldGuid = Guid.NewGuid();
            var header = new WorldHeader
            {
                FileVersion = 329,
                FileRevision = 0,
                IsFavorite = false,
                HeaderMagic = "relogic",
                IsChineseHeader = true,
                WorldName = "cleanup-world",
                Seed = "12345",
                WorldGeneratorVersion = 1,
                WorldGuid = worldGuid,
                WorldId = 7,
                LeftWorld = 0,
                RightWorld = 99,
                TopWorld = 0,
                BottomWorld = 79,
                TilesWide = 100,
                TilesHigh = 80,
                SpawnX = 50,
                SpawnY = 20,
                WorldSurfaceY = 30,
                RockLayerY = 50,
                HellLayerY = 70,
                GameMode = 0,
                IsCrimson = false,
                IsHardMode = false,
                SeedFlags = WorldSeedFlags.None,
                CreationTimeRaw = 0,
                LastPlayedRaw = null,
            };
            string worldPath = Path.Combine(directory, "cleanup-world.wld");
            byte[] worldBytes = [0x01, 0x02, 0x03, 0x04];
            File.WriteAllBytes(worldPath, worldBytes);
            string sidecar = worldPath + LegacyTerramapFileCleanup.NoteSidecarSuffix;
            string backup = worldPath + LegacyTerramapFileCleanup.NoteBackupSuffix;
            File.WriteAllText(sidecar, "old notes");
            File.WriteAllText(backup, "old notes backup");
            string manifest = Path.Combine(directory, "legacy-export.markers.json");
            File.WriteAllText(manifest, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                world = new
                {
                    title = header.WorldName,
                    tilesWide = header.TilesWide,
                    tilesHigh = header.TilesHigh,
                },
                markers = Array.Empty<object>(),
            }));
            string wrongWorldManifest = Path.Combine(directory, "other-world.markers.json");
            File.WriteAllText(wrongWorldManifest, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                world = new { title = "not-this-world", tilesWide = 100, tilesHigh = 80 },
                markers = Array.Empty<object>(),
            }));
            string unrelated = Path.Combine(directory, "unrelated.markers.json");
            File.WriteAllText(unrelated, "not a terramap marker manifest");
            string nestedDirectory = Path.Combine(directory, "nested");
            Directory.CreateDirectory(nestedDirectory);
            string nestedManifest = Path.Combine(nestedDirectory, "nested.markers.json");
            File.WriteAllText(nestedManifest, File.ReadAllText(manifest));

            LegacyTerramapCleanupResult result = LegacyTerramapFileCleanup.CleanupForWorld(worldPath, header);
            Check(result.NoteSidecarsDeleted == 2 && result.MarkerManifestsDeleted == 1 &&
                  result.FailedDeletes == 0,
                "Stage 14 cleanup deletes both old note sidecars and the matching legacy marker manifest");
            Check(!File.Exists(sidecar) && !File.Exists(backup) && !File.Exists(manifest),
                "Stage 14 cleanup removes retired sidecars and matching legacy manifests");
            Check(File.Exists(wrongWorldManifest) && File.Exists(unrelated) && File.Exists(nestedManifest),
                "Stage 14 cleanup leaves other-world, malformed and nested marker files alone");
            Check(File.ReadAllBytes(worldPath).SequenceEqual(worldBytes),
                "Stage 14 cleanup never modifies the world file");

            string exportPath = Path.Combine(directory, "same-output.png");
            string defaultOldManifest = Path.ChangeExtension(exportPath, ".markers.json");
            File.WriteAllText(defaultOldManifest, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                world = new
                {
                    title = header.WorldName,
                    tilesWide = header.TilesWide,
                    tilesHigh = header.TilesHigh,
                },
                markers = Array.Empty<object>(),
            }));
            Check(LegacyTerramapFileCleanup.DeleteLegacyMarkerManifestForOutput(exportPath, header) &&
                  !File.Exists(defaultOldManifest),
                "Stage 14 next export removes its same-stem legacy markers manifest");
            Check(!File.Exists(Path.Combine(directory, "same-output.report.json")) &&
                  !File.Exists(exportPath),
                "Stage 14 legacy manifest cleanup does not create image/report outputs");

            string oldReport = Path.ChangeExtension(exportPath, ".report.json");
            File.WriteAllText(oldReport, JsonSerializer.Serialize(new
            {
                schemaVersion = 1,
                tool = "Terramap stage 2",
                world = new
                {
                    title = header.WorldName,
                    tilesWide = header.TilesWide,
                    tilesHigh = header.TilesHigh,
                },
                image = new { fileName = Path.GetFileName(exportPath) },
            }));
            Check(LegacyTerramapFileCleanup.DeleteLegacyReportForOutput(exportPath, header) &&
                  !File.Exists(oldReport),
                "next default export removes its same-stem legacy report JSON");
            File.WriteAllText(oldReport, "not a Terramap report");
            Check(!LegacyTerramapFileCleanup.DeleteLegacyReportForOutput(exportPath, header) &&
                  File.Exists(oldReport),
                "legacy report cleanup leaves a non-Terramap JSON file alone");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void RunMinimapBuilderTests(string fixtureDirectory, string dataDirectory)
    {
        WorldDocument document = WorldFileReader.ReadFile(
            Path.Combine(fixtureDirectory, "v1.4.6.2.wld"), maxCachedChunks: 8192);
        TerraMapColorProfile profile = TerraMapColorProfile.Load(
            Path.Combine(dataDirectory, "terramap-1.4.5-color-profile.json"));
        var resolver = new TerraMapColorResolver(profile, document.Header, document.Tiles);
        WorldMinimapBitmap bitmap = WorldMinimapBuilder.Build(document, resolver, 64);
        Check(bitmap.Width == 64 && bitmap.Height == 18 &&
              bitmap.Bgra32.Length == 64 * 18 * 4,
            "minimap builder keeps the world aspect ratio with fixed BGRA size");
        (int x, int y)[] probes = [(0, 0), (31, 8), (63, 17)];
        bool bytesMatch = true;
        foreach ((int x, int y) in probes)
        {
            int tileX = (int)Math.Floor((x + 0.5) * document.Tiles.Width / bitmap.Width);
            int tileY = (int)Math.Floor((y + 0.5) * document.Tiles.Height / bitmap.Height);
            uint argb = resolver.GetColor(tileX, tileY);
            int offset = (y * bitmap.Width + x) * 4;
            bytesMatch &= bitmap.Bgra32[offset] == (byte)argb &&
                          bitmap.Bgra32[offset + 1] == (byte)(argb >> 8) &&
                          bitmap.Bgra32[offset + 2] == (byte)(argb >> 16) &&
                          bitmap.Bgra32[offset + 3] == (byte)(argb >> 24);
        }
        Check(bytesMatch, "minimap center samples use the same TerraMap dynamic colors");
        Check(WorldMinimapBuilder.Build(document, resolver, 64).Bgra32.SequenceEqual(bitmap.Bgra32),
            "minimap builder is deterministic");
    }

    private sealed class TestFailure(string message) : Exception(message);
}
