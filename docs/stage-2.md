# 阶段 2：物品标注与静态地图

状态：阶段 2 已确认；阶段 4/5 已在其上完成 CLI 收尾、PNG-only 与调色 v3。本文保留阶段 2 的设计记录，最终 CLI 参数与报告字段见 README 和 `stage-5.md`。

历史记录说明：本页描述的 TEdit palette v3 已在阶段 7A 最终态删除；当前唯一默认色见 `docs/stage-7a.md`。

## 设计决策（15 条，已确认）

1. `IOreWorldPolicy.Evaluate(WorldHeader)` 返回 `OreWorldVerdict(Status, OreFamily?, ReasonCode, Message)`；默认 `UnconfirmedOreWorldPolicy` 永不返回矿种，`FileVersion < 279` 为 `Unconfirmed / VersionBelow279`，否则为 `Unconfirmed / NoVerifiedConstants`。应用层 `OreWorldPolicyGate` 在版本 <279 时无条件把 `Confirmed` 降为 `Unconfirmed`。
2. `worldOreChoice` 只进入报告/说明，不产生、过滤或重命名 Ore 坐标。
3. Model 层新增 `TileHit` 与 `IChunkSource.ScanTiles(predicate)`；遍历顺序是 `chunkY → chunkX → localY → localX`。这个顺序仅用于缓存局部性，没有语义；扫描后各 marker 列表按 `TileY, TileX` 稳定排序。每次扫描每块只调用一次 `GetChunk`。
4. `ItemLocator` 用一次共享扫描，谓词 `IsActive && (TileId == 28 || OreCatalog.Contains(TileId))`，同循环分类 Pot/Ore；状态另记录命中数、chunk 解码数和 policy id。
5. `IPotSource` 输入 `ItemLocationContext`（World + 共享扫描命中）；默认 `TileId28PotSource` 只认 `IsActive && TileId == 28`，不预测掉落物，未来可替换成实体来源。
6. Ore 坐标只由 tiles 扫描和 `OreCatalog` 决定，与 `IOreWorldPolicy` 无关。
7. U/V 选 A：`TileCell` 不加 U/V，按 TileId 近似色；U/V/精确帧色留到后续统一回补并逐版本校验。
8. `ItemCatalog` / `TileColorTable` / `OreCatalog` 都是可替换 JSON；加载器校验 schema、ID 范围、重复 ID、ARGB 颜色、sky depth 排序等，缺项用表内 fallback。
9. 颜色层叠顺序为 `前景 Tile → Wall → 液体 → 背景天空`；实现上自下而上合成，所以上层不透明时覆盖下层。液体 alpha 还乘以 `LiquidAmount/255`；sky 按 `depth = y/(TilesHigh-1)` 分段线性插值。
10. 图例带必须在创建画布前测：`LegendLayoutBuilder.Build(mapPixelWidth, scale, colors, actualOreKinds)` 返回 `BandHeight`，然后才创建 `Width × (High×scale + BandHeight)` 的画布。只有本次地图实际出现过的 Ore 矿种进图例。
11. 每 tile 在 1× 占 1×1px，在 2× 占 2×2px；地图原点 `(0, bandHeight)`。2× 的 marker 整数中心是 `(2x+1, 2y+bandH+1)`，1× 是 `(x, y+bandH)`；形状用整数像素/半径，不做抗锯齿地形缩放。
12. Marker 叠在地形之后，顺序 `Ore → Pot → Chest`；Chest 最后绘制且来自 Chests 区段每条 `(X,Y)`，一一对应。形状：圆点 / 菱形 / 方形；颜色与尺寸来自 palette。
13. 图例带在顶部，左上起横排；条目仅 `Chest`、`Pot` + 实际出现的矿种 + 近似色说明。带高由文本测量和换行决定；图例不会压住地图像素。
14. `export` 输出无损 PNG（阶段 5 起）；SkiaSharp 直接 `SKBitmap.Encode(Stream, ...)`，不依赖 GDI+。报告与 marker manifest 默认写在图片旁。
15. 验收断言共七项（见下）；测试另覆盖 1×/2× 像素映射、液体 alpha、天空归一化、图例带、非法策略 gate 与 PNG 写入。

## 主要文件

