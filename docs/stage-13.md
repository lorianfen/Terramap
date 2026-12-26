# 阶段 13：交互细节、信息页整理与 tModLoader 功能移除

状态：**已实现并通过回归**。本轮按确认：不解析 `.twld`，并把此前 tModLoader 检测、提示、CLI 字段与 tModLoader 存档目录扫描全部删除；其余交互修订按用户确认的 Q1–Q4 口径实施。仍未改连续视口采样、贴图选帧与高亮公式，不写回 `.wld`。

## 1. 出生点：精确 1× 并居中

- `WorldHeader.HasValidSpawnPoint` 与 `WorldHeader.IsValidSpawnCoordinate(x, y, wide, high)` 要求 `SpawnX > 0 && SpawnY > 0` 且严格在 `TilesWide × TilesHigh` 内。`SpawnX/SpawnY` 仍来自 `.wld` 头部（用户世界 4196,407；v1.4.6.2 fixture 2105,286）。
- `ViewportCanvas.GoToSpawn()` 现在先 `CenterOnTile(SpawnX, SpawnY)`，再 `SetZoom(1.0)`：不论当前是 fit、0.5×、2× 还是 4×，结果都是中心 `(SpawnX+0.5, SpawnY+0.5)`、zoom **恰好 1×**；原先“保持当前 zoom”的行为已删除。`Home` 键走同一方法。
- 无效出生点时：`GoToSpawn()` 返回 `false` 且不移动相机；`RecenterButton.IsEnabled=false`，Tooltip 为“没有可用的出生点（SpawnX/SpawnY 缺失或无效）”；World Info 的“世界出生点”行显示 `未记录或无效（SpawnX=…, SpawnY=…）`；`Home` 通过 `SpawnPointUnavailable` 事件显示 feedback（标题“没有可用的出生点”，详情含 SpawnX/SpawnY）。不再用 clamp 静默走到边界。
- 仍使用独立的“出生点”按钮，不是复用/替换 1× 按钮。`FitButton`/`ZoomOneButton`/`ZoomHalfButton` 没有选中态或 `IsChecked`，点击出生点不会改变任何“选中缩放按钮状态”。

## 2/3. 测距结果与搜索定位同款样式

### 结果位置与样式

- `MeasureReadoutPanel` 从地图视口内移到“实时视口”标题行、`MeasureButton` 的右侧（同一 `StackPanel` 的下一个子元素）。
- `MapOverlayText` 的坐标 pill 与测距结果共用 `OverlayPillBorderStyle` / `OverlayPillTextStyle`：`Background=Brush.OverlayBackdrop`（`#CC0D0D0D`）、`Padding=10,6`、`CornerRadius=4`、`FontFamily=Segoe UI`、`FontSize=13`、`FontWeight=SemiBold`、`Foreground=Brush.OverlayForeground`（`#FFFFFFFF`）。结果不再用青色文字、无底色文字或贴 L 形的旧面板。
- 测距文字仍只写 `"{宽}x{高}"`（例如 `3x4`）。开始测距前隐藏；第一点 A 后出现（同点预览为 `0x0`）并随鼠标实时更新；第二点 B 后持续显示最终值。缩放/平移不改变读数，文字也不再随 L 形移动。Esc、右键、再次开始新测量、重开世界清空。原 A→预览→B、右键/Esc 取消、缩放不改变读数的交互不变。

### 测距高亮与搜索定位对齐

