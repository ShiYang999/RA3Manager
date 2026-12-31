#Requires -Version 7.4
# Use only with the ZIP from our own test suite. All writes stay in the test directory.
param([Parameter(Mandatory)][string]$TestRoot, [string]$Python='python')
$ErrorActionPreference = 'Stop'
$TestRoot = (Resolve-Path -LiteralPath $TestRoot).Path
if ((Split-Path $TestRoot -Leaf) -notmatch '^connector-test-[0-9a-f]{10}$' -or
    !(Test-Path -LiteralPath (Join-Path $TestRoot 'UiFlow.exe'))) {throw 'Use the test directory printed by Run.ps1'}
$dir = Join-Path $TestRoot ('check-' + [guid]::NewGuid().ToString('N'))
$kit = Join-Path $dir 'kit'
$zip = Get-ChildItem -LiteralPath (Join-Path $TestRoot 'Reports') -Filter '*.zip' | Sort-Object Name | Select-Object -Last 1
[IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName,$kit)
Push-Location -LiteralPath $kit
try {
    & .\contracts\v1\Test-Contracts.ps1
    & .\contracts\v2\Test-Contracts.ps1
    $examples = Join-Path $kit 'contracts\v1\examples'
    $package = Join-Path $dir 'package'
    $stage = Join-Path $dir 'stage'
    Copy-Item -LiteralPath (Join-Path $examples 'report') -Destination $package -Recurse
    Set-Content -LiteralPath (Join-Path $package 'connector.cmd') -Encoding ascii -Value 'rem test placeholder, never called'
    [IO.Directory]::CreateDirectory($stage) | Out-Null
    $sample = Join-Path $stage 'Report.ini'
    [IO.File]::WriteAllText($sample,"enabled=1"+[char]13+[char]10)
    $call = @($package,'--context',"$examples\static.context.json",'--result',"$examples\static.status.json",'--staging',$stage)
    & $Python .\verify.py @call
    if ($LASTEXITCODE) {throw 'Valid example was rejected'}
    [IO.File]::AppendAllText($sample,"changed")
    $result = & $Python .\verify.py @call 2>&1
    if ($LASTEXITCODE -ne 1 -or "$result" -notmatch 'incorrect SHA-256') {throw "Bad hash check: $result"}
    Write-Output 'PASS rejected mismatching content'
    $file = Join-Path $package 'plugin.json'
    $raw = Get-Content -LiteralPath $file -Raw -Encoding utf8
    foreach($value in @($raw.Replace('Data/Report.ini','../Report.ini'), $raw.Replace('1.0.0','1'), $raw.Replace('Data/Report.ini','RA3.exe'), $raw.Replace('"report"','"report","id":"repeat"'))) {
        [IO.File]::WriteAllText($file,$value)
        $result = & $Python .\verify.py $package 2>&1
        if ($LASTEXITCODE -ne 1 -or "$result" -notmatch 'FAIL:') {throw "Invalid candidate accepted: $result"}
        Write-Output "PASS rejected invalid example ($result)"
    }
    $global:LASTEXITCODE = 0
} finally {Pop-Location}
