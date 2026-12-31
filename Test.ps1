#Requires -Version 7.4
param(
    [string]$LegacyPlugins='',
    [string]$LauncherSource='',
    [string]$MinGW='',
    [switch]$LauncherSmoke
)
$ErrorActionPreference='Stop'
if($LauncherSmoke -and !$LauncherSource) {throw 'LauncherSmoke requires LauncherSource'}
$run=Join-Path $env:TEMP ('ra3-test-'+[guid]::NewGuid().ToString('N').Substring(0,8))
$build=Join-Path $run 'app'
Write-Output "Test artifacts: $run"
& "$PSScriptRoot\contracts\v1\Test-Contracts.ps1"
& "$PSScriptRoot\contracts\v2\Test-Contracts.ps1"
& "$PSScriptRoot\Build.ps1" -Output $build -Tests -LegacyPlugins $LegacyPlugins -LauncherSource $LauncherSource -MinGW $MinGW
& "$build\ProfileTests.exe"
if($LASTEXITCODE) {throw 'Profile tests failed'}
& pwsh -NoProfile -File "$PSScriptRoot\tests\Test-Runner.ps1" -Build $build
if($LASTEXITCODE) {throw 'Runner tests failed'}
$golden=@()
if($LegacyPlugins) {
    $ref=Join-Path $run 'legacy'
    $ui=Join-Path $run 'ui'
    foreach($p in $ref,$ui){[IO.Directory]::CreateDirectory($p) | Out-Null}
    Copy-Item -LiteralPath "$build\UiTests.exe" -Destination $ui
    Copy-Item -LiteralPath "$build\Plugins" -Destination $ui -Recurse
    & "$ui\UiTests.exe"
    if($LASTEXITCODE){throw 'UI tests failed'}
    Copy-Item -LiteralPath "$build\Tests.exe","$build\Reference.exe" -Destination $ref
    Copy-Item -LiteralPath $LegacyPlugins -Destination "$ref\Plugins" -Recurse -Exclude '*.log'
    & "$ref\Reference.exe"
    if($LASTEXITCODE){throw 'Could not prepare reference data'}
    $golden+=@($ref)
}
& "$build\PlatformTests.exe" @golden
if($LASTEXITCODE){throw 'Platform tests failed'}
if($LegacyPlugins) {
    & "$ref\Tests.exe"
    if($LASTEXITCODE){throw 'Legacy tests failed'}
}
if($LauncherSmoke) {
    & "$PSScriptRoot\tests\Test-Launcher.ps1" -Build $build -LauncherSource $LauncherSource
}
& "$PSScriptRoot\connector_generator\build.cmd"
if($LASTEXITCODE){throw 'Connector Generator build failed'}
$generatorArgs=@('-NoProfile','-File',"$PSScriptRoot\connector_generator\tests\Run.ps1",'-NoUi')
if($MinGW){$generatorArgs+=@('-MinGW',$MinGW)}
& pwsh @generatorArgs
if($LASTEXITCODE){throw 'Connector Generator smoke tests failed'}
Write-Output 'PASS all selected suites'