- 抽公共 `SearchHighlightRectangleStyle` 并于 `SearchFlashRectangle`、`MeasureHorizontalBand`、`MeasureVerticalBand` 三处使用：`Stroke=#FFFFD21F`、`StrokeThickness=3`、`Fill=#33FFD21F`、`RadiusX/Y=4`。L 形几何仍保留：水平带在 A 行、从 A.x 到 B.x，竖直带在 B 列、从 A.y 到 B.y，厚度为 `TileDip`（一图格）。
- 没有独立端点圆点、十字线或斜线；端部由 4 DIP 圆角风格体现（与搜索框同款 Rectangle 样式）。测距层仍 `IsHitTestVisible=False`，在视口 overlay 层中，位置由 tile 坐标和 `ViewportFrameInfo` 在平移/缩放时重算。
- 闪烁：预览（A 之后到 B 之前）静止；第二点 B 完成后启动 `_measureFlashTimer`，按搜索定位相同的 **120ms × 8 步**切换两条测量带的可见性，8 步后停止并常亮。中间步只隐藏带，结果 pill 仍显示；取消时停止计时器并清空状态。
- 搜索定位本身仍居中目标并至少提到 1×（`CenterOnTile`）；测距**不移动相机、不改 zoom**。两者都随平移/缩放重算，目标离开可见区域时隐藏。搜索定位的 960ms 闪烁后也保持可见，直到下一次搜索/重置。

## 4. 删除 tModLoader / `.twld` 功能

- 删除 `src/Terramap.Core/Saves/TModLoaderSupport.cs`；删除 GUI 的 `_isTModLoaderWorld`、`_tModLoaderSidecarPath`、`IsTModLoaderWorld`、`TModLoaderNotice`、`TModLoaderSidecarPath`，以及打开世界时的 `.twld` 探测、基础数据模式 toast、标题后缀、World Info 的 `tModLoader` 行和有关失败包装。
- CLI `parse --json` 不再输出 `IsTModLoader`、`TModLoaderSupportLevel`、`TModLoaderNotice`，文本 summary 也不再打印。JSON 的 `SpawnX`/`SpawnY` 仍保留。
- `WorldLocator` 不再扫描 `My Games/Terraria/tModLoader/Worlds` 或旧版 `ModLoader/Worlds`；不再有 tModLoader 专项世界目录入口。仍扫描原版存档、Steam 云存档和当前世界目录。
- `.twld` 现在完全不读、不解析、不写；同名 `.twld` 的存在不会改变打开、CLI 或提示。它被当作无关文件忽略。新增 CLI 回归：带垃圾 `.twld` 的 `.wld` 仍解析退出 0，且三组旧字段不出现。项目范围仍是仅支持原版 `.wld` 结构（194–329）；没有 mod 内容支持。README/“边界与数据”更新为这一限制；旧的 tModLoader 历史记录明确标注已废弃。
- 未新增 tModLoader 依赖，也未添加其源码；此前仅做了公开源码可行性调研，没有进入实现。

## 5. 世界信息页：单卡双组行列表

- 删除“世界参数”和“存档内容”两张并列的 `CardStyle`/`WrapPanel` 小卡，合并为同一张 `WorldInfoCard`（标题“世界信息”）：
  - 顶部“世界”概览卡保留（世界名、摘要、徽章、复制/收藏/导入导出用户标记等操作）。
  - 同一卡内的浅色分组标题（`Tag=WorldInfoGroup`）仅作轻量小标题：“世界头部”与“存档计数”，不再是独立卡片。
  - 两列 label/value 纵向行（label 170 DIP，value 余宽，`TextWrapping=Wrap`）。`Boss / 事件状态` 的三行文本在 value 内正常换行。
- 字段顺序与值不丢：顶部分组 18 项（文件名、文件大小、文件版本、已知发行版、生成器版本、世界种子、难度、邪恶、困难模式、特殊种子标志、世界尺寸、世界出生点、世界标识 GUID、世界编号、路径、Boss / 事件状态、已有 NPC、用户标记）；存档计数组 5 项（宝箱、告示牌、非玩家角色、微光城镇非玩家角色记录、图格区块）。
- “怪物生成点”仍未恢复；“硬核模式”并非当前模型字段（只有 `IsHardMode` 的“困难模式”）。tModLoader 行已随第 4 项删除。

## 6. 搜索定位重置

