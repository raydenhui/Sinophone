<#
.SYNOPSIS
    Checks that a font pack can draw CJK glyphs in every font slot.

.DESCRIPTION
    Reads a .ttmp2 pack or an extracted folder, lists its font tables, and flags any table
    too small to hold CJK glyphs. A pack with small decorative tables leaves window titles,
    tabs, or numbers as the missing-glyph mark even when dialogue renders.

    The check uses the same extractor as the plugin, so a pack it accepts is one the plugin
    can import.

.PARAMETER Path
    The .ttmp2 file or extracted pack folder to check.

.PARAMETER DalamudHome
    Folder that holds Dalamud's assemblies. Defaults to the DALAMUD_HOME environment variable.

.EXAMPLE
    pwsh -File scripts/Test-FontPack.ps1 -Path ./SinophoneCJK-SC.ttmp2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$DalamudHome = $env:DALAMUD_HOME
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Path)) {
    throw "Font pack not found: $Path"
}
if ([string]::IsNullOrWhiteSpace($DalamudHome) -or -not (Test-Path -LiteralPath $DalamudHome -PathType Container)) {
    throw "Set DALAMUD_HOME to the Dalamud assembly folder, or pass -DalamudHome."
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    throw "dotnet was not found. Install the .NET 10 SDK or run this from a developer shell."
}

$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'tools/Sinophone.FontPackCheck/Sinophone.FontPackCheck.csproj'
$env:DALAMUD_HOME = $DalamudHome

& $dotnet.Source run --project $project -c Release -- $Path
exit $LASTEXITCODE