# Test-ChatTopics.ps1 - T22a topics: fake model groups, title-hash cache, rule fallback,
# user override, the 5-call budget, CLI groups and the configured local model.
# Windows PowerShell 5.1 only. Every fixture is under the lab test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-topics-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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
function MustDetect([string] $What, [bool] $Detected, [string] $Detail = '') { Check ("must-detect: " + $What) $Detected $Detail }
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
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
        $name = 'chat-' + [string]$i
        $rows += [pscustomobject]@{ name = $name; title = $title; state = 'idle'; carrier = 'claude'; lastActivityUtc = '' }
    }
    return @($rows)
}
function Get-Assign([string] $Root, [string] $Name) {
    $store = Read-OrchChatTopicsStore $Root
    if ($store.assign.Contains($Name)) { return $store.assign[$Name] }
    return $null
}
function Get-TopicCount([string] $Root) { return @((Read-OrchChatTopicsStore $Root).topics).Count }
function Invoke-OrchCli([string] $State, [string[]] $CliArgs) {
    $orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = (Join-Path $PSHOME 'powershell.exe')
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch) + $CliArgs + @('-StateRoot', $State) | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.WorkingDirectory = $root; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi; $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(180000)
    $stdout = ''; $stderr = ''; try { $stdout = $out.Result } catch { }; try { $stderr = $err.Result } catch { }
    return [pscustomobject]@{ exit = $p.ExitCode; out = $stdout; err = $stderr }
}