- `src/Terramap.Core/Items/`：`ItemMarker`、`IPotSource`、`TileId28PotSource`、`ItemLocator`、`ItemLocationResult`、`ItemLocatorVerification`
- `src/Terramap.Core/Ores/`：`IOreWorldPolicy`、`UnconfirmedOreWorldPolicy`、`OreWorldPolicyGate`
- `src/Terramap.Core/Catalogs/`：`Argb`、`ItemCatalog`、`TileColorTable`、`OreCatalog`
- `src/Terramap.Rendering/`：`LegendLayout`、`StaticWorldRenderer`、`WorldMapExporter`
- `src/Terramap.Cli/ExportCommand.cs`：`export` 子命令、报告、marker manifest、acceptance assertions
- `data/`：三份数据表与 `data/README.md`
- `tools/generate_data_tables.py`：从 TEdit 公共数据生成名称项表的脚本（阶段7A起不再生成地形颜色表）

## 数据表

所有颜色采用 `#AARRGGBB`。数据来源为 TEdit 公共数据 commit `543a84f71f79848b0d6e167afb0e0ed48a117f47`：

- `data/item-catalog.json`：6,170 个 item id→name，来自 TEdit `Data/items.json` 的 id/name。
- `data/tile-color-table.json`：754 tile + 367 wall，名称和基础色来自 TEdit `Data/tiles.json` / `Data/walls.json`（TEdit 的 RGBA 转成 ARGB）；液体、天空、marker、legend、fallback 是 Terramap 近似色。`approximate: true`。当前为 `paletteId = tedit-map-colors-1.4.6.2-approx-v3`：Water `#D91A4F91`、蓝色天空控制点 `#FFB8DCF8` / `#FF95C8ED` / `#FF6FA2C9`（沿用 v2）；v3 另调五个雪/冰 tile 色以提升与浅蓝天空的对比。
- `data/ore-catalog.json`：20 个 Ore tile（TEdit 名称以 ` Ore` 结尾）；ARGB 高饱和色为 Terramap 生成的 marker 专用色相，不是地形色；TileId 28 被明确排除。

加载方式：`ItemCatalog.Load(path)` 等直接 `System.Text.Json` 反序列化、校验并建成只读字典；CLI 启动时各加载一次。默认从可执行文件旁 `data/` 读取，找不到时看当前目录 `data/`；可用 `--items/--colors/--ores` 修改。渲染/定位层不读取文件，也不含颜色或名称映射常量。

图例与 marker 尺寸字段：`radiusByScale`（`"1"`, `"2"`）、`outlineArgb`、`outlinePixels`；legend 字段包含字体、字号、padding、间距和色样半径，全部从表读取。

## CLI

```powershell
# 1x PNG
terrascope export world.wld --output map.png --pixels-per-tile 1
# 2x PNG
terrascope export world.wld --output map.png --pixels-per-tile 2
# 覆盖数据表与输出位置
terrascope export world.wld --output map.png --pixels-per-tile 2 --items alt-items.json --colors alt-colors.json --ores alt-ores.json --report report.json --markers markers.json
```

默认还会写 `<output-stem>.report.json` 和 `<output-stem>.markers.json`。`--help` 有完整参数列表。
阶段 4 起，原 `--scale` 已改名并不再接受；这里展示的是最终参数名，量纲仍是“每 tile 像素数”。

## 本次导出结果

使用提供的 1.4.6.2 世界（8400×2400），由最终 CLI 的 `export ... --pixels-per-tile 2` 生成：

| 项目 | 值 |
|---|---|
| 图片 | `artifacts/stage2/world-1.4.6.2-2x.png` |
| 尺寸 | 16800×4838（地图区 16800×4800，图例带 38px） |
| 格式 | PNG / 无损 |
| 大小 | 10,078,696 bytes |
| SHA-256 | `977c8e9c0cfe3a045bf008abcf4cdfbfb2e1d8fa97c8049a99c2e69b0aafc426` |
| 导出用时 | —（阶段 5 重导 PNG 时未单独计时） |
| 峰值工作集 | 434.1 MiB（报告 `runtime.peakWorkingSetMiB`） |
| Marker 总数 | 370,929（Ore 310,980 + Pot 59,436 + Chest 513） |
| worldOreChoice | `Unconfirmed` / `NoVerifiedConstants`（无 oreFamily） |
| 实际 Ore 矿种 | Silver 41,817；Demonite 2,153；Hellstone 107,020；Tin 68,782；Lead 63,362；Platinum 27,846 |

