# 阶段 6：界面整理

状态：**已验收**。字体缩放功能已按用户最新指令删除：界面固定使用 100% 字号（正文 15 DIP、说明 13 DIP、页面标题 27 DIP、卡片标题 16 DIP），导出地图图例固定 16 px。阶段 7 另行实现。

> 后续更新：阶段 10 将保存/导出动作移到公共页眉并统一为“保存窗口 / 导出地图”，
> 右栏只保留两个卡片；下文保留阶段 6 当时记录。详见 [stage-10.md](stage-10.md)。

## 决策与改动

### 去重

- 删除页面公共页眉里的 `HeaderWorldBadge`（世界名称 / 尺寸 / 难度）。它是所有页面共享的，不只在“地图浏览”；改后世界摘要只保留在左侧栏“当前世界”。页眉右侧只留“打开世界”。
- 地图浏览右侧栏只保留三个顶层卡片，并加了 `HoverCard` / `TileLegendCard` / `ViewportStatusCard` 的稳定名称：
  1. 悬停识别
  2. 本图图格色块
  3. 视口状态
- 删除右侧栏的“当前世界”和“浏览提示”卡片。左侧栏“当前世界”保留。

### 缩放按钮

- 工具条只保留普通 `Button`：`适应窗口`、`1×`、`0.5×`；顺序固定为这个顺序。
- 1× / 0.5× 以当前视口中心为锚点，调用已有 `ViewportCanvas.SetZoom(double)`。
- 滚轮连续缩放、`+`/`−`、方向键、Home、F 与相机范围 `[fit, 4×]` 保持原样；只移除 2×/3×/4× 按钮和 RadioButton 选中状态。
- 当某个世界的 `fitZoom > 1×`（或 `> 0.5×`）时，对应预设按钮禁用，避免按下后实际仍停在 fit 却标称该倍率。

### 世界信息

- 只从 `WorldContentItems` 删除 `new("怪物生成点", _document.Mobs.Count)` 这一项；`WorldContentLabels` 现在是：
  `宝箱`、`告示牌`、`非玩家角色`、`微光城镇非玩家角色记录`、`图格区块`。
- 数据来源已核对：`WorldDocument.Mobs` 由 `WorldFileReader.ParseNpcs` 在 NPC 区段读取旧 `MobSpawn` 记录（spriteId, x, y），不是地图扫描、不是怪物生成 tile 标记；提供世界及现有四个 fixture 都为 0。`WorldDocument.Mobs`、解析测试、CLI 的 `Mobs` 字段保留。
- 该栏是 `ItemsControl` + `WrapPanel`；没有独立占位 Border，5 项自动换行，不留下空块。

### 导出整合

- 整个 `ExportPage`、导航里的 `NavExport`、`ShowPage("export")` 与旧 `ui-export.png` 当前产物删除；导航只剩地图浏览、世界信息、指南与关于。
- 导出操作是 **“视口状态”卡片底部的子区**（不是第四个顶层卡片）：
  - 次级按钮“保存窗口…”
  - 每图格像素数单选：`每图格 1 像素` / `每图格 2 像素`
  - 主按钮“导出地图…”
  - 不确定进度条、取消按钮、状态文字、可展开日志框
- 地图底栏的重复“保存窗口”按钮已删除，“回到中心”保留。
- 复用流程：保存视口走 `OnSaveViewportClick → SaveCurrentViewport → ViewportCanvas.SaveCurrentFrame`；整图走 `OnExportMapClick → ExportCliRunner.RunAsync → terrascope export --pixels-per-tile 1|2`。CLI 命令、参数、默认图例（16 px）和输出不变。
- 反馈：导出中两个按钮和像素选项禁用、进度条可见；成功/取消/失败在“视口状态”卡片同一个子区更新，失败会显示退出码并展开命令行日志；保存视口成功/失败也写这里。CLI 的 stdout/stderr 仍原样展示。

### 指南与关于与字号

- 页面仅剩下两个顶层卡片：`Terramap`、`边界与数据`；删除使用步骤、键盘与鼠标、两种量纲三个卡片（对应 XAML 和旧字符串已删）。
- 字体缩放功能已删除：不再有 `TypographyManager`、`UiPreferencesStore`、字号下拉框、`FontSize.*` 动态字号资源、`--legend-font-scale` CLI 参数、`TileColorTable.WithLegendFontScale` 或 `%LOCALAPPDATA%\Terramap\ui-settings.json` 偏好。`Terramap` 卡片只保留说明和当前调色板信息。
- 所有原有字体数值恢复为固定 DIP；`App.xaml` 的 `CaptionStyle=13`、`SectionTitleStyle=16`、Tooltip=13 与 `MainWindow` 根字号 15 不变。导出地图的图例不再有缩放选项，固定使用 `legend.fontSizePx=16`。保存窗口的图像无文字，也不受影响。

