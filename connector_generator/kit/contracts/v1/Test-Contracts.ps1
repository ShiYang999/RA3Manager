#Requires -Version 7.4
# Only reads contract fixtures. No Connector or game files are needed.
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

$plugins = @{}
foreach ($file in Get-ChildItem -LiteralPath $examples -Filter plugin.json -Recurse -File) {
    $plugin = Read-Example "$($file.Directory.Name)/plugin.json"
    Assert-Contract plugin $file.Directory.Name $plugin
    Assert-Fixture ($file.Directory.Name -ceq $plugin.id) 'plugin directory'
    $plugins.Add($plugin.id, $plugin)
}
$runtime = Read-Example runtime.json
Assert-Contract runtime 'deployed queues' $runtime
$scheduled = @{}
foreach ($stage in 'early', 'late') {
    foreach ($entry in $runtime[$stage]) {
        $plugin = $plugins[$entry.id]
        Assert-Fixture ($plugin.version -ceq $entry.version -and $plugin.lifecycle.runtime -ceq $stage) $entry.id
        $required = @(foreach ($edge in $plugin['dependencies']) {
            if ($edge.forStage -eq $stage -and $edge.requiresStage -ne 'static') { $edge.id }
        })
        Assert-Fixture (($required -join ',') -ceq ($entry.requires -join ',')) "dependencies of $($entry.id)"
        foreach ($id in $entry.requires) { Assert-Fixture ($scheduled.ContainsKey($id)) "order of $id" }
        $scheduled.Add($entry.id, $entry)
    }
}

foreach ($file in Get-ChildItem -LiteralPath $examples -Filter '*.context.json' -File) {
    $context = Read-Example $file.Name
    Assert-Contract context $file.Name $context
    $plugin = $plugins[$context.pluginId]
    Assert-Fixture ($context.pluginVersion -ceq $plugin.version -and $context.profileId -ceq $runtime.profileId) $file.Name
    if ($context.operation -eq 'enable' -and $context.stage -ne 'static') {
        $snapshot = $scheduled[$context.pluginId]
        Assert-Fixture ($plugin.lifecycle.runtime -ceq $context.stage) "stage of $($context.pluginId)"
        Assert-Fixture ($context.settings.Count -eq $snapshot.settings.Count) "setting count in $($file.Name)"
        foreach ($key in $snapshot.settings.Keys) {
            Assert-Fixture ($context.settings[$key] -ceq $snapshot.settings[$key]) "setting $key"
        }
    }
    if ($context.operation -eq 'action') {
        Assert-Fixture ($context.actionId -cin $plugin.ui.buttons.action) 'button binding'
    }
    if ($context.operation -eq 'onExit') {
        Assert-Fixture ($plugin.lifecycle.onExit -eq $true) 'cleanup registration'
    }
}
foreach ($file in Get-ChildItem -LiteralPath $examples -Filter '*.status.json' -File) {
    Assert-Contract status $file.Name (Read-Example $file.Name)
}
$generated = (Read-Example 'static.status.json').files[0]
$bytes = [Text.Encoding]::UTF8.GetBytes("enabled=1`r`n")
$hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes)).ToLowerInvariant()
Assert-Fixture ($hash -ceq $generated.sha256 -and $generated.target -ceq $plugins.report.claims[0].target) 'staged Report.ini'

# Exercise all five lifecycle combinations, including direct copies without a script.
$copy = @{
    schemaVersion = 1
    id = 'copy'
    name = 'Copy'
    version = '1.0.0'
    lifecycle = @{static = $true; runtime = 'none'}
    claims = @(@{source = 'payload/测试.ini'; target = 'Data/测试.ini'})
}
Assert-Contract plugin 'A: direct copy' $copy
$copy.ui = $plugins.adjutant.ui
Assert-Contract plugin 'button without connector' $copy $false
$copy.Remove('ui')
$copy.lifecycle.onExit = $true
Assert-Contract plugin 'onExit without B stage' $copy $false
$copy.lifecycle.onExit = $false
$copy.lifecycle.runtime = 'early'
Assert-Contract plugin 'B1 without connector' $copy $false
$copy.connector = $plugins.preflight.connector
Assert-Contract plugin 'A+B1' $copy
$copy.lifecycle.runtime = 'late'
Assert-Contract plugin 'A+B2' $copy
$copy.lifecycle.static = $false
Assert-Contract plugin 'B with claims' $copy $false
$copy.Remove('claims')
Assert-Contract plugin 'B2' $copy
$copy.lifecycle.runtime = 'none'
Assert-Contract plugin 'no lifecycle' $copy $false

