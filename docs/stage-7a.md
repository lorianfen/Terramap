# 阶段 7A：TerraMap 1.4.5 完整动态地图色（唯一默认色）

状态：**已验收**（用户已确认）。**TEdit palette v3 已删除；TerraMap 1.4.5 完整动态地图色是唯一且默认的色彩。** 7B 贴图渲染已另行实现，见 `docs/stage-7b.md`。

## 最终色彩规则

- 地形颜色只由 `TerraMapColorResolver` 决定；`StaticWorldRenderer`、`ViewportRenderer`、`ContinuousViewportRenderer` 的构造都强制要求 resolver，v3 `TerrainColorizer.OverSky` / `OverSkyFast` 路径已删除（`TerrainColorizer` 只剩 `ToSkColor` 工具）。
- `data/tile-color-table.json` 不再是 palette；它只保留名称、marker/legend、fallback 展示元数据，以及 TerraMap option0 的展示字段（用于图例示意色）。它的 `paletteId` 是 `terramap-1.4.5-dynamic`；旧 `tedit-map-colors-1.4.6.2-approx-v3`、5 个雪/冰 override、旧液体/天空值都已移除。旧 `sky` 字段是两端 `#FF000000` 的未使用兼容占位，动态层颜色才是权威。
- CLI 的 `--terramap-colors` 开关已删除；不传任何颜色参数就是 TerraMap 动态色。旧参数按未知选项退出2；`--colors` 只能换展示元数据表，不改变动态规则。
- GUI 的“颜色风格”下拉框及运行时 `SetTerraMapResolver` 已删除；关于页只保留固定说明，无 v3 可选。图例色块用 TerraMap option0 示意，实际画面按 frame/context 动态选色。
- 导出报告 `tables.tileColorStyle` 与 `tables.tilePaletteId` 都是 `terramap-1.4.5-dynamic`。
- 来源快照：TerraMap/terramap.github.io main `19ef83a77235291f3be29839aac5a1727bf17766`（2026-12-16，package 0.1.13，README 为 1.4.5）；TEdit MapColors.xml @ `543a84f71f79848b0d6e167afb0e0ed48a117f47` 仅作对比/来源记录，MS-PL 保留。TerraMap 根 LICENSE 为 MIT (c) 2015 Jason Coon，package.json 写 ISC，按根 LICENSE 保留于 `docs/licenses/TerraMap-MIT.txt`。

## 动态规则实现

- `TerraMapColorProfile`：按 754 tile（最多13选项）/367 wall/367 fallback/4 liquid/32 paint 的行数校验加载；`styleId = terramap-1.4.5-dynamic`。
- `TerraMapColorResolver` 完整移植 `tileMapColor.ts` + `mapRenderer.ts`：全部63个 `TILE_COLOR_VARIES` id（其中60个有多选项）、树/蘑菇树、蛛网棋盘、隐藏平台、lava moss，以及 frame/邻接选色、首选项回退。
- tile/wall paint 的 HSV 混合（含 color-convert 的逐次取整）、echoBlock/echoWall、液体覆盖、墙 fallback、四层 `getLayerColor`（<315 常量天空、>=315 渐变、Remix 天空、地下/洞穴/地狱）。
- `TileCell` 从8字节扩为15字节，保留 FrameU/FrameV（未 framed 为 -1）、TilePaint、WallPaint、EchoBlock/EchoWall；`WorldHeader` 保存 WorldSurfaceY/RockLayerY/HellLayerY。旧 fixture 的旧 FNV hash 期望不变；parser 在 v1.4.6.2 fixture 保留83,501个 frame U/V 对。
- `TerraMapColorResolver` 的整数字段构造重载供合成基准使用；真实 GUI/CLI 都从 `WorldHeader` 构造。

### wall fallback 的正确 RGB（按用户修订）

