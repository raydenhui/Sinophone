<#
.SYNOPSIS
    Lists the translation failure cases a dev build recorded.
.DESCRIPTION
    Filters by -Base, -Session, -Surface (talk, selection, bubble, battle, nameplate, item, target-hud),
    -Reason, -Outcome (miss, fallback, partial, error, hit), -Text, -Trace, -Stats, and -Limit (default 50).
#>
[CmdletBinding()]
param(
    [string]$Base = '', [string]$Session = '', [string]$Surface = '',
    [string]$Reason = '', [string]$Outcome = '', [string]$Text = '',
    [switch]$Trace, [switch]$Stats, [int]$Limit = 50
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-Prop($Obj, [string]$Name) {
    $p = $Obj.PSObject.Properties[$Name]
    if ($null -ne $p) { return $p.Value }
    return $null
}

if (-not $Base) {
    if (-not $env:APPDATA) { throw 'Pass -Base with pluginConfigs/Sinophone/failures.' }
    $Base = Join-Path $env:APPDATA 'XIVLauncher/pluginConfigs/Sinophone/failures'
}
if (-not (Test-Path -LiteralPath $Base)) { throw "No failure folder at $Base." }

if (-not $Session) {
    $latestPath = Join-Path $Base 'latest.json'
    if (-not (Test-Path -LiteralPath $latestPath)) { throw "No latest.json in $Base. Pass -Session." }
    $Session = (Get-Content -Raw -LiteralPath $latestPath | ConvertFrom-Json).session
}
$sessionDir = Join-Path $Base $Session
if (-not (Test-Path -LiteralPath $sessionDir)) { throw "Session folder not found: $sessionDir" }
Write-Host "Session: $sessionDir`n"

if ($Stats) {
    $summaryPath = Join-Path $sessionDir 'summary.json'
    if (-not (Test-Path -LiteralPath $summaryPath)) { throw 'No summary.json yet.' }
    $summary = Get-Content -Raw -LiteralPath $summaryPath | ConvertFrom-Json
    Write-Host ("{0:N0} cases, {1:N0} lookups`n" -f $summary.cases, $summary.repeats)
    foreach ($group in 'bySurface', 'byOutcome', 'byReason') {
        Write-Host "${group}:"
        $vals = Get-Prop $summary $group
        if ($null -ne $vals) {
            $vals.PSObject.Properties | Sort-Object -Property Value -Descending |
                ForEach-Object { Write-Host ("  {0,-24} {1,6:N0}" -f $_.Name, $_.Value) }
        }
        Write-Host ''
    }
    return
}

$indexPath = Join-Path $sessionDir 'index.jsonl'
if (-not (Test-Path -LiteralPath $indexPath)) { Write-Host 'No cases recorded for this session.'; return }

$rows = @(Get-Content -LiteralPath $indexPath | Where-Object { $_.Trim() -ne '' } |
    ForEach-Object { $_ | ConvertFrom-Json } | Where-Object {
        (-not $Surface -or (Get-Prop $_ 'surface') -eq $Surface) -and
        (-not $Reason -or (Get-Prop $_ 'reason') -eq $Reason) -and
        (-not $Outcome -or (Get-Prop $_ 'outcome') -eq $Outcome) -and
        (-not $Text -or ("$(Get-Prop $_ 'text')" -like "*$Text*"))
    })
if ($rows.Count -eq 0) { Write-Host 'No cases match.'; return }

Write-Host ("{0:N0} matching case(s), showing {1:N0}.`n" -f $rows.Count, [Math]::Min($Limit, $rows.Count))
$shown = @($rows | Select-Object -First $Limit)
$shown | Format-Table @{ N = 'Id'; E = { Get-Prop $_ 'id' } }, @{ N = 'Surface'; E = { Get-Prop $_ 'surface' } },
    @{ N = 'Outcome'; E = { Get-Prop $_ 'outcome' } }, @{ N = 'Reason'; E = { Get-Prop $_ 'reason' } },
    @{ N = 'Repeat'; E = { Get-Prop $_ 'repeat' } }, @{ N = 'Text'; E = { Get-Prop $_ 'text' } } -AutoSize
if (-not $Trace) { return }

foreach ($row in $shown) {
    $casePath = Join-Path (Join-Path $sessionDir 'cases') ((Get-Prop $row 'id') + '.json')
    if (-not (Test-Path -LiteralPath $casePath)) { Write-Host "Case file missing: $casePath"; continue }
    $case = Get-Content -Raw -LiteralPath $casePath | ConvertFrom-Json
    Write-Host ("`nCase {0}  {1}  {2}  {3}" -f $case.id, $case.surface, $case.outcome, (Get-Prop $case 'reason'))
    foreach ($step in $case.steps) {
        $d = Get-Prop $step 'detail'
        Write-Host ("  {0}: {1}{2}" -f $step.stage, $step.result, $(if ($d) { " — $d" } else { '' }))
    }
    foreach ($group in 'input', 'data') {
        $vals = Get-Prop $case $group
        if ($null -ne $vals) {
            foreach ($p in $vals.PSObject.Properties) { Write-Host ("  {0}.{1} = {2}" -f $group, $p.Name, $p.Value) }
        }
    }
}
