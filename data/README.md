# Terramap data tables

These are replaceable JSON data files loaded at export start. Terrain colors are always resolved by `TerraMapColorResolver` from `terramap-1.4.5-color-profile.json`; **TerraMap 1.4.5 full dynamic map color is the only color style and the default**. `tile-color-table.json` now carries names plus ItemMarker palette and legacy legend presentation metadata (and TerraMap option0 compatibility fields); it does not choose the terrain colors drawn by any renderer. From stage 14 the static PNG is terrain-only and no longer draws marker overlays, a legend band, legend text or an ore-choice note.

`tile-color-table.json` colors use **`#AARRGGBB`**. Names and TEdit reference data remain attributed to TEdit at commit `543a84f71f79848b0d6e167afb0e0ed48a117f47` (repository <https://github.com/TEdit/Terraria-Map-Editor>), MS-PL; see `THIRD_PARTY_NOTICES.md`.

| File | Contents |
|---|---|
| `item-catalog.json` | 6,170 item id → display-name entries (`items: [{id,name}]`) |
| `tile-color-table.json` | TerraMap-derived presentation metadata: tile/wall names + option0 colors, marker/legend/fallback, compatibility sky/liquid fields; terrain colors are NOT read from here |
| `terramap-1.4.5-color-profile.json` | **the only terrain color source**: full TerraMap 1.4.5 dynamic profile — tile option arrays, wall options, wall fallbacks, liquids and 32 paint colors (`#RRGGBB`) |
| `tile-texture-metadata.json` | Stage7B texture framing schema v2 from terramap.cc/TEdit: 742 explicit tile properties, auto-connect rules, wall/gemspark frames and anchors (no pixels) |
| `tile-names-zh.json` | Chinese display names for all 754 tile ids (accepted names + TEdit + reviewed additions) |
| `tile-name-pinyin-zh.json` | Stage 11 generated tone-less Hanyu Pinyin sort keys for all 754 Chinese tile names (pypinyin 0.56.0, generation-time only; MIT notice included) |
| `object-names-zh.json` | Chinese names for all 367 wall ids, 20 ore names and 153 chest-item display labels |
| `item-names-zh.json` | 6,170 Chinese item names keyed by ItemId (official 1.4.6.2 localization plus five reviewed placeholders) |
| `tile-style-names-zh.json` | Stage 9 limited U/V names: doors (10/11), chandeliers (34), statues (105); 653 frame keys |
| `biome-evidence.json` | 阶段 8 nearby-environment evidence: schema v2, Wiki 169×124 scan box, 15 categories, per-category thresholds, modifiers and approximate flags |
| `ore-catalog.json` | 20 ore tile id → name/key marker ARGB definitions |

## `item-catalog.json`

```text
schemaVersion, catalogId, source, gameVersions[], worldFileVersions[],
items: [{ id, name }]
```

`id` must be unique and non-negative; `name` must be non-empty. The Chinese GUI
catalog is the separate `item-names-zh.json`; its unknown-id fallback is
`物品 #id`. This English catalog remains the stable source key and CLI-facing
name table. It is TEdit's item-name data restricted
to the `id` and `name` fields. It declares game version 1.4.6.2 / world file
version 329, which is the version for which it was generated.

## `tile-color-table.json`

```text
schemaVersion, paletteId, approximate, source, gameVersions[], worldFileVersions[],
tiles: [{ id, name, argb }],
walls: [{ id, name, argb }],
liquids: [{ kind, argb }],
sky: [{ depth, argb }],
markers: { ... },
legend: { ... },
fallback: { tileArgb, wallArgb, liquidArgb, skyArgb }
```

This file is now the **presentation table** for the sole TerraMap style, not a terrain palette. `paletteId = terramap-1.4.5-dynamic`. Tile/wall names are retained; tile and wall `argb` values are TerraMap 1.4.5 option0 only for legend swatches/compatibility. The terrain renderer ignores those flat colors and always calls `TerraMapColorResolver`, so frame options, neighbor rules, paint, echo and dynamic layers all remain active.

- Tile/wall names originate from TEdit public data (MS-PL, commit in the attribution above); TerraMap-derived first colors replace the removed TEdit palette v3 values.
- `liquids` are TerraMap's four opaque liquid colors.
- `sky` is a neutral two-stop compatibility placeholder (`#FF000000`) and is unused by terrain rendering; TerraMap layer colors are authoritative.
- `markers`, `legend` and `fallback` describe marker shapes/radii and missing-value presentation and remain compatibility data. Stage 14 no longer uses legend or marker presentation while drawing the static PNG; the ItemLocator data layer still uses marker palettes. They are not terrain color choices.
- The former palette id `tedit-map-colors-1.4.6.2-approx-v3` and all its snow/ice/liquid/sky overrides have been removed. `--colors` still swaps this presentation JSON for CLI exports but does not change the TerraMap terrain rule set.

## `terramap-1.4.5-color-profile.json`

```text
schemaVersion, styleId, displayName, source, terramapCommit, teditCommit,
terramapVersion, notes,
tileColors: [[ "#RRGGBB" | null, ... ], ...]  # 754 ids, up to 13 options
wallColors: [[ "#RRGGBB" | null, ... ], ...]  # 367 ids
wallFallbackColors: [ "#RRGGBB" | null, ... ] # 367 ids
liquidColors: [#RRGGBB x4: water, lava, honey, shimmer]
paintColors: [#RRGGBB x32, indexed by paint id]
```

`styleId = terramap-1.4.5-dynamic`. This is **not** a flat `TileColorTable` replacement: `TerraMapColorProfile` supplies option arrays; `TerraMapColorResolver` always implements TerraMap 1.4.5 frame/context selection, tile/wall paint hue blending, echo blending, special cases and layer backgrounds in the GUI, export and viewport. There is no palette selector and no `--terramap-colors` switch; the former v3 default path was removed.

Source snapshot: TerraMap/terramap.github.io `main`
`19ef83a77235291f3be29839aac5a1727bf17766` (package 0.1.13), MIT license in the repository `LICENSE` (package.json says ISC; see `docs/licenses/TerraMap-MIT.txt` and `THIRD_PARTY_NOTICES.md`). `wallFallbackColors` stores corrected RGB by parsing `#RRGGBB` channels properly; TerraMap's upstream `walls.ts` snapshot channel shift is **not** reproduced. It is only used when the base `wallColors` entry is missing or black. TEdit MapColors was used for comparison and provenance (MS-PL notice kept).

## `tile-texture-metadata.json`

```text
schemaVersion=2, source, license, notes, tileCount=754,
tiles: { "<id>": { isFramed, isSolid, canBlend, isStone, isGrass, mergeWith?,
                    largeFrameType?, textureGrid: [w,h], frameGap: [gw,gh],
                    frameAnchors?: { "u,v": "Left|Right|Top|Bottom" },
                    textureWrap?: { axis, offsetIncrement, wrapThreshold, conditionalV? } } },
rules: { baseRules, blendRules, grassRules },   // 3 × 16 same/blend/strict buckets
mergeValidation: int[22][16], wallFrames: int[20][8], wallLargeFrames,
gemsparkFrames, gemsparkTileIds, wallTruncatingTileIds
```

Stage7B quality update source: the terramap.cc zh-cn `textureLoader` bundle observed
on 2026-12-24 (bundle source field: TEdit/Terraria-Map-Editor commit
`6ed49c5ec17791d3d8b723d7f89caa738480f61e`, MS-PL). It has 742 explicit tile rows
for ids 0..753 and defaults the remaining ids to 16×16 frame cells with 2px gaps.
The output includes the site's same/blend/grass selection tables, neighbor
`mergeValidation`, wall seam frames and tile/wall/gemspark large-frame tables;
there are no game pixels. The GUI uses world `FrameImportant` + stored FrameU/V
(plus wrap, special UV and frameAnchors) for importance tiles; unframed tiles use
the `P` same/blend or gemspark `I` rules instead of drawing `(0,0)`. Walls use the
20-mask 32×32 seam frame on a 2×2 tile basis. Tree tile 5 decorations reference
`Tree_Tops_0`/`Tree_Branches_0`. Texture files are never copied into this repo or
artifacts. See `docs/stage-7b.md` for the full algorithm/validation and fallback.

## `tile-names-zh.json`

```text
schemaVersion, locale, note, tiles: { "<tileId>": "中文显示名", ... }
```

Stage 9 display names for all 754 tile ids. This file does not change palette
colors or scanning; the stable English `name` in `tile-color-table.json` is
still the source identifier. The accepted 208 Terramap names are preserved;
424 previously missing ids use TEdit 1.4.6.2 zh-Hans tile names at commit
`543a84f71f79848b0d6e167afb0e0ed48a117f47`; 122 ids absent there use the
reviewed Terramap names recorded by `tools/generate_stage9_name_tables.py`.
Unlisted ids fall back to `图格 #id` in the GUI. TEdit-derived names are not
claimed to be official game localization; the file's `source`/`note` record
the mix.

## `biome-evidence.json`

```text
schemaVersion: 2,
window: { left, right, above, below },             // 84, 84, 62, 61 → 169×124
source: { title, revision, revisionTimestamp, gameVersion, url },
note,
categories: [{
  key, name, tileIds[], threshold, approximate, fallback, note,
  adjustment?: { opposingTileIds[], opposingPenalty, sunflowerTileId, sunflowerPenalty, skyblockThreshold }
}]
```

`NearbyBiomeCatalog.Classify` votes only **active foreground TileIds** in a
box plus 84 tiles left/right, 62 above and 61 below the hovered tile
(169×124 = 20,956 cells). Rendered colors, walls, liquids, sky and tile names
do not vote. Evidence sets may overlap (a Purple Ice tile counts toward both
Snow and Corruption); multiple compatible categories may match. Each match
contains its count and effective threshold. `forest` is the fallback when no
other category qualifies; it is not a count threshold.

The current catalog follows **Terraria Wiki, Biomes § Biome existence
requirements**, revision 1037454 (2026-11-06), whose source refs are game
1.4.5.8. It is a Wiki/source-code summary, not a vendor-published official
spec. It records categorical thresholds (Snow 1500, Desert 1500, Corruption
300, Crimson 300, Hallow 125, Jungle 140, Glowing Mushroom 100, Dungeon 250),
the sunflower/opposing-tile adjustments that are implemented, and the
Skyblock 300 thresholds for Snow/Desert. `approximate=true` marks categories
without a usable official numeric rule or where official wall/depth/Ocean
conditions are only proxied from the hover cell. The catalog is still a
nearby-environment estimate around the hovered tile, not a claim about the
actual player's biome. The M3 65×65 calibration is historical and no longer
describes the current schema.

## `object-names-zh.json`

```text
schemaVersion, locale, note, walls: { "<id>": "中文墙名", ... },
ores: { "English ore name": "中文矿名", ... },
chests: { "English chest label": "中文箱名", ... }
```

`DisplayNameCatalog` supplies Chinese display labels without replacing the
stable English names in `tile-color-table.json`, `ore-catalog.json` and
`item-catalog.json`. Stage 9 covers all 367 wall ids: the accepted 68 names
are preserved, 232 use TEdit 1.4.6.2 zh-Hans wall names, 44 inherit the
matching localized placement-item name, and 23 missing natural/unused wall
variants are reviewed Terramap names in the generator. The table retains all
20 ore-catalog names and 153 chest-item labels ending in `Chest` (including
`Chest` → 箱子 and `Gold Chest` → 金箱). Unknown walls fall back to `墙 #id`;
unknown ore labels fall back to `矿石`; a custom chest label containing
Chinese stays intact and an untranslated ASCII-only label is shown as `箱子`.

## `item-names-zh.json`

```text
schemaVersion, locale, source, note,
items: { "<ItemId>": "中文物品名", ... }
```

`ItemNameCatalog` loads all 6,170 ids from `item-catalog.json`. 6,165 names
come from the 1.4.6.2 zh-Hans `ItemName` entries (the same values present in
TEdit's localization); ids 3705, 3706, 3853, 5013 and 6143 have no localized
name in the game data and use explicit reviewed placeholder names. Unknown
ids fall back to `物品 #id`. Item icons still come from the user's installed
Terraria when available; their absence does not remove the name/quantity.

## `tile-style-names-zh.json`

```text
schemaVersion, locale, source, note,
styles: { "<tileId>": { "<frameU>,<frameV>": "有限样式的显示名", ... } }
```

Stage 9 limits this table to door tile ids 10/11 (closed/open), chandelier 34
(亮/灭), and statue 105: 653 exact U/V keys derived from TEdit's `tiles.json`
frame list at commit `543a84f71f79848b0d6e167afb0e0ed48a117f47`. Chinese frame
names come from the same TEdit item names; six names without an item match
are explicitly reviewed in the generator. Unknown U/V deliberately falls
back to the type-level tile name. This is not a full furniture-style map and
does not include TileEntity item frames, racks or inventories.

## `ore-catalog.json`

```text
schemaVersion, catalogId, source, gameVersions[], worldFileVersions[],
ores: [{ tileId, name, key, argb }]
```

Tile ids come from TEdit tile names ending in `" Ore"` (20 kinds in 1.4.6.2).
The ARGB colors are Terramap-generated high-saturation marker hues (not terrain
colors) so ore types are distinguishable on the map. Tile 28 (pot) is rejected
as an ore. This table controls **local tile scan** hits only; the world-level
`worldOreChoice` is produced by `IOreWorldPolicy` and is `Unconfirmed` in stage 2.

## Regenerating

With a TEdit source checkout:

```powershell
python tools/generate_data_tables.py --tedit-src C:\path\to\Terraria-Map-Editor --out data
python tools/generate_stage9_name_tables.py --out data --tedit-data C:\path\to\Terraria-Map-Editor\src\TEdit.Terraria\Data
```

The Stage 9 generator reads only TEdit names/ids/keys and U/V coordinates (no
image bytes), preserves the accepted 208 tile and 68 wall names, and writes
the four `*-names-zh.json` tables above. Its review maps are auditable in the
same script.

Since Stage7A final this script only rewrites `item-catalog.json` and
`ore-catalog.json` (TEdit names plus Terramap marker hues). It no longer
writes `tile-color-table.json` or any terrain color palette; that former
generator/v3 palette was removed. `terramap-1.4.5-color-profile.json` and the
presentation table are TerraMap-derived inputs with their own source metadata.
