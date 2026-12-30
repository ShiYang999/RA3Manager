EA has not endorsed and does not support this product.

# RA3Manager · 红警 3 综合插件管理器

面向《命令与征服：红色警戒 3》1.12 的 Windows 桌面工具。一次选择游戏目录，按单机、联机、自定义三套配置切换插件。应用配置后仍用 RAT 或原有启动器进入游戏。

**版本 2.2.0 · 源码发布**。本仓库提供管理器和单机辅助源码。游戏主程序、预编译 DLL、高刷差异文件和第三方插件需另行准备。仅编译管理器即可查看和修改界面，实际应用配置需要相应资源。副官原生组件由第三方提供，自动存档工具不在本版内。

## v2.2.0 · AI 副官

- 新增 [YURI-PR1ME 的 RA3 副官](https://github.com/YURI-PR1ME/ra3-semiautomatic-plugin)及控制台，可托管部队和生产建筑。
- 单机默认开启，联机与自定义默认关闭。旧配置缺失副官字段时沿用上述规则。已有的手动开关保留。
- 单机视距 1.50 倍，联机高刷默认不限制。CoronaMT 五项额外优化单机开启、联机关闭。
- 完整解压后选择版本并应用配置。启动游戏进入主菜单，再打开副官控制台。单机和自定义使用 2.7.1，联机使用 2.9.0-online-merge2 测试版。联机副官仅供全员同意、使用同版的私人测试房。
- 升级请备份并迁移旧 Backup 和 Config。已有配置会覆盖出厂值，想采用新版预设可按页点击“恢复本页默认”后应用。

副官两套资源各含 CnCFpsUnlocker.dll 和 adjutant_launcher.exe，分别放入 Plugins/Adjutant/Single 和 Plugins/Adjutant/Online。编译管理器无需这些文件。

## 三套配置

| 功能 | 单机默认 | 联机默认 | 自定义 |
|---|---|---|---|
| 魔改 60 帧 | 开，区分学习版和 Steam 版 | 关 | 可选 |
| 小琪原生高刷 | 关 | 开，默认不限制 | 可选，与魔改互斥 |
| CoronaMT | 开 | 开 | 可选 |
| 可能影响同步的五项优化 | 开 | 关 | 可逐项调整 |
| 视距、开局拉远、自动修理 | 开，默认 1.50 倍 | 关 | 可选 |

选择页签仅保存偏好。退出游戏后点击“应用配置”才会写入游戏 Data 目录。首次接管会保存原有文件。遇到同名插件时先核对冲突清单，尤其是其他工具可能共用的 winmm.dll 和 d3d9.dll。请保留自己的 Backup 目录。

## 构建与修改

1. 在 Windows 安装 .NET Framework 4.8，确认系统提供 Framework 目录下的 C# 编译器。
2. 打开仓库目录，在 PowerShell 中执行 `.\code\build.cmd`。输出为 `code\RA3Manager.exe`。
3. 将 EXE 复制到独立且可写的测试目录，按下表准备同级 Plugins 文件夹。不要在真实游戏目录内做开发测试。
4. 首次打开后手动选择游戏根目录或 Data，再选择游戏发行版。发行版选项只影响魔改 60 帧，两种版本共用同一份基础原版。Steam 和多人联机兼容性需实机验证。

| 文件 | 修改入口 |
|---|---|
| [Manager.cs](code/Manager.cs) | 主界面、模式切换、高级配置 |
| [Engine.cs](code/Engine.cs) | Profile 默认值、互斥校验、资源部署、冲突和回滚 |
| [Controls.cs](code/Controls.cs) | 控件与配色 |
| [Tests.cs](code/Tests.cs) | 文件操作测试，需要匹配的本地插件资源 |
| [local13](local13/) | 去除独立帧率功能的单机辅助与加载器 |

首次修改可以试着在 Engine.cs 的 Profile 构造函数中加入 `if (m == 1) fps = 120;`，重新编译后进入联机页点击“恢复本页默认”，检查帧率是否设为 120 FPS。已有配置会覆盖构造函数的初始值。

## 本地资源清单

下列路径相对于管理器 EXE。完整功能依赖与源码匹配的资源。已安装 2.2.0 的开发者可以在本地复制自己的 Plugins 目录用于测试。

| 路径 | 所需文件 |
|---|---|
| Plugins/GameOriginal | ra3_1.12.game原版 |
| Plugins/Game60FPS/Standard | ra3_1.12.game学习版60帧 |
| Plugins/Game60FPS/Steam | ra3_1.12.gameSteam版60帧 |
| Plugins/CoronaMT | CoronaMT.dll、winmm.dll、CoronaMT.ini |
| Plugins/Disengage | RA3 Disengage 1.6.1 的 EXE、1.6.1.delta、RA3Frame112.dll、RA3Frame112.patcher-owner |
| Plugins/SinglePlayerTools | CnCFpsUnlocker.dll、d3d9.dll、RA3Local.ini |

游戏文件和部分补丁资源有哈希校验。仅改名无法适配不同版本。1.6.1.delta 是本版配套资源，仅有原作者的 EXE 无法完成本版的内置高刷流程。

单独构建单机辅助时，先用 32 位 MinGW GCC 执行 `local13\loader\build.bat`，将生成的 d3d9.dll 复制到 local13 目录，再运行 `local13\build.cmd`。详见 [单机辅助说明](local13/README.txt)。

## 来源与贡献

- 管理器及随附单机辅助源码采用 [GNU GPL v3](LICENSE)。2026-12-28 的修改包括三套配置、资源备份与切换，以及将单机辅助和帧率功能分离。
- 界面控件、图标和单机辅助基于 TheeHorse 与 Corona contributors 的 [SAGE Unlocked / Corona](https://github.com/brainiackaler/SAGE-Unlocked-Corona/tree/b860f1a98c569a777592360c5d1189f6166445bb/corona)。保留上游署名及许可。
- 适配的外部项目包括 rinnmiho 的 [CoronaMT](https://github.com/rinnmiho/ra3-mt-mod) 和 Win! / Hardbass 的 RA3 Disengage 1.6.1。外部资源由各自权利人提供，未随仓库分发。

欢迎提交 Issue 或 Pull Request。请先阅读[贡献说明](CONTRIBUTING.md)。
