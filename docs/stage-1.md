# 阶段 1：解析层最小闭环

状态：阶段 1 已完成并确认。后续阶段直至阶段 4 已在该解析层上实现；本文保留阶段 1 当时的记录，后续能力见 README 与 `stage-2.md` / `stage-3.md` / `stage-4.md`。

## 设计决策（16 行）

1. **版本范围**：格式版本 194–329 采用同一套以版本阈值驱动的 V2 桌面读取器；用户已确认当前最新为 1.4.6.2（文件版本 329）。超出范围在读取到版本 dword 后立即报 `UnsupportedWorldVersionException`，带偏移 0。
2. **只读字节**：所有定宽整数由 `BinaryReader` 显式按小端读取；不使用 `unsafe`、`BinaryPrimitives` 解析或原生调用。字符串使用有界的 7-bit 长度前缀 + UTF-8。
3. **指针语义**：文件内 section count 是头部中的 `int16`，之后是同样数量的 `int32` 边界指针。指针 i 是第 i 个区段的**结束边界**，不是起点；代码按 count 读取和校验，不把 11 写死为所有版本的数量。
4. **动态边界**：根据版本确定有效指针数（194–209 为 9 个有效边界，210–219 为 10 个，220+ 为 11 个）。旧版本 fixture 的尾随零指针保留在 `RawPointers` 中但绝不当偏移使用；非零尾随指针视为错误。
5. **区段 0 原始字节**：`RawHeader` 保存 `[0, headerEnd)` 的不可变拷贝，其中包含版本、magic、文件头标志、指针表和 tile-frame 位图。后续回写只能基于该原始拷贝做等宽 patch。
6. **HeaderFlags**：在 `pointer[0]..pointer[1]` 的顺序流中解析头部字段；读取到所需字段（WorldId、边界、尺寸、GameMode、isCrimson、HardMode 等）即可停止，剩余字节不丢弃也不参与猜测。
7. **瓦片解码**：按文件实际顺序 x 外层、y 内层读取 RLE 记录，展开到 64×64 分块；每块用 Deflate（Fastest）压缩保存，`ChunkedTileStore` 以 64 块 LRU 按需解压。不存在 W×H 的内存二维数组。
8. **TileCell**：阶段 1 保留 8 字节 `{TileId, WallId, LiquidAmount, Liquid, Shape, Flags}`；`TileId` 与 `IsActive` 分离，因为 TileId 0 是合法前景（Dirt）。liquid 枚举的 Shimmer 值保持为 TEdit 的 8。
9. **Chests**：版本 <294 时读全局 `int16 maxItems`；版本 294+ 时每个箱子在 Name 后读 `int32 maxItems`。每槽读 `int16 Stack`；仅当 `Stack > 0` 再读 `int32 ItemId` 和 `byte Prefix`。`Items` 仅物化非空槽，`Slot` 记录原槽位。
10. **Signs 与 NPCs**：Signs 格式为 `int16 count` 后每项 `text string, x int32, y int32`；NPCs 按版本处理 shimmer 城镇列表、int32 SpriteId、town NPC 住所/变体/HomelessDespawn 以及 Mob 链。全部消费到区段末尾。
11. **错误边界**：每个 section 都由单独 `MemoryStream` 窗口和 `SectionReader` 包围。任何读取不能跨过区段；成功解析后必须恰好消费完该区段。异常携带绝对文件偏移、版本、区段、规则以及可读细节。
12. **分区校验**：头部 magic 仅允许 `relogic` 或 `xindong`，文件类型必须为 2（World）；指针必须从解析到的头部末尾开始、严格递增且小于文件长度；指针表截断会报告当前 EOF 偏移。
13. **Footer 校验**：从最后一个有效边界开始读取 `bool flag=true`、标题、WorldId，三者必须与头部一致，且 footer 必须恰好到 EOF。它同时验证目录末端不是随便指向的偏移。
14. **版本差异**：高度 v222+ 的 Wall 高字节、v269+ 的第 4 tile header / Shimmer、v294+ 的箱子容量、v315+ 的 NPC 字段都通过 `WorldVersionProfile` 的显式阈值门控；未知结构不静默跳过。
15. **CLI 与 TEdit 对齐**：`parse` 默认打印 TEdit `WorldHeaderInfo` 对应字段（Title、Version、TilesWide、TilesHigh、Seed、GameMode、IsCrimson、IsHardMode、IsFavorite 等），并额外打印计数。`--json`、`--chests`、`--tile X,Y` 提供机器可读的检查入口。`GameModeText`、`EvilBiome`、`SizeCategory` 按 TEdit 规则计算。
16. **验收方式**：自动化 runner 用 4 个版本的 TEdit 官方 fixture（194/273/318/329）做字段、区段边界、箱子与完整瓦片校验和断言，并构造截断/越界/错误版本等负例；另有 27 个不同文件版本的 fixture 成功解析清单。

## 已实现文件

