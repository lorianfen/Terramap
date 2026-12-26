# 阶段 12 批 1：数据与搜索

> 后续批 2（用户标记与测距）见 [stage-12b.md](stage-12b.md)。
> 本页的 `x,y` 坐标搜索、搜索占位与 NPC 名称等描述已在验收后修订中更新（坐标搜索已移除，NPC 改为中文职业，Boss 状态分三行）；当前行为见 [stage-12d.md](stage-12d.md)。

状态：**批 1 已实现并回归**。本轮按用户确认：PNG 中文化接受新哈希基线；“批 1 不得引入渲染管线改动”解释为不改连续视口/贴图/高亮，只允许 WPF 定位闪烁层与静态导出选项；最近/收藏扩展现有 `settings.json`。功能 5 图层开关与功能 9 矿石热力图已取消。用户标记、测距、小地图、tModLoader 仍留待后续批次。

## 1. 交付内容

- **1 坐标跳转 + 搜索定位**：地图右栏顶部新增 `SearchCard`。
  - 搜索框接受图格中文名、箱子物品中文名，以及 `x,y` 坐标（如 `4200,1200`）；结果分组为“图格 / 箱子物品”。
  - 图格结果按需扫描该 TileId 的 active 位点，按 Y→X 排序，最多 50,000 个，UI 提示“仅前 50,000 处”；位点缓存于当前世界会话。
  - 箱子物品结果显示总 Stack 与不同箱子数，并提供其所在箱子列表的循环定位。
  - “上一处 / 下一处”环绕循环；定位后相机目标为 `(x+0.5, y+0.5)`，当前 zoom < 1 时提升到 1×，保持 ≥1× 的当前 zoom。
  - 命中后显示 WPF 顶层 `SearchFlashRectangle`（黄色 3 DIP 框），每 120 ms 闪一下，约 1 秒后停在目标上；`ViewportCanvas` 只增加 `CenterOnTile` 与叠加层，**没有改 `ContinuousViewportRenderer`、纹理合成器、去饱和/红框公式**。
  - 定位不改地图色块选择，也不触发色块高亮；搜索框与地图色块自己的“物品/编号”过滤是两个用途（前者找具体位置，后者过滤色块类别）。
- **3 箱子内容全局搜索/统计**：新增 `Terramap.Core.Search.ChestItemIndex`，在世界加载时只遍历一次 `WorldDocument.Chests` 的已占用堆叠。
  - 每项含 `ItemId / Name / TotalStack / ChestCount / ChestIndices`；`TotalStack` 为各箱该物品 Stack 之和；`ChestCount` 是不同箱子数（同箱多格只算一箱）。
  - `Search` 支持中文名包含匹配或数字 ItemId；不扫 tile。箱子索引顺序按箱子 Y→X。
  - UI 复用搜索框显示“共 N 个 · K 个箱子”，并可直接定位该物品所在的每个箱子。
  - 本轮只显示总数量/箱子数与逐箱位置，未增加额外的“按高度分区的图表”；不冒充生物群落。
- **7 导出 PNG 中文化 + 导出选项**：
  - `LegendLayoutBuilder` 改用 `DisplayNameCatalog` 的矿名与 `箱子`，Pot 变为 `罐子`，`data/tile-color-table.json` 的 `legend.noteText` 改为“地形颜色为近似值。”；默认图例不再有英文（实际仍是只列出屏幕出现的矿种）。
  - 新增 `StaticExportOptions(IncludeMarkers, IncludeLegend)`；默认都 true。`--no-markers` 只跳过地图主体 Marker，图例和 `<stem>.markers.json` 清单仍存在；`--no-legend` 不测量图例、`BandHeight=0`、图像高度=`MapPixelHeight`、`legend.oreKinds=[]`。
  - CLI `export` 新增 `--no-markers` / `--no-legend`（不传即当前默认全带）。报告 `legend` 新增 `enabled` / `markersIncluded`。
  - GUI 点击“导出地图”时先弹 `ExportOptionsWindow`，默认勾选“包含标记（箱子、罐子、矿石）”和“包含顶部图例带”；取消则不改文件对话框流程。
  - `ItemMarker.Label` 与 `.markers.json` 的结构化 `type` 仍是英文稳定键（`Pot`、`Chest` 等）；本轮只本地化可见 PNG 文字，不破坏机器可读清单。
