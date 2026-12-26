# 阶段 12 批 3：小地图与 tModLoader 基础模式

> 注：小地图外圈文字/边框与“出生点”按钮的后续修订见 [stage-12d.md](stage-12d.md)。**本页的 tModLoader 检测、基础模式提示与 `.twld` 相关实现已在阶段 13 按用户要求整体删除，以下相关小节仅作历史记录，不是当前功能；阶段13 后仅支持原版 `.wld`，不解析 `.twld`。**

状态：**批 3 已实现并完成回归**。本批实现功能 **6 小地图/鸟瞰导航** 与 **11 tModLoader 世界** 的首版边界；功能 5 图层开关、9 矿石热力图保持取消。未改连续视口纹理/高亮采样；小地图使用同一 TerraMap 动态配色但独立生成，不参与主视口像素管线。

## 1. 鸟瞰导航（功能 6）

### 生成

- 新增 `Terramap.Rendering.WorldMinimapBuilder`，输出 `WorldMinimapBitmap(Width, Height, byte[] Bgra32)`。
- 世界加载的后台任务中，在扫描直方图之后生成一次：默认宽 260，高按世界比例（用户世界 8400×2400 → 260×74）。每输出像素取对应 tile 中心，调用与主视口相同的 `TerraMapColorResolver.GetColor`，写出 BGRA32。不读贴图、不做纹理合成、不另引入渲染后端。
- 小地图只在打开世界时构建一次；`MinimapBuildCount` 在缩放/平移/小地图点击过程中保持不变。
- 尺寸上限/下限（64–512 宽）和小图纵横比由 builder 确保；该图只在内存中，不写磁盘、不是游戏素材。

### 导航与视口矩形

- 地图视口左下角的 `MinimapPanel` 包含 `MinimapImage`（世界小图）与透明 `MinimapOverlayCanvas`；当前视口用金黄色 `MinimapViewportRect` 标出；它不参与保存窗口（保存的是 SKImage 帧）或整图导出。
- `ViewportCanvas.CenterOnTilePreservingZoom` 是新增的导航方法：只移相机中心，不改变 zoom。若当前是 fit，点击小地图会调用 `CenterOnTile`（至少 1×），否则保持当前 zoom（smoke 在 zoom=2 时验证）。
- 小地图的鼠标 DIP 坐标按 `fractionX/Y = point / MinimapHost` 映射到 `floor(fraction × TilesWide/High)`，clamp 到合法图格。
- 左键按下立即导航并 `CaptureMouse`；按住移动持续导航（拖动）；释放或丢失 capture 结束。小地图本身拦截鼠标，避免同时触发主地图拖动/固定；overlay 在 map page 内，不改变其他对话框/按钮。
- `OnFrameRendered` 用 `ViewportInfo` 重算可见区域：以 `WidthPx / TilePixels` 得可见 tile 数，围绕 `CenterTileX/Y` 计算范围并 clamp 到世界，按小图尺寸换算矩形。视口平移、缩放、窗口大小改变后矩形更新；小图采样不重算。
- 小地图在打开世界后显示；无世界时隐藏。小图不读取标记/注释、不改变选中/高亮，也不会写 sidecar。注释/测距 overlay 与它共存。

## 2. tModLoader 首版边界（功能 11）

### 检测

- 新增 `Terramap.Core.Saves.TModLoaderSupport`：`FindSidecar(worldPath)` 只检查同名 `Path.ChangeExtension(worldPath, ".twld")` 是否存在；`HasSidecar` 同理。**从未读取 `.twld` 内容**。
- 未改变 `WorldVersionProfile` 的 `194–329` 范围/已知识别；没有 tModLoader 专用版本号或放行分支。
- CLI `parse --json` 继续输出 `IsTModLoader`，并新增：
  - `TModLoaderSupportLevel`: 有 `.twld` 时为 `"base-only"`，否则 `"vanilla"`；
  - `TModLoaderNotice`: 有 `.twld` 时为英文提示（明确 `.twld is not parsed`）。
  - 文本 summary 在 `IsTModLoader: true` 时附 `TModLoaderSupportLevel: base-only` 与同一 notice。
- GUI 按同一 helper 检测；`IsTModLoaderWorld`、`TModLoaderNotice`、`TModLoaderSidecarPath` 为当前世界状态。

### 打开成功时

- `.wld` 版本在 194–329 且可按现有原版布局读完：仍会打开地图，但状态明确为**基础数据模式**。
- World Info 的 `tModLoader` 行显示中文提示；窗口标题追加 ` · tModLoader 基础数据`；打开后显示常驻 toast：
  “检测到 tModLoader 附属文件（.twld）。当前只尝试按原版结构读取 .wld 的基础数据；未解析 .twld，模组图格/物品/事件与渲染可能不完整，不保证完整支持。”
