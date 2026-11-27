<#
.SYNOPSIS
    Offline regression tests for the chat-null refresh failure.
.DESCRIPTION
    A published read-only lab row can carry a stable id longer than the writable thread
    name contract. It must never be sent through the writable thread reader. A chat build
    failure must stop the page write before live.json/index.html are published. Every
    fixture is under this lab's test-state; no provider, scene or editor is touched.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('refresh-null-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
. (Join-Path $PSScriptRoot 'FixtureRoots.ps1')
$null = Merge-OrchFixtureRoots -StateRoot $StateRoot
$env:ORCH_TEST_USAGE_HIDE_BLENDER = '1'
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $StateRoot 'deepseek-runs')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = (Join-Path $StateRoot 'deepseek-cache')
$null = New-Item -ItemType Directory -Path $env:ORCH_TEST_DEEPSEEK_RUN_ROOTS -Force
$null = New-Item -ItemType Directory -Path $env:ORCH_TEST_DEEPSEEK_CACHE_ROOT -Force

. (Join-Path $labRoot 'scripts\orch\OrchThreadState.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePage.ps1')

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function New-TestRow([string] $Name, [string] $Title, [bool] $ReadOnly, [string] $Kind = 'thread') {
    return [ordered]@{
        name = $Name; title = $Title; state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'
        lastUtc = '2026-11-08T00:00:00.000Z'; status = ''; parent = 'grandplan'; depth = 1
        spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = ''; cliSessionId = ''
        model = 'deepseek-v3'; isArchived = $false; isOlder = $false; readOnly = $ReadOnly
        kind = $Kind; thread = $Name; run = ''; cwd = ''; pending = $false
        branch = 'lab/context'; address = 'deepseek-lab'; tokens = [long]42
        tokensKnown = $true; archivedKnown = $false
    }
}
function Get-FileSnapshot([string[]] $Paths) {
    $map = @{}
    foreach ($path in @($Paths)) {
        if (-not [IO.File]::Exists($path)) { continue }
        $map[$path] = [pscustomobject]@{
            Bytes = [Convert]::ToBase64String([IO.File]::ReadAllBytes($path))
            Ticks = [IO.File]::GetLastWriteTimeUtc($path).Ticks
        }
    }
    return $map
}
function Test-SnapshotSame($Before, [string[]] $Paths) {
    $after = Get-FileSnapshot $Paths
    foreach ($path in @($Paths)) {
        if (-not $Before.ContainsKey($path) -or -not $after.ContainsKey($path)) { return $false }
        if ($Before[$path].Bytes -cne $after[$path].Bytes) { return $false }
        if ([long]$Before[$path].Ticks -ne [long]$after[$path].Ticks) { return $false }
    }
    return $true
}
function Get-OrchExit($ErrorRecord) {
    if ($null -eq $ErrorRecord -or $null -eq $ErrorRecord.Exception.Data['OrchExit']) { return 0 }
    return [int]$ErrorRecord.Exception.Data['OrchExit']
}

$long = 'lab-orch-lab-context-efficiency-20261108-2'

Write-Host 'virtual read-only lab id: the writable reader still rejects it, the state builder accepts it'
$virtualRoot = New-Case 'virtual-long'
$longRow = New-TestRow $long 'Lab context efficiency' $true 'lab'
$legacy = $null
try { $null = @(Read-OrchThreadMessages -Root $virtualRoot -Name $long) } catch { $legacy = $_ }
$expected = "chat: name must be [a-z0-9-]{1,40}: '$long'"
Check 'native writable reader rejects the long id (old baseline regression)' (
    $null -ne $legacy -and [string]$legacy.Exception.Message -eq $expected) ("message=" + $(if ($null -ne $legacy) { $legacy.Exception.Message } else { '<none>' }))
