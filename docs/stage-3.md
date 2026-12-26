# 阶段 3：实时“游戏视角”视口

状态：阶段 3 已确认；阶段 4 已在保留本阶段 API 的基础上添加生产 `viewport` CLI（见 `stage-4.md`）。文中的基准表已同步阶段 4 补计 GC/解压/缓存 miss 后的结果。

## 设计决策（16 条）

1. **API**：`ViewportRenderer` 提供要求的 `RenderViewport(centerTileX, centerTileY, tilesPerScreenWidth, scale)`，该四参重载生成正方形画面（边长 `tilesPerScreenWidth × 16 × scale`）；同时提供显式 `RenderViewport(centerTileX, centerTileY, widthPx, heightPx, scale)` 作为任意尺寸主入口（1920×1080 用此重载）。`scale ∈ {1,2,3,4}`。
2. **返回类型**：返回不可变 `SKImage` 快照（`SKImage.FromPixelCopy` 自屏幕缓冲拷贝）；之后继续渲染不会改变先前已返回的图片。
3. **相机**：原点为缩放后世界表面中的整数屏幕像素 `(OriginX, OriginY)`；按 tile 中心定位时 `center = (tileX+0.5)·16·scale`，再减去半屏。原点按世界范围夹紧，世界比视口小时从 0 开始，超出世界的像素用 palette 的 fallback 天空色。整数像素原点避免半像素采样。
4. **可见范围**：从屏幕矩形反算 tile 范围，包含左右/上下被裁掉一部分的边缘 tile；循环只重叠这些 tile 所在 chunk，并只 `GetChunk` 这些可见 chunk。**从不遍历全世界**。
5. **缓冲区与缓存**：持有 `_front` / `_back` 两张 `RGBA8888` 屏幕位图；改动时写 back 再交换。另有 `TileStampCache`：按“最终 ARGB + 当前 tile 像素尺寸”缓存 `16·scale` 见方的 SkiaSharp `SKBitmap` tile 图章（默认 LRU 容量 512），改 scale 时清空。
6. **地形取色**：静态图与视口共用 `TerrainColorizer`，层叠顺序保持 **前景 Tile → Wall → 液体(alpha) → 天空**；液体 alpha 乘 `LiquidAmount/255`，天空仍按 `y/(TilesHigh−1)` 的表内控制点分段线性插值。没有新的散落颜色常量。
7. **冷启动/首帧**：无历史帧、宽高变化、scale 变化或移动距离达到整屏时做完整重绘：back 先铺 fallback，再绘制全部可见 tile 图章；冷帧的 chunk 解码/图章创建不计入稳态指标。
8. **平滑滚动**：`PanBy(deltaScreenX, deltaScreenY)`（正 X/Y 表示视口向右/下，画面内容相对左上移）调用 `RenderAtOrigin`。若新原点与旧原点重叠，先把旧 front 与新 back 的重叠区域按 RGBA 行 span **直接 memcpy 式 blit**，再仅为新暴露的右侧/左侧/上方/下方条带重绘。条带之外的像素全部来自上一帧 blit。
9. **位移边界**：`PanBy(0,0)` 不重算地形，返回内容完全相同的快照并记为 overlap；多方向/正负位移的棋盘式序列在测试中都与同原点的全新整帧重绘逐像素一致。|dx|≥宽度或 |dy|≥高度时走全量重绘。
10. **统计**：每帧 `LastStats` 记录 Origin、可见 tile 行列/数量、`FullRedraw`、`UsedOverlap`、脏区数、脏像素、blit 像素、实际绘制的 tile 数、chunk 访问数及图章缓存状态；基准/测试据此证明“只重绘新暴露区域”。
11. **基准隔离**：性能基准在 `tests/Terramap.Benchmarks`，使用真实 `ChunkedTileStore` 的 24,649 个压缩 chunk 构造 10,000×10,000 内存合成世界；不把合成世界写成 `.wld`，不占阶段 4 CLI 的范围。
12. **基准方法**：1920×1080、scale 2、tile 32px；冷帧后 60 帧预热，测量 900 帧连续水平滚动（1 屏幕像素/帧）；每帧计时包括 `PanBy`、快照创建与快照释放。报告 min/mean/p50/p95/p99/max 与帧统计，不用平均值掩盖长尾。
13. **性能目标**：稳态 p95 ≤16ms。两次独立 900 帧测试均通过；同时记录 p99 与 max，不把冷帧混入热路径统计。
14. **仅可见工作**：基准的冷帧只访问 2 个 chunk（可见 tile 61×35=2135，含边缘部分 tile）；稳态平均只绘制 35 个 tile/帧（新暴露竖条）而非全部 2135 个，平均访问 1 个 chunk。
15. **位置与依据**：`ViewportRenderer.cs`、共享取色 `TerrainColorizer.cs`（并让静态图也复用它）、`tests/Terramap.Benchmarks/Program.cs`、`artifacts/stage3/*.json`。
16. **不包含**：阶段 3 尚未添加生产 CLI 的 `viewport` 子命令、marker/图例叠加、视口缓存导出、GPU 路径。纯 CPU SkiaSharp 路径已完整可用。

## API 与行为

```csharp
// 要求的四参签名：正方形（边长 tilesPerScreenWidth*16*scale）
SKImage RenderViewport(int centerTileX, int centerTileY, int tilesPerScreenWidth, int scale);

// 任意像素视口；CLI/基准使用 1920×1080
SKImage RenderViewport(int centerTileX, int centerTileY, int widthPx, int heightPx, int scale);

// 平滑移动；只有先前已渲染过一帧时可用
SKImage PanBy(int deltaScreenX, int deltaScreenY);

// 显式使用屏幕像素原点；可用于确定性测试/截图
SKImage RenderViewportAtOrigin(long originX, long originY, int widthPx, int heightPx, int scale);

ViewportRenderStats? LastStats { get; }
```