- 不对 `.twld` 做猜测解析，不用模组数据补洞。

### 打开失败时

- 若已检测到 `.twld` 而读取/原版布局解析抛错，`TModLoaderSupport.FormatLoadFailureZh(exception.Message)` 把原始错误包成：
  检测到 tModLoader 附属文件，但按原版结构读取 `.wld` 失败；当前只尝试原版布局基础数据、未解析 `.twld`、不是完整支持；末尾保留原始错误信息。
- GUI 的 `PageNoticeBar` 显示上述“打开世界失败：…”，并由 `showErrorDialog` 决定是否再弹 MessageBox；`showErrorDialog:false` 时仍抛给调用方。
- 未知版本（例如 330）仍由原版版本门控拒绝；不扩大范围；不尝试跳过未知 section。额外非零 section pointer 等原版严格错误仍会报错，只增加上层的 tModLoader 上下文说明。

## 3. 验证与证据

构建：`沙盒地图工程.sln` Release，0 警告 / 0 错误。

- `Terramap.Tests`：fixtures **611**、带用户世界 **640**（比批2 602/631 各 +9；新增 minimap builder 3 条、tModLoader support 6 条），PASS。
  - minimap：64×18 的 fixture 结果比例、BGRA 大小；三个位置采样等于 `TerraMapColorResolver.GetColor`；同输入第二次构建字节一致。
  - tModLoader：版本常量仍 194–329；无 `.twld` 时 vanilla；写入垃圾 `.twld` 即检测为 sidecar；中英文提示均写明未解析 `.twld`；失败文案包含解析细节；读取检测不改 sidecar 或 `.wld`。
- `Terramap.CliTests`：**108** checks PASS（比 104 +4）：带垃圾 `.twld` 的 `.wld` copy 仍 `parse --json` 退出 0 且标记 `IsTModLoader=true`、`TModLoaderSupportLevel=base-only`、`TModLoaderNotice`；无侧车的 fixture 是 `vanilla`。
- GUI `--smoke <user world> artifacts/gui --export-check`：`smokePassed=true`、此前 stage8–12b 全部仍为 true，`stage12c.checksPassed=true`，包括：
  - 小地图可见、图片就绪、尺寸 **260×74**；视口矩形初始合法；`MinimapBuildCount` 在两次点击/缩放后不变（本次 smoke 开始前为 4）。
  - zoom=1 点击小地图 (0.25,0.5) → 主相机中心为 `(2100.5,1200.5)`，zoom 保持；视口矩形移动。
  - 设 zoom=2 后点击 (0.75,0.25) → 中心 `(6300.5,600.5)`，zoom 仍为 2；`ui-minimap.png` 生成。
  - tModLoader：将源世界副本配一个垃圾 `.twld` 文件，打开成功但 `FeedbackTitle=tModLoader：基础数据模式`、`WorldInfoValue("tModLoader")` 带“未解析 .twld”/“不保证完整支持”、窗口标题带“tModLoader 基础数据”；`ui-tmodloader-warning.png` 生成；`.twld` 字节未变。
  - 再用版本 330 的坏 `.wld`+`.twld` 触发失败，`PageNoticeSummary` 包含“tModLoader…未解析 .twld…不是完整的 tModLoader 支持”，捕获正常；最后重新打开原世界，恢复 vanilla 状态。
  - **仓库没有真实 tModLoader 样本**：以上只验证检测、基础原版解析成功时的警告和失败/未知版本路径；不声称真实模组世界的布局/内容/渲染已验收，也不声称完整支持。
- 默认 1px 用户世界导出 SHA-256 仍为 `b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`；小地图是 WPF overlay，不进入导出或“保存窗口”的 SKImage。
- 新证据在 `artifacts/stage12c/`：测试日志、`gui-smoke.json`、`ui-minimap.png`、`ui-tmodloader-warning.png`。`artifacts/gui/` 同步刷新。

## 4. 范围与限制

- 批 3 不实现图层开关/热力图（已取消）、用户标记/测距（批2已完成）、小地图上的注释点、贴图化鸟瞰、缩略图缓存、map 之外复用；小地图只采样动态色，不显示纹理和 Marker。
- 小地图点击在 fit 时切到 1×，否则保持当前 zoom；不改变用户选择的“适应窗口”状态除非点击小地图。
- tModLoader 不是完整支持：不解析 `.twld`、不处理模组 tile/item/event、不扩展版本门控、不从额外布局恢复。遇到真实布局差异报明确错误。
- 本轮未修改世界写回路径、WorldGen、TileEntities、GUI 跨平台。
