# 阶段 11：高亮可见性、删除视口 Marker 叠加与色块排序

状态：**已实现，等待验收**。Q1–Q3 已确认的范围是：只删 GUI 连续视口的 Chest / Pot / Ore 渲染
叠加，保留 Marker 数据层与静态导出；新增位于“悬停识别”和“地图色块”之间的“查找实例”卡；
地图色块按 `数量` / `名称` 排序；本阶段按 **3 排序 → 1 删除 Marker/查找实例 → 2 高亮** 的
低风险到高风险顺序实施。

> **后续修订（用户验收后）**：用户认为“查找实例”功能不理想，**整个功能已全部删除**
>（卡片、按钮、类型/索引状态、处理器、smoke 字段与测试均移除），右栏恢复“悬停识别 /
> 地图色块”两卡，模式与静态导出数据层仍保留。排序控件也从 `ComboBox` 改成与右侧
> “重置”同一 `GhostButtonStyle` 的 Button `TileLegendSortButton`，显示当前 `数量` / `名称`，
> 点击切换；排序规则与不持久化语义不变。下文保留阶段 11 初次实现记录；当前界面以
> 本注、README 和 `docs/gui.md` 为准。最终 smoke 的 `findInstanceUiRemoved=true`、17 Button。

## 1. 删除连续视口 Marker 叠加、保留数据、查找实例

### 删除边界

- `ContinuousViewportRenderer.Render` 不再接受 `ItemMarkerIndex`，`DrawMarkers` 及其在
  高亮之后的视口绘制调用删除。`ContinuousViewportStats` / `ViewportFrameInfo` 不再含
  `MarkersDrawn` / `MarkerLayerEnabled` 字段；`ViewportCanvas` 的请求和 `MainWindow`
  也不再构造/传入 GUI 的 MarkerIndex。
- **数据层保留**：`ItemMarker`、`ItemLocationResult`、`ItemLocator`、`ItemMarkerIndex`、
  `ChestHitIndex`、`MarkerPainter` 与静态导出都还在。用户世界实例数仍为
  箱子 513、罐子 59,436、矿石 310,980（共 370,929）。
- **悬停识别不依赖 Marker 渲染**：`ChestHitIndex.Build(document.Chests, …)` 仍从 Chests
  区段、footprint 与占用构建；`ResolveHoverTarget` 先查这个索引再读 `Chest.Items`。
  暂停/固定、切页/平移缩放保留、箱子内容物、罐子/矿石的 active Tile 识别都不受影响。
- **静态导出不删 Marker/图例**：导出图的 Marker 和顶部 Chest / Pot / Ore 图例带保持原样；
  阶段 2 的“Chest 标记与游戏地图一一对应”数据/导出验收也不变。默认 1px 导出的
  SHA-256 仍为 `d2ce7f89acbe3914dd495b547788927a1ee9218e3a8bf1080b148943ccb3ddd7`。
- smoke 以反射断言 `DrawMarkers` 方法和旧 `ViewportFrameInfo` Marker 属性不存在，并实际
  记录三类数据实例数；单元测试在 1× / 1.37× / 2× / 4× 对准旧 Marker 锚点验证看到的是
  地形颜色、不是 Marker 色。

### 查找实例卡

`MapSidebarScroll` 的顶层顺序：**悬停识别 → 查找实例 → 地图色块**。新卡标题“查找实例”，含：

- 类型下拉框：`箱子` / `罐子` / `矿石`，默认 `箱子`；
- `上一处`、`下一处` 按钮；
- 状态 `第 i / N 处 · (x, y)`；未开始时 `未开始`，0 实例时 `未找到…实例` 且两按钮禁用；
- 这个世界实例顺序沿用 `ItemLocationResult` 的 `TileY, TileX` 升序（同位置按原数据顺序）。

行为：未开始搜索时“下一处”去第 1 处、“上一处”去最后 1 处；此后按 ±1 并首尾循环。
跳转把目标置于视口中心；当前 zoom <1 时设为 1×，≥1 时保持。随后走原 `HoverTarget` 路径
固定目标：箱子显示名称与内容物，罐/矿走 active Tile。查找不改变色块选中、排序或筛选。
切换类型回到未开始且不清已固定对象；下一次跳转替换固定；重开世界类型回箱子、索引清空。
无世界时类型框、上一处、下一处均禁用。Esc/取消固定/空白取消保持原规则。

