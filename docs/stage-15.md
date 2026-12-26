# 阶段 15：NPC 字段文案、导出 JSON 可选化与旧工程清理

本轮包含三项：

1. 世界信息字段 **“已有 NPC 名称” → “已有 NPC”**。
2. 回答并处理“导出地图时附带的 .json 是什么、有什么用”：它是 `<output-stem>.report.json` 导出审计报告，阶段 15 起改为**仅显式 `--report <json>` 才生成**。
3. 清理 `C:\Users\loria\Documents\泰拉自动化工程` 下的构建临时文件、旧副本与残留。

## 1. “已有 NPC”

- `MainWindow.xaml.cs` 的 `WorldHeaderItems` 字段 label 改为 `已有 NPC`；`App.xaml.cs` 的期望列表和 `WorldInfoValue` 查询同步。
- 世界信息仍是 `WorldInfoCard`：世界头部 **17** 项 + 存档计数 **5** 项；字段值/顺序/中文化逻辑不变。
- 当前 README、`docs/gui.md`、绿色版 README 及历史阶段记录里的同名字段已替换；`stage13` 的 smoke 字段顺序检查继续通过。

## 2. 导出 JSON：是什么、为什么、怎么处理

阶段 14 之后默认导出仍会生成 `<output-stem>.report.json`。它是导出审计/复现报告，不是地图本身所需，也不是任何查看器的依赖。原报告字段：

- `world.*`：世界标题、版本、尺寸、难度、邪恶；
- `image.*`：PNG 文件名/格式/每图格像素、画布尺寸、`bytes`、`sha256`；
- `tables.*`：数据表 ID/条目数、动态色风格；
- `scan.*`：ItemLocator 的扫描统计（保留的数据层）；
- `runtime.*`：进程峰值工作集；
- `assertions[]`：六条 ItemLocator 数据层验证。

**用途**：自动化验证、PNG 字节哈希基线、复现导出环境和问题定位。它不改变 PNG，也不是地图或任何功能使用的输入。**对普通“导出一张图”而言不是必要文件**，所以不再默认产生。

### 阶段 15 行为

- 默认 `export` / GUI“导出地图”只写 PNG。未传 `--report` 时不写 `<stem>.report.json`，也不再打印 `Report:`。
- 保留 **显式可选** `export ... --report <json>` 用于审计、复现与测试；报告字段与阶段14一致（六条数据层断言；无 markers/legend/worldOreChoice）。
- 命令行 `--help` 更新为 `optional audit report path; export writes no JSON by default`。
- 默认导出前，`LegacyTerramapFileCleanup.DeleteLegacyReportForOutput` 只会清理同主名、`schemaVersion=1`、`tool` 为 Terramap、world 指纹和 `image.fileName` 均匹配的旧 report；不会是 Terramap report 的文件不删。`.markers.json` 仍不生成。
- GUI smoke 不再读 report：色风取 `MainWindow.TerraMapColorStyleId`，哈希直接对 PNG 计算；新增 `defaultReportAbsent=true` 断言，`exportCheck.reportExists=false`。
- 报告不再进入 `artifacts/gui/` 当前默认导出证据；`artifacts/stage15/` 不包含 `.report.json`。

主要改动文件：`src/Terramap.Cli/ExportCommand.cs`、`src/Terramap.Core/Saves/LegacyTerramapFileCleanup.cs`、`src/Terramap.Gui/App.xaml.cs`、`tests/Terramap.CliTests/Program.cs`、`tests/Terramap.Tests/Program.cs`、相关文档。

## 3. 旧自动化工程目录清理

`C:\Users\loria\Documents\泰拉自动化工程` 是开发期的临时构建/证据暂存目录。阶段15 已完成验证、证据归档到本仓库 `artifacts/stage15/` 后，删除其中的 `work/`、`_buildtemp/`、阶段14/15 的 smoke 输出与打包 staging、以及旧 GUI DLL 备份。最终该目录为空（只保留文件夹本身）；源码、文档、测试与最终证据都在 `C:\Users\loria\Documents\沙盒地图工程`。

## 验证

- `Terramap.Tests`：仅 fixtures **597** 项、带用户世界 **629** 项通过（新增 2 条旧 report 清理断言）。
- `Terramap.CliTests`：**114** 项通过（默认不写 report、显式 `--report` 写出、PNG 字节不变、report.fileName 与清理等断言）。
- GUI smoke：`smokePassed=true`、`stage14.checksPassed=true`、`stage10.checksPassed=true`；`exportCheck.reportExists=false`、`stage10.exportFeedback.defaultReportAbsent=true`；视口仍为 1108×875 px，PNG 哈希仍为 `bb8a94a8e7a54db7144e9147111cf9ffaffb4bf04c5582dc5ddb6e11af215c7b`。
- 绿色版 smoke 与 zip/manifest/checksum 同步；最终证据见 [artifacts/stage15](../artifacts/stage15/README.md)。

## 相关文档

- 阶段14（导出仅地形、Marker/图例移除、测距B、用户标记删除、左导航撤销）：[stage-14.md](stage-14.md)
- 变更记录：[CHANGELOG.md](../CHANGELOG.md)
