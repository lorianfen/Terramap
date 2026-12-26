# 本机世界选择器（当前最新版）

“打开世界”不再直接落到一个空白的文件对话框，而是先显示一个小型的“本机世界”列表：

- 列出默认 Terraria 存档目录、Steam 云存档目录，以及当前已打开世界
  所在的目录；只查这些已知位置，不扫描全盘。
- 每行显示文件名（不含 `.wld`）、来源标签、世界格式版本、大小、修改时间和完整路径。
  世界格式只读取文件开头 4 字节，不解析整张世界；不支持或读不了的版本会明确标出。
- 按修改时间从新到旧排序，路径去重；只接受真正以 `.wld` 结尾的文件，
  `.wld.bak` 等备份不会列出来。
- `打开所选`（或双击一行）走原来的 `OpenWorldFromPathAsync`；`浏览其他位置…`
  仍打开系统文件对话框。没有任何结果时会显示空状态，仍可浏览其他位置。
- `刷新` 会重新扫描并尽量保留之前的选中项。
- 阶段 12 批 1 起还会把 `settings.json` 里的最近打开/收藏世界合并到顶部：收藏行
  来源为“★ 收藏”，其他已打开世界为“最近打开”，按收藏优先、最近打开时间排序。
  不存在的历史路径被跳过；其他默认位置的结果继续按修改时间排序。

## 实现

| 文件 | 作用 |
|---|---|
| `src/Terramap.Core/Saves/WorldLocator.cs` | 默认目录发现、Steam userdata 发现、`.wld` 枚举、版本读取、排序和去重 |
| `src/Terramap.Gui/WorldPickerWindow.xaml(.cs)` | 本机世界列表窗口、空状态、刷新、双击/打开按钮与浏览入口 |
| `src/Terramap.Gui/MainWindow.xaml.cs` | `ChooseAndOpenWorldAsync` 先显示列表；选择后复用既有打开流程 |

默认目录来自 `Environment.GetFolderPath(SpecialFolder.MyDocuments)`，因此被 OneDrive
重定向的“文档”也能找到。
Steam 目录先从 `HKCU\Software\Valve\Steam\SteamPath` 查找，再回退到常见安装路径；
随后检查 `userdata\<数字账号>\105600\remote\worlds` 和 `remote`。

所有枚举都只读并吞掉“无权限/目录不存在”等可恢复错误，显示在
`WorldSearchResult.Warnings` 中，不让一个坏目录拖垮整个列表；不写入世界文件。

## 验证

- `Terramap.Tests`：当前带用户世界 **646**、仅 fixtures **614** checks PASS；
  阶段 12 批 1 新增 10 条 `WorldLocator` 测试（只列 `.wld`、忽略 `.wld.bak`、去重、
  修改时间倒序、支持/不支持版本、来源标签、缺失目录警告、当前目录候选、
  重复根目录只扫描一次）。
- `Terramap.CliTests`：**107** CLI process checks PASS。
- GUI smoke 新增 `worldPicker` 结果并全部 true：列出当前世界、版本/来源元数据、
  摘要数量、空状态、无选择时“打开所选”禁用、选择后启用、刷新从空到有结果、
  截图存在。本次 smoke 找到 3 个世界（4 个已知位置），截图见
  `artifacts/gui/ui-world-picker.png`；`gui-smoke.json` 的
  `worldPicker.checksPassed=true`。

阶段 12 后仍不包含：任意文件夹的递归搜索、云端/网络位置、缩略图。历史/收藏
只保存路径、GUID、名称、尺寸等关键信息，不保存世界内容；需要后续另行设计缩略图缓存。
