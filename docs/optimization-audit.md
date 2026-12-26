# 代码精简与性能优化审计 · 第一、二轮

日期：2026-12-24。目标是评估“代码减半、性能 10×”能否在当前工程里成立，并先做不改行为的高收益改动。

## 结论

- **审计开始时的实际源码量**：`src` 下 57 个 C# 文件 10,770 行，加 3 个 XAML 文件 1,039 行；`tests` 另有 3,207 行 C#。代码量的大头是 `MainWindow` 982 行、`WorldFileReader` 915 行、`ViewportCanvas` 700 行、`TerraMapColorResolver` 619 行、连续渲染器 573 行、整数视口 534 行、纹理选帧 526 行——都是不同职责，不是复制粘贴。
- 以 8 行窗口（总字符数≥160）扫描 `src`，只有 **17 组重复窗口**；“一半是重复代码”没有被数据支持。要达到 −50% 需要删掉/放弃一部分功能（例如旧整数视口链路、GUI 功能或测试），不能只靠等价清理。
- **10× 也不是本工程端到端可实现的目标**：一次 8400×2400、1px 导出的当前实测分解为：读世界 1.87s、定位 1.58s、验证 0.91s、静态地形渲染 1.83s、PNG 保存 1.53s，总计 7.71s。10× 需要整次导出 <0.77s，但单独 PNG 编码就 1.53s、单独读文件就 1.87s。只对某个算法片段追求 10× 可能，但要看朋友指的具体场景。
- **本轮保留的改进**：静态导出端到端 A/B（同一世界、同一 1px、同一台机器，旧 `artifacts/stage5` 对当前构建）：
  - 第一次：6.638s → 6.060s；
  - 第二次：7.233s → 6.196s；
  - 两次都约 **快 9–14%**；在后一次对照里同时验证了 PNG SHA-256 完全相同 (`d2ce7f89…3ddd7`)。
- 静态地形渲染的 parallel 开关实测：序列 `2017ms` → 并行 `1622ms`（约 **−20%**）。机器负载会让绝对毫秒波动，因此不能把不同时间的数值直接混在一起看。

## 本轮改动

1. **共享 RGBA 转换**：把连续视口、纹理合成器和静态渲染器里三份相同 `ToRgbaWord` 移到 `TerrainColorizer`，并删除重复实现。
2. **静态地形写像素**：`StaticWorldRenderer.FillTerrain` 从每像素写 4 个 byte 改为 `MemoryMarshal.Cast<byte,uint>` 后写 RGBA word，scale 行用 `Span.Fill`；像素语义不变。
3. **扫描去重**：`OreCatalog` 增加由矿石表一次性构建的 `bool[] IsOre`（O(1)，无字典/装箱）；`ItemLocator` 的联合扫描不再逐格查字典；`ItemLocatorVerification.Verify` 原先对全图扫两遍（pot、ore 各一遍）改为一遍同时计数，检查项名称、顺序和数值保持。
4. **静态渲染并行**：`FillTerrain` 按 chunk-row band 用 `Parallel.For`，各 band 写互不重叠的位图行；`TERRAMAP_STATIC_SERIAL=1` 可回退串行做 A/B。仍在 CPU 上，不改变 `SKBitmap` 内容。
5. 删除 `MainWindow._tileTextureMetadata` 这个 Stage7B 遗留的只写不读字段，以及打开世界 tuple 中不再需要的 `TextureMetadata` 成员。第一轮结束时源码净变化 −7 行（新增的优化代码抵消了删除量）；没有夸大的“代码减半”结论。
6. **已试过并回退**：给每个 world 的 framing 结果加字典缓存，像素 hash 完全一致，但同进程 A/B 的稳定帧平均 `63.43ms`（无缓存）→`66.52ms`（有缓存），约慢 5%。说明当前选帧不是主瓶颈，随机字典访问的代价更高；已完全回退，不留在仓库里。

