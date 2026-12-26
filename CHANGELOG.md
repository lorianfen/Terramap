# Terramap 变更记录

## 1.1.0 — 发布优化与 1.1 绿色版

- 程序集版本升级到 **1.1.0**；作者/公司元数据改为 **lorian**，关于页与 README 署名同步。
- Windows `win-x64` Release 发布启用 **PublishReadyToRun**（仅 GUI、CLI 两个可执行项目；普通构建与测试不受影响）；不再引用 Linux SkiaSharp 原生资产包，发布后清除非 Windows 的依赖元数据与 PDB。`PublishTrimmed` 未启用：.NET 8 WPF 明确不支持（NETSDK1168），CLI 裁剪也存在 JSON 反射（IL2026）风险。
- 大世界图格搜索的位置扫描改到后台线程，显示“正在后台扫描图格位置…”，并在新搜索、再次选择结果、重置时取消；50,000 上限保持。
- README 重写为当前产品/使用说明，删除阶段叙述并署名 lorian；版本说明与旧证据保留在 docs、artifacts 与 CHANGELOG。
- 重新打包 `Terramap_v1.1_绿色版` 与 zip；沿用 1.0 的交付约定（framework-dependent、无 `portable-data`）。

### 发布残留清理（同一 1.1 包）

- 所有 GUI smoke 驱动（`RunSmokeAsync`、`RunStage9/10/12/13/14SmokeAsync`、记录类型、全部 `*ForSmoke` 钩子与 `--smoke` 分支）只编入 `#if SMOKE_TESTS` 测试配置（`-p:SmokeTests=true`）；公共 Release 的 `Terramap.Gui.dll` 不含 Smoke/ForSmoke/RunStage/fullSmokeWorldPath/smokePassed。
- `Directory.Build.props` 开启 `ContinuousIntegrationBuild=true`、`Deterministic=true`；Release 关闭 PDB（`DebugType=none`、`DebugSymbols=false`），并用 `-p:PublicRelease=true` 从 Core/Rendering 去掉 `InternalsVisibleTo` 的 Terramap.Tests / Terramap.Benchmarks。
- `EnableUnsafeBinaryFormatterSerialization=false` 统一到所有项目；GUI/CLI runtimeconfig 均为 false，回归未使用 BinaryFormatter 的打开世界、导入设置、CLI、保存/导出路径。
- CLI 的 `viewport` 平移输出/帮助由 “Pan smoke” 改为 “Pan sequence”；`tools/release-gate.ps1` 增加出包前门禁（PDB、非 win-x64 deps、四个主 DLL 的路径/Smoke/测试名称字符串、BinaryFormatter）。
- CLI 帮助横幅/可选 report 的 `tool` 字段改为 “Terramap 1.1”，缩放校验消息去掉旧迭代用语，并让门禁同时拒绝 standalone `stage`；公开包中不再出现旧迭代/开发测试字样。
- 1.1 绿色版已用清理后的发布目录重建并重新计算 manifest、SHA256SUMS 与 zip；独立 smoke 配置回归通过。

## 阶段 15 — NPC 字段文案、导出 JSON 可选化与旧工程清理

- 世界信息字段 **“已有 NPC 名称” → “已有 NPC”**（界面、测试期望和当前文档同步）。
- **默认导出只写 PNG，不再写 `<stem>.report.json`。** 之前默认生成的 `.report.json` 是机器可读的导出审计/复现数据（世界/图像元数据、图像 SHA-256、数据表 ID、ItemLocator 扫描统计、6 条数据层断言）。它不影响地图查看，但可用于校验、回归和问题复现，因此保留为显式可选的 `export ... --report <json>`；GUI 与默认 CLI export 不再产生 JSON。
- 默认导出会安全清理同主名的旧 Terramap report（仅删除 schema/tool/world/image.fileName 匹配的旧文件）；`.markers.json` 仍不生成。
- 清理 `C:\Users\loria\Documents\泰拉自动化工程` 下的构建副本、smoke 输出、临时目录和旧 GUI DLL 备份；清理后该文件夹为空。

## 阶段 14 — 测距端点、删除用户标记与导出标记清理（左导航调整随后撤销）

### 破坏性变更

- **导出 PNG 从本阶段起不再包含 Marker 与图例带。** 静态导出只渲染地形：没有 Chest/Pot/Ore 叠加、顶部图例带、图例文字或矿种说明；画布高度等于 `mapPixelHeight`。用户世界 1px 默认导出由 8400×2438 变为 8400×2400，SHA-256 新基线为 `bb8a94a8e7a54db7144e9147111cf9ffaffb4bf04c5582dc5ddb6e11af215c7b`（旧基线 `b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`）。
- `export` 不再生成 `<output>.markers.json`；报告移除 `markers`（含 `oreByKind`）、`legend`、`worldOreChoice` 与 `image.legendBandHeight`。`scan` 数据层统计与六条数据层断言仍保留。
- `export` 删除 `--markers`、`--no-markers`、`--no-legend`；传入时作为未知选项退出 2。GUI 的“导出地图”不再弹出导出选项窗，直接选择保存位置。
- **右键用户标记功能彻底删除**：右键菜单/交互、编辑器窗口、标记叠加层、七色调色板、`<world>.wld.terramap-notes.json` / `.terramap-notes.bak.json` 读写与导入/导出入口、World Info 行和相关测试一并删除。`.markers.json` 一直是导出标记清单，不是用户备注 sidecar。
  - 成功打开世界时清理该世界的两个旧备注 sidecar，以及同目录中 schema/world 信息匹配的旧 `.markers.json` 清单（不递归、不匹配的其它文件不删）。
  - 下一次导出时清理同输出主名的旧 `.markers.json`。无法定位的任意历史路径不做全盘通配删除。

### 界面与交互

- 左侧导航调整已**撤销**：阶段14曾把左栏压到 150 DIP 并删除前置图标/副标题小字；验收后按用户要求恢复阶段13的 **200 DIP**、图标、副标题及导航样式。左导航专用 smoke 断言随之删除；其余阶段14改动保留。
- 搜索卡固定为 **输入框 → 定位 → 重置** 同一行；搜索“重置”语义不变。
- 测距采用 **B 形态**：一个贴着图格边界、覆盖起点/终点及两者之间区域的虚线矩形框，沿用原黄色描边与浅填充；无圆角，与搜索定位的实线圆角框区分。0.5×/1×/2× 宽高为 `(Δx+1)/(Δy+1)` 个图格。
- **保存窗口**在当前视口帧之上按搜索定位框 → 测距框合成 PNG；不含坐标/结果文字、小地图或底部提示。测距只有第一点时也保存当前预览；取消后不画。

### 保留的数据层

- `ItemMarker`、`ItemLocator` 的 Pot/Ore 扫描、`OreKinds`、`ScanStats`、`ItemMarkerIndex`、`ItemLocatorVerification` 与数据层验证测试均保留。悬停箱内容、箱子搜索、世界信息统计与 `--tile` 查询不依赖 `ItemMarker`，行为不变。
- 静态导出的“地形外观”不变；跨管线地形颜色断言继续通过（2× 导出现在是 8400×2400，1× 是 4200×1200）。
