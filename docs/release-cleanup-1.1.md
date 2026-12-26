# 1.1 绿色版发布残留清理

目标：发布包只包含正常运行所需的文件；不改变 1.1 的地图、搜索、导出与 UI 行为。版本仍为 1.1.0。

## 1. Smoke / 阶段测试代码隔离

- 正式程序的 `Terramap.Gui.dll` 不再编译开发自检入口。`App.xaml.cs` 中 `RunSmokeAsync`、`RunStage9/10/12/13/14SmokeAsync`、`RunStage12Batch3SmokeAsync` 和全部 smoke result 记录只在 `#if SMOKE_TESTS` 下编译。
- `MainWindow.xaml.cs` 中所有 `*ForSmoke*` 钩子、Stage 相关诊断属性、smoke 字体缩放辅助方法和 `_smokeFontScaleApplied` 同样只在 `#if SMOKE_TESTS` 下编译；`Controls/ViewportCanvas.xaml.cs` 的 `PanByPixelsForSmoke`、`BeginDragInteractionForSmoke`、`EndDragInteractionForSmoke` 也做了相同处理。
- `--smoke` 分支不再编进公共 Release。公共发布只认普通启动参数，不会解析或执行 `--smoke`。
- 需要 smoke 时必须单独构建：`Directory.Build.props` 在 `SmokeTests=true` 时追加 `SMOKE_TESTS`，所以 `-p:SmokeTests=true` 的 GUI 构建才含测试入口；这些输出不能复制到公共发布。
- 本地入口：`./tools/build-gui-smoke.ps1 -WorldPath "世界.wld" -EvidenceDirectory "artifacts\smoke-evidence"`。该脚本从 `artifacts\gui` 取 `terrascope.*`、Windows 原生库并启动测试用构建，只输出到 `artifacts\smoke-gui`。
- `src/Terramap.Cli/ViewportCommand.cs` 的 “Pan smoke” 用户可见输出/帮助文案改为 “Pan sequence”；CLI 的其他输出与退出码不变。
- CLI 帮助横幅、可选 report 的 `tool` 字段和缩放校验消息去掉旧迭代字样（`Terramap 1.1 - ...`、`Terramap 1.1`、`Scale must be 1 or 2.`）；旧 report 清理仍按 `tool` 以 `Terramap` 开头判断。

## 2. 路径、确定性构建与调试符号

- `Directory.Build.props`：`Deterministic=true`、`ContinuousIntegrationBuild=true`；以官方 CI 构建模式做确定性源路径映射。
- Release 使用 `DebugType=none`、`DebugSymbols=false`。发布中没有 PDB；最终四个主 DLL 的 ASCII/latin-1 与 UTF-16LE 字符串扫描不再包含 `C:\Users\`、`\work\src\Terramap` 或 `loria` 本地目录。
- R2R 仍启用；没有使用 `PublishTrimmed`（.NET 8 WPF 的 `NETSDK1168` 限制不变）。
- 编译器仍会为程序集生成标准 `DebuggableAttribute`（CLR 元数据的一部分）；已关闭的是符号生成和调试目录，不手工篡改框架属性。

## 3. 测试/基准程序集名称

`Terramap.Core.csproj` / `Terramap.Rendering.csproj` 的 `InternalsVisibleTo` 声明保留给本地测试工程，但带条件：

```xml
Condition="'$(RuntimeIdentifier)' == '' and '$(PublicRelease)' != 'true'"
```

公开发布命令传入 `-p:PublicRelease=true`。因此 `Terramap.Core.dll` 与 `Terramap.Rendering.dll` 的元数据中不会出现 `Terramap.Tests` 或 `Terramap.Benchmarks`。测试工程本身未删除，普通 `dotnet build`（不带 `PublicRelease`）仍可访问 internal 成员。最终发布命令：

```powershell
dotnet publish .\src\Terramap.Gui\Terramap.Gui.csproj -c Release -r win-x64 --self-contained false -p:PublicRelease=true -o <release-dir>
dotnet publish .\src\Terramap.Cli\Terramap.Cli.csproj -c Release -r win-x64 --self-contained false -p:PublicRelease=true -o <release-dir>
```

发布后仍需清理 `deps.json` 中无实际文件的 macOS 空节点并删除 `libSkiaSharp.pdb`；之后通过门禁再生成 SHA256SUMS 与 zip。

## 4. BinaryFormatter 统一关闭

- 之前 GUI 的 `runtimeconfig.json` 为 `EnableUnsafeBinaryFormatterSerialization: true`。.NET 8 WPF SDK 会因 `_ProjectTypeRequiresBinaryFormatter` 默认开启，但项目没有实际 BinaryFormatter 用法。
- 在 `Directory.Build.props` 统一设置 `EnableUnsafeBinaryFormatterSerialization=false`。最终 `Terramap.Gui.runtimeconfig.json` 与 `terrascope.runtimeconfig.json` 均为 `false`。
- 打开世界、搜索、测距、导出、保存覆盖层、设置/世界选择 smoke 全部通过；没有用 BinaryFormatter 读写设置（`TextureSettingsStore` 是 System.Text.Json）。

## 5. 发布门禁

已加入 `tools/release-gate.ps1`（只检查，不修改文件）。在写 `SHA256SUMS.txt` 和 zip 之前运行：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tools\release-gate.ps1 -ReleaseDirectory .\artifacts\gui
```

门禁失败返回 1，打包必须停止。检查项：

1. 发布目录递归无 `*.pdb`。
2. `*.deps.json` 不含 `linux`、`macos`、`osx`、`android`、`ios`、`arm64` 等非 win-x64 节点。
3. 四个主 DLL（Core、Rendering、Gui、CLI）的 ASCII/latin-1 与 UTF-16LE 字符串中不匹配 `C:\Users\`、`\work\src\Terramap`、`Terramap.Tests`、`Terramap.Benchmarks`、`ForSmoke`、`RunStage\d+Smoke`、`fullSmokeWorldPath`、`smokePassed`、独立的 `Smoke` 或 `stage`。
4. 两个 runtimeconfig 都显式关闭 `EnableUnsafeBinaryFormatterSerialization`。

已做的反例验证：对仍含测试构建的 `_smoke-gui` 运行门禁返回 1，并列出 PDB、非 win-x64 deps、Terramap.Tests/Benchmarks、ForSmoke/RunStage…Smoke 等命中；最终绿色版与 `artifacts/gui` 都返回 `RELEASE GATE: PASS`。

## 6. 最终验证

- 单元/集成：fixtures **597**、带用户世界 **629**、CLI 进程 **114** 全部通过。
- 独立 `SmokeTests=true` GUI smoke 通过：`smokePassed=true`、stage14/stage10/search 通过、`reportExists=false`，默认 1px PNG SHA-256 保持 `bb8a94a8e7a54db7144e9147111cf9ffaffb4bf04c5582dc5ddb6e11af215c7b`。
- 对最终绿色版直接运行 CLI `export --pixels-per-tile 1`，PNG 哈希同为上述值，且未产生 report。
- 最终绿色版正常启动可达主窗口。与清理前相比，文件从 55,925,795 B 降到 **55,356,449 B**；zip 从 31,474,266 B 降到 **31,264,952 B**（R2R 保留）。
- 最终 GitHub 附件 `Terramap-v1.1.0-win-x64-green.zip` SHA-256：`FE7F3BBB059ED6B749719B6A7E724EE1F6BBBF516FDF6CD3969869A3ECED9BD3`。
- 最终 manifest 41 项、目录 42 个文件（含 SHA256SUMS），zip 42 entries，无 `portable-data`。证据在 `artifacts/stage17/`。