$info = $null
try { $info = New-OrchThreadInfo -Root $virtualRoot -Infos @($longRow) } catch { $info = $null }
Check 'New-OrchThreadInfo accepts the long read-only lab row' ($null -ne $info -and $info.Contains($long)) ''
if ($null -ne $info -and $info.Contains($long)) {
    $entry = $info[$long]
    Check 'read-only info keeps branch/address/model/tokens/kind/thread' (
        [string]$entry.branch -eq 'lab/context' -and [string]$entry.address -eq 'deepseek-lab' -and
        [string]$entry.codexModel -eq 'deepseek-v3' -and [long]$entry.tokens -eq 42 -and
        [string]$entry.kind -eq 'lab' -and [string]$entry.thread -eq $long) ''
    Check 'read-only info does not pretend to be a writable chat' (
        [bool]$entry.readOnly -and [string]$entry.handoffPath -eq '' -and @($entry.runs).Count -eq 0 -and
        [string]$entry.next -eq '' -and @($entry.bookings).Count -eq 0 -and @($entry.questions).Count -eq 0) ''
}
$chat = $null
try { $chat = Get-OrchChatState -Root $virtualRoot -Rows @($longRow) } catch { $chat = $null }
Check 'Get-OrchChatState accepts a long read-only row' ($null -ne $chat) ''
if ($null -ne $chat) {
    $sidebarNames = @($chat.sidebar[0].rows | ForEach-Object { [string]$_.name })
    Check 'the sidebar keeps the read-only identity' (@($sidebarNames | Where-Object { $_ -eq $long }).Count -eq 1) ''
    Check 'chat info keeps readOnly=true' ([bool]$chat.info[$long].readOnly) ''
}
$chatHtml = ''
if ($null -ne $chat) { $chatHtml = [string](Get-OrchUsageChatTabHtml -Data $chat -IncludeData) }
Check 'the chat tab HTML renders the long read-only row' ($chatHtml.IndexOf($long, [StringComparison]::Ordinal) -ge 0) ''

Write-Host 'Grand Orchestrator aliases preserve canonical and virtual identities in either order'
foreach ($mode in @('virtual-first','canonical-first','virtual-only')) {
    $aliasRoot = New-Case ('alias-' + $mode)
    $virtual = New-TestRow $long 'Grand Orchestrator' $true 'lab'
    $canonical = New-TestRow 'grandplan' 'Grand Orchestrator' $false 'thread'
    $canonical.branch = 'canonical-main'; $canonical.address = 'canonical-owner'
    if ($mode -eq 'virtual-first') { $aliasRows = @($virtual,$canonical) }
    elseif ($mode -eq 'canonical-first') { $aliasRows = @($canonical,$virtual) }
    else { $aliasRows = @($virtual) }
    $aliasChat = Get-OrchChatState -Root $aliasRoot -Rows $aliasRows
    $aliasSidebar = @($aliasChat.sidebar | ForEach-Object { $_.rows })
    Check "$mode keeps the canonical and stable virtual sidebar ids" (
        @($aliasSidebar | Where-Object { [string]$_.name -eq 'grandplan' }).Count -eq 1 -and
        @($aliasSidebar | Where-Object { [string]$_.name -eq $long }).Count -eq 1) ''
    Check "$mode provides separate canonical and virtual info entries" (
        $aliasChat.info.Contains('grandplan') -and $aliasChat.info.Contains($long)) ''
    $virtualInfo = $aliasChat.info[$long]
    $canonicalInfo = $aliasChat.info['grandplan']
    $canonicalMetadata = if ($mode -eq 'virtual-only') { [string]::IsNullOrEmpty([string]$canonicalInfo.branch) }
        else { [string]$canonicalInfo.branch -eq 'canonical-main' -and [string]$canonicalInfo.address -eq 'canonical-owner' }
    Check "$mode preserves source metadata and readonly state" (
        $canonicalMetadata -and [bool]$virtualInfo.readOnly -and [string]$virtualInfo.kind -eq 'lab' -and
        [string]$virtualInfo.thread -eq $long -and [string]$virtualInfo.branch -eq 'lab/context') ''
}

Write-Host 'writable chat names remain strict'
$writableRoot = New-Case 'writable-invalid'
$badRow = New-TestRow $long 'Mutable chat' $false 'thread'
$badThrew = $null
try { $null = New-OrchThreadInfo -Root $writableRoot -Infos @($badRow) } catch { $badThrew = $_ }
Check 'a mutable invalid name is still rejected with the exact contract error' (
    $null -ne $badThrew -and [string]$badThrew.Exception.Message -eq $expected) ("message=" + $(if ($null -ne $badThrew) { $badThrew.Exception.Message } else { '<none>' }))

