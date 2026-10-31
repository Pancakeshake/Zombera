#requires -Version 5.1
<#
    Runs the shared offline lint on THIS worktree's changed files (the tool reads `git status` in
    -Root). This is a local copy of tools\offline\lint so every build/output write stays under
    tools\offline-specialities\; the original tool is untouched.

    Usage:
        powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-specialities\Run-Lint.ps1
#>
param(
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'lint\Lint.csproj'

dotnet build $project -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'lint tool build failed' }

dotnet run --project $project --no-build -- $Root
exit $LASTEXITCODE