| 文件 | 职责 |
|---|---|
| `src/Terramap.Core/Parser/WorldFileReader.cs` | 顶层读取、目录校验、HeaderFlags、Tiles、Chests、Signs、NPCs、Footer |
| `src/Terramap.Core/Parser/WorldVersionProfile.cs` | 版本范围、每个版本的有效边界数量、字段级版本阈值、已验证版本标签 |
| `src/Terramap.Core/Parser/SectionSpan.cs` | `SectionSpan`、`SectionDirectory` 与区段种类 |
| `src/Terramap.Core/Parser/SectionReader.cs` | 单个区段的有界 `BinaryReader` 窗口和剩余字节校验 |
| `src/Terramap.Core/Parser/WorldFormatException.cs` | 带绝对字节偏移的格式异常与不支持版本异常 |
| `src/Terramap.Core/Model/WorldDocument.cs` | 只读世界文档、原始文件头、来源信息 |
| `src/Terramap.Core/Model/WorldHeader.cs` | 头部 DTO 与难度/邪恶类型显示文本 |
| `src/Terramap.Core/Model/TileCell.cs` | 紧凑瓦片值、液体和 flags |
| `src/Terramap.Core/Model/TileChunk.cs` | 64×64 瓦片页与 `IChunkSource` |
| `src/Terramap.Core/Model/ChunkedTileStore.cs` | 压缩分块存储、解压 LRU、Deflate chunk codec |
| `src/Terramap.Core/Model/Chest.cs` | Chest 与有槽位的非空 `ChestItem` |
| `src/Terramap.Core/Model/Sign.cs`、`Npc.cs` | Sign、NPC、Mob 模型 |
| `src/Terramap.Cli/Program.cs` | 阶段 1 的 `parse` 子命令与错误退出码 |
| `tests/Terramap.Tests/Program.cs` | 断言 runner、负例测试、校验和扫描 |

## 文件格式依据