- **8 世界信息补全**：
  - 世界信息顶部加“复制种子”，复制原始 `WorldHeader.Seed` 字符串并显示成功/失败 toast；种子为空时按钮禁用。
  - 加“☆ 收藏世界 / ★ 已收藏”切换按钮。
  - “已有 NPC”取 `WorldDocument.Npcs[].DisplayName` 去重、排序；空值/空白不列。注意这是 Npcs 区段的实际 NPC，不是 SavedGoblin 等世界进度标志。
  - 新增 `WorldProgress` 与 `WorldHeader.Progress`，把当前解析器本来就已消费的早期布尔量保存下来：前 10 个 Boss/进度布尔、`DownedSlimeKing`（v≥118）、`SavedGoblin/Wizard/Mechanic`、`DownedGoblins/Clown/Frost/Pirates`。字段顺序按 TEdit 543a84f `World.FileV2.cs`：Eye、Eater/ Brain、Skeletron、QueenBee、Destroyer、Twins、SkeletronPrime、MechBossAny、Plantera、Golem。
  - UI 列出“已击败 / 未击败”分组；拜月教邪教徒、月亮领主等后段字段当前没有读取，固定显示“后期 Boss / 节日事件：未记录（当前版本尚未解析）”，不把未知当 false。`DownedFrost` 是 Frost Legion，不是 Frost Moon；尚未确认的 `downedPumpkinMoon` / `downedFrostMoon` 没有猜测映射。
- **10 最近世界 + 收藏**：
  - 扩展现有 `TextureSettingsStore`（文件仍是 `portable-data/settings.json` 或 `%LOCALAPPDATA%\Terramap\settings.json`，schemaVersion 1，旧 `textureRoot` 字段保留）。**没有**恢复 `ui-settings.json`。
  - `RecentWorlds` 记录路径、世界名、GUID、文件版本、尺寸、文件字节数、收藏标志、最近打开 UTC；`RecordWorldOpened` 在以 GUID 或路径找到旧项时保留收藏状态、移到最前，非收藏最多 20 条；收藏永久保留（列表上限由用户自己管理）。
  - 成功打开世界后记录；打开失败不会写最近。读取旧 settings 仅含 `textureRoot` 仍可正常工作。便携主文件不可写时仍回退 LocalAppData（并给警告）。
  - 世界选择器把历史与常规扫描结果按路径去重，合并进同一列表：收藏优先，其次最近打开，再按文件修改时间；不存在的历史路径跳过。`WorldLocator.DescribeFile` 用来即时读取实际版本后再生成候选。
  - 本轮不生成缩略图；世界选择器仍显示名称/来源/版本/尺寸/时间等关键信息。
  - smoke 用环境变量 `TERRAMAP_SETTINGS_PATH` 指向输出目录的 `smoke-settings.json`，避免自检污染真实用户设置。

## 2. 明确未做 / 已取消

- **取消**：5 图层开关、9 矿石热力图。没有修改 `ContinuousViewportRenderer` 的 Marker 可见性/策略（仍不绘制坐标 Marker）；没有增加 `OreHeatmap` 一类代码。
- 未做：用户标记、测距、小地图、tModLoader 支持；不扩大版本范围，不解析 `.twld`，不写回 `.wld`。
- 搜索只覆盖“当前世界色块中出现的图格名”和“箱子中的物品”；不搜索 NPC 对话、告示牌、TileEntities 文本等。
- 世界进度只承诺本轮实际读取的早期字段；后期字段、节日事件仍“未记录”。
- 图例中文后用现有 `sans-serif` 字体族解析；当前 Windows 实际验收正常，其他环境仍由 WPF/Skia 字体回退兜底，未把某个中文字体打包进项目。

## 3. 回归与证据

构建：`沙盒地图工程.sln` Release，0 警告 / 0 错误。

