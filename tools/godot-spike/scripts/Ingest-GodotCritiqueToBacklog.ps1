<#
.SYNOPSIS
  Ingests Codex Red-Pen critique.json into artifacts/godot-factory/backlog.json
  with lane routing (A World/GFX, B Actors/Combat/Interiors, C UI/Boot) and
  prints a concise JSON summary including a ready-to-pass laneABrief string.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$CritiquePath,
    [string]$BacklogPath = "A:\Zombera\artifacts\godot-factory\backlog.json",
    [string]$RoundTag = "latest"
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path -LiteralPath $CritiquePath)) { throw "Critique file not found: $CritiquePath" }

function Map-TargetLane([string]$RawLane) {
    $l = if ($null -ne $RawLane) { $RawLane.Trim().ToLowerInvariant() } else { "" }
    if ($l -like "a-*") { return "lane-a-world-gfx" }
    if ($l -like "b-ui*") { return "lane-c-ui-boot-gameplay" }
    if ($l -like "b-actors*" -or $l -like "b-interiors*" -or $l -like "b-combat*") { return "lane-b-actors-combat-interiors" }
    return "integrated"
}

function Get-SeverityInfo([string]$Severity) {
    $s = if ($null -ne $Severity) { $Severity.Trim().ToLowerInvariant() } else { "" }
    if ($s -eq "critical") { return @{ Priority = "P0"; Rank = 0; Label = "critical" } }
    if ($s -eq "major") { return @{ Priority = "P1"; Rank = 1; Label = "major" } }
    return @{ Priority = "P2"; Rank = 2; Label = "minor" }
}

$critique = Get-Content -LiteralPath $CritiquePath -Raw -Encoding UTF8 | ConvertFrom-Json
$rawDefects = if ($null -ne $critique.defects) { @($critique.defects) } else { @() }

$preserved = New-Object System.Collections.ArrayList
if (Test-Path -LiteralPath $BacklogPath) {
    $existing = Get-Content -LiteralPath $BacklogPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($null -ne $existing.items) {
        foreach ($it in @($existing.items)) {
            $idStr = if ($null -ne $it.id) { [string]$it.id } else { "" }
            if ($idStr -notlike "CRIT-*") { [void]$preserved.Add($it) }
        }
    }
}

$ranked = New-Object System.Collections.ArrayList
foreach ($d in $rawDefects) {
    $sev = Get-SeverityInfo $d.severity
    $img = if ($null -ne $d.image) { [string]$d.image } else { "shot" }
    $title = if ($null -ne $d.title) { [string]$d.title } else { "Visual defect" }
    $detail = if ($null -ne $d.detail) { [string]$d.detail } else { "" }
    $fix = if ($null -ne $d.suggestedFix) { [string]$d.suggestedFix } else { "" }
    $fullDetail = if ($fix -ne "") { "$detail Suggested fix: $fix".Trim() } else { $detail }
    [void]$ranked.Add([PSCustomObject]@{
        Rank = $sev.Rank; Priority = $sev.Priority; Severity = $sev.Label
        Lane = (Map-TargetLane $d.lane); SourceLane = [string]$d.lane
        Image = $img; Title = $title; Detail = $fullDetail; Fix = $fix
    })
}

$sorted = @($ranked | Sort-Object Rank, Lane, Image)
$critItems = New-Object System.Collections.ArrayList
$laneALines = New-Object System.Collections.ArrayList
$laneACount = 0; $laneBCount = 0; $laneCCount = 0; $idx = 0

foreach ($r in $sorted) {
    $idx++
    $itemId = "CRIT-$RoundTag-" + $idx.ToString("000")
    if ($r.Lane -eq "lane-a-world-gfx") {
        $laneACount++
        $briefFix = if ($r.Fix -ne "") { $r.Fix } else { $r.Detail }
        [void]$laneALines.Add("[$($r.Priority)/$($r.Severity)] $($r.Image): $($r.Title) -- $briefFix")
    } elseif ($r.Lane -eq "lane-b-actors-combat-interiors") {
        $laneBCount++
    } elseif ($r.Lane -eq "lane-c-ui-boot-gameplay") {
        $laneCCount++
    }
    [void]$critItems.Add([ordered]@{
        id = $itemId; priority = $r.Priority; lane = $r.Lane; status = "ready"
        title = "[$($r.Image)][$($r.Severity)] $($r.Title)"; detail = $r.Detail
        sourceRound = $RoundTag; sourceLane = $r.SourceLane; image = $r.Image; severity = $r.Severity
    })
}

$backlogDoc = [ordered]@{
    schema = "zombera-godot-backlog/1"
    updatedUtc = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    items = @($preserved.ToArray()) + @($critItems.ToArray())
}

$parentDir = Split-Path -Parent $BacklogPath
if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) { New-Item -ItemType Directory -Path $parentDir -Force | Out-Null }
$backlogDoc | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $BacklogPath -Encoding UTF8

$laneABrief = if ($laneALines.Count -gt 0) {
    "Fix $($laneALines.Count) Codex Lane A defect(s) from ${RoundTag}: " + ($laneALines.ToArray() -join " | ")
} else {
    "No Lane A defects in $RoundTag."
}

[ordered]@{
    ok = $true; roundTag = $RoundTag
    overallScore = if ($null -ne $critique.overallScore) { $critique.overallScore } else { 0 }
    totalDefects = $sorted.Count; preservedItems = $preserved.Count
    laneACount = $laneACount; laneBCount = $laneBCount; laneCCount = $laneCCount
    backlogPath = $BacklogPath; laneABrief = $laneABrief
} | ConvertTo-Json -Depth 4
