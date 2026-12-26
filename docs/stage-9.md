# 阶段 9：悬停识别完善、悬停固定与界面美术统一

状态：**已实现，等待验收**。本轮使用已确认的三项边界：类型级名称覆盖；阶段 9
恢复“识别对象”名称区并更新阶段 8 旧断言；不新增字号设置、深色主题或 150% 字号夹具。
阶段 7A/7B/8 的色彩、贴图、地图色块与导出行为不回退。

> 阶段 10/11 已更新公共页眉动作、导出反馈、高亮、Marker 叠加与排序；本文提到的
> 14 个 Button、右侧导出入口和旧高亮规则是阶段 9 当时状态。当前记录见
> [stage-11.md](stage-11.md)。

## 名称覆盖

| 对象 | 阶段 9 结果 | 来源与备注 |
|---|---:|---|
| TileId 类型级 | **754 / 754** | 保留已验收 208 名；424 个补 TEdit 1.4.6.2 zh-Hans；122 个 TEdit 缺失项由 Terramap 逐项整理 |
| 墙 | **367 / 367** | 保留 68 个旧名；232 个 TEdit；44 个按同英文物品名的中文名补；23 个自然/未使用变体人工整理 |
| 物品 ItemId | **6,170 / 6,170** | 6,165 个来自 1.4.6.2 `ItemName` 的完整映射；5 个游戏数据无本地化名的占位 id 使用已审阅中文占位名 |
| 液体 | 4 / 4 | Water / Lava / Honey / Shimmer，原有类型与百分比格式不变 |
| 有限 U/V 样式 | **653 个帧键** | 仅 TileId 10/11（门）、34（吊灯）、105（雕像）；不是全部家具样式 |

数据来源为 TEdit `543a84f71f79848b0d6e167afb0e0ed48a117f47` 的 `tiles.json`、
`walls.json`、`items.json` 与 zh-Hans 名称，以及本仓已验收的名称；中文名称并不全部
声称为官方游戏本地化。来源组合在 JSON 的 `source` / `note` 与
`tools/generate_stage9_name_tables.py` 中可审计。未知项：

- TileId → `图格 #id`
- wall → `墙 #id`
- ItemId → `物品 #id`
- 已知类型但 U/V 不在有限表中 → 类型级名称，不猜具体样式

### 有限 U/V

- 门：TileId 10（关闭）/11（打开）的 207 + 138 个 U/V 帧键；从 TEdit 帧名对应的
  游戏物品名得到中文，例如“木门（关闭）/木门（打开）”。
- 吊灯：TileId 34 的 142 个帧键，保留 On/Off → “（亮）/（灭）”，例如“金吊灯（亮）”。
- 雕像：TileId 105 的 166 个帧键，左右朝向共享同一名称，例如“盔甲雕像”。
- U/V 表来自 TEdit 的帧表；6 个没有同名物品的风格名由 Terramap 审阅。
- **没有**把同 TileId 的其他家具排列、门材质以外的全部变体或美术作品名宣称为已覆盖。
- **没有**新增 TileEntity 解析、渲染或持有物识别；物品展示框、武器架、帽架、食物盘、
  逻辑传感器、传送晶塔等仍不在本轮覆盖范围内。

## 悬停识别对象

`悬停识别` 卡在标题下恢复“识别对象”名称区，并保留“墙 / 液体 / 环境”三个辅助字段。
静态标题与字段标签保持原来的卡片层级；旧标签已统一替换为“环境”。

- 首要身份顺序：**箱子热区 → active 前景图格 → 仅墙 → 仅液体 → 无识别对象**。
  墙和液体仍是次级字段，不抢主识别对象。
- 图格先读 `TileId`，再只对有限 U/V 表内的门、吊灯、雕像读当前格的 FrameU/V；
  无匹配时回退类型级名称。
- 只悬停在空白（无箱子、active 图格、墙、液体）时，名称区显示“无识别对象”，
  环境结果仍可显示。
