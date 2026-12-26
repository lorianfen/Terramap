"""Generate the Stage 9 Chinese name and limited U/V style tables.

Inputs:
  * the existing Terramap JSON tables in --out (the previously accepted names
    and the item catalog are retained as the stable data keys);
  * TEdit's 1.4.6.2 data directory at commit
    543a84f71f79848b0d6e167afb0e0ed48a117f47 (MS-PL).  Only names, ids,
    keys and frame U/V coordinates are read; no image bytes are used.

The script is intentionally data-only: it does not load Terraria at runtime.
It does not invent a name for an unknown id.  Five item ids have no localized
name in the game's 1.4.6.2 data and receive explicit placeholder names here.
"""

from __future__ import annotations

import argparse
import json
import collections
from pathlib import Path


TEDIT_COMMIT = "543a84f71f79848b0d6e167afb0e0ed48a117f47"

# These ids are absent from TEdit's 1.4.6.2 tile-name localization.  The
# wording follows the accepted Terramap conventions and, where available, the
# official 1.4.6.2 item terminology (for example: 永恒水晶座、糖棒块、天塔柱).
CURATED_TILE_NAMES: dict[int, str] = {
    36: "礼物",
    37: "陨石矿",
    54: "玻璃块",
    96: "烹饪锅",
    109: "神圣草块",
    110: "神圣矮草",
    113: "神圣高草",
    115: "神圣藤蔓",
    127: "冰（冰雪魔杖）",
    128: "人体模型（旧版）",
    133: "精金熔炉",
    134: "秘银砧",
    139: "八音盒",
    145: "糖棒块",
    179: "绿苔藓块",
    182: "蓝苔藓块",
    188: "仙人掌块",
    190: "发光蘑菇块",
    199: "猩红草块",
    201: "猩红矮草",
    205: "猩红藤蔓",
    209: "大炮",
    236: "生命果植物",
    251: "南瓜块",
    252: "干草块",
    254: "南瓜植物",
    255: "紫晶晶莹宝石块（熄灭）",
    256: "黄玉晶莹宝石块（熄灭）",
    257: "蓝玉晶莹宝石块（熄灭）",
    258: "翡翠晶莹宝石块（熄灭）",
    259: "红玉晶莹宝石块（熄灭）",
    260: "钻石晶莹宝石块（熄灭）",
    261: "琥珀晶莹宝石块（熄灭）",
    269: "女性人体模型（旧版）",
    272: "齿轮块",
    283: "重型工作台",
    330: "铜币堆",
    331: "银币堆",
    333: "铂金币堆",
    334: "武器架（旧版）",
    337: "文字雕像",
    343: "活性灵液块",
    352: "猩红荆棘",
    360: "金蝴蝶笼",
    376: "钓鱼箱",
    380: "种植盒",
    386: "机关门（打开）",
    387: "机关门（关闭）",
    388: "高门（关闭）",
    389: "高门（打开）",
    391: "附魔夜行者笼",
    399: "猩红硬化沙块",
    400: "腐化砂岩块",
    401: "猩红砂岩块",
    402: "神圣硬化沙块",
    403: "神圣砂岩块",
    408: "夜明矿",
    410: "天塔柱",
    412: "远古操纵机",
    419: "逻辑门灯",
    420: "逻辑门",
    421: "传送带（顺时针）",
    422: "传送带（逆时针）",
    423: "逻辑传感器",
    428: "称重压力板",
    440: "宝石锁",
    441: "陷阱箱",
    446: "呆萌粉气球块",
    447: "呆萌紫气球块",
    448: "呆萌绿气球块",
    453: "呆萌丝带气球",
    457: "派对礼物",
    460: "雪云块",
    466: "永恒水晶座",
    468: "陷阱箱（第2组）",
    470: "模特人偶",
    477: "修剪草块",
    479: "光滑砂岩块",
    487: "野餐桌",
    492: "神圣修剪草块",
    493: "球洞旗",
    504: "神秘蛇绳",
    512: "绿苔藓砖",
    513: "棕苔藓砖",
    514: "红苔藓砖",
    515: "蓝苔藓砖",
    516: "紫苔藓砖",
    534: "氪苔藓块",
    536: "氙苔藓块",
    546: "格栅块",
    547: "盆栽树（第1组）",
    548: "盆栽树（第2组）",
    557: "格栅块（关闭）",
    560: "高尔夫奖杯",
    562: "竹块",
    563: "大型竹块",
    572: "灵魂瓶",
    591: "悬挂罐子",
    597: "传送晶塔",
    613: "盆栽熔岩植物",
    623: "盆栽水晶植物",
    625: "霓虹苔藓块",
    627: "氦苔藓块",
    647: "大型碎石（3×2，回声）",
    648: "大型碎石（3×2，第2组，回声）",
    649: "中型碎石（2×1，回声）",
    650: "小型碎石（1×1，回声）",
    651: "大型碎石（3×2，第3组，回声）",
    652: "中型碎石（2×2，回声）",
    655: "世纪之花荆棘",
    661: "腐化丛林草块",
    662: "猩红丛林草块",
    694: "钟乳石（1×2，回声）",
    700: "阿比盖尔的花复制品",
    701: "发光郁金香复制品",
    702: "生命果复制品",
    703: "回声丛林植物",
    705: "回声绿洲植物",
    706: "回声泰拉魔刃神龛",
    707: "回声书",
    723: "风筝锚点",
    724: "小动物锚点",
}

