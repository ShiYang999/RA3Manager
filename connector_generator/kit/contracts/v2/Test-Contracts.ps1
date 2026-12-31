#Requires -Version 7.4
# Only reads v2 contract fixtures. No Connector or game files are needed.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$examples = Join-Path $PSScriptRoot 'examples'
$checks = 0

function Read-Example([string] $Name) {
    Get-Content -Raw -Encoding utf8 -LiteralPath (Join-Path $examples $Name) |
        ConvertFrom-Json -AsHashtable
}

function Assert-Contract([string] $Kind, [string] $Name, $Value, [bool] $Valid = $true) {
    $schema = Join-Path $PSScriptRoot "$Kind.schema.json"
    $json = ConvertTo-Json -InputObject $Value -Depth 32 -Compress
    $ok = Test-Json -Json $json -SchemaFile $schema -ErrorAction SilentlyContinue
    if ($ok -ne $Valid) {
        if ($Valid) { Test-Json -Json $json -SchemaFile $schema -ErrorAction Stop | Out-Null }
        throw "$Kind / $Name expected valid=$Valid, got $ok"
    }
    $script:checks++
}

function Assert-Fixture([bool] $Condition, [string] $Name) {
    if (!$Condition) { throw "Inconsistent example: $Name" }
    $script:checks++
}

$plugin = Read-Example 'corona/plugin.json'
Assert-Contract plugin 'corona example' $plugin
Assert-Fixture ($plugin.schemaVersion -eq 2 -and $plugin.locations.Count -eq 2) 'v2 locations'
$runtime = Read-Example 'runtime.json'
Assert-Contract runtime 'v2 deployed queues' $runtime
Assert-Fixture ($runtime.schemaVersion -eq 2 -and $runtime.locations.corona -eq 'D:\Corona') 'runtime locations'
foreach ($entry in $runtime.early + $runtime.late) {
    Assert-Fixture ($plugin.id -ceq $entry.id -and $plugin.version -ceq $entry.version) 'runtime entry'
}

foreach ($file in Get-ChildItem -LiteralPath $examples -Filter '*.context.json' -File) {
    $context = Read-Example $file.Name
    Assert-Contract context $file.Name $context
    Assert-Fixture ($context.pluginId -ceq $plugin.id -and $context.pluginVersion -ceq $plugin.version) "$($file.Name) plugin"
    Assert-Fixture ($context.locations.Count -eq $plugin.locations.Count -and
        $context.locations.corona -eq 'D:\Corona' -and $context.locations.'corona-log' -eq 'D:\Corona\corona.log') "$($file.Name) locations"
}

$status = Read-Example 'static.status.json'
Assert-Contract status 'v2 generated files' $status
Assert-Fixture ($status.files[0].location -ceq 'corona') 'status location'

$bad = Read-Example 'corona/plugin.json'
$bad.schemaVersion = 1
Assert-Contract plugin 'v1 manifest in v2 schema' $bad $false
$bad = Read-Example 'corona/plugin.json'
$bad.locations[0].id = 'game'
Assert-Contract plugin 'reserved location id' $bad $false
$bad = Read-Example 'corona/plugin.json'
$bad.locations[0].role = 'target'
$bad.locations[0].kind = 'file'
Assert-Contract plugin 'target file location' $bad $false
$bad = Read-Example 'corona/plugin.json'
$bad.locations[1].markers = @('corona.log')
Assert-Contract plugin 'file location markers' $bad $false
$bad = Read-Example 'corona/plugin.json'
$bad.claims[0].location = 'unknown'
Assert-Contract plugin 'unknown claim location shape' $bad $true

$bad = Read-Example 'static.context.json'
$bad.Remove('locations')
Assert-Contract context 'context without locations' $bad $false
$bad = Read-Example 'static.context.json'
$bad.locations.corona = 'relative/path'
Assert-Contract context 'relative location path' $bad $false
$bad = Read-Example 'late.context.json'
$bad.Remove('gamePid')
Assert-Contract context 'late without gamePid' $bad $false
$bad = Read-Example 'runtime.json'
$bad.Remove('locations')
Assert-Contract runtime 'runtime without locations' $bad $false
$bad = Read-Example 'runtime.json'
$bad.locations.corona = 'relative/path'
Assert-Contract runtime 'relative runtime location' $bad $false
$bad = Read-Example 'static.status.json'
$bad.files[0].Remove('location')
Assert-Contract status 'v2 file without location' $bad $false
$bad = Read-Example 'static.status.json'
$bad.files[0].location = 'unknown'
Assert-Contract status 'status unknown location shape' $bad $true

Write-Output "PASS: $checks v2 contract checks"