已删除 TerraMap 快照 `walls.ts` 的 `hexToRgb` channel shift（原先把 G/B/A 当 R/G/B）。`wallFallbackColors` 现在从正确的 `#RRGGBB` 通道取值（例如 wall 21 `#365962`、wall 93 `#646067`），只在基础 `wallColors` 缺失或黑色时用。对提供世界，相对旧 bug 版动态导出有542个像素不同（20,470,200像素中约0.0026%），来自命中的 wall id 21、91。图例/主 wallColors 不受影响。

## 验证

- **JS oracle**（`tests/Fixtures/terramap-dynamic-oracle.json`）：用 TerraMap 原 TS 的 `getTileColorRaw`，修正其 `walls.ts` 解析后重新生成3个版本、共22,400个随机状态；覆盖全部63个 varying id、四种液体、tile paint、echoBlock/echoWall。C# resolver 逐格和聚合 hash 全等；数据集为 v318 normal 400×24、v329 remix 400×24、v273 pre-315 200×16。
- **最终单元/集成测试**：`Terramap.Tests` **444 / 469**（仅 fixtures / 带外部世界）。v3 专属色值/旧 sky/v3 对比断言和可选风格测试已删除；TerraMap profile、层界、83,501 frame、oracle、跨管线动态色等继续通过。`Terramap.CliTests` **92**（含旧 `--terramap-colors` 拒绝并退出2、默认 report style 两项）；`Terramap.Benchmarks` 与两套 CLI/GUI 均重新构建通过（0 warning）。
- **完整真实世界默认导出**（不传颜色 flag）：退出0，8.44秒，8400×2438 PNG，370,929 markers；报告 `tileColorStyle=tilePaletteId=terramap-1.4.5-dynamic`；见 `artifacts/stage7a/world-default.report.json`。
- **GUI smoke**：`gui-smoke.json` 的 `colorStyle.styleId=terramap-1.4.5-dynamic`；默认 map/about 截图已是动态色，无颜色下拉框；stage6 结构与右侧栏文字无裁切断言仍通过。`--export-check` 的 GUI 导出退出0，报告 `tileColorStyle=terramap-1.4.5-dynamic`。单帧 smoke 的 `frameMilliseconds=35.484`（仅为一次首帧，不是 p95）。
- **连续视口基准（动态色为默认后）**：1920×1080、提供世界、一次 `--continuous` 运行：zoom≥1 pooled p95 **8.98 ms**、p99 10.88 ms、max 15.59 ms；fit p95 **19.18 ms**、p99 20.95 ms；首帧 69.4 ms；`targets.allPass=true`。原始 JSON：`artifacts/stage7a/m2-continuous-dynamic-1920x1080.json`。
- 最终证据在 `artifacts/stage7a/`：`ui-map.png`、`ui-about.png`、`smoke-viewport.png`、`gui-smoke.json`、`gui-smoke-export-check.json`、`smoke-export.report.json`、`world-default.report.json`。`artifacts/gui/` 是同一最终构建的发布目录，`overview.png` 已重拍。
- 历史对照（已删除、非当前可选风格）：旧动态（bug fallback）对 v3 的 GUI 视口差21.11%、fixture 导出差51.81%，数值留档于 `artifacts/stage7-research/removed-v3-vs-dynamic-color-diff.json`；不能作为当前默认的差异声明。旧 `artifacts/stage7-research/color-source-comparison.json` 保留来源调研。

## 许可/归属

- TerraMap 根 LICENSE MIT (c) 2015 Jason Coon；package.json 写 ISC，冲突已记录于 `THIRD_PARTY_NOTICES.md` 与 `docs/licenses/TerraMap-MIT.txt`。TEdit MS-PL 通知与许可证保留；动态色 profile 的 `teditCommit` 只作比较来源。没有分发游戏贴图/二进制。
- TerraMap `MapHelper.ts` 自述颜色来自 Terraria 反编译；本项目仅保留调查得到的数值规则。

## 未做

- 7A 最终态下地形渲染、导出、默认 CLI 参数与报告均只走 TerraMap 动态色；不存在 v3 回退/选择路径。后续 7B 的高缩放贴图另有记录。
