# Terramap 桌面界面（Windows 10 风格）

状态：**阶段14已实现并通过回归**（左导航调整已按用户要求撤销并恢复阶段13的 200 DIP 原布局；搜索“定位→重置”同排、测距改为贴合图格边界的虚线矩形框、搜索框/测距框进入保存 PNG、右键备注功能完全删除、导出仅地形且无 Marker/图例带、导出选项窗与旧标记参数删除）。实现位于 `src/Terramap.Gui/`，当前界面记录见 `docs/stage-14.md`；`docs/stage-13.md`、`docs/stage-12d.md`、`docs/stage-12c.md`、`docs/stage-12b.md`、`docs/stage-12.md` 及更早记录为历史。
**阶段15修订**：世界信息字段“已有 NPC 名称”改为“已有 NPC”；导出地图及默认 CLI export 不再自动写 `.report.json`，仅显式 `--report <json>` 生成审计报告；旧同主名 report 在下次默认导出时安全清理。

1.0 交付：软件名 **Terramap**，工程/工作区名 **沙盒地图工程**；桌面的 `Terramap_v1.0_绿色版` 为 framework-dependent 绿色版（需要 .NET 8 Desktop Runtime；启动脚本会检测并在缺失时弹窗打开官方下载页，详见 `docs/release-1.0.md`）。`artifacts/gui/` 是开发用 framework-dependent 构建。

世界选择器（当前最新版）：点击“打开世界”先显示 `WorldPickerWindow`。它列出默认 Terraria / Steam 云存档和当前世界目录中的 `.wld`（来源、格式版本、大小、修改时间、路径），双击或“打开所选”进入原有打开流程，“浏览其他位置…”回退系统文件对话框，“刷新”重新扫描，无结果显示空状态。阶段 12 起还会把 `settings.json` 中的最近打开/收藏世界合并进列表，收藏行显示“★ 收藏”、其他已打开世界显示“最近打开”并置顶；只读、不写回文件；详见 `docs/world-picker.md`、`docs/stage-12.md`。

![Terramap 三页概览](../artifacts/gui/overview.png)

## 启动

```powershell
# 在仓库目录：自动寻找可用的 .NET 8 Desktop Runtime
.\terramap.cmd

# 也可以把世界路径作为参数传入
.\terramap.cmd "C:\Users\loria\Desktop\lorian的世界.wld"
```

- 项目 TFM 是 `net8.0-windows`、`UseWPF=true`，需要 `Microsoft.WindowsDesktop.App 8`。入口是 `artifacts/gui/Terramap.Gui.exe`（framework-dependent）。
- `terramap.cmd` 会依次检查 `DOTNET_ROOT`、Program Files 的 .NET、本地 `artifacts/gui/runtime`、`%TEMP%\terramap-research\dotnet-sdk` 及 `%TEMP%\*\terramap-research\dotnet-sdk` 是否含 WindowsDesktop 8；找到后只在该进程设置 `DOTNET_ROOT` 再启动 GUI。没有找到时给出提示并退出 1，不修改系统环境。
- 需要测试时设置 `TERRAMAP_FOREGROUND=1`，`terramap.cmd` 会直接等待 GUI 进程退出并返回其退出码（默认双击路径用 `start` 立即返回）。
- 也支持双击 exe（系统已装 .NET 8 Desktop Runtime 时），或把 `.wld` 拖到窗口里。通过命令行打开世界时只需要把文件路径放在 exe 之后。

## Windows 10 视觉语言

界面目标是 Windows 10 的 Fluent / Settings 语言，而不是 Windows 11 的 Mica：

- 左侧固定导航栏（地图浏览 / 世界信息 / 指南与关于），选中项用 3px 强调色竖条与浅强调色背景；验收后修订将列宽从 236 压到 200 DIP（内容左右边距相应收紧）。
- 标题与正文使用内嵌的 **京華老宋体 v3.0（KingHwaOldSong）**；图标使用 Segoe MDL2 Assets（E81D 地图、E774 地球、E896 导入/下载、E946 信息、E8E5 打开、E74E 保存、E80F Home）。内嵌资源缺失时回退到 **Microsoft YaHei UI**，并在左侧栏显示“内嵌字体不可用，已回退…”的可见提示。字体资源、哈希与版权注意事项见 `docs/licenses/KingHwaOldSong-NOTICE.txt`。
- 背景 `#F3F3F3`，卡片与导航栏使用白色/近白色表面、1px 细边框、4px 圆角；无 Windows 11 云母/亚克力模糊。
- 强调色取自 `SystemParameters.WindowGlassColor`（Windows 10 当前用户强调色），自动派生默认/hover/pressed/soft tint、边框、焦点环与对比度合适的前景文字；当前机器是深色强调色，应用会跟随它。
- 标题、正文、说明与禁用态有清晰层级；正文 15 DIP、说明/浮层/工具提示 13 DIP、页面标题 27 DIP、卡片标题 16 DIP。界面正常字号固定 100%，用户字号缩放功能已全部删除（无 `TypographyManager`、无字号设置、无持久化偏好、无 `--legend-font-scale`；导出地图图例固定 16 px）。仅 `--smoke` 有 1.5× 根字号夹具，用于检查窄/大字号折行与裁切，不暴露给用户、不持久化。
- 窗口初始大小 1340×840，按 `SystemParameters.WorkArea` 自动缩小到可用桌面；所有视口渲染尺寸按 WPF DPI 缩放后的物理像素计算（左导航撤销后，阶段14 smoke 仍为 125% 环境视口 1108×875 px；更早基线见阶段记录），`BitmapSource` 的 DPI 与 WPF 对齐，保持 1:1 像素显示。
- 有自绘 256px 多尺寸应用图标（`Assets/Terramap.ico`，包含 16/24/32/48/64/128/256 层）。