- [TEdit 5.2.6 release](https://github.com/TEdit/Terraria-Map-Editor/releases/tag/5.2.6)：发布说明明确其支持 Terraria 1.4.6.2（world file version 329）。
- [World.FileV2.cs @ 543a84f](https://github.com/TEdit/Terraria-Map-Editor/blob/543a84f71f79848b0d6e167afb0e0ed48a117f47/src/TEdit.Terraria/World.FileV2.cs)：`LoadSectionHeader`、`LoadHeaderFlags`、`DeserializeTileData`、`LoadChestData`、`LoadNPCsData`、`LoadFooter` 的版本分支。实现中只采用格式事实，不复用 TEdit 的 World/UI 类型。
- [WorldHeaderInfo.cs @ 543a84f](https://github.com/TEdit/Terraria-Map-Editor/blob/543a84f71f79848b0d6e167afb0e0ed48a117f47/src/TEdit.Terraria/WorldHeaderInfo.cs)：TEdit 的头部信息字段名与显示文本。
- [TEdit fixtures](https://github.com/TEdit/Terraria-Map-Editor/tree/543a84f71f79848b0d6e167afb0e0ed48a117f47/src/TEdit.Tests/WorldFiles)：`v1.3.5.3`、`v1.4.4.4`、`v1.4.5.5`、`v1.4.6.2` 测试世界用于本仓库自动化测试。

### 实际区段布局（版本 329 的样例）

文件开头不是旧式直接 `relogic`：先 `uint32 fileVersion`，随后是 7 字节 magic、`byte fileType`、`uint32 revision`、`uint64 headerFlags`。在偏移 24 读 `int16 sectionCount`，接着是 `int32[sectionCount] boundaries`，最后是 `int16 bitCount` 与 tile-frame importance 位图。

边界语义（对 1.4.6.2 的 11 个指针）：

| 区段 | 字节范围 |
|---|---|
| FileHeader | `[0, p0)` |
| HeaderFlags | `[p0, p1)` |
| Tiles | `[p1, p2)` |
| Chests | `[p2, p3)` |
| Signs | `[p3, p4)` |
| Npcs | `[p4, p5)` |
| TileEntities | `[p5, p6)` |
| PressurePlates | `[p6, p7)` |
| Rooms | `[p7, p8)` |
| Bestiary | `[p8, p9)` |
| CreativePowers | `[p9, p10)` |
| Footer | `[p10, EOF)` |

194 的 fixture 有 10 个声明指针，只有前 9 个是有效边界，最后一个为未使用零；Footer 从 `p8` 开始。这就是不能简单把“最后指针”当 footer 位置、也不能假设固定 11 个区段的原因。

### 版本阈值（本阶段实际用到）

| 范围 | 差异 |
|---|---|
| <209 / 208 / ≥112 | GameMode 由旧布尔字段合成 |
| ≥222 | tile header3 bit6 后读取 Wall 高字节 |
| ≥269 | 第 4 tile header、Shimmer 覆盖液体类型 |
| ≥284 | HeaderFlags 存在 LastPlayed 字段 |
| ≥294 | Chest 每箱独立 `maxItems`，不再有全局限额 |
| ≥315 | NPC 带 HomelessDespawn 字段 |
| ≥268 | NPC 区段开头有 ShimmeredTownNpcs 列表 |
| ≥220 | 存在 CreativePowers 指针；210–219 只到 Bestiary |

## 验证记录

### 自动化测试

运行：

```powershell
dotnet run --project .\tests\Terramap.Tests\Terramap.Tests.csproj -c Release -- --fixtures .\tests\Fixtures
```

结果：`PASS: 209 checks on fixture and corruption cases`（设置 `TERRAMAP_USER_WORLD` 时）。

- 4 个 fixture：版本 194、273、318、329；分别检查头部字段、区段拼接覆盖、箱子/MaxItems/Stack 合法性、signs/NPC 数量。
- **完整世界瓦片校验和**：对全部瓦片按文件列优先顺序计算 FNV-1a；独立 Python reference 解码器在所有检查维度（活跃块数、Wall 数、液体数、TileId 求和、完整哈希）上与 C# 模型一致。
- 4 个 fixture 的 tiles 与外部 Python reference 哈希相同；格式细节中特别确认了 Shimmer 枚举值必须为 8。
- 负例：未知版本（330、193）、控制台压缩 magic、非法 magic、错误 file type、截断指针表、过小的 section count、越界指针、非递增指针、非零的 v194 未使用指针、截断/多字节的 tile 区段、截断的 chest 区段、非法 footer flag 等均抛带正确偏移的 `WorldFormatException`。

### 27 个版本的 fixture sweep

通过 CLI `parse --json` 逐个解析 TEdit 官方测试 worlds，无失败：

`194, 225, 226, 227, 228, 230, 232, 233, 234, 235, 236, 237, 238, 242, 243, 244, 245, 246, 247, 248, 270, 271, 272, 273, 315, 318, 329`

### 用户提供的 1.4.6.2 世界

- Version `329`（Terraria 1.4.6.2），`8400 × 2400 = 20,160,000` tiles。
- `Chests=513`、`Signs=35`、`NPCs=12`、`Mobs=0`、`ShimmeredTownNpcs=0`。
- Classic，Corruption，非 HardMode，非 Favorite。
- 原始文件头 167 字节；section count 11，边界为 `167, 12007, 11903278, 11966561, 11968878, 11969308, 11969312, 11969316, 11969392, 11971785, 11971816`。
- 完整 tile FNV-1a：`15038e36887d570e`；活跃块 `11044425`，Wall `4372456`，液体槽 `905670`，TileId 总和 `622380542`。
- 解析与完整扫描耗时约 1.25 秒（含进程启动、解压 chunk、构造模型；Release，当前机器）。源世界未复制进仓库。

### 与 TEdit WorldHeaderInfo 的字段对照

CLI 输出的同名字段为：`Title`、`Version`、`TilesWide`、`TilesHigh`、`LastSave`、`FileSizeBytes`、`FilePath`、`IsFavorite`、`IsCrimson`、`GameMode`、`IsHardMode`、`Seed`、`IsCorrupt`。并附加 `SizeCategory`、`EvilBiome`、`GameModeText`、`TerrariaVersionText`，显示规则来自 TEdit 的 `WorldHeaderInfo`。

说明：本轮以 TEdit 5.2.6 的打开源码和其官方 fixtures 做字段级/格式级对齐，**没有直接启动 TEdit GUI** 进行截图级对照；TEdit 5.2.6 release 自身未附 CLI，当前环境的 NuGet TLS 也不足以临时构建其 CLI。若需要 GUI 对照，可作为后续验证补充，不改变解析结果。

## 已知边界与阶段 2 前待确认

- `TileEntities`、`PressurePlates`、`Rooms`、`Bestiary`、`CreativePowers` 的边界已解析并保存，但类型化内容还未读取；本阶段不用于验收。
- 尚未把 `U/V` frame 坐标、tile/wall paint、invisible/full-bright、NPC catalog 名称等存入 `TileCell`/模型；这些字段在解码时已正确消费，因此不影响区段对齐。阶段 2/3 需要时再扩展模型与 tile property catalog。
- `TileCell.Shape` 保存原始 header2 bits 4..6（Terraria brick style/slope）；尚未根据每个 TileId 的 `HasSlopes` 属性决定它是否可渲染为斜坡。
- 不接受 console 压缩世界容器，不解析 `.twld`，不写回文件，不执行 `seed` 或导出。
- 两个色表与 `ITileCatalog` 尚未实现（属于阶段 2/3）；本阶段只提供解析与数字/标签模型。
- 阶段 1 曾按同名 `.twld` 是否存在计算 `IsTModLoader`；该字段与 tModLoader 检测已在阶段 13 删除，当前 CLI 不再输出。
- 当前的 `KnownGameVersion` 标签来自 TEdit fixtures 中已确认的 27 个映射；其他仍在 194–329 内部的格式版本会正常按阈值解析但显示 `v{version}`，等待 fixture 或资料补充。
