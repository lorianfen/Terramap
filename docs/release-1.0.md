# Terramap 1.0 发布与整理记录（沙盒地图工程）

> **阶段14 当前基线**见 [stage-14.md](stage-14.md)：旧右键备注功能已删除；导出 PNG 只含地形（无 Marker、图例带或文字），
> 导出选项窗与旧标记参数删除；保存窗口合成搜索框和测距框；左导航撤销阶段14压缩，恢复 200 DIP 及原图标/副标题。阶段15：标签改为“已有 NPC”，默认导出不再写 report JSON（显式 --report 可选）。默认 1px 用户世界哈希为
> `bb8a94a8e7a54db7144e9147111cf9ffaffb4bf04c5582dc5ddb6e11af215c7b`；测试数为 fixtures 597、带用户世界 629、CLI 114。
> 本页保留 1.0 发布当时的记录，未逐项改写历史数字；阶段12–13 记录见 [stage-12.md](stage-12.md)、
> [stage-12b.md](stage-12b.md)、[stage-12c.md](stage-12c.md)、[stage-12d.md](stage-12d.md)、[stage-13.md](stage-13.md)。

## 命名

- 软件名称：**Terramap**（`ProductName` / `FileDescription` / `CompanyName` 均为 `Terramap`）。
- 工作区与工程名称：**沙盒地图工程**；根目录为 `Documents\沙盒地图工程`，
  解决方案为 `沙盒地图工程.sln`（7 个项目）。
- 程序集、命名空间与可执行文件名沿用 `Terramap.*` / `terrascope.*`。

## Terramap 1.0 绿色版（framework-dependent，取消内嵌 .NET）

桌面发布目录：`Terramap_v1.0_绿色版`。

- 版本：1.0.0；`Terramap.Gui.exe` / `terrascope.exe` 文件版本 1.0.0.0，
  ProductVersion 1.0.0，Product / FileDescription / Company 为 `Terramap`。
- 按反馈取消内嵌 .NET 运行时，恢复为 framework-dependent 发布（42 个文件 /
  49.9 MiB）：`Terramap.Gui.runtimeconfig.json` 的 `frameworks` 为
  `Microsoft.NETCore.App 8.0.0` 与 `Microsoft.WindowsDesktop.App 8.0.0`；
  不包含 `coreclr.dll`、`hostfxr.dll`、`PresentationFramework.dll` 等运行时文件。
- 原生库使用扁平布局：根目录 `libSkiaSharp.dll`、`SDL2.dll`、`openal.dll`
  （已通过 GUI smoke 与导出验证）；不再带重复的 `runtimes/win-x64/native` 目录。
- 保留 `data/`、`licenses/`、`THIRD_PARTY_NOTICES.md`、`terramap.portable`、
  `README.txt`、`许可与来源_中文摘要.txt`、`启动Terramap.cmd`、
  `runtime-check.ps1`、`SHA256SUMS.txt`（41 个条目，清单在
  `artifacts/release-1.0-manifest.json`）；不含测试输出、截图、PDB、游戏贴图。

### 启动检测与缺少 .NET 的提醒

- 源文件：`tools/portable/启动Terramap.cmd`、`tools/portable/runtime-check.ps1`；
  发布包把它们放在根目录。根目录开发启动器 `terramap.cmd` 在未找到运行时时复用
  同一个提示脚本。
- `启动Terramap.cmd` 依次检查 `DOTNET_ROOT`、`DOTNET_ROOT_X64`、
  `%ProgramW6432%\dotnet`、`%ProgramFiles%\dotnet`、`%LOCALAPPDATA%\Microsoft\dotnet`、
  `%USERPROFILE%\.dotnet` 和 `where dotnet.exe` 找到的路径；要求存在
  `shared\Microsoft.WindowsDesktop.App\8.*` 与 `shared\Microsoft.NETCore.App\8.*`。
- 找到时设置 `DOTNET_ROOT` 后启动 `Terramap.Gui.exe`；此时可正常通过
  `--smoke … --export-check`（退出 0，stage8/9/10/11 通过，导出反馈
  `checksPassed=true`，默认 1px 导出 SHA-256 仍为
  `d2ce7f89acbe3914dd495b547788927a1ee9218e3a8bf1080b148943ccb3ddd7`）。
