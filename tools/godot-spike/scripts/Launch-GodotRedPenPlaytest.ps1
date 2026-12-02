# Launch-GodotRedPenPlaytest.ps1 — One-click interactive Godot 4.7.2 QA Playtest launcher
# with built-in G25 Red-Pen Annotation UI ([F9] & [F12] -> artifacts/godot-factory/user-redpen-inbox).

param(
    [string]$Worktree = "",
    [string]$Seed = "wb-par-seed-1",
    [string]$Resolution = "1920x1080",
    [int]$Port = 8794,
    [switch]$StartInMenu,
    [switch]$Windowed,
    [switch]$Mute,
    [switch]$Detached,
    [switch]$DryRun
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

$godotBin = if ($Detached) { 'Godot_v4.7.2-stable_mono_win64.exe' } else { 'Godot_v4.7.2-stable_mono_win64_console.exe' }
$godot = Join-Path $env:LOCALAPPDATA "Programs\Godot\Godot_v4.7.2-stable_mono_win64\$godotBin"
if (-not (Test-Path -LiteralPath $godot)) {
    $godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
}
if (-not (Test-Path -LiteralPath $godot)) { throw "Godot 4.7.2 Mono executable not found: $godot" }

$inboxDir = 'A:\Zombera\artifacts\godot-factory\user-redpen-inbox'
if (-not (Test-Path -LiteralPath $inboxDir)) { New-Item -ItemType Directory -Force -Path $inboxDir | Out-Null }

$args = @('--rendering-driver', 'd3d12')
if ($Mute) { $args += @('--audio-driver', 'Dummy') }
if ($Windowed) {
    $args += @('--windowed', '--resolution', $Resolution)
} else {
    $args += '--fullscreen'
}
$args += @(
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
$displayLabel = if ($Windowed) { "Windowed $Resolution" } else { 'Fullscreen' }
Write-Host ("  Seed      : {0}  |  Display: {1}  |  Bridge: :{2}" -f $Seed, $displayLabel, $Port) -ForegroundColor Gray
Write-Host ("  QA Inbox  : {0}" -f $inboxDir) -ForegroundColor Yellow
Write-Host "------------------------------------------------------------------------" -ForegroundColor DarkGray
Write-Host "  [WASD]        Pan / Move            [RMB]         Look / RTS Move" -ForegroundColor Cyan
Write-Host "  [V]           3RD / 1ST / RTS Cam   [B]           Base Build Mode" -ForegroundColor Cyan
Write-Host "  [F9] / [F12]  OPEN RED-PEN QA UI    [F8]          Record 8s Video Clip" -ForegroundColor Green
Write-Host "  [Ctrl+S]      Save Marked Issue     [Esc]         Cancel / Pause Menu" -ForegroundColor Cyan
Write-Host "------------------------------------------------------------------------" -ForegroundColor DarkGray
Write-Host "  After marking issues, triage & dispatch to AI lanes via:" -ForegroundColor Gray
Write-Host "  powershell -File tools\godot-spike\scripts\Triage-UserRedPenInbox.ps1" -ForegroundColor White
Write-Host "========================================================================" -ForegroundColor Red
Write-Host ""

if ($Detached) {
    $quotedArgs = ($args | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $shimDir = if (Test-Path -LiteralPath 'A:\ZomberaTemp') { 'A:\ZomberaTemp' } else { $env:TEMP }
    $cmdPath = Join-Path $shimDir "Launch-ZomberaRedPen_$Port.cmd"
    $vbsPath = Join-Path $shimDir "Launch-ZomberaRedPen_$Port.vbs"
    $cmdBody = "@echo off`r`ncd /d `"$ProjectDir`"`r`nstart `"`" `"$godot`" $quotedArgs`r`n"
    $vbsBody = "CreateObject(`"WScript.Shell`").Run `"cmd /c `"`"$cmdPath`"`"`", 0, False`r`n"
    [System.IO.File]::WriteAllText($cmdPath, $cmdBody, [System.Text.Encoding]::ASCII)
    [System.IO.File]::WriteAllText($vbsPath, $vbsBody, [System.Text.Encoding]::ASCII)

    $trCmd = "wscript.exe `"$vbsPath`""
    if ($DryRun) {
        [ordered]@{
            ok = $true; dryRun = $true; detached = $true; port = $Port
            cmdPath = $cmdPath; vbsPath = $vbsPath; schtasksTr = $trCmd; trLen = $trCmd.Length
        } | ConvertTo-Json -Compress
        exit 0
    }

    $tn = "ZomberaGodotRedPenPlaytest_$Port"
    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    & schtasks /Delete /TN $tn /F 2>$null | Out-Null
    & schtasks /Create /TN $tn /TR $trCmd /SC ONCE /ST 23:59 /IT /F 2>&1 | Out-Null
    if ($LASTEXITCODE -eq 0) {
        & schtasks /Run /TN $tn 2>&1 | Out-Null
        Start-Sleep -Milliseconds 1200
        & schtasks /Delete /TN $tn /F 2>$null | Out-Null
        $ErrorActionPreference = $prevEap
        Write-Host "[LAUNCHED_INTERACTIVE] Zombera Godot 4.7.2 Red-Pen Playtest started on desktop (bridge :$Port, shim=$vbsPath)." -ForegroundColor Green
        exit 0
    }
    $ErrorActionPreference = $prevEap
    Start-Process -FilePath 'wscript.exe' -ArgumentList "`"$vbsPath`"" -WorkingDirectory $ProjectDir
    Write-Host "[LAUNCHED] Zombera Godot 4.7.2 Red-Pen Playtest started via VBS shim (bridge :$Port)." -ForegroundColor Green
    exit 0
}

if ($DryRun) {
    [ordered]@{ ok = $true; dryRun = $true; detached = $false; port = $Port; godot = $godot; projectDir = $ProjectDir } | ConvertTo-Json -Compress
    exit 0
}

& $godot @args
exit $LASTEXITCODE
