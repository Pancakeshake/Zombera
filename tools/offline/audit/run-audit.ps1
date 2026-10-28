param(
    # UMA-zombies worktree by default ($PSScriptRoot-relative); pass -Root for another checkout.
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path,
    [switch]$Baseline
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'SpawnGuardAudit.csproj'

dotnet build $project -v q --nologo
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

dotnet run --project $project --no-build -- --root $Root --label live --json (Join-Path $PSScriptRoot 'live.json')
if ($LASTEXITCODE -ne 0) { throw 'live run failed' }

if (-not $Baseline) { return }

# Baseline self-test: HEAD inside tools/offline/audit/baseline (generated, not source).
$baselineRoot = Join-Path $PSScriptRoot 'baseline'
$dest = Join-Path $baselineRoot 'HEAD'
$zip = Join-Path $baselineRoot 'head.zip'
New-Item -ItemType Directory -Force -Path $baselineRoot | Out-Null
if (Test-Path $dest) { Remove-Item -Recurse -Force $dest }

git -C $Root archive --format=zip -o $zip HEAD Assets/01_Game Assets/Editor
if ($LASTEXITCODE -ne 0) { throw 'git archive HEAD failed' }
Expand-Archive -Path $zip -DestinationPath $dest
Remove-Item $zip

dotnet run --project $project --no-build -- --root $dest --label baseline --json (Join-Path $PSScriptRoot 'baseline.json')
if ($LASTEXITCODE -ne 0) { throw 'baseline run failed' }