## 三页结构与操作

| 页面 | 内容 |
|---|---|
| 地图浏览 | `ContinuousViewportRenderer` 连续画面：适应窗口（fit）–4×、鼠标锚点缩放；左键单击固定识别对象，拖动（4 DIP 阈值）仍平移；“出生点”在顶部缩放工具组（回世界 SpawnX/SpawnY 并精确 1×，Home 同效；无效坐标时按钮禁用、提示且不移动）；右侧是“搜索定位”“悬停识别”“地图色块”三个顶层卡片。搜索定位支持图格名或箱子物品名（验收后修订：占位“物品”，移除 x,y 坐标输入与跳转），给上一处/下一处并居中定位；WPF 顶层黄色定位框闪烁，不改地图色块选中；搜索输入框同一行右侧固定为“定位 → 重置”；重置清空输入/结果/序号/定位框和搜索缓存，不移动视口、不改地图色块选中。标题旁有“测距”按钮：左键 A/B、移动预览、右键或 Esc 取消；阶段14 用一个贴合图格边界的虚线矩形框覆盖起点、终点及两者之间区域（沿用搜索的黄色描边/填充，无圆角；预览静态、完成后 120ms×8 步闪烁），结果 pill 固定在按钮右侧并复用左上坐标样式，只显示 `宽x高` 格数（无斜线/欧氏/像素）。左下角鸟瞰小地图（用户世界 260×74）显示视口矩形，点击或拖动可导航（非 fit 保持 zoom）；验收后修订去掉外圈文字并把边框 padding 7→3 DIP。公共页眉三页统一 `打开世界 · 保存窗口 · 导出地图`；导出时页眉显示不定转圈/取消，成功/取消 toast 4 秒、失败 toast 常驻并可看详情；左上角 X/Y/缩放是唯一保留的导航数值。 |
| 世界信息 | 世界头部参数（种子、GUID、生成器版本、难度、邪恶、特殊种子标志、尺寸、文件大小与路径）与区段计数（宝箱、告示牌、非玩家角色、微光城镇非玩家角色记录、图格区块）；“怪物生成点”已删除。阶段12增加“复制种子”、收藏当前世界、已有 NPC与已解析早期 Boss/事件进度（未读字段显示“未记录（当前版本尚未解析）”）。阶段12批3 的 tModLoader 行与全部检测在阶段13 删除。验收后修订：新增世界出生点行；Boss/事件状态改为“已击败 / 未击败 / 后期Boss/节日事件”三行；已有 NPC改为 `NpcProfessionCatalog` 的 SpriteId→中文职业（去重排序，不再显示玩家自定义名，未知才回退“未知职业 #id”）。阶段13 将“世界参数”和“存档内容”两张卡合并为一张 `WorldInfoCard`（标题“世界信息”），同卡内保留“世界头部”与“存档计数”两个轻量分组，17+5 个字段按纵向 label/value 行展示；标题文案、怪物生成点已删等精简保留 |
| 指南与关于 | 仅一张“边界与数据”卡，分说明 / 功能 / 相关许可三节；许可节包含 TEdit MS-PL、TerraMap MIT/ISC 冲突、京華老宋体版权与贴图本地读取/不随工具分发；无颜色风格/字号下拉框 |

