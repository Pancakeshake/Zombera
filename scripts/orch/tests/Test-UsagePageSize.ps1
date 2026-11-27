# Test-UsagePageSize.ps1 - T22c r3: the page embeds the chat view once, bounds the lab
# rows to recent/running labs with a newest-first cap, and the size fallback really
# replaces the single DATA copy and shrinks the page. Windows PowerShell 5.1 only.
# Every fixture is under this lab's test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-page-size-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-TestPath([string] $Path) {
    if ([string]::IsNullOrWhiteSpace($Path)) { throw 'refusing an empty test path' }
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside test-state: $full" }
    return $full
}
$root = Assert-TestPath $StateRoot
$null = [IO.Directory]::CreateDirectory($root)
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Detected, [string] $Detail = '') { Check ("must-detect: " + $What) $Detected $Detail }
function New-Dir([string] $Path) {
    $full = Assert-TestPath $Path
    if (-not [IO.Directory]::Exists($full)) { $null = [IO.Directory]::CreateDirectory($full) }
    return $full
}
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Get-JsonBytes($Value) {
    $json = ConvertTo-Json -InputObject $Value -Depth 18 -Compress
    return ((New-Object Text.UTF8Encoding($false)).GetBytes($json)).Length
}
function New-LongTitle([string] $Tag) {
    $text = 'realistic lab title for ' + $Tag + ' '
    while ($text.Length -lt 200) { $text += 'with a long descriptive tail ' }
    return $text.Substring(0, 200)
}
function New-LabFixture([string] $LabsRoot, [int] $Count, [datetime] $BaseUtc, [int] $RunCount = 1) {
    $map = @{}
    for ($l = 1; $l -le $Count; $l++) {
        $labName = 'lab-{0:d3}' -f $l
        $labDir = New-Dir (Join-Path $LabsRoot $labName)
        Write-Text (Join-Path $labDir ('brief-orch-' + $labName + '.md')) ('# Brief ' + $labName + ': ' + (New-LongTitle $labName) + "`n")
        $newest = $BaseUtc.AddMinutes(-$l)
        for ($r = 0; $r -lt $RunCount; $r++) {
            $when = $newest.AddDays(-($r * 2))
            $runName = $when.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + [string](9000 + $r)
            $runDir = New-Dir (Join-Path $labDir $runName)
            $taskHead = ('Task for ' + $labName + ' run ' + [string]$r + ' ') + (New-LongTitle ('run ' + $labName))
            Write-Text (Join-Path $runDir 'task.txt') ($taskHead.Substring(0, 200) + "`n")
            Write-Text (Join-Path $runDir 'summary.txt') ('summary for ' + $labName + ' ' + [string]$r + "`n")
            $finalPath = Assert-TestPath (Join-Path $runDir 'final.txt')
            Write-Text $finalPath "done`n"
            [IO.File]::SetLastWriteTimeUtc($finalPath, $when)
            if ($r -eq 0) { $map[$labName] = $runName }
        }
    }
    return $map
}

# Load the real readers once.
$orchDir = Join-Path $labRoot 'scripts\orch'
$modules = @(
    'OrchStore.ps1', 'OrchStoreWrite.ps1', 'OrchChats.ps1', 'OrchThreads.ps1',
    'OrchThreadsTurns.ps1', 'OrchThreadsDelegations.ps1', 'OrchChatAttribution.ps1',
    'OrchChatTree.ps1', 'OrchThreadState.ps1', 'OrchChatDeepSeekLabsCache.ps1',
    'OrchChatDeepSeekLabsText.ps1', 'OrchChatDeepSeekLabs.ps1', 'OrchChatDeepSeek.ps1',
    'OrchUsagePageWrite.ps1'
)
foreach ($module in $modules) {
    $path = Join-Path $orchDir $module
    if (-not [IO.File]::Exists($path)) { throw "missing module: $path" }
    . $path
}
Check 'the lab day setting defaults to 3' ([int]$script:OrchChatDeepSeekLabDays -eq 3) ("days=$($script:OrchChatDeepSeekLabDays)")
Check 'the lab limit setting defaults to 60' ([int]$script:OrchChatDeepSeekLabLimit -eq 60) ("limit=$($script:OrchChatDeepSeekLabLimit)")