- 从脚本抓取的 4 个箱子格依次悬停，`HoverObjectSummary` 与内容托盘完全一致；用户世界
  6 条测试箱记录是 4 个 2×2 抽屉/箱格，8 条内容物显示为中文（食人鱼枪、烈焰箭…）。
- 环境字段仍是 169×124 的 active TileId 证据分类，语义/阈值/格式不变；本轮仅把
  原标签改为“环境”。全仓旧词零残留，包括历史文档。
- 阶段 8 的“悬停字段恰为四项”旧验收已明确更新：现在是“识别对象 + 墙 / 液体 / 环境”，
  `HoverFieldLabels` 为 `["墙","液体","环境"]`。旧图格坐标/格内分数、marker 字段和
  群系证据串仍不显示。

## 整箱热区与点击固定

`ChestHitIndex` 以 `Chests` 节记录的 `(X,Y)` 为左上锚点，在内存中建立 tile 热区：

| 锚点 TileId | 矩形 |
|---|---:|
| 21 / 441 / 467 / 468 箱子 | 2×2 |
| 88 梳妆台 | 3×2 |

- 只对 bounding rectangle 中所有格都 active 且 TileId 与锚点相同的记录扩成整体热区；
  越界、未知 footprint、占用不完整都会跳过，不把坏记录扩成假热区。
- 命中矩形任意一格 → 整个箱子名称与全部内容物；固定也固定整条记录而不是格子。
  多个矩形的重叠格取 `Chests` 节中较后的记录，不合并内容物；合成重叠测试验证了这一规则。
- 用户世界 513 条记录全部有效（506 个 2×2 + 7 个 3×2，覆盖 2,066 个格）；
  fixture 174 条全部有效（170 个 2×2 + 4 个 3×2，704 格）；两个世界均无跳过记录。
- 箱子物品名改为读取 `data/item-names-zh.json`，未知 ItemId 回退 `物品 #id`。
  沿用阶段 8 的图标/数量/空箱/贴图不可用提示布局，不重复建托盘。
- 罐子不显示虚构内容物；猪猪存钱罐/保险箱/个人物品不在 `.wld` 中，不冒充可读。

### 点击、拖动与固定状态

- 左键按下后移动达到 **4 DIP**（欧氏距离）才进入拖动；低于阈值的释放才产生单击。
  按下/释放路径由 `ClickGestureTracker` 实现并有 Core 单元测试；拖动时不触发固定。
- 固定写入类型化对象（Tile/Wall/Liquid/Chest + 坐标/记录号），显示时重新从当前
  `WorldDocument` 解析，不复制为不可更新的文字。
- 固定后优先显示固定对象，普通悬停不挤占同一显示区；鼠标离开视口、缩放/平移、
  切换页面、地图色块重置、导出都不清固定。
- 点击另一个对象 → 更换固定；再次点击同一对象 → 取消固定但保留当前悬停显示；
  `Esc`、同一卡片的“取消固定”按钮、点击空白处 → 取消。重新打开/读取同一世界也清空。
- 固定时显示“已固定”徽章与“取消固定”按钮；按钮属于共享按钮样式，并计入可点击控件
  审计。

## Windows 10 Fluent 按钮框

所有应用内可点击按钮统一到自定义 WPF 模板，不退回 WPF 默认按钮观感，也不引入深色主题。

- 14 个 `Button`：Primary、Secondary、Ghost 三类，统一继承 `ButtonBaseStyle` 的
  BorderThickness=1、4 DIP 圆角、Padding=12,6、MinWidth≥34、MinHeight=34、字体继承、
  共享模板与焦点视觉样式；三类只覆盖强调/中性色和状态色。
- 3 个导航 `RadioButton` 有 1 DIP 边框、4 DIP 圆角、MinHeight 42、选中强调竖条+
  强调软底+强调边框；`IsChecked` 与悬停/按下的组合状态也覆盖。
- 地图色块 `ListBoxItem` 移到共享 `ChoiceListBoxItemStyle`：1 DIP 边框、4 DIP 圆角、
  MinHeight 32；默认、悬停、选中、禁用、键盘焦点均有区分。ListBoxItem 用“选中”而非
  暂态按下作为持久状态。
