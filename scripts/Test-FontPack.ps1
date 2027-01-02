<#
.SYNOPSIS
    Checks that a font pack can draw CJK glyphs in every font slot.
.PARAMETER Path
    The .ttmp2 file or extracted pack folder to check.
.PARAMETER DalamudHome
    Optional folder holding Dalamud's assemblies. Falls back to DALAMUD_HOME or XIVLauncher defaults.
.EXAMPLE
    pwsh -File scripts/Test-FontPack.ps1 -Path ./SinophoneCJK.ttmp2
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [string]$DalamudHome = $env:DALAMUD_HOME
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $Path)) { throw "Font pack not found: $Path" }

if ([string]::IsNullOrWhiteSpace($DalamudHome)) {
    $candidates = @()
    if ($IsWindows -and $env:APPDATA) { $candidates += Join-Path $env:APPDATA 'XIVLauncher/addon/Hooks/dev' }
    if ($IsLinux -and $HOME) { $candidates += Join-Path $HOME '.xlcore/dalamud/Hooks/dev' }
    if ($IsMacOS -and $HOME) { $candidates += Join-Path $HOME 'Library/Application Support/XIV on Mac/dalamud/Hooks/dev' }
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Container) { $DalamudHome = $candidate; break }
    }
}
if ([string]::IsNullOrWhiteSpace($DalamudHome) -or -not (Test-Path -LiteralPath $DalamudHome -PathType Container)) {
    throw 'Set DALAMUD_HOME to the Dalamud assembly folder, or pass -DalamudHome.'
}

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { throw 'dotnet was not found. Install the .NET 10 SDK.' }

$project = Join-Path (Split-Path -Parent $PSScriptRoot) 'tools/Sinophone.FontPackCheck/Sinophone.FontPackCheck.csproj'
$env:DALAMUD_HOME = $DalamudHome
& $dotnet.Source run --project $project -c Release -- $Path
exit $LASTEXITCODE