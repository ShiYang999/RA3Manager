# 插件与 Connector 接口 v1

本规范对应架构设计 v0.3 的第一步，供插件作者、Manager、Executor 和 ConnectorRunner 共同使用。3.0 预览版已接入本协议，2.2.0 不读取这些文件。示例只含协议数据，省略了脚本、游戏文件和插件本体，不能直接安装。可运行的 B 阶段示例见 [samples](../../samples)。

需要把它部署到 `gameDir` 之外的目录时，使用 [v2](../v2/README.md)：它增加外部位置声明、`claims.location`、上下文/运行清单的 `locations` 和 Status 文件的 `location`。v1 插件继续有效。

| 数据 | 写入方 → 读取方 | 格式 | 示例 |
|---|---|---|---|
| `plugin.json` | 插件作者 → Manager、Runner | [插件清单](plugin.schema.json) | [副官](examples/adjutant/plugin.json) |
| `RA3Runtime/runtime.json` | Manager → Executor | [运行清单](runtime.schema.json) | [两个运行任务](examples/runtime.json) |
| 单次调用的上下文 | 调度方 → Runner → Connector | [上下文](context.schema.json) | [启动前](examples/early.context.json)、[启动后](examples/late.context.json) |
| 单次调用的 Status | Connector → Runner → 调度方 | [结果](status.schema.json) | [静态文件](examples/static.status.json)、[操作失败](examples/action.status.json) |

**先看一个完整流程。** 用户启用[会话报告](examples/report/plugin.json)，Manager 根据依赖补齐[启动前检查](examples/preflight/plugin.json)和[副官](examples/adjutant/plugin.json)。点击“应用配置”时，副官和会话报告各执行一次 A。每次通过 Executor 启动时，先检查，再创建游戏进程，最后把 PID 交给会话报告。点击副官的“监视器”只产生一次 [`action monitor`](examples/action.context.json)。游戏退出后，本例只有会话报告收到 [`onExit`](examples/exit.context.json)。

## 1. 数据与版本

- 四份 Schema 都采用 JSON Schema Draft 2020-12，可离线独立校验。文件使用 UTF-8，写出时不带 BOM。读取时拒绝重复键、未知字段、无效编码和未知版本。字段名区分大小写。可选字段没有值时省略。
- 清单和上下文的 `schemaVersion` 固定为数字 `1`。Status 沿用本次请求的协议版本。包版本 `version` 使用三段非负整数，逐段按数值比较。它与原插件本体、管理器版本各自独立。
- 插件 ID、设置键和操作 ID 以小写英文字母开头，最长 64 个字符。分隔符 `-`、`.` 只能出现在两组小写字母或数字之间。禁止换行和控制字符。ID 稳定，显示名可以修改。档位、部署、会话、调用分别用 `profileId`、`deploymentId`、`sessionId`、`callId` 标识。每次应用、启动和调用分配各自的新 ID，重试也换调用 ID。
- Schema 检查单个 JSON 的结构。文件是否存在、路径最终指向、版本和设置是否匹配、依赖顺序、跨文件一致性由下文指定的组件检查。

## 2. 插件包与扫描

插件解压到 `Plugins/<目录>/`，根目录放 `plugin.json`。扫描只解析清单并检查入口和声明的源文件。发现缺失、无效或重复 ID 时，标记相关插件并继续展示其他插件。扫描和生成按钮期间不调用脚本，包括 `status`。

| 类型 | `lifecycle.static` | `lifecycle.runtime` | 调用时机 |
|---|---|---|---|
| A | true | none | 应用配置 |
| B1 | false | early | 每次创建游戏进程前 |
| B2 | false | late | 每次成功创建游戏进程后 |
| A+B1 | true | early | 应用配置及每次启动前 |
| A+B2 | true | late | 应用配置及每次启动后 |

`lifecycle.onExit`、`disable`、`status` 均默认为 false。只有 B 类任务能登记退出清理。每个插件至多选择一个 B 阶段。

### 文件归属

`claims` 只在包含 A 时提供，列出本插件独占的所有目标。一个插件选用以下一种格式。

- **直接复制**。每项都有 `source` 和 `target`。Manager 自行暂存和计算哈希，跳过 `enable static`。仅做复制的插件可以省略 Connector。
- **脚本生成**。每项只有 `target`。Connector 在独立暂存目录生成文件，通过 Status 的 `files` 返回操作清单。Manager 负责核对、提交和还原。两种形式不能混用。

最小复制包只需下面的清单和 `payload/Example.ini`。

```json
{
  "schemaVersion": 1,
  "id": "example",
  "name": "示例配置",
  "version": "1.0.0",
  "lifecycle": {"static": true, "runtime": "none"},
  "claims": [{"source": "payload/Example.ini", "target": "Data/Example.ini"}]
}
```

`resources` 列出脚本另外需要的文件。入口、复制源、资源都相对插件根目录，生成结果的 `source` 相对本次暂存目录，`target` 相对游戏根目录。每项指向一个文件，用 `/` 分隔。禁止绝对路径、空段、`.`、`..`、设备名、数据流、尾随点或空格。Manager 对每段检查重解析点，规范化后确认路径仍在对应根目录内，按 Windows 不区分大小写的规则比较。写入前再次核对。为启动器保留 `RA3.exe` 和 `RA3Runtime/`，插件不能声明这些位置。

