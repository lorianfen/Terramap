# Terramap 1.1 优化分析与结果

> 后续已完成发布残留清理：Smoke 代码仅编入 `SmokeTests=true` 的独立构建，公共发布加 `-p:PublicRelease=true` 去掉测试名称，路径与调试符号关闭，BinaryFormatter 统一为 false，并加入 `tools/release-gate.ps1`。最终绿色版大小与验证以 [release-cleanup-1.1.md](release-cleanup-1.1.md) 为准（55,356,449 B；zip 31,264,937 B）。

本轮对“发布体积与启动、大世界与搜索性能、渲染与高亮、数据层、工程可维护性”逐项核查，只落地了可验证、低风险的优化。

## 发布与启动

### 已做

- **Windows `win-x64` Release 启用 PublishReadyToRun**：`Terramap.Gui.csproj` / `Terramap.Cli.csproj` 中只在 `Configuration=Release` 且 `RuntimeIdentifier=win-x64` 时设置 `PublishReadyToRun=true`；普通 Debug/Release 构建与测试路径不变。发布命令：

  ```powershell
  dotnet publish src\Terramap.Gui\Terramap.Gui.csproj -c Release -r win-x64 --self-contained false -p:PublicRelease=true -o <out>
  dotnet publish src\Terramap.Cli\Terramap.Cli.csproj -c Release -r win-x64 --self-contained false -p:PublicRelease=true -o <out>
  ```

- **去掉显式 Linux SkiaSharp 原生资产包**：从 `Terramap.Rendering.csproj` 删除 `SkiaSharp.NativeAssets.Linux.NoDependencies`。保留 `-r win-x64` 发布时只复制 Windows 原生库；`deps.json` 中 macOS 的空依赖节点与本包不需要的 PDB 在打包时清掉。最终 1.1 绿色版的 `.deps.json` 不含 Linux/macOS 字样，发布目录无 PDB、无 `runtimes/` 跨平台目录。
- **未启用 PublishTrimmed**：.NET 8 的 WPF 不支持裁剪，SDK 直接报 `NETSDK1168`；CLI 尝试裁剪触发 `System.Text.Json` 反射的 IL2026 并需要额外的 ILLink 包。强行裁剪需要改 JSON 源生成/保留注解，风险大于收益，本轮不做。
- **字体不子集化**：界面和目录数据包含大量动态中文名，任意删字形会造成显示缺字；现有字体声明要求保留元数据且不单独分发，未做修改。

### 实测

| 项目 | 1.0 / 优化前 | 1.1 / R2R | 变化 |
|---|---:|---:|---:|
| 绿色版文件（无 portable-data） | 42 个 / 52,436,362 B | 42 个 / 55,925,795 B | +3,489,433 B |
| 桌面 zip | 29,889,726 B | 31,474,266 B | +1,584,540 B |
| GUI 启动到主窗口（12 次交错，中位数） | 1597.2 ms | 1532.6 ms | −64.6 ms（约 −4.0%） |
| GUI 启动 p90（同组） | 1787.9 ms | 1648.5 ms | −139.4 ms |
| CLI `--help` 进程（15 次中位数） | 158.2 ms | 158.4 ms | 基本持平 |

结论：ReadyToRun 对 GUI 启动有小幅、可重复的改善，也让 p90 更紧；但 WPF 无法用 trimming 抵消 R2R 带来的代码体积，所以压缩包体积上升约 1.58 MB。1.1 仍保留了 R2R（启动收益、无行为变化），这是明确的权衡。CLI 启动收益不明显。原始数据见 `artifacts/stage16/startup-benchmark-*.json`。

## 大世界与搜索

- 已实现：**图格位置扫描不再阻塞 UI 线程**。`ActivateSearchResultAsync` 用 `Task.Run` + `CancellationTokenSource` 执行 `FindTilePositions`，扫描期间显示“正在后台扫描图格位置…”，并在发起新搜索、重置、选择另一个结果时取消旧扫描；继续使用 50,000 条上限和按 Y→X 的确定排序。普通图格/箱子名称搜索本来只是内存索引查询，未变。
- 保持：搜索结果不提前增量出现（一次选结果后显示扫描状态）；50,000 上限不变；小地图在加载后台任务中只构建一次，主线程只更新视口矩形。未改“附近优先”语义，因为会改变现有排序与定位结果。

## 渲染与高亮

- 连续视口仍使用单后台渲染 worker、tile-run 快路径、低倍采样、稀疏定位符和坐标高亮；本轮没有改这些已验证的像素路径。
- 未采用 GPU 路径：WPF/CPU 当前栈匹配度足够，新增 GPU 渲染会扩大兼容与验证面；未新增 XNB 缓存策略或流式 PNG（现有导出在独立进程、内存峰值未观察到问题）。这些作为后续可选项，不在本次风险预算内。

## 数据层

- `item-catalog.json` 386,876 B、`item-names-zh.json` 176,619 B，相对 33 MB 字体和 WPF 冷启动开销很小；改为 MessagePack/自定义二进制会损失可读性与可替换数据表的维护性，收益不足，不采用。
- 颜色表与 profile 的职责保持分离：profile 是地形动态色唯一来源，色表的静态色/旧图例字段为兼容数据。

## 工程与版本

- 版本统一升级到 **1.1.0**（程序集 FileVersion 1.1.0.0）；`Authors` / `Company` 设为 `lorian`，About 页和 README 署名一致。
- 构建：0 warnings / 0 errors。最终回归：fixtures **597**、带用户世界 **629**、CLI **114** 项通过；R2R 发布版 GUI smoke 与 1.1 绿色版 smoke 均通过。
- README 已重写为当前产品与使用说明，不含迭代阶段叙述；历史细节保留在 CHANGELOG、docs 与 artifacts。1.1 绿色版位于桌面 `Terramap_v1.1_绿色版` 与同名 zip，无 `portable-data`；1.1 manifest 41 项、zip 42 entries。