报告：`artifacts/stage2/world-1.4.6.2-2x.report.json`；marker 列表：`artifacts/stage2/world-1.4.6.2-2x.markers.json`（370,929 项，37,087,884 bytes）。

### 七项导出断言（全部 PASS）

| 断言 | 期望 | 实际 |
|---|---:|---:|
| Pot markers = 独立 `IsActive && TileId==28` ScanTiles 命中数 | 59,436 | 59,436 |
| Ore markers = 独立 Ore 谓词 ScanTiles 命中数 | 310,980 | 310,980 |
| Chest markers = Chests 区段记录数 | 513 | 513 |
| Chest marker 坐标命中 Chests 区段坐标 | 513 | 513 |
| Locator combined hits = Pot hits + Ore hits | 370,416 | 370,416 |
| Locator chunk 解码数 ≤ 单趟 chunk 总数 | 5,016 | 5,016 |
| 图例 Ore 矿种 = 实际出现矿种（6 种） | 6 | 6 |

Locator 的共享扫描统计：`potHitCount=59436`、`oreHitCount=310980`、`combinedPredicateHitCount=370416`、`decodedChunksDuringLocatorScan=5016`（fresh document 上每 chunk 正好一次）。

### 像素/图例验证

- 1×/2× 像素探针用无 marker 覆盖的活跃 tile、纯 wall、纯 sky、纯 liquid 单元检查：2× 每 tile 四像素均为期望颜色；1× 每 tile 一个像素正确；液体按 alpha 混合。Chest marker 的整数像素中心也检查过。
- 图例带高 38px，只列 6 个实际矿种，不含其余 14 个 OreCatalog 矿种；条目顺序 Chest → Pot → present Ore → 近似色说明。
- Pillow 检查整图均值/方差正常，存在大量不同颜色区域（粗粒度色相图可辨出天空/地表/雪地/沙漠/地狱等大面积分布）；图例带含 2,517 个解码后的颜色（文字抗锯齿）。**“肉眼可辨生物群落轮廓”这一项没有由人眼复核**：本轮自动环境不能提供图片目视审阅，请打开最终 PNG 做最终确认。
- 调色 v2（v3 沿用）的对比度检查：按满液量把 Water 叠在顶层天空上，水/天空的 sRGB 相对亮度对比由约 1.23:1 提高到 4.22:1；Water 由 `#B34A9CF0` 加深到 `#D91A4F91`，蓝色天空顶段由 `#FF78B7F0` 减淡到 `#FFB8DCF8`。
- 测试中曾发现 native 输出峰值 1006.7 MiB；改为 `SKBitmap.Encode(Stream,...)` 直接写压缩流后，阶段 5 重导 PNG 的峰值为约 434.1 MiB。全尺寸 RGBA 位图本身约 325 MB，另外标记/扫描数据与 Skia 临时内存仍在峰值内；画布、流和图片数据全用 `using` 及时释放，marker JSON 在画布释放之后才写。

## 验证命令与结果

```powershell
dotnet run --project .\tests\Terramap.Tests\Terramap.Tests.csproj -c Release -- --fixtures .\tests\Fixtures
```

- 阶段 2 完成时：不设 `TERRAMAP_USER_WORLD` 为 `PASS: 304 checks`，设置提供的世界为 `PASS: 325 checks`。（阶段 3 又追加了 62 个视口断言，当前总数见 `docs/stage-3.md`。）

覆盖：阶段 1 全部旧断言；TEdit 官方 fixture 1.4.6.2 的 locator 期望计数（Chest 174、Pot 15808、Ore 70617）；`ScanTiles` 完整顺序/每块一次解压；引擎 gate 与 v194 Unconfirmed；1×/2× 渲染与图例带；PNG smoke write。没有做 Viewport、seed、TileEntities 或 U/V。

## 数据来源与限制

- 数据来源与许可：`THIRD_PARTY_NOTICES.md`、`data/README.md`、`docs/licenses/TEdit-MS-PL.txt`。
- 颜色是近似而非游戏原色；图例标注如实写明。
- `OreCatalog` 按 TEdit 名称以 ` Ore` 结尾挑选了 20 个 tile；若某个世界使用未收录的 mod 矿，不会擅自判作 Ore。
- Pot 当前只识别原版 TileId 28，不预测其实际掉落物。
- `worldOreChoice` 对 329 是 `Unconfirmed`；没有编译或引用任何种子公式常数。即使未来注入已核实策略，版本 <279 仍会被应用层 gate 阻止。
