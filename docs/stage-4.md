# 阶段 4：CLI 入口与收尾

状态：已实现并通过 CLI 进程级测试、单元/集成测试与视口基准重跑，等待确认。

## 设计落地摘要

- **两套量纲分名**：`export --pixels-per-tile 1|2`（每 tile 1 或 2 px）与 `viewport --zoom 1..4`（每 tile `16×zoom` = 16/32/48/64 px）。两者 `2` 的含义相差 16 倍：2 px/tile 对 32 px/tile。帮助、README 与导出报告均写明。
- **旧 `--scale` 拒绝**：export 与 viewport 均以退出码 2 拒绝，并提示新参数；不保留静默别名。
- **export 报告兼容**：新增 `image.pixelsPerTile`；保留 `image.scale` 为同值的旧字段兼容别名（旧阶段 2 报告里它也是 px/tile，不是 zoom）。
- **viewport**：`terrascope viewport <file.wld> --center X,Y --width W --height H --zoom S --output frame.png [--pan-frames N --pan-dx D]`。
  - `--center` 是整数 tile 坐标，以该 tile 中心为画面中心；必须位于世界范围内。
  - `--width/--height` 为像素；`--zoom` 1..4；`--output` 仅接受无损 PNG（其他格式退出 2）。
  - `--pan-frames N --pan-dx D` 必须成对出现；N≥1；D 为非零整数、**单位是屏幕像素**。先渲染首帧，然后进程内 `PanBy(D,0)` N 次，只保存最终帧；打印每次 `PanBy` 的 min/p50/p95/p99/max 与最终帧统计。`|D| >= width` 时触发全帧重绘，输出可见 `panFullRedrawFrames=1/…`、`Final frame: fullRedraw=True, overlapPixels=0`。
  - 示例 `artifacts/stage4/viewport-5000-1500-zoom2.png`：1920×1080、PNG、zoom 2、tile 32px，中心 (5000,1500)。
- **seed B 模式**：`terrascope seed <seed> --size small|medium|large` 只校验（非空、非纯空白、≤64 字符、无控制字符、大小三选一）并退 5；提示先用 Terraria 服务端生成 `.wld`，再交给 parse/export/viewport。不实现 WorldGen，不启动服务端，不写 `.wld`；非法参数退 2。
- **退出码单源**：`src/Terramap.Cli/ExitCodes.cs` 定义 0/1/2/3/4/5；`Program.Main` 的所有 catch/usage/help 返回都用这些常量；每个子命令的帮助尾部都调用同一 `ExitCodes.PrintTable()`。帮助顶层修正为 `--help` 退出 0（无参数才退出 2）。
- **退出码 4 的回归核对**：`WorldFormatException`（含 `UnsupportedWorldVersionException`）catch 在任何 I/O catch 之前，统一返回 3。CLI 进程测试把 1.4.6.2 fixture 头 4 字节改成 330 后跑 `parse`，确认退出 3 且 stderr 为 `World format error`；缺文件确认 4。原先返回数字的赋值已替换为 `ExitCodes.*` 常量，无 format→4 路径。
- **跨管线颜色一致性**：静态图与视口共用 `TerrainColorizer`；新增端到端断言，比较真实无损静态 PNG 与真实视口帧。
- **长尾归因（保守措辞）**：未进一步分解；已排除 GC、chunk 解压、图章缓存 miss。依据：Run 1 唯一 >16ms 帧（frame 426，23.118ms）该帧 GC 0/0/0、chunk 解压增量 0、图章缓存 miss 0；测量的 900 帧窗口确实有 GC 1/1/1、chunk 解压 1 次、缓存 hit 31,500/miss 0，但这些不落在该慢帧上。Run 2 的 900 帧没有 >16ms 帧（max 9.648ms）。
- **基准补计**：`countersDuringMeasured` 与 `slowFrames[]` 写入基准 JSON；计数字段包括 `gcGen0Collections/gcGen1Collections/gcGen2Collections`、`decodedChunksBeforeMeasured/AfterMeasured/DuringMeasured`、`stampCacheHits/stampCacheMisses`、`framesOver16Ms`；慢帧条目记录该帧 GC、chunk 解压增量与 stamp miss。