**没有**新增全局实例列表或按内容物的文本搜索；找箱子的路径是选类型 → 上一处/下一处 →
自动居中固定 → 在悬停识别卡里看内容物。

## 2. 高亮可见性

根因：旧高亮为固定 2 输出像素（不是缩放后变 1px）；它只画在选中 mask 的边界并向内填，
fit 时一个图格仅约 0.125 px，1–2 格稀疏矿可能连像素采样都没有，因此“2px 轮廓”无法让
它变成可读目标。70% 去饱和只保留 30% 色度以及红色靠近红系图格会削弱对比，但不是主因。

### 最终公式与绘制

- **灰白化**：`Y=(54R+183G+19B+128)>>8`；每个通道（含 alpha 不变）
  `out=(70Y+6950)/100`，即 **100% 去饱和** 后混 30% `#E6E6E6`。选中的纯色/7B 贴图内部
  保持原值；marker 不再进入视口帧。
- **红框**：仍为 `#FFFF3B30`，宽度按 zoom 分档
  `clamp(floor(zoom)+1, 2, 4)`：1×/1.37×→2px、2×→3px、3×/4×→4px（输出像素，非 DIP）。
- **外光晕**：从选区边界向外依次 1px 近黑 `#FF101010`、1px 白 `#FFFFFFFF`，与红框分开
  绘制。红色系和彩色/贴图内部都靠这层中性双色环与背景分开，不依赖换红框颜色。
- **低倍定位符**：`16×zoom <2px` 且该选中 TileId 的全图 active 数 ≤256（`HighlightSparseCountThreshold`）
  时，按该 TileId 的**真实格坐标**（`TileHistogram.CountActiveTilesWithSparsePositions`）
  画固定 7×7：中心 3×3 为地图色块同色，外 1px 深、1px 白；不依赖像素采样是否恰好采到，
  大块选中不铺点。稀疏位置表只在世界加载时扫描并缓存；世界/选中改变时才变化。
- 两种地形路径共用同一个高亮后处理：纯色 mask 路径（zoom<0.5）与 zoom≥0.5 的 tile-run
  批量路径；未高亮/空选择的字节与整数 zoom 插值一致性断言保持。
- **不加**整块 20% 红底。红框只画在选区内侧，外光晕在外侧，不改变平坦地形之外的行为。

### 验收判据（单元 + GUI smoke）

1. **fit 稀疏目标**：fixture 的 656 号 2 格稀疏 TileId；fit 每图格约 0.15px 下，两个真实
   格中心各有 7×7 图例色核心+深/白双环。用户世界另选 1 格稀疏 TileId（322）生成
   `ui-highlight-sparse-fit.png`，确认 fit 仍可选中和发现。
2. **大片连续块**：zoom 1 / 2 / 4 分别逐像素验证红框档位、双色外光晕、选中内部保持、
   其他像素 100% 去饱和+30% 灰；联合块边界没有内部红线。
3. **多种稀疏色块**：同时选择 3 个稀疏 TileId（656 / 574 / 668，共 7 格），每个点的
   中心保留各自图例色，并逐格检查深/白环；fit 选择变化触发下一帧即出现。
4. **高倍截断**：同一 `highlightSparsePositions` 在 1× 不产生定位符（按位相同），防止在
   正常轮廓已可见时又铺点。
5. 贴图路径也通过同样的边界/灰白/定位符断言；空选择与未高亮帧逐字节一致。

### 性能（改前/改后）

同一 1920×1080 `--continuous --highlight-top 10` 基准：选中世界直方图前 10 个 active
TileId（9,166,075 / 11,044,425 active 格，83.0%）；仅量 `ContinuousViewportRenderer.Render`。

| 基准 | 无高亮 pooled p50 | 高亮 pooled p50 | 高亮/无高亮 |
|---|---:|---:|---:|
| 阶段10留档 | 11.19–17.18 ms | 26.42 ms | 1.54–2.36× |
| 阶段11重测 | 29.56 ms | 58.57–59.74 ms（2 次） | 1.98–2.02× |

