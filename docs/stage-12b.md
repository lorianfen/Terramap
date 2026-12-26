# 阶段 12 批 2：用户标记与测距

> 注：本页测距的欧氏/像素/Δ 读数、黄色虚线和 5 色调色板是初版记录；验收后修订已改为青色横竖 Ruler 带、`宽x高` 读数和 7 色板，见 [stage-12d.md](stage-12d.md)。

状态：**批 2 已实现并回归**。本批只实现功能 **2 用户标记** 与 **4 测距**；功能 5 图层开关、9 矿石热力图已在开工前取消，未恢复连续视口的 Marker 叠加。未改 `ContinuousViewportRenderer`、贴图合成、高亮公式；只增加 WPF 叠加层、坐标映射辅助方法及独立对话框。

## 1. 用户标记（功能 2）

### 数据与文件

- 新模型/存储：`Terramap.Core.Annotations.WorldAnnotation`、`AnnotationDocument`、`WorldAnnotationStore`。
- sidecar 与 `.wld` **同目录**，文件名是 `<世界文件名>.wld.terramap-notes.json`。
  - 不用 `<outputstem>.markers.json`：那个名字已是 CLI 导出程序 Marker 清单，两个语义不能混。
  - 身份键为 `worldGuid`；同时保存 `worldName`、`worldId` 便于排查。路径只用于定位，不用整文件 hash 做主键。
  - `schemaVersion=1`，`kind="terramap-user-notes"`。
  - 每条 note：`id: Guid`、`tileX`、`tileY`、`text`、`colorHex(#RRGGBBAA)`、`createdAtUtc`、`updatedAtUtc`。
- 校验：坐标必须在世界范围内；`Id` 非空且唯一；文字 trim 后非空且 ≤240 字；颜色必须为 `#RRGGBBAA`；`updatedAtUtc >= createdAtUtc`；最多 1000 条。坏条目被忽略并计数警告；`schemaVersion/kind` 错、无效 JSON 则不应用。
- `worldGuid` 不匹配时 `AnnotationLoadStatus.WorldMismatch`，**不把标记贴到错世界，也阻止通过右键覆盖该 sidecar**。未打开的坏文件同样不应用；此时世界信息状态会说明未载入。
- 保存用临时文件 + `File.Move(overwrite:true)` 原子替换；只写 sidecar，**从不写 `.wld`**。写入失败会回滚刚才的内存修改、显示错误提示，不悄悄改存别处。
- 每次成功保存会把 `worldGuid` 等头部信息同步到文档；读取已有文件后 `WorldName/WorldId` 用当前 `WorldHeader` 刷新。
- 导入前若现有 sidecar 存在，会复制为固定的 `<世界文件>.wld.terramap-notes.bak.json`；同目录只保留最后一次 backup。
- 导入合并 `WorldAnnotationStore.Merge`：
  - 新 id：逐条加入。
  - 同 id 内容（文字/坐标/颜色）相同：跳过，不算冲突。
  - 同 id 内容不同：按 `updatedAtUtc` 新者胜；相等时确定性地保留当前条；计入 conflicts。
  - 返回 `Added / Updated / Skipped / Conflicts`，UI 用 toast 说明数量和 backup 文件名。
  - 导入文件 GUID 不属于当前世界时明确拒绝，当前列表不变。
- 本轮不做云端/网络同步、目录递归搜索、独立全屏标记管理窗口；多设备可手工复制 sidecar 或通过“导入用户标记…”合并。

### UI 交互

- 地图右键（空白图格）→ `AnnotationEditorWindow` 新建；右键/左键已有徽标 → 编辑。
- 编辑器：最多 240 字多行文本框、字符计数、5 种调色板（金黄/天蓝/青绿/珊瑚/淡紫）；已有自定义色会追加“自定义”选项保留原色。删除按钮仅编辑已有标记时显示，并弹确认。
- 地图叠加 `AnnotationLayer`：每条标记是一个带颜色边框的小徽标，最多显示 24 字（多行压成一行），完整文字与坐标在 ToolTip。只显示当前可见世界范围内的标记；相机平移/缩放/窗口尺寸引发的新帧会重新定位；点击徽标不会穿透到地图。
- 地图/世界信息没有新增持久化 UI 设置；用户标记只写 sidecar。
- 世界信息页顶部增加“导入用户标记…”/“导出用户标记…”按钮，以及一行 `用户标记：N 条 · 文件：…` 状态；世界参数区增加“用户标记”汇总行。导出走另存 JSON（已有标记文件仍保留原 sidecar）。
- `AnnotationStatusText` 在未加载坏文件时会显示警告；`AnnotationSummaryForWorldInfo` 在 mismatch/invalid 时显示“未载入（原因）”。

## 2. 测距（功能 4）