## 统一退出码（README / 所有 --help / ExitCodes 常量一致）

| 码 | 含义 |
|---:|---|
| 0 | 成功（包括任意 `--help`） |
| 1 | 未预期内部错误，或验收/导出断言失败 |
| 2 | 命令/参数错误 |
| 3 | `.wld` 格式错误，包括未知/不支持的版本 |
| 4 | 文件 I/O 或数据表错误 |
| 5 | seed 需先用 Terraria 服务端生成 `.wld` |

## 跨管线 RGBA 一致性断言结果

在 `Terramap.Tests` 的 `RunRendererTests` 里，对 fixture 世界选择通过 `FindClearCell` 得到的非 marker tile，要求离任意 marker 至少 3 个 tile，并覆盖四类：

| 类别 | 采样条件 | 比较 |
|---|---|---|
| active | `IsActive && Liquid==None` | 静态 PNG 像素 vs 视口同一 tile 中心 RGB A |
| wall | `!IsActive && WallId!=0 && Liquid==None` | 同上 |
| sky | `!IsActive && WallId==0 && Liquid==None` | 同上；并额外断言静态像素 = `TileColorTable.GetSkyColor(y, TilesHigh)`，证明用 `y/(TilesHigh−1)` 世界总高度归一化 |
| liquid | `!IsActive && WallId==0 && Liquid!=None && Amount>0` | 比较**叠加后的最终 RGBA**（src-over 到天空），并断言不等于液体原始 ARGB |

- 1× 静态 PNG（`--pixels-per-tile 1`）对 viewport zoom 1；2× 静态 PNG 对 zoom 2。采样点由辅助函数 `StaticTerrainSamplePoint` 统一给出：1× 是 `(x, y+bandH)`，2× 是 `(2x+1, 2y+bandH+1)`（与阶段 3 marker 整数锚点一致）。视口侧取该 tile 的像素块中心。
- 全部使用无损 PNG/内存渲染 RGBA 逐像素比较。
- 结果：`PASS: 407 checks ...`（带外部世界；不带为 386）。原阶段 3 的 387 项全部通过，新增 20 项；四类 × 两 scale 的 RGBA 断言全部通过。

## CLI 进程级测试结果

`Terramap.CliTests` 独立进程启动真实 `terrascope.exe`（CLI bin 输出）：

**`PASS: 76 CLI process checks.`**

覆盖：

- 顶层/parse/export/viewport/seed 五个 `--help` 入口都退出 0，并都含同一 0/1/2/3/4/5 退出码表；顶层 help 有新旧量纲对照，export help 注明“NOT viewport zoom”，viewport help 注明 pan-dx 单位为屏幕像素和全帧退化阈值。
- `export --scale 1` 与 `viewport --scale 2` 均退出 2、错误提示指向新参数、且不写图片。
- `export --pixels-per-tile 1` 成功退出 0，生成 PNG + report + markers；检查 PNG 尺寸、report 的 `image.pixelsPerTile==1`、`image.scale==1`、7 个断言、`worldOreChoice=Unconfirmed`。
- `viewport` 单帧成功，生成 320×180 PNG，stdout 写明 `zoom 2` / `tile 32px`。
- `viewport --output frame.bmp` 退出 2（仅 PNG）。
- `viewport --pan-frames 6 --pan-dx 3` 退出 0，输出 `frames=6, dx=3 screen px/frame`、`panFullRedrawFrames=0/6`、`Final frame: fullRedraw=False`，PNG 尺寸 320×180。
- `--pan-frames 1 --pan-dx 320 --width 320` 指出 `panFullRedrawFrames=1/1` 且 `Final frame: fullRedraw=True, overlapPixels=0`。
- `seed 12345 --size small` 退 5，并提示用 Terraria server 生成 `.wld`；`--size enormous` / 缺 `--size` 退 2。
- 版本 330 世界 parse 退 3（World format error），缺文件退 4。

