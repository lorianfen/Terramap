#!/usr/bin/env python3
"""Build Terramap's non-terrain JSON tables from TEdit's public data files.

Usage:
    python tools/generate_data_tables.py --tedit-src <TEdit repository root> --out data

Stage7A final removed TEdit palette v3 and this script no longer writes
tile-color-table.json or any terrain colors. TerraMap 1.4.5 dynamic rules in
data/terramap-1.4.5-color-profile.json are the sole terrain color source.
This script only rebuilds item-catalog.json and ore-catalog.json (TEdit names
and Terramap marker hues); it leaves the TerraMap profile/presentation JSON alone.
"""

from __future__ import annotations

import argparse
import colorsys
import json
from pathlib import Path


TEDIT_COMMIT = "543a84f71f79848b0d6e167afb0e0ed48a117f47"
TEDIT_REPOSITORY = "https://github.com/TEdit/Terraria-Map-Editor"
TEDIT_DATA_DIR = "src/TEdit.Terraria/Data"

def load_json(path: Path):
    with path.open("r", encoding="utf-8-sig") as stream:
        return json.load(stream)


def tedit_rgba_to_argb(value: str) -> str:
    """Convert TEdit's '#RRGGBBAA' into Terramap's '#AARRGGBB' spelling."""
    raw = value.lstrip("#")
    if len(raw) != 8:
        raise ValueError(f"unexpected TEdit color: {value!r}")
    rgba = int(raw, 16)
    red = (rgba >> 24) & 0xFF
    green = (rgba >> 16) & 0xFF
    blue = (rgba >> 8) & 0xFF
    alpha = rgba & 0xFF
    return f"#{alpha:02X}{red:02X}{green:02X}{blue:02X}"


def hsv_marker_argb(index: int) -> str:
    """Spread marker hues around the wheel with the golden-angle sequence."""
    hue = (0.52 + index * 0.618033988749895) % 1.0
    red, green, blue = colorsys.hsv_to_rgb(hue, 0.82, 1.0)
    return "#FF{:02X}{:02X}{:02X}".format(
        round(red * 255), round(green * 255), round(blue * 255)
    )


def write_json(path: Path, value) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", encoding="utf-8", newline="\n") as stream:
        json.dump(value, stream, ensure_ascii=False, indent=2)
        stream.write("\n")


def build_item_catalog(tedit_root: Path) -> dict:
    source = tedit_root / TEDIT_DATA_DIR / "items.json"
    items = load_json(source)
    entries = sorted(
        ({"id": int(item["id"]), "name": str(item["name"])} for item in items),
        key=lambda item: item["id"],
    )
    return {
        "schemaVersion": 1,
        "catalogId": "tedit-items-1.4.6.2",
        "source": (
            f"TEdit {TEDIT_COMMIT[:7]} ({TEDIT_COMMIT}), {TEDIT_DATA_DIR}/items.json; "
            "only the id and name fields are retained."
        ),
        "gameVersions": ["1.4.6.2"],
        "worldFileVersions": [329],
        "items": entries,
    }


def build_ore_catalog(tedit_root: Path) -> dict:
    tiles = load_json(tedit_root / TEDIT_DATA_DIR / "tiles.json")
    ores = sorted(
        (tile for tile in tiles if str(tile.get("name", "")).endswith(" Ore")),
        key=lambda item: int(item["id"]),
    )
    if len(ores) != 20:
        raise ValueError(f"expected 20 ore tiles in the TEdit table, found {len(ores)}")

    entries = []
    for index, tile in enumerate(ores):
        name = str(tile["name"])
        key = name.removesuffix(" Ore").replace(" ", "")
        entries.append(
            {
                "tileId": int(tile["id"]),
                "name": name,
                "key": key,
                "argb": hsv_marker_argb(index),
            }
        )

    return {
        "schemaVersion": 1,
        "catalogId": "terramap-vanilla-ores-1.4.6.2",
        "source": (
            f"Tile ids/names selected from TEdit {TEDIT_COMMIT[:7]} "
            f"{TEDIT_DATA_DIR}/tiles.json (names ending in ' Ore'). Marker ARGB "
            "hues are Terramap-generated high-saturation approximations."
        ),
        "gameVersions": ["1.4.6.2"],
        "worldFileVersions": [329],
        "ores": entries,
    }


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tedit-src", required=True, type=Path, help="TEdit repository root")
    parser.add_argument("--out", default=Path("data"), type=Path, help="output data directory")
    args = parser.parse_args()

    out: Path = args.out
    write_json(out / "item-catalog.json", build_item_catalog(args.tedit_src))
    write_json(out / "ore-catalog.json", build_ore_catalog(args.tedit_src))
    print(f"wrote item-catalog.json, ore-catalog.json to {out}; TerraMap profile/presentation untouched")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