## 第二轮（用户指定的两项）

1. **共享 marker/shape painter**：新增 `Rendering/MarkerPainter.cs`，统一三处：marker 元数据解析（Ore/Pot/Chest 的 shape、radius、outline 配色）、按 zoom 的半径插值、`DrawMarkers` 循环及 shape 栅格化；`ContinuousViewportRenderer` 和 `StaticWorldRenderer` 都走它，静态图例色块也共用 `MarkerPainter.DrawShape`。删除了两份 `DrawShape`、两份 marker style switch 和连续渲染器的 `MarkerRadius`。`ContinuousViewportRenderer.cs` 573→517 行，`StaticWorldRenderer.cs` 305→237 行；新 painter 85 行，**这三项一组净 −39 行**。
2. **共享 CLI 参数/原子写**：新增 `Cli/CliArgs.cs`（`Value`、`Integer`、`Coordinates`、`DataPath`）与 `Cli/AtomicFile.cs`（`WriteJson<T>`、`WritePng`、带 flush+rename 的 `Write`）。`ExportCommand`、`ViewportCommand`、`Program` 删除本地 `NextValue`/`ParseInt`/`ParseCoordinates`/`ResolveDataPath`/`WriteJsonAtomic`/`SavePngAtomic` 实现并接到共享工具，保留原错误消息与缓冲区/原子替换行为。`ExportCommand.cs` 412→360 行、`ViewportCommand.cs` 281→217 行、`Program.cs` 351→338 行；新工具 80 行，**这一组净 −49 行**。
3. 两项合计后 `src` C# 为 **10,681 行**（审计开始时 10,770，净 **−89 / −0.8%**；第一阶段后为 10,763）。8 行重复窗口 17→**13** 组，已不再有 marker/shape 和 CLI helper 的重复窗口。回归仍是 470 / 495 / 92 checks；`--smoke` 通过。
4. 这说明它们是有价值的去重，但实际净减少是 **82 行（第二轮部分）**，不是逐项照搬 80–120 + 100–150 的毛估；原因主要是抽象本身需要通用循环/工具代码，原代码本来也没有那么大的重复面。

## 证据与复现

- 导出 A/B：同一条 `terrascope export <world> --output <tmp.png> --pixels-per-tile 1`；旧版为 `artifacts/stage5/terrascope.exe`（本轮修改前），新版为 `src/Terramap.Cli/bin/Release/net8.0/terrascope.exe`。结果 PNG SHA-256 相同，说明改动保持了原有像素结果。
- 静态渲染 A/B：`TERRAMAP_STATIC_SERIAL=1` 为串行；不设该环境变量为默认按 chunk-row 并行。
- 回归：`Terramap.Tests` **470 / 495** checks（仅 fixtures / 带外部世界）、`Terramap.CliTests` **92** 全程保持通过。`--smoke` 的产品截图不在本轮重做。
- 注意：这台机器会被其他会话抢占，单次计时会抖动；本轮以同进程/相邻 A/B 和“同一次导出中的各阶段之和”为准，不宣传不可靠的绝对加速倍数。

## 接下来值得做的（尚未实施）

1. **ItemLocator / 验证扫描并行或减少委托调用**：目前 0.7s + 0.5s 左右，`ScanTiles` 的 `Func` 每个格都调用一次；可提供 active-only 扫描或按 chunk 预解码后并行。预计只对导出再省几百毫秒。
2. **不要直接删旧 `ViewportRenderer`**：它承载 CLI 整数视口及其增量/重叠语义，是最容易踩测试的路径。若愿意放弃这条旧路径或它的一些语义，才有望出现最大的代码量下降。
3. 如果朋友说的“10×”来自某个具体操作，请给我操作名 + 当前耗时 + 用的机器/数据；我可以按同一基线复现后再决定是否值得做针对性重构。当前已有基准没有支持“全工程 10×”的结论。