- 地图：左键按下/移动达到 **4 DIP**（`ClickGestureTracker`）后进入拖动，拖动为 **屏幕像素**平移（内容跟手），释放不算点击；4 DIP 内释放是单击并固定当前识别对象。滚轮以鼠标位置为锚，每次 1.2×（可连续缩放），`+`/`-` 每次 ×/÷1.25；右上角只有 `适应窗口`、`1×`、`0.5×` 三个按钮，以视口中心为目标；方向键每次平移 64 屏幕像素，`Home` 回到世界出生点，`F` 或“适应窗口”进入 fit。fit = `min(width/(TilesWide*16), height/(TilesHigh*16))`，最小即整图；滚轮最大仍为 4×；手动缩放仍在 `[fit,4]` 内。若 `fitZoom > 0.5×`（或 1×），低于当前 fit 的预设按钮禁用并带说明。
- 阶段 6 去重：页面公共页眉的 `HeaderWorldBadge` 删除，世界名称/尺寸/难度只在左侧栏“当前世界”保留；阶段 11 右侧栏为 2 个顶层 Border（悬停识别/地图色块），阶段 12 批 1 在顶部加入 `SearchCard`，最终为 3 个顶层 Border（搜索定位/悬停识别/地图色块）。阶段 10 页眉改为标题 + 响应式动作组（`打开世界`、`保存窗口`、`导出地图`；无“保存窗口”ToolTip）。
- 阶段 12 批 1 的搜索数据/交互：`ChestItemIndex` 只在世界打开时遍历 `WorldDocument.Chests` 建内存索引（不扫全图 tile），分组给出 itemId、中文名、总 Stack、不同箱数与按 Y→X 的箱索引。图格名搜索来自已加载的 `TileLegendItem`，选中结果时才按需扫描该 TileId（最多 50,000 个完整位点，按 Y→X 排序并提示截取），缓存到 `_searchTilePositions`。搜索框和“图格/箱子物品”结果列表共用；坐标 `x,y` 直接跳转到图格中心；结果选择不改 `_selectedTileIds`。`ViewportCanvas.CenterOnTile` 重新加回（阶段11删除查找UI时一并删除的通用居中接口），`ViewportCanvas` 只增 WPF `SearchFlashRectangle` 叠层与中心 API，没有改连续采样/贴图/高亮公式。闪烁计时器 120ms，约 1 秒后停并留在目标上；后续帧按 `ViewportFrameInfo` 更新位置。
- 连续相机：中心存为 double tile 坐标；每个输出像素在其中心向当前相机取最近邻 tile（不插值）。fit 时可见完整世界范围（采样仍严格按像素中心，因此恰在 sub-pixel 边界的个别最外 tile 可能不被采到）；缩放≥1 px/图格时走 tile run 快路径，fit 级低倍用行并行采样（仍在唯一后台 worker 的一次请求内）；结果与旧整数 `ViewportRenderer` 在 zoom 1/2/3/4 同中心尺寸逐像素一致。
- 线程：UI 线程只持有相机、鼠标与最新 `SKImage`/`BitmapSource`；唯一后台 worker 从 channel 取最新请求。阶段 8 起，已完成的旧帧只要同 session 且比已应用帧新就会提交（避免“输入不断导致屏幕一直不更新”）；拖拽中约 10 ms 合并新请求，并暂缓逐移动重算悬停环境。`Load world` 后台线程依次解析、`ItemLocator.Locate` 得到 marker 数据（`ItemLocationResult`）、直方图（含稀疏位点）；阶段 11 不再为视口构造/传入 `ItemMarkerIndex`，但数据层模型与类型保留。GUI 读取世界保留最多 8192 个已解码 chunk（用户世界 5016），CLI 默认 64 不变。
- marker：**阶段 11 起 GUI 连续视口不再绘制 Chest/Pot/Ore 叠加**，`ContinuousViewportRenderer` 不再接收 MarkerIndex，`ViewportFrameInfo` 的 Marker 字段删除。数据层 `ItemLocator`→`ItemLocationResult`（用户世界 513 箱/59,436 罐/310,980 矿石）与 `ItemMarkerIndex` 仍保留；悬停识别使用 `ChestHitIndex` 与 Chests 区段，不依赖该渲染层；阶段14起静态导出也不再画 Marker、顶部图例带或图例文字（数据层仍保留）。
- 阶段 12 批 2 测距（阶段 14 最终；形态 B）：
- 阶段 12 批 3 鸟瞰导航：`WorldMinimapBuilder`（`Rendering`）在加载世界后台任务内以 `TerraMapColorResolver.GetColor` 采样，默认宽 260、高按比例（用户世界 260×74）的 BGRA32；每个像素取样对应 tile 中心，不读贴图、不使用主视口帧缓存，只在加载时构建一次。`MinimapPanel` 在视口左下角（`Visibility=Collapsed` 至打开世界），`MinimapImage` 以 260×74 DIP 显示，`MinimapOverlayCanvas` 接收鼠标并用金色 `MinimapViewportRect` 表示可见区；`OnFrameRendered` 以 `WidthPx/TilePixels` 与 `CenterTileX/Y` 重算矩形，不重采样。`OnMinimapMouseDown/Move/Up` 按 `point/主机尺寸` 映射到图格并 clamp，按下捕获、移动持续导航、释放/丢失捕获结束。`ViewportCanvas.CenterOnTilePreservingZoom` 不改变 zoom；当前是 fit 时点击用 `CenterOnTile` 跳到 1×。小图是纯 WPF overlay，不进入 `SaveCurrentFrame`（SKImage）或静态导出。
- 阶段 13 移除 tModLoader 功能：删除 `TModLoaderSupport.cs`、sidecar 检测、基础数据提示/toast/标题/World Info 行、CLI `IsTModLoader`/`TModLoaderSupportLevel`/`TModLoaderNotice`，以及 `WorldLocator` 的 tModLoader 存档目录；`.twld` 完全不解析不改写，有残留文件也忽略。`parse --json` 只保留原版 `.wld` 字段；README/边界页说明不支持 tModLoader mod 内容。
- 阶段 12 验收后修订：`WorldHeader` 新增 `SpawnX/SpawnY`（解析器原本读后丢弃的 spawn int 字段）；`ViewportCanvas.GoToSpawn()` 居中到出生点并精确设 1×；`Home` 与改名为“出生点”的按钮同效。`WorldHeader.HasValidSpawnPoint` 要求坐标 >0 且在世界内；无效时按钮禁用、World Info 显示“未记录或无效”、Home feedback 提示且不移动视口。搜索卡占位为“物品”，`TryParseSearchCoordinate` 与 x,y 分支、提示文案全部删除；`RunSearchAsync` 只做图格名/箱内物品搜索。World Info 的 `FormatWorldProgress` 用 `\n` 输出三行（已击败 / 未击败 / 后期Boss/节日事件）；`WorldNpcNames` 改用 `NpcProfessionCatalog.GetProfessionName(SpriteId)` 中文职业名并去重排序（未知 fallback 仅“未知职业 #id”），不再读玩家起名的 DisplayName；另增世界出生点信息行。旧右键备注的颜色调色板随功能在阶段14删除。左导航列宽 236→200 DIP（阶段14曾压到150 DIP，验收后撤销、恢复200 DIP），页头/页脚左右边距 20→16/18→14；`MapPage` 其余留白未动。`MinimapPanel` 去掉标题文字，padding 7→3 DIP。
- 阶段 14 测距样式：`MeasureRegionOutline` 是 `MeasurementLayer` 中唯一的 Rectangle，Style BasedOn `SearchHighlightRectangleStyle` 并覆盖 `StrokeDashArray=4 3`、`RadiusX/RadiusY=0`。边界为两端图格的外边界（`min(x) → max(x)+1`，纵同理），因此覆盖端点及之间区域；随 zoom 缩放。搜索定位框仍为实线/圆角4，测距框为同色虚线/直角。`_measureFlashTimer` 在 B 后镜像 120ms×8 步，结果 pill 与预览行为沿用阶段13。
- 阶段 14 搜索重置：`SearchResetButton` 与 `SearchGoButton` 同排、位于定位之后；搜索卡下行只留“上一处/下一处”。150% 字号且最窄窗口下实测同排且无溢出；`SearchButtonsSameRowWithoutOverflow=true`。重置语义与阶段13一致（清空文字/结果/序号/定位框/搜索缓存，不动视口或地图色块选中）。
- 阶段 13 世界信息：`WorldPage` 顶部概览卡保留，原“世界参数”和“存档内容”两张 `CardStyle` 卡合并为一张 `WorldInfoCard`（标题“世界信息”）；卡内保留 `Tag="WorldInfoGroup"` 的轻量分组标题“世界头部”“存档计数”，17 个头部字段 + 5 个计数按两列 label/value 行（`TextWrapping=Wrap`，长内容如 Boss 三行自适应）。所有字段顺序与值保持，`WorldInfoUsesUnifiedCard` / `WorldInfoFieldsPreserved` 为 true。
- 悬停：`ViewportCanvas` 用**已显示帧**的 `ViewportFrameInfo` 把鼠标物理像素中心映射到 `(tileX,tileY)`（`PickTileAtPixel`），只在信息变化时发 `HoverChanged`；单击释放只经 `HoverClicked` 更新固定。阶段 9 的“悬停识别”在静态标题下显示 **识别对象** 名称区与“墙 / 液体 / 环境”三个辅助字段；`HoverFieldLabels=["墙","液体","环境"]`。身份优先级为整箱热区→active Tile→仅墙→仅液体→“无识别对象”。宝箱内容托盘复用阶段 8 的图标/名称/数量布局，缺图标写“贴图不可用，仅显示名称”。拖拽中暂不重算，释放后更新。
- 阶段 9 名称：`TileNameCatalog` 覆盖全部 754 TileId；`DisplayNameCatalog` 覆盖全部 367 墙、20 矿名与 153 箱名；`ItemNameCatalog` 覆盖全部 6170 ItemId（未知回退“物品 #id”）；`TileStyleNameCatalog` 只包含门 10/11、吊灯 34、雕像 105 的 653 个 U/V 帧键。有限 U/V 未命中时回退类型级 Tile 名，不猜具体样式；不包含 TileEntity。
- 固定：`MainWindow` 的 `_pinnedHover` 是类型化引用（Tile/Wall/Liquid/Chest + anchor/record）。固定时悬停不抢占显示；鼠标移开、缩放平移、切页、地图色块重置、导出都保留；点另一对象更新、同对象再点取消、Esc、取消固定按钮、点空白取消；成功重开世界清空。整箱热区由 `ChestHitIndex` 按 Chests 节 `(X,Y)` 锚点与 TileId footprint 建立（2×2 箱/陷阱箱、3×2 梳妆台），所有格均 active 且同 TileId 才扩矩形；重叠取后记录，不合并内容物。
- M4 文案：界面、状态栏、工具提示、世界信息、导出说明、悬停与环境证据已改为中文技术用语（图格/区块/标记/视口/缩放/报告/标记清单/地形着色器/图格色表等）；品牌名、按键名、命令/参数原文和文件格式保留。导出日志窗口仍原样展示命令行诊断输出。
- 环境（阶段 8，取代 M3）：`NearbyBiomeCatalog` 读取 schema v2 `data/biome-evidence.json`，对悬停 tile 居中的 **169×124 Wiki 扫描框**按 active 前景 `TileId` 独立计票；允许证据重叠/兼容类别同时达标。使用 Wiki 门限（雪原1500、沙漠1500、腐化/猩红300、神圣125、丛林140、发光蘑菇100、地牢250，含向日葵/敌对阵营修正和 Skyblock 300）；无明确官方数值或仅代理墙/位置条件的类别标“近似”，森林是无其他达标时的默认。墙、液体、天空、渲染颜色/贴图不投票。旧的 65×65 / ≥128 / 1.5× 资料仅存在于历史文档/校准 JSON。
- 图格色块图例：世界加载时用 `TileHistogram.CountActiveTiles` 扫一遍 chunk，按整幅世界实际出现的 active tile id 聚合（用户世界 206 类 / 11,044,425 格），从 `TileNameCatalog`（`data/tile-names-zh.json`）取中文名并用 `TileColorTable.GetTileColor` 画色块；行显示中文名与数量，按数量降序。未收录 id 回退“图格 #id”，不含墙、液体、天空。
- 阶段 7B 贴图（质量升级）：GUI 连续视口在 zoom≥0.5（8 px/图格）且找到本机 Terraria `Content/Images` 时按 terramap.cc 纹理模式显示图格、墙、液体和树装饰 XNB 贴图；fit/低缩放继续 TerraMap 动态色。选帧、墙缝、锚点、斜率、paint/echo、液体/树装饰规则见 `docs/stage-7b.md`。阶段 8 的路径优先级为 `TERRAMAP_TEXTURE_ROOT`（旧 `TERRAMAP_TEXTURE_DIR` 兼容）→ 便携/用户上次目录 → Steam 注册表/库清单 → 常见路径；`TERRAMAP_TEXTURE_AUTODISCOVERY=0` 可关闭自动探测，`TERRAMAP_DISABLE_TEXTURES=1` 关闭贴图。找不到/出错在页眉下非模态提示条说明，并提供“选择安装目录…/重新检测”；旧的关于页 `TextureStatusText` 已删除。绿色版带 `terramap.portable`，配置在 `portable-data/settings.json`，不把解码贴图像素缓存放进绿色目录。
- **图格图例只在 GUI 显示，不写入导出地图**：阶段14起整图导出甚至没有顶部图例带或文字；画布宽高等于 `mapPixelWidth/mapPixelHeight`。
- 读取世界在后台线程进行，UI 显示遮罩进度；导出在独立 `terrascope export` 进程中运行，可取消，UI 不冻结。导出时页眉小转圈 `正在导出地图…` + 可用“取消”；无旧导出卡/进度条/日志框。成功、取消是底部居中非模态 toast，4 秒自动消失；失败 toast 常驻，按需“查看详情”看完整 stdout/stderr，可复制命令。Esc 仍只取消悬停固定，不取消导出。`保存窗口` 以当前 SKImage 帧（含当前高亮）为底，按视口帧→搜索定位框→测距框的顺序合成到 PNG；含第一点后未完成的测距预览，不含坐标/结果文字、小地图、底部提示或整窗 chrome。
- 地图色块双排序（阶段 11 后续修订）：标题行的排序控件改为**与右侧“重置”同款式的 `GhostButtonStyle` Button**（`TileLegendSortButton`，显示当前 `数量` / `名称`，点击在两模式间切换；Tooltip 说明方向）。默认数量；`数量`=全局 active 数降序（并列走名称规则→TileId），`名称`=完整无声调拼音的字典序（并列原显示名 ordinal→TileId）；非汉字开头的名称排全体中文后。拼音键来自随仓库的 `data/tile-name-pinyin-zh.json`（pypinyin 0.56.0 生成，生成期依赖，MIT）。不持久化（不用 `ui-settings.json`，不改 `settings.json`），同一窗口重开世界保留，重启默认数量；切换不清选中/搜索，滚动跳顶；搜索先过滤再排序，清空恢复当前排序；数量文本始终为全图计数。搜索框占位仍为“物品/编号”。
- 字体缩放功能已删除：正常界面固定 100%（正文 15 DIP、说明 13 DIP、页面标题 27 DIP）；没有字号选择器、偏好文件持久化、`TypographyManager`、`--legend-font-scale` 参数或 `WithLegendFontScale`。导出地图图例固定 `fontSizePx=16`（CLI 报告也不再写 fontScale/fontSizePx）。
- 阶段 7A 最终态颜色：TEdit palette v3 及其 snow/ice/liquid/sky overrides 已删除；TerraMap 1.4.5 完整动态规则为唯一默认，无需开关。阶段 8 的“边界与数据”卡不再显示动态色/调色板实现说明，图例示意色仍取 profile option0，画面仍由 `TerraMapColorResolver` 逐格动态计算。CLI 的 `--terramap-colors` 已删除；旧 `--colors` 只替换展示元数据，不改变动态地形规则。导出报告 `tables.tileColorStyle` 与 `tilePaletteId` 都是 `terramap-1.4.5-dynamic`。完整规则、JS oracle 与来源见 `docs/stage-7a.md`。
- 右侧栏遮挡修正（阶段 6 历史）：`MapPage` 右列 300→320 DIP。阶段 11 为使 1.5× 字号也不裁切，地图色块计数列从固定 72 改为 Auto 且 MinWidth=96，名称列左右 Margin 缩为 2/4；`mapSidebarClippedText=[]` 且 1.5× 字号后的 `sidebarClippedAt150=[]`。阶段 11 smoke 用 `stage8/stage9/stage10/stage11.checksPassed=true`；标题/副标题可换行，动作组按实测宽度单行→移到标题下一行→按钮内换行。
- 没有写回 `.wld` 的路径。导出按钮写出的只有用户选择的输出图及其相邻 report/markers，仍由 CLI 负责。
- 窗口拖放、Ctrl+O 和组织文件对话框均可打开 `.wld`。`--smoke` 是离屏开发者自检，不会弹文件对话框。

