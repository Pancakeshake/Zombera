param(
    [int]$Seed = 1,
    [int]$Days = 7,
    [string]$City = '',
    [string]$Out = '',
    [switch]$Timing,
    [switch]$SelfTest,
    [switch]$Build
)

# Run-Sandbox.ps1 — run the offline sandbox without ever rebuilding inside the run.
#
# Builds go through Sandbox.Build.ps1: a build happens only when a compiled source (including the
# product sources linked from Assets) is newer than the built DLL, it is serialised by a named mutex,
# and the result is published as an immutable .build\v-... folder. The run itself is always
# `dotnet <dll>`, so concurrent runs never share a build output.
#
# Without -Out the run writes artifacts\offline-world\sandbox\out\seed-<n>\<runId>\, prints it as
# OUT=<path> on the last line, and leaves it behind for Clean-Sandbox.ps1 to prune later.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Sandbox.Build.ps1')

$dll = Get-SandboxDll -Force:$Build

if ($SelfTest) {
    & dotnet $dll '--selftest'
    exit $LASTEXITCODE
}

if (-not $Out) {
    $Out = New-SandboxRunDirectory -Seed $Seed
}
$Out = [System.IO.Path]::GetFullPath($Out)

$arguments = @('--seed', $Seed, '--days', $Days)
if ($City) { $arguments += @('--city', $City) }
$arguments += @('--out', $Out)
if ($Timing) { $arguments += '--timing' }

& dotnet $dll @arguments
$exitCode = $LASTEXITCODE
Write-Output ('OUT=' + $Out)
exit $exitCode