**迁移注意**。2.2.0 的 [Engine.Plan](../../code/Engine.cs) 会为副官和单机辅助共同生成 `CnCFpsUnlocker.dll`、`RA3Local.ini`、`d3d9.dll`。副官示例将三项交给同一插件。迁移时应由一个组件按组合设置选资源和生成配置，保留单独使用辅助功能的场景。不得让两个独立插件覆盖同一路径。旧九文件备份仍按原顺序解释。

### 设置与按钮

- `settings` 以设置键索引控件。每项有 `label`、`type`、`default`。支持布尔值、整数、枚举。整数要求 `min ≤ 值 ≤ max` 且从 min 起按 step 递增，step 默认 1。枚举值必须属于 `options`。Manager 检查默认值和用户输入，补齐缺失设置，拒绝未知键。上下文及运行清单只带最终键值。单机或联机资源由明确设置决定，不能从档位名称推断。
- `ui.buttons[]` 直接声明可点击的 `label`、`action` 和可选的 `requiresGame`（默认 false）。`actions[]` 可另列无需按钮的操作 ID。两处 ID 合起来是公开操作集合，同一 ID 只声明一次。脚本内部函数不产生按钮。Runner 拒绝调用未声明的操作。
- 要求游戏运行的按钮仅在 Manager 确认目标游戏进程后才可用。调用时带上对应 PID，是否已进入主菜单由 Connector 判断。使用已应用版本的入口、资源和设置。点击失败只显示本次原因，允许重试，不改变部署状态。

## 3. 应用配置与运行清单

1. `dependencies[]` 的 `id` 指定被依赖插件，可用 `minVersion` 限定最低包版本。`forStage` 是本插件发起依赖的阶段，`requiresStage` 是对方必须完成的阶段。例如 [preflight](examples/preflight/plugin.json) 的 early 依赖副官的 static。双方都必须实现相应阶段，禁止等待更晚的阶段。
2. Manager 递归补齐依赖，拒绝缺失、版本不符、自依赖、循环依赖、`conflicts[]` 中任一方声明的冲突及重复目标。禁用被依赖的插件时列出连带停用项供确认。冲突检查早于任何部署脚本。
3. 按 static → early → late 分阶段。各阶段拓扑排序，每次从当前可执行的任务里取 ID 按 ASCII 字典序最小的一项。串行执行，界面顺序不参与排序。A 阶段失败不发布新配置。静态文件、运行资源、启动器、清单和已应用记录在同一次应用中提交，失败按本次快照回滚。
4. 存在 B 任务时，Manager 备份原启动器，部署 `RA3.exe`（Executor）、`RA3Runtime/ConnectorRunner.exe`、`runtime.json` 和 `RA3Runtime/Plugins/<id>/`。每个运行包保留对应的 `plugin.json`、入口、复制源和声明资源的相对布局。纯 A 的手动操作或停用、查询所需文件由 Manager 在自己的已应用快照中保留，单独使用时无需替换启动器。移除最后一个 B 任务时还原原启动器。

`runtime.json` 固定本次部署和档位。两个数组 `early`、`late` 按最终调用顺序排列，每项保存插件 ID、包版本、完整设置和 `requires`。后者只列出本任务直接依赖的 **B 阶段结果**，不重复写入已提交的 A 依赖。无依赖用空数组。无 B 任务时不发布此文件。

Executor 从本机部署目录加载清单。两队列的 ID 全局唯一，依赖必须在本项之前出现。队列结构损坏或依赖顺序非法时停止启动并记录原因。调用前逐项核对已部署插件的 ID、版本、阶段、设置和入口。单项错误按所属阶段失败处理。不能回退到 Manager 的可编辑插件库。编辑档位或插件库要重新应用才生效。

## 4. 一次调用

调度方创建独立调用目录，写入符合 [context.schema.json](context.schema.json) 的请求，再以独立参数传递两个不同的绝对路径。输出文件必须尚不存在。

```text
ConnectorRunner.exe --request "<调用目录>\request.json" --result "<调用目录>\result.json"
```

Runner 校验请求和指定插件根目录的清单，核对插件 ID、包版本、操作能力和设置。对操作 ID 和命令文件名做整串匹配，拒绝控制字符。为本次脚本准备独立的 `context.json` 和尚不存在的 `status.json`。上下文和请求结构一致，插件不能指定调度方的结果文件。只给子进程设置两个环境变量。

| 环境变量 | 指向 |
|---|---|
| `RA3_CONTEXT` | 本次只读上下文的绝对路径 |
| `RA3_RESULT` | 本次脚本写入 Status 的绝对路径 |

Windows v1 的 `connector.command` 只包含插件根目录下的一个简单文件名，如 `["connector.cmd"]`。工作目录为 `pluginDir`。Runner 使用系统命令解释器，禁用 AutoRun 和延迟变量展开，只传下表中的固定动词和受限 ID。路径、设置、启动参数和显示文本均经 JSON 传递，不拼接到脚本命令中。`timeoutMs` 为单次调用上限，默认 30000 毫秒，可设 100 至 300000 毫秒。

