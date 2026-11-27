# Test-ChatDeepSeekLabs.ps1 - T22c lab-row feed: one row per lab, its runs as
# read-only children, attribution to the owning chat or DeepSeek fleet, and the
# T22a live bridge row kept. Windows PowerShell 5.1 only. Every fixture is under
# the lab test-state; the snapshot is never written.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-deepseek-labs-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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
function New-Utc([int] $MinutesAgo = 1) {
    return [DateTime]::UtcNow.AddMinutes(-$MinutesAgo).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}
# Timestamp names, recent enough for the 24 h window; the sequence keeps them unique.
$script:FixtureNow = Get-Date
function New-RunName([int] $MinutesAgo, [int] $Sequence) {
    return $script:FixtureNow.AddMinutes(-$MinutesAgo).ToString('yyyyMMdd-HHmmss') + '-' + $Sequence
}
function New-LabRun([string] $LabDir, [string] $Run, [string] $Address, [string] $Task, [bool] $Ended) {
    $dir = New-Dir (Join-Path $LabDir $Run)
    Write-Text (Join-Path $dir 'task.txt') ($Task + "`n")
    if (-not [string]::IsNullOrWhiteSpace($Address)) { Write-Text (Join-Path $dir 'address.txt') ($Address + "`n") }
    Write-Text (Join-Path $dir 'summary.txt') "done`n"
    if ($Ended) { Write-Text (Join-Path $dir 'final.txt') "done`n" }
    return $dir
}
function New-ChatInfo([string] $Name, [string] $Title, [string] $Parent = 'grandplan', [int] $Depth = 1) {
    return [pscustomobject]@{
        name = $Name; title = $Title; state = 'idle'; carrier = 'claude'; driver = 'claude'
        spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = ('s-' + $Name); cliSessionId = ('c-' + $Name)
        parent = $Parent; depth = $Depth; lastUtc = (New-Utc 1); status = ''; needsAction = ''
        isArchived = $false; pending = $false; model = 'claude'
    }
}
function Find-LabRow($Rows, [string] $Lab, [string] $Needle) {
    foreach ($r in @($Rows)) {
        if ($null -eq $r -or [string]$r.kind -ne 'lab') { continue }
        if ([string]$r.name -ieq $Lab) { return $r }
        if (([string]$r.title).IndexOf($Needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $r }
    }
    return $null
}
function Find-LabRun($Rows, [string] $RunName) {
    foreach ($r in @($Rows)) {
        if ($null -eq $r -or [string]$r.kind -ne 'lab-run') { continue }
        if (([string]$r.run).IndexOf($RunName, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
            ([string]$r.name).IndexOf($RunName, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $r }
    }
    return $null
}
# Every file under the fixture, minus the cache folder, so a read can be proved read-only.
function Get-TreeFiles([string] $Dir, [string[]] $Exclude = @()) {
    $full = Assert-TestPath $Dir
    if (-not [IO.Directory]::Exists($full)) { return @() }
    $files = @([IO.Directory]::GetFiles($full, '*', [IO.SearchOption]::AllDirectories))
    $keep = @()
    foreach ($f in @($files)) {
        $skip = $false
        foreach ($x in @($Exclude)) {
            if ([string]::IsNullOrWhiteSpace($x)) { continue }
            $prefix = [IO.Path]::GetFullPath($x).TrimEnd('\') + '\'
            if ($f.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { $skip = $true; break }
        }
        if (-not $skip) { $keep += $f }
    }
    return @($keep | Sort-Object)
}
# The integration hook is one call; the copy is neutralized by replacing that exact
# logical line (a trailing backtick belongs to it) with an empty result object.
function Disable-CopiedLabHook([string] $Path) {
    $full = Assert-TestPath $Path
    $lines = @([IO.File]::ReadAllLines($full, [Text.Encoding]::UTF8))
    $hook = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = [string]$lines[$i]
        if ($line -match '^\s*function\s+Get-OrchChatDeepSeekLabRows\b') { continue }
        if ($line -notmatch '\bGet-OrchChatDeepSeekLabRows\b') { continue }
        if ($line -match '\bGet-Command\b') { continue }
        $hook = $i
        break
    }
    if ($hook -lt 0) { throw 'must-detect: the lab-row hook line was not found in the copied OrchChatDeepSeek.ps1' }
    $varMatch = [regex]::Match([string]$lines[$hook], '^\s*(?<var>\$[A-Za-z_][A-Za-z0-9_]*)\s*=')
    if (-not $varMatch.Success) {
        # A call wrapped in try/foreach still has to be neutralized; swap the callee
        # for an empty-returning stub and leave the surrounding syntax untouched.
        $lines[$hook] = ([string]$lines[$hook]).Replace('Get-OrchChatDeepSeekLabRows', 'Get-OrchChatDeepSeekLabRowsEmpty')
        [IO.File]::WriteAllText($full, (($lines -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
        return
    }
    $indent = [regex]::Match([string]$lines[$hook], '^\s*').Value
    $target = [string]$varMatch.Groups['var'].Value
    $replacement = $indent + $target + ' = [pscustomobject]@{ rows = @(); omitted = 0; total = 0; labs = @(); stats = $null }'
    $end = $hook
    while ($end -lt ($lines.Count - 1) -and ([string]$lines[$end]).TrimEnd().EndsWith('`')) { $end++ }
    $newLines = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $hook; $i++) { $newLines.Add([string]$lines[$i]) }
    $newLines.Add($replacement)
    for ($i = $end + 1; $i -lt $lines.Count; $i++) { $newLines.Add([string]$lines[$i]) }
    [IO.File]::WriteAllText($full, (($newLines.ToArray() -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
}
function Get-OrchChatDeepSeekLabRowsEmpty {
    param([Parameter(ValueFromRemainingArguments = $true)] $Rest)
    return [pscustomobject]@{ rows = @(); omitted = 0; total = 0; labs = @(); stats = $null }
}
function Get-OrchModuleFiles([string] $OrchDir) {
    return @(
        (Join-Path $OrchDir 'OrchStore.ps1'), (Join-Path $OrchDir 'OrchStoreWrite.ps1'),
        (Join-Path $OrchDir 'OrchChats.ps1'), (Join-Path $OrchDir 'OrchThreads.ps1'),
        (Join-Path $OrchDir 'OrchThreadsTurns.ps1'), (Join-Path $OrchDir 'OrchThreadsDelegations.ps1'),
        (Join-Path $OrchDir 'OrchChatAttribution.ps1'), (Join-Path $OrchDir 'OrchChatTree.ps1'),
        (Join-Path $OrchDir 'OrchChatDeepSeekLabsCache.ps1'), (Join-Path $OrchDir 'OrchChatDeepSeek.ps1'),
        (Join-Path $OrchDir 'OrchThreadState.ps1'), (Join-Path $OrchDir 'OrchChatDeepSeekLabs.ps1')
    )
}

# Load base helpers, then U1, the main reader, and U2 last so U2 sees the helpers.
$orchDir = Join-Path $labRoot 'scripts\orch'
foreach ($module in @(Get-OrchModuleFiles $orchDir)) {
    if (-not [IO.File]::Exists($module)) { throw "missing module: $module" }
    . $module
}

Write-Host 'fixture: 3 labs / 5 runs (1 running, 4 ended), 1 live bridge run, 3 chats'
$labsRoot = New-Dir (Join-Path $root 'labs')
$hudLabDir = New-Dir (Join-Path $labsRoot 'hud-lab')
Write-Text (Join-Path $hudLabDir 'brief-hud.md') "# Brief hud: HUD rows from the lab`n"
$hudRunning = New-RunName 3 1001
$hudEnded1 = New-RunName 9 1002
$hudEnded2 = New-RunName 14 1003
$null = New-LabRun $hudLabDir $hudRunning 'hud-chat' 'HUD icons polish for hud-chat' $false
$null = New-LabRun $hudLabDir $hudEnded1 'hud-chat' 'HUD icons follow-up for hud-chat' $true
$null = New-LabRun $hudLabDir $hudEnded2 'hud-chat' 'HUD icons cleanup for hud-chat' $true
$invLabDir = New-Dir (Join-Path $labsRoot 'inv-lab')
Write-Text (Join-Path $invLabDir 'brief-inv.md') "# Brief inv: Inventory rows from the lab`n"
$invEnded = New-RunName 6 2001
$null = New-LabRun $invLabDir $invEnded 'inv-chat' 'Inventory storage rework' $true
$mysteryLabDir = New-Dir (Join-Path $labsRoot 'mystery-lab')
Write-Text (Join-Path $mysteryLabDir 'brief-mystery.md') "# Brief mystery: unknown owner`n"
$mysteryEnded = New-RunName 10 3001
$null = New-LabRun $mysteryLabDir $mysteryEnded '' 'unrelated lab housekeeping with no owner' $true
$bridgeRoot = New-Dir (Join-Path $root 'bridge')
$bridgeRun = New-RunName 5 9001
$null = New-LabRun $bridgeRoot $bridgeRun 'inv-chat' 'live bridge follow-up for inv-chat' $true
$cacheRoot = New-Dir (Join-Path $root 'cache')

# The test-only switches are read only because $root is under this lab's test-state.
$env:ORCH_TEST_THREAD_BRIDGE_ROOT = $bridgeRoot
$env:ORCH_TEST_CHATS_BRIDGE_ROOT = $bridgeRoot
$env:ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $labsRoot '*')
$env:ORCH_TEST_DEEPSEEK_CACHE_ROOT = $cacheRoot

$infos = @(
    [pscustomobject]@{
        name = 'grandplan'; title = 'Grand Orchestrator'; state = 'idle'; carrier = 'claude'; driver = 'claude'
        spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''; sessionId = 'root'; cliSessionId = 'root-cli'
        parent = ''; depth = 0; lastUtc = (New-Utc 1); status = ''; needsAction = ''
        isArchived = $false; pending = $false; model = 'claude'
    },
    (New-ChatInfo 'hud-chat' 'HUD icons'),
    (New-ChatInfo 'inv-chat' 'Inventory storage')
)

$beforeFiles = @(Get-TreeFiles $root @($cacheRoot))
$added = Add-OrchChatDeepSeekInfos -Root $root -Infos $infos
$rows = @($added.infos)
$afterFiles = @(Get-TreeFiles $root @($cacheRoot))

Write-Host 'lab rows and their run children'
$labRows = @($rows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$labRunRows = @($rows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
$bridgeRows = @($rows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'bridge' })
Check 'exactly three kind=lab rows appear' ($labRows.Count -eq 3) ("lab=$($labRows.Count)")
$hudLab = Find-LabRow $rows 'hud-lab' 'HUD rows from the lab'
$invLab = Find-LabRow $rows 'inv-lab' 'Inventory rows from the lab'
$mysteryLab = Find-LabRow $rows 'mystery-lab' 'unknown owner'
Check 'the hud-lab title carries the brief heading' ($null -ne $hudLab -and ([string]$hudLab.title).IndexOf('HUD rows from the lab', [StringComparison]::OrdinalIgnoreCase) -ge 0) ("title=" + $(if ($null -ne $hudLab) { [string]$hudLab.title } else { '<missing>' }))
Check 'the inv-lab title carries the brief heading' ($null -ne $invLab -and ([string]$invLab.title).IndexOf('Inventory rows from the lab', [StringComparison]::OrdinalIgnoreCase) -ge 0) ("title=" + $(if ($null -ne $invLab) { [string]$invLab.title } else { '<missing>' }))
Check 'the mystery-lab title carries the brief heading' ($null -ne $mysteryLab -and ([string]$mysteryLab.title).IndexOf('unknown owner', [StringComparison]::OrdinalIgnoreCase) -ge 0) ("title=" + $(if ($null -ne $mysteryLab) { [string]$mysteryLab.title } else { '<missing>' }))
Check 'hud-lab is parented to hud-chat' ($null -ne $hudLab -and [string]$hudLab.parent -eq 'hud-chat') ("parent=" + $(if ($null -ne $hudLab) { [string]$hudLab.parent } else { '<missing>' }))
Check 'inv-lab is parented to inv-chat' ($null -ne $invLab -and [string]$invLab.parent -eq 'inv-chat') ("parent=" + $(if ($null -ne $invLab) { [string]$invLab.parent } else { '<missing>' }))
Check 'mystery-lab is parented to deepseek-fleet' ($null -ne $mysteryLab -and [string]$mysteryLab.parent -eq 'deepseek-fleet') ("parent=" + $(if ($null -ne $mysteryLab) { [string]$mysteryLab.parent } else { '<missing>' }))
Check 'the three lab rows sit under distinct parents (no leak)' (@($labRows | Where-Object { [string]$_.parent -eq 'hud-chat' }).Count -eq 1 -and @($labRows | Where-Object { [string]$_.parent -eq 'inv-chat' }).Count -eq 1 -and @($labRows | Where-Object { [string]$_.parent -eq 'deepseek-fleet' }).Count -eq 1) ''
Check 'all five lab runs are kind=lab-run children' ($labRunRows.Count -eq 5) ("lab-run=$($labRunRows.Count)")
$hudRuns = @($labRunRows | Where-Object { $null -ne $hudLab -and [string]$_.parent -eq [string]$hudLab.name })
$invRuns = @($labRunRows | Where-Object { $null -ne $invLab -and [string]$_.parent -eq [string]$invLab.name })
$mysteryRuns = @($labRunRows | Where-Object { $null -ne $mysteryLab -and [string]$_.parent -eq [string]$mysteryLab.name })
Check 'hud-lab owns exactly its three runs' ($hudRuns.Count -eq 3) ("count=$($hudRuns.Count)")
Check 'inv-lab owns exactly its one run' ($invRuns.Count -eq 1) ("count=$($invRuns.Count)")
Check 'mystery-lab owns exactly its one run' ($mysteryRuns.Count -eq 1) ("count=$($mysteryRuns.Count)")
$runNames = @($hudRunning, $hudEnded1, $hudEnded2, $invEnded, $mysteryEnded)
$missingRuns = @()
foreach ($runName in $runNames) { if ($null -eq (Find-LabRun $rows $runName)) { $missingRuns += $runName } }
Check 'every fixture run folder is present' ($missingRuns.Count -eq 0) ("missing=" + ($missingRuns -join ','))
$runningRow = Find-LabRun $rows $hudRunning
Check 'the run without final.txt is state=running' ($null -ne $runningRow -and [string]$runningRow.state -eq 'running') ("state=" + $(if ($null -ne $runningRow) { [string]$runningRow.state } else { '<missing>' }))
$endedOk = $true
$endedDetail = @()
foreach ($runName in @($hudEnded1, $hudEnded2, $invEnded, $mysteryEnded)) {
    $endedRow = Find-LabRun $rows $runName
    if ($null -eq $endedRow -or [string]$endedRow.state -ne 'idle') { $endedOk = $false; $endedDetail += ($runName + '=' + $(if ($null -ne $endedRow) { [string]$endedRow.state } else { '<missing>' })) }
}
Check 'the four runs with final.txt are state=idle' $endedOk ($endedDetail -join ',')
$labish = @($labRows) + @($labRunRows)
$badDriver = @($labish | Where-Object { [string]$_.driver -ne 'deepseek' -or -not [bool]$_.readOnly })
Check 'every lab and lab-run row is driver=deepseek and readOnly=true' ($labish.Count -eq 8 -and $badDriver.Count -eq 0) ("labish=$($labish.Count) bad=$($badDriver.Count)")
Check 'the synthetic DeepSeek fleet node is still present' (@($rows | Where-Object { [string]$_.name -eq 'deepseek-fleet' }).Count -eq 1) ''
Check 'the one live bridge row is still present' ($bridgeRows.Count -eq 1) ("bridge=$($bridgeRows.Count)")
$bridgeFound = @($bridgeRows | Where-Object { ([string]$_.run).IndexOf($bridgeRun, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or ([string]$_.name).IndexOf($bridgeRun, [StringComparison]::OrdinalIgnoreCase) -ge 0 })
Check 'the live bridge row is the fixture run' ($bridgeFound.Count -eq 1) ("found=$($bridgeFound.Count)")
Check 'the lab feed writes no lab rows back as files' ((@($beforeFiles) -join "`n") -eq (@($afterFiles) -join "`n")) ("before=$(@($beforeFiles).Count) after=$(@($afterFiles).Count)")

Write-Host 'must-detect: the old tree has no lab rows'
$oldScripts = Assert-TestPath (Join-Path $root 'old-scripts')
Copy-Item -LiteralPath (Join-Path $labRoot 'scripts') -Destination $oldScripts -Recurse -Force
$oldOrchDir = Join-Path $oldScripts 'orch'
$oldDeepSeek = Join-Path $oldOrchDir 'OrchChatDeepSeek.ps1'
Disable-CopiedLabHook $oldDeepSeek
foreach ($module in @(Get-OrchModuleFiles $oldOrchDir)) {
    if (-not [IO.File]::Exists($module)) { throw "missing copied module: $module" }
    . $module
}
$oldAdded = Add-OrchChatDeepSeekInfos -Root $root -Infos $infos
$oldRows = @($oldAdded.infos)
$oldLab = @($oldRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' }).Count
$oldLabRun = @($oldRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' }).Count
$oldBridge = @($oldRows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'bridge' }).Count
MustDetect 'the old code has zero kind=lab / kind=lab-run rows and keeps the live bridge row' ($oldLab -eq 0 -and $oldLabRun -eq 0 -and $oldBridge -eq 1) ("lab=$oldLab lab-run=$oldLabRun bridge=$oldBridge")
# Restore the real modules for the duplicate-check below.
foreach ($module in @(Get-OrchModuleFiles $orchDir)) {
    if (-not [IO.File]::Exists($module)) { throw "missing module: $module" }
    . $module
}

Write-Host 'second read with unchanged folders'
$read1 = Get-OrchChatDeepSeekLabRows -Root $root -Rows $infos -IncludeOlder
$read2 = Get-OrchChatDeepSeekLabRows -Root $root -Rows $infos -IncludeOlder
$lab1 = @($read1.rows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$run1 = @($read1.rows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
$lab2 = @($read2.rows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab' })
$run2 = @($read2.rows | Where-Object { $null -ne $_ -and [string]$_.kind -eq 'lab-run' })
Check 'the direct lab reader returns three labs and five runs on the first call' ($lab1.Count -eq 3 -and $run1.Count -eq 5) ("lab=$($lab1.Count) run=$($run1.Count)")
Check 'the direct lab reader returns the same three labs and five runs on the second call' ($lab2.Count -eq 3 -and $run2.Count -eq 5) ("lab=$($lab2.Count) run=$($run2.Count)")
$names1 = @($read1.rows | ForEach-Object { [string]$_.name } | Where-Object { $_ -ne '' } | Sort-Object)
$names2 = @($read2.rows | ForEach-Object { [string]$_.name } | Where-Object { $_ -ne '' } | Sort-Object)
$uniqueNames = @($names1 | Select-Object -Unique)
Check 'a second unchanged call adds no duplicate rows' ($names1.Count -eq $names2.Count -and $uniqueNames.Count -eq $names1.Count -and (($names1 -join '|') -eq ($names2 -join '|'))) ("first=$($names1.Count) second=$($names2.Count) unique=$($uniqueNames.Count)")
$afterSecond = @(Get-TreeFiles $root @($cacheRoot, $oldScripts))
Check 'the second read still writes no lab rows back as files' ((@($afterFiles) -join "`n") -eq (@($afterSecond) -join "`n")) ("after=$(@($afterFiles).Count) second=$(@($afterSecond).Count)")

Write-Host ''
Write-Host ("chat deepseek labs: {0} passed, {1} failed" -f $script:passes, $script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