# TEdit's 1.4.6.2 wall localization lacks these natural/unused variants.
CURATED_WALL_NAMES: dict[int, str] = {
    0: "天空",
    54: "绿苔藓墙（自然）",
    57: "蓝苔藓墙（自然）",
    69: "腐化草墙（自然）",
    70: "神圣草墙（自然）",
    81: "猩红草墙（自然）",
    83: "猩红石墙（自然）",
    185: "崎岖石墙（自然）",
    188: "腐化生长墙（自然）",
    189: "腐化团块墙（自然）",
    190: "腐化脓包墙（自然）",
    191: "腐化卷须墙（自然）",
    192: "猩红外壳墙（自然）",
    193: "猩红痂皮墙（自然）",
    194: "猩红尖牙墙（自然）",
    195: "猩红水疱墙（自然）",
    200: "神圣棱镜墙（自然）",
    201: "神圣洞穴墙（自然）",
    202: "神圣碎片墙（自然）",
    203: "神圣水晶墙（自然）",
    272: "大理石墙（未使用）",
    273: "花岗岩墙（未使用）",
    350: "不可破坏墙",
}

# These five 1.4.6.2 item ids have no localization entry in the game or TEdit.
# The values deliberately describe only the placeholder's function; they do
# not reuse an unrelated in-game item name.
CURATED_ITEM_NAMES: dict[int, str] = {
    3705: "占位新宝箱 1",
    3706: "占位新宝箱 2",
    3853: "乏味弓",
    5013: "睡眠图标",
    6143: "效果占位物品",
}

# TEdit's item catalog omits keys for these two 1.4.6.2 items.
ITEM_KEY_OVERRIDES: dict[int, str] = {
    6145: "MusicBoxRainbowBoulder",
    6146: "MusicBoxSilence",
}

# TEdit frame names which do not have a one-to-one item English name.
CURATED_STYLE_BASE_NAMES: dict[str, str] = {
    "Lihzahrd Locked Door": "丛林蜥蜴锁门",
    "Lihzahrd Statue A": "丛林蜥蜴雕像 A",
    "Lihzahrd Statue B": "丛林蜥蜴雕像 B",
    "Lihzahrd Statue C": "丛林蜥蜴雕像 C",
    "Pirahna Statue": "食人鱼雕像",
}


def load(path: Path):
    with path.open(encoding="utf-8-sig") as stream:
        return json.load(stream)


def dump(path: Path, value) -> None:
    with path.open("w", encoding="utf-8", newline="\n") as stream:
        json.dump(value, stream, ensure_ascii=False, indent=2)
        stream.write("\n")


