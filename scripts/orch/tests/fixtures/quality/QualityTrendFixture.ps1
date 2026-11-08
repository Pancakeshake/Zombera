# QualityTrendFixture.ps1 - static helpers for the quality-card cases in
# Test-OrchQualitySnapshot.ps1. Dot-sourced by the suite; never executed directly.
# Builds small manual state roots with a valid snapshot envelope and history lines.

function Write-ManualState {
    param(
        [string] $StateRoot,
        [object[]] $History = @(),
        [hashtable] $SnapshotValues = @{},
        [string] $GeneratedUtc,
        [hashtable] $MeasuredOverrides = @{},
        [string] $ExtraMetricId = '',
        [int] $PaddingBytes = 0
    )
    $usage = Join-Path $StateRoot 'usage'
    $null = [IO.Directory]::CreateDirectory($usage)
    $historyItems = @($History)
    if ($historyItems.Count -gt 0) {
        $historyLines = @()
        foreach ($entry in $historyItems) {
            $line = [ordered]@{
                version = 'orch-quality-history-v1'; generatedUtc = [string]$entry.generatedUtc
                partial = $false; values = $entry.values
            }
            $historyLines += (ConvertTo-Json -InputObject $line -Depth 6 -Compress)
        }
        Write-FixtureFile (Join-Path $usage 'quality-history.jsonl') ($historyLines -join "`n")
    }
    $metrics = @()
    foreach ($def in @(Get-OrchUsageQualityTrendDefinitions)) {
        $value = $null
        if ($SnapshotValues.ContainsKey($def.id)) { $value = $SnapshotValues[$def.id] }
        $measured = 'fixture ' + $def.id
        if ($MeasuredOverrides.ContainsKey($def.id)) { $measured = [string]$MeasuredOverrides[$def.id] }
        if ($PaddingBytes -gt 0 -and $def.id -eq 'cs.files-over-500') { $measured += ('A' * $PaddingBytes) }
        $metrics += [ordered]@{
            id = $def.id; value = $value; unit = $def.unit; direction = $def.direction
            measured = $measured; approx = [bool]$def.approx; partial = $false
        }
    }
    if (-not [string]::IsNullOrWhiteSpace($ExtraMetricId)) {
        $metrics += [ordered]@{
            id = $ExtraMetricId; value = 1; unit = 'files'; direction = 'lower-better'
            measured = 'extra'; approx = $false; partial = $false
        }
    }
    $snapshot = [ordered]@{
        version = 'orch-quality-snapshot-v1'; generatedUtc = $GeneratedUtc; repoRoot = 'C:\fixture'
        sinceRev = 'abc'; sinceUtc = '2026-01-01T00:00:00Z'; partial = $false
        metrics = @($metrics); topOffenders = @(); skippedTests = @()
    }
    Write-FixtureFile (Join-Path $usage 'quality-snapshot.json') (ConvertTo-Json -InputObject $snapshot -Depth 8)
}

function Get-TrendRow {
    param($Trend, [string] $Id)
    if ($null -eq $Trend) { return $null }
    foreach ($row in @($Trend.rows)) { if ($row.id -eq $Id) { return $row } }
    return $null
}

function Get-HtmlRow {
    param([string] $Html, [string] $Id)
    $index = $Html.IndexOf($Id)
    if ($index -lt 0) { return '' }
    $start = $Html.LastIndexOf('<tr>', $index)
    $end = $Html.IndexOf('</tr>', $index)
    if ($start -lt 0 -or $end -lt 0) { return '' }
    return $Html.Substring($start, $end + 5 - $start)
}
