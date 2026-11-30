<#
.SYNOPSIS
  Track A red-pen visual critic: sends a QA round's PNGs + telemetry.json to Codex (gpt-6.2-astra)
  and writes A:\Zombera\artifacts\godot-factory\claude\round-NN\critique.json. Codex only reviews.
#>
param(
    [int]$Round = 0,
    [string]$Model = 'gpt-6.2-astra',
    [ValidateSet('low', 'medium', 'high')][string]$Effort = 'high',
    [int]$Gate = 1,
    [string]$RoundDir = ''
)
$ErrorActionPreference = 'Stop'
$factory = 'A:\Zombera\artifacts\godot-factory\claude'
$schemaPath = Join-Path $PSScriptRoot 'Qa\codex-godot-critic-schema.json'

if ($Round -le 0) {
    $Round = Get-ChildItem -LiteralPath $factory -Directory -Filter 'round-*' |
        ForEach-Object { [int]($_.Name -replace '^round-', '') } | Sort-Object -Descending | Select-Object -First 1
}
$roundDir = if ($RoundDir) { $RoundDir } else { Join-Path $factory ('round-{0:D2}' -f $Round) }
$images = @(Get-ChildItem -LiteralPath $roundDir -Filter '*.png' -File | Sort-Object Name)
if ($images.Count -eq 0) { throw "No PNGs in $roundDir" }

# The Codex bin\<hash> folder changes on every Codex update: take the newest, never a pinned hash.
$codex = Get-ChildItem (Join-Path $env:LOCALAPPDATA 'OpenAI\Codex\bin\*\codex.exe') -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $codex) { $codex = (Get-Command codex -ErrorAction Stop).Source }

$telemetryPath = Join-Path $roundDir 'telemetry.json'
$telemetry = if (Test-Path -LiteralPath $telemetryPath) { Get-Content -LiteralPath $telemetryPath -Raw } else { '{}' }
$passScore = if ($Gate -ge 3) { 85 } else { 70 }
$manifest = ($images | ForEach-Object { "- $($_.Name)" }) -join "`n"

$prompt = @"
You are an independent, strict visual QA critic for Zombera, a zombie-survival open world being ported
to Godot 4.7.2 Forward+ (D3D12, RX 6800 XT, 2560x1440). Judge it against a shipped AAA Unity URP game.
Inspect EVERY attached screenshot. Each file name says what the shot is meant to show:
01 day overview, 02 street close-up, 03 commercial car park, 04 interior cutaway (roof cut away to show
a floor), 05 combat action, 06 golden hour, 07 storm rain, 08 night with a 260-zombie horde.

Hunt for real, fixable defects: terrain/road seams, floating or buried buildings, z-fighting, missing or
repeated buildings, empty streets, shadow acne or peter-panning, blown or crushed exposure, flat lighting,
missing fog/rain/night lights, placeholder boxes or capsules, missing actors, a shot that fails its purpose.
Lane a-* is Track A (world, buildings, lighting, rendering); lane b-* is Track B (actors, combat, interiors, UI).

RULES:
1. Return ONLY JSON matching the schema.
2. `image` is the exact file name. `bboxNorm1000` is [x1,y1,x2,y2] in 0..1000 tightly around the defect.
3. Report the 8-14 highest-impact real defects. Do not invent defects in clean images.
4. Score each shot 0-100 in shotScores, and the whole round in overallScore.
5. readyForGate is true only with 0 critical defects and overallScore >= $passScore.

## Attached screenshots (in attachment order)
$manifest

## Telemetry
``````json
$telemetry
``````
"@

$critiquePath = Join-Path $roundDir 'critique.json'
[IO.File]::WriteAllText((Join-Path $roundDir 'critic-prompt.txt'), $prompt, (New-Object Text.UTF8Encoding($false)))
$codexArgs = @('exec', '--skip-git-repo-check', '--ephemeral', '-C', $roundDir, '-s', 'read-only',
    '-c', 'approval_policy=never', '-c', "model_reasoning_effort=$Effort", '-m', $Model,
    '--output-schema', $schemaPath, '-o', $critiquePath)
foreach ($img in $images) { $codexArgs += @('-i', $img.FullName) }
$codexArgs += '-'

$OutputEncoding = New-Object Text.UTF8Encoding($false)
$errLog = Join-Path $roundDir 'codex-stderr.log'
# Native stderr under EAP Stop becomes a terminating error in Windows PowerShell; relax it for this call.
$ErrorActionPreference = 'Continue'
$prompt | & $codex @codexArgs 2> $errLog | Out-File (Join-Path $roundDir 'codex-stdout.log') -Encoding utf8
$ErrorActionPreference = 'Stop'
if ($LASTEXITCODE -ne 0 -or -not (Test-Path -LiteralPath $critiquePath) -or (Get-Item -LiteralPath $critiquePath).Length -lt 10) {
    throw "Codex critic failed (exit=$LASTEXITCODE); see $errLog"
}
$c = Get-Content -LiteralPath $critiquePath -Raw | ConvertFrom-Json
$defects = @($c.defects)
[ordered]@{ ok = $true; round = $Round; critiquePath = $critiquePath; model = $Model
    overallScore = $c.overallScore; readyForGate = $c.readyForGate
    critical = @($defects | Where-Object severity -eq 'critical').Count
    major = @($defects | Where-Object severity -eq 'major').Count
    minor = @($defects | Where-Object severity -eq 'minor').Count; summary = $c.summary } | ConvertTo-Json