foreach ($f in @('OrchStore.ps1', 'OrchStoreWrite.ps1', 'OrchSummaryStore.ps1', 'OrchChatTopics.ps1')) {
    . (Join-Path $labRoot ('scripts\orch\' + $f))
}

# The fake model seam: no network, no host, no real Ollama client loaded.
$script:ModelCalls = 0
$script:ModelMode = 'ok'
$script:ModelTopic = ''
$script:LastModel = ''
$script:LastUser = ''
$script:LastBaseUrl = ''
function Invoke-OrchOllamaChat {
    param($Model, $Messages, $Format = '', $TimeoutSec = 15, $Root = '', $Backend = '', $BaseUrl = '')
    $script:ModelCalls++
    $script:LastModel = [string]$Model
    $script:LastBaseUrl = [string]$BaseUrl
    $title = ''
    foreach ($m in @($Messages)) {
        $content = [string]$m.content
        $script:LastUser = $content
        $hit = [regex]::Match($content, '(?m)^Title:\s*(.+)$')
        if ($hit.Success) { $title = $hit.Groups[1].Value.Trim() }
    }
    if ($script:ModelMode -eq 'down') { return [pscustomobject]@{ ok = $false; error = 'fake model down'; reply = ''; model = $Model } }
    if ($script:ModelMode -eq 'junk') { return [pscustomobject]@{ ok = $true; error = ''; reply = 'this is not json'; model = $Model } }
    if ($script:ModelMode -eq 'wrongshape') { return [pscustomobject]@{ ok = $true; error = ''; reply = '{"topic":7,"related":"x"}'; model = $Model } }
    $topic = $script:ModelTopic
    if ([string]::IsNullOrWhiteSpace($topic)) {
        if ($title -match '(?i)hud|icon') { $topic = 'HUD & icons' }
        elseif ($title -match '(?i)inventory|storage') { $topic = 'Inventory & storage' }
        elseif ($title -match '(?i)combat|weapon') { $topic = 'Combat & weapons' }
        elseif ($title -match '(?i)craft|farm|trade') { $topic = 'Crafting, farming & trade' }
        else { $topic = 'Other' }
    }
    $reply = '{"topic":"' + $topic.Replace('"', '\"') + '","related":[]}'
    return [pscustomobject]@{ ok = $true; error = ''; reply = $reply; model = $Model }
}

Write-Host 'fake model groups, cache and rename'
$ok = New-Case 'ok'
$rows = New-Rows @('HUD icons polish', 'Inventory storage rework', 'Combat weapons pass')
$script:ModelMode = 'ok'; $script:ModelCalls = 0
$r1 = Update-OrchChatTopics -Root $ok -Rows $rows -MaxModelCalls 5
Check 'one model call classifies each new chat' ([bool]$r1.ok -and [int]$r1.modelCalls -eq 3 -and @($rows | Where-Object { [string](Get-Assign $ok $_.name).by -ne 'model' }).Count -eq 0) ("calls=$($r1.modelCalls)")
$report = Get-OrchChatTopicsReport $ok
$labels = @($report.topics | ForEach-Object { [string]$_.label })
Check 'the groups match the fake model topics' ($labels -contains 'HUD & icons' -and $labels -contains 'Inventory & storage' -and $labels -contains 'Combat & weapons' -and @($report.topics | Where-Object { [int]$_.count -eq 1 }).Count -eq 3) ("labels=" + ($labels -join ','))
Check 'the model call used the configured local model and no explicit base URL' ($script:LastModel -eq 'qwen2.5-coder:7b' -and [string]::IsNullOrWhiteSpace($script:LastBaseUrl)) ("model=$($script:LastModel) base=$($script:LastBaseUrl)")
$before = $script:ModelCalls
$r2 = Update-OrchChatTopics -Root $ok -Rows $rows -MaxModelCalls 5
Check 'a second tick with unchanged titles makes zero model calls' ([int]($script:ModelCalls - $before) -eq 0 -and [int]$r2.skipped -eq 3) ("calls=" + ($script:ModelCalls - $before))
$before = $script:ModelCalls
$rows[0].title = 'Crafting farming trade pass'
$r3 = Update-OrchChatTopics -Root $ok -Rows $rows -MaxModelCalls 5
Check 'a renamed chat is re-classified exactly once' ([int]($script:ModelCalls - $before) -eq 1 -and [string](Get-Assign $ok 'chat-1').topic -eq 'Crafting, farming & trade') ("calls=" + ($script:ModelCalls - $before) + " topic=" + [string](Get-Assign $ok 'chat-1').topic)

Write-Host 'summary facts are part of the prompt input'
$sumRoot = New-Case 'summary-input'
$sumRows = New-Rows @('HUD atlas details')
$record = [ordered]@{
    ok = $true; name = 'chat-1'; summary = 'icon work'; grounded = $true; rejected = @()
    facts = @([ordered]@{ kind = 'goal'; text = 'ICON-ATLAS-FACT'; status = ''; source = 'fixture' })
    sources = @('fixture'); model = 'fake'; ms = 1; at = '2026-11-06T00:00:00.000Z'
    statusSource = ''; cursor = $null; factHash = ''
}
Save-OrchChatSummaryRecord -Root $sumRoot -Name 'chat-1' -Record $record
$script:ModelCalls = 0
$null = Update-OrchChatTopics -Root $sumRoot -Rows $sumRows -MaxModelCalls 5
Check 'a summary record is sent with the title' ($script:LastUser.Contains('ICON-ATLAS-FACT') -and $script:LastUser.Contains('HUD atlas details')) ''

Write-Host 'model down, junk and wrong shapes fall back to rule'
foreach ($mode in @('down', 'junk', 'wrongshape')) {
    $case = New-Case ('fallback-' + $mode)
    $caseRows = New-Rows @('HUD icons fallback', 'Inventory storage fallback', 'World roads terrain')
    $script:ModelMode = $mode; $script:ModelCalls = 0
    $result = Update-OrchChatTopics -Root $case -Rows $caseRows -MaxModelCalls 5
    $assigns = @($caseRows | ForEach-Object { Get-Assign $case $_.name })
    Check ("model ${mode}: every chat still gets a rule topic and the pass does not throw") ([bool]$result.ok -and @($assigns | Where-Object { $null -eq $_ -or [string]::IsNullOrWhiteSpace([string]$_.topic) }).Count -eq 0 -and @($assigns | Where-Object { [string]$_.by -ne 'rule' }).Count -eq 0) ("calls=$($result.modelCalls) ok=$($result.ok)")
    $again = Update-OrchChatTopics -Root $case -Rows $caseRows -MaxModelCalls 5
    Check ("model ${mode}: the next tick still runs") ([bool]$again.ok) ''
}
$script:ModelMode = 'ok'

Write-Host 'a user override wins and is never re-assigned'
$userRoot = New-Case 'user'
$userRows = New-Rows @('HUD icons override', 'Inventory storage override')
$set = Set-OrchChatTopicOverride -Root $userRoot -Chat 'chat-1' -Topic 'Wildlife'
$script:ModelMode = 'ok'; $script:ModelCalls = 0
$null = Update-OrchChatTopics -Root $userRoot -Rows $userRows -MaxModelCalls 5
$userAssign = Get-Assign $userRoot 'chat-1'
Check 'a user override survives a model tick that returns a different topic' ([string]$set.by -eq 'user' -and [string]$userAssign.topic -eq 'Wildlife' -and [string]$userAssign.by -eq 'user') ("topic=$($userAssign.topic) by=$($userAssign.by)")
$before = $script:ModelCalls
$null = Update-OrchChatTopics -Root $userRoot -Rows $userRows -MaxModelCalls 5
Check 'the user chat is never model-called again' ([int]($script:ModelCalls - $before) -eq 0 -and [string](Get-Assign $userRoot 'chat-1').by -eq 'user') ''

Write-Host 'budget: 20 new chats make at most 5 model calls'
$budgetRoot = New-Case 'budget'
$titles = @()
for ($i = 1; $i -le 20; $i++) {
    if ($i -le 5) { $titles += ('HUD budget ' + [string]$i) }
    elseif ($i -le 10) { $titles += ('Inventory budget ' + [string]$i) }
    else { $titles += ('misc task ' + [string]$i) }
}
$budgetRows = New-Rows $titles
$script:ModelMode = 'ok'; $script:ModelCalls = 0
$budget = Update-OrchChatTopics -Root $budgetRoot -Rows $budgetRows -MaxModelCalls 5
$assigned = @($budgetRows | ForEach-Object { Get-Assign $budgetRoot $_.name })
Check 'the tick spends at most five model calls and still assigns all 20 chats' ([int]$budget.modelCalls -le 5 -and [int]$budget.modelCalls -eq 5 -and @($assigned | Where-Object { $null -eq $_ -or [string]::IsNullOrWhiteSpace([string]$_.topic) }).Count -eq 0) ("calls=$($budget.modelCalls) assigned=$(@($assigned | Where-Object { $null -ne $_ }).Count)")
Check 'the chats over budget are recorded by rule' (@($assigned | Where-Object { [string]$_.by -eq 'rule' }).Count -eq 15) ("rule=" + @($assigned | Where-Object { [string]$_.by -eq 'rule' }).Count)

Write-Host 'CLI: orch chats topics and orch chats topic set'
$cliSet = Invoke-OrchCli $ok @('chats', 'topic', 'set', '-Chat', 'chat-2', '-Topic', 'Wildlife')
$cliAssign = Get-Assign $ok 'chat-2'
Check 'orch chats topic set records by=user' ($cliSet.exit -eq 0 -and [string]$cliAssign.by -eq 'user' -and [string]$cliAssign.topic -eq 'Wildlife') ("exit=$($cliSet.exit) err=$($cliSet.err)")
$cliList = Invoke-OrchCli $ok @('chats', 'topics')
Check 'orch chats topics prints groups with counts' ($cliList.exit -eq 0 -and $cliList.out -match 'Crafting, farming & trade \(1\)' -and $cliList.out -match 'Wildlife \(1\)') ("exit=$($cliList.exit) out=" + (($cliList.out -split "`n") -join ' | '))

Write-Host 'must-detect: broken copies fail the cache, override and budget checks'
$topicFile = Join-Path $labRoot 'scripts\orch\OrchChatTopics.ps1'
$topicText = [IO.File]::ReadAllText($topicFile, [Text.Encoding]::UTF8)
function Invoke-BrokenTopicSuite([string] $Name, [string] $Old, [string] $New, [scriptblock] $Probe) {
    $dir = Assert-TestPath (Join-Path $root ('broken-' + $Name))
    $null = New-Item -ItemType Directory -Path $dir -Force
    $copy = Join-Path $dir 'OrchChatTopics.ps1'
    if ($topicText.IndexOf($Old, [StringComparison]::Ordinal) -lt 0) { throw "broken copy: text not found for $Name" }
    Write-Text $copy ($topicText.Replace($Old, $New))
    . $copy
    try { return (& $Probe) } finally { . $topicFile }
}
$cacheOld = 'if ([string]$existing.titleHash -ieq $hash -and -not [string]::IsNullOrWhiteSpace([string]$existing.topic)) { $skipped++; continue }'
$cacheProbe = {
    $case = New-Case 'broken-cache-run'
    $probeRows = New-Rows @('HUD cache one', 'Inventory cache two')
    $script:ModelCalls = 0
    $null = Update-OrchChatTopics -Root $case -Rows $probeRows -MaxModelCalls 5
    $first = $script:ModelCalls
    $null = Update-OrchChatTopics -Root $case -Rows $probeRows -MaxModelCalls 5
    return [pscustomobject]@{ first = $first; second = ($script:ModelCalls - $first) }
}
$brokenCache = Invoke-BrokenTopicSuite 'cache' $cacheOld 'if ($false -and [string]$existing.titleHash -ieq $hash) { $skipped++; continue }' $cacheProbe
MustDetect 'the cache is asserted: a broken copy re-classifies on the second tick' ([int]$brokenCache.second -gt 0) ("brokenSecond=$($brokenCache.second)")
$realCache = { $case = New-Case 'real-cache-run'; $probeRows = New-Rows @('HUD cache one', 'Inventory cache two'); $script:ModelCalls = 0; $null = Update-OrchChatTopics -Root $case -Rows $probeRows -MaxModelCalls 5; $first = $script:ModelCalls; $null = Update-OrchChatTopics -Root $case -Rows $probeRows -MaxModelCalls 5; return [pscustomobject]@{ second = ($script:ModelCalls - $first) } }
$fixedCache = & $realCache
Check 'the real cache skips the second tick' ([int]$fixedCache.second -eq 0) ''
$userOld = 'if ([string]$existing.by -eq ''user'') { $skipped++; continue }'
$userProbe = {
    $case = New-Case 'broken-user-run'
    $probeRows = New-Rows @('HUD user one')
    $null = Set-OrchChatTopicOverride -Root $case -Chat 'chat-1' -Topic 'Wildlife'
    $probeRows[0].title = 'HUD user one renamed'
    $script:ModelMode = 'ok'; $script:ModelTopic = 'HUD & icons'
    $null = Update-OrchChatTopics -Root $case -Rows $probeRows -MaxModelCalls 5
    return [string](Get-Assign $case 'chat-1').topic
}
$brokenUser = Invoke-BrokenTopicSuite 'user' $userOld '$null = $existing' $userProbe
MustDetect 'the user override is asserted: a broken copy lets the model replace it' ([string]$brokenUser -eq 'HUD & icons') ("brokenTopic=$brokenUser")
$script:ModelTopic = ''
$budgetOld = 'if ($modelCalls -lt $MaxModelCalls) {'
$budgetProbe = {
    $case = New-Case 'broken-budget-run'
    $titles = @(); for ($i = 1; $i -le 20; $i++) { $titles += ('misc budget ' + [string]$i) }
    $probeRows = New-Rows $titles
    $script:ModelMode = 'ok'; $script:ModelCalls = 0
    $result = Update-OrchChatTopics -Root $case -Rows $probeRows -MaxModelCalls 5
    return [int]$result.modelCalls
}
$brokenBudget = Invoke-BrokenTopicSuite 'budget' $budgetOld 'if ($true) {' $budgetProbe
MustDetect 'the 5-call budget is asserted: a broken copy makes 20 calls' ([int]$brokenBudget -gt 5) ("brokenCalls=$brokenBudget")
$fixedProbe = { $case = New-Case 'fixed-budget-run'; $titles = @(); for ($i = 1; $i -le 20; $i++) { $titles += ('misc budget ' + [string]$i) }; $probeRows = New-Rows $titles; $script:ModelCalls = 0; $result = Update-OrchChatTopics -Root $case -Rows $probeRows -MaxModelCalls 5; return [int]$result.modelCalls }
Check 'the real budget stays at five' ([int](& $fixedProbe) -eq 5) ''

Write-Host 'no direct loopback host in the new files'
$bad = @()
$loopbackName = 'local' + 'host'
foreach ($f in @('OrchChatTopics.ps1', 'OrchUsagePageChatTopics.ps1', 'OrchUsagePageChatTopicsScript.ps1', 'OrchChatDeepSeek.ps1')) {
    $p = Join-Path $labRoot ('scripts\orch\' + $f)
    if ([IO.File]::Exists($p) -and ([IO.File]::ReadAllText($p, [Text.Encoding]::UTF8)).IndexOf($loopbackName, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $bad += $f }
}
Check 'no new file contains the loopback host name' ($bad.Count -eq 0) ("bad=" + ($bad -join ','))

Write-Host ''
Write-Host ("chat topics: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
