# 阶段 5：交互式地图浏览与界面改造

状态：设计已确认；**M5、M1、M2、M3、M4 均已验收，阶段 5 全部完成**。

历史记录说明：本页描述的 palette v3 已在阶段 7A 最终态按用户要求删除；当前唯一默认色见 `docs/stage-7a.md`。

## M5：导出只保留 PNG

- `WorldMapExporter` 移除了多格式枚举、质量参数和旧有损编码分支，只留下一个 PNG 写入入口；公开方法现在是 `Save(WorldMapRenderResult map, string outputPath)`。
- `export` 的 `--output` 必须以 `.png` 结尾。其他扩展名在解析参数阶段直接退出 2，消息包含“仅支持 PNG”；不会写出图片或报告。质量选项已移除，传入时也退出 2。
- 报告中的旧质量字段已删除；`image.format` 固定为 `png`，`image.pixelsPerTile` 和旧 `image.scale` 兼容别名保留。原 `--pixels-per-tile` 及 `--scale` 拒绝行为不变。
- GUI 导出卡片只保留 1/2 px per tile 与 PNG 输出，格式切换与质量滑块及其事件处理已删除；`ExportCliRunner` 不再向 CLI 传质量参数。
- `artifacts/stage5/` 是当前 win-x64 CLI，`terrascope.cmd` 已优先指向它；`artifacts/gui/` 同步了新 GUI 与 `terrascope.exe`。`artifacts/stage2/world-1.4.6.2-2x.png` 是用新 CLI 重新导出的 2× PNG（16800×4838；M1 后为 10,078,696 bytes），旧有损图及其字段不再作为当前产物。
- README、GUI 文档和阶段 2/4 文档中关于旧格式与质量参数的现行说明已清理；帮助只宣传无损 PNG。

### 验证（M5 完成时）

- `Terramap.Tests`：带外部世界 **404**、不带 **383** 项全部通过。相对阶段 4 的 407/386 恰好少了 3 项旧有损编码写入断言（真实编码魔数、SkiaSharp 解码文件头、解码尺寸），其余断言全部保留并通过。
- `Terramap.CliTests`：**87** 项全部通过。新增覆盖非 PNG 扩展名输出退出 2 且含“仅支持 PNG”、不写文件、质量选项已移除退 2，以及 PNG 报告 `format=png`、无旧质量字段；原有 `viewport` 拒绝旧扩展名的 2 项断言继续保留。
- GUI 离屏自检重跑：`smokePassed=true`，四页截图与窗口 PNG 重新生成；使用 fixture 的 `--export-check` 退出 0，report/markers 均生成，导出报告无旧质量字段。
- 文本审计：当前 README、源码（除 CLI 的显式移除提示）、文档均无旧有损格式作为支持路径；grep 剩余命中只在拒绝测试的负例字符串和 CLI 的显式“质量选项已移除”错误分支。一个旧的根目录生成报告中的空质量字段也已删除。

### 产物

- `artifacts/stage5/terrascope.exe`、`terrascope.dll`、依赖与 `data/`；同目录保存 `unit-tests-with-world.log`、`unit-tests-fixtures-only.log`、`cli-process-tests.log`。
- `artifacts/stage2/world-1.4.6.2-2x.png`、同名 report 与 markers（PNG-only 报告）。
- `artifacts/gui/`：新 GUI、当前 CLI、四页截图、`smoke-viewport.png`、`gui-smoke.json`、`gui-smoke-export-check.json`、`smoke-export.report.json`。

## M1：雪原色差与右侧图格色块图例