## 代码结构

| 文件 | 职责 |
|---|---|
| `App.xaml` / `App.xaml.cs` | WPF Application 资源字典；`--smoke` 离屏自检；启动时应用主题并打开命令行世界 |
| `ThemeManager.cs` | 从 Windows 10 系统强调色派生并通过 `Application.Resources` 更新画笔 |
| `MainWindow.xaml` | 全部页面、卡片、导航与控件的 Windows 10 风格布局 |
| `MainWindow.xaml.cs` | 世界异步加载、三页切换、公共页眉、导出反馈 toast/详情、CLI runner 调用、文件拖放与快捷键；右侧栏文字裁切诊断；仅 smoke 的根字号注入 |
| `Core/Catalogs/TileNameCatalog.cs` / `ItemNameCatalog.cs` / `TileStyleNameCatalog.cs` | 754 TileId、6170 物品中文名与有限 U/V 表加载/回退 |
| `Core/Catalogs/TileNamePinyinCatalog.cs` | 754 条拼音排序键加载、中文开头判定、`数量`/`名称` 总序比较器 |
| `Core/Model/TileHistogram.cs` | active TileId 全图计数；阶段 11 同时收集 ≤256 格的稀疏 TileId 完整位点（用于 fit 定位符） |
| `Core/Items/ChestHitIndex.cs` | Chests 记录锚点→2×2/3×2 整箱热区索引、占用校验与重叠规则 |
| `Core/Input/ClickGestureTracker.cs` | 4 DIP 点击/拖动阈值（可单测，不依赖 WPF） |
| `Core/Catalogs/TerraMapColorProfile.cs` | 唯一 TerraMap 1.4.5 动态色 profile 加载/校验（754 tile options、367 walls、wall fallbacks、4 liquids、32 paint） |
| `Rendering/TerraMapColorResolver.cs` | TerraMap 动态规则移植：frame/context 选项、paint HSV、echo、液体/墙/天空层 |
| `Rendering/Textures/XnbTextureReader.cs` | MonoGame ContentReader 的 XNB Texture2D 解码桥（MS-PL 参考 TEdit）；纯 CPU，不创建 GPU |
| `Rendering/Textures/TerrariaTextureSet.cs` | 本机 `Tiles_<id>`/`Wall_<id>`/named sheet 懒加载、256MiB LRU、按选帧切片、缺图回退与状态计数 |
| `Rendering/Textures/TileTextureMetadata.cs` | schema v2 的 terramap.cc/TEdit 选帧数据：tile 属性、base/blend/grass 规则、墙/gemspark 帧表、anchor/wrap |
| `Rendering/Textures/TerrariaTextureLocator.cs` | 环境根、记忆路径、Steam 注册表/库清单与常见路径探测；规范化安装根/Content/Images |
| `Rendering/Textures/TileTextureFraming.cs` | terramap.cc R/P/I/N/M/L/E/z/B 的 C# 移植 + 可复用 workspace：邻接选帧、墙缝、特殊UV、锚点、树装饰 |
| `Rendering/TextureTerrainCompositor.cs` | zoom≥0.5 的 sky→wall→liquid→tile→decoration 合成、shape、paint、echo alpha、液体 sprite、回退与快速路径 |
| `data/tile-texture-metadata.json` | schema v2 terramap.cc/TEdit 选帧元数据：742 个显式 tile、规则表、17 wrap、wall/gemspark帧；无游戏像素 |
| `data/terramap-1.4.5-color-profile.json` | 动态色数据（来源快照与许可见 docs/licenses/TerraMap-MIT.txt） |
| `Controls/ViewportCanvas.xaml(.cs)` | 连续相机 WPF 宿主；后台单 worker、最新请求优先、DPI 感知位图转换、鼠标/键盘连续平移缩放、fit、PNG 快照 |
| `Services/ExportCliRunner.cs` | 查找 `terrascope.exe` 与色表；启动/读取/取消 CLI export 子进程 |
| `Controls/ViewportFrameInfo.cs` | 一帧连续渲染的只读摘要与 `ViewportInteractionSample`（queue/render/bitmap/apply/端到端/间隔） |
| `Rendering/ContinuousViewportRenderer.cs` | 连续相机数学、fit/锚点/像素中心采样、tile-run 与低倍采样；阶段 11 起无 Marker 叠加。高亮为 100% 去饱和+30% `#E6E6E6`，2–4px 红色联合外轮廓与外 1px 深/1px 白双光晕；tile<2px 的稀疏选中色块加 7×7 图例色定位符（zoom≥0.5 用 tile-run 批处理） |
| `Core/Items/ItemMarkerIndex.cs` | marker 的 chunk 空间索引与 tile 最高优先级查询 |
| `Core/Analysis/NearbyBiome.cs` | 169×124 Wiki 扫描框、逐类别门限/修正项、重叠证据和“近似”标记的分类器 |
| `Core/Catalogs/DisplayNameCatalog.cs` | 墙、矿名、箱名的中文显示名覆盖（英文稳定 key 不改） |
| `Controls/ViewportHoverInfo.cs` | 悬停映射的 tile 与 tile 内分数记录 |
| `Assets/Terramap.ico` | 应用图标 |
| `Assets/Fonts/KingHwaOldSong.ttf` | 内嵌 WPF Resource：京華老宋体 v3.0，中文字体，33,259,644 bytes |