Write-Host 'normal writable profile and read-only row survive the same state build'
$normalRoot = New-Case 'normal-profile'
$null = New-Item -ItemType Directory -Path (Join-Path $normalRoot 'threads\normal') -Force
Write-Text (Join-Path $normalRoot 'handoff\normal.md') ("## Labs and paths`r`n- lab: A:\ZomberaTemp\orch-lab-normal`r`n")
Write-Text (Join-Path $normalRoot 'handoff\normal.status.md') ("next: ship the patch`r`nwaiting-on: root review`r`n")
$message = [ordered]@{
    id = 'm1'; utc = '2026-11-08T00:00:00.000Z'; from = 'user'; route = 'none'; text = 'hello'
    runDir = 'A:\ZomberaTemp\runs\one'; sessionId = 's1'; status = 'done'; ref = ''; sourceId = ''
}
Write-Text (Join-Path $normalRoot 'threads\normal\thread.jsonl') ((ConvertTo-Json -InputObject $message -Compress -Depth 6) + "`n")
$normalRow = New-TestRow 'normal' 'Normal Chat' $false 'thread'
$normalRow.model = 'claude'; $normalRow.branch = 'main'; $normalRow.address = 'normal'
$normalRow.thread = 'normal'; $normalRow.tokens = [long]7
$longRow2 = New-TestRow $long 'Lab context efficiency' $true 'lab'
$state = $null
try { $state = Get-OrchChatState -Root $normalRoot -Rows @($normalRow, $longRow2) } catch { $state = $null }
Check 'the mixed root builds a non-null chat' ($null -ne $state) ''
if ($null -ne $state) {
    $names = @($state.sidebar[0].rows | ForEach-Object { [string]$_.name })
    Check 'normal and read-only rows both stay in the sidebar' (
        @($names | Where-Object { $_ -eq 'normal' }).Count -eq 1 -and @($names | Where-Object { $_ -eq $long }).Count -eq 1) ''
    Check 'normal writable info still reads its handoff/status/runs' (
        [string]$state.info['normal'].next -eq 'ship the patch' -and
        [string]$state.info['normal'].waitingOn -eq 'root review' -and
        @($state.info['normal'].runs).Count -eq 1 -and
        [string]$state.info['normal'].handoffPath -like '*handoff\normal.md' -and
        @($state.info['normal'].labs).Count -eq 1) ''
    Check 'read-only info keeps metadata and no writable filesystem reads' (
        [bool]$state.info[$long].readOnly -and [string]$state.info[$long].handoffPath -eq '' -and
        @($state.info[$long].runs).Count -eq 0 -and [string]$state.info[$long].address -eq 'deepseek-lab') ''
}

