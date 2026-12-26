# Terramap

**作者：lorian**  
**版本：1.1**

[GitHub 仓库](https://github.com/LorianFen/Terramap) · [下载最新绿色版](https://github.com/LorianFen/Terramap/releases/latest) · [中文主页](https://lorianfen.github.io/Terramap/) · [1.1.0 发布说明](docs/release-1.1.0-notes.md)

Terramap 是一个面向 Windows 的只读 Terraria 世界浏览器、分析器和地图导出工具。它包含 WPF 桌面界面与命令行程序 `terrascope`，支持 Terraria 世界格式版本 194–329（1.3.5.3–1.4.6.2）。它不会写回 `.wld`；不实现世界生成，也不解析 tModLoader 的 `.twld` 或 mod 内容。

![Terramap 地图界面](docs/assets/screenshot-map.png)

## 特性

- **世界信息**：头部参数、种子、出生点、存档计数、Boss / 事件进度，以及去重排序的“已有 NPC”职业列表。可复制种子并收藏世界。
- **地图浏览**：适应窗口到 4× 的连续缩放与平移；支持鼠标锚点缩放、预设缩放、出生点和方向键。高缩放且本机存在 Terraria 贴图时显示图格、墙、液体与树贴图，否则使用 TerraMap 1.4.5 动态配色。
- **悬停识别**：显示识别对象、墙、液体与大致的环境；宝箱按整箱命中，显示名称、图标、数量和中文物品名。
- **搜索定位**：支持图格中文名和箱子物品名，显示全图数量与所在箱数；“上一处/下一处”循环；结果“定位 → 重置”同一行。大型世界的图格位置扫描在后台线程运行，可取消，并显示扫描状态。
- **测距**：左键选起点 A、移动预览、左键选 B；一个贴合图格边界的虚线矩形框覆盖两端及之间区域，结果固定在按钮右侧，只显示 `宽x高`（如 `3x4`）；右键/Esc 取消。
- **地图色块**：按实际出现的前景图格列出颜色、中文名和数量，可多选、按名称或数量排序；选中色块使用红色轮廓、去饱和和稀疏定位符显示。
- **小地图**：左下角鸟瞰图显示视口矩形，可点击/拖动导航。
- **保存窗口**：保存当前视口无损 PNG（含地图色块高亮），并在视口帧之上合成当前搜索定位框和测距框。不含坐标/结果文字、小地图或窗口装饰。
- **整图导出**：输出只包含地形的无损 PNG，无 Marker、图例带或图例文字；默认只写 PNG，不附带 JSON。

## 运行

从 [Releases](https://github.com/LorianFen/Terramap/releases/latest) 下载 `Terramap-v1.1.0-win-x64-green.zip`，解压后的文件夹是 `Terramap_v1.1_绿色版`。需要 Windows 10/11 x64 与 **Microsoft .NET 8 Desktop Runtime (x64)**（含 Microsoft.WindowsDesktop.App 8）；发布包不内嵌运行时。

- 推荐双击 `启动Terramap.cmd`。脚本会检查 .NET 运行时，缺失时给中文提示并打开官方下载页。
- 也可直接运行 `Terramap.Gui.exe`，或把世界路径作为参数传入。
- `terramap.cmd` 是仓库内的开发启动入口；`terrascope.cmd` 是命令行入口。
- 支持拖放 `.wld` 打开世界；最近打开与收藏保存在 `settings.json`（绿色版位于 `portable-data/`）。

## 导出与报告

```powershell
# 默认只写 PNG；1/2 是每图格像素数，不是视口 zoom
.\terrascope.cmd export "世界.wld" --output "地图.png" --pixels-per-tile 1

# 可选：显式要求一份审计/复现报告
.\terrascope.cmd export "世界.wld" --output "地图.png" --pixels-per-tile 1 --report "地图.report.json"
```

- `--report <json>` 是**显式可选**的审计/复现数据，包含世界与图片元数据、PNG 的 SHA-256、数据表 ID、`ItemLocator` 扫描统计和六条数据层校验断言。不影响地图显示。
- 不指定 `--report` 时不产生任何 JSON，也不打印 `Report:`；同主名的旧 Terramap report 会在下次默认导出时安全清理。
- 默认导出画布宽高等于 `TilesWide × pixelsPerTile`、`TilesHigh × pixelsPerTile`，没有顶部图例带。旧的 `--markers`、`--no-markers`、`--no-legend` 与导出选项窗已移除。
- 保存窗口与整图导出不同：前者是视口截图（含覆盖层），后者是独立命令行进程生成的整幅地形图。

## 命令行

```powershell
.\terrascope.cmd parse "世界.wld" --json
.\terrascope.cmd parse "世界.wld" --tile 5000,1500

.\terrascope.cmd export "世界.wld" --output "map-2x.png" --pixels-per-tile 2
.\terrascope.cmd viewport "世界.wld" --center 5000,1500 --width 1920 --height 1080 --zoom 2 --output "frame.png"
.\terrascope.cmd seed 12345 --size small
```

`export` 的 `--pixels-per-tile` 是静态地图每图格像素数；`viewport` 的 `--zoom` 是实时视口倍率（每图格 `16 × zoom` 像素）。`viewport` 只渲染视口，不含 Marker 或图例。`seed` 只做校验并提示用 Terraria 服务端生成世界，不调用 WorldGen。

退出码：`0` 成功，`1` 内部错误或校验失败，`2` 参数错误，`3` 世界格式不支持，`4` 文件 I/O 或数据表错误，`5` 需要先用服务端生成世界。

## 构建

需要 .NET 8 SDK。Windows 发布使用 Windows RID 与框架依赖部署；Release 的 `win-x64` 发布会自动启用 ReadyToRun。公开 Release 构建必须加 `-p:PublicRelease=true`：它会从 Core/Rendering 中去掉指向测试/基准项目的 InternalsVisibleTo 声明；Release 同时使用确定性构建与 ContinuousIntegrationBuild 路径映射，并关闭 PDB 生成。不要把这套清理与 `PublishTrimmed` 混用（WPF 在 .NET 8 不支持）。

```powershell
dotnet restore .\沙盒地图工程.sln
dotnet build .\沙盒地图工程.sln -c Release

# 完整绿色版：分别发布 GUI 与 CLI 到同一目录
dotnet publish .\src\Terramap.Gui\Terramap.Gui.csproj -c Release -r win-x64 --self-contained false -p:PublicRelease=true -o .\artifacts\gui
dotnet publish .\src\Terramap.Cli\Terramap.Cli.csproj -c Release -r win-x64 --self-contained false -p:PublicRelease=true -o .\artifacts\gui

# 出包前门禁：检查 PDB、非 win-x64 依赖、smoke/path/test 字符串与 BinaryFormatter
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\release-gate.ps1 -ReleaseDirectory .\artifacts\gui
```

`Terramap.Rendering` 已不再引用 Linux 原生资产包。发布时保留 `-r win-x64`：输出只复制 Windows 原生库；打包前再清掉 `deps.json` 中剩余的 macOS 空依赖项和 PDB 文件（1.1 绿色版已这样处理）。门禁通过后才写入 `SHA256SUMS.txt` 并压缩 zip；失败必须停止出包。不要把测试输出、PDB 或游戏贴图打进绿色版。发布会使用系统已安装的 .NET 8 Desktop Runtime。

## 测试

```powershell
# 核心断言：仅 fixtures 597 项；设置用户世界后 629 项
$env:TERRAMAP_USER_WORLD = "C:\Users\你的用户名\Desktop\你的世界.wld"
$env:TERRAMAP_FIXTURES = ".\tests\Fixtures"
dotnet run --project .\tests\Terramap.Tests\Terramap.Tests.csproj -c Release

# CLI 进程测试：114 项
dotnet run --project .\tests\Terramap.CliTests\Terramap.CliTests.csproj -c Release

# GUI 离屏自检（截图、交互和导出检查）：仅测试配置，不能用于公共发布
# 脚本用 -p:SmokeTests=true 单独编译到 artifacts\smoke-gui，并从 artifacts\gui 取 CLI/原生库配套文件。
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\build-gui-smoke.ps1 `
  -WorldPath "世界.wld" -EvidenceDirectory "artifacts\smoke-evidence"
```

GUI smoke 代码全部在 `#if SMOKE_TESTS` 内，只有 `-p:SmokeTests=true` 的单独构建才包含；公共绿色版不包含 `--smoke` 入口。smoke 会验证悬停、搜索、测距、世界信息、导出反馈、小地图和保存覆盖层等交互。当前视口约 1108×875 px（125% DPI，200 DIP 左导航），默认 1px 用户世界导出 PNG 的 SHA-256 为 `bb8a94a8e7a54db7144e9147111cf9ffaffb4bf04c5582dc5ddb6e11af215c7b`。

## 目录

- `src/Terramap.Core/`：解析、分块图格、目录、搜索索引、ItemLocator 与数据清理。
- `src/Terramap.Rendering/`：静态图、连续视口和 TerraMap 动态色。
- `src/Terramap.Cli/`：命令行 `parse`、`export`、`viewport`、`seed`。
- `src/Terramap.Gui/`：WPF 桌面界面。
- `data/`：可替换的 JSON 目录、颜色与贴图选帧元数据。
- `tests/`：单元/集成、CLI 进程测试与基准。
- `docs/`：技术说明、许可与版本历史。
- `docs/`：技术文档、许可与 GitHub Pages 中文主页（`docs/index.html`）。
- `artifacts/`：本地构建、验证证据与发布清单（不纳入 Git）。

1.1 的性能取舍与发布验证见 [docs/optimization-1.1.md](docs/optimization-1.1.md)。

## 数据与范围

- 仅支持原版 `.wld` 桌面世界文件；不渲染 TileEntities、不还原 WorldGen，不做跨平台 GUI。
- `data/terramap-1.4.5-color-profile.json` 是地形动态配色的唯一来源；`tile-color-table.json` 的展示色只作兼容数据。
- 高缩放贴图只从本机已有的 Terraria `Content/Images` 读取，不随工具分发；找不到时回退纯色并提示。可设置 `TERRAMAP_TEXTURE_ROOT`、`TERRAMAP_TEXTURE_AUTODISCOVERY=0`、`TERRAMAP_DISABLE_TEXTURES=1`。
- 中文名称、配色与贴图读取规则参考 TEdit（MS-PL）、TerraMap（MIT/ISC）及 terramap.cc 公开资料；完整许可见 `THIRD_PARTY_NOTICES.md` 与 `docs/licenses/`。京華老宋体仅作为 WPF 内嵌资源使用，字体不单独分发。
- 作者：**lorian**。软件的完整变更记录见 [CHANGELOG.md](CHANGELOG.md)。
