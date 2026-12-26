# 阶段 12 验收后修订（2026-12-26）

本批按验收反馈修改 7 项桌面交互。不改变连续视口采样、贴图帧选择、高亮公式、世界文件内容或默认静态导出；默认 1px 用户世界导出 SHA-256 仍为 `b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`。

## 1. 回到中心 → 出生点（世界 SpawnX/SpawnY）

- `WorldHeader` 新增 required `SpawnX` / `SpawnY`；`WorldFileReader` 在原本执行 `reader.ReadInt32()` 后丢弃的两个 spawn 字段处保存当前世界的出生点。用户世界为 `(4196, 407)`；v1.4.6.2 fixture 为 `(2105, 286)`。
- `ViewportCanvas.GoToSpawn()` 将相机中心设为 `SpawnX + 0.5, SpawnY + 0.5`，坐标先夹到世界范围；使用 `CenterOnTilePreservingZoom`，所以点击/Home 只改变中心、不强制改 zoom。原 `Recenter()` 仍保留给内部/测试的“世界中心”。
- 顶部按钮可见文字、AutomationProperties.Name、ToolTip、`Home` 键均改为“出生点”。World Info 增加“世界出生点”行。`WorldHeaderItems` 原先没有任何修改世界文件的行为，本次也仍然只读。
- CLI `parse --json` 追加 `SpawnX`/`SpawnY`（文本报告也打印）。

## 2. 搜索定位：占位“物品”，移除 x,y 坐标搜索

- `SearchPlaceholder.Text` 改为 `物品`；搜索框工具提示改为“输入图格名或物品名”。
- 删除 `TryParseSearchCoordinate` 及整个坐标分支（含越界提示、坐标跳转摘要）；初始/空搜索摘要改为“输入图格名或物品名。”。数字图格 ID 搜索和箱子物品搜索保持存在。
- smoke 改为反向断言：输入 `25, 25` 后 `SearchResultCount==0`、摘要含“未找到”、无定位闪烁、视口中心不变；`stage12.search.result.coordinateSearchRemoved=true`（字段由 `coordinateJump` 更名）。

## 3. 世界信息：Boss 状态三行；NPC 中文职业

- `FormatWorldProgress` 返回以 `\n` 分隔的三行：
  1. `已击败：…`（`DownedMechBossAny` 也不再拼在尾部，而是作为“任一机械 Boss”放在已击败列表）；
  2. `未击败：…`；
  3. `后期Boss/节日事件：未记录（当前版本尚未解析）`。
  `WorldHeaderItems` 的 Value TextBlock 已有 `TextWrapping=Wrap`，三行可换行显示。
- 新增 `Terramap.Core.Catalogs.NpcProfessionCatalog`：以 Npcs 区段的 SpriteId 映射原版城镇 NPC 中文职业（17 商人、18 护士、22 向导、207 染料商、633 动物学家、670 书呆子史莱姆等，包含已能读取的城镇宠物/受缚类型）。未知 id 才返回 `未知职业 #id`，永不把玩家自定义的 `DisplayName` 当显示名。
- `WorldNpcNames` 改为职业名去重、Ordinal 排序；用户世界 12 条为：商人、护士、树妖、向导、老人、爆破专家、染料商、油漆工、渔夫、高尔夫球手、动物学家、书呆子史莱姆。空 DisplayName 的 Old Man 仍通过 SpriteId 37 显示“老人”。
- 翻译表依据临时研究目录的 TEdit `npcs.json` 与 zh-Hans 本地化（仅作中文名称核对）；新增表是纯静态只读数据，不引入运行时外部文件。

## 4. 测距：原版 Ruler 风格横竖测量带，只显示宽x高