Write-Host 'a chat build failure stops publication and preserves the last good files'
$failureRoot = New-Case 'failure'
$usage = Join-Path $failureRoot 'usage'
$null = New-Item -ItemType Directory -Path $usage -Force
$indexPath = Join-Path $usage 'index.html'
$livePath = Join-Path $usage 'live.json'
$servePath = Join-Path $failureRoot 'serve-state.json'
Write-Text $indexPath 'OLD-INDEX'
Write-Text $livePath 'OLD-LIVE'
Write-Text $servePath 'OLD-SERVE'
[IO.File]::SetLastWriteTimeUtc($indexPath, [datetime]'2026-11-01T00:00:00Z')
[IO.File]::SetLastWriteTimeUtc($livePath, [datetime]'2026-11-01T00:00:00Z')
[IO.File]::SetLastWriteTimeUtc($servePath, [datetime]'2026-11-01T00:00:00Z')
$oldFiles = @($indexPath, $livePath, $servePath)
$oldSnapshot = Get-FileSnapshot $oldFiles
function Read-OrchUsageNames { param($Root) return @{} }
function Read-OrchUsagePrices { param($Root) return $null }
function Read-OrchUsageSettings { param($Root) return [ordered]@{ dailyBudgetUsd = $null } }
function Get-OrchUsageTimeSuggestions { param($Root) return @() }
function Get-OrchUsageCliView { param($Records, $Running, $Suggestions, $SessionNames, $RunLabels, $NowUtc, $Ended) return [ordered]@{ availableIcons = @(); top50 = @(); unfinished = @() } }
function Get-OrchUsageTestHealth { param($Root) return [ordered]@{ available = $false; passed = 0; total = 0; failures = 0; records = @(); label = 'runs' } }
function Get-OrchDispatchSummary { param($Root) return [ordered]@{ inboxNew = 0; new = @() } }
function Get-OrchRowIcons { param($Provider, $Driver, $HasBlender, $Available) return @() }
function Test-OrchUsageCliBlenderSource { param($Cli, $Provider, $Key) return $false }
function Get-OrchUsageChatViewResult { param($Root) return [pscustomobject]@{ rows = @(); error = ''; codexError = '' } }
function Get-OrchUsageCodexRows { param($Rows) return @() }
function Get-OrchUsageOrchPanel { param($Root) return [ordered]@{ holds = @() } }
function Get-OrchUsageSlots { param($Root, $Chats, $Queue, $Holds, $EditorHolder) return @() }
function Get-OrchUsageStaleAfterSeconds { param($Root) return 300 }
function Test-OrchUsageUnderTest { param($Root) return $true }
function Get-OrchUsageUnityChecks { param($Root) return @() }
function Get-OrchUtc { return '2026-11-08T00:00:00Z' }
function Get-OrchUsageFleet { param($Root) return @() }
function Get-OrchComputeTileData { param($Root) return $null }
function Get-OrchOllamaPageData { param($Root) return $null }
function Get-OrchUsageMail { param($Root) return [ordered]@{ totalWaiting = 0; orchestratorWaiting = 0 } }
function Get-OrchBalanceView { param($Root) return $null }
function Get-OrchFxView { param($Root) return $null }
function Get-OrchUsageResources { param($Root, $Now) return [ordered]@{ sampleMs = 0 } }
function Get-OrchUsageProcessView { param($Totals, $Now, $Root, $Cli) return @() }
function Merge-OrchUsageCodexRows { param($Processes, $CodexRows) return @() }
function Get-OrchUsageActivityHours { param($Totals) return @() }
function Get-OrchUsageOverride { param($Root, $Name) return $null }
function Get-OrchChatState { param($Root, $Rows, [switch] $ServerMode) throw [InvalidOperationException]::new('private C:\secret prompt text') }
$totals = [pscustomobject]@{ days = @(); sessions = @(); runs = @(); cli = @(); cliRunning = @(); cliEnded = @(); checks = $null; models = @(); bookings = @() }
$now = [pscustomobject]@{ claude = @(); deepseek = @(); calls = @(); editor = [pscustomobject]@{ holder = $null; holds = @() }; decisions = @() }
$buildThrew = $null
try { $null = Write-OrchUsagePage -Root $failureRoot -Totals $totals -Now $now -Since '' -By 'test' } catch { $buildThrew = $_ }
Check 'a throwing chat build fails the page build with a sanitized cause type' (
    $null -ne $buildThrew -and [string]$buildThrew.Exception.Message -eq 'usage page: chat build failed (InvalidOperationException)' -and
    $buildThrew.Exception.Message.IndexOf('private', [StringComparison]::Ordinal) -lt 0 -and
    (Get-OrchExit $buildThrew) -eq 4) ("message=" + $(if ($null -ne $buildThrew) { $buildThrew.Exception.Message } else { '<none>' }))
Check 'a throwing chat build preserves index/live/serve-state bytes and timestamps' (Test-SnapshotSame $oldSnapshot $oldFiles) ''

Remove-Item Function:\Get-OrchChatState -Force
$missingThrew = $null
try { $null = Write-OrchUsagePage -Root $failureRoot -Totals $totals -Now $now -Since '' -By 'test' } catch { $missingThrew = $_ }
Check 'a missing chat builder is a failure, not a fresh empty page' (
    $null -ne $missingThrew -and [string]$missingThrew.Exception.Message -eq 'usage page: chat state builder is unavailable' -and
    (Get-OrchExit $missingThrew) -eq 4) ("message=" + $(if ($null -ne $missingThrew) { $missingThrew.Exception.Message } else { '<none>' }))
Check 'a missing chat builder preserves the last good files' (Test-SnapshotSame $oldSnapshot $oldFiles) ''

