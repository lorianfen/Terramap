# 阶段 8：交互优化、界面精简与贴图便携化

状态：**已实现；阶段 9 已在其上更新**。本轮按已确认的设计落地；阶段 7A/7B 的渲染与色彩规则不回退。

> 阶段 9 的已确认变更：恢复“识别对象”名称区，标签改为“墙 / 液体 / 环境”，
> 旧“悬停字段恰为四项”验收已更新为 `HoverFieldLabels=["墙","液体","环境"]`
> 加独立识别对象区。详见 [stage-9.md](stage-9.md)。

> 阶段 10 已取代本文的导出入口与高亮实现：导出动作迁至公共页眉、右栏只剩两卡；
> 选中区域改为红色联合外轮廓，其他像素改灰白化（不再是旧 50% 暗化）；
> `ExportActionsInsideExportCard` 等旧字段已删除，由 `Stage10RemovedElementsAbsent`
> 与 `stage10.checksPassed` 取代。下文保留阶段 8 当时记录。详见 [stage-10.md](stage-10.md)。

## 界面精简

- 地图右侧栏当时是三个顶层卡片：**悬停识别 / 地图色块 / 导出地图**（阶段 10 起导出入口移到公共页眉，只剩前两张）。原“视口状态”卡删除，导出动作不再嵌套在状态卡内。
- 阶段 8 当时悬停字段只剩静态标题、**墙**、**液体**、**环境**。旧图格名/ID、图格坐标/格内位置、标记字段和群系证据串从 XAML、代码与 smoke 结果移除；不留下隐藏的空行或绑定。**阶段 9 已恢复独立的“识别对象”名称区并明确更新这一旧断言**，不保留“恰为四项”或旧标签。
- 宝箱悬停时在标题下显示条件托盘：箱名、逐行图标 + 名称 + ×数量。空箱显示“空箱”；内容物不可用显示“内容物不可用”；缺图标显示 **“贴图不可用，仅显示名称”** 或“部分物品贴图不可用，仅显示名称”。
- 页脚只保留 `Terramap 桌面浏览器 · 本地 · CPU 渲染`（沿用原空格）。打开/回退错误进入地图页顶部非页脚提示条；导出进度/结果/日志仍留在导出卡；成功打开世界不再占用页脚。
- “回到中心”从地图卡底栏移到顶部缩放工具组；“实时视口”后的分辨率/毫秒串、地图底栏的可见/采样/区块/标记串、全部 `Side*` 控件删除。左上角 X/Y/缩放保留为导航标识，页面不常驻性能调试条。`ViewportFrameInfo`、`LastFrameInfo` 和 `FrameRendered` 仍供悬停命中、保存视口、smoke 与基准使用。
- “指南与关于”页为一张“边界与数据”卡，三节 **说明 / 功能 / 相关许可**。许可节包含 TEdit MS-PL、TerraMap MIT 与 package.json ISC 的冲突声明、内嵌京華老宋体版权说明，以及：**“贴图从用户本机已有的 Terraria 安装读取，不随工具分发；自动探测只是定位本机已有安装。”** 构建输出现在随包带 `THIRD_PARTY_NOTICES.md` 和完整 `licenses/`。

### 地图色块与高亮（阶段 10 已替换为红框+灰白）

- 所有用户可见“本图图格色块”统一改名“地图色块”；列表仍只统计**前景图格**，不含墙/液体/天空。
- 列表 `SelectionMode=Multiple`，点击条目可多选；`_selectedTileIds` 独立于列表可见行，筛选不改选中集合。筛选重绑定时抑制 `SelectionChanged` 并恢复所选条目。
- 高亮是渲染层逐帧状态，不是静态改图：选中集合以不变集合随每个 `RenderRequest` 传给渲染器。选择不改相机，拖拽/缩放/适应窗口不清选择；打开另一世界清空。**重置只清空选择，不动相机/缩放/筛选。**
- 调制发生在天空/墙/液体/图格合成之后、marker 之前：选中前景图格的像素保持原值（保留贴图原有 alpha），其他最终像素的预乘 alpha 乘 0.5，再 source-over 到固定的地图衬底 `0xFF141414`。不是 50% 灰蒙层，也不分层各乘 0.5。marker 不被调暗。
- 纯色路径与贴图路径共用同一逻辑 TileId 遮罩；遮罩从 `TileCell.TileId` 得到，不按渲染颜色判断。空选择时输出字节一致；有选择时只多一次全帧 pass。窗口 PNG 按所见即所得包含高亮；整图静态导出和 CLI 完全不受影响。

