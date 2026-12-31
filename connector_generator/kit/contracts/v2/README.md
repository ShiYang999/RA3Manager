# 插件与 Connector 接口 v2

v2 在 [v1](../v1/README.md) 的基础上增加**外部部署位置**。v1 仍然是合法协议；Manager 同时读取两种版本的插件清单，并按清单版本选择上下文、运行清单和结果的校验规则。新插件需要写入 `gameDir` 之外的目录，或需要在游戏启动前/后取得用户选择的外部目录路径时，使用 v2。

## 1. 位置声明

插件的 `locations` 声明它需要的外部位置：

```json
"locations": [
  {
    "id": "corona",
    "label": "日冕启动器目录",
    "role": "target",
    "kind": "directory",
    "markers": ["CoronaLauncher.exe"]
  }
]
```

- `id` 是稳定的位置标识，使用插件 ID 的字符规则；`game` 保留给游戏根目录，不能声明。
- `label` 是给用户看的名称。不同插件可以声明相同的 `id`，Manager 会共用同一路径绑定；`kind` 不一致时会在方案检查或外部目录界面报错。
- `role` 为 `target` 或 `reference`：
  - `target`：插件会把文件部署到这个目录，`claims` 可以引用它；Manager 管理被声明的文件。`target` 只能是 `directory`。
  - `reference`：插件在应用或运行时读取/调用这个位置，Manager 不接管文件；可以是 `directory` 或 `file`。
- `markers` 只用于 `directory`，列出目录中必须存在的相对路径。Manager 在绑定路径时校验，不在扫描时运行脚本。`file` 类型不能写 `markers`。

插件不能声明绝对路径。Manager 为每个游戏安装环境保存用户选择的路径；位置绑定不会进入导出的档位文件，也不会写入插件包。

## 2. 文件归属

`claims` 增加可选 `location`，默认是 `game`。使用外部位置时，`location` 必须指向本插件自己声明的 `target` 位置。

```json
"claims": [
  {"target": "tools/EnhancerCorona.dll", "location": "corona"}
]
```

- `target` 仍然相对所选的根目录，禁止绝对路径、空段、`.`、`..`、设备名、数据流和保留的启动器路径。Manager 按最终解析的绝对路径检查跨根冲突。
- 直接复制与脚本生成两种格式不变，只是复制源/生成目标可以落在外部根。
- 只有 `claims` 中声明的文件进入 Manager 的备份、冲突检测和还原；绑定一个目录不等于接管整个目录。
- 外部 `target` 的写入和还原由 Manager 事务负责。B 类任务在游戏运行期间对外部目录的任意写入不在事务内，插件需要自行处理状态、并发和清理。

## 3. 上下文与运行清单

v2 的单次调用上下文必须带 `locations`，值是本次调用可用的外部位置绝对路径。Manager 只放入该插件声明的位置：

```json
"schemaVersion": 2,
"locations": {
  "corona": "D:\\Corona",
  "corona-log": "D:\\Corona\\corona.log"
}
```

`pluginDir`、`gameDir`、`launch.gameFile` 等字段与 v1 相同。`file` 类型的位置在 `locations` 中也是绝对文件路径。操作参数和阶段规则不变。

存在 B 类运行时任务且其中至少一个插件为 v2 时，`runtime.json` 使用 `schemaVersion: 2`，并带 `locations`。Executor 从运行清单读取路径，传给每个 B 插件；Manager 关闭后仍然使用应用时固定的绑定。若用户在应用后修改路径绑定，需要重新应用配置。

`v1` 运行时插件不读取 `locations`，其上下文仍是 `schemaVersion: 1`。

## 4. Status

Status 结构沿用 v1；对 v2 的 `enable static` 成功结果，`files` 的每一项**必须**包含 `location`，与清单 `claims` 的 `location` 对应。`game` 也需要显式写出。

```json
"files": [
  {
    "source": "EnhancerCorona.dll",
    "target": "tools/EnhancerCorona.dll",
    "location": "corona",
    "sha256": "…"
  }
]
```

v1 调用仍使用不含 `location` 的 v1 Status。业务失败、超时、脚本异常、结果缺失等处理规则与 v1 相同；插件错误码仍从 1000 起。

## 5. Manager 绑定规则

- 插件声明位置后，Manager 在插件设置界面之外显示“外部目录”绑定入口。绑定路径按游戏安装环境保存在 `Config/Locations.v1.json`。
- `directory` 使用文件夹选择；`file` 使用文件选择。绝对路径和标记在应用前校验；缺失时拒绝应用。
- 同一个 `target` 目录中的文件按最终绝对路径检查重复和父子重叠。绑定路径可以位于游戏目录之外，也可以与游戏目录重叠，但 Manager 仍拒绝声明 `game/RA3.exe`、`game/RA3Runtime/`、Manager 自身文件和备份区。
- 两个不同的 `target` 位置根如果相互包含，且较小的根不在游戏目录内，会被拒绝；不同位置 ID 绑定同一路径时共享绑定。`reference` 位置不参与这项限制。
- 外部根参与部署事务：Manager 保存首次快照、冲突备份、写入前快照和可恢复日志。还原使用已应用记录中保存的绝对路径，而不是当前 GUI 中改过的路径。
- 更换位置绑定时，如果旧部署仍引用旧路径，Manager 会按已应用记录还原旧位置中的受管文件，再部署到新位置；旧路径不可用时会停止并保留事务记录。
- 绑定路径是用户对其机器环境的选择，不应出现在 profile 导出中。把 profile 复制到另一台机器后，需要重新绑定。

## 6. 示例与核对

示例位于 [examples](examples)：

- `corona/plugin.json`：同时使用外部 `target` 和 `reference` 文件的 A+B 插件。
- `static.context.json`、`late.context.json`、`exit.context.json`：带位置映射的调用上下文。
- `static.status.json`：带 `files[].location` 的生成结果。
- `runtime.json`：带 `locations` 的 v2 运行清单。

在报告包根目录用 PowerShell 7.4 或更高版本执行：

```powershell
pwsh -NoProfile -File ./contracts/v2/Test-Contracts.ps1
```

它只读取示例，不调用插件或启动游戏。通过只说明结构符合 v2；路径是否存在、声明 ID、依赖、冲突、标记文件和跨根路径安全仍需由 Manager 检查。

## 7. 与 v1 的关系

- v1 清单没有 `locations`，claims 不能写 `location`，上下文和运行清单没有 `locations`，Status 文件没有 `location`。
- Manager 根据插件清单的 `schemaVersion` 选择协议。v1 插件在 v2 Manager 下继续正常工作。
- 旧 Manager 遇到 v2 清单会因未知版本或未知字段而拒绝加载，不会把外部 target 当作游戏目录目标。
- Manager 在应用 v2 插件时同时检查所依赖插件的位置声明；同一位置 ID 的 `kind` 冲突或引用未声明的 target 会被拒绝。
