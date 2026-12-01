# Launch-GodotRedPenPlaytest.ps1 — One-click interactive Godot 4.7.2 QA Playtest launcher
# with built-in G25 Red-Pen Annotation UI ([F9] & [F12] -> artifacts/godot-factory/user-redpen-inbox).

param(
    [string]$Worktree = "",
    [string]$Seed = "wb-par-seed-1",
    [string]$Resolution = "1920x1080",
    [int]$Port = 8794,
    [switch]$StartInMenu
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Worktree)) {
    $integrated = 'A:\ZomberaTemp\wt-godot-agy'
    if (Test-Path -LiteralPath (Join-Path $integrated 'tools\godot-spike\project.godot')) {
        $ProjectDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
        if (-not (Test-Path -LiteralPath (Join-Path $ProjectDir 'scripts\Ui\GodotRedPenOverlay.cs'))) {
            $ProjectDir = Join-Path $integrated 'tools\godot-spike'
        }
    } else {
        $ProjectDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
    }
} else {
    $ProjectDir = Join-Path $Worktree 'tools\godot-spike'
}

$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
if (-not (Test-Path -LiteralPath $godot)) { throw "Godot 4.7.2 Mono executable not found: $godot" }

$inboxDir = 'A:\Zombera\artifacts\godot-factory\user-redpen-inbox'
if (-not (Test-Path -LiteralPath $inboxDir)) { New-Item -ItemType Directory -Force -Path $inboxDir | Out-Null }

$args = @(
    '--rendering-driver', 'd3d12',
    '--windowed', '--resolution', $Resolution,
    '--path', $ProjectDir,
    '--',
    '--bridge-port', "$Port",
    '--redpen-mode'
)
if (-not [string]::IsNullOrWhiteSpace($Seed)) { $args += @('--seed', $Seed) }
if (-not $StartInMenu) { $args += '--skip-menu' }

Write-Host ""
Write-Host "========================================================================" -ForegroundColor Red
Write-Host "  ZOMBERA GODOT 4.7.2 — INTERACTIVE RED-PEN QA PLAYTEST (G25)" -ForegroundColor White
Write-Host "========================================================================" -ForegroundColor Red
Write-Host ("  Project   : {0}" -f $ProjectDir) -ForegroundColor Gray
Write-Host ("  Seed      : {0}  |  Resolution: {1}  |  Bridge: :{2}" -f $Seed, $Resolution, $Port) -ForegroundColor Gray
Write-Host ("  QA Inbox  : {0}" -f $inboxDir) -ForegroundColor Yellow
Write-Host "------------------------------------------------------------------------" -ForegroundColor DarkGray
Write-Host "  [WASD]        Pan / Move            [RMB]         Look / RTS Move" -ForegroundColor Cyan
Write-Host "  [V]           Free-Cam / Follow     [B]           Base Build Mode" -ForegroundColor Cyan
Write-Host "  [F9] / [F12]  OPEN RED-PEN QA UI    [Ctrl+S]      Save Marked Issue" -ForegroundColor Green
Write-Host "  [F10]         Controls Reference    [F11]         Live FPS/Perf Strip" -ForegroundColor Cyan
Write-Host "  [Shift+F9]    Co-op Lobby           [Esc]         Cancel / Pause Menu" -ForegroundColor Cyan
Write-Host "------------------------------------------------------------------------" -ForegroundColor DarkGray
Write-Host "  After marking issues, triage & dispatch to AI lanes via:" -ForegroundColor Gray
Write-Host "  powershell -File tools\godot-spike\scripts\Triage-UserRedPenInbox.ps1" -ForegroundColor White
Write-Host "========================================================================" -ForegroundColor Red
Write-Host ""

& $godot @args
exit $LASTEXITCODE
