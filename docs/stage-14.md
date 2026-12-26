# 阶段 14：导航压缩、测距端点、删除用户标记与导出标记清理

本轮按确认顺序 **4 → 1 → 2 → 3 → 5** 实施。

> **后续阶段15修订**：世界信息字段“已有 NPC 名称”改为“已有 NPC”；导出报告改为显式 `--report <json>` 才生成，默认导出只写 PNG，不再产生 `.report.json`。下方阶段14记录把 report 作为默认输出的一部分仅属当时；当前以 [stage-15.md](stage-15.md) 为准。设计口径、代码变化和验证结果如下；证据在 [artifacts/stage14](../artifacts/stage14/README.md)。

## 1. 搜索：定位 → 重置同排

`SearchCard` 的输入行是三列 Grid：`* / Auto / Auto`。`SearchGoButton` 在第 2 列，`SearchResetButton` 紧随其后；下方“上一处/下一处”行不再有重置。150% 字号、最小窗口下两按钮 Y 一致、重置在定位右侧且右边界不超过卡片；`SearchButtonsSameRowWithoutOverflow=true`，截图 `stage14-ui-search-reset-row-150.png`。

重置语义与阶段 13 相同：清空输入文字、结果列表、当前结果/序号、搜索缓存和定位框；恢复摘要/占位和前后按钮禁用；**不**改变视口或地图色块选中。

## 2. 左导航调整（验收后已撤销）

阶段14曾把左栏压到 150 DIP，并按窄栏删除图标/副标题。**验收后按用户“撤销对左导航栏的调整”的要求，已全部恢复阶段13的原布局，不作为最终交付**：`RootLayout` 第一列回到 **200 DIP**；顶部恢复 34×34 图标、`Terramap` 与“Terraria 世界浏览器”副标题；`NavRadioStyle` 内容 margin 回到 `13,0,10,0`，导航 glyph 宽回 26 DIP，导航 StackPanel / “导航”标题外边距回到 8 / 13，底部文案回 `TextTrimming=CharacterEllipsis`。左导航专用 smoke helper、字段与 `stage14-ui-nav-150.png` 已移除。只撤销左导航；其它阶段14改动保留。

- 删除两个旧备注按钮后 clickable audit 仍为 **24 Button / 3 RadioButton / 9 ListBoxItem**，`clickableControlStyleChecksPassed=true`。
- 恢复 200 DIP 后，125% DPI smoke 的初始视口回到 **1108×875 px**、**70×56=3920** 格，fit zoom `0.00824404761904762`。

## 3. 测距改为 B 形态

选择 **B**：端点吸附到图格边界，一个矩形框线沿着两端及之间区域的外边界走。

- `MeasurementLayer` 中只有一个 `MeasureRegionOutline`（不再有 `MeasureHorizontalBand` / `MeasureVerticalBand`）。
- `MeasurementRegionRectangleStyle` BasedOn `SearchHighlightRectangleStyle`，继承 `#FFFFD21F` 3 DIP 描边和 `#33FFD21F` 填充；覆盖 `StrokeDashArray="4 3"` 和 `RadiusX/Y=0`。搜索定位仍是实线、圆角 4 的框，二者用线型/圆角区分。
- 外边界：`left=min(A.x,B.x)`、`top=min(A.y,B.y)`、`width=(|dx|+1)*tileDip`、`height=(|dy|+1)*tileDip`。两端同格时为 1×1 图格；不在中间另画斜线或实心端点。
- 随 `ViewportFrameInfo` 的 `TileDip` 按 zoom 缩放；smoke 在 zoom 2 实测 `geometry=227.333,188.333,85.333,106.667`、`tilePx=32`（4×5 格，替换 4074,412 → 4077,416 的边界；`info=778×725`、`actual=518.667×483.333`），0.5×/1×/2× 单格与完整框的宽高均通过；读数仍是 `3x4`，结果 pill 仍在测距按钮右侧并复用左上坐标样式。
- A→移动预览→B、右键/Esc 取消、完成后 120ms×8 步闪烁后常亮、悬停固定状态保留。

