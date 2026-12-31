param(
    [Parameter(Mandatory)][string]$Build,
    [Parameter(Mandatory)][string]$LauncherSource
)
$ErrorActionPreference='Stop'
$test=Join-Path $env:TEMP ('RA3-Launcher Test '+[guid]::NewGuid().ToString('N').Substring(0,8))
$runtime="$test\RA3Runtime"
foreach ($name in "$test\Data","$test\Launcher","$runtime\Plugins\check","$runtime\Plugins\report") {
    [IO.Directory]::CreateDirectory($name) | Out-Null
}
Copy-Item -LiteralPath "$Build\Runtime\RA3.exe" -Destination $test
Copy-Item -LiteralPath "$Build\FakeGame.exe" -Destination "$test\Data\ra3_1.12.game"
Copy-Item -LiteralPath "$Build\ExecutorHost.exe","$Build\ConnectorRunner.exe" -Destination $runtime
Copy-Item -LiteralPath "$LauncherSource\ra3barlauncher_english.csf" -Destination "$test\Launcher\english.csf"
'set-exe Data\ra3_1.12.game' | Set-Content -Encoding ascii -LiteralPath "$test\ra3_english_1.12.skudef"
'mod-game 1.12' | Set-Content -Encoding ascii -LiteralPath "$test\test mod.skudef"
foreach($phase in 'early','late') {
    $id=if($phase -eq 'early'){'check'}else{'report'}
    $package=@{schemaVersion=1;id=$id;name=$id;version='1.0.0';lifecycle=@{static=$false;runtime=$phase;onExit=$true};
        connector=@{command=@('connector.cmd')}}
    $package | ConvertTo-Json -Depth 10 | Set-Content -Encoding utf8 -LiteralPath "$runtime\Plugins\$id\plugin.json"
    '@echo off','echo {"success":true,"code":0,"message":"ok"}>"%RA3_RESULT%"','exit /b 0' |
        Set-Content -Encoding ascii -LiteralPath "$runtime\Plugins\$id\connector.cmd"
}
@{schemaVersion=1;deploymentId='deployment';profileId='profile';
    early=@(@{id='check';version='1.0.0';settings=@{};requires=@()})
    late=@(@{id='report';version='1.0.0';settings=@{};requires=@()})} |
    ConvertTo-Json -Depth 10 | Set-Content -Encoding utf8 -LiteralPath "$runtime\runtime.json"
$proc=Start-Process -FilePath "$test\RA3.exe" -WorkingDirectory $Build -WindowStyle Hidden -PassThru -ArgumentList "-win -runver 1.12 -modConfig ""$test\test mod.skudef"""
if(!$proc.WaitForExit(20000)) {
    $proc.Kill()
    throw "Launcher test timed out: $test"
}
if($proc.ExitCode -ne 0){throw "Launcher failed: $test"}
$received=Get-Content -LiteralPath "$test\received.txt"
if($received -notcontains "$test\test mod.skudef" -or $received -notcontains "$test\ra3_english_1.12.skudef") {throw "Lost arguments: $received"}
$log=Get-Content -LiteralPath (Get-ChildItem -LiteralPath "$runtime\Logs" -Recurse -Filter session.log).FullName -Raw
if($log -notmatch '(?s)early ok check.*created \d+.*late ok report.*onExit report game_exited.*onExit check game_exited'){throw $log}
Write-Output $log
Write-Output 'PASS native RA3.exe with a synthetic game, version, mod, window mode and both queues'
