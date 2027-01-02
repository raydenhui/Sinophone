<#
.SYNOPSIS
    Builds the plugin and links it into a Dalamud dev plugin folder.
.DESCRIPTION
    Builds Sinophone and creates a directory junction in the Dalamud dev plugin folder.
    Pass -NoBuild to link an existing build output.
.PARAMETER DevPluginPath
    Dalamud dev plugin folder (from /xlsettings -> Experimental -> Dev Plugin Locations).
.PARAMETER Configuration
    Build configuration. Defaults to Debug.
.PARAMETER NoBuild
    Skip the build and link the existing output.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$DevPluginPath,
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug',
    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$pluginDir = Join-Path $repoRoot 'src/Sinophone'
$linkPath = Join-Path $DevPluginPath 'Sinophone'

if (-not (Test-Path -LiteralPath $DevPluginPath -PathType Container)) {
    throw "Dev plugin folder not found: $DevPluginPath."
}

if (-not $NoBuild -and $PSCmdlet.ShouldProcess($repoRoot, "Build Sinophone ($Configuration)")) {
    try {
        & (Join-Path $PSScriptRoot 'Build.ps1') -Configuration $Configuration
    }
    catch {
        if (Get-Process -Name 'ffxiv_dx11', 'ffxiv' -ErrorAction SilentlyContinue) {
            Write-Warning 'Game is running; if a file was locked, unload or close it, or pass -NoBuild.'
        }
        throw
    }
}

$binDir = Join-Path $pluginDir "bin/$Configuration"
$dll = Get-ChildItem -LiteralPath $binDir -Recurse -Filter 'Sinophone.dll' -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1

if (-not $dll) {
    if ($WhatIfPreference) {
        Write-Host "What if: link $linkPath to the Sinophone build output"
        return
    }
    throw "Sinophone.dll was not found under $binDir. Build first or check -Configuration."
}

$target = $dll.Directory.FullName
Write-Host "Plugin output: $target"
$existing = Get-Item -LiteralPath $linkPath -Force -ErrorAction SilentlyContinue

if ($null -ne $existing) {
    if ($existing.LinkType -ne 'Junction') {
        throw "$linkPath already exists and is not a junction."
    }
    $existingTarget = @($existing.Target)[0]
    if ($existingTarget -ne $target) {
        throw "$linkPath points to $existingTarget, not $target. Remove it with: cmd /c rmdir `"$linkPath`""
    }
    Write-Host "Dev plugin already linked to $target"
}
elseif ($PSCmdlet.ShouldProcess($linkPath, "Create a junction to $target")) {
    New-Item -ItemType Junction -Path $linkPath -Target $target | Out-Null
    Write-Host "Linked $linkPath -> $target"
}

Write-Host ''
Write-Host 'Dalamud reloads the dev plugin automatically after DLL changes (500 ms debounce). Run /sinophone after reload.'
