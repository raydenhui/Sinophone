<#
.SYNOPSIS
    Builds the Sinophone solution.
.PARAMETER Configuration
    Build configuration. Defaults to Release.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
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
