using System.Text;
using Terramap.Core.Model;

namespace Terramap.Core.Parser;

/// <summary>
/// Reads desktop .wld files in world-format versions 194 through 329.
/// Only BinaryReader is used for binary primitives; no unsafe code, native
/// calls, or game executables are involved.
/// </summary>
public static class WorldFileReader
{
    private const uint ConsoleCompressedMagic = 0x01AA227E;
    private const int MaxTileCells = 400_000_000;
    private const int PointerTableOffset = 26;

    public static WorldDocument ReadFile(
        string path,
        int maxCachedChunks = ChunkedTileStore.DefaultMaxCachedChunks)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        string fullPath = Path.GetFullPath(path);
        var file = new FileInfo(fullPath);
        if (!file.Exists)
            throw new FileNotFoundException("World file was not found.", fullPath);

        byte[] bytes = File.ReadAllBytes(fullPath);
        var source = new WorldSourceInfo(fullPath, file.Length, file.LastWriteTimeUtc);
        return ReadCore(bytes, source, maxCachedChunks);
    }

    public static WorldDocument Read(
        byte[] data,
        int maxCachedChunks = ChunkedTileStore.DefaultMaxCachedChunks)
    {
        ArgumentNullException.ThrowIfNull(data);
        return ReadCore(data, new WorldSourceInfo(null, data.LongLength, null), maxCachedChunks);
    }

    private static WorldDocument ReadCore(byte[] data, WorldSourceInfo source, int maxCachedChunks)
    {
        if (data.Length < 4)
        {
            throw new WorldFormatException(
                data.Length,
                null,
                "FileHeader",
                "file is truncated before the world format version",
                $"{data.Length} byte(s) available");
        }

        using var fileStream = new MemoryStream(data, writable: false);
        using var topReader = new BinaryReader(fileStream, Encoding.UTF8, leaveOpen: true);
        uint version = topReader.ReadUInt32();

        if (version == ConsoleCompressedMagic)
        {
            throw new WorldFormatException(
                0,
                null,
                "FileHeader",
                "compressed console world containers are not supported",
                "the first dword is 0x01AA227E; supply a desktop .wld file");
        }

        if (!WorldVersionProfile.IsSupported(version))
        {
            throw new UnsupportedWorldVersionException(
                version,
                0,
                $"world file version {version} is outside the implemented range");
        }

        var profile = WorldVersionProfile.ForSupported(version);

        try
        {
            byte[] magicBytes = ReadExact(topReader, 7, version, "FileHeader", "header magic");
            string magic = Encoding.ASCII.GetString(magicBytes);
            if (magic is not ("relogic" or "xindong"))
            {
                throw Error(4, version, "FileHeader", "invalid header magic",
                    $"expected relogic or xindong, found {Quote(magic)}");
            }

            bool isChineseHeader = magic == "xindong";

            long fileTypeOffset = fileStream.Position;
            byte fileType = topReader.ReadByte();
            if (fileType != 2)
            {
                throw Error(fileTypeOffset, version, "FileHeader", "not a world file",
                    $"file type byte is {fileType}; expected 2 (World)");
            }

            uint revision = topReader.ReadUInt32();
            ulong headerFlags = topReader.ReadUInt64();
            bool isFavorite = (headerFlags & 1UL) != 0;

            long sectionCountOffset = fileStream.Position;
            short sectionCount = topReader.ReadInt16();
            if (sectionCount <= 0 || sectionCount > 64)
            {
                throw Error(sectionCountOffset, version, "FileHeader", "invalid section count",
                    $"the file declares {sectionCount} section pointer(s)");
            }

            if (sectionCount < profile.ActivePointerCount)
            {
                throw Error(sectionCountOffset, version, "FileHeader", "section count is too small",
                    $"need {profile.ActivePointerCount} active boundary pointers for v{version}, found {sectionCount}");
            }

            int[] rawPointers = new int[sectionCount];
            for (int i = 0; i < sectionCount; i++)
            {
                rawPointers[i] = topReader.ReadInt32();
            }

            long frameCountOffset = fileStream.Position;
            short frameBitCount = topReader.ReadInt16();
            if (frameBitCount < 0)
            {
                throw Error(frameCountOffset, version, "FileHeader", "negative tile-frame bit count",
                    $"declared bit count is {frameBitCount}");
            }

            int frameByteCount = (frameBitCount + 7) / 8;
            byte[] frameBytes = ReadExact(topReader, frameByteCount, version, "FileHeader", "tile-frame importance bits");
            long headerEndOffset = fileStream.Position;
            bool[] frameImportant = DecodeFrameBits(frameBytes, frameBitCount);

            var directory = BuildDirectory(
                version,
                profile,
                rawPointers,
                pointerTableOffset: PointerTableOffset,
                sectionCountOffset,
                headerEndOffset,
                data.Length);

            var rawHeader = new RawHeader(data.AsSpan(0, (int)headerEndOffset));
            var header = ParseHeaderFlags(data, directory[WorldSectionKind.HeaderFlags], profile, revision, isFavorite, magic, isChineseHeader);
            header.FrameImportant = frameImportant;

            var tiles = ParseTiles(data, directory[WorldSectionKind.Tiles], profile, frameImportant,
                header.TilesWide, header.TilesHigh, maxCachedChunks);
            var chests = ParseChests(data, directory[WorldSectionKind.Chests], profile);
            var signs = ParseSigns(data, directory[WorldSectionKind.Signs], profile);
            var (npcs, mobs, shimmeredTownNpcIds) = ParseNpcs(data, directory[WorldSectionKind.Npcs], profile);
            ValidateFooter(data, directory[WorldSectionKind.Footer], profile, header);

            return new WorldDocument(
                rawHeader,
                header,
                directory,
                tiles,
                Array.AsReadOnly(chests),
                Array.AsReadOnly(signs),
                Array.AsReadOnly(npcs),
                Array.AsReadOnly(mobs),
                Array.AsReadOnly(shimmeredTownNpcIds),
                source);
        }
        catch (EndOfStreamException exception)
        {
            throw new WorldFormatException(
                fileStream.Position,
                version,
                "FileHeader",
                "unexpected end of file while reading the header directory",
                null,
                exception);
        }
    }

    private static SectionDirectory BuildDirectory(
        uint version,
        WorldVersionProfile profile,
        int[] pointers,
        int pointerTableOffset,
        long sectionCountOffset,
        long headerEndOffset,
        int fileLength)
    {
        int active = profile.ActivePointerCount;
        if (pointers.Length < active)
        {
            throw Error(sectionCountOffset, version, "FileHeader", "section count is too small",
                $"need {active} active boundary pointers for v{version}, found {pointers.Length}");
        }

        if (pointers[0] != headerEndOffset)
        {
            throw Error(pointerTableOffset, version, "FileHeader", "pointer[0] does not terminate the file header",
                $"pointer[0]={pointers[0]}, parsed header ends at {headerEndOffset}");
        }

        for (int i = 1; i < active; i++)
        {
            long pointerOffset = pointerTableOffset + i * 4L;
            if (pointers[i] <= pointers[i - 1])
            {
                throw Error(pointerOffset, version, "FileHeader", "section pointers are not strictly increasing",
                    $"pointer[{i - 1}]={pointers[i - 1]}, pointer[{i}]={pointers[i]}");
            }

            if (pointers[i] < 0 || pointers[i] >= fileLength)
            {
                throw Error(pointerOffset, version, "FileHeader", "section pointer is out of bounds",
                    $"pointer[{i}]={pointers[i]} with file length {fileLength}");
            }
        }

        for (int i = active; i < pointers.Length; i++)
        {
            if (pointers[i] != 0)
            {
                throw Error(pointerTableOffset + i * 4L, version, "FileHeader", "unexpected trailing section pointer",
                    $"pointer[{i}]={pointers[i]} is outside the active pointer set for v{version}");
            }
        }

        var spans = new List<SectionSpan>
        {
            new(WorldSectionKind.FileHeader, 0, pointers[0]),
            new(WorldSectionKind.HeaderFlags, pointers[0], pointers[1] - pointers[0]),
            new(WorldSectionKind.Tiles, pointers[1], pointers[2] - pointers[1]),
            new(WorldSectionKind.Chests, pointers[2], pointers[3] - pointers[2]),
            new(WorldSectionKind.Signs, pointers[3], pointers[4] - pointers[3]),
            new(WorldSectionKind.Npcs, pointers[4], pointers[5] - pointers[4]),
            new(WorldSectionKind.TileEntities, pointers[5], pointers[6] - pointers[5]),
            new(WorldSectionKind.PressurePlates, pointers[6], pointers[7] - pointers[6]),
            new(WorldSectionKind.Rooms, pointers[7], pointers[8] - pointers[7]),
        };

        if (active >= 10)
            spans.Add(new(WorldSectionKind.Bestiary, pointers[8], pointers[9] - pointers[8]));
        if (active >= 11)
            spans.Add(new(WorldSectionKind.CreativePowers, pointers[9], pointers[10] - pointers[9]));

        int footerStart = pointers[active - 1];
        spans.Add(new(WorldSectionKind.Footer, footerStart, fileLength - footerStart));
        return new SectionDirectory(spans, pointers, active);
    }

    private static WorldHeader ParseHeaderFlags(
        byte[] data,
        SectionSpan span,
        WorldVersionProfile profile,
        uint revision,
        bool isFavorite,
        string magic,
        bool isChineseHeader)
    {
        uint version = profile.Version;
        using var section = new SectionReader(data, span, version);
        var reader = section.Reader;

        try
        {
            string name = ReadString(section, "world name");
            string seed = string.Empty;
            ulong worldGeneratorVersion = 0;

            if (version >= 179)
            {
                seed = version == 179
                    ? reader.ReadInt32().ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : ReadString(section, "seed");
                worldGeneratorVersion = reader.ReadUInt64();
            }

            Guid worldGuid = version >= 181
                ? new Guid(section.ReadBytes(16, "world GUID"))
                : Guid.NewGuid();

            int worldId = reader.ReadInt32();
            int leftWorld = reader.ReadInt32();
            int rightWorld = reader.ReadInt32();
            int topWorld = reader.ReadInt32();
            int bottomWorld = reader.ReadInt32();
            long dimensionsOffset = section.AbsolutePosition;
            int tilesHigh = reader.ReadInt32();
            int tilesWide = reader.ReadInt32();

            if (tilesWide <= 0 || tilesHigh <= 0)
            {
                throw Error(dimensionsOffset, version, "HeaderFlags", "invalid world dimensions",
                    $"width={tilesWide}, height={tilesHigh}");
            }

            if ((long)tilesWide * tilesHigh > MaxTileCells)
            {
                throw Error(dimensionsOffset, version, "HeaderFlags", "world dimensions exceed the current tile store limit",
                    $"width={tilesWide}, height={tilesHigh}, limit={MaxTileCells} tiles");
            }

            int gameMode;
            WorldSeedFlags seedFlags = WorldSeedFlags.None;
            if (version >= 209)
            {
                gameMode = reader.ReadInt32();
                if (version >= 222 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.DrunkWorld;
                if (version >= 227 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.GoodWorld;
                if (version >= 238 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.TenthAnniversaryWorld;
                if (version >= 239 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.DontStarveWorld;
                if (version >= 241 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.NotTheBeesWorld;
                if (version >= 249 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.RemixWorld;
                if (version >= 266 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.NoTrapsWorld;

                bool zenithWorld = version < 267
                    ? seedFlags.HasFlag(WorldSeedFlags.RemixWorld) && seedFlags.HasFlag(WorldSeedFlags.DrunkWorld)
                    : reader.ReadBoolean();
                if (zenithWorld) seedFlags |= WorldSeedFlags.ZenithWorld;

                if (version >= 302 && reader.ReadBoolean()) seedFlags |= WorldSeedFlags.SkyblockWorld;
            }
            else if (version == 208)
            {
                gameMode = reader.ReadBoolean() ? 2 : 0;
            }
            else if (version >= 112)
            {
                gameMode = reader.ReadBoolean() ? 1 : 0;
            }
            else
            {
                gameMode = 0;
            }

            long creationTimeRaw = reader.ReadInt64(); // present since v141, so in every supported version
            long? lastPlayedRaw = version >= 284 ? reader.ReadInt64() : null;

            reader.ReadByte(); // moon type
            for (int i = 0; i < 3; i++) reader.ReadInt32(); // tree x positions
            for (int i = 0; i < 4; i++) reader.ReadInt32(); // tree style variants
            for (int i = 0; i < 3; i++) reader.ReadInt32(); // cave-back x positions
            for (int i = 0; i < 4; i++) reader.ReadInt32(); // cave-back style variants
            for (int i = 0; i < 3; i++) reader.ReadInt32(); // ice / jungle / hell back styles

            int spawnX = reader.ReadInt32();
            int spawnY = reader.ReadInt32();
            double worldSurfaceY = reader.ReadDouble(); // ground level
            double rockLayerY = reader.ReadDouble(); // rock level
            reader.ReadDouble(); // time
            reader.ReadBoolean(); // daytime
            reader.ReadInt32(); // moon phase
            reader.ReadBoolean(); // blood moon
            reader.ReadBoolean(); // eclipse
            reader.ReadInt32(); // dungeon x
            reader.ReadInt32(); // dungeon y

            bool isCrimson = reader.ReadBoolean();

            // Downed bosses and world progress. We need to consume these to reach HardMode.
            bool[] earlyProgress = new bool[10];
            for (int i = 0; i < earlyProgress.Length; i++) earlyProgress[i] = reader.ReadBoolean();
            bool downedSlimeKing = version >= 118 && reader.ReadBoolean();
            bool savedGoblin = reader.ReadBoolean();
            bool savedWizard = reader.ReadBoolean();
            bool savedMechanic = reader.ReadBoolean();
            bool downedGoblins = reader.ReadBoolean();
            bool downedClown = reader.ReadBoolean();
            bool downedFrost = reader.ReadBoolean();
            bool downedPirates = reader.ReadBoolean();
            reader.ReadBoolean(); // ShadowOrbSmashed
            reader.ReadBoolean(); // SpawnMeteor
            reader.ReadByte(); // ShadowOrbCount
            reader.ReadInt32(); // AltarCount
            bool isHardMode = reader.ReadBoolean();
            double hellLayerY = ((tilesHigh - 230) - worldSurfaceY) / 6.0;
            hellLayerY = hellLayerY * 6.0 + worldSurfaceY - 5.0;

            return new WorldHeader
            {
                FileVersion = version,
                FileRevision = revision,
                IsFavorite = isFavorite,
                HeaderMagic = magic,
                IsChineseHeader = isChineseHeader,
                WorldName = name,
                Seed = seed,
                WorldGeneratorVersion = worldGeneratorVersion,
                WorldGuid = worldGuid,
                WorldId = worldId,
                LeftWorld = leftWorld,
                RightWorld = rightWorld,
                TopWorld = topWorld,
                BottomWorld = bottomWorld,
                TilesWide = tilesWide,
                TilesHigh = tilesHigh,
                SpawnX = spawnX,
                SpawnY = spawnY,
                WorldSurfaceY = worldSurfaceY,
                RockLayerY = rockLayerY,
                HellLayerY = hellLayerY,
                GameMode = gameMode,
                IsCrimson = isCrimson,
                IsHardMode = isHardMode,
                Progress = new WorldProgress
                {
                    DownedBoss1 = earlyProgress[0],
                    DownedBoss2 = earlyProgress[1],
                    DownedBoss3 = earlyProgress[2],
                    DownedQueenBee = earlyProgress[3],
                    DownedMechBoss1 = earlyProgress[4],
                    DownedMechBoss2 = earlyProgress[5],
                    DownedMechBoss3 = earlyProgress[6],
                    DownedMechBossAny = earlyProgress[7],
                    DownedPlantBoss = earlyProgress[8],
                    DownedGolem = earlyProgress[9],
                    DownedSlimeKing = downedSlimeKing,
                    SavedGoblin = savedGoblin,
                    SavedWizard = savedWizard,
                    SavedMechanic = savedMechanic,
                    DownedGoblins = downedGoblins,
                    DownedClown = downedClown,
                    DownedFrost = downedFrost,
                    DownedPirates = downedPirates,
                },
                SeedFlags = seedFlags,
                CreationTimeRaw = creationTimeRaw,
                LastPlayedRaw = lastPlayedRaw,
                KnownGameVersion = profile.KnownGameVersion,
            };
        }
        catch (EndOfStreamException exception)
        {
            throw new WorldFormatException(
                section.AbsolutePosition,
                version,
                span.Kind.ToString(),
                "unexpected end of section while reading the world header flags",
                null,
                exception);
        }
    }

    private static ChunkedTileStore ParseTiles(
        byte[] data,
        SectionSpan span,
        WorldVersionProfile profile,
        bool[] frameImportant,
        int width,
        int height,
        int maxCachedChunks)
    {
        uint version = profile.Version;
        using var section = new SectionReader(data, span, version);
        var reader = section.Reader;

        int chunkCountX = (width + TileChunk.Side - 1) / TileChunk.Side;
        int chunkCountY = (height + TileChunk.Side - 1) / TileChunk.Side;
        byte[][] compressedChunks = new byte[chunkCountX * chunkCountY][];

        for (int bandX = 0; bandX < chunkCountX; bandX++)
        {
            var band = new TileCell[chunkCountY][];
            for (int cy = 0; cy < chunkCountY; cy++)
                band[cy] = new TileCell[TileChunk.Side * TileChunk.Side];

            int firstX = bandX * TileChunk.Side;
            int lastX = Math.Min(width, firstX + TileChunk.Side);
            for (int x = firstX; x < lastX; x++)
            {
                int y = 0;
                while (y < height)
                {
                    if (section.Remaining == 0)
                    {
                        throw Error(
                            section.AbsolutePosition,
                            version,
                            span.Kind.ToString(),
                            "tile stream ended before all tiles were decoded",
                            $"at tile ({x},{y})");
                    }

                    TileCell cell;
                    int repeat;
                    try
                    {
                        cell = ReadTileCell(section, profile, frameImportant, out repeat);
                    }
                    catch (EndOfStreamException exception)
                    {
                        throw new WorldFormatException(
                            section.AbsolutePosition,
                            version,
                            span.Kind.ToString(),
                            "truncated tile record",
                            $"while decoding tile ({x},{y})",
                            exception);
                    }

                    long lastY = (long)y + repeat;
                    if (lastY >= height)
                    {
                        throw Error(
                            section.AbsolutePosition,
                            version,
                            span.Kind.ToString(),
                            "RLE run exceeds the column bounds",
                            $"tile ({x},{y}) repeats {repeat} time(s), reaching y={lastY}; height is {height}");
                    }

                    int localX = x & (TileChunk.Side - 1);
                    for (int fillY = y; fillY <= lastY; fillY++)
                    {
                        int cy = fillY >> 6;
                        int localY = fillY & (TileChunk.Side - 1);
                        band[cy][(localY << 6) | localX] = cell;
                    }

                    y = (int)lastY + 1;
                }
            }

            for (int cy = 0; cy < chunkCountY; cy++)
                compressedChunks[bandX + cy * chunkCountX] = ChunkCodec.Compress(band[cy]);
        }

        section.RequireAtEnd("tile data");
        return new ChunkedTileStore(width, height, chunkCountX, chunkCountY, compressedChunks, maxCachedChunks);
    }

    private static TileCell ReadTileCell(
        SectionReader section,
        WorldVersionProfile profile,
        bool[] frameImportant,
        out int repeat)
    {
        uint version = profile.Version;
        var reader = section.Reader;

        byte header1 = reader.ReadByte();
        byte header2 = 0;
        byte header3 = 0;
        byte header4 = 0;
        if ((header1 & 0x01) != 0) header2 = reader.ReadByte();
        if ((header2 & 0x01) != 0) header3 = reader.ReadByte();
        if (version >= 269 && (header3 & 0x01) != 0) header4 = reader.ReadByte();

        bool isActive = (header1 & 0x02) != 0;
        short frameU = -1;
        short frameV = -1;
        byte tilePaint = 0;
        byte wallPaint = 0;
        TileEffects effects = TileEffects.None;
        ushort tileId = 0;
        if (isActive)
        {
            if ((header1 & 0x20) != 0)
            {
                byte low = reader.ReadByte();
                byte high = reader.ReadByte();
                tileId = (ushort)(low | (high << 8));
            }
            else
            {
                tileId = reader.ReadByte();
            }

            bool isFramed = tileId < frameImportant.Length ? frameImportant[tileId] : true;
            if (isFramed)
            {
                frameU = reader.ReadInt16();
                frameV = reader.ReadInt16();
            }

            if ((header3 & 0x08) != 0)
                tilePaint = reader.ReadByte();
        }

        ushort wallId = 0;
        if ((header1 & 0x04) != 0)
        {
            wallId = reader.ReadByte();
            if ((header3 & 0x10) != 0)
                wallPaint = reader.ReadByte();
        }

        byte liquidAmount = 0;
        LiquidKind liquid = LiquidKind.None;
        byte liquidBits = (byte)((header1 & 0x18) >> 3);
        if (liquidBits != 0)
        {
            liquidAmount = reader.ReadByte();
            liquid = liquidBits switch
            {
                1 => LiquidKind.Water,
                2 => LiquidKind.Lava,
                3 => LiquidKind.Honey,
                _ => LiquidKind.None,
            };

            if (version >= 269 && (header3 & 0x80) != 0)
                liquid = LiquidKind.Shimmer;
        }

        TileFlags flags = isActive ? TileFlags.Active : TileFlags.None;
        byte shape = 0;
        if (header2 > 1)
        {
            if ((header2 & 0x02) != 0) flags |= TileFlags.WireRed;
            if ((header2 & 0x04) != 0) flags |= TileFlags.WireBlue;
            if ((header2 & 0x08) != 0) flags |= TileFlags.WireGreen;
            shape = (byte)((header2 & 0x70) >> 4);
        }

        if (header3 > 1)
        {
            if ((header3 & 0x02) != 0) flags |= TileFlags.Actuator;
            if ((header3 & 0x04) != 0) flags |= TileFlags.Inactive;
            if ((header3 & 0x20) != 0) flags |= TileFlags.WireYellow;

            if (version >= 222 && (header3 & 0x40) != 0)
            {
                // The high wall byte is stored after the low byte, paint and
                // liquid data. Its read position is part of the format.
                wallId = (ushort)((reader.ReadByte() << 8) | wallId);
            }
        }

        // header4 (1.4.4+) carries echo and coating flags. Echo is needed by
        // the optional TerraMap color rules; other bits stay transient.
        if ((header4 & 0x02) != 0) effects |= TileEffects.EchoBlock;
        if ((header4 & 0x04) != 0) effects |= TileEffects.EchoWall;

        byte rleStorageType = (byte)((header1 & 0xC0) >> 6);
        repeat = rleStorageType switch
        {
            0 => 0,
            1 => reader.ReadByte(),
            _ => reader.ReadInt16(), // type 3 is treated as Int16 by TEdit and Terraria
        };

        if (repeat < 0)
        {
            throw Error(section.AbsolutePosition, version, section.Span.Kind.ToString(), "negative RLE count",
                $"RLE storage type {rleStorageType} produced {repeat}");
        }

        return new TileCell
        {
            TileId = tileId,
            WallId = wallId,
            LiquidAmount = liquidAmount,
            Liquid = liquid,
            FrameU = frameU,
            FrameV = frameV,
            TilePaint = tilePaint,
            WallPaint = wallPaint,
            Shape = shape,
            Flags = flags,
            Effects = effects,
        };
    }

    private static Chest[] ParseChests(byte[] data, SectionSpan span, WorldVersionProfile profile)
    {
        uint version = profile.Version;
        using var section = new SectionReader(data, span, version);
        var reader = section.Reader;

        try
        {
            int totalChests = reader.ReadInt16();
            if (totalChests < 0)
                throw Error(section.AbsolutePosition - 2, version, span.Kind.ToString(), "negative chest count", $"count={totalChests}");

            int sharedMaxItems = 40;
            if (version < 294)
            {
                sharedMaxItems = reader.ReadInt16();
                if (sharedMaxItems < 0 || sharedMaxItems > 10_000)
                    throw Error(section.AbsolutePosition - 2, version, span.Kind.ToString(), "invalid chest capacity", $"maxItems={sharedMaxItems}");
            }

            var chests = new Chest[totalChests];
            for (int i = 0; i < totalChests; i++)
            {
                int chestX = reader.ReadInt32();
                int chestY = reader.ReadInt32();
                string name = ReadString(section, "chest name");

                int maxItems = version >= 294 ? reader.ReadInt32() : sharedMaxItems;
                if (maxItems < 0 || maxItems > 10_000)
                    throw Error(section.AbsolutePosition - 4, version, span.Kind.ToString(), "invalid chest capacity", $"maxItems={maxItems}");

                var items = new List<ChestItem>();
                for (int slot = 0; slot < maxItems; slot++)
                {
                    int stack = reader.ReadInt16();
                    if (stack < 0)
                        throw Error(section.AbsolutePosition - 2, version, span.Kind.ToString(), "negative item stack", $"slot={slot}, stack={stack}");

                    if (stack > 0)
                    {
                        int itemId = reader.ReadInt32();
                        byte prefix = reader.ReadByte();
                        items.Add(new ChestItem(slot, itemId, stack, prefix));
                    }
                }

                chests[i] = new Chest(chestX, chestY, name, maxItems, items);
            }

            section.RequireAtEnd("chest data");
            return chests;
        }
        catch (EndOfStreamException exception)
        {
            throw new WorldFormatException(
                section.AbsolutePosition,
                version,
                span.Kind.ToString(),
                "unexpected end of section while reading chests",
                null,
                exception);
        }
    }

    private static Sign[] ParseSigns(byte[] data, SectionSpan span, WorldVersionProfile profile)
    {
        uint version = profile.Version;
        using var section = new SectionReader(data, span, version);
        var reader = section.Reader;

        try
        {
            int totalSigns = reader.ReadInt16();
            if (totalSigns < 0)
                throw Error(section.AbsolutePosition - 2, version, span.Kind.ToString(), "negative sign count", $"count={totalSigns}");

            var signs = new Sign[totalSigns];
            for (int i = 0; i < totalSigns; i++)
            {
                string text = ReadString(section, "sign text");
                int x = reader.ReadInt32();
                int y = reader.ReadInt32();
                signs[i] = new Sign(x, y, text);
            }

            section.RequireAtEnd("sign data");
            return signs;
        }
        catch (EndOfStreamException exception)
        {
            throw new WorldFormatException(
                section.AbsolutePosition,
                version,
                span.Kind.ToString(),
                "unexpected end of section while reading signs",
                null,
                exception);
        }
    }

    private static (Npc[] Npcs, MobSpawn[] Mobs, int[] ShimmeredTownNpcIds) ParseNpcs(
        byte[] data,
        SectionSpan span,
        WorldVersionProfile profile)
    {
        uint version = profile.Version;
        using var section = new SectionReader(data, span, version);
        var reader = section.Reader;

        try
        {
            int[] shimmered = [];
            if (version >= 268)
            {
                int shimmerCount = reader.ReadInt32();
                if (shimmerCount < 0 || shimmerCount > 1_000_000)
                    throw Error(section.AbsolutePosition - 4, version, span.Kind.ToString(), "invalid shimmered-town NPC count", $"count={shimmerCount}");

                shimmered = new int[shimmerCount];
                for (int i = 0; i < shimmerCount; i++)
                    shimmered[i] = reader.ReadInt32();
            }

            var npcs = new List<Npc>();
            while (reader.ReadBoolean())
            {
                int spriteId = reader.ReadInt32(); // town NPCs have used int IDs since v190 (all supported versions)
                string displayName = ReadString(section, "NPC display name");
                float x = reader.ReadSingle();
                float y = reader.ReadSingle();
                bool isHomeless = reader.ReadBoolean();
                int homeX = reader.ReadInt32();
                int homeY = reader.ReadInt32();

                int? variation = null;
                if (version >= 213)
                {
                    byte variationBits = reader.ReadByte();
                    if ((variationBits & 1) != 0)
                        variation = reader.ReadInt32();
                }

                bool? homelessDespawn = version >= 315 ? reader.ReadBoolean() : null;
                npcs.Add(new Npc(spriteId, displayName, x, y, isHomeless, homeX, homeY, variation, homelessDespawn));
            }

            var mobs = new List<MobSpawn>();
            if (version >= 140)
            {
                while (reader.ReadBoolean())
                {
                    int spriteId = reader.ReadInt32(); // v190+ is within every supported version
                    float x = reader.ReadSingle();
                    float y = reader.ReadSingle();
                    mobs.Add(new MobSpawn(spriteId, x, y));
                }
            }

            section.RequireAtEnd("NPC data");
            return (npcs.ToArray(), mobs.ToArray(), shimmered);
        }
        catch (EndOfStreamException exception)
        {
            throw new WorldFormatException(
                section.AbsolutePosition,
                version,
                span.Kind.ToString(),
                "unexpected end of section while reading NPCs",
                null,
                exception);
        }
    }

    private static void ValidateFooter(byte[] data, SectionSpan span, WorldVersionProfile profile, WorldHeader header)
    {
        uint version = profile.Version;
        using var section = new SectionReader(data, span, version);
        var reader = section.Reader;

        try
        {
            long flagOffset = section.AbsolutePosition;
            if (!reader.ReadBoolean())
                throw Error(flagOffset, version, span.Kind.ToString(), "invalid footer flag", "the footer must start with true");

            long nameOffset = section.AbsolutePosition;
            string title = ReadString(section, "footer title");
            if (!string.Equals(title, header.WorldName, StringComparison.Ordinal))
                throw Error(nameOffset, version, span.Kind.ToString(), "footer title mismatch",
                    $"header='{header.WorldName}', footer='{title}'");

            long idOffset = section.AbsolutePosition;
            int worldId = reader.ReadInt32();
            if (worldId != header.WorldId)
                throw Error(idOffset, version, span.Kind.ToString(), "footer world ID mismatch",
                    $"header={header.WorldId}, footer={worldId}");

            section.RequireAtEnd("footer");
        }
        catch (EndOfStreamException exception)
        {
            throw new WorldFormatException(
                section.AbsolutePosition,
                version,
                span.Kind.ToString(),
                "unexpected end of section while reading the footer",
                null,
                exception);
        }
    }

    private static bool[] DecodeFrameBits(byte[] payload, int bitCount)
    {
        var result = new bool[bitCount];
        for (int i = 0; i < bitCount; i++)
            result[i] = (payload[i >> 3] & (1 << (i & 7))) != 0;
        return result;
    }

    private static string ReadString(SectionReader section, string field)
    {
        long stringOffset = section.AbsolutePosition;
        long length = 0;
        int shift = 0;
        bool finished = false;

        for (int i = 0; i < 5; i++)
        {
            if (section.Remaining < 1)
            {
                throw Error(
                    section.AbsolutePosition,
                    section.Version,
                    section.Span.Kind.ToString(),
                    $"truncated while reading the length of {field}");
            }

            byte b = section.Reader.ReadByte();
            length |= (long)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
            {
                finished = true;
                break;
            }

            shift += 7;
        }

        if (!finished || length < 0 || length > section.Remaining)
        {
            throw Error(
                stringOffset,
                section.Version,
                section.Span.Kind.ToString(),
                $"invalid length prefix for {field}",
                $"declared length={length}, remaining={section.Remaining}");
        }

        byte[] bytes = section.ReadBytes((int)length, field);
        return Encoding.UTF8.GetString(bytes);
    }

    private static byte[] ReadExact(BinaryReader reader, int count, uint version, string section, string what)
    {
        long position = reader.BaseStream.Position;
        if (count < 0 || reader.BaseStream.Length - position < count)
        {
            throw Error(position, version, section, $"truncated while reading {what}",
                $"need {count} byte(s), {reader.BaseStream.Length - position} available");
        }

        byte[] bytes = reader.ReadBytes(count);
        if (bytes.Length != count)
            throw Error(position, version, section, $"truncated while reading {what}");
        return bytes;
    }

    private static WorldFormatException Error(long offset, uint? version, string section, string rule, string? detail = null) =>
        new(offset, version, section, rule, detail);

    private static string Quote(string value) =>
        value.Any(c => c < 0x20 || c > 0x7E)
            ? $"0x{Convert.ToHexString(Encoding.ASCII.GetBytes(value))}"
            : $"'{value}'";
}