## 贴图定位与绿色便携

- 当前/历史 7B **没有**持久 PNG 解码缓存，只有进程内 256 MiB LRU；阶段 8 不增加“随绿色文件夹”的游戏像素缓存。`%LOCALAPPDATA%` 中从未存在旧设计所说的 PNG 缓存。
- `TextureSettingsStore` 只存上次成功纹理根。绿色版带 `terramap.portable` 标记，写 `portable-data/settings.json`；没有标记则写 `%LOCALAPPDATA%\Terramap\settings.json`。便携目录只读时尝试本机用户配置并明确提示“不会随绿色文件夹拷贝”；都失败时明确说明无法保存，但本会话继续工作。
- 便携版读取时**不读**旧机器 LocalAppData；窗口和目录选择写入的路径只是提示，每次先验证 `Tiles_0.xnb`（或 PNG）。旧目录失效会跳过并显示警告，再发现本机 Steam 安装。
- `TerrariaTextureLocator.Discover(rememberedRoot)` 的优先级：`TERRAMAP_DISABLE_TEXTURES` → `TERRAMAP_TEXTURE_ROOT`（新正式名）→ `TERRAMAP_TEXTURE_DIR`（兼容别名）→ GUI 上次成功目录 → Steam 注册表 → `steamapps/libraryfolders.vdf`/`appmanifest_105600.acf` → 常见 Steam 安装目录。所有路径接受安装根、`Content` 或 `Content/Images`。
- `TERRAMAP_TEXTURE_AUTODISCOVERY=0/false` 可关闭自动探测（显式路径、记忆路径、手动选择仍可用），用于隐私/诊断及无安装模拟。
- 找不到时先纯色渲染，在地图页顶部给出非模态提示“未找到 Terraria 安装。当前使用纯色渲染。请指定 Terraria 安装目录。”，并提供“选择安装目录…”“重新检测”“关闭”。选择成功后立即换 `TerrariaTextureSet`、重绘当前帧并写入配置，不需要重启或重开世界。`TERRAMAP_DISABLE_TEXTURES=1` 明确显示“贴图已关闭”，不催用户找目录。
- 本地 XNB 缺图/损坏继续按格回退纯色并显示失败数；无效目录、读取/写配置失败、注册表失败不崩溃。

## 箱子内容物

- 物品图标不是 7B 地图贴图管线既有覆盖：7B 只调用 `Tiles_*`, `Wall_*`, `Liquid_*`, `Tree_*`。阶段 8 新增用同一个 `XnbTextureReader` 读取 `Content/Images/Item_{ItemId}.xnb` 的懒加载入口 `TryGetNamedTexture`，不引入新的解码库。
- GUI 打开世界时加载既有 `item-catalog.json`（TEdit，6,170 个英文名）；未知 id 回退 `物品 #ID`。当前没有中文物品名称表，不声称已全量中文化。
- `WorldDocument.Chests` 按 `(X,Y)` 分组，与悬停的箱子 marker 匹配；只显示该箱子的槽位顺序。若同坐标多条记录无法唯一匹配则回退“内容物不可用”，不猜。
- 图标在 GUI 中由预乘 RGBA 转 BGRA/Pbgra32 后冻结为 `BitmapSource`，按 item id 缓存；清缓存发生在打开新世界或换纹理根时。带 `Item_*` 实测（本机 1.4.6.2，例如 159=18×32、5254=20×30、751=16×16）解码成功；阶段 8 smoke 的真实贴图运行中 8 个箱子物品全部有图标，`chestTextureNoticeVisible=false`。
- 动画图标当前没有可靠帧元数据：垂直多帧 sheet 仅在高度是宽度整数倍时取顶部的第一帧，否则显示整图并用 WPF uniform fit；没有把这个当完整动画支持。未来需从许可清晰的元数据补帧描述；缺帧描述时仍保留名称/数量。

## 环境（Wiki 口径）

数据表升为 `schemaVersion=2`，来源：Terraria Wiki《Biomes》§Biome existence requirements，修订 **1037454 / 2026-11-06**，页面引用源码 **1.4.5.8**。扫描框改为左右各 84、上 62、下 61，即 **169×124 = 20,956** 格；悬停格只是玩家位置的代理，界面不冒充玩家实际群系。