- 参考 Terraria 的 [Toggles → Ruler](https://terraria.wiki.gg/wiki/Toggles#Ruler)：“display a measurement line from the character to the cursor location”；其 demo 是半透明青色一图格厚的横/竖测量带，在 L 形右上角显示如 `9x9`。本实现保留现有两次点击的锚点 A / 光标 B 交互，把图形替换成同样的横竖带表达。
- `MeasurementLayer` 删除旧黄色 2 DIP 虚线 `Line` 和 12 DIP 两个 `Ellipse`；新增 `MeasureHorizontalBand` / `MeasureVerticalBand` 两个 `Rectangle`（`Fill=#B33FB2C6`）。厚度取 `TileDip`（一图格），水平带在 A 所在行从 A.x 到 B.x，竖直带在 B 所在列从 A.y 到 B.y；任意方向自然形成 L 形。
- `MeasureReadoutPanel` 不再有底色/边框，`MeasureReadoutText` 只写 `{abs(dx)}x{abs(dy)}`，例如 `3x4`；锚在 L 形顶端旁，到边缘时翻到另一侧并夹紧。旧 A→B 坐标、欧氏格数、×16 世界像素、ΔX/ΔY 全部从 UI 与计算中删除。
- 因此不再存在斜线，读数也仅为横、纵各多少图格；读数只依赖 tile 差，zoom 前后不变。右键/Esc 取消、悬停固定状态不变的行为保留。

## 5. 鸟瞰导航去外圈文字、缩窄边框

- `MinimapPanel` 删除 StackPanel 中的“鸟瞰导航 · 点击/拖动” TextBlock（同时删除整层 StackPanel），`Padding` 从 7 改为 3 DIP。`MinimapImage` 仍 260×74 DIP、`MinimapOverlayCanvas` 仍接收拖动；视口金色矩形不变。
- smoke 新增：`stage12c.details.minimapChromeTrimmed=true`（`MinimapHasCaptionText==false && MinimapPanelPadding<=3.1`）。

## 6. 增大实时视口：压缩左侧导航栏

- 根布局左列 `ColumnDefinition.Width` **236 → 200 DIP**；左上品牌区左右 margin 20→16，底部当前世界区左右 margin 18→14（避免缩窄后挤压），导航项样式/右侧 320 DIP 栏/其他页面留白未改。
- 同一次 smoke（125% DPI）视口由 `1054×875 px` 增到 `1108×875 px`；可见 tile 列 `66 → 70`、行仍56，可见格由3696→3920；高度未变。左侧导航 3 项仍通过 25 Button / 3 RadioButton 的点击区域样式检查。

## 7. 用户标记 7 色

`AnnotationPalette.Options` 按用户给定顺序重设：

| 顺序 | Id | 标签 | ARGB |
|---|---|---|---|
| 1 | red | 红 | `#FFFF453A` |
| 2 | yellow | 黄 | `#FFFFD60A` |
| 3 | blue | 蓝 | `#FF0A84FF` |
| 4 | green | 绿 | `#FF30D158` |
| 5 | purple | 紫 | `#FFBF5AF2` |
| 6 | brown | 棕 | `#FFB27347` |
| 7 | orange | 橙 | `#FFFF9500` |

`AnnotationPalette.Default` 仍为黄色（现在 `Options.First(o => o.Id=="yellow")`），编辑器对旧笔记里的任意合法颜色仍追加“自定义”选项。`AnnotationEditorWindow` 的颜色选择由 Options 动态生成，因此直接获得 7 色。

## 验证

- 源码：`WorldHeader.cs`、`WorldFileReader.cs`、`NpcProfessionCatalog.cs`、`WorldAnnotation.cs`、`ViewportCanvas.xaml.cs`、`MainWindow.xaml(.cs)`、`App.xaml.cs`、`Terramap.Cli/Program.cs`；测试 `Terramap.Tests/Program.cs`、`Terramap.CliTests/Program.cs`。
- 构建：`dotnet build 沙盒地图工程.sln -c Release --no-restore -m:1 -nodeReuse:false`：0 warning / 0 error。
- `Terramap.Tests`：fixtures-only **620**、带用户世界 **651** checks PASS（比批3 611/640 各 +9/+11，含 fixture 的 Spawn 边界与职业映射、用户世界精确 spawn 与职业覆盖、7 色板；CLI 另 +1）。
- `Terramap.CliTests`：**109** CLI process checks PASS（`parse --json` 的 `SpawnX=2105, SpawnY=286`）。
- GUI smoke：`smokePassed=true`；`stage8/9/10/11/12` 与 `stage12b/stage12c` 全通过。新增/更新字段：`stage12.search.result.coordinateSearchRemoved=true`、`worldInfoNpc=true`、`worldInfoProgress=true`、`stage12b.annotations.measurementText="3x4"`、`measurementPreview=true`、`measurementCompleted=true`、`measurementReadoutCorrect=true`、`stage12c.details.minimapChromeTrimmed=true`、`spawnButtonLabelled=true`、`spawnDataValid=true`、`spawnNavigationCentered=true`、`spawnPreservesZoom=true`。
- `artifacts/stage12d/` 保存 batch4 的三份测试日志、最终 `gui-smoke.json`、更新截图；`artifacts/gui/` 同步了最终 EXE/DLL 与截图。旧 `artifacts/stage12*` 历史保留。
- 未改默认导出哈希；仍为 `b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`。当时未声称完整解析真实 tModLoader 样本；其 `.twld` 检测与警告已在阶段13 全部删除。
