#Requires -Version 7.4
# Never launch an actual plugin in this test. The test application has a distinct digest.
param([Parameter(Mandatory)][string]$Manager)
$ErrorActionPreference='Stop'
$Manager=(Resolve-Path -LiteralPath $Manager).Path
$src=Split-Path -Parent $PSScriptRoot
$test=Join-Path $env:TEMP ('session-test-'+[guid]::NewGuid().ToString('N').Substring(0,7))
$root=Join-Path $test 'Mock Game'
$rt=Join-Path $root 'RA3Runtime'
$pkg=Join-Path $rt 'Plugins\adjutant-launcher'
$payload=Join-Path $pkg 'payload'
[IO.Directory]::CreateDirectory($payload)|Out-Null
[IO.Directory]::CreateDirectory("$root\Data")|Out-Null
$csc="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if(Get-Process -Name adjutant_launcher -ErrorAction SilentlyContinue){throw 'An existing launcher prevents the isolated test'}
& $csc /nologo /platform:x86 /target:winexe "/out:$payload\adjutant_launcher.exe" "$PSScriptRoot\MockSession.cs"
if($LASTEXITCODE){throw 'mock compile'}
$gameFile="$root\Data\ra3_1.12.game"
Copy-Item -LiteralPath "$payload\adjutant_launcher.exe" -Destination $gameFile
$hash=(Get-FileHash -LiteralPath "$payload\adjutant_launcher.exe").Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$test\Profile.cs",'namespace ConnectorGenerator {internal static class AdjutantProfile {public const string Sha="'+$hash+'";}}')
& $csc /nologo /codepage:65001 /r:System.Web.Extensions.dll "/out:$pkg\SessionAdapter.exe" "$src\adapter\AdjutantSession.cs" "$src\src\Portable.cs" "$test\Profile.cs"
if($LASTEXITCODE){throw 'test helper compile'}
Copy-Item -LiteralPath "$Manager\ConnectorRunner.exe","$Manager\ExecutorHost.exe" -Destination $rt
@('@echo off','.\SessionAdapter.exe','exit /b %errorlevel%')|Set-Content -LiteralPath "$pkg\connector.cmd" -Encoding ascii
$id='adjutant-launcher'
@{schemaVersion=1;id=$id;name='test';version='1.1.0';lifecycle=@{static=$false;runtime='late'};
  connector=@{command=@('connector.cmd');timeoutMs=9000};resources=@('SessionAdapter.exe','session.json','payload/adjutant_launcher.exe')}|
  ConvertTo-Json -Depth 7|Set-Content -LiteralPath "$pkg\plugin.json" -Encoding utf8
@{pluginId=$id;pluginVersion='1.1.0'}|ConvertTo-Json|Set-Content -LiteralPath "$pkg\session.json" -Encoding utf8
@{schemaVersion=1;deploymentId='deployment';profileId='profile';early=@();late=@(@{id=$id;version='1.1.0';settings=@{};requires=@()})}|
    ConvertTo-Json -Depth 8|Set-Content -LiteralPath "$rt\runtime.json" -Encoding utf8
$pi=[Diagnostics.ProcessStartInfo]::new("$rt\ExecutorHost.exe")
$pi.UseShellExecute=$false
$pi.CreateNoWindow=$true
$pi.RedirectStandardInput=$true
$pi.RedirectStandardOutput=$true
foreach($value in @($gameFile,'-win','','')){$pi.ArgumentList.Add($value)}
$executor=[Diagnostics.Process]::Start($pi)
if($executor.StandardOutput.ReadLine() -ne 'READY'){throw 'host not ready'}
$g=[Diagnostics.ProcessStartInfo]::new($gameFile)
$g.UseShellExecute=$false
$g.CreateNoWindow=$true
$game=[Diagnostics.Process]::Start($g)
[IO.File]::WriteAllText("$payload\mock-pid","$($game.Id)")
$executor.StandardInput.WriteLine("$($game.Id)")
$executor.StandardInput.WriteLine('EXIT')
if(!$executor.WaitForExit(13500)){throw 'host timeout'}
$status=Get-Content -LiteralPath (Get-ChildItem -LiteralPath "$rt\Logs" -Filter 'result.json' -Recurse -File).FullName -Raw -Encoding utf8|ConvertFrom-Json
if(!$status.success -or $status.message -notlike "*$($game.Id)*联机已连接*"){throw ($status|ConvertTo-Json)}
Write-Output "PASS B2 launched mock panel, ignored unready and wrong PID, confirmed $($status.message)"
if(!$game.WaitForExit(13000)){throw 'fixture timeout'}