- 地图卡片标题旁新增 `MeasureButton`（“测距”/进行中显示“取消测距”）。点击开始新测量（清除旧结果）；测量进行中再点取消。
- 第一次左键单击选择 A → 鼠标在有效图格移动时显示虚线预览和实时读数；第二次左键单击选 B 并结束测距模式，恢复普通单击固定识别对象的行为。A/B 期间左键点击不会再固定悬停对象。
- 右键或 Esc 清除当前测量（包括已完成的显示）并退出模式。关闭工具后普通左键、拖拽、滚轮、方向键照旧。
- 叠加 `MeasurementLayer`：A/B 金黄色点（12 DIP）与虚线，顶部 `MeasureReadoutPanel` 读数字。读数字随平移/缩放重定位；`ViewportFrameInfo` 更新时也会重算屏幕坐标。
- 距离以 tile 坐标计算：`dx = xB-xA`、`dy = yB-yA`、`欧氏距离=sqrt(dx²+dy²)` 格、世界像素距离为 `格数 ×16`。读数同时显示 ΔX/ΔY（带符号）。`1 格=16 世界像素`，**不是当前 zoom 的屏幕像素**；因此缩放改变线/点屏幕位置，不改变距离读数。
- 示例（smoke）：`测距：A (122, 468) → B (125, 472) · 欧氏 5.0 格 · 80 世界像素（1 格 = 16） · ΔX +3 · ΔY +4`。
- 不写世界、不写 sidecar、不进设置、不持久化测量；切换世界时 `LoadAnnotationsForWorld` 会先清除测量。
- 覆盖层不拦截输入：`MeasurementLayer` 设 `IsHitTestVisible=false`；AnnotationLayer 空白背景为 null，只有徽标自身命中。

## 3. 与现有路径的关系

- 未触碰 `ContinuousViewportRenderer` 的像素管线、贴图合成器、高亮/稀疏定位符、阶段11“默认不画 Marker”的结论。
- `ViewportCanvas` 增加到 `TryGetTileAtDipPoint` 的 DIP→tile 映射，供右键标记使用；未改采样数学。
- 本轮默认 PNG、M4 文本、阶段12批1搜索与导出选项均未回退。默认 1px 用户世界 SHA-256 仍为 `b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`。
- 用户标记与程序 Marker 仍分开：`ItemMarker`/`.markers.json` 保持原用途；`WorldAnnotation`/`.terramap-notes.json` 是用户手写内容。

## 4. 验证

构建：`沙盒地图工程.sln` Release，0 警告 / 0 错误。

- `Terramap.Tests`：fixtures **602**、带用户世界 **631**（比批1 的 591/620 各 +11），全部 PASS。新增 `RunAnnotationStoreTests` 覆盖：sidecar suffix 与 `.markers.json` 不同、round-trip、保存不改 `.wld`、无临时文件、GUID 不匹配拒绝、坏 JSON、无效字段过滤、合并的 added/updated/skipped/conflicts、冲突同时间确定性、backup 精确副本。
- `Terramap.CliTests`：**104** 项不变，全部 PASS（本批无 CLI 参数或导出行为变更）。
- GUI `--smoke <world> artifacts/gui --export-check`：`smokePassed=true`；stage8/9/10/11/12 全部仍通过；`stage12b.checksPassed=true`。
  - 用源世界的**临时副本**（只复制 `.wld`，不复制任何 sidecar）打开测试，源世界 SHA-256 前后不变、临时 `.wld` 字节前后不变，证明保存用户标记不写世界。
  - `stage12b` 通过：初始为空；右键标记对话框可构造；添加 1 条后 layer 可见且 `ui-annotation.png` 存在；编辑后 sidecar JSON 里有新文字与当前 worldGuid；导入新增第 2 条；已有 sidecar 的 `.bak.json` 生成；错 GUID 文件被拒绝且数量不变；证据 JSON 已写入输出。
  - 测距：进入模式；A 后移动出现“测距预览”；二次点击结束且读数为 5.0 格 / 80 世界像素；`ui-measure.png` 存在；zoom 从 2 改 1 后读数完全相同；Esc 对应的取消路径（同一 `CancelMeasurement`）隐藏读数和线；测量前后悬停固定状态不变；最后重新打开原始世界。
  - 新增按钮 `MeasureButton`/`ImportNotesButton`/`ExportNotesButton`，主窗口 Button 数从 22 变 **25**；`mapSidebarBlockTitles` 仍为 `["搜索定位","悬停识别","地图色块"]`，1.5× 文本无裁切；旧 stage8/9/10/11/12 结构断言继续通过。
- 证据在 `artifacts/stage12b/`：fixture/world/CLI 日志、完整 `gui-smoke.json`、`ui-annotation.png`、`ui-measure.png`、`notes-smoke.json`、`import-smoke.json`；`artifacts/gui/` 已刷新为最新构建及 smoke 产物。

## 5. 未做与边界

- 不实现功能 5（图层开关）或9（矿石热力图）；它们仍是取消状态。
- 不实现小地图、tModLoader、TileEntities、WorldGen、写回 `.wld`。
- 标记只是文字+颜色+单图格坐标；不支持任意多边形、贴图、缩放级别绑定、富文本或多人实时协作。
- 最多显示全部在读的 1000 条标记，每条只画一个徽标；本轮未做标记全局列表/搜索。
- 剪贴板受宿主会话限制时，“复制种子”仍只会给出失败提示（承继阶段12批1），与用户标记/测距无关。