- 根因在 **Tile 色相对 sky 背景**：palette v2 下 Ice Block 在深度 0.30 与天空的 CIE76 色差只有 0.7，Thin Ice Block 12.7、Ice Brick 10.2；自然 Snow/Ice Wall 与天空色差 >30，Wall 不是问题；sky stops 保留 v2 不变。
- palette 升至 `tedit-map-colors-1.4.6.2-approx-v3`，只改 5 个 Tile：147 Snow Block `#FFEEF6F6`、148 Snow Brick `#FFDCE9E7`、161 Ice Block `#FF467CA0`、162 Thin Ice Block `#FF3E9FB5`、206 Ice Brick `#FF3F7393`。深度 0.30 对 sky 的 CIE76 色差分别为 30.0 / 27.2 / 27.5 / 21.7 / 31.1，全部 ≥20。生成器 `tools/generate_data_tables.py` 记录了 v3 overrides，TEdit 基础名/其余颜色不变。
- 新 `data/tile-names-zh.json`：208 个中文显示名（用户世界实际 206 个 active tile id，加 148/206 两个色表修改项）；未收录的 id 回退“图格 #id”。`TileNameCatalog` 读取并校验；不改变稳定英文 `name`、扫描或取色。
- 新 `TileHistogram.CountActiveTiles(IChunkSource)`：一次 chunk 遍历统计 active `TileId`。用户世界得到 **206 类 / 11,044,425 格**：Ice Block 370,099、Snow Block 156,918 等，与独立扫描一致。
- GUI 地图页右侧新增“**本图图格色块**”卡片：按整幅世界的前景图格直方图列出色块、中文名、数量（按数量降序，可搜索中文名/编号；虚拟化滚动）。只含 active tile，不含 wall/liquid/sky；未把列表画入导出地图。
- 导出地图宽度仍等于 `MapPixelWidth`，高度仍为 `MapPixelHeight + BandHeight`；新增 1×/2× 的断言确认没有右侧栏。`world-1.4.6.2-2x.png` 仍是 16800×4838。
- M1 测试结果：带外部世界 **423**、不带 **398** 项通过（在 M5 的 404/383 上分别新增 19/15 项）；`Terramap.CliTests` 仍为 **87** 项。新增断言覆盖五个 v3 色值、对 sky 的 CIE76 ≥20、中文名及回退、直方图的 206 类/11,044,425 格/雪冰计数、导出地图无右侧栏。
- GUI 自检 `tileLegend.distinctCount=206`、`totalActiveTiles=11044425`、`namesContainAsciiLetters=false`；四页截图/overview 已按 palette v3 与侧栏图例重拍。`--export-check` 仍通过。

## M2：连续缩放 GUI 视口

- 新增 `ContinuousViewportRenderer`（`Terramap.Rendering`），与既有整数 `ViewportRenderer`/CLI 分开；CLI 的 stamp cache、scale 1..4、PanBy 语义和阶段 3 基准保持不动。GUI 旧整数渲染器调用已替换。
- 相机中心为 double tile 坐标；`BaseTilePixels=16`、`MaximumZoom=4`，fit 为 `min(width/(TilesWide*16), height/(TilesHigh*16))`。每个输出像素在**像素中心**取离源 tile（最近邻，无双线性插值）；缩放/拖动/寻址共用 `WorldAtScreenPoint`、`PickTileAtPixel`、`ProjectTileCenter`、`ZoomAboutScreenPoint` 这组数学。
- 交互：滚轮在鼠标位置按 1.2×/格连续缩放（锚点世界坐标不动）；`+`/`-` ×/÷1.25 保持中心；1×–4× 按钮保持中心；`F`/“适应窗口”按钮 fit 并居中；Home 回中心；方向键 64 屏幕像素；拖动跟手。窗口大小变化时 fit 模式重新计算，手动模式保持中心并把 zoom 夹到 `[fit,4]`。
- 像素级对拍：同中心、640×360 下 zoom 1/2/3/4 的连续帧与旧整数 `ViewportRenderer.RenderViewport` **逐像素相同**；另断言分数缩放 1.37、fit 的像素中心最近邻、滚轮锚点不变量。fit 的 640×360 图像覆盖完整世界范围，采样所有行、仅因像素中心规则略去最外不足 1px 的列（≥99% tile 被采到）。
- marker：GUI `Open` 时在后台 `ItemLocator.Locate`（用户世界 370,929 个）并建 `ItemMarkerIndex`（chunk 查询 + tile 最高优先级查找）；tile≥1px 时把 marker 画进同一 SKImage/保存快照，低于 1px/tile 自动隐藏。连续半径在 1×/2× 与旧整数 marker 半径一致、两档间插值；M3 的悬停详情尚未做。
- 线程/内存：UI 线程只更新相机与替换冻结的 `BitmapSource`；唯一后台 worker 顺序消费最新请求，取消旧渲染、丢弃非最新结果。`ViewportFrameInfo` 新增 `zoom/fitZoom/maximumZoom/visibleTile* /tilesSampled/chunkVisits/markersDrawn/markerLayerEnabled/isFitZoom`。为 fit 稳态性能，GUI 以 `maxCachedChunks:8192` 读取世界（vanilla 8400×2400 是 5016 chunks）；CLI 仍默认 64。fit 级低倍在同一次 worker 请求内按行 `Parallel.For` 采样；zoom≥1 用 tile-run span 填充快路径。最近一次 GUI smoke 的 working set 约 493.7 MiB、peak 504.3 MiB（运行间会波动）。
- 测试：带外部世界 **453**、不带 **428** 项通过（M1 的 423/398 上各 +30）；`Terramap.CliTests` 仍 **87** 项。新增覆盖 fit 范围/chunk 访问/markers 隐藏、最大 4×、锚点、整数 parity、分数 zoom 像素、低倍像素中心、marker 锚点与 marker index；原 static/CLI 断言保留。
- 性能基准以 `Terramap.Benchmarks --continuous` 运行（用户世界 8400×2400、370,929 marker；`ContinuousViewportRenderer.Render` 计时，不含 BitmapSource 转换；1920×1080）：

  | run | zoom≥1 pooled p95 | p99 | fit p95 | fit p99 | 首帧 |
  |---|---:|---:|---:|---:|---:|
  | 1920×1080 Run 1 | 11.63 ms | 13.88 ms | 23.08 ms | 31.60 ms | 62.27 ms |
  | 1920×1080 Run 2 | 11.27 ms | 12.53 ms | 22.31 ms | 31.66 ms | 51.71 ms |
  | 1084×792 补充 | 5.71 ms | 6.80 ms | 13.15 ms | 27.03 ms | 44.83 ms |

  目标 p95≤16 ms（zoom≥1）、≤33 ms（fit）、首帧≤1 s 全部通过；每次测量 5 个 zoom 块各 60 帧 + 30 fit 帧，先做 12 帧 warmup。JSON 为 `artifacts/stage5/m2-continuous-1920x1080.json`、`...-run2.json`、`m2-continuous-1084x792.json`。单次 GUI smoke 的首帧含 JIT（本次 46.7 ms），fit 一次为 39.6 ms，仅作行为验证，不当作 p95。