- 在搜索卡的“上一处/下一处”之后新增 `SearchResetButton`（内容“重置”，Tooltip：“清空搜索栏和定位标记，不移动视口，也不改变地图色块选中”），初始禁用。
- 启用条件：`_document is not null` 且（搜索框有文字 OR `_searchResults.Count > 0` OR `_searchFlashTile is not null`）。`OnSearchBoxTextChanged`、`ResetSearchResults`、`RunSearchAsync` 和 `ResetSearchState` 后均同步状态。
- 点击调用既有 `ResetSearchState()`，清空：搜索框文字与结果列表/`_searchResults`、`_searchResultIndex`、`_searchOccurrenceIndex`、`_searchOccurrences`、`_searchOccurrencesLimited`、上一处/下一处（禁用）、`SearchPositionText`、搜索摘要（回到“输入图格名或物品名。”）、`_searchTilePositions` 缓存、搜索黄色框与计时器。恢复占位“物品”，重置按钮自身回到禁用态。
- **不**移动相机中心或 zoom，**不**改变地图色块的选中集合/高亮，**不**改悬停固定或用户标记。smoke 通过实际单击该按钮验证上述全部状态与视口/选中不变，并输出 `ui-search-reset.png`。

## 验证

- 构建 `dotnet build 沙盒地图工程.sln -c Release --no-restore -m:1 -nodeReuse:false`：0 warning / 0 error。
- `Terramap.Tests`：**带用户世界 646 / 仅 fixtures 614** checks PASS（阶段12d 的 651/620 → 删除 6 条 tModLoader 断言、加入 1 条 Spawn=0/越界校验的净结果）。
- `Terramap.CliTests`：**107 CLI process checks** PASS（原 109，删除 4 条 tModLoader 断言，新增 2 条：残留 `.twld` 被忽略、旧字段不出现）。用户验收提到的“CLI 87 项”与仓库当前 `Terramap.CliTests` 自阶段12d 后的 109 项不一致；本次按现有全部 107 项回归执行，没有删除无关旧断言。`--legend-font-size` 自阶段6 起已不存在，本次默认 `export` 调用同阶段12d。
- GUI smoke 最终 `smokePassed=true`；`stage8/9/10/11/12/12b/12c/13` 全通过。
  - `stage12b.annotations` 新增 true：`measurementHiddenBeforeStart`、`measurementResultBesideButton`、`measurementResultStyleMatchesOverlay`、`measurementHighlightStyleMatchesSearch`、`measurementFlashStarted`、`measurementFlashFinished`；`measurementText="3x4"`。
  - `stage12c.details`：`spawnButtonLabelled/spawnDataValid/spawnNavigationCentered/spawnSetsOneX=true`（zoom 2 后调用出生点 → 中心 4196.5,407.5、zoom=1）；旧 tModLoader 字段全部移除。`minimapChromeTrimmed=true`。
  - `stage13.checksPassed=true`：`worldInfoUsesUnifiedCard/worldInfoGroupTitlesPresent/worldInfoFieldsPreserved`；搜索重置 10 余项状态全 true；无效出生点副本（把头部 `SpawnX/SpawnY` 置 0）的 `invalidSpawnDisabled/infoExplained/requestRejected/promptShown/didNotMoveViewport/screenshotExists/restoredWorld=true`。
- 视口（125% DPI）仍为 **1108×875 px**、70×56=3920 可见图格；默认 1px 导出 SHA-256 仍为 `b4be7e1f4206c47ca5c4f27a7603d70d0a7c4db6a12e7139f6e0503b51fa894b`。跨管线 RGBA parity 断言继续通过。`clickableControlStyleChecksPassed=true`（26 Button；新增一个重置按钮）。桌面绿色版 smoke 也通过（`green-smoke.json`：`smokePassed=true`、`stage13.checksPassed=true`、`measurement=3x4`、`viewportW=1108`、`spawnSetsOneX=true`）；`portable-data/settings.json` 哈希前后未变。
- 证据：[`artifacts/stage13/`](../artifacts/stage13/README.md) 含三份最终测试日志、`gui-smoke.json`、`ui-measure.png`、`ui-world.png`、`ui-search-reset.png`、`ui-invalid-spawn.png` 等；`artifacts/gui/` 已用最终构建刷新。
