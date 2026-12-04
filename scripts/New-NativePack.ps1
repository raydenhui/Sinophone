<#
.SYNOPSIS
    Builds the CN and TC native page packs from the datamining CSV dumps.

.DESCRIPTION
    Runs Sinophone.DataPrep --native for each variant and writes
    Sinophone.native.cn.json.gz and Sinophone.native.tc.json.gz.

    The packs are large and are not embedded in the plugin. Copy them into the
    plugin config folder under native/, or point the development probe at the
    folder.

    The sheet list is explicit. Phase A has only checked a few sheets; see
    docs/native-ui-alpha.md before adding one.

.PARAMETER CnSource
    Folder holding the Simplified Chinese CSVs.

.PARAMETER TcSource
    Folder holding the Traditional Chinese CSVs.

.PARAMETER Sheets
    Sheet names to include, for example DefaultTalk. Use -Preset alpha for the full list.

.PARAMETER Preset
    Sheet preset. "alpha" builds the static sheets. "talk" also builds every script page
    under the quest, custom, cutscene, and other script folders.

.PARAMETER OutputDirectory
    Folder that receives the two pack files.

.PARAMETER GameVersion
    Optional patch label recorded in the packs. Defaults to "unknown".

.EXAMPLE
    pwsh -File scripts/New-NativePack.ps1 -CnSource C:\ffxiv-datamining-cn -TcSource C:\ffxiv-datamining-tc -Preset alpha -OutputDirectory C:\SinophoneNative -GameVersion 7.5
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)]
    [string]$CnSource,

    [Parameter(Mandatory)]
    [string]$TcSource,

    [string[]]$Sheets = @(),

    [string]$Preset = '',

    [Parameter(Mandatory)]
    [string]$OutputDirectory,

    [string]$GameVersion = 'unknown'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$toolProject = Join-Path $repoRoot 'tools/Sinophone.DataPrep'

foreach ($source in @($CnSource, $TcSource)) {
    if (-not (Test-Path -LiteralPath $source)) {
        throw "Source folder not found: $source"
    }

    if ($Preset.Length -eq 0) {
        foreach ($sheet in $Sheets) {
            $csv = Join-Path $source "$sheet.csv"
            if (-not (Test-Path -LiteralPath $csv)) {
                throw "CSV not found: $csv"
            }
        }
    }
}

if ($Sheets.Count -eq 0 -and $Preset.Length -eq 0) {
    throw "Pass -Sheets or -Preset."
}

if ($Preset.Length -gt 0 -and $Preset -notin @('alpha', 'talk')) {
    throw "Unknown preset: $Preset"
}

if (-not (Test-Path -LiteralPath (Join-Path $toolProject 'Sinophone.DataPrep.csproj'))) {
    throw "DataPrep project not found at $toolProject"
}

if (-not $PSCmdlet.ShouldProcess($OutputDirectory, 'Build CN and TC native packs')) {
    return
}

New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$sheetList = $Sheets -join ','

$targets = @(
    @{ Language = 'CN'; Source = $CnSource; Output = 'Sinophone.native.cn.json.gz' }
    @{ Language = 'TC'; Source = $TcSource; Output = 'Sinophone.native.tc.json.gz' }
)

foreach ($target in $targets) {
    $outputPath = Join-Path $OutputDirectory $target.Output
    Write-Host ""
    Write-Host "Building $($target.Language) native pack -> $outputPath"

    $selection = if ($Preset.Length -gt 0) {
        @('--native-preset', $Preset)
    }
    else {
        @('--native-sheets', $sheetList)
    }

    & dotnet run --project $toolProject --configuration Release -- `
        --native --source $target.Source --language $target.Language `
        @selection --game-version $GameVersion --output $outputPath
    if ($LASTEXITCODE -ne 0) {
        throw "DataPrep failed for $($target.Language) with exit code $LASTEXITCODE."
    }

    if (-not (Test-Path -LiteralPath $outputPath)) {
        throw "DataPrep reported success but $outputPath does not exist."
    }
}

Write-Host ""
Write-Host "Done. Native packs are in $OutputDirectory"