界面使用同一 `TileColorTable` 与相同的 Tile→Wall→Liquid→Sky 合成语义（连续路径有经逐像素一致性测试的 fast lookup），世界信息只读 `WorldDocument`；整张导出走与 CLI 共用的 `terrascope export`。CLI 的整数 `ViewportRenderer`、其 stamp cache 与基准不改；GUI 连续路径不用 stamp cache。

## 验证

- `dotnet build src/Terramap.Gui/Terramap.Gui.csproj -c Release`：成功，0 warning / 0 error。构建产物为 framework-dependent WPF；发布在 `artifacts/gui/`。
- `--smoke <world> <outdir>`：阶段 14 当前 125% DPI 下使用提供的 `lorian的世界.wld` 验证：`smokePassed=true`、初始视口在 `(4200,1200)`、zoom 1、16 px/tile、视口 1108×875 px、可见 70×56=3920 图格、访问 4 个区块；fit 帧 `zoom=0.008244047…`、可见 20,145,600 图格、5016 个区块，然后恢复 zoom 1。提交截图使用 `TERRAMAP_DISABLE_TEXTURES=1`，贴图状态为回退；这次 smoke 末尾还重新打开同一世界，所以 working set 1074.7 MiB、peak 1115.5 MiB 包含两次加载，不当作性能指标。`stage8.checksPassed=true`、`stage9.checksPassed=true`、`stage10.checksPassed=true`、`stage11.checksPassed=true`：右侧为悬停识别/地图色块两卡，`findInstanceUiRemoved=true`；公共页眉三页均为 `打开世界/保存窗口/导出地图`，无世界时保存/导出禁用、有世界后启用；1120 DIP 时单行，1.5× 测试字号折到第二行且 `HeaderClippedText=[]` 与 `sidebarClippedAt150=[]`；占位“物品/编号”输入后隐藏、清空恢复；搜“雪”2 项、空态与清空 206 类恢复通过；旧导出卡与旧统计控件全部缺失，`mapSidebarClippedText=[]`。
- 悬停自检：由 `FirstChestHitTiles` 选一个有内容的 2×2 记录，逐个格走 `OnViewportHoverChanged` 同一呈现路径并截 `ui-hover.png`；当前 `hover` 为对象 `宝箱`、墙 `诅咒蓝瓷砖墙`、液体无、环境 `地牢（近似）`、8 条中文“名称 ×数量”内容物（“食人鱼枪 ×1”…）。四格都命中同一整箱，`ui-hover-pinned.png` 是固定状态。禁用贴图时 `chestTextureNoticeVisible=true`，文字“贴图不可用，仅显示名称”。`stage9.checksPassed=true` 覆盖固定、取消、重开清空与按钮框审计。离屏 smoke 没有真实指针，click/pin 通过同一处理方法驱动，不声称测试了真实鼠标事件的物理命中；4 DIP 手势和屏幕→tile 数学在单元测试覆盖。
- `Terramap.Tests` 为 **629/597** 项（带/不带外部世界），`Terramap.CliTests` 为 **114** 项。验收后修订新增核心 11 条：fixture 的 Spawn 边界与职业映射各 4、用户世界职业覆盖与精确 spawn 各 1、7 色板顺序/默认色 1；CLI 新增 `parse --json` SpawnX/SpawnY 1 条。阶段13 再移除 6 条 tModLoader 核心断言并新增 1 条 Spawn=0/越界无效校验，CLI 移除原 tModLoader 4 条并新增 2 条“残留 `.twld` 被忽略/旧字段不出现”断言；当前为 629/597/114。阶段 12 批 3 曾新增 9 条（小地图 64×18 比例/3 点动态色采样/字节确定性 3 条当时保留；tModLoader 6 条已随阶段13 移除）；阶段 12 批 2 新增 `RunAnnotationStoreTests` 11 条（sidecar 命名/round-trip/不写 `.wld`/坏 JSON/字段校验/GUID mismatch/merge/backup）；阶段 12 批 1 新增中文导出选项、`ChestItemIndex` 分组/搜索、世界进度早期字段断言；阶段 11 新增 100% 去饱和、红框 2/3/4px、深/白双色 1px 外光晕、fit 稀疏定位符、排序（数量/名称/并列/非中文）、连续视口无 Marker 叠加断言；阶段 10 的空选择字节一致/多 TileId 联合/贴图路径继续通过。`TileNamePinyinCatalog` 覆盖全部 754 名称，生成键全部为小写 ASCII；`TileHistogram.CountActiveTilesWithSparsePositions` 只返回完整的稀疏位点列表。
- 阶段 12 批 1/2 回归：`clickableControlStyleChecksPassed=true`（24 Button、3 RadioButton、实化 ListBoxItem 均 BorderThickness≥1、MinWidth/MinHeight≥32、FocusVisualStyle 非空；排序按钮与重置按钮使用同一 Style 引用）；stage9 的悬停固定/取消/重开清空、四格整箱命中、8 条中文物品、导出前后与重新加载标记继续 true。`ui-hover.png`、`ui-hover-pinned.png`、`ui-highlight.png`、`ui-highlight-sparse-fit.png`、`ui-export-*.png`、`ui-header-150.png`、`ui-search.png` 与 overview 已刷新。
- 阶段 12 批 1 回归日志与证据在 `artifacts/stage12/`；默认 1px 导出已按确认更新为 **`b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`**（旧英文图例的 `d2ce7f89acbe3914dd495b547788927a1ee9218e3a8bf1080b148943ccb3ddd7` 仅作为 before 记录）。`stage12.search.checksPassed=true` 覆盖图格/箱子物品搜索与统计、上一个/下一个/居中、坐标跳转、选中保持、收藏/最近持久化、导出选项默认值/切换和搜索截图；最后一次 smoke 的宿主剪贴板被锁，`复制种子` 走“复制种子失败”的已处理路径（`seedCopied=false`、`seedCopyHandled=true`），不崩溃；此前一次 smoke 的 `seedCopied=true` 证据在 `artifacts/stage12/seed-copy-success-gui-smoke.json`。
- 阶段 11 高亮性能：当前同机重测的无高亮 pooled p50 29.56 ms、高亮 58.57–59.74 ms（约1.98–2.02x）；阶段10留档的是无高亮11.19–17.18、高亮26.42（1.54–2.36x）。当前无高亮自身也变慢约2倍，故不把绝对 ms 直接归因；相对倍率落在阶段10范围。fit 高亮 p50 266.98–302.38 ms（无高亮122.55），相对2.18–2.47x。细节同见 `artifacts/stage11/benchmark/`。
- M4 字体 smoke：正常运行的 `typography = { fontFamily: KingHwaOldSong, fontFallbackInUse: false, noticeVisible: false, bodyFontSizeDips: 15, captionFontSizeDips: 13, sectionTitleFontSizeDips: 16 }`；设 `TERRAMAP_FORCE_FONT_FALLBACK=1` 强制缺字体时 `{ Microsoft YaHei UI, true, true, 15, 13, 16 }`，提示可见，退出 0。该回退截图 `artifacts/gui/ui-font-fallback.png`、结果 `artifacts/stage5/m4-font-fallback-smoke.json`；正常 smoke 的 `typography` 字段在 `gui-smoke.json`。
- 阶段 12 批 3 回归：`stage12c.checksPassed=true`。小地图可见、图片就绪、尺寸 **260×74**；无外圈标题且 padding=3（`minimapChromeTrimmed`）；初始视口矩形合法；两次导航及 zoom 2 后 `MinimapBuildCount` 与开始前相同。zoom 1 点 (0.25,0.5) 后中心=(2100.5,1200.5)、zoom 仍 1、矩形移动；设 zoom 2 后点 (0.75,0.25) 后中心=(6300.5,600.5)、zoom 仍 2、`ui-minimap.png` 存在。旧 tModLoader 边界测试已在阶段13 随功能删除。最终断言 `spawnButtonLabelled/spawnDataValid/spawnNavigationCentered/spawnSetsOneX=true`：`出生点` 标签、用户世界 spawn=4196,407、zoom 2 下跳到 (4196.5,407.5) 并精确设为 1×。
- 阶段 12 验收后修订回归：`coordinateSearchRemoved=true`（输入 `25, 25` 无结果、无闪烁、相机中心不变）；`worldInfoNpc=true`（用户世界 12 条 NPC 都映射为中文职业：商人/护士/树妖/向导/老人/爆破专家/染料商/油漆工/渔夫/高尔夫球手/动物学家/书呆子史莱姆）；`worldInfoProgress=true`（三行换行：已击败 / 未击败 / 后期Boss/节日事件未记录）；`measurementText=3x4`；`minimapChromeTrimmed` 为 true。阶段13 的 `stage13.checksPassed=true`：`WorldInfoUsesUnifiedCard/WorldInfoGroupTitlesPresent/WorldInfoFieldsPreserved=true`；搜索重置前后状态逐项为 true（文字/结果/闪烁/序号/摘要/禁用、视口与色块选择不变，`ui-search-reset.png`）；无效出生点副本（SpawnY=0）的按钮禁用、信息无效、请求拒绝、feedback 提示、视口不变、恢复原世界全 true（`ui-invalid-spawn.png`）；测距的 `measurementResultBesideButton/measurementResultStyleMatchesOverlay/measurementHighlightStyleMatchesSearch/measurementFlashStarted/measurementFlashFinished=true`。
- M1 自检字段：`tileLegend.distinctCount=206`、`totalActiveTiles=11044425`、`namesContainAsciiLetters=false`；`ui-map.png` 含新的右侧图格图例，overview 已刷新。
- 同一 `--smoke` 还会通过 `ViewportCanvas.SaveCurrentFrame` 把当前视口保存为 `artifacts/gui/smoke-viewport.png`（`viewportSnapshotExists=true`，含当前高亮；阶段11起无视口Marker），验证“保存窗口”按钮的无损 PNG 路径；`overview.png` 是三页固定 100% 截图的三列概览。
- `--smoke <fixture> <outdir> --export-check`：通过 `window.RunExportMapForSmokeAsync` 走完整 UI 导出状态机，覆盖 success、`取消` 以及失败（输出位置是已存在目录导致 CLI 退出 4）；成功/取消 toast 4 秒后自动消失、失败 toast 4 秒后仍在且 `查看详情` 可用、关闭有效，按钮/页眉在 busy→结束正确恢复。`exitCode=0`，PNG 生成；默认 `reportExists=false`、`stage10.exportFeedback.defaultReportAbsent=true`、`markersExist=false`。可通过 CLI 显式 `--report <json>` 生成可选审计报告（仍无 markers/legend/worldOreChoice，保留 6 条数据层断言）。
- 自检结果保存在 `artifacts/gui/gui-smoke.json` 与 `gui-smoke-export-check.json`；阶段15起默认 GUI 导出不再生成 report 副本（显式 CLI `--report` 仍可）。本轮 125% DPI 截图为 1988×1204；`artifacts/stage6/before/` 保留 M4 时的历史 DPI 对照图。
- 阶段 7A 最终态 GUI smoke：默认即 TerraMap 动态色，无风格切换步骤；`gui-smoke.json` 的 `colorStyle.styleId=terramap-1.4.5-dynamic`，`--export-check` 的导出报告 `tileColorStyle=terramap-1.4.5-dynamic` 且退出0。旧 v3 对动态色的差异量作为已删除历史留档在 `artifacts/stage7-research/removed-v3-vs-dynamic-color-diff.json`。
- 阶段 7B GUI smoke：提交到 `artifacts/gui` 的截图/`gui-smoke.json` 用 `TERRAMAP_DISABLE_TEXTURES=1` 采集（`texture.available=false` 是预期，避免提交真实贴图截图）；真正本机贴图 smoke 只把数值 JSON 存入 `artifacts/stage7b/real-texture-smoke.json`：`available=true`、`initialViewportTextureRendering=true`、`fitViewportTextureRendering=false`、`failureCount=0`、`initialTexturedTileCells=1904`、墙0（该中心无墙）、fallback0。贴图基准 `textured-viewport-benchmark.json`：自动选帧+wall seam+液体/装饰版，pooled p95 **29.43ms**、p50 13.53、p99 31.68；zoom0.5 p95 31.68ms 最高；目标33.3ms通过。
- M2 连续视口基准见 `docs/stage-5.md` 与 `artifacts/stage5/m2-continuous-*.json`：1920×1080 两次 zoom≥1 p95 11.63/11.27 ms、fit p95 23.08/22.31 ms、首帧 62.3/51.7 ms；1084×792 p95 5.71 ms、fit 13.15 ms、首帧 44.8 ms；全部通过目标。单帧 smoke 的 `frameMilliseconds` 是含 JIT 的首帧，不当作百分位指标。
- 仍需人工目视确认的：系统强调色与当前机器配色下的对比度/主观风格，以及窗口缩放/多显示器上的边缘情况。本轮没有用户字号设置或深色主题；有仅 smoke 的 1.5× 根字号夹具。