- 默认/悬停/按下/禁用使用专用背景、边框、文字色；禁用不再只靠整个控件 opacity。
  键盘焦点通过 `ControlFocusVisualStyle` 提供 2 DIP 强调环（Tab 可见、鼠标点击不常驻）。
- 全部状态词都使用 `DynamicResource`；`ThemeManager` 同步派生 AccentSoftHover、
  AccentSoftPressed、AccentBorderStrong、FocusRing，继续跟随系统强调色。
- 字号固定 100%，没有新字号设置、深色主题或 150% 字号测试夹具；不把 150% DPI 当字号测试。
- `App.xaml` 中阶段 8 遗留的未使用 `SegmentRadioStyle` 已删除。

## 验证

- `Terramap.Tests`：仅 fixtures **531** checks；设置 `TERRAMAP_USER_WORLD` 后 **559**
  checks，全部 PASS。新增覆盖：754/367/6170 名称、有限 U/V、点击阈值、箱子 2×2/3×2
  矩形、逐格同记录、重叠后者胜、不完整占用拒绝。
- `Terramap.CliTests`：**92** 项，全部 PASS。
- GUI `--smoke`（`TERRAMAP_DISABLE_TEXTURES=1`，用户世界）：
  `smokePassed=true`、`stage8.checksPassed=true`、`stage9.checksPassed=true`、
  `stage8.mapSidebarClippedText=[]`。
  - `hover`：`宝箱`，墙“诅咒蓝瓷砖墙”，环境“地牢（近似）”，托盘 8 条中文物品。
  - `stage9Hover.everyChestCellResolvesToWholeChest=true`、
    `chestItemNamesUseChineseCatalog=true`。
  - 固定相关布尔全 true：点击固定、切页保留、平移缩放保留、色块重置保留、移出悬停
    保留、再点同目标取消、`Esc` 路径取消、点空白取消、取消固定按钮生效、点击另一对象
    更新为“雨云块”。
  - 重新读取同一世界后 `pinClearedAfterReload=true`；导出前后
    `exportPreservedPin=true`。
  - `clickableControlAudit`：14 Button、3 RadioButton、9 个实化 ListBoxItem；
    26/26 均有 BorderThickness≥1、MinWidth/MinHeight≥32、非空 FocusVisualStyle；
    `clickableControlStyleChecksPassed=true`。
- GUI `--export-check`：runner 退出 0，导出仍为
  `terramap-1.4.5-dynamic`，默认 1 px/格用户世界 PNG 的 SHA-256 为
  `d2ce7f89acbe3914dd495b547788927a1ee9218e3a8bf1080b148943ccb3ddd7`，与阶段 7A/8 留档一致。
- 真实本机 Terraria 贴图 smoke（只保留 JSON，不留游戏贴图截图）：`texture.available=true`、
  `failureCount=0`、`decodedCount=18`、`initialViewportTextureRendering=true`、
  `hover.chestTextureNoticeVisible=false`，`smokePassed=true` 且 `stage9.checksPassed=true`。
- 截图：`artifacts/gui/ui-map.png`（新按钮框）、`ui-hover.png`（箱子、识别对象、
  中文化托盘）、`ui-hover-pinned.png`（已固定徽章与取消固定按钮）、三页与 overview 已刷新。
- 证据索引见 `artifacts/stage9/README.md`。离屏 smoke 的真实指针限制与之前相同：
  click/pin 通过同一 UI 处理方法驱动；4 DIP 手势判定由 Core 单测覆盖。另通过正常窗口的
  CUA 窗口消息悬停读取了“识别对象”与空态文本，不声称验证了系统级鼠标 DPI 行为。

## 明确未做

- 没有 TileEntity 解析；没有具体家具样式全覆盖、家具内物品、WorldGen、`.twld`、
  写回世界或跨平台 GUI。
- 没有新增字号设置、深色主题或 150% 字号夹具；没有将 DPI 缩放替代字号测试。
- 没有加入未经验证的外部翻译表；五个没有游戏本地化名的 ItemId 的占位名是人工整理，
  不冠以官方名称。