上下文始终包含 `callId`、`profileId`、`pluginId`、`pluginVersion`、`pluginDir`、`gameDir`、`settings`、`operation` 和 `schemaVersion`。目录使用完整 Windows 本地路径。命令第一个词为 `operation`。

| 脚本参数 | 附加上下文 | 成功条件 |
|---|---|---|
| `enable static` | `stage=static`、`stagingDir`，无 PID | [暂存文件](examples/static.context.json)及操作清单已生成 |
| `enable early` | `stage=early`、`sessionId`、`launch`，无 PID | 创建游戏进程前所需准备完成 |
| `enable late` | `stage=late`、`sessionId`、`launch`、`gamePid` | 完成约定的会话启动任务 |
| `action <id>` | `actionId`，可带已确认的会话 ID 和 PID | 仅完成指定操作 |
| `onExit` | `sessionId`、`reason`，游戏进程退出后带已结束的 PID | 本次会话清理完成 |
| `disable` | 使用停用前的已应用快照 | 插件特有的停用准备完成，受管文件由 Manager 恢复 |
| `status` | 可带已确认的会话 ID 和 PID | 完成用户发起的查询，状态描述放入 `message` |

`launch.gameFile` 是最终选择的游戏程序绝对路径，`arguments` 为不含程序名的参数文本，`mod`、`replay` 仅在选中时提供。B1 不能等待游戏窗口。B2 如果需要主菜单，应在超时内自行检查就绪条件。可选的 `status` 不参与启动成功判定。

## 5. Status 与失败处理

脚本完成请求后只写一个 UTF-8 JSON 对象到 `RA3_RESULT`，写完关闭文件，再以 0 退出。正常报告的业务失败也使用退出码 0。标准输出和标准错误仅用于日志。一次调用结束后，插件本体可以继续运行。

```json
{"success": true, "code": 0, "message": "监视器已打开。"}
```

- 成功用 `success=true` 和 `code=0`。失败用 `success=false` 和正整数错误码。插件错误码从 1000 起，1 至 999 留给 Runner。`message` 为本次操作的可显示说明。
- 仅成功的 `enable static` 必须附带非空 `files`，其他调用不得带此字段。每项包含暂存文件 `source`、独占目标 `target` 和小写十六进制 `sha256`。[示例](examples/static.status.json)的文件内容为 UTF-8 的 `enabled=1` 加 CRLF。Manager 核对实际路径、内容、哈希和目标集合，缺漏、重复、越界或多报均拒绝提交。Connector 不直接写游戏目标。
- Runner 按顺序处理请求无效或能力不匹配（1）、无法启动脚本（2）、超时（3）、异常或非零退出（4）、未生成结果（5）、格式或结果与调用不符（6）。超时后不再接受迟到的结果。Runner 将已验证的 Status 或自己生成的错误原子写入调度方指定的 `result.json`。不复用旧结果。
- Runner 退出码 0 表示有效成功，1 表示已写入失败结果，2 表示无法交付结果。调度方同时核对退出码与结果。文件缺失、格式错误、异常退出或状态矛盾均按失败处理。
- 日志按调用 ID 隔离，记录时间、会话或应用标识、插件 ID 和版本、阶段或操作 ID、耗时、错误码和原因。一次操作不覆盖启动记录。脚本以当前用户权限执行，暂存目录不提供安全隔离。

| 失败时点 | 调度方行为 |
|---|---|
| A 或 `disable` | 停止应用，已开始提交时回滚 |
| B1 | 停止队列，不创建游戏进程，保留已提交的 A |
| 创建游戏进程 | 不运行 B2，记录启动错误 |
| B2 | 仅记录日志，跳过依赖失败或被跳过任务的后续项，继续独立任务，游戏保持运行 |
| `action` / `status` | 展示操作失败或状态未知，保留已有配置 |
| `onExit` | 记录错误，继续其他清理 |

Executor 最终确认启动参数后才执行 B1。游戏进程创建成功后立即安排 B2，所有窗口模式遵循相同规则。实际开始执行且声明了 `onExit` 的 B 插件按会话和 ID 登记一次，部分失败也纳入清理，跳过的任务不登记。游戏退出后按实际执行的逆序串行清理，`reason=game_exited`。B1 或创建进程失败时清理已登记者，`reason=startup_aborted`，不带 PID。清理应允许资源已释放，不更改档位。纯 A 按钮启动的辅助工具自行管理退出。

## 6. 离线核对

在仓库根目录用 PowerShell 7.4 或更高版本执行下列命令。测试只读取示例，不调用插件或启动游戏。

```powershell
pwsh -NoProfile -File ./contracts/v1/Test-Contracts.ps1
```

检查自己的清单时可以单独运行下列命令。通过只说明结构符合 v1，还需由 Manager 检查文件、依赖和冲突。

```powershell
Test-Json -LiteralPath ./Plugins/example/plugin.json -SchemaFile ./contracts/v1/plugin.schema.json
```