## 4. 删除右键用户标记

- 删除 `WorldAnnotation` / `AnnotationDocument` / `WorldAnnotationStore` / `AnnotationPalette`、`AnnotationEditorWindow`、`AnnotationLayer`、导入/导出按钮与状态文本、World Info 的“用户标记”字段（世界头部 18→**17**）、右下提示中的“右键用户标记”。
- `OnMapCanvasRightButtonDown` 现在只在测距中取消测距；没有测量时右键没有动作，不存在菜单项。`Annotation` 相关 core 测试与 Stage12b 标注 smoke 一并删除。
- **清理时机与真实文件名**：用户备注旧的 sidecar 是 `<world>.wld.terramap-notes.json` 与 `.terramap-notes.bak.json`；`.markers.json` 一直是旧静态导出的标记清单，并非用户备注文件。
  - 成功打开世界时，`LegacyTerramapFileCleanup.CleanupForWorld` 删除该世界两个精确备注 sidecar，并清理同目录中 schemaVersion=1、`world.title/tilesWide/tilesHigh` 与当前世界匹配的旧 `*.markers.json`；不递归，不改 `.wld`，不删除不匹配/无效/嵌套文件。失败只计入 `FailedDeletes`，不阻断打开。
  - 下一次 `export` 前删除同输出主名的旧 `<output>.markers.json`（若它是匹配的旧清单）。
  - 不做任意历史路径的全盘通配删除。
- README、`docs/gui.md`、绿色版 README、关于页等当前用户文案移除旧备注入口与说明；历史阶段文档/证据保留为历史。

## 5. 导出仅地形，报告去掉导出标记字段；保存窗口保留覆盖层

### 导出

- `StaticWorldRenderer.Render(world, scale, profile)` 现在只渲染地形。删除 `Location/TileColorTable/DisplayNameCatalog/StaticExportOptions` 依赖、`DrawMarkers`、`DrawLegend*`，以及只服务静态导出的 `MarkerPainter.cs`/`LegendLayout.cs`。`WorldMapRenderResult` 不再有 `Legend`/`BandHeight`；`Height==MapPixelHeight`、`Width==MapPixelWidth`。
- 用户世界 1px 导出从 8400×2438 变 **8400×2400**（2px 16800×4800）；不再画 Marker、顶部图例带、图例文字、近似说明，也不再写 `.markers.json`。
- `ExportCommand` 删除 `--markers`/`--no-markers`/`--no-legend`；不新增替代参数，旧选项按未知选项退出 2。`ExportOptionsWindow` 删除；GUI“导出地图”直接打开保存对话框。`ExportCliRunner` 不再传旧标志。
- 报告移除 `markers`（含 `oreByKind`）、`legend`、`worldOreChoice`、`image.legendBandHeight`；保留 `scan.*`、`tables`、`runtime` 和六条 `ItemLocatorVerification` 数据层断言。
- 数据层 `ItemMarker`、`ItemLocator` 的 Pot/Ore 扫描、`OreKinds`、`ScanStats`、`ItemMarkerIndex`、`ItemLocatorVerification` 与数据层测试全部保留。悬停箱内容、箱子搜索、统计和 `--tile` 不依赖 `ItemMarker`，不受影响。跨管线地形 RGBA 断言在无 band 偏移下继续通过。
- 默认 1px 用户世界 SHA-256：旧 `b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b` → **`bb8a94a8e7a54db7144e9147111cf9ffaffb4bf04c5582dc5ddb6e11af215c7b`**；fixture v1.4.6.2 1px 新基线 `3d20f9c11a6896c3077ea8dc0fe702a4c27028d651dd607d2799f7b87ca56ada` 已写入 CLI 断言。见 [CHANGELOG.md](../CHANGELOG.md)。

### 保存窗口覆盖层

