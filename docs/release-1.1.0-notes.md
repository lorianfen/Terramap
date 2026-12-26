# Terramap 1.1.0 — Windows x64 绿色版

Terramap 是一个只读的《泰拉瑞亚》世界地图浏览器、分析器和 PNG 导出工具。本次发布包含 WPF 桌面界面与命令行程序 `terrascope`。

## 下载

- 发布附件：`Terramap-v1.1.0-win-x64-green.zip`（解压后文件夹：`Terramap_v1.1_绿色版`）
- 要求：Windows 10 / 11 x64，安装 Microsoft .NET 8 Desktop Runtime（x64）
- 使用：解压后运行 `启动Terramap.cmd`
- 作者：lorian

SHA-256（zip）：

```text
fe7f3bbb059ed6b749719b6a7e724ee1f6bbbf516fdf6cd3969869a3eced9bd3
```

## 主要功能

- 世界信息：种子、大小、难度、GUID、出生点、存档计数、Boss / 事件进度、已有 NPC。
- 连续缩放地图、色块高亮、悬停/宝箱识别、后台可取消的图格搜索、两点测距、
  左下角鸟瞰小地图、世界选择器、最近世界与收藏。
- 保存窗口 PNG（含当前搜索框/测距框与色块高亮），以及只含地形的整图无损导出。
- 默认只写 PNG，不附带 JSON；需要审计/复现时，可用 `export --report <json>` 显式生成。
- 可选高缩放 Terraria 贴图（只读取本机已有安装），找不到时回退 TerraMap 动态配色。

## 本版本要点

- 移除已废弃的右键备注与导出 Marker/图例带；导出 PNG 只含地形。
- 图格位置搜索在后台线程运行，可取消并显示扫描状态。
- Windows `win-x64` Release 使用 ReadyToRun；不启用 WPF 不支持的 PublishTrimmed。
- 公开发布隔离全部 Smoke 测试代码，移除测试/基准程序集名称与开发路径；无 PDB。
- 统一关闭 BinaryFormatter；GUI 与 CLI runtimeconfig 均为 `false`。
- 发布前经过自动门禁，检查 PDB、跨平台 deps、残留字符串与 BinaryFormatter 开关。

## 验证

- 核心 / 集成测试：仅 fixtures 597 项；带用户世界 629 项。
- CLI 进程测试：114 项。
- 隔离测试构建的 GUI 离屏 smoke 通过；默认 1px 用户世界导出 SHA-256 保持
  `bb8a94a8e7a54db7144e9147111cf9ffaffb4bf04c5582dc5ddb6e11af215c7b`，不生成 report。

## 许可与来源

本工具为独立非官方项目，与 Re-Logic 无隶属关系；不包含游戏程序或游戏贴图。
第三方数据、参考项目与组件许可见 `THIRD_PARTY_NOTICES.md`、`docs/licenses/` 与
`docs/release-1.0-third-party-zh.txt`。本仓库自有代码未附加单独的开源许可证。