### 右侧栏最右侧遮挡修正

- `MapPage` 右栏由 300 DIP 增到 **320 DIP**（`MapSidebarScroll` 实际宽 300，减去滚动条后 viewport=283.2，原为263.2）。
- 悬停坐标行 `HoverPositionText` 加 `TextWrapping=Wrap`；视口状态的各个数值 `TextBlock` 也加 Wrap，保证长内容不会从右边界被裁。
- 图格色块列表的计数列由 `Auto` 改为固定 **72 DIP**，`TextAlignment=Right`、右侧 2 DIP padding；修复 `1,414,751` 之类计数的末位被截。
- 新增自动布局断言：`MapSidebarClippedText` 用 `FormattedText` 比较 sidebar 内非换行文本的自然宽度与实际宽度。修复前报告 7 条（悬停坐标 + 6 个图格计数）；修复后为空，且 `mapSidebarScrollMetrics` 为 `actual=300;viewport=283.2;extent=283.2;content=283.2;contentDesired=283.2;card=283.2`。该断言在 `gui-smoke.json.stage6.checksPassed` 中，非空会使 smoke 失败。

## 验证

改前截图（M4 界面）保存在 `artifacts/stage6/before/`：`ui-map.png`、`ui-world.png`、`ui-export.png`、`ui-about.png`、`ui-hover.png`、`overview.png` 与 `gui-smoke.json`。改后分别在 `artifacts/stage6/after/` 与 `artifacts/gui/`：三页 `ui-map.png` / `ui-world.png` / `ui-about.png`、`ui-hover.png`、三列 `overview.png`，以及把地图右侧栏滚到底的 `ui-map-export.png`（三个功能块加长后，导出操作不在地图页初始可见高度内）。改前截图为 150% DPI，改后运行环境为 125% DPI，像素尺寸因此不同（1988×1204→1657×1003）；两边窗口/布局单位仍是同一 DIP 尺寸。

`gui-smoke.json.stage6` 实测通过：

```json
{
  "navigationLabels": ["地图浏览", "世界信息", "指南与关于"],
  "mapSidebarBlockTitles": ["悬停识别", "本图图格色块", "视口状态"],
  "zoomButtonLabels": ["适应窗口", "1×", "0.5×"],
  "worldContentLabels": ["宝箱", "告示牌", "非玩家角色", "微光城镇非玩家角色记录", "图格区块"],
  "aboutBlockTitles": ["Terramap", "边界与数据"],
  "removedElementsAbsent": true,
  "exportActionsInsideViewportStatus": true,
  "mapSidebarClippedText": [],
  "mapSidebarScrollMetrics": "actual=300;viewport=283.2;extent=283.2;content=283.2;contentDesired=283.2;card=283.2",
  "checksPassed": true
}
```

- smoke 固定在 100% 字号：`bodyFontSizeDips=15`、`captionFontSizeDips=13`、`sectionTitleFontSizeDips=16`；`typography.fontFamily=KingHwaOldSong`。
- 当前 125% DPI 下，世界视口为 **880×671** px，zoom 1、可见 56×42=2352 图格、4 个区块、36 个标记；fit 帧 `zoom=0.0065476…`、可见 20,140,800 图格、5016 个区块，marker 隐藏。工作集 488.0 MiB、peak 493.1 MiB（运行间会波动）。
- 强制字体回退仍通过：`artifacts/stage6/font-fallback-smoke.json`、`artifacts/gui/ui-font-fallback.png` 为 Microsoft YaHei UI 且提示可见。
- `Terramap.Tests`：**471/446** 项（带/不带外部世界），字体缩放测试随功能一起移除，回到 M4 的测试数；`Terramap.CliTests`：**87** 项（缩放图例的 6 项 CLI 测试随之移除）。全部通过。
- `--smoke <fixture> <outdir> --export-check` 在移除缩放功能后仍通过：GUI runner 调用原 CLI `--pixels-per-tile 1`，PNG/report/markers 生成，`smoke-export.report.json` 不再含 fontScale/fontSizePx 字段。
- `artifacts/stage5/unit-tests-*.log` / `cli-process-tests.log` 已按最终代码重新写入。

## 后续

- 阶段 6 验收后，7A（最终为唯一默认的 TerraMap 1.4.5 完整动态色；v3 已删除）已另在 `docs/stage-7a.md` 落地；随后 7B（本机 XNB 贴图）也已实现，见 `docs/stage-7b.md`。