## 边界

- 只有只读浏览和导出；没有 TileEntities 渲染、WorldGen 还原、`.twld`、写回 `.wld`、GUI 内 seed 生成或修改游戏。
- 当前只有 Windows 10 浅色 Fluent 外观；不跟随 Windows 深色应用模式，也没有 Windows 11 的 Mica/Acrylic。
- 阶段 11 起 GUI 连续 viewport 不再叠加 Chest/Pot/Ore Marker（数据层与悬停识别保留）；阶段14起静态 CLI export 也不再画 Marker/图例；CLI `viewport` 仍不含 marker/图例叠加。导出日志中的命令行原始 stdout/stderr 仍为英文诊断文本。阶段 11 没有增加新的第三方运行库；pypinyin 仅用于生成 `data/tile-name-pinyin-zh.json`（MIT notice）。
- 阶段 8 没有新增第三方程序库；继续使用 SkiaSharp、MonoGame 与 .NET 8 WPF。33,259,644-byte 京華老宋体 TTF 仅作为 WPF Resource 嵌入，字体元数据/授权依据见 `docs/licenses/KingHwaOldSong-NOTICE.txt`。阶段 8 只可能持久化纹理根：绿色版写程序目录 `portable-data/settings.json`，非绿色版写 `%LOCALAPPDATA%\Terramap\settings.json`；不写世界/仓库，不把贴图像素复制到便携目录。