当前主机无高亮基准自身也比阶段10慢约2倍，所以绝对 ms 不能横向比较；相对高亮倍率仍在
阶段10范围，未观察到确定的额外相对回退。fit p50 改后 266.98–302.38 ms（无高亮 122.55），
相对2.18–2.47×；阶段10 fit 是135.42/54.99–62.80（2.16–2.46×）。在共享主机上无高亮
基准也没有达到历史 p95 门槛；这些数字是**极端大选择的全分辨率成本**，不代表一般选择。
GUI zoom≥1 拖拽仍用现有50%输出分辨率预览。原始 JSON 保存在 `artifacts/stage11/benchmark/`。

## 3. 地图色块 `数量` / `名称` 排序

- “地图色块”标题行增加下拉框 `TileLegendSortBox`，可见选项严格为 **`数量` / `名称`**；
  默认 `数量`。`TileLegendSortBox`/`TileLegendItem` 的 smoke 字段记录选项、当前模式和顺序。
- `数量`：全局 active 数降序 → **按名称排序规则** → TileId 升序；
  `名称`：完整无声调拼音字典序 → 原显示名 ordinal → TileId 升序。等拼音同名才按 TileId；
  不以笔画或数量作名称模式的并列。
- 非汉字开头（`TNT桶`、`CRT巨石` 等）排全体中文之后；尾部按不区分大小写的 invariant
  ordinal。pinyin 键来自 `data/tile-name-pinyin-zh.json`（754 条，全小写 ASCII 字母/数字
  无声调；pypinyin 0.56.0 生成、MIT，`THIRD_PARTY_NOTICES.md` 与
  `docs/licenses/pypinyin-MIT.txt`；只是生成期工具，没有运行时依赖）。
- 选择保存在 `_selectedTileIds`（按 TileId）不随排序丢；排序刷新列表后恢复选中，
  `ScrollTileLegendToTop` 明确跳回顶部。搜索词不丢；**先过滤再按当前模式排序**，清空
  恢复当前排序。数量列仍取世界直方图的全图计数，不是过滤后的可见行计数。
- 不持久化：没有 `ui-settings.json`，不写现有 `settings.json`。同窗口内重开世界保持所选
  模式；重启进程回默认数量。smoke 验证切到名称后 reload 仍名称、切回数量后一致。
- 1.5× 测试字号下，计数列由固定72改为 Auto+MinWidth96、名称列左右 margin 2/4，
  `sidebarClippedAt150=[]`；100%正常测量同样无裁切。

## 4. 回归与顺序

- 实施顺序：**3 排序 → 1 Marker 删除/查找实例 → 2 高亮**。排序先稳定数据/UI，再改渲染层，
  最后改需要像素和性能验证的高亮。
- `Terramap.Tests`：**fixtures 561 / 带用户世界 589 checks PASS**；`Terramap.CliTests`：
  **92** 项 PASS（不是旧记录的87）。原有 `clamp`/动态色跨管线、名称覆盖、箱子热区、
  导出语义与 CLI 导出哈希保持；新增 `TileNamePinyinCatalog`、排序总序、稀疏完整位点表、
  新高亮像素、无 Marker 叠加断言。
- GUI smoke（修订后最终）：`stage8/9/10/11` 全部 `checksPassed=true`；`mapSidebarBlockTitles=
  ["悬停识别","地图色块"]`，`findInstanceUiRemoved=true`，17 Button、3 RadioButton、
  9 ListBoxItem 的样式/焦点审计通过；排序 Button 与重置 Button 引用同一 Style，
  此时显示 `数量`；排序、筛选、跳顶、选中保留与稀疏定位 smoke 继续通过。
- 导出：保留 GUI 连续视口无 Marker，但静态导出仍带 Marker 图例；没有传不存在的
  `--legend-font-size`。默认 `export` PNG 哈希保持不变；当高亮存在或空选择变化不影响导出。
- **未做**：WorldGen、`.twld`、跨平台 GUI、CLI 导出语义变更或高亮新渲染后端（仍是
  SkiaSharp 的既有后处理/绘制），以及实例列表/按箱子内容物搜索。
- 证据目录：`artifacts/stage11/`；最终截图/JSON 在 `artifacts/gui/`。