def require(condition: bool, message: str) -> None:
    if not condition:
        raise SystemExit(message)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--out", type=Path, default=Path("data"))
    parser.add_argument("--tedit-data", type=Path, required=True,
                        help="TEdit src/TEdit.Terraria/Data directory at the documented commit")
    options = parser.parse_args()
    data = options.out
    tedit = options.tedit_data

    color_table = load(data / "tile-color-table.json")
    item_catalog = load(data / "item-catalog.json")
    tile_names = load(data / "tile-names-zh.json")
    object_names = load(data / "object-names-zh.json")
    zh = load(tedit / "Localization" / "zh-Hans.json")
    tedit_tiles = load(tedit / "tiles.json")
    tedit_walls = load(tedit / "walls.json")
    tedit_items = load(tedit / "items.json")
    tedit_item_by_id = {entry["id"]: entry for entry in tedit_items}
    item_key_by_id = {
        entry["id"]: ITEM_KEY_OVERRIDES.get(entry["id"])
        or (tedit_item_by_id.get(entry["id"]) or {}).get("key")
        for entry in item_catalog["items"]
    }
    # Some natural/unused wall variants inherit their name from the matching
    # placement item in TEdit's own localized wall-name logic.  This is still
    # a source lookup, not an invented translation.
    english_to_chinese: dict[str, set[str]] = collections.defaultdict(set)
    for entry in item_catalog["items"]:
        key = item_key_by_id[entry["id"]]
        if key and key in zh["items"]:
            english_to_chinese[entry["name"]].add(zh["items"][key])

    tile_count = len(color_table["tiles"])
    wall_count = len(color_table["walls"])
    item_count = len(item_catalog["items"])
    require(tile_count == 754 and wall_count == 367 and item_count == 6170,
            "unexpected base table sizes")

    # Preserve accepted Terramap names, then fill each previously-unassigned id
    # from TEdit, then use the reviewed additions above.
    tiles: dict[str, str] = {}
    tile_fill_counts = collections.Counter()
    tedit_tile_by_id = {entry["id"]: entry for entry in tedit_tiles}
    for entry in color_table["tiles"]:
        tile_id = entry["id"]
        accepted = tile_names["tiles"].get(str(tile_id))
        tedit_entry = tedit_tile_by_id.get(tile_id)
        if accepted is not None:
            name = accepted
            tile_fill_counts["accepted"] += 1
        elif tedit_entry is not None and tedit_entry.get("key") in zh["tiles"]:
            name = zh["tiles"][tedit_entry["key"]]
            tile_fill_counts["tedit"] += 1
        else:
            name = CURATED_TILE_NAMES[tile_id]
            tile_fill_counts["curated"] += 1
        require(bool(name.strip()), f"empty name for tile {tile_id}")
        tiles[str(tile_id)] = name
    require(len(tiles) == tile_count, "tile coverage is incomplete")
    require(set(CURATED_TILE_NAMES) <= set(range(tile_count)), "curated tile id out of range")

    walls: dict[str, str] = {}
    wall_fill_counts = collections.Counter()
    tedit_wall_by_id = {entry["id"]: entry for entry in tedit_walls}
    for entry in color_table["walls"]:
        wall_id = entry["id"]
        accepted = object_names["walls"].get(str(wall_id))
        tedit_entry = tedit_wall_by_id.get(wall_id)
        if accepted is not None:
            name = accepted
            wall_fill_counts["accepted"] += 1
        elif tedit_entry is not None and tedit_entry.get("key") in zh["walls"]:
            name = zh["walls"][tedit_entry["key"]]
            wall_fill_counts["tedit"] += 1
        elif len(english_to_chinese.get(entry["name"], ())) == 1:
            name = next(iter(english_to_chinese[entry["name"]]))
            wall_fill_counts["item"] += 1
        else:
            name = CURATED_WALL_NAMES[wall_id]
            wall_fill_counts["curated"] += 1
        require(bool(name.strip()), f"empty name for wall {wall_id}")
        walls[str(wall_id)] = name
    require(len(walls) == wall_count, "wall coverage is incomplete")

    items: dict[str, str] = {}
    item_fill_counts = collections.Counter()
    for entry in item_catalog["items"]:
        item_id = entry["id"]
        key = item_key_by_id[item_id]
        if key and key in zh["items"]:
            name = zh["items"][key]
            item_fill_counts["tedit"] += 1
        else:
            name = CURATED_ITEM_NAMES[item_id]
            item_fill_counts["curated"] += 1
        require(bool(name.strip()), f"empty name for item {item_id}")
        items[str(item_id)] = name
    require(len(items) == item_count, "item coverage is incomplete")

    # Names for U/V variants: only four explicitly-scoped furniture families.
    # The frame table and names come from TEdit; the visible Chinese label is
    # its item-localized name plus the state encoded by TileId/variety.
    style_tiles = (10, 11, 34, 105)
    styles: dict[str, dict[str, str]] = {}
    style_counts = {}
    for tile_id in style_tiles:
        tile = next(entry for entry in tedit_tiles if entry["id"] == tile_id)
        frame_names: dict[str, str] = {}
        for frame in tile["frames"]:
            frame_name = frame["name"]
            if frame_name in CURATED_STYLE_BASE_NAMES:
                base = CURATED_STYLE_BASE_NAMES[frame_name]
            else:
                candidates = english_to_chinese.get(frame_name, set())
                require(len(candidates) == 1,
                        f"style {tile_id}:{frame_name!r} has ambiguous/missing item name")
                base = next(iter(candidates))
            if tile_id == 10:
                visible = base + "（关闭）"
            elif tile_id == 11:
                visible = base + "（打开）"
            elif tile_id == 34:
                variety = frame.get("variety")
                require(variety in ("On", "Off"), f"unexpected chandelier state {variety!r}")
                visible = base + ("（亮）" if variety == "On" else "（灭）")
            else:
                visible = base
            frame_names[",".join(map(str, frame["uv"]))] = visible
        require(len(frame_names) == len(tile["frames"]), f"duplicate UV in tile {tile_id}")
        styles[str(tile_id)] = frame_names
        style_counts[str(tile_id)] = len(frame_names)

    dump(data / "tile-names-zh.json", {
        "schemaVersion": 1,
        "locale": "zh-CN",
        "source": (
            "Terramap accepted curated names (208), TEdit 1.4.6.2 zh-Hans tile names "
            f"at {TEDIT_COMMIT}, and Terramap-reviewed translations for ids absent there."
        ),
        "note": (
            "Terramap 界面用中文显示名。稳定标识仍是 tile-color-table.json 的 id 与英文 name；"
            "未收录的图格回退为“图格 #id”。阶段 9 覆盖 754 个 TileId；"
            "同一 TileId 内未映射的 U/V 样式只显示类型级名称。"
        ),
        "tiles": tiles,
    })
    dump(data / "object-names-zh.json", {
        "schemaVersion": 1,
        "locale": "zh-CN",
        "source": (
            "Terramap accepted curated wall names (68), TEdit 1.4.6.2 zh-Hans wall names "
            f"at {TEDIT_COMMIT}, and Terramap-reviewed translations for ids absent there; "
            "ores and chest labels retained from the accepted object-name table."
        ),
        "note": (
            "Terramap 界面用中文名称。tile-color-table.json 的英文 name、ore-catalog.json "
            "的 name 与 item-catalog 的 name 仍是稳定数据键；阶段 9 起覆盖全部 367 个墙 id。"
            "未收录的墙回退为“墙 #id”，未识别的矿石回退为“矿石”，带中文的自定义箱子名按原样显示。"
        ),
        "walls": walls,
        "ores": object_names["ores"],
        "chests": object_names["chests"],
    })
    dump(data / "item-names-zh.json", {
        "schemaVersion": 1,
        "locale": "zh-CN",
        "source": (
            "Terraria 1.4.6.2/TEdit zh-Hans ItemName entries at TEdit "
            f"{TEDIT_COMMIT}; five ids without a localized name receive Terramap placeholder names."
        ),
        "note": (
            "Terramap 界面用中文物品名，以 ItemId 为键；item-catalog.json 的英文 name 仍是稳定数据键。"
            "阶段 9 覆盖 6,170 个条目，未知 ItemId 回退为“物品 #id”。"
        ),
        "items": items,
    })
    dump(data / "tile-style-names-zh.json", {
        "schemaVersion": 1,
        "locale": "zh-CN",
        "source": (
            "TEdit tiles.json frame U/V table at commit " + TEDIT_COMMIT
            + "; frame-name Chinese labels from TEdit zh-Hans item names; six names "
            "without item matches reviewed by Terramap."
        ),
        "note": (
            "阶段 9 的有限 U/V 样式表，仅覆盖门（10/11）、吊灯（34）和雕像（105）。"
            "这是一份有来源的有限映射，不代表所有家具变体或 TileEntity 已识别。"
        ),
        "styles": styles,
    })

    print("tile fills", dict(tile_fill_counts))
    print("wall fills", dict(wall_fill_counts))
    print("item fills", dict(item_fill_counts))
    print("style frame counts", style_counts)


if __name__ == "__main__":
    main()
