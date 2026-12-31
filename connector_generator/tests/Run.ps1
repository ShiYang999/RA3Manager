param([string]$MinGW='',[switch]$NoUi)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$oldPath=$env:Path
try {
    $csc="$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    $tmp=Join-Path $env:TEMP ('connector-test-'+[guid]::NewGuid().ToString('N').Substring(0,10))
    [IO.Directory]::CreateDirectory($tmp)|Out-Null
    Write-Output $tmp
    & $csc /nologo /target:library "/out:$tmp\DemoLibrary.dll" tests\Library.cs
    if($LASTEXITCODE){throw 'library build'}
    & $csc /nologo /codepage:65001 /optimize+ /target:exe /r:System.Web.Extensions.dll "/out:$tmp\StaticAdapter.exe" adapter\StaticAdapter.cs src\Portable.cs
    if($LASTEXITCODE){throw 'adapter build'}
    & $csc /nologo /codepage:65001 /optimize+ /target:exe /r:System.Web.Extensions.dll "/out:$tmp\SessionAdapter.exe" adapter\AdjutantSession.cs src\Portable.cs src\AdjutantProfile.cs
    if($LASTEXITCODE){throw 'session helper build'}
    $defines=@()
    if($MinGW) {
        $env:Path=$MinGW+';'+$env:Path
        & "$MinGW\gcc.exe" -shared -o "$tmp\NativeDemo.dll" tests\NativeDemo.c
        if($LASTEXITCODE){throw 'native fixture build'}
        $defines+=@('/define:NATIVE_DEMO')
    }
    & $csc /nologo @defines /platform:x86 "/r:$tmp\DemoLibrary.dll" "/out:$tmp\Mock.exe" tests\Mock.cs
    if($LASTEXITCODE){throw 'mock build'}
    & $csc /nologo /codepage:65001 /main:Smoke /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.Management.dll "/resource:$tmp\StaticAdapter.exe,adapter/StaticAdapter.exe" "/resource:$tmp\SessionAdapter.exe,adapter/SessionAdapter.exe" '@kit.rsp' "/out:$tmp\Smoke.exe" src\*.cs tests\Smoke.cs
    if($LASTEXITCODE){throw 'test build'}
    & "$tmp\Smoke.exe"
    if($LASTEXITCODE){throw 'test failed'}
    if(!$NoUi) {
        if(!(Test-Path -LiteralPath .\connector_generator.exe)){throw 'Run build.cmd first'}
        Copy-Item -LiteralPath .\connector_generator.exe -Destination $tmp
        & $csc /nologo /codepage:65001 /r:System.Drawing.dll /r:System.Windows.Forms.dll "/out:$tmp\UiFlow.exe" tests\UiFlow.cs
        if($LASTEXITCODE){throw 'UI test build'}
        & "$tmp\UiFlow.exe"
        if($LASTEXITCODE){throw 'UI test failed'}
    }
} finally {$env:Path=$oldPath;Pop-Location}
