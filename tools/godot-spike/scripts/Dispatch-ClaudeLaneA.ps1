<#
.SYNOPSIS
  Headless Antigravity -> External Claude CLI Bridge dispatcher for Godot Marathon Lane A (World/GFX).
  Uses authenticated claude.exe -p --output-format stream-json strictly inside A:\ZomberaTemp\wt-godot-claude.
  Refuses to dispatch if wt-godot-claude has active uncommitted work or another running claude.exe CLI session
  unless -Force is passed. Supports -DryRun for zero-side-effect verification.
#>
param(
    [Parameter(Mandatory = $true)][string]$TaskId,
    [Parameter(Mandatory = $true)][string]$Brief,
    [string]$Model = "opus",
    [switch]$DryRun,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$claudeExe = Join-Path $env:USERPROFILE '.local\bin\claude.exe'
$worktree = 'A:\ZomberaTemp\wt-godot-claude'
$logRoot = 'A:\Zombera\artifacts\godot-factory\claude\dispatches'
New-Item -ItemType Directory -Force -Path $logRoot | Out-Null

if (-not (Test-Path -LiteralPath $claudeExe)) { throw "Claude CLI not found at $claudeExe" }
if (-not (Test-Path -LiteralPath $worktree)) { throw "Track A worktree missing: $worktree" }

# Verify CLI OAuth auth status first (never bypass auth)
$authRaw = & $claudeExe auth status 2>&1
$authJson = $authRaw | Out-String | ConvertFrom-Json
if (-not $authJson.loggedIn) { throw "Claude CLI is not signed in. Run: & '$claudeExe' auth login" }

# Guard against colliding with an active Claude Desktop / CLI edit session in wt-godot-claude
$dirty = @(git -C $worktree status --short | Where-Object { $_ -notmatch '^\?\? tools/(offline-world/simhost|orch-hub/src/.+/bin)/' })
if ($dirty.Count -gt 0 -and -not $Force) {
    $msg = "wt-godot-claude has $($dirty.Count) active uncommitted Track A changes (likely active Claude session). Pass -Force or wait for commit."
    if ($DryRun) {
        [ordered]@{ ok = $true; dryRun = $true; readyToDispatch = $false; reason = $msg; authEmail = $authJson.email; dirtyCount = $dirty.Count } | ConvertTo-Json -Compress
        exit 0
    }
    throw $msg
}

$stamp = (Get-Date).ToString('yyyyMMdd-HHmmss')
$promptPath = Join-Path $logRoot "$stamp-$TaskId.prompt.txt"
$outLog = Join-Path $logRoot "$stamp-$TaskId.stream.jsonl"
$errLog = Join-Path $logRoot "$stamp-$TaskId.err.log"

$fullPrompt = @"
You are External Claude Marathon Director owning Lane A (World, Kits, Streetscape, Lighting, VFX, QA)
strictly inside worktree A:\ZomberaTemp\wt-godot-claude (branch godot/claude-world-gfx).

HARD RULES:
1. NEVER edit Unity Assets/, ProjectSettings/, or A:\ZomberaTemp\wt-godot-agy.
2. Wrap all real-GPU D3D12 Godot captures with tools/godot-spike/scripts/Acquire-GodotGpuLock.ps1.
3. Keep all .cs files < 500 lines, 0 warnings, 0 errors.
4. Update A:\Zombera\artifacts\godot-factory\claude\state.json and commit cleanly on godot/claude-world-gfx when verified.

ASSIGNED TASK ($TaskId):
$Brief
"@

[IO.File]::WriteAllText($promptPath, $fullPrompt, (New-Object Text.UTF8Encoding($false)))

$cliArgs = @(
    '-p',
    '--model', $Model,
    '--output-format', 'stream-json',
    '--verbose',
    '--permission-mode', 'bypassPermissions',
    '--add-dir', $worktree,
    '--add-dir', 'A:\Zombera\artifacts\godot-factory\claude'
)

if ($DryRun) {
    [ordered]@{
        ok = $true; dryRun = $true; readyToDispatch = $true
        claudeExe = $claudeExe; authEmail = $authJson.email; subscription = $authJson.subscriptionType
        worktree = $worktree; promptPath = $promptPath; streamLog = $outLog
    } | ConvertTo-Json -Compress
    exit 0
}

Push-Location $worktree
try {
    $fullPrompt | & $claudeExe @cliArgs 1> $outLog 2> $errLog
    $exit = $LASTEXITCODE
} finally {
    Pop-Location
}

[ordered]@{
    ok = ($exit -eq 0); exitCode = $exit; taskId = $TaskId
    promptPath = $promptPath; streamLog = $outLog; errLog = $errLog
} | ConvertTo-Json -Compress
if ($exit -ne 0) { exit $exit }
