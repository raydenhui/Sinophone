<#
.SYNOPSIS
    Runs the Sinophone two-mode component coverage evaluator or offline static audit.

.DESCRIPTION
    Builds and invokes tools/Sinophone.Coverage cross-platform (Windows, Linux, macOS).
    Use -AuditStatic for a zero-data offline contract check across all 41 components, or
    provide ixion raw SqPack data via -Data to measure Full Native (NativePage) and
    Compatible Native (InGameText) translation coverage.

.EXAMPLE
    pwsh -File scripts/Test-Coverage.ps1 -AuditStatic

.EXAMPLE
    pwsh -File scripts/Test-Coverage.ps1 -Variant tc -Mode both -Data /path/to/Sinophone
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$AuditStatic,

    [ValidateSet('both', 'page', 'in-game')]
    [string]$Mode = 'both',

    [string]$Data = '',

    [string]$FallbackData = '',

    [string]$EnCsv = '',

    [string]$Out = '',

    [ValidateSet('tc', 'cn')]
    [string]$Variant = 'tc',

    [ValidateSet('en', 'ja', 'de', 'fr')]
    [string]$Language = 'en',

    [string]$Gate = '',

    [string]$Baseline = '',

    [switch]$ListSheets,

    [ValidateSet('all', 'store', 'in-game', 'page')]
    [string]$ListSheetsScope = 'all',

    [switch]$Gaps,

    [switch]$DryRun,

    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$toolProject = Join-Path $repoRoot 'tools/Sinophone.Coverage/Sinophone.Coverage.csproj'
if (-not (Test-Path -LiteralPath $toolProject)) {
    throw "Coverage tool not found at $toolProject."
}

$offlineMode = $AuditStatic -or $ListSheets
if (-not $offlineMode) {
    if (-not $Data) {
        $appData = [Environment]::GetFolderPath('ApplicationData')
        if ($appData) {
            $Data = Join-Path $appData 'XIVLauncher/pluginConfigs/Sinophone'
        }
    }
    if (-not $Data -or -not (Test-Path -LiteralPath $Data)) {
        throw "Data folder not found: '$Data'. Pass -Data with native/raw/$Variant/sqpack, or use -AuditStatic."
    }

    $rawSqPack = Join-Path $Data "native/raw/$Variant/sqpack/ffxiv/0a0000.win32.index"
    $directSqPack = Join-Path $Data 'sqpack/ffxiv/0a0000.win32.index'
    if (-not (Test-Path -LiteralPath $rawSqPack) -and -not (Test-Path -LiteralPath $directSqPack)) {
        throw "No ixion raw data at $rawSqPack. Download data in the plugin once, pass -Data, or use -AuditStatic."
    }
}

$arguments = @()
if ($AuditStatic) {
    $arguments += '--audit-static'
    if ($Out) { $arguments += @('--out', $Out) }
}
elseif ($ListSheets) {
    $arguments += @('--list-sheets', $ListSheetsScope)
}
else {
    $arguments += @('--data', $Data, '--variant', $Variant, '--language', $Language, '--mode', $Mode)
    if ($FallbackData) { $arguments += @('--fallback-data', $FallbackData) }
    if ($EnCsv) { $arguments += @('--en', $EnCsv) }
    if ($Out) { $arguments += @('--out', $Out) }
    if ($Gate) { $arguments += @('--gate', $Gate) }
    if ($Baseline) { $arguments += @('--baseline', $Baseline) }
    if ($Gaps) { $arguments += '--gaps' }
    if ($DryRun) { $arguments += '--dry-run' }
}

$target = if ($AuditStatic) { if ($Out) { $Out } else { 'stdout' } }
          elseif ($ListSheets) { "sheets ($ListSheetsScope)" }
          elseif ($Out) { $Out }
          else { Join-Path $Data 'coverage' }

if (-not $PSCmdlet.ShouldProcess($target, 'Run Sinophone.Coverage')) {
    return
}

if (-not $NoBuild) {
    & dotnet build $toolProject -c Release -p:SkipDalamudPackager=true --nologo -v minimal
    if ($LASTEXITCODE -ne 0) {
        throw "Building Sinophone.Coverage failed with exit code $LASTEXITCODE."
    }
}

$dll = Join-Path $repoRoot 'tools/Sinophone.Coverage/bin/Release/Sinophone.Coverage.dll'
if (-not (Test-Path -LiteralPath $dll)) {
    $dll = Join-Path $repoRoot 'tools/Sinophone.Coverage/bin/x64/Release/Sinophone.Coverage.dll'
}
if (-not (Test-Path -LiteralPath $dll)) {
    throw "Built Sinophone.Coverage.dll not found. Re-run without -NoBuild."
}

& dotnet $dll @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Sinophone.Coverage failed with exit code $LASTEXITCODE."
}