- 官方数值：雪原 1500（Skyblock 300；背景 1501）、沙漠 1500（Skyblock 300；Ocean 沙排除尚未实现，故仍标“近似”）、腐化 300、猩红 300、神圣 125、丛林 140、发光蘑菇 100（Wiki 注释的功能/背景 101/201 已记录）、地牢 250。
- 已实现修正：腐化/猩红每个向日葵 +80、每个神圣格 +1；神圣每个腐化/猩红格 +1；雪原/沙漠的 Skyblock 阈值 300。数据里的 `approximate=true` 标近似：花岗岩、大理石、天空、海洋、地狱、神庙，以及因省略海洋/深度条件而保守标记的沙漠（地牢也因中心墙只是代理而近似）。森林是“无其他达标”的默认，不是门槛。
- 证据集允许重叠（例如紫冰同时支持雪原/腐化）；多个 Wiki 兼容类别可同时显示，删除旧的 top/second 1.5× 决赛规则。逐类别独立计数，`biome-evidence.json` 的 `note` 记录规则。
- 只用 active 前景 `TileId`、Wall/位置/种子标志；**从不使用渲染颜色、贴图、液体或天空颜色**。
- 当前仍非完整游戏 `SceneMetrics` 复刻：不考虑玩家实际深度/墙前位置、向日葵特殊种子 240（Purify this）、Ocean 沙排除、全部版本差异与 Aether/Graveyard 等新类别；因此这些条件用悬停格/近似处理，不把结果称为官方生物群落。`NearbyBiomeCatalog.Classify(..., skyblockWorld)` 可在调用方给世界种子时切换 Skyblock 阈值。

## 拖拽交互

### 新增诊断

`ViewportFrameInfo.cs` 新增 `ViewportInteractionSample`，每个真正提交到 `FrameImage` 的帧记录 requestId、worker queue、render、bitmap conversion、UI apply、输入→画布提交端到端、与上一次提交的间隔、zoom/分析尺寸、render scale。`FramePresented` 事件不参与产品 UI，只给 smoke/诊断订阅。

`ViewportCanvas` 的原有 `FrameMilliseconds` 口径仍是 `ContinuousViewportRenderer.Render` 本身（与 7A/7B 对比不混用）。GUI smoke 现在：

1. 固定 1340×840 窗口、zoom1、真实贴图，预热 30 次 pan；
2. 以约 8 ms 的合成输入连续 pan 240 次（不模拟悬停分类）；
3. 拖拽中的样本只统计到释放前；随后等待完整分辨率帧并验证最终 `renderScalePercent=100`；
4. 同时跑高点选/拖拽缩放保持/重置 smoke（`ui-highlight.png`）和 UI 结构断言。

### 改前/改后

原始 JSON 不含游戏像素，带贴图 smoke 的 PNG 已删除（`before-textured`, `after-textured*`）。文件都在 `artifacts/stage8/`。

| 情况（真实贴图，合成 pan） | 改前 | 改后四次 |
|---|---:|---:|
| 真正提交帧数 | 11 | 127 / 74 / 69 / 121 |
| 输入→画布提交 p95 | 18.71 ms | **19.16 / 27.10 / 23.74 / 18.27 ms** |
| 相邻提交间隔 p95 | 125.54 ms | **25.79 / 63.29 / 66.23 / 29.59 ms** |
| render-only p95 | 9.53 ms | 14.23 / 18.96 / 18.52 / 14.43 ms |

结论：**以输入→画布提交的端到端口径，改后四次均 ≤33.3 ms（目标通过）；以相邻提交间隔的帧节奏口径，改前 125.54 ms 有改善，最好两次已 ≤33.3 ms，但另两次为 63.29/66.23 ms，中位 46.44 ms，没有稳定达到；更未达到 16.7 ms 主目标。** 改前“只提交了 11 帧”是因为旧逻辑在完成时只要已有更新请求就丢弃该帧；因此改前“已完成帧的 p95”18.71 ms 有幸存者偏差，不能单独拿来证快。原始数据保留全部样本，报告不把单次最佳值当稳定结果。

### 代码层改动

