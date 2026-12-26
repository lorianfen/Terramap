# 阶段 7B：本机 Terraria XNB 贴图（GUI 连续视口）

状态：已实现，等待验收。阶段 7A 已验收（见 `docs/stage-7a.md`）。阶段 7B 初版只做 basic frames/动态液体；用户指出贴图质量不好、要求向 [terramap.cc 中文站](https://terramap.cc/zh-cn/) 看齐后，已按该站当前 `textureLoader` / `viewerTextureViewport` 的纹理模式行为升级。以下为升级后的最终行为。

## 范围与数据源

- 只在 **GUI 连续视口** 启用；CLI `export` / 整数 `viewport` 仍使用 TerraMap 动态色。贴图从本机 `Terraria/Content/Images` 的 `.xnb`（或可选 PNG）读取，**不复制、不打包任何游戏贴图**。
- 本机实际安装为 Terraria **1.4.6.2**，`Content/Images` 是 14,016 个 `.xnb`、0 个 `.png`。用 MonoGame.Framework.DesktopGL 3.8.6.1 的 `ContentReader` 解 XNB（TEdit.TexturePacks 的桥接方式），解码后是 XNA 预乘 RGBA；TEdit 的 magenta / (247,119,249) 透明键继续清除。
- `data/tile-texture-metadata.json` 现为 **schemaVersion 2**，来自 terramap.cc 的 `textureLoader` bundle（2026-12-24 观察；bundle 内 source 标注 TEdit `6ed49c5ec17791d3d8b723d7f89caa738480f61e`）。含 742 个显式 tile 项（tileCount=754，缺失项按站点同样使用 16×16/frameGap 2×2/isFramed=false 默认值）、17 条 `textureWrap`、11 个 `frameAnchors` 表、24 个 `largeFrameType` 以及完整选帧查找表：
  - `rules.baseRules` / `blendRules` / `grassRules`（各 16 桶，含 same/blend/strict/variant 条件）；
  - `mergeValidation`（22×16）；
  - `wallFrames`（20 行×8 字段）、`wallLargeFrames`、`gemsparkFrames`、`gemsparkTileIds`、`wallTruncatingTileIds`。
  另有 `isFramed`、`textureGrid`、`frameGap` 等属性。文件只有元数据/坐标/规则，没有游戏像素。
- **world 文件自己的 tile-frame importance bitmap** 现在是 `WorldHeader.FrameImportant`，由 `WorldFileReader` 读入；它决定一个 tile 是“存档 frame”还是“邻居自动选帧”，与站点用 world header 的 `importance` 一致。
- 阈值保持 **zoom ≥ 0.5（8 px/图格）**；低于 0.5 与 fit 视图使用 TerraMap 1.4.5 完整动态色。用 `TERRAMAP_TEXTURE_DIR` 指定路径；`TERRAMAP_DISABLE_TEXTURES=1` 关闭（生成不含游戏像素的截图时使用）。自动探测仍以常见 Steam/Terraria 路径为准。

## 选帧：对齐 terramap.cc

- **framed tile（importance=true）**：使用 world 中存档的 FrameU/FrameV；先套 `textureWrap`（axis、threshold、offsetIncrement、conditionalV），再套站点的 144 / 406 / 658 / 733 号特殊 UV 修复；`frameAnchors` 以 `"u,v"` 表查 `Left/Right/Top/Bottom`，按 `16-textureGrid` 算锚点偏移（无锚点时以图格为中心）。`textureGrid` 的可见尺寸按 16px 一格换算，例如 20×20 的 tile 在 zoom1 画 20×20 并以锚点偏移，而不是把整张贴图压回 16×16。
- **unframed tile（importance=false）**：
  - `gemsparkTileIds` 中的 18 个图格用站点的 8 位邻接/形状自选帧（`gemsparkFrames` 的 47 个映射，shape 0..5 参与）；
  - 其余按站点 `j`/`M`/`N`/`P` 算法：取 8 邻域 same/blend bitmask，按 `isStone` / `isGrass` / `mergeWith` / `largeFrameType` 选择 base/blend/grass 规则，再用 `mergeValidation` 对 4 个正交邻居做无框选帧校验。`D` 的三种大图帧号（坐标哈希、phlebas、lazure）也照搬。
- **墙**：使用站点 `z` 墙缝算法：20 个邻接 mask 加中心值偏移（`ee` 3×3），`wallLargeFrames` 选大图；输出 32×32 的墙贴图，**按站点画在以图格中心为中心的 2×2 区域（偏移 -0.5 图格、宽高 2 格）**。站点 `wallTruncatingTileIds` = {54,328,459,748} 会截断相邻墙缝的判定；boundary 返回站点同样的 (0,0) 32×32。
- **树装饰**：tileType 5 在 FrameV ≥198 时，按 FrameU=22/44/66 放弃普通 tile 贴图，改画 `Tree_Tops_0`（80×80，偏移 -32,-64）或 `Tree_Branches_0`（40×40，按 x%3 选帧，偏移 -24,-12 / 0,-12）；树冠/树枝在全部 tile 之后绘制，和站点 `B` 的逻辑一致。
- **不是完整站点复刻**：没有动画帧推进、glow mask、waterfall/其他 extra 装饰、通用大图锚点扩展；只采用上面这些站点 `textureLoader` 实际使用的路径。`frameSize`/`isAnimated` 不是本轮渲染参数。

## 合成、颜色与回退

- 渲染顺序与站点 `q` 一致：**层色/天空 → 墙 → 液体 → 图格 → 树装饰**。背景层色仍来自 TerraMap 动态 `GetSkyColor`（不照搬站点固定 gradient），但墙/液体/贴图的覆盖顺序一致。
- 最近邻采样、无平滑/AA/mipmap。透明 XNB 像素按预乘 alpha source-over；墙/图格各自按 src rect（经选帧）和 `textureGrid/16` 的目标尺寸绘制。
- **斜率/半砖 shape 裁剪**：仅对 importance=false 的 tile 使用站点 shape 0..5 的多边形裁剪（pixel-center 判定），shape 2 的 `u≤v` 等同站点 `K` 的三角形方向；裁剪外保留下层动态色/墙。
- **paint tint**：移植站点 `W` 公式—— paint 30 做负片（`alpha-rgb`），其它非 31 的 paint 用 `max(r,g,b)` 加权（13..24 用权重 1，其余 0.8），31 原样；墙与图格都做。paint 字段不再整格回退动态色。
- **echo / actuated**：echoBlock/echoWall 使用 alpha 0.2；actuated（TileFlags.Inactive）图格 alpha 0.45。其余 alpha=1。液体先于图格。
- **液体**（升级：替代初版“纯动态色”）：水面按站点绘制 `Liquid_0`/`Liquid_1`/`Liquid_11`/`Liquid_14`（Water/Lava/Honey/Shimmer），globalAlpha=0.65，按 `LiquidAmount/255` 从底部限制高度；缺失本地 liquid sheet 时回退 TerraMap 动态液体色。初版的动态纯色保留为 fallback。
- **缺图/错误**：XNB sheet、frame、anchor 越界或 local liquid/tree 缺失时该格回退 TerraMap 动态色（完整默认图）；`FailedTextureCount`/`LastError` 仍在边界卡提示。屏幕外/世界边界按 tile window 读空网格处理。
- 贴图缓存仍是 lazily-loaded 256 MiB LRU；另外每 world 复用一个 `TerramapFramingWorkspace`（选帧规用缓存、mask 数组）和池化的 tile window，纹理模式不再先算一遍随后被覆盖的 flat dynamic 路径。普通的“完全不透明、未涂漆、非斜率”贴图走无分支快路径。

## 验证

- **terramap.cc 选帧 oracle**：`tests/Fixtures/terramap-texture-framing-oracle.json` 是 64×40 的合成随机网格（2,127 个 tile frame、1,884 个 wall frame、8 个 tree decoration，999 种 tile 结果/70 种 wall 结果），期望值由从 terramap.cc bundle 导出的 `R/P/I/N/M/L/z/B` 等价函数直接算出。`RunTextureFramingOracleTests` 逐格断言 C# 选帧完全一致（含 gemspark、grass/blend、largeFrameType、wrap、wall center 抖动、树装饰）；另有 anchor 偏移、parser importance、slope、paint、echo、liquid 的集成断言。`Terramap.Tests` = **470 / 495**（仅 fixtures / 带外部世界；从 7A 收尾基线 444/469 共 +26：7B 初版 +15、质量升级 +11），`Terramap.CliTests` 仍 **92**。
- **真实贴图 smoke**：`artifacts/stage7b/real-texture-smoke.json`：`texture.available=true`、`initialViewportTextureRendering=true`、`fitViewportTextureRendering=false`、`failureCount=0`、`initialTexturedTileCells=1904`、`initialTexturedWallCells=0`、`initialTextureFallbackCells=0`。真实截图只在临时目录、**未提交**。
- **真实墙区探针** `artifacts/stage7b/real-texture-location-probe.json`：1920×1080 zoom1 的 (2100,600) 是 tile 7060 / wall 7899 / fallback 0；另两个中心无墙且 fallback 0。该轮 35 个 XNB、loadedCache33、失败0、约14.2MB。
- **性能**（`artifacts/stage7b/textured-viewport-benchmark.json`，1920×1080，真实本机贴图，60 帧/zoom，12 warmup，x64 Release）：zoom 0.5/1/1.37/2/3/4 的 p95 = **31.68 / 17.90 / 16.29 / 14.52 / 12.74 / 13.82 ms**；pooled p50 13.53、**p95 29.43**、p99 31.68、max 42.25、cold 152.31 ms；pooled 目标 ≤33.3 ms **通过**。38 个解码（快照 loadedCacheCount=37）、失败0、cacheHits 2,573,061。测前优化：texture mode 跳过被覆盖的 flat 路径、持久化选帧 workspace、ArrayPool tile window、常见无 paint/shape/alpha 的贴图 fast path。
- **提交的截图仍按无贴图回退生成**：`artifacts/gui/` 的 `ui-*.png`、`overview.png`、`smoke-viewport.png` 与 `gui-smoke.json` 都是在 `TERRAMAP_DISABLE_TEXTURES=1` 下采集（`texture.available=false` 是预期，避免提交真实游戏贴图）；其 `--export-check` 也退出0、导出报告 `tileColorStyle=terramap-1.4.5-dynamic`。真实贴图数值报告在 stage7b，图片不入库。
- `artifacts/gui` 的 safe smoke 本次工作集 627MiB / peak632.5MiB（会因进程状态浮动）。真实 smoke 首帧 frameMilliseconds 含 XNB 初始加载，不是稳态 p95。

## 依赖、许可与限制

- MonoGame.Framework.DesktopGL 3.8.6.1（MS-PL）与其传递依赖：MonoGame.Library.SDL 2.32.10.2（zlib）、MonoGame.Library.OpenAL 1.24.3.4（BSD-3-Clause）、NVorbis 0.10.4（MIT）。许可文本在 `docs/licenses/`；`THIRD_PARTY_NOTICES.md` 记录了 7B 的许可。
- `tile-texture-metadata.json` 的 framing 数据来源注为 TEdit 6ed49c5…（MS-PL）；行为/算法对照 terramap.cc 中文站公开的 `textureLoader-CwuOg7W8.js`（2026-12-24）及 TEdit。Terraria 贴图版权归 Re-Logic，程序不分发任何贴图、XNB 或游戏二进制。
- 仍不处理的：动画帧推进、glow mask、waterfall/其它 extra 装饰、通用大图/大型家具的 `frameSize` 锚点扩展；实现的是 terramap.cc 当前基础贴图渲染器实际覆盖的 tile/wall/liquid/tree 纹理路径。贴图只在本地有对应 XNB 时生效；缺失/错误会回退并计数。
