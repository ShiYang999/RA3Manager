param([Parameter(Mandatory)][string]$Build)
$ErrorActionPreference='Stop'
$root=Join-Path $env:TEMP ('RA3 测试 & Runner '+[guid]::NewGuid().ToString('N'))
$runner=(Resolve-Path -LiteralPath "$Build\ConnectorRunner.exe").Path
$plugin=Join-Path $root 'sample'
New-Item -ItemType Directory -Path $plugin | Out-Null
$manifest=Get-Content -LiteralPath "$PSScriptRoot\..\contracts\v1\examples\preflight\plugin.json" -Raw -Encoding utf8 | ConvertFrom-Json
$manifest.connector.timeoutMs=800
$manifest | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath "$plugin\plugin.json" -Encoding utf8
$context=Get-Content -LiteralPath "$PSScriptRoot\..\contracts\v1\examples\early.context.json" -Raw -Encoding utf8 | ConvertFrom-Json
$context.pluginDir=$plugin
$context.gameDir=$root
function Test-Call([string]$Name,[string]$Script,[int]$Code) {
    $dir=Join-Path $root $Name
    New-Item -ItemType Directory -Path $dir | Out-Null
    $context.callId=$Name
    $context | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath "$dir\request.json" -Encoding utf8
    @('@echo off','if not "%1 %2"=="enable early" exit /b 8','if not exist "%RA3_CONTEXT%" exit /b 7',$Script,'exit /b 0') |
        Set-Content -LiteralPath "$plugin\connector.cmd" -Encoding ascii
    & $runner --request "$dir\request.json" --result "$dir\result.json"
    $exit=$LASTEXITCODE
    $r=Get-Content -LiteralPath "$dir\result.json" -Raw -Encoding utf8 | ConvertFrom-Json
    $log=Get-Content -LiteralPath "$dir\call.json" -Raw -Encoding utf8 | ConvertFrom-Json
    if($exit -ne [int]($Code -ne 0) -or $r.code -ne $Code -or $log.code -ne $Code) {
        throw "$Name failed $exit $($r.code) $($r.message)"
    }
    Write-Output "PASS $Name ($Code)"
}
Test-Call success 'echo {"success":true,"code":0,"message":"ok"}>"%RA3_RESULT%"' 0
Test-Call rejected 'echo {"success":false,"code":1001,"message":"wait"}>"%RA3_RESULT%"' 1001
Test-Call missing 'echo ok' 5
Test-Call invalid 'echo oops>"%RA3_RESULT%"' 6
Test-Call duplicated 'echo {"success":true,"code":0,"code":0,"message":"x"}>"%RA3_RESULT%"' 6
Test-Call unexpected 'echo {"success":true,"code":0,"message":"x","extra":1}>"%RA3_RESULT%"' 6
Test-Call abnormal 'exit /b 42' 4
Test-Call timeout '"%SystemRoot%\System32\ping.exe" -n 5 127.0.0.1 >nul' 3
$context | Add-Member NoteProperty gamePid 1234
Test-Call beforepid 'exit /b 9' 1
if(Test-Path -LiteralPath "$root\beforepid\started"){throw 'Invalid request ran a script'}
& $runner --request "$root\success\request.json" --result "$root\success\result.json"
if($LASTEXITCODE -ne 2){throw 'Reused result file'}
Write-Output 'PASS no reuse'
exit 0