function Get-OrchUsageViewData { param($Root, $Totals, $Now, $Since, $By) return [ordered]@{ chat = $null; generatedUtc = '2026-11-08T00:00:00Z' } }
$nullThrew = $null
try { $null = Write-OrchUsagePage -Root $failureRoot -Totals $totals -Now $now -Since '' -By 'test' } catch { $nullThrew = $_ }
Check 'a null chat is rejected before live.json/index.html publication' (
    $null -ne $nullThrew -and [string]$nullThrew.Exception.Message -eq 'usage page: chat state is unavailable; keeping the last good page' -and
    (Get-OrchExit $nullThrew) -eq 4) ("message=" + $(if ($null -ne $nullThrew) { $nullThrew.Exception.Message } else { '<none>' }))
Check 'a null chat preserves the last good files' (Test-SnapshotSame $oldSnapshot $oldFiles) ''
$freshRoot = New-Case 'failure-fresh'
try { $null = Write-OrchUsagePage -Root $freshRoot -Totals $totals -Now $now -Since '' -By 'test' } catch { }
Check 'a failed build creates no fresh index.html/live.json/usage directory' (
    -not [IO.File]::Exists((Join-Path $freshRoot 'usage\index.html')) -and
    -not [IO.File]::Exists((Join-Path $freshRoot 'usage\live.json')) -and
    -not [IO.Directory]::Exists((Join-Path $freshRoot 'usage'))) ''

Write-Host 'a non-null chat renders the full page data with the normal and read-only rows intact'
function Get-OrchUsagePageBody {
    param($View)
    return '<!doctype html><html><body><div id="chat">' + (Get-OrchUsageChatTabHtml -Data $View.chat -IncludeData) + '</div><script type="application/json" id="usage-data">__DATA__</script><span>__BUILD_MS__</span></body></html>'
}
function Get-OrchUsageViewData { param($Root, $Totals, $Now, $Since, $By) return $script:pageView }
$script:pageView = [ordered]@{
    generatedUtc = '2026-11-08T00:00:00Z'; sessions = @(); runs = @(); bookings = @()
    results = @(); processes = @(); chat = $state
}
$successRoot = New-Case 'success'
$written = Write-OrchUsagePage -Root $successRoot -Totals $totals -Now $now -Since '' -By 'test'
$writtenPath = [IO.Path]::GetFullPath($written.Path)
$writtenHtml = [IO.File]::ReadAllText($writtenPath, [Text.Encoding]::UTF8)
$writtenLive = [IO.File]::ReadAllText((Join-Path $successRoot 'usage\live.json'), [Text.Encoding]::UTF8)
$dataMatch = [regex]::Match($writtenHtml, '(?s)<script type="application/json" id="usage-data">(.*?)</script>')
$pageData = $null
if ($dataMatch.Success) { try { $pageData = ConvertFrom-Json -InputObject $dataMatch.Groups[1].Value -ErrorAction Stop } catch { $pageData = $null } }
Check 'the written page and live.json both exist' (
    [IO.File]::Exists($writtenPath) -and [IO.File]::Exists((Join-Path $successRoot 'usage\live.json')) -and [int]$written.Bytes -gt 0) ''
Check 'the embedded DATA chat is non-null and keeps both rows' (
    $null -ne $pageData -and $null -ne $pageData.chat -and
    @($pageData.chat.sidebar[0].rows | Where-Object { [string]$_.name -eq 'normal' }).Count -eq 1 -and
    @($pageData.chat.sidebar[0].rows | Where-Object { [string]$_.name -eq $long }).Count -eq 1) ''
Check 'the embedded normal profile still has its next/runs and the read-only row is marked' (
    $null -ne $pageData -and [string]$pageData.chat.info.normal.next -eq 'ship the patch' -and
    @($pageData.chat.info.normal.runs).Count -eq 1 -and
    [bool]$pageData.chat.info.$long.readOnly) ''
Check 'live.json carries the same non-null chat section' (
    $writtenLive.IndexOf('"chat"', [StringComparison]::Ordinal) -ge 0 -and
    $writtenLive.IndexOf($long, [StringComparison]::Ordinal) -ge 0) ''

Write-Host ''
Write-Host ("refresh-null: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
