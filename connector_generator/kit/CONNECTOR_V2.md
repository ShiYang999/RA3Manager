# RA3Manager Connector v2 · 外部位置

适用 RA3Manager 3.0 预览版。v1 仍然有效；需要操作 `gameDir` 之外的目录时使用 v2。完整接口见 `contracts/v2/README.md` 和同目录四份 Schema。

- 清单 `schemaVersion` 为数字 `2`。插件在 `locations` 中声明外部位置：`id`（不能是 `game`）、`label`、`role`（`target` 或 `reference`）、`kind`（`directory` 或 `file`），目录可带 `markers`。`target` 只能是目录。
- `target` 表示插件部署文件，`claims` 可在该项写 `location` 指向它；`reference` 表示只读取/调用的依赖，不进入声明式部署。路径由用户在本机 Manager 中选择，插件清单不能写绝对路径。
- `claims` 的 `location` 省略时为 `game`。外部 target 的 `target` 仍相对该位置根目录；Manager 只备份和还原 claims 中的具体文件，不接管整个目录。
- v2 上下文必须有 `locations`，为本次插件声明的所有外部位置解析后的绝对路径；`gameDir`、`pluginDir` 等仍是 v1 字段。B1/B2 会话也会收到它。
- 运行清单 `schemaVersion` 为 `2` 时必须有 `locations`；Executor 从该文件读取，并在 Manager 关闭后继续使用。修改绑定后需要重新应用配置。
- v2 的 `enable static` 成功结果必须在 `files[]` 每项写 `location`，同时给出 `source`、`target`、`sha256`；`game` 也要显式写。
- Manager 使用位置绑定校验目录是否存在、`markers` 是否齐备。绑定按游戏安装环境保存，不随档位导出。同 ID 多插件共享绑定；`kind` 不一致会被拒绝。
- 外部目标根必须与 `gameDir` 的 `RA3.exe`、`RA3Runtime/`、Manager 自身存储等保留路径隔离；跨根声明的最终目标会检查重叠。外部根之间若互相包含且包含区域不在游戏目录内，会被拒绝。
- A 类静态 claims 的外部目标由 Manager 事务管理；B 类在游戏运行期间对外部目录的动态写入不在事务内，由插件自行处理状态和清理。
- 如果报告只看到外部根变化而没有插件清单或 payload，应把该目录列为“疑似 target/reference 位置”，说明需要用户确认角色，并要求原插件 manifest/payload；不能据此硬编码用户机器路径。
- 报告没有给出外部根角色时，不要擅自把 `附加/` 的路径改写成 `gameDir` 目标。先向用户确认是部署目标、只读依赖还是启动器/工具目录。
