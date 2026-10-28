param(
    # UMA-zombies worktree by default ($PSScriptRoot-relative); pass -Root for another checkout.
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
)

# Re-runnable single command:
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\lint\run-lint.ps1
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Lint.csproj'

dotnet build $project -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'lint tool build failed' }

dotnet run --project $project --no-build -- $Root
exit $LASTEXITCODE