$bad = Read-Example 'preflight/plugin.json'
$bad.dependencies[0].requiresStage = 'late'
Assert-Contract plugin 'B1 waiting for B2' $bad $false
$bad = Read-Example 'adjutant/plugin.json'
$bad.connector.command = @('connector.cmd', '& echo unexpected')
Assert-Contract plugin 'extra command arguments' $bad $false
$bad = Read-Example 'adjutant/plugin.json'
$bad.Remove('connector')
$bad.Remove('ui')
Assert-Contract plugin 'generated output without connector' $bad $false
$bad = Read-Example 'adjutant/plugin.json'
foreach ($path in '../x', 'Data/../x', 'C:/x', '/x', 'Data\x', 'Data//x', 'Data/x:stream', 'Data/x.') {
    $bad.claims[0].target = $path
    Assert-Contract plugin "bad path $path" $bad $false
}
$bad = Read-Example 'adjutant/plugin.json'
$bad.ui.buttons[0].action = "monitor`n"
Assert-Contract plugin 'newline in action ID' $bad $false
$bad = Read-Example 'report/plugin.json'
$bad.connector.command = @("connector.cmd`n")
Assert-Contract plugin 'newline in command' $bad $false
$bad = Read-Example 'report/plugin.json'
$bad.settings.enabled.default = 'false'
Assert-Contract plugin 'string as boolean default' $bad $false
$bad = Read-Example 'report/plugin.json'
$bad.lifecycle.runtime = @('early', 'late')
Assert-Contract plugin 'both runtime stages' $bad $false
$bad = Read-Example 'preflight/plugin.json'
$bad.schemaVersion = 2
Assert-Contract plugin 'unknown schema' $bad $false
$bad = Read-Example 'runtime.json'
$bad.early = @()
$bad.late = @()
Assert-Contract runtime 'no runtime tasks' $bad $false

$bad = Read-Example 'runtime.json'
$bad.early[0].Remove('settings')
Assert-Contract runtime 'missing settings snapshot' $bad $false
$bad = Read-Example 'early.context.json'
$bad.gamePid = 123
Assert-Contract context 'B1 with PID' $bad $false
$bad = Read-Example 'late.context.json'
$bad.Remove('gamePid')
Assert-Contract context 'B2 without PID' $bad $false
$bad = Read-Example 'static.context.json'
$bad.Remove('stagingDir')
Assert-Contract context 'A without staging' $bad $false
$bad = Read-Example 'action.context.json'
$bad.stage = 'early'
Assert-Contract context 'action also enables' $bad $false
$bad = Read-Example 'exit.context.json'
$bad.reason = 'startup_aborted'
Assert-Contract context 'aborted startup with PID' $bad $false
$bad.Remove('gamePid')
Assert-Contract context 'aborted startup' $bad
$bad.Remove('reason')
$bad.Remove('sessionId')
foreach ($verb in 'status', 'disable') {
    $bad.operation = $verb
    Assert-Contract context $verb $bad
}

$result = Read-Example 'action.status.json'
$result.code = 0
Assert-Contract status 'zero error code' $result $false
$result = Read-Example 'static.status.json'
$result.code = 1001
Assert-Contract status 'success with error code' $result $false
$result.success = $false
Assert-Contract status 'failure with file plan' $result $false
$result = Read-Example 'static.status.json'
$result.files[0].sha256 = 'broken'
Assert-Contract status 'invalid digest' $result $false

Write-Output "PASS: $checks contract checks"