- **完成的旧一帧仍可提交**：`ApplyCompletedRender` 在同 session 且 requestId 比已应用的新时应用；只有最新请求才完成 `WaitForCurrentFrameAsync`。这减少“输入一不断、屏幕一直不更新”的饥饿。
- 请求以约 10 ms 的 `DispatcherTimer` 合并，UI 仍累加所有位移余数，不丢最终相机；拖拽中不逐鼠标移动重算 169×124 群系，也不在 `FrameRendered` 里更新悬停；释放后恢复更新。鼠标位移的真实相机总计不变。
- 拖拽中或滚轮停止前 150 ms 以 50% 输出分辨率渲染临时预览；只当逻辑 zoom≥1 时用（避免从 0.5× 跌破贴图阈值）。它**不改逻辑 zoom、像素中心、marker 投影公式，也不改正式全分辨率渲染**。停止输入/释放后生成 100% 帧，smoke 验证最终 `renderScalePercent=100`。
- `ToBitmapSource` 直接 `SKImage.PeekPixels()` 后一次 RGBA→BGRA 拷贝，去掉额外 `SKBitmap/SKCanvas.DrawImage` 和数组复制的两遍拷贝（约省 1 ms bitmap 均值的一小部分，不是大幅提速）。
- 取消策略仍是每个新请求取消旧 token；没有将未验证的“跳过 tile/复用旧帧拼边”作为默认。结论是**降低了长时间零帧饥饿、增加了提交帧数；帧间隔稳定性仍未验收通过**。

## 验证

- `Terramap.Tests`：仅 fixtures **503** checks；提供 `TERRAMAP_USER_WORLD` 时 **528** checks，全部 PASS。新增群系数值/修正/重叠/近似、纹理定位/别名/禁用、Source/highlight 断言；旧 7B oracle、7A profile、跨管线 RGBA、1×/2× 静态与视口 parity 继续通过。
- `Terramap.CliTests`：**92** process checks，全 PASS。CLI 无行为改动；GUI 固定 `--pixels-per-tile 1`，CLI 的 `--pixels-per-tile 1|2` 保留，2px 渲染/跨管线测试保留。
- **导出哈希**：用当前 CLI 运行 `export "C:\\Users\\loria\\Desktop\\lorian的世界.wld" --output artifacts/stage8/export-hash-check.png --pixels-per-tile 1`，报告 `image.sha256` 为 `d2ce7f89acbe3914dd495b547788927a1ee9218e3a8bf1080b148943ccb3ddd7`，与阶段 7A 留档 `artifacts/stage7a/world-default.report.json` 的 `image.sha256` 逐字符相同；`artifacts/stage8/export-hash-check.report.json` 留证（大 PNG/CSV 清单已删除）。当前 CLI 自阶段6起已无 `--legend-font-size` 参数；给定时应按未知选项拒绝，不是本轮改动。
- GUI `--smoke`（阶段 8 当时）：三卡 title 为“悬停识别 / 地图色块 / 导出地图”；关于卡及三节；旧控件缺失；`ExportActionsInsideExportCard=true`；侧栏无裁切；高亮在 pan+zoom 后 selected ids [0,1] 保持，reset count0/按钮禁用；真实贴图 smoke `available=true`、`discoverySource=steam`、`chestTextureNoticeVisible=false`、最终 renderScale100。禁用贴图后 `available=false`、`discoverySource=disabled`、宝箱出现“贴图不可用，仅显示名称”。阶段 10 起改用两卡、`Stage10RemovedElementsAbsent` 与页眉条件。
- 便携/clean 证据：
  - `clean-auto/`: 无 `portable-data` 的副本、无根/自动环境变量 → `source=steam`、`available=true`，`settingsPath` 指向副本 `portable-data/settings.json`、未写入旧机器 LocalAppData。
  - `clean-noinstall-simulated/`: 同副本 + `TERRAMAP_TEXTURE_AUTODISCOVERY=0`（无显式根）→ `automatic-disabled`、纯色、提示含“请指定 Terraria 安装目录”、宝箱提示可见。
  - `clean-manual/`: 同一副本用 smoke 的目录选择等价钩子指定真实安装根 → 立即 `manual` 成功、`portable-data/settings.json` 写出；`portable-data.settings.json` 留副本。
  - `clean-remembered/`: 清掉选择环境、自动探测仍关闭再启动 → `source=remembered`、贴图仍可用。
  - `clean-stale/`: 将便携配置写成不存在的 Z: 旧路径、开启自动探测 → `available=true`、`source=steam`，页面明确显示“上次保存的纹理目录已失效，已跳过。当前使用 …”。
  - 说明：这些是在同一台机器、没有应用配置并复制绿色目录的冷启动/故障注入；**不是第二台物理机器**。原机器无法移除 Steam 安装来制造天然无安装环境，故用产品开关 `TERRAMAP_TEXTURE_AUTODISCOVERY=0` 做等价的无自动探测回退测试。要满足“另一台机器”的最终验收仍需在另一台已安装/未安装 Terraria 的 Windows PC 上重跑上述 JSON 并记录。
- 已生成 `artifacts/gui/` 阶段 8 截图/自检（禁用贴图，同既有约定）和 `artifacts/stage8/` 数值基线；真实贴图运行不保留 PNG。
