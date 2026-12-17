<#
.SYNOPSIS
    Runs the unit and integration tests.

.DESCRIPTION
    Runs dotnet test over the test solution filter (both Sinophone.Tests and
    Sinophone.IntegrationTests) by default. Skips DalamudPackager zipping so
    test runs stay fast without changing packages.lock.json.

    Tests use the checked-in fixture and run offline, so no FFXIV install is
    needed.

.PARAMETER Configuration
    Build configuration. Defaults to Release.

.PARAMETER Filter
    Optional xUnit filter, for example "FullyQualifiedName~MacroNormalizer".

.PARAMETER Suite
    Which test suite to run: All, Unit, or Integration. Defaults to All.

.PARAMETER NoBuild
    Skip building and run the already-built test assemblies.

.PARAMETER NoRestore
    Skip NuGet restore during build.

.EXAMPLE
    pwsh -File scripts/Test.ps1

.EXAMPLE
    pwsh -File scripts/Test.ps1 -Suite Unit -NoBuild -Filter "FullyQualifiedName~TranslationStore"
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$Filter = '',

    [ValidateSet('All', 'Unit', 'Integration')]
    [string]$Suite = 'All',

    [switch]$NoBuild,

    [switch]$NoRestore
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$target = switch ($Suite) {
    'Unit'        { Join-Path $repoRoot 'tests/Sinophone.Tests/Sinophone.Tests.csproj' }
    'Integration' { Join-Path $repoRoot 'tests/Sinophone.IntegrationTests/Sinophone.IntegrationTests.csproj' }
    default       { Join-Path $repoRoot 'tests/Sinophone.Tests.slnf' }
}

if (-not (Test-Path -LiteralPath $target)) {
    throw "Test target not found at $target"
}

$label = if ($Suite -eq 'All') { 'all' } else { $Suite.ToLowerInvariant() }
if ($Filter) {
    Write-Host "Running $label tests matching: $Filter"
} else {
    Write-Host "Running $label tests."
}

$arguments = @('test', $target, '-c', $Configuration)
if ($NoBuild) {
    $arguments += '--no-build'
} else {
    $arguments += '-p:SkipDalamudPackager=true'
    if ($NoRestore) {
        $arguments += '--no-restore'
    }
}
if ($Filter) {
    $arguments += @('--filter', $Filter)
}

& dotnet @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Tests failed with exit code $LASTEXITCODE."
}

Write-Host ''
Write-Host 'All tests passed.'
