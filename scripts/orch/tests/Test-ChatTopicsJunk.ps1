# Test-ChatTopicsJunk.ps1 - T22 strict topic JSON: junk replies fall back by rule,
# and a valid seed reply is still accepted. Windows PowerShell 5.1 only.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-topics-junk-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside test-state: $full" }
    return $full
}
$root = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function New-Case([string] $Name) {
    $d = Assert-TestPath (Join-Path $root $Name)
    $null = New-Item -ItemType Directory -Path $d -Force
    return $d
}
function New-Rows([string[]] $Titles) {
    $rows = @()
    $i = 0
    foreach ($title in @($Titles)) {
        $i++
        $rows += [pscustomobject]@{ name = ('chat-' + [string]$i); title = $title; state = 'idle'; carrier = 'claude'; lastActivityUtc = '' }
    }
    return @($rows)
}

foreach ($f in @('OrchStore.ps1', 'OrchSummaryStore.ps1', 'OrchChatTopics.ps1')) {
    . (Join-Path $labRoot ('scripts\orch\' + $f))
}

# The fake model seam: no network, no host, no real client loaded.
# Both reply and ok come from script variables, and every call is counted.
$script:ModelCalls = 0
$script:ModelReply = ''
$script:ModelOk = $true
function Invoke-OrchOllamaChat {
    param($Model, $Messages, $Format = '', $TimeoutSec = 15, $Root = '', $Backend = '', $BaseUrl = '')
    $script:ModelCalls++
    return [pscustomobject]@{
        ok = [bool]$script:ModelOk; error = ''; reply = [string]$script:ModelReply; model = [string]$Model
    }
}
function Get-AssignNode($Store, [string] $Name) {
    if ($null -ne $Store -and $Store.assign.Contains($Name)) { return $Store.assign[$Name] }
    return $null
}

# Each junk reply gets a fresh root and rows whose titles clearly rule to a seed label.
# One strict output per case is all a compliant parser may accept.
$cases = @(
    [pscustomobject]@{
        name = 'junk prose only'; reply = 'this is not json'
        titles = @('HUD icons junk', 'Inventory storage junk')
        labels = @('HUD & icons', 'Inventory & storage')
    }
    [pscustomobject]@{
        name = 'junk wrong shape'; reply = '{"topic":7,"related":[]}'
        titles = @('HUD icons junk', 'Inventory storage junk')
        labels = @('HUD & icons', 'Inventory & storage')
    }
    [pscustomobject]@{
        name = 'must-detect: extra key accepted'; reply = '{"topic":"HUD & icons","related":[],"confidence":0.9}'
        titles = @('HUD icons junk', 'HUD icons polish')
        labels = @('HUD & icons', 'HUD & icons')
    }
    [pscustomobject]@{
        name = 'junk long invented label'; reply = '{"topic":"A brand new entirely invented topic label","related":[]}'
        titles = @('HUD icons junk', 'Inventory storage junk')
        labels = @('HUD & icons', 'Inventory & storage')
    }
    [pscustomobject]@{
        name = 'junk wrong-shaped related'; reply = '{"topic":"HUD & icons","related":"chat-1"}'
        titles = @('HUD icons junk', 'Inventory storage junk')
        labels = @('HUD & icons', 'Inventory & storage')
    }
    [pscustomobject]@{
        name = 'junk missing key'; reply = '{"topic":"HUD & icons"}'
        titles = @('HUD icons junk', 'Inventory storage junk')
        labels = @('HUD & icons', 'Inventory & storage')
    }
)

foreach ($case in $cases) {
    $caseDir = New-Case ('junk-' + ($case.name -replace '[^a-z0-9]+', '-'))
    $rows = New-Rows $case.titles
    $script:ModelOk = $true
    $script:ModelReply = $case.reply
    $script:ModelCalls = 0
    $result = Update-OrchChatTopics -Root $caseDir -Rows $rows -MaxModelCalls 5
    $store = Read-OrchChatTopicsStore $caseDir
    $expectedCalls = [int][math]::Min([int]$rows.Count, 5)
    $bad = @()
    if (-not [bool]$result.ok) { $bad += 'pass not ok' }
    if ([int]$script:ModelCalls -ne $expectedCalls) { $bad += ('calls=' + [int]$script:ModelCalls + ' expected=' + $expectedCalls) }
    if ([int]$result.modelCalls -ne $expectedCalls) { $bad += ('result.modelCalls=' + [int]$result.modelCalls + ' expected=' + $expectedCalls) }
    $nodes = @()
    for ($i = 0; $i -lt $rows.Count; $i++) {
        $node = Get-AssignNode $store $rows[$i].name
        $nodes += $node
        if ($null -eq $node -or [string]::IsNullOrWhiteSpace([string]$node.topic)) {
            $bad += ('empty topic for ' + $rows[$i].name)
            continue
        }
        if ([string]$node.by -ne 'rule') { $bad += ('by=' + [string]$node.by + ' for ' + $rows[$i].name) }
        if ([string]$node.topic -ne [string]$case.labels[$i]) {
            $bad += ('topic=' + [string]$node.topic + ' expected=' + [string]$case.labels[$i])
        }
    }
    $byText = @($nodes | ForEach-Object { if ($null -eq $_) { 'none' } else { [string]$_.by } }) -join ','
    $topicText = @($nodes | ForEach-Object { if ($null -eq $_) { '(none)' } else { [string]$_.topic } }) -join ','
    $detail = 'reply=' + $case.reply + ' calls=' + [int]$script:ModelCalls + ' by=' + $byText + ' topics=' + $topicText
    if ($bad.Count -gt 0) { $detail += ' | ' + ($bad -join '; ') }
    Check ('junk reply: ' + $case.name) ($bad.Count -eq 0) $detail
}

# A valid seed reply must survive the strict parser and land as a model assignment.
# The parser contract accepts exact seed labels case-insensitively, so the stored
# topic must be the canonical label.
$seedDir = New-Case 'valid-seed'
$seedRows = New-Rows @('Inventory storage seed one', 'Inventory storage seed two')
$script:ModelOk = $true
$script:ModelReply = '{"topic":"Inventory & storage","related":[]}'
$script:ModelCalls = 0
$seedResult = Update-OrchChatTopics -Root $seedDir -Rows $seedRows -MaxModelCalls 5
$seedStore = Read-OrchChatTopicsStore $seedDir
$seedBad = @()
if (-not [bool]$seedResult.ok) { $seedBad += 'pass not ok' }
if ([int]$script:ModelCalls -ne [int]$seedRows.Count) { $seedBad += ('calls=' + [int]$script:ModelCalls + ' expected=' + [int]$seedRows.Count) }
$seedNodes = @()
foreach ($row in $seedRows) {
    $node = Get-AssignNode $seedStore $row.name
    $seedNodes += $node
    if ($null -eq $node -or [string]::IsNullOrWhiteSpace([string]$node.topic)) {
        $seedBad += ('empty topic for ' + $row.name)
        continue
    }
    if ([string]$node.by -ne 'model') { $seedBad += ('by=' + [string]$node.by + ' for ' + $row.name) }
    if ([string]$node.topic -ne 'Inventory & storage') {
        $seedBad += ('topic=' + [string]$node.topic + ' for ' + $row.name + ' expected=Inventory & storage')
    }
}
$seedBy = @($seedNodes | ForEach-Object { if ($null -eq $_) { 'none' } else { [string]$_.by } }) -join ','
$seedTopic = @($seedNodes | ForEach-Object { if ($null -eq $_) { '(none)' } else { [string]$_.topic } }) -join ','
$seedDetail = 'calls=' + [int]$script:ModelCalls + ' by=' + $seedBy + ' topics=' + $seedTopic
if ($seedBad.Count -gt 0) { $seedDetail += ' | ' + ($seedBad -join '; ') }
Check 'valid seed reply is accepted as model with the canonical label' ($seedBad.Count -eq 0) $seedDetail

Write-Host ''
Write-Host ("chat topics junk: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