- 返回图片使用 `RGBA8888`、不透明；一个 `ViewportRenderer` 同一时刻只维护一个视口/缩放状态。
- 旋转/缩放/改尺寸会使历史屏幕缓存失效；`TileStampCache` 按 tile 像素尺寸清空后重建。
- 视口不读取整张地图的静态渲染结果，不解析 `.wld`，只拿 `IChunkSource` + `TileColorTable`。

## 正确性验证

`Terramap.Tests` 追加 viewport 断言，当前结果：

- 带你的世界：`PASS: 387 checks on fixture, corruption, locator and rendering cases.`
- 不带 `TERRAMAP_USER_WORLD`：`PASS: 366 checks ...`

覆盖内容：

- 640×360 @2× 首帧：可见 tile 21×13=273（含边缘部分 tile），冷帧仅解码并访问可见 chunk（1 个）；`TilesRendered == VisibleTileCount`，中心 tile 的颜色与色表分层计算一致。
- 四次不同方向位移 `(37,-23), (-54,17), (11,7), (-4,-9)`：`FullRedraw=false`、`UsedOverlap=true`，脏区数与脏像素、blit 像素均与公式相符；每一步与同 origin 的全新整帧重绘做完整 RGBA 像素 hash 比较均相同。无位移 `PanBy(0,0)` 的 hash 相同且不重绘 tile。
- 先前返回的 `SKImage` 在后续滚动后 hash 不变，快照相互独立。
- scale 1/2/3/4 均以 `16*scale` 的 tile 像素网格渲染，宽高和中心 tile 颜色检查通过；四参数重载返回 320×320。
- 基准断言：冷帧全量、冷帧只解码可见 chunk、所有测量帧增量/有 overlap blit、每帧绘制 tile 数少于可见 tile 数、p95 ≤16ms。

## 性能基准

环境：Windows 10.0.19045 x64，.NET 8.0.34，8 个逻辑处理器，Intel Core i5-10310U（处理器标识 Intel64 Family 6 Model 142 Stepping 12），Release。合成世界 10,000×10,000、24,649 个压缩 chunk；构建用时约 1.36 秒，未写 `.wld`。以下为阶段 4 加入 GC/解压/缓存 miss 计数后的重跑值。

| 指标 | Run 1 | Run 2 |
|---|---:|---:|
| 测量帧数（预热 60 帧后） | 900 | 900 |
| mean | 4.640 ms | 4.558 ms |
| p50 | 4.186 ms | 4.114 ms |
| p95 | **6.453 ms** | **6.349 ms** |
| p99 | 6.937 ms | 6.806 ms |
| max | 23.118 ms | 9.648 ms |
| 冷帧（首帧，不入稳态） | 24.646 ms | 23.857 ms |
| 冷帧可见 tile / chunk | 2135 / 2 | 2135 / 2 |
| 稳态每帧平均绘制 tile | 35.0 / 2135 visible | 35.0 / 2135 visible |
| 稳态平均 chunk 访问 | 1 | 1 |
| 稳态平均脏像素 | 1080 | 1080 |
| 稳态平均 blit 像素 | 2,072,520 | 2,072,520 |
| 测量窗口内 GC（gen0/gen1/gen2） | 1 / 1 / 1 | 2 / 1 / 1 |
| 测量窗口内 chunk 解压次数 | 1 | 1 |
| 测量窗口内图章缓存 hit / miss | 31,500 / 0 | 31,500 / 0 |
| 900 帧后总解码 chunk | 3 / 24,649 | 3 / 24,649 |

报告文件：`artifacts/stage3/viewport-benchmark.json`、`artifacts/stage3/viewport-benchmark-run2.json`。

两次 900 帧测试的 p95 与 p99 都低于 16ms；Run 1 有 1 帧 >16ms（frame 426，23.118ms），Run 2 没有（max 9.648ms）。目标采用热路径 p95 ≤16ms，不把单个 max 样本伪装成达标。Run 1 的慢帧该帧 GC 增量为 0/0/0、chunk 解压增量为 0、图章缓存 miss 为 0；该窗口有 GC 1/1/1、chunk 解压 1 次、图章 miss 0，但都不落在该慢帧上。结论：**未进一步分解；已排除 GC、chunk 解压、图章缓存 miss**。

优化记录：最初重叠区用 `SKCanvas.DrawBitmap` 缩放式 blit，900 帧下 p95≈15.24ms、p99≈17.06ms；改成同一 RGBA8888 缓冲之间的按行 span 拷贝后，当前两次测试 p99 降到 6.94/6.81ms，均值约 4.56–4.64ms。剩余时间主要来自每帧创建独立 `SKImage` 快照的 1080p 拷贝与未压缩屏幕缓冲操作；热路径 p95 仍明显低于 16ms 目标。

## 限制

- 仅做 CPU SkiaSharp；未实现 OpenGL/WebGL 后端，也没有 GPU 回退需求。
- 当前用近似色 tile 图章，不含 U/V 帧外观、marker、图例；那是静态地图/后续增强范围。
- 基准是单机、两次运行的合成场景数据；不同 CPU/内存/系统负载会改变绝对数值，因此同时保留 p95、p99、max 和原始 JSON。
- 四参接口无法表达非正方形画面，所以 1920×1080 使用显式宽高重载；四参重载保留为要求的正方形便捷接口。