- GUI smoke 新增 `fitViewport` 与进程内存字段；`--smoke` 的四页截图/overview 已重拍。`gui-smoke.json`：初始 zoom 1 / 3400 tiles / 4 chunks / 47 markers；fit `zoom=0.008065…` / 20,145,600 tiles / 5016 chunks / marker 隐藏；随后恢复 zoom 1。`--export-check` 退出 0。

## M3：悬停识别与证据化环境

- 悬停坐标取自**当前显示帧**的相机（`LastFrameInfo`，不是尚未显示的待渲染相机）：`ViewportCanvas` 把鼠标 DIP 换成物理像素，调用 `PickTileAtPixel` 读取该像素中心采到的 tile，得到 `(tileX,tileY)` 和 tile 内分数；画面更新后用同一鼠标位置重算。`HoverChanged` 仅在信息变化时发给 UI。
- 右侧新增“**悬停识别**”卡片：图格中文名与 `TileId`（无前景时为明确文字）、坐标、当前缩放 tile 内百分比、墙、液体种类与量、该坐标的 marker（宝箱/罐子/矿石 + label，使用 `ItemMarkerIndex.GetAt` 的最高优先级），以及下方环境结果。GUI 里预取的世界或 UI 提示中的 Tile 字形使用已有中文名表；M3 当时墙名、marker label、矿石名仍为英文，已由下方 M4 统一中文化。
- 新 `data/biome-evidence.json`：15 个可选环境类别（森林/丛林/腐化/猩红/雪原/沙漠/神圣/蘑菇/地狱/蜥蜴神庙/地牢/花岗岩/大理石/天空/海洋），共 120 个 curated `TileId`，同类 id 不重复。`NearbyBiomeCatalog.Classify` 只数居中的 **65×65（±32）窗口内的 active 前景 TileId**：**渲染颜色、墙、液体、天空、名字都不参与**（单测用只有墙/液体的窗口确认返回未知）。`TopCount <128` → 未知（证据不足）；`TopCount≥128` 且 `TopCount<1.5×次名` → 混合；否则 → 确定。未知/混合不猜生物群落，并显示最高候选与次名计数。
- 阈值校准（不是拍脑袋）：在提供的 8400×2400 世界上以 32 tile 步长抽 **19,725 个** 65×65 窗口（`artifacts/stage5/m3-biome-calibration.json`，step=32，非随机抽样）。默认 128/1.5 下：确定 8,278（42.0%）、混合 83（0.42%）、未知 11,364（57.6%）；有候选窗口的 TopCount p50/p75/p90/p95/p99 = 939/1946/2882/3253/3830；Top≥128 的次名比 p10=2.75、p50=32.93。
  - **128 的来由**：扫 64/96/128/160/192/256。阈值从 64→128 时确定窗口 8,723→8,278，窗口平移 (+8,+8) 的同类保持率 95.8%→96.0%、(+16,+16) 92.5%→92.9%；128 以后稳定率只再升最多 0.4/0.3 个百分点，却再少 763 个确定窗口。128 是稳定率平台起点，也更保守；另 128≈4225 格的 3.0%。保持率定义为中心为确定判定、平移后的窗口仍为确定且 Top 类别不变的样本占中心确定判定样本的百分比（128 时 +8：7946/8278=96.0%，+16：7684/8268=92.9%）；它是窗口一致性检验，不是人工标注准确率。
  - **1.5 的来由**：次名比扫描 1.25/1.5/1.75/2.0 时确定窗口 8,317/8,278/8,244/8,224（全程仅差 1.1%），平移保持率 96.1→95.9%（+8）与 92.9→92.8%（+16）几乎持平；1.5 位于这段不敏感平台中部、且低于观察到的 p10=2.75，只把 83/19,725（0.42%）判为混合。它是保守可解释的 1.5× 多数门槛，不依赖调参去追一个分数。