- `ViewportCanvas.SnapshotCurrentFrame()` 返回 `_frame` 的独立 `SKBitmap` 副本；`MainWindow.SaveViewportSnapshotWithOverlays` 按 **视口帧（含地图色块高亮）→ 搜索定位框 → 测距框** 的次序合成后原子写 PNG。WPF 的 layer 顺序关系保持一致。
- 覆盖层按 DIP 坐标 × 帧像素/控件 DIP 缩放；搜索框沿用圆角、原填充/描边；测距框重放虚线（`StrokeDashArray` 乘线宽）；alpha 与原样式一致。
- 不含文字标签：左上坐标 pill、测距结果 pill、小地图、右下提示都不进入保存图；不改变“保存视口而非整窗截图”的语义。
- 测量只有 A 点/预览时也画当前框；取消后只留搜索框。闪烁只影响 UI，保存按激活状态绘制，避免在 120ms 隐藏相位随机丢框。
- smoke 以像素差异和边框取样验证：`incompleteDiffPixels=21927`、`bothDiffPixels=5966`、`searchOnlyDiffPixels=988`；`SaveIncompleteMeasurementContainsOverlays`、`SaveBothContainsOverlays`、`SaveSearchOnlyContainsOverlays`、`SaveBothAddsMeasurementOverSearchOnly` 全 true。截图：`stage14-save-measurement-incomplete.png`、`stage14-save-search-measure.png`、`stage14-save-search-only.png` 及对应 raw。

## 验证

- `Terramap.Tests`：fixtures **595** 项 PASS，带用户世界 **627** 项 PASS；删除旧备注/调色板与旧导出图例/Marker 断言，新增 `LegacyTerramapFileCleanup` 清理测试；跨管线颜色断言继续通过。
- `Terramap.CliTests`：**109** 项 PASS。新增/更新的断言包括：默认导出 hash、PNG 尺寸 4200×1200、无 `.markers.json`、无 `markers`/`legend`/`worldOreChoice`/`oreByKind`、旧 `--markers`/`--no-markers`/`--no-legend` 退出 2 不写图、保留 `scan` 与 6 条 assertions。
- GUI smoke：`smokePassed=true`，`stage8`–`stage13` 既有检查继续通过，`stage14.checksPassed=true`；stage9 `clickableControlStyleChecksPassed=true`。`ui-measure.png` 显示 B 形态；`stage14-ui-search-reset-row-150.png` 为搜索检查截图。
- 视口：**1108×875 px**、**70×56=3920** 格；`stage14.details.measurementGeometryDiagnostic` 记录 zoom2 边界，`measurementSingleTileAtHalf/One/Two` 与 `measurementRegionCoversEndpointsAtHalf/One/Two` 全 true；`searchButtonsSameRow=true`。
- 绿色版 `启动Terramap.cmd --smoke` 另行验证，见 `artifacts/stage14/green-smoke.json`。
- 用户验收文字中的“CLI 87 项”仍与仓库不一致：实际阶段14为 **109** 项；未删无关断言。

## 涉及的主要文件

- 删除：`src/Terramap.Core/Annotations/`、`src/Terramap.Gui/AnnotationEditorWindow.xaml(.cs)`、`src/Terramap.Gui/ExportOptionsWindow.xaml(.cs)`、`src/Terramap.Rendering/MarkerPainter.cs`、`src/Terramap.Rendering/LegendLayout.cs`。
- 新增：`src/Terramap.Core/Saves/LegacyTerramapFileCleanup.cs`、`CHANGELOG.md`、本文件、阶段14证据目录。
- 修改：`MainWindow.xaml(.cs)`、`App.xaml(.cs)`、`ViewportCanvas.xaml.cs`、`StaticWorldRenderer.cs`、`ExportCommand.cs`、`ExportCliRunner.cs`、`App.xaml`、相关 tests、README、`docs/gui.md`、`docs/release-1.0.md`、`docs/release-1.0-readme.txt`、`data/README.md`。