## 视口基准重跑（带新计数）

配置同阶段 3：10,000×10,000 合成世界，1920×1080，zoom 2（32px tile），60 暖身 + 900 测量帧，每帧 1 屏幕像素水平 pan。

| 指标 | Run 1 | Run 2 |
|---|---:|---:|
| mean | 4.640 ms | 4.558 ms |
| p50 | 4.186 ms | 4.114 ms |
| p95 | **6.453 ms** | **6.349 ms** |
| p99 | 6.937 ms | 6.806 ms |
| max | 23.118 ms | 9.648 ms |
| 冷帧 | 24.646 ms | 23.857 ms |
| 测量窗口 GC (gen0/gen1/gen2) | 1 / 1 / 1 | 2 / 1 / 1 |
| 测量窗口 chunk 解压 | 1 | 1 |
| 测量窗口 stamp hit / miss | 31,500 / 0 | 31,500 / 0 |
| >16ms 帧数 | 1（frame 426） | 0 |

Run1 慢帧明细（`slowFrames[0]`）：milliseconds 23.1184，`gcGen0/1/2=0/0/0`，`decodedChunkDelta=0`，`stampCacheMisses=0`，tilesRendered=35，dirtyPixels=1080。完整数据见 `artifacts/stage3/viewport-benchmark.json` 与 `...-run2.json`。冷帧仍只访问可见的 2 个 chunk（全部 24,649 个），稳态平均 35/2135 tile、1 chunk 访问、1080 脏像素、2,072,520 blit 像素。

## README 与 --help 更新清单

- 顶层 help / `README.md`：补充 `viewport`、`seed`、新参数名、量纲对照、旧 `--scale` 拒绝说明；退出码表 0/1/2/3/4/5 三处一致（`ExitCodes.cs`、所有 help 输出、README）。
- `export --help`：把 `--scale` 替换为 `--pixels-per-tile`，写明“NOT viewport zoom”、默认 2、旧参数被拒；附退出码表。
- `viewport --help`：写明 `--zoom` 的 `16*zoom` 像素含义、`--pan-dx` 为屏幕像素、配对约束、只保存末帧、PNG-only、`|D| >= width` 全帧退化；附退出码表。
- `seed --help`：写明 B 模式（校验后退 5、不启动服务端/不产 .wld）；附退出码表。
- `parse --help`：移除旧的错误退出码文本，改为统一表。
- README 增加“阶段 2 导出报告字段”整节（schema 1：world/image/tables/markers/scan/worldOreChoice/legend/runtime/assertions 全部字段解释，含 `pixelsPerTile` 与 legacy `scale` 区别）、量纲表、viewport/pan 单位与限制、seed B、退出码表、测试命令与结果、目录与产物。

## 产物

- `artifacts/stage4/terrascope.exe` 及 CLI 依赖/data（win-x64，已裁剪其它 RID 的原生库）；`terrascope.cmd` 指向它。
- `artifacts/stage4/viewport-5000-1500-zoom2.png`：1920×1080 viewport 示例帧。
- `artifacts/stage4/unit-tests-with-world.log`、`unit-tests-fixtures-only.log`、`cli-process-tests.log`：本轮原始测试输出。
- `artifacts/stage2/world-1.4.6.2-2x.png` 用最终 CLI 的 `--pixels-per-tile 2` 重新导出（阶段5 PNG-only），报告含 `image.pixelsPerTile=2`。
- `artifacts/stage3/viewport-benchmark*.json` 已更新为带 GC/解压/缓存 miss 字段和 `slowFrames` 的新结果。