- 未找到时调用 `runtime-check.ps1`：用 WScript.Shell 弹出标题为
  “Terramap - 缺少 .NET 运行时”的中文提示（“未检测到 Microsoft .NET 8 Desktop
  Runtime（x64）…”），点击“确定”后打开微软官方下载页
  `https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0`，然后退出 1。
- 已测试：在进程内隐藏全部运行时路径和 dotnet 命令时，启动器进入缺失分支（退出 1）；
  `runtime-check.ps1 -TestMode` 正确输出中文提醒，URL 行存在于发布包脚本中。

## 工作区整理

- 1.0 初版清理后约 449 个文件 / 248.4 MiB（含新增的 `tools/portable` 两个文件）。
  清理前约 1462 个文件 / 2801.6 MiB。
- 删除 14 个 `bin` / `obj` 中间目录（968 个文件）、6 个根目录遗留
  `lorian的世界-*` 导出文件（106.1 MiB）、`.tmp`、`tools/__pycache__`、
  无引用的 `artifacts/guitest-wrapper`、`artifacts/gui` 中 23 个非 win-x64
  运行库目录及全部 PDB；自包含构建/还原产生的 `_buildtemp` 与 bin/obj 已清理。
- 保留 `artifacts/stage*` 历史证据、`data/`、`docs/`、`src/`、`tests/`、`tools/`。
  当前开发用 `artifacts/gui` 是 win-x64 framework-dependent 构建（Terramap 品牌），
  已恢复扁平原生库布局并通过 `terramap.cmd` smoke。
- 工作区改名后，旧路径继承的 Low Mandatory Level 曾使新位置的原生 Skia 库无法
  加载；已用 `icacls … /setintegritylevel Medium /T` 把整个新工作区权限级别
  恢复到新根目录的正常值，重测 `terramap.cmd --smoke` 通过。
- `terrascope.cmd` 优先指向 `artifacts/gui/terrascope.exe`；`terramap.cmd` 指向
  `artifacts/gui/Terramap.Gui.exe`。
- `沙盒地图工程.sln` 纳入全部 7 个项目；`dotnet build 沙盒地图工程.sln -c Release`
  成功，0 警告 / 0 错误。
- 发布验证证据：`artifacts/release-1.0-smoke.json`、`artifacts/release-1.0-manifest.json`。
- 工作区内容已移到 `C:\Users\loria\Documents\沙盒地图工程`。旧名称目录内容为空，
  但当前 DSH 会话仍占用其路径无法直接删除；已将该空目录设为隐藏，关闭本次会话后
  可用资源管理器或 `Remove-Item` 清理。

## 最终回归（代码未变，绿色版重建后复测）

- `Terramap.Tests`：fixtures **571**、带用户世界 **599** checks PASS。
- `Terramap.CliTests`：**92** CLI process checks PASS。
- 发布包经桌面启动脚本的 GUI smoke：`smokePassed=true`、
  `stage11.findInstanceUiRemoved=true`，右栏两卡，17 Button，1.5× 字号
  `sidebarClippedAt150=[]`。

## 世界选择器（当前最新版）

按讨论先实现“默认目录 + 本机世界列表”这一档，详见 [world-picker.md](world-picker.md)。

- 新增 `Terramap.Core/Saves/WorldLocator.cs` 和 `Terramap.Gui/WorldPickerWindow.xaml(.cs)`。
  “打开世界”先显示本机世界列表，支持打开所选/双击、刷新、浏览其他位置、空状态；
  只检查默认 Terraria / Steam 云存档 / 当前世界目录，不遍历全盘，
  不写回世界。
- `Terramap.Tests` 更新为 fixtures **571**、带用户世界 **599** checks PASS（新增 10 条
  WorldLocator 测试）；CLI 进程测试仍为 **92**。
- GUI smoke 新增 `worldPicker` 结果并全部 true：列出当前世界、元数据、摘要、
  空状态、选择后启用打开按钮、刷新从空到有结果、截图存在；本次候选 3 个、
  已知位置 4 个。截图 `artifacts/gui/ui-world-picker.png`，证据 `artifacts/gui/gui-smoke.json`。
- 加入世界选择器后的当前工作区约 454 个文件 / 248.6 MiB；桌面绿色版与 `artifacts/gui` 已更新本次构建。