- 测试：带外部世界 **465**、不带 **440** 项通过（M2 的 453/428 上各 +12）；CLI 87 项保持。新增 12 项覆盖配置加载、127 未达阈值、128 恰好通过、窗口边界 `centre+32` 包含 / `centre+33` 排除、Top 恰好 1.5× 次名仍为确定、200:150 判为混合、总证据只含选定 active tile、墙/液体不放票。
- GUI smoke 在 fit 帧选 `FirstChestTile` = (2048,165) 人工送入悬停（离屏没真实指针，走同一 `OnViewportHoverChanged` 呈现路径）并截 `ui-hover.png`：`箱子 · #21`；墙 `Disc Wall · #82`；液体无；marker `宝箱 · Chest`；环境“天空”，证据 `天空 1,112 格 · 次名 森林 133 格 · 8.36× · 门槛 128 格 / 1.5×`，`window=4225`。`gui-smoke.json` 的 `hover` 字段记录这些文本，`hoverScreenshotExists=true`；前后仍恢复 zoom 1，`--export-check` 退出 0。
- 注意：环境只是基于 tile id 的**启发式附近证据**，不是官方生物群落、也不是 `worldOreChoice`；未见足够 curated 证据的环境（约一半采样窗，多为天空或缺少 indicator tile 的洞穴）显示未知是预期行为。M3 遗留的墙/标记/矿石名称本地化与界面全中文核对已在下方 M4 完成。

## M4：字体、字号与全量中文化

