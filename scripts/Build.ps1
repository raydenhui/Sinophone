<#
.SYNOPSIS
    Builds the Sinophone solution.

.DESCRIPTION
    Builds Sinophone.sln in Release mode. Needs a local Dalamud install to resolve
    Dalamud.NET.Sdk; run scripts/Get-DalamudLib.ps1 if you do not have one.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER SkipArtifactCheck
    Retained for caller compatibility; translation data is downloaded from ixion at runtime.

.EXAMPLE
    pwsh -File scripts/Build.ps1

.EXAMPLE
    pwsh -File scripts/Build.ps1 -Configuration Debug
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [switch]$SkipArtifactCheck
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $repoRoot 'Sinophone.sln'

if (-not (Test-Path -LiteralPath $solution)) {
    throw "Solution not found at $solution"
}

Write-Host "Building $solution ($Configuration)..."
& dotnet build $solution -c $Configuration
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE."
}

Write-Host 'Build finished.'
