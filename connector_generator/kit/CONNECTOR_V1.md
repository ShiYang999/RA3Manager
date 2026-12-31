# RA3Manager Connector v1 固定规范

适用 RA3Manager 3.0 预览版。以下规则固定随包提供，不由探针推断。完整接口见 contracts/v1/README.md，字段约束见同目录四份 Schema。

**本摘要只覆盖 v1。** 若报告检测到 gameDir 之外的变化，或插件清单声明了 `locations`，必须改用 [Connector v2 摘要](CONNECTOR_V2.md) 与 v2 Schema；v2 增加外部 target/reference 位置、`claims.location`、上下文与 runtime 的 `locations`，以及 Status files 的 `location`。

- 交付 Plugins/<插件目录>/plugin.json 和实际需要的资源。清单必须有 schemaVersion（数字 1）、id、name、三段数字 version、lifecycle。JSON 文件用 UTF-8，不带 BOM，禁止重复键和未定义字段。安装、扫描和绘制按钮时不执行脚本。
- lifecycle.static 是布尔值，runtime 为 none、early、late 之一。允许 A、B1、B2、A+B1、A+B2。每个插件最多一个 B 阶段，纯 A 不登记 onExit。
- A 在应用时执行。直接复制的 claims 每项含 source 和 target，可无脚本。生成模式的 claims 每项仅含 target，执行 enable static。只写 stagingDir，成功返回 files，逐项列出 source、target、sha256。两种模式不能混用。
- source 相对包目录，生成结果的 source 相对 stagingDir。target 相对游戏根目录。统一使用 /，禁止绝对路径、越界、链接、保留目标 RA3.exe 和 RA3Runtime。目标独占，声明额外资源到 resources，按需声明 dependencies 和 conflicts。
- Windows 脚本入口可用 connector.command = ["connector.cmd"]，仅允许插件根目录下一个简单的 .cmd 文件名。工作目录为插件根目录。默认超时 30000 毫秒。命令行只有动词与阶段或执行项 ID。
- 环境变量 RA3_CONTEXT 给出只读 JSON 路径。每次请求有 schemaVersion、callId、profileId、pluginId、pluginVersion、pluginDir、gameDir、settings 和 operation。enable 另有 stage，action 另有 actionId。上下文字段以 context.schema.json 为准。
- enable early 在游戏创建前运行，没有 gamePid，失败阻断启动。enable late 在创建成功后运行，有 gamePid，失败只记录日志。两个阶段都有 sessionId 和 launch。需要主菜单的任务须自行确认就绪。
- action 后接一个操作 ID，只执行该操作。按钮由 ui.buttons 声明 label、action 和可选 requiresGame。独立隐藏操作写 actions。按钮失败不改变启用状态。status 和 disable 仅在声明后调用。
- 可选 onExit 按实际执行顺序的逆序清理本局资源。reason 为 game_exited 时提供已结束的 PID，为 startup_aborted 时无 PID。不得删除 Manager 管理的文件。
- 每次调用只向环境变量 RA3_RESULT 指定的独立文件写一个 UTF-8 JSON 对象。成功用 {"success":true,"code":0,"message":"ok"}，业务失败用 {"success":false,"code":1001,"message":"not ready"}。业务错误码至少 1000。仅成功的 enable static 还必须附带 files。
- 正常写出成功或业务失败结果后，脚本均以 0 退出。进程异常、非零退出、超时、缺失或无效结果会被 Runner 认定为失败。stdout 和 stderr 只作日志。不要把启动辅助程序与确认功能就绪混为一谈。