- `Terramap.Tests`：**fixtures 591** / **带用户世界 620** checks PASS（上一基线 571 / 599）；新增 ChestItemIndex 8 条、PNG 中文与导出选项 8 条、外部世界/固定世界进度断言 5 条。
- `Terramap.CliTests`：**104** process checks PASS（上一基线 92）；新增 12 条，覆盖默认 report 图例为中文、图例/Marker 两个选项及组合、图像高度/bandHeight/oreKinds。
- GUI `--smoke <user world> artifacts/gui --export-check`：`smokePassed=true`；stage8/9/10/11 与 worldPicker 继续通过；`stage12.search.checksPassed=true`。
  - `stage12` 通过：世界信息 NPC/进度文案、图格搜索与计数器、箱子搜索结果/总数/箱数、选中保持、清空搜索、坐标跳转、最近项、收藏切换并持久化、选择器显示“收藏”、settings 文件写入与重新读取、导出选项窗默认/切换、`ui-search.png` 存在。
  - smoke 的 `clickableButtonCount` 从 17 变 22（新增搜索定位、上一处、下一处、复制种子、收藏当前世界），`mapSidebarBlockTitles` 为 `["搜索定位","悬停识别","地图色块"]`；1.5× 大字无裁切。
  - **剪贴板环境说明**：最后一次打包 smoke 时宿主剪贴板被系统占用，`Clipboard.SetText` 返回失败，应用正确显示“复制种子失败”toast（`seedCopied=false`，`seedCopyHandled=true`），所以该次 smoke 不以成功写入剪贴板来判定通过。此前一次同样代码路径在剪贴板可用时 `seedCopied=true`；证据在 `seed-copy-success-gui-smoke.json`。
- 默认 1px/图格用户世界导出：**`b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`**（旧英文图例 `d2ce7f89acbe3914dd495b547788927a1ee9218e3a8bf1080b148943ccb3ddd7` 是有意替换的旧基线）；宽 8400 × 高 2438，bandHeight=38，矿种 `银矿、魔矿、狱石矿、锡矿、铅矿、铂金矿`。
- `v1.4.6.2.wld` fixture 默认 1px 导出：4200×1238、bandHeight=38、`332228a0…f587f`；`export-options/` 的 `summary.json` 记录四种选项组合的尺寸/hash/legend.enabled/markersIncluded。

### 证据文件

- 单元/CLI 日志：`artifacts/stage12/unit-tests-fixtures.log`、`unit-tests-with-world.log`、`cli-process-tests.log`。
- 导出：`artifacts/stage12/export-hash-check.report.json`、`fixture-default.report.json`、`artifacts/stage12/export-options/*.report.json`、`summary.json`。
- GUI：`artifacts/gui/gui-smoke.json`（最新打包构建）、`gui-smoke-export-check.json`、`ui-search.png` 等；`artifacts/stage12/gui-smoke.json` 为副本。`seed-copy-success-gui-smoke.json` 留档的是剪贴板可用时旧一次的完整结果。
- 源码入口：`src/Terramap.Core/Search/ChestItemIndex.cs`、`src/Terramap.Core/Model/WorldProgress.cs`、`src/Terramap.Gui/ExportOptionsWindow.xaml(.cs)`、`src/Terramap.Gui/Services/TextureSettingsStore.cs`、`src/Terramap.Gui/MainWindow.xaml(.cs)`、`src/Terramap.Rendering/LegendLayout.cs`、`src/Terramap.Rendering/StaticWorldRenderer.cs`、`src/Terramap.Cli/ExportCommand.cs`。

## 4. 后续注意

- 后续批次若加 Marker 图层，仍必须遵守阶段 11 的屏幕级约束：默认关闭；不要在未获批准时把坐标 Marker 重新变成默认显示。
- 现有跨管线颜色断言仍通过（连续视口与静态 1x/2x 动态色对同一批非 Marker 地形 probe 一致）；本轮没有改这条路径。
- 大图搜索超大 TileId 时最多定位前 50,000 个；若以后要全部位点，建议做可取消的后台增量索引，而不是放弃上限。
- 复跑 GUI smoke 时不需要改真实用户 `settings.json`；手动复跑要记得当前实现使用 `TERRAMAP_SETTINGS_PATH` 的 smoke 隔离（正常启动不读该变量）。
