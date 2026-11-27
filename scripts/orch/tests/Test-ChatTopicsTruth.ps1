# Test-ChatTopicsTruth.ps1 - score the chat-topic rule classifier against the
# hand-labelled truth fixture. Windows PowerShell 5.1 only. Read-only: no store
# writes, no model calls, no fake model.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$truthPath = [IO.Path]::GetFullPath((Join-Path $labRoot 'scripts\orch\tests\fixtures\topics-truth.json'))

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Detected, [string] $Detail = '') {
    Check ("must-detect: " + $What) $Detected $Detail
}
function Format-Pct($Value) {
    return [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:0.00}', [double]$Value)
}
function Format-Num($Value) {
    return [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:0.##}', [double]$Value)
}

# The rules only need the shared store helpers, and only when they are absent.
if (-not (Test-Path function:Write-OrchTextAtomic) -or
    -not (Test-Path function:Get-OrchUtc)) {
    . (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
}
. (Join-Path $labRoot 'scripts\orch\OrchChatTopics.ps1')

Write-Host 'truth fixture structure'
$truth = $null
try {
    $truthText = [IO.File]::ReadAllText($truthPath, [Text.Encoding]::UTF8)
    $truth = ConvertFrom-Json -InputObject $truthText -ErrorAction Stop
}
catch {
    Check 'the truth fixture is readable JSON' $false ("path=$truthPath error=" + $_.Exception.Message)
}

$chats = @()
$fixtureLabels = @()
$labelSet = @{}
if ($null -ne $truth) {
    Check 'the truth fixture is readable JSON' $true ("path=$truthPath")
    $chats = @($truth.chats)
    $fixtureLabels = @($truth.labels)
    foreach ($label in $fixtureLabels) {
        if (-not [string]::IsNullOrWhiteSpace([string]$label)) { $labelSet[[string]$label] = $true }
    }
    Check 'the fixture has exactly 64 chats' ($chats.Count -eq 64) ("chats=" + $chats.Count)
    Check 'the fixture labels array has 15 unique labels' ($fixtureLabels.Count -eq 15 -and @($fixtureLabels | Select-Object -Unique).Count -eq 15) ("labels=" + $fixtureLabels.Count)
    $names = @($chats | ForEach-Object { [string]$_.name })
    Check 'every chat name is non-empty and unique' ($names.Count -eq $chats.Count -and @($names | Where-Object { [string]::IsNullOrWhiteSpace($_) }).Count -eq 0 -and @($names | Select-Object -Unique).Count -eq $names.Count) ''
    Check 'every chat title is non-empty' (@($chats | Where-Object { [string]::IsNullOrWhiteSpace([string]$_.title) }).Count -eq 0) ''
    $badLabels = @($chats | Where-Object { -not $labelSet.ContainsKey([string]$_.label) })
    Check 'every chat label is one of the fixture labels' ($badLabels.Count -eq 0) ("bad=" + (@($badLabels | ForEach-Object { [string]$_.label }) -join ','))
}

# Optional threshold: absent or <=0 means 80%.
$requiredPct = 80.0
$requiredText = Format-Num $requiredPct
if ($null -ne $truth -and $null -ne $truth.PSObject.Properties['rulesMinPct']) {
    $rawMin = $truth.rulesMinPct
    $parsedMin = 0.0
    if ($null -ne $rawMin -and [double]::TryParse([string]$rawMin, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$parsedMin) -and $parsedMin -gt 0) {
        $requiredPct = $parsedMin
        $requiredText = Format-Num $requiredPct
    }
}

Write-Host 'rule classifier against the hand labels'
$hits = 0
$total = @($chats).Count
$confusions = @()
foreach ($row in $chats) {
    $title = [string]$row.title
    $truthLabel = [string]$row.label
    $got = [string](Get-OrchChatTopicRuleLabel -Title $title -Summary '')
    if ($got -eq $truthLabel) { $hits++ }
    else { $confusions += [pscustomobject]@{ title = $title; truth = $truthLabel; got = $got } }
}
$accuracy = 0.0
if ($total -gt 0) { $accuracy = (100.0 * $hits) / [double]$total }
$accuracyText = Format-Pct $accuracy
$accuracyLine = ("rules accuracy {0}% ({1}/{2}), required {3}%" -f $accuracyText, $hits, $total, $requiredText)
Write-Host $accuracyLine
Write-Host ''
Write-Host 'confusions (title -> truth -> got)'
if ($confusions.Count -eq 0) { Write-Host '  none' }
foreach ($c in $confusions) {
    Write-Host ("{0} -> {1} -> {2}" -f $c.title, $c.truth, $c.got)
}

MustDetect ("the rule classifier reaches rulesMinPct ({0}%) on the truth fixture" -f $requiredText) ($accuracy -ge $requiredPct) $accuracyLine

Write-Host ''
Write-Host ("chat topics truth: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