- **字体**：将 `F:\新建文件夹\字体\京華老宋体v3.0.ttf` 原样复制为 `src/Terramap.Gui/Assets/Fonts/KingHwaOldSong.ttf`（33,259,644 bytes；SHA-256 `F7FEF9FC413E9E2343F0BB432C51CCA41C44B8FE37F071DC86B050896AE9F9E2`），以 `Resource Include` 编进 GUI 程序集；`ThemeManager` 用 WPF pack 资源加载，`FontFamily="KingHwaOldSong"` 为标题、正文、控件、提示的统一字体，图标继续用 Segoe MDL2 Assets。
- **字体回退**：`ThemeManager` 先验证 pack 资源与 glyph family；失败时设 `FontFallbackInUse=true`、使用 `Microsoft YaHei UI`，并显示左侧栏提示“内嵌字体不可用，已回退到 Microsoft YaHei UI”。开发验证用 `TERRAMAP_FORCE_FONT_FALLBACK=1` 强制走回退；未设置时不改字体。
- **字号**：根窗口 `FontSize=15`；所有说明/浮层/徽标/日志等显式字号下限 13 DIP；`CaptionStyle=13`、Tooltip=13、`SectionTitleStyle=16`、页面标题 27。静态扫描 `MainWindow.xaml` 的 37 个 `FontSize=` 全部 ≥13（之前 11/12/14 的说明、浮层、徽标、日志等已提升到 13 或 15）。正文字号 15 DIP。
- **显示名数据**：新 `data/object-names-zh.json` + `DisplayNameCatalog`：68 个实际世界出现过的墙 id 中文名、20 个矿名的中文名、153 个 `item-catalog` 中以 `Chest` 结尾的箱子物品名。英文仍是 `tile-color-table.json` / `ore-catalog.json` / `item-catalog.json` 的稳定键；显示名不写回原始数据。`Chest`→箱子、`Gold Chest`→金箱、`Trapped Gold Chest`→陷阱金箱、`Copper Ore`→铜矿、`Iron Ore`→铁矿。未知墙回退“墙 #id”、未知矿名回退“矿石”；带中文的自定义箱名原样保留。
- **界面中文化核对**：地图信息、坐标/缩放读数、悬停位置与证据、世界信息标签、导出卡片、指南/关于、状态栏、工具提示等逐项改为中文技术用语：tile→图格、chunk→区块、marker→标记、viewport→视口、zoom→缩放、report→报告、manifest→清单、TileColorTable→图格色表、TerrainColorizer→地形着色器，WorldGen/TileEntities 改成世界生成/图格实体。保留的是品牌（Terramap/Terraria/TEdit/SkiaSharp/Microsoft YaHei UI）、键盘名（Ctrl+O/Home/F）、命令和参数（export/viewport/seed、`--zoom`、`--pixels-per-tile`）和格式/单位（.wld/.twld/PNG/DPI/WPF/CPU/GUID）。导出日志框原样显示命令行 stdout/stderr，属于技术诊断文本。
- **可运行核对**：正常 smoke 的 `typography`：`fontFamily=KingHwaOldSong`、`fontFallbackInUse=false`、`fontFallbackNoticeVisible=false`、`bodyFontSizeDips=15`、`captionFontSizeDips=13`、`sectionTitleFontSizeDips=16`。强制回退 smoke：`fontFamily=Microsoft YaHei UI`、`fontFallbackInUse=true`、`fontFallbackNoticeVisible=true`，其余字号同上，退出 0；截图 `artifacts/gui/ui-font-fallback.png`、结果 `artifacts/stage5/m4-font-fallback-smoke.json`。
- **悬停冒烟（M4 文案）**：现在 `hover.tile=箱子 · #21`、`hover.position=图格 (2,048,165) · 图格内 37% / 21%`、`wall=圆盘墙 · #82`、`marker=宝箱`、环境“天空”，证据以“按前景图格编号计票”结尾；不再出现 `Disc Wall` 或 `宝箱 · Chest`。`ui-hover.png` 已用 M4 字体/文案重拍。
- **测试**：带外部世界 **471**、不带 **446** 项通过（M3 的 465/440 上各 +6）；`Terramap.CliTests` 87 项保持通过。M4 新增 6 项：显示名表身份、20 个矿名均有中文、Copper/Gold Ore、Chest/Gold Chest/Trapped Gold Chest、中文自定义箱名保留、墙名及未知墙回退。
- **授权记录**：字体 `OS/2 fsType=0x0000`（Installable）、WPF `EmbeddingRights=Installable`，元数据版权 `Font © Copyright 2022 TerryWang.All rights reserved.`，无 `LicenseDescription` 且同目录未找到单独许可证文本；按项目所有者确认的无版权纠纷使用并保留元数据。详见 `docs/licenses/KingHwaOldSong-NOTICE.txt` 与 `THIRD_PARTY_NOTICES.md`；不得将 TTF 作为独立文件再分发。
- 审计文件 `artifacts/stage5/m4-ui-audit.json` 保存实际扫描结果：37 个显式字号全部 ≥13、根字体与样式字号、字体 SHA-256、正常/回退 smoke 字体状态，以及 XAML 中 35 个仍含拉丁字符的可见属性值（品牌/库名、字体名、按键、命令/参数、格式/单位、绑定表达式）；泛用英文技术词 tile/chunk/marker/viewport/zoom/report/manifest/WorldGen/TileEntities 已从界面文案清除，命令名/参数只在说明命令本义时保留。
