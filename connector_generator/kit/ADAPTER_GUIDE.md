# 独立编写与验收适配包

## 先选最小能力

如果把一个 INI 放到目标目录就永久生效，优先尝试下面的纯复制形式。准备 `payload/Example.ini`，保存清单为 `plugin.json`，无需编写脚本。

```json
{
  "schemaVersion": 1, "id": "example", "name": "示例配置", "version": "1.0.0",
  "lifecycle": {"static": true, "runtime": "none"},
  "claims": [{"source": "payload/Example.ini", "target": "Data/Example.ini"}]
}
```

只有每局需要主动执行的动作才进入 B。游戏启动前必须完成的前置准备属于 B1，依赖游戏 PID 或就绪状态属于 B2。用户只想点按钮时再打开工具，优先考虑 `action`。如一个功能看似同时需要两个 B 阶段，应先复查需求，必要时拆为独立插件并声明阶段依赖。

## 脚本调用实例

下面是仅供验证调用通路的 B2 示例。实际插件应自行检查就绪信号。示例不会运行任何真实插件。

```json
{
  "schemaVersion": 1, "id": "example-session", "name": "调用示例", "version": "1.0.0",
  "lifecycle": {"static": false, "runtime": "late", "onExit": true},
  "connector": {"command": ["connector.cmd"], "timeoutMs": 10000},
  "ui": {"buttons": [{"label": "检查", "action": "check", "requiresGame": true}]}
}
```

同级 `connector.cmd` 使用 ASCII 作为 UTF-8 的子集。这里成功只代表示例验证到上下文文件，实际操作不可无条件报告成功。

```bat
@echo off
setlocal DisableDelayedExpansion
if not exist "%RA3_CONTEXT%" exit /b 2
if "%~1 %~2"=="enable late" goto ok
if "%~1 %~2"=="action check" goto ok
if "%~1"=="onExit" goto ok
echo {"success":false,"code":1001,"message":"unsupported"}>"%RA3_RESULT%"
exit /b 0
:ok
echo {"success":true,"code":0,"message":"context present"}>"%RA3_RESULT%"
exit /b 0
```

复杂逻辑可以由入口调用包内的辅助程序，让它解析 JSON 并写结果。将辅助程序、脚本和所需资源分别列入 resources。不要把不可信的路径或配置直接拼成命令行。使用 Runner 指定的环境变量，不能预设请求和结果文件的名字。

生成静态文件时看 [static.context.json](contracts/v1/examples/static.context.json) 和 [static.status.json](contracts/v1/examples/static.status.json)。每个 source 应切实存在于本次 stagingDir，实际字节的 SHA-256 必须与结果一致。目标集合和 claims 一一对应，不能写入真实游戏目录。其他调用不得返回 files。

## 验收清单

1. `python verify.py ./package` 检查 v1 清单、源文件、资源、目标和设置。脚本仅用 Python 3.9+ 标准库，可在其他操作系统运行。可选用 PowerShell 7.4+ 执行 `pwsh -NoProfile -File contracts/v1/Test-Contracts.ps1` 检查规范自带示例。
2. 从 [调用样例](contracts/v1/examples) 选择正确的分支，替换插件 ID、版本、设置和目录。每次使用不同 callId 和空白结果路径。在隔离目录下设置 RA3_CONTEXT、RA3_RESULT，将插件目录设为工作目录，再传递该分支参数。仅在已检查并获准执行目标插件时做动态测试。
3. `python verify.py ./package --context context.json --result status.json` 还会验证单次调用格式、版本和操作匹配、结果与 claims 的关联。静态生成时可追加 `--staging <目录>` 对照产物和摘要。校验通过不证明加载成功、依赖完整或时序正确。
4. 至少覆盖成功、未就绪、路径带中文和空格、重复调用和超时。含 onExit 时分别检查正常退出和启动中断。包含按钮时验证点击没有重跑启动逻辑。涉及文件冲突、回滚和实机操作时仍需管理器集成测试。