Write-Host 'fixture: 180 labs, 720 runs, 200-character titles'
$labsRoot = New-Dir (Join-Path $root 'labs')
$cacheRoot = New-Dir (Join-Path $root 'cache')
$bridgeRoot = New-Dir (Join-Path $root 'bridge-empty')
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $labsRoot '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = $cacheRoot
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = $bridgeRoot
$env:ORCH_TEST_CHATS_BRIDGE_ROOT = $bridgeRoot
$script:newestRunByLab = New-LabFixture $labsRoot 180 ([DateTime]::UtcNow.AddHours(-2)) 4

Write-Host 'bounded: 60 newest labs, every kept lab keeps its newest run, titles capped'
$bounded = Add-OrchChatDeepSeekInfos -Root $root -Infos @()
$boundedRows = @($bounded.infos)
$labRows = @($boundedRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$runRows = @($boundedRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
$summaryRows = @($boundedRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-summary' })
$boundedBytes = Get-JsonBytes $boundedRows
Check 'the lab rows stay at the 60 default' ($labRows.Count -eq 60) ("labs=$($labRows.Count)")
Check 'the lab runs stay at the 60 default' ($runRows.Count -eq 60) ("runs=$($runRows.Count)")
Check 'the newest 60 labs are kept, newest first' ($labRows.Count -eq 60 -and ([string]$labRows[0].title).IndexOf('lab-001', [StringComparison]::Ordinal) -ge 0 -and ([string]$labRows[59].title).IndexOf('lab-060', [StringComparison]::Ordinal) -ge 0) ("first=" + [string]$labRows[0].title + " last=" + [string]$labRows[59].title)
Check 'one summary row names the 120 labs with no row' ($summaryRows.Count -eq 1 -and [string]$summaryRows[0].title -eq '120 older labs') ("summary=" + $(if ($summaryRows.Count -gt 0) { [string]$summaryRows[0].title } else { '<none>' }))
$missingChild = @()
$wrongNewest = @()
foreach ($lab in $labRows) {
    $children = @($runRows | Where-Object { [string]$_.parent -eq [string]$lab.name })
    if ($children.Count -eq 0) { $missingChild += [string]$lab.name; continue }
    $labKey = ([string]$lab.name) -replace '^lab-', ''
    $expected = [string]$script:newestRunByLab[$labKey]
    $hit = $false
    foreach ($child in $children) {
        if (([string]$child.run).EndsWith($expected, [StringComparison]::OrdinalIgnoreCase)) { $hit = $true; break }
    }
    if (-not $hit) { $wrongNewest += ($labKey + '=' + $expected) }
}
Check 'every kept lab group keeps at least one run' ($missingChild.Count -eq 0) ("missing=" + ($missingChild -join ','))
Check 'the kept child is the actual newest run' ($wrongNewest.Count -eq 0) ("wrong=" + ($wrongNewest -join ','))
$badTitle = @($boundedRows | Where-Object { ([string]$_.title).Length -gt 160 })
Check 'every embedded title is capped at 160 characters' ($badTitle.Count -eq 0) ("over=$($badTitle.Count)")
$badRunTitle = @($runRows | Where-Object { ([string]$_.title).Length -gt 160 -or -not ([string]$_.title).EndsWith('...', [StringComparison]::Ordinal) })
Check 'every truncated run title ends in an ellipsis' ($badRunTitle.Count -eq 0) ("bad=$($badRunTitle.Count)")
$badLabTitle = @($labRows | Where-Object { ([string]$_.title).Length -gt 160 -or ([string]$_.title) -notmatch '\(3 older runs\)\.\.\.$' })
Check 'every truncated lab title ends in the older-run note plus an ellipsis' ($badLabTitle.Count -eq 0) ("bad=$($badLabTitle.Count)")
$olderNotes = @($labRows | Where-Object { ([string]$_.title) -match '\(3 older runs\)' })
Check 'older runs collapse into the per-lab text count' ($olderNotes.Count -eq 60) ("notes=$($olderNotes.Count)")
Check 'the bounded DeepSeek rows serialize to at most 250 KB' ($boundedBytes -le 250 * 1024) ("bytes=$($boundedBytes)")
Check 'the bounded reader reports the older runs it left out' ([int]$bounded.omitted -eq 180) ("omitted=$($bounded.omitted)")

Write-Host 'must-detect: disabling both caps brings back all 180 labs and 720 runs'
$unbounded = Add-OrchChatDeepSeekInfos -Root $root -Infos @() -LabRunLimit 0 -LabDays 0 -LabLimit 0
$unboundedRows = @($unbounded.infos)
$unboundedRuns = @($unboundedRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
$unboundedLabs = @($unboundedRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$unboundedBytes = Get-JsonBytes $unboundedRows
MustDetect 'all 720 lab runs come back when the run cap is disabled' ($unboundedRuns.Count -eq 720) ("runs=$($unboundedRuns.Count)")
MustDetect 'the unbounded rows serialize above 250 KB' ($unboundedBytes -gt 250 * 1024) ("bytes=$($unboundedBytes)")
MustDetect 'an unbounded lab list embeds more than 60 lab rows' ($unboundedLabs.Count -eq 180) ("labs=$($unboundedLabs.Count)")

Write-Host 'fixture: 250 recent labs plus one lab whose only run is 10 days old'
$labs250 = New-Dir (Join-Path $root 'labs-250')
$cache250 = New-Dir (Join-Path $root 'cache-250')
$null = New-LabFixture $labs250 250 ([DateTime]::UtcNow.AddHours(-1)) 1
$oldLabs = New-Dir (Join-Path $root 'old-labs')
$oldDir = New-Dir (Join-Path $oldLabs 'old-lab')
Write-Text (Join-Path $oldDir 'brief-old.md') "# Brief old lab: nothing recent`n"
$oldWhen = [DateTime]::UtcNow.AddDays(-10)
$oldRun = New-Dir (Join-Path $oldDir ($oldWhen.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-7001'))
Write-Text (Join-Path $oldRun 'task.txt') "old task`n"
Write-Text (Join-Path $oldRun 'summary.txt') "done`n"
$oldFinal = Assert-TestPath (Join-Path $oldRun 'final.txt')
Write-Text $oldFinal "done`n"
[IO.File]::SetLastWriteTimeUtc($oldFinal, $oldWhen)

$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $labs250 '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = $cache250
$capDefault = Add-OrchChatDeepSeekInfos -Root $root -Infos @()
$capRows = @($capDefault.infos)
$capLabs = @($capRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$capRuns = @($capRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
$capSummary = @($capRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-summary' })
Check '250 recent labs still cap at 60 lab rows' ($capLabs.Count -eq 60) ("labs=$($capLabs.Count)")
Check '250 recent labs keep 60 newest-first runs' ($capRuns.Count -eq 60 -and ([string]$capLabs[0].title).IndexOf('lab-001', [StringComparison]::Ordinal) -ge 0) ("runs=$($capRuns.Count) first=" + [string]$capLabs[0].title)
Check '250 recent labs collapse 190 into one summary row' ($capSummary.Count -eq 1 -and [string]$capSummary[0].title -eq '190 older labs') ("summary=" + $(if ($capSummary.Count -gt 0) { [string]$capSummary[0].title } else { '<none>' }))
$cap25 = Add-OrchChatDeepSeekInfos -Root $root -Infos @() -LabLimit 25
$cap25Labs = @($cap25.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$cap25Summary = @($cap25.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-summary' })
Check 'an explicit -LabLimit 25 keeps 25 labs and names 225 older labs' ($cap25Labs.Count -eq 25 -and $cap25Summary.Count -eq 1 -and [string]$cap25Summary[0].title -eq '225 older labs') ("labs=$($cap25Labs.Count) summary=" + $(if ($cap25Summary.Count -gt 0) { [string]$cap25Summary[0].title } else { '<none>' }))
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $oldLabs '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = (New-Dir (Join-Path $root 'cache-old'))
$oldDefault = Add-OrchChatDeepSeekInfos -Root $root -Infos @()
$oldDefaultLabs = @($oldDefault.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$oldDefaultSummary = @($oldDefault.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-summary' })
Check 'a lab with no run in 3 days gets no lab row, only the summary' ($oldDefaultLabs.Count -eq 0 -and $oldDefaultSummary.Count -eq 1 -and [string]$oldDefaultSummary[0].title -eq '1 older labs') ("labs=$($oldDefaultLabs.Count) summary=" + $(if ($oldDefaultSummary.Count -gt 0) { [string]$oldDefaultSummary[0].title } else { '<none>' }))
$oldIncluded = Add-OrchChatDeepSeekInfos -Root $root -Infos @() -LabDays 0 -LabLimit 0
$oldIncludedLabs = @($oldIncluded.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
Check '-LabDays 0 includes the old lab' ($oldIncludedLabs.Count -eq 1) ("labs=$($oldIncludedLabs.Count)")
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $labs250 '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = $cache250
$unboundedLabs250 = Add-OrchChatDeepSeekInfos -Root $root -Infos @() -LabDays 0 -LabLimit 0
$unbounded250 = @($unboundedLabs250.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
MustDetect 'the 250-lab list is over the cap when the lab cap is disabled' ($unbounded250.Count -eq 250) ("labs=$($unbounded250.Count)")

Write-Host 'single embed: the full page carries the chat view once'
$pageModules = @(
    'OrchUsageRead.ps1', 'OrchUsageCli.ps1', 'OrchUsageCliView.ps1', 'OrchUsageCliPage.ps1',
    'OrchUsagePage.ps1', 'OrchUsagePageChatScript.ps1', 'OrchUsagePageScript.ps1',
    'OrchUsagePageHtml.ps1', 'OrchUsageRunningTab.ps1', 'OrchUsagePageStyle.ps1'
)
foreach ($module in $pageModules) {
    $path = Join-Path $orchDir $module
    if (-not [IO.File]::Exists($path)) { throw "missing page module: $path" }
    . $path
}
function Get-OrchUsageRunningTab { param($Processes, $Unfinished) return [pscustomobject]@{ Count = 0; Html = '<div id="running-list"></div>' } }
function Get-OrchUsageSlowestHtml { param($Cli) return '<div id="slowest"></div>' }
function Get-OrchUsageFleetHtml { param($Fleet) return '<div id="fleet"></div>' }
function Get-OrchComputeTileHtml { param($Compute) return '<div id="compute"></div>' }
function Get-OrchOllamaUsageHtml { param($Ollama) return '<div id="ollama"></div>' }
function Get-OrchUsageResourcesHtml { param($Resources) return '<div id="resources-card"></div>' }
function Get-OrchUsageSlotsHtml { param($View) return '<section class="panel" id="panel-slots"></section>' }
function Get-OrchUsageSlotsTabLabel { param($Slots) return 'Slots' }
function Get-OrchUsageBalanceTileHtml { param($View) return '<div id="balance"></div>' }
function Get-OrchUsageCliTablesHtml { param($Cli) return '<div id="cli"></div>' }
function Get-OrchUsageProviderLogoFlagsJson { return '{}' }
function Get-OrchUsageLogoDataUri { param($Name) return '' }
function Get-OrchUsageIconSpans { param($Icons) return '' }
function Get-OrchChatThreadsSnapshot { param($Root, $Last) return @() }
function New-ChatPageView([object] $Chat) {
    return [ordered]@{
        testData = $false; processes = @(); cliUnfinished = @(); cli = $null; holds = @()
        dispatch = [ordered]@{ inboxNew = 0 }; fleet = $null; compute = $null; ollama = $null; resources = $null; slots = $null
        sessions = @(); spend = [ordered]@{ cost = 0; missing = @(); budgetSet = $false }
        tokens = [ordered]@{ total = 0; messages = 0; input = 0; output = 0 }
        agents = [ordered]@{ working = 0; knownToday = 0; waiting = 0; editorSlots = '0 / 1'; editorText = 'free' }
        testHealth = [ordered]@{ available = $false; passed = 0; total = 0; failures = 0; label = 'runs' }
        mail = [ordered]@{ totalWaiting = 0; orchestratorWaiting = 0 }; localNow = '05:00'; chat = $Chat
    }
}
$marker = [ordered]@{ name = 'CHAT-UNIQUE-ROW'; title = 'CHAT-UNIQUE-ROW'; parent = 'grandplan'; depth = 1; state = 'idle'; driver = 'deepseek'; kind = 'lab'; readOnly = $true; lastUtc = '' }
$markerRows = @($capRows) + $marker
$chatData = [ordered]@{ sidebar = @([ordered]@{ group = 'Grand Orchestrator'; root = 'grandplan'; rows = @($markerRows); deepSeekOmitted = 0 }); info = @{}; threads = @{}; orch = @{}; serverMode = $false; chatsError = ''; board = @() }
$script:PageViewFactory = { New-ChatPageView $chatData }
function Get-OrchUsageViewData { param($Root, $Totals, $Now, $Since, $By) return (& $script:PageViewFactory) }
function Add-OrchUsageLive { param($Root, $View) return $View }
$pageRoot = New-Dir (Join-Path $root 'single-embed')
$single = Write-OrchUsagePage -Root $pageRoot -Totals $null -Now $null -Since '' -By 'test'
$singleFile = [IO.File]::ReadAllText([IO.Path]::GetFullPath($single.Path), [Text.Encoding]::UTF8)
$singleChatCopies = ([regex]::Matches($singleFile, 'id="orch-chat-data"')).Count
$singleUsageCopies = ([regex]::Matches($singleFile, 'id="usage-data"')).Count
$singleMarkers = ([regex]::Matches($singleFile, '"name":"CHAT-UNIQUE-ROW"')).Count
Check 'the full page has no #orch-chat-data body copy' ($singleChatCopies -eq 0) ("copies=$($singleChatCopies)")
Check 'the full page has exactly one usage-data carrier' ($singleUsageCopies -eq 1) ("copies=$($singleUsageCopies)")
Check 'the chat rows appear exactly once in the rendered page' ($singleMarkers -eq 1) ("markers=$($singleMarkers)")
Check 'the real-scale 250-lab page is under 1,500,000 bytes' ([int]$single.Bytes -le 1500000) ("bytes=$($single.Bytes)")
Check 'the real-scale page did not need the fallback' ([bool]$single.Fallback -eq $false) ("fallback=$($single.Fallback)")

Write-Host 'must-detect: a double-embedded page is caught'
function Get-OrchChatRowCopies([string] $Html) { return ([regex]::Matches($Html, '"name":"CHAT-UNIQUE-ROW"')).Count }
$chatJson = ConvertTo-OrchUsagePageJson ([ordered]@{ chat = $chatData })
$doubleFile = $singleFile.Replace('</body>', '<script type="application/json" id="orch-chat-data">' + $chatJson + '</script></body>')
MustDetect 'the detector sees one chat copy in the real page and two in the double page' ((Get-OrchChatRowCopies $singleFile) -eq 1 -and (Get-OrchChatRowCopies $doubleFile) -eq 2) ("single=$(Get-OrchChatRowCopies $singleFile) double=$(Get-OrchChatRowCopies $doubleFile)")
MustDetect 'the double page has an #orch-chat-data body copy' (([regex]::Matches($doubleFile, 'id="orch-chat-data"')).Count -eq 1) ''

Write-Host 'small fixture: the 60 default and a finite override'
$smallLabs = New-Dir (Join-Path $root 'small-labs')
$smallCache = New-Dir (Join-Path $root 'small-cache')
$smallBase = [DateTime]::UtcNow.AddHours(-1)
for ($l = 1; $l -le 6; $l++) {
    $labName = 'small-{0:d2}' -f $l
    $labDir = New-Dir (Join-Path $smallLabs $labName)
    Write-Text (Join-Path $labDir ('brief-' + $labName + '.md')) ('# Brief ' + $labName + ': small cap lab' + "`n")
    for ($r = 0; $r -lt 12; $r++) {
        $when = $smallBase.AddMinutes(-($l * 2 + $r * 10))
        $runName = $when.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + [string](8000 + $r)
        $runDir = New-Dir (Join-Path $labDir $runName)
        Write-Text (Join-Path $runDir 'task.txt') ('small task ' + $labName + ' ' + [string]$r + "`n")
        Write-Text (Join-Path $runDir 'summary.txt') "done`n"
        $smallFinal = Assert-TestPath (Join-Path $runDir 'final.txt')
        Write-Text $smallFinal "done`n"
        [IO.File]::SetLastWriteTimeUtc($smallFinal, $when)
    }
}
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $smallLabs '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = $smallCache
$smallDefault = Add-OrchChatDeepSeekInfos -Root $root -Infos @()
$smallDefaultRuns = @($smallDefault.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
Check 'a 6-lab fixture keeps exactly the 60 default runs' ($smallDefaultRuns.Count -eq 60) ("runs=$($smallDefaultRuns.Count)")
Check 'the 6-lab fixture reports the 12 older runs' ([int]$smallDefault.omitted -eq 12) ("omitted=$($smallDefault.omitted)")
$smallOverride = Add-OrchChatDeepSeekInfos -Root $root -Infos @() -LabRunLimit 10
$smallOverrideRuns = @($smallOverride.infos | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
Check 'a finite -LabRunLimit 10 override keeps 10 runs' ($smallOverrideRuns.Count -eq 10) ("runs=$($smallOverrideRuns.Count)")
Check 'the 6-lab override reports the 62 older runs' ([int]$smallOverride.omitted -eq 62) ("omitted=$($smallOverride.omitted)")
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $labsRoot '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = $cacheRoot

Write-Host 'fallback: a >2 MB view shrinks under 2 MB and replaces the single DATA copy'
function Get-OrchUsagePageBody {
    param($View)
    return '<!doctype html><html><body><script type="application/json" id="usage-data">__DATA__</script><span>__BUILD_MS__</span></body></html>'
}
function New-FallbackView {
    param([int] $RunCount, [int] $BlobChars)
    $rows = @()
    $labCount = [int][Math]::Ceiling($RunCount / 3.0)
    for ($l = 0; $l -lt $labCount; $l++) {
        $rows += ,([ordered]@{
            name = ('fallback-lab-' + $l); title = ('Fallback lab ' + $l + ' (2 older runs)...'); kind = 'lab'; parent = 'deepseek-fleet'
            state = 'idle'; lastUtc = ([DateTime]::UtcNow.ToString('o')); carrier = 'deepseek'; driver = 'deepseek'
        })
    }
    for ($r = 0; $r -lt $RunCount; $r++) {
        $marker = $(if ($r -lt 20) { 'KEPT-' } else { 'DROPPED-' }) + ('{0:d3}' -f $r)
        $blob = $marker + ('x' * [Math]::Max(0, $BlobChars - $marker.Length))
        $rows += ,([ordered]@{
            name = ('fallback-run-' + ('{0:d3}' -f $r)); title = $marker; kind = 'lab-run'
            parent = ('fallback-lab-' + [int][Math]::Floor($r / 3)); state = 'idle'
            lastUtc = ([DateTime]::UtcNow.AddMinutes(-$r).ToString('o')); carrier = 'deepseek'; driver = 'deepseek'
            blob = $blob
        })
    }
    $sidebar = @([ordered]@{ group = 'Grand Orchestrator'; root = 'grandplan'; rows = @($rows); deepSeekOmitted = 0 })
    return [ordered]@{
        sessions = @(); runs = @(); bookings = @(); results = @(); processes = @()
        chat = [ordered]@{ sidebar = $sidebar; deepSeekOmitted = 0 }
    }
}
$script:PageViewFactory = { New-FallbackView 120 40000 }
$bigView = New-FallbackView 120 40000
$beforeTrim = Get-JsonBytes $bigView
$trimCopy = New-FallbackView 120 40000
$removed = Limit-OrchUsagePageView -View $trimCopy
$afterTrim = Get-JsonBytes $trimCopy
Check 'the fixture starts above the 2 MB cap' ($beforeTrim -ge 2 * 1024 * 1024) ("before=$beforeTrim")
Check 'the fallback drops the lab rows to the smaller cap' ([int]$removed -eq 100) ("removed=$($removed)")
Check 'the fallback ends under the 2 MB cap' ($afterTrim -lt 2 * 1024 * 1024) ("after=$($afterTrim)")
$fallbackRoot = New-Dir (Join-Path $root 'fallback-write')
$written = Write-OrchUsagePage -Root $fallbackRoot -Totals $null -Now $null -Since '' -By 'test'
$writtenFile = [IO.File]::ReadAllText([IO.Path]::GetFullPath($written.Path), [Text.Encoding]::UTF8)
Check 'the written page is under the 2 MB cap' ([int]$written.Bytes -lt 2 * 1024 * 1024) ("bytes=$($written.Bytes)")
Check 'the fallback flags itself as fired' ([bool]$written.Fallback -eq $true) ("fallback=$($written.Fallback)")
Check 'the written single DATA copy is the trimmed view, not the first insert' ($writtenFile.IndexOf('DROPPED-', [StringComparison]::Ordinal) -lt 0) ''
Check 'the trimmed run and lab rows are present once' ($writtenFile.IndexOf('DROPPED-', [StringComparison]::Ordinal) -lt 0 -and (([regex]::Matches($writtenFile, '"title":"KEPT-000"')).Count -eq 1) -and $writtenFile.IndexOf('older runs)', [StringComparison]::Ordinal) -ge 0) ''
Check 'the fallback keeps one older-run note per lab' ($writtenFile.IndexOf('older runs) (', [StringComparison]::Ordinal) -lt 0) ''

Write-Host 'must-detect: the old Replace-on-replaced-HTML fallback never shrinks'
$oldTemplate = '<html><script type="application/json" id="usage-data">__DATA__</script></html>'
$oldBig = New-OrchUsagePageHtml -Template $oldTemplate -View $bigView
$oldSmall = '{"trimmed":true}'
$oldAfter = $oldBig.Replace('__DATA__', $oldSmall)
$fixedAfter = New-OrchUsagePageDocument -View $trimCopy -BuildMs '0'
MustDetect 'the old path leaves the first JSON in place' ($oldAfter.Length -eq $oldBig.Length -and $oldAfter.IndexOf($oldSmall, [StringComparison]::Ordinal) -lt 0 -and $oldAfter.IndexOf('DROPPED-', [StringComparison]::Ordinal) -ge 0) ("before=$($oldBig.Length) after=$($oldAfter.Length)")
MustDetect 'the old path stays above 2 MB while the rebuilt document is below it' ($oldAfter.Length -ge 2 * 1024 * 1024 -and $fixedAfter.Length -lt 2 * 1024 * 1024) ("old=$($oldAfter.Length) fixed=$($fixedAfter.Length)")

Write-Host 'still over the cap after trimming: exit code 4'
$script:PageViewFactory = {
    $sessions = @()
    for ($i = 0; $i -lt 30; $i++) { $sessions += ,([ordered]@{ id = ('huge-' + $i); blob = ('y' * 250000) }) }
    return [ordered]@{ sessions = @($sessions); runs = @(); bookings = @(); results = @(); processes = @(); chat = [ordered]@{} }
}
$throwRoot = New-Dir (Join-Path $root 'throw-write')
$thrown = $null
try { $null = Write-OrchUsagePage -Root $throwRoot -Totals $null -Now $null -Since '' -By 'test' } catch { $thrown = $_ }
$exitCode = 0
if ($null -ne $thrown -and $null -ne $thrown.Exception.Data['OrchExit']) { $exitCode = [int]$thrown.Exception.Data['OrchExit'] }
Check 'a view still over 2 MB after trimming throws exit code 4' ($exitCode -eq 4) ("exit=$exitCode message=" + $(if ($null -ne $thrown) { $thrown.Exception.Message } else { '<none>' }))
Check 'the throwing page wrote no index.html' (-not [IO.File]::Exists((Join-Path $throwRoot 'usage\index.html'))) ''

Write-Host ''
Write-Host ("usage page size: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
