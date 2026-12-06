<#
.SYNOPSIS
    Measures how much of each component's text the plugin can translate, against the real data.

.DESCRIPTION
    Runs the coverage tool: it enumerates every English string a component can show, resolves each
    one through that component's own code, and writes coverage.md and coverage.json. The English
    text comes from the xivapi/ffxiv-datamining CSVs, which are downloaded once and reused.

    This is an evaluation run, not a build gate. It needs the downloaded translation artifacts and
    a few minutes on the first run; scripts/Test.ps1 stays offline and fast.

.PARAMETER Data
    Folder holding the installed ixion raw data (<Data>/native/raw/<variant>/sqpack).
    Defaults to the plugin config folder, which is where the running plugin keeps it.

.PARAMETER EnCsv
    Folder for the dump CSVs of the measured client language. Defaults to <Data>/<language>-csv.

.PARAMETER Language
    Client language to measure: en, ja, de, or fr. Script lines are still keyed on the English
    dump, so a run in another language measures only the sheet surfaces by that language's text.

.PARAMETER Out
    Report folder. Defaults to <Data>/coverage.

.PARAMETER Variant
    Which artifact to measure: tc or cn.

.PARAMETER Gate
    A baseline written by -Baseline. The run then exits 1 when a component translates fewer cases
    than that baseline.

.PARAMETER Baseline
    Write the per-component totals to this file, which is what -Gate compares later.

.PARAMETER Gaps
    Write gaps.md and gaps.json for every English row with no CN/TC text, then stop. This is
    the data-gap report for issue #253.

.EXAMPLE
    pwsh -File scripts/Test-Coverage.ps1

.EXAMPLE
    pwsh -File scripts/Test-Coverage.ps1 -Variant cn -Out C:\tmp\coverage-cn

.EXAMPLE
    pwsh -File scripts/Test-Coverage.ps1 -Gaps -Variant tc

.EXAMPLE
    pwsh -File scripts/Test-Coverage.ps1 -Language ja
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$Data = (Join-Path $env:APPDATA 'XIVLauncher/pluginConfigs/Sinophone'),

    [string]$EnCsv = '',

    [string]$Out = '',

    [ValidateSet('tc', 'cn')]
    [string]$Variant = 'tc',

    [ValidateSet('en', 'ja', 'de', 'fr')]
    [string]$Language = 'en',

    [string]$Gate = '',

    [string]$Baseline = '',

    [switch]$ListSheets,

    [switch]$Gaps
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$toolProject = Join-Path $repoRoot 'tools/Sinophone.Coverage/Sinophone.Coverage.csproj'

if (-not (Test-Path -LiteralPath $toolProject)) {
    throw "Coverage tool not found at $toolProject."
}

if (-not $ListSheets) {
    if (-not (Test-Path -LiteralPath $Data)) {
        throw "Data folder not found: $Data. Pass -Data with the folder holding native/raw/$Variant/sqpack."
    }

    $rawSqPack = Join-Path $Data "native/raw/$Variant/sqpack/ffxiv/0a0000.win32.index"
    $directSqPack = Join-Path $Data 'sqpack/ffxiv/0a0000.win32.index'
    if (-not (Test-Path -LiteralPath $rawSqPack) -and -not (Test-Path -LiteralPath $directSqPack)) {
        throw "No ixion raw data at $rawSqPack. Download data in the plugin once, or pass -Data."
    }
}

$arguments = @(
    'run', '--project', $toolProject, '--',
    '--data', $Data, '--variant', $Variant, '--language', $Language
)

if ($EnCsv -ne '') { $arguments += @('--en', $EnCsv) }
if ($Out -ne '') { $arguments += @('--out', $Out) }
if ($Gate -ne '') { $arguments += @('--gate', $Gate) }
if ($Baseline -ne '') { $arguments += @('--baseline', $Baseline) }
if ($ListSheets) { $arguments += '--list-sheets' }
if ($Gaps) { $arguments += '--gaps' }

$reportFolder = if ($Out -ne '') { $Out } else { Join-Path $Data 'coverage' }

if (-not $PSCmdlet.ShouldProcess($reportFolder, "Measure $Variant coverage")) {
    return
}

Push-Location $repoRoot
try {
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "The coverage run failed with exit code $LASTEXITCODE."
    }
}
finally {
    Pop-Location
}

Write-Host ""
Write-Host "Report written to $reportFolder"
