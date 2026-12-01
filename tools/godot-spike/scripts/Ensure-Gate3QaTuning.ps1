<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch QA capture tuner (EXP-036).
  Applied ONLY on the ephemeral godot/integrated-gate3 merge branch right after merging Track A
  (never modifies wt-godot-claude or Track A branch history):
    1. GodotBenchmarkRunner.cs: lower non-teleport SettleFrames (60 -> 20, teleport 60 -> 40,
       StableWindow 24 -> 16) while keeping 120 BenchmarkFrames untouched, and call
       _host.FlushPendingPngSaves() before WriteTelemetry() so all async atomic PNGs land first.
    2. GodotQaShotPlan.cs: capture 08-night-horde-260 right after 05-combat-action (same street
       coords, zero teleport) before 06-golden-hour & 07-storm-rain so its Codex review overlaps
       ~5s earlier (WriteTelemetry still sorts stats 01..08).
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WorktreeDir,
    [switch]$NoCommit
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$changed = New-Object System.Collections.ArrayList

$runnerRel = 'tools/godot-spike/scripts/Qa/GodotBenchmarkRunner.cs'
$runnerFull = Join-Path $WorktreeDir ($runnerRel -replace '/', '\')
if (Test-Path -LiteralPath $runnerFull) {
    $raw = [System.IO.File]::ReadAllText($runnerFull)
    $norm = $raw.Replace("`r`n", "`n")
    $orig = $norm

    if ($norm -notmatch 'NonTeleportSettleFrames') {
        $norm = $norm.Replace(
            'private const int SettleFrames = 60;          // minimum settle before the stability gate',
            'private const int TeleportSettleFrames = 40;  // settle after map-jump shots (03, 01)' + "`n        " + 'private const int NonTeleportSettleFrames = 20; // settle for same-cluster shots (02,04,05,08,06,07)'
        )
        $norm = $norm.Replace(
            'private const int StableWindow = 24;          // frames checked for GPU-time stability',
            'private const int StableWindow = 16;          // frames checked for GPU-time stability'
        )
        $norm = $norm.Replace(
            'if (_phaseFrame >= MaxSettleFrames || (_phaseFrame >= SettleFrames && !StreamingBusy() && GpuStable()))',
            'var minSettle = (_shotIndex < 2 || _shots[_shotIndex].ExtraZombies >= 100) ? TeleportSettleFrames : NonTeleportSettleFrames;' + "`n                    " + 'if (_phaseFrame >= MaxSettleFrames || (_phaseFrame >= minSettle && !StreamingBusy() && GpuStable()))'
        )
    }
    if ($norm -notmatch 'FlushPendingPngSaves\(\)') {
        $norm = $norm.Replace(
            "            _phase = Phase.Done;`n            WriteTelemetry();",
            "            _phase = Phase.Done;`n            _host.FlushPendingPngSaves();`n            WriteTelemetry();"
        )
    }

    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($runnerFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($runnerRel)
    }
}

$planRel = 'tools/godot-spike/scripts/Qa/GodotQaShotPlan.cs'
$planFull = Join-Path $WorktreeDir ($planRel -replace '/', '\')
if (Test-Path -LiteralPath $planFull) {
    $rawP = [System.IO.File]::ReadAllText($planFull)
    $normP = $rawP.Replace("`r`n", "`n")
    $origP = $normP
    $oldOrder = @(
        '                new GodotQaShot("05-combat-action", street.X, street.Y, 118f, 24f, 13f, 15f, WeatherPreset.Overcast, 24, "combat", -1),',
        '                new GodotQaShot("06-golden-hour", t.X, t.Y, 250f, 16f, 200f, 17.33f, WeatherPreset.Clear, 0, "", -1),',
        '                new GodotQaShot("07-storm-rain", t.X, t.Y, 300f, 18f, 110f, 14f, WeatherPreset.Storm, 0, "", -1),',
        '                new GodotQaShot("08-night-horde-260", street.X, street.Y, 200f, 32f, 34f, 22.5f, WeatherPreset.Clear, 260, "", -1),'
    ) -join "`n"
    $newOrder = @(
        '                new GodotQaShot("05-combat-action", street.X, street.Y, 118f, 24f, 13f, 15f, WeatherPreset.Overcast, 24, "combat", -1),',
        '                new GodotQaShot("08-night-horde-260", street.X, street.Y, 200f, 32f, 34f, 22.5f, WeatherPreset.Clear, 260, "", -1),',
        '                new GodotQaShot("06-golden-hour", t.X, t.Y, 250f, 16f, 200f, 17.33f, WeatherPreset.Clear, 0, "", -1),',
        '                new GodotQaShot("07-storm-rain", t.X, t.Y, 300f, 18f, 110f, 14f, WeatherPreset.Storm, 0, "", -1),'
    ) -join "`n"
    if ($normP.Contains($oldOrder)) {
        $normP = $normP.Replace($oldOrder, $newOrder)
        [System.IO.File]::WriteAllText($planFull, $normP.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($planRel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-036 non-teleport settle=20, async PNG flush & early 08-night shot' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
} | ConvertTo-Json -Compress
