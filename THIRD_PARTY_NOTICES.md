# Third-party notices

Terramap's generated item/tile/wall names are derived from TEdit's public
`src/TEdit.Terraria/Data/items.json`, `tiles.json` and `walls.json` files at
commit `543a84f71f79848b0d6e167afb0e0ed48a117f47`
(<https://github.com/TEdit/Terraria-Map-Editor>). The earlier TEdit palette v3
was removed in Stage7A; the sole terrain colors now come from the TerraMap
profile below. `tile-color-table.json` retains names, marker/legend metadata
and TerraMap option0 presentation fields only.

TEdit is subject to the Microsoft Public License (MS-PL). A copy of the license
is included at `docs/licenses/TEdit-MS-PL.txt`. The derived JSON files contain
only the facts needed by Terramap (ids, names, colors); no TEdit source code or
game binary is included or required.

Terramap's runtime also uses the SkiaSharp NuGet package, which carries its own
licenses and notices.

## TerraMap dynamic color rules (阶段 7A)

`data/terramap-1.4.5-color-profile.json` and `TerraMapColorResolver` (the
sole, always-on terrain color style) are derived from
TerraMap/terramap.github.io at commit `19ef83a77235291f3be29839aac5a1727bf17766`
(package 0.1.13). The inspected files are `src/MapHelper.ts`,
`src/lib/tileMapColor.ts`, `src/lib/mapRenderer.ts`, `src/lib/paintColors.ts`
and `src/walls.ts`. The repository root LICENSE is MIT,
Copyright (c) 2015 Jason Coon, reproduced at
`docs/licenses/TerraMap-MIT.txt`. The repository's `package.json` declares
"ISC" instead; this project follows the MIT LICENSE text and records the
discrepancy. TEdit MapColors.xml at commit
`543a84f71f79848b0d6e167afb0e0ed48a117f47` remains under MS-PL and is used
for comparison/provenance; the existing `docs/licenses/TEdit-MS-PL.txt`
notice stays in force. TerraMap's `MapHelper.ts` says its colors were
decompiled from Terraria; no game art or binaries are distributed here.

## MonoGame XNB texture reading (阶段 7B)

Terramap references MonoGame.Framework.DesktopGL 3.8.6.1 (NuGet; MS-PL) to
decode locally installed Terraria XNB texture sheets. The decoder bridge
follows TEdit.TexturePacks' MS-PL `XnbTextureReader`. The NuGet dependency
graph also brings MonoGame.Library.SDL 2.32.10.2 (zlib), MonoGame.Library.OpenAL
1.24.3.4 (BSD-3-Clause) and NVorbis 0.10.4 (MIT); license copies are
`docs/licenses/MonoGame-MS-PL.txt`, `MonoGame-Library-SDL-zlib.txt`,
`MonoGame-Library-OpenAL-BSD-3-Clause.txt` and `NVorbis-MIT.txt`.
No Terraria texture sheet or game binary is packaged; textures are read only
from the user's own installation at runtime. Terraria and its textures are
the property of Re-Logic and its licensors.

## terramap.cc texture-mode behavior reference (阶段 7B quality pass)

On 2026-12-24 the publicly served terramap.cc/zh-cn textureLoader and
viewerTextureViewport bundles were inspected as the behavioral reference for
the texture-quality pass: tile same/blend and shape framing, wall seams,
texture anchors, slope clipping, paint tint, echo alpha, liquid sprites and
tree decorations. Their embedded metadata source string cites
TEdit/Terraria-Map-Editor at commit
`6ed49c5ec17791d3d8b723d7f89caa738480f61e` (MS-PL); the numeric framing tables
(no pixels) are kept in `data/tile-texture-metadata.json`. The site bundle and
its code are not redistributed, and no separate license grant for that public
site bundle was stated in the fetched page; this notice records the reference
and source provenance rather than asserting an additional license.

## Pinyin sort keys (Stage 11)

`data/tile-name-pinyin-zh.json` contains generated tone-less Hanyu Pinyin sort
keys for the existing Chinese tile names. The keys were generated from
`data/tile-names-zh.json` with pypinyin 0.56.0 (<https://github.com/mozillazg/python-pinyin>,
MIT License, Copyright (c) 2016 mozillazg). pypinyin is a generation-time tool
only; it is not a runtime dependency. The license text is included at
`docs/licenses/pypinyin-MIT.txt`. The JSON contains only derived sort keys, no
pypinyin source code or dictionary payload.

## Embedded UI font

The WPF desktop shell embeds the unmodified font `KingHwaOldSong.ttf`
(京華老宋体 v3.0) as a WPF Resource for Chinese interface text. Its metadata
copyright is `Font © Copyright 2022 TerryWang.All rights reserved.`; its
OS/2 `fsType` is `0x0000` (Installable) and WPF reports
`GlyphTypeface.EmbeddingRights = Installable`. The font data has no
`LicenseDescription` value and no separate license text was found beside the
original file. The project owner confirmed this embedded use poses no known
copyright dispute. See `docs/licenses/KingHwaOldSong-NOTICE.txt` for the file
hash, metadata and redistribution note; the font must not be redistributed as
a standalone file.
