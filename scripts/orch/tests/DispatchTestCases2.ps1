# DispatchTestCases2.ps1 - T18 must-detects 8-14, each on a broken copy first.
# Windows PowerShell 5.1 only.

$navTask = 'Fix navmesh pathing in Assets/01_Game/Nav/NavMeshBuilder.cs'
$powerTask = 'Change the power grid voltage in Assets/01_Game/Power/PowerGrid.cs'

Write-Host '8. a held bridge-launch blocks the dispatched launch'
Set-DispatchFakeOllama 'deep-idle' 'The chat owns the navmesh pathing work.'
Set-DispatchFakeLauncher
$b = @(Get-DispatchLaunches).Count
$r = Send-OrchDispatch -Root $holdState -Task $navTask -UserSeq 1 -Actor 'tester'
Check 'the launch is held' ($r.status -eq 'held' -and -not [bool]$r.launched) "status=$($r.status)"
Check 'the hold started no process' (@(Get-DispatchLaunches).Count -eq $b) "launches=$(@(Get-DispatchLaunches).Count)"
$broken = Invoke-DispatchBroken 'OrchDispatchSend.ps1' @(
    @{ Old = 'if ($bridgeHold.Set -or $chatHold.Set) {'; New = 'if ($false) {' }
) {
    Set-DispatchFakeOllama 'deep-idle' 'The chat owns the navmesh pathing work.'
    Set-DispatchFakeLauncher
    $x = @(Get-DispatchLaunches).Count
    $q = Send-OrchDispatch -Root $holdState -Task $navTask -UserSeq 1 -Actor 'tester'
    [pscustomobject]@{ status = [string]$q.status; launches = (@(Get-DispatchLaunches).Count - $x) }
}
MustDetect 'broken hold check launches anyway' ([int]$broken.launches -gt 0) "launches=$($broken.launches) status=$($broken.status)"

Write-Host '9. suggest writes nothing'
Set-DispatchFakeOllama 'power-grid' 'The chat owns the power grid.'
$before = @(Get-DispatchFiles $script:DispatchState)
$parsed = ConvertTo-OrchArgs @('-Task', $powerTask)
$null = Invoke-OrchDispatchSuggest -Parsed $parsed -Root $script:DispatchState
$after = @(Get-DispatchFiles $script:DispatchState)
Check 'suggest leaves every state file unchanged' ((($before -join '|') -eq ($after -join '|'))) "before=$($before.Count) after=$($after.Count)"
$broken = Invoke-DispatchBroken 'OrchDispatchCommands.ps1' @(
    @{ Old = '$match = Find-OrchDispatchTarget @find'; New = '$match = Find-OrchDispatchTarget @find; [IO.File]::WriteAllText((Join-Path $Root ''suggest-wrote.txt''), ''broken'')' }
) {
    Set-DispatchFakeOllama 'power-grid' 'The chat owns the power grid.'
    $x = @(Get-DispatchFiles $script:DispatchState)
    $null = Invoke-OrchDispatchSuggest -Parsed $parsed -Root $script:DispatchState
    [bool](@(Get-DispatchFiles $script:DispatchState).Count -gt $x.Count)
}
MustDetect 'broken suggest creates a file' ([bool]$broken) "wrote=$broken"

Write-Host '10. send without -UserSeq is refused'
Set-DispatchFakeOllama 'power-grid' 'The chat owns the power grid.'
Set-DispatchFakeLauncher
$realCode = 0
try { $null = Invoke-OrchDispatchSend -Parsed $parsed -Root $script:DispatchState -Actor 'tester' }
catch { $realCode = [int]$_.Exception.Data['OrchExit'] }
Check 'the CLI refuses with usage exit 3' ($realCode -eq 3 -and $true) "exit=$realCode"
$broken = Invoke-DispatchBroken 'OrchDispatchCommands.ps1' @(
    @{ Old = 'if ($null -eq $rawSeq -or -not [int]::TryParse($rawSeq, [ref]$userSeq) -or $userSeq -lt 1) {'; New = 'if ($false) {' }
) {
    Invoke-DispatchBroken 'OrchDispatchSend.ps1' @(
        @{ Old = 'if (-not $Preflight -and $UserSeq -lt 1) { Throw-Orch 3 ''dispatch: -UserSeq must be the seq of a recorded user.say event'' }'; New = 'if ($false) { Throw-Orch 3 ''dispatch: -UserSeq must be the seq of a recorded user.say event'' }' },
        @{ Old = 'if (-not (Test-OrchUserSay $events $UserSeq)) { Throw-Orch 3 "dispatch: -UserSeq $UserSeq is not a recorded user.say event" }'; New = 'if ($false) { Throw-Orch 3 "dispatch: -UserSeq $UserSeq is not a recorded user.say event" }' }
    ) {
        Set-DispatchFakeOllama 'power-grid' 'The chat owns the power grid.'
        Set-DispatchFakeLauncher
        try { $null = Invoke-OrchDispatchSend -Parsed $parsed -Root $script:DispatchState -Actor 'tester'; 0 }
        catch { [int]$_.Exception.Data['OrchExit'] }
    }
}
MustDetect 'broken code accepts a send with no user.say seq' ([int]$broken -ne 3) "exit=$broken"

Write-Host '11. a dispatched run shows under its chat'
Set-DispatchFakeOllama 'deep-idle' 'The chat owns the navmesh pathing work.'
Set-DispatchFakeLauncher
$r = Send-OrchDispatch -Root $script:DispatchState -Task $navTask -UserSeq 1 -Actor 'tester'
$msg = Find-OrchThreadMessage -Root $script:DispatchState -Name 'deep-idle' -SourceId ('dispatch:' + [string]$r.id)
$attr = Get-OrchDispatchAttribution -Root $script:DispatchState
$attrRun = ''
if ($null -ne $attr -and $null -ne $attr.runs -and $attr.runs.ContainsKey([string]$r.runDir)) { $attrRun = [string]$attr.runs[[string]$r.runDir] }
Check 'the thread carries the dispatched run' ($null -ne $msg -and [string]$msg.runDir -eq [string]$r.runDir) "run=$($r.runDir)"
Check 'the run is attributed to the chat' ($attrRun -eq 'deep-idle') "attribution=$attrRun"
$broken = Invoke-DispatchBroken 'OrchDispatchSend.ps1' @(
    @{ Old = '$added = Add-OrchThreadMessage -Root $Root -Name $targetName -From ''deepseek'' -Route ''deepseek'''; New = '$added = [pscustomobject]@{ Message = [pscustomobject]@{ id = ''broken-no-thread'' } }; $null = $null; #' }
) {
    Set-DispatchFakeOllama 'deep-idle' 'The chat owns the navmesh pathing work.'
    Set-DispatchFakeLauncher
    $x = Send-OrchDispatch -Root $script:DispatchState -Task $navTask -UserSeq 1 -Actor 'tester'
    $null -eq (Find-OrchThreadMessage -Root $script:DispatchState -Name 'deep-idle' -SourceId ('dispatch:' + [string]$x.id))
}
MustDetect 'broken code leaves the run out of the chat thread' ([bool]$broken) "missing=$broken"

Write-Host '12. flash with no configured model id is refused'
$realCode = 0
try { $null = Find-OrchDispatchTarget -Task $powerTask -Root $flashState } catch { $realCode = [int]$_.Exception.Data['OrchExit'] }
Check 'the configured flash ranker is refused' ($realCode -eq 2) "exit=$realCode"
$broken = Invoke-DispatchBroken 'OrchDispatchMatch.ps1' @(
    @{ Old = 'if (-not $NoRanker -and $rankerName -eq ''flash'' -and [string]::IsNullOrWhiteSpace((Read-OrchDispatchRouterModelId $Root))) {'; New = 'if ($false) {' }
) {
    Set-DispatchFakeOllama 'power-grid' 'The chat owns the power grid.'
    try { $m = Find-OrchDispatchTarget -Task $powerTask -Root $flashState; [string]$m.target } catch { 'refused:' + [int]$_.Exception.Data['OrchExit'] }
}
MustDetect 'broken code silently falls back instead of refusing' ([string]$broken -notmatch '^refused:2$' -and -not [string]::IsNullOrWhiteSpace([string]$broken)) "broken=$broken"

Write-Host '13. a failing ranker falls back to the other, then to code order'
$qwenHead = "function Invoke-OrchDispatchQwenRanker {`n    param([string] `$Task, `$Profiles, `$Config, [string] `$Root)"
$flashHead = "function Invoke-OrchDispatchFlashRanker {`n    param([string] `$Task, `$Profiles, `$Config, [string] `$Root)"
$qwenFail = $qwenHead + "`n    return [pscustomobject]@{ ok = `$false; pick = ''; reason = ''; timeMs = 1; tokens = 0; error = 'qwen down'; ranker = 'qwen' }"
$flashOk = $flashHead + "`n    return [pscustomobject]@{ ok = `$true; pick = 'melee-weapons'; reason = 'melee weapon combat'; timeMs = 1; tokens = 0; error = ''; ranker = 'flash' }"
$flashFail = $flashHead + "`n    return [pscustomobject]@{ ok = `$false; pick = ''; reason = ''; timeMs = 1; tokens = 0; error = 'flash down'; ranker = 'flash' }"
$fileTask = 'Fix weapons bug in Assets/01_Game/Power/PowerGrid.cs'
$real = Invoke-DispatchBroken 'OrchDispatchMatch.ps1' @(
    @{ Old = $qwenHead; New = $qwenFail },
    @{ Old = $flashHead; New = $flashOk }
) { Find-OrchDispatchTarget -Task $fileTask -Root $script:DispatchState }
Check 'qwen failure falls back to flash' ([string]$real.ranker -eq 'flash' -and [string]$real.target -eq 'melee-weapons') "ranker=$($real.ranker) target=$($real.target) err=$($real.rankerError)"
$broken = Invoke-DispatchBroken 'OrchDispatchMatch.ps1' @(
    @{ Old = $qwenHead; New = $qwenFail },
    @{ Old = $flashHead; New = $flashOk },
    @{ Old = 'if ($null -ne $fallback -and [bool](Get-OrchDispatchCodeValue $fallback ''ok'' $false)) { $call = $fallback }'; New = 'if ($false) { $call = $fallback }' }
) { [string](Find-OrchDispatchTarget -Task $fileTask -Root $script:DispatchState).target }
MustDetect 'broken code never reaches the fallback ranker' ([string]$broken -eq 'power-grid') "broken=$broken"
$both = Invoke-DispatchBroken 'OrchDispatchMatch.ps1' @(
    @{ Old = $qwenHead; New = $qwenFail },
    @{ Old = $flashHead; New = $flashFail }
) { Find-OrchDispatchTarget -Task $powerTask -Root $script:DispatchState }
Check 'both rankers failing falls back to code order' ([string]$both.ranker -eq 'code' -and [string]$both.target -eq 'power-grid' -and -not [string]::IsNullOrWhiteSpace([string]$both.rankerError)) "ranker=$($both.ranker) target=$($both.target)"

Write-Host '14. compare never launches, sends or writes a dispatch record'
$tasksPath = Join-Path $script:DispatchCaseRoot 'compare-tasks.txt'
Write-Text $tasksPath ($powerTask + "`tpower-grid`n")
Set-DispatchFakeOllama 'power-grid' 'power grid voltage'
$recordDir = Join-Path $script:DispatchState 'artifacts\orch\dispatch\records'
$beforeRecords = @(Get-ChildItem -LiteralPath $recordDir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
$beforeMail = @(Get-ChildItem -LiteralPath (Join-Path $script:DispatchState 'mail') -Recurse -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
$b = @(Get-DispatchLaunches).Count
$cmp = Invoke-OrchDispatchCompare -Parsed (ConvertTo-OrchArgs @('-Tasks', $tasksPath, '-Max', '1')) -Root $script:DispatchState
$afterRecords = @(Get-ChildItem -LiteralPath $recordDir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
$afterMail = @(Get-ChildItem -LiteralPath (Join-Path $script:DispatchState 'mail') -Recurse -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
Check 'compare wrote its summary' (@($cmp.Text | Where-Object { $_ -match '^agreement=' }).Count -eq 1) "text=$($cmp.Text -join ';')"
Check 'compare started no run, sent no mail, wrote no dispatch record' ($afterRecords -eq $beforeRecords -and $afterMail -eq $beforeMail -and @(Get-DispatchLaunches).Count -eq $b) "records=$beforeRecords/$afterRecords mail=$beforeMail/$afterMail"
$broken = Invoke-DispatchBroken 'OrchDispatchCompare.ps1' @(
    @{ Old = '$records += $record'; New = '$records += $record; if (-not [IO.Directory]::Exists((Join-Path $Root ''artifacts\orch\dispatch\records''))) { $null = New-Item -ItemType Directory -Path (Join-Path $Root ''artifacts\orch\dispatch\records'') -Force }; [IO.File]::WriteAllText((Join-Path $Root ''artifacts\orch\dispatch\records\compare-broken.json''), ''{}'')' }
) {
    $null = Invoke-OrchDispatchCompare -Parsed (ConvertTo-OrchArgs @('-Tasks', $tasksPath, '-Max', '1')) -Root $script:DispatchState
    [bool]([IO.File]::Exists((Join-Path $script:DispatchState 'artifacts\orch\dispatch\records\compare-broken.json')))
}
MustDetect 'broken compare writes a dispatch record' ([bool]$broken) "wrote=$broken"

Write-Host '15. compare writes only under its own case root'
$realBefore = @(Get-DispatchCompareHashes $script:RealCompareDir)
$null = Invoke-OrchDispatchCompare -Parsed (ConvertTo-OrchArgs @('-Tasks', $tasksPath, '-Max', '1')) -Root $script:DispatchState
$realAfter = @(Get-DispatchCompareHashes $script:RealCompareDir)
Check 'compare writes its summary under the case root' ([IO.File]::Exists((Join-Path $script:DispatchState 'compare\summary.txt'))) "path=$(Join-Path $script:DispatchState 'compare\summary.txt')"
Check 'the real test-state compare folder is byte-identical' (($realBefore -join "`n") -eq ($realAfter -join "`n")) "before=$($realBefore.Count) after=$($realAfter.Count)"
# Broken control: map the compare root onto a sentinel under this case, then prove the run
# writes there. The replacement never names the real folder, so a broken run cannot touch it.
$sentinel = Join-Path $script:DispatchCaseRoot 'shared-compare'
$null = New-Item -ItemType Directory -Path $sentinel -Force
Write-Text (Join-Path $sentinel 'seed.txt') 'sentinel seed'
$sentinelBefore = @(Get-DispatchCompareHashes $sentinel)
$compareRootAnchor = '$compareRoot = Get-OrchDispatchCompareOutputRoot -Root $Root -OutDir $outDir'
$compareRootNew = "`$compareRoot = '$($sentinel.Replace("'", "''"))'"
$broken = Invoke-DispatchBroken 'OrchDispatchCompare.ps1' @(
    @{ Old = $compareRootAnchor; New = $compareRootNew }
) {
    try { $null = Invoke-OrchDispatchCompare -Parsed (ConvertTo-OrchArgs @('-Tasks', $tasksPath, '-Max', '1')) -Root $script:DispatchState } catch { }
    $sentinelAfter = @(Get-DispatchCompareHashes $sentinel)
    (($sentinelBefore -join "`n") -ne ($sentinelAfter -join "`n"))
}
MustDetect 'broken compare writes into the shared folder' ([bool]$broken) "sentinel=$sentinel"

Write-Host '16. -Rebuild recomputes the summary with no ranker call'
$rebuildRoot = Join-Path $script:DispatchCaseRoot 'rebuild-state'
$rebuildCompare = Join-Path $rebuildRoot 'compare'
$rebuildPerTask = Join-Path $rebuildCompare 'per-task'
$null = New-Item -ItemType Directory -Path $rebuildPerTask -Force
# tasks.json is a placeholder list: the per-task records carry the fixture numbers.
$rebuildTasks = @(
    [ordered]@{ task = ''; expected = ''; files = @() },
    [ordered]@{ task = ''; expected = ''; files = @() }
)
Write-Json (Join-Path $rebuildCompare 'tasks.json') $rebuildTasks
$gridRecord = [ordered]@{
    index = 1; task = 'Change the power grid voltage in Assets/01_Game/Power/PowerGrid.cs'
    expected = 'power-grid'; files = @('Assets/01_Game/Power/PowerGrid.cs')
    slug = 'change-the-power-grid-voltage'; file = '01-change-the-power-grid-voltage.json'
    codeTop5 = @()
    qwen = [ordered]@{
        ranker = 'qwen'; ok = $true; pick = 'power-grid'; reason = 'The chat owns the power grid.'
        timeMs = 100; tokens = 10; error = ''; overlap = $true; grounded = $true
        checksPassed = $true; hit = $true
    }
    flash = [ordered]@{
        ranker = 'flash'; ok = $true; pick = 'power-grid'; reason = 'The chat owns the power grid.'
        timeMs = 200; tokens = 20; error = ''; overlap = $true; grounded = $true
        checksPassed = $true; hit = $true
    }
    compared = $true; agree = $true; disagree = $false; matchError = ''
}
$navRecord = [ordered]@{
    index = 2; task = 'Fix navmesh pathing in Assets/01_Game/Nav/NavMeshBuilder.cs'
    expected = 'deep-idle'; files = @('Assets/01_Game/Nav/NavMeshBuilder.cs')
    slug = 'fix-navmesh-pathing'; file = '02-fix-navmesh-pathing.json'
    codeTop5 = @()
    qwen = [ordered]@{
        ranker = 'qwen'; ok = $true; pick = 'deep-idle'; reason = 'The chat owns the navmesh pathing work.'
        timeMs = 300; tokens = 30; error = ''; overlap = $true; grounded = $true
        checksPassed = $true; hit = $true
    }
    flash = [ordered]@{
        ranker = 'flash'; ok = $false; pick = 'melee-weapons'; reason = 'No grounded reason.'
        timeMs = 400; tokens = 40; error = ''; overlap = $false; grounded = $false
        checksPassed = $false; hit = $false
    }
    compared = $true; agree = $false; disagree = $true; matchError = ''
}
Write-Json (Join-Path $rebuildPerTask $gridRecord.file) $gridRecord
Write-Json (Join-Path $rebuildPerTask $navRecord.file) $navRecord
# Last case: shadow the ranker so any hidden call is counted. A real rebuild must not call it.
$script:RebuildRankerCalls = 0
function Invoke-OrchDispatchRanker {
    param($Name, $Task, $Profiles, $Config, $Root)
    $script:RebuildRankerCalls++
    return [pscustomobject]@{ ok = $false; pick = ''; reason = '' }
}
$rebuildError = ''
try { $null = Invoke-OrchDispatchCompare -Parsed (ConvertTo-OrchArgs @('-Rebuild')) -Root $rebuildRoot }
catch { $rebuildError = $_.Exception.Message }
$rebuildSummaryPath = Join-Path $rebuildCompare 'summary.json'
$rebuildTextPath = Join-Path $rebuildCompare 'summary.txt'
Check 'rebuild wrote the summary under the case root' ([IO.File]::Exists($rebuildSummaryPath) -and [IO.File]::Exists($rebuildTextPath)) "error=$rebuildError"
Check 'rebuild made no ranker call' ($script:RebuildRankerCalls -eq 0) "calls=$script:RebuildRankerCalls"
$rebuildSummary = $null
try {
    if ([IO.File]::Exists($rebuildSummaryPath)) {
        $rebuildSummary = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($rebuildSummaryPath)) -ErrorAction Stop
    }
} catch { }
$qwenSummary = $null; $flashSummary = $null; $agreementPercent = $null
if ($null -ne $rebuildSummary) {
    $agreementPercent = $rebuildSummary.agreementPercent
    if ($null -eq $agreementPercent) { $agreementPercent = $rebuildSummary.agreement }
    if ($null -ne $rebuildSummary.ranker) { $qwenSummary = $rebuildSummary.ranker.qwen; $flashSummary = $rebuildSummary.ranker.flash }
    if ($null -eq $qwenSummary) { $qwenSummary = $rebuildSummary.qwen; $flashSummary = $rebuildSummary.flash }
}
$summaryOk = $false
if ($null -ne $rebuildSummary -and $null -ne $qwenSummary -and $null -ne $flashSummary) {
    $summaryOk = ([int]$rebuildSummary.tasks -eq 2 -and
        [double]$agreementPercent -eq 50 -and
        [double]$qwenSummary.hitRate -eq 100 -and
        [double]$flashSummary.hitRate -eq 50 -and
        [int]$qwenSummary.checksPassed -eq 2 -and
        [int]$flashSummary.checksPassed -eq 1 -and
        [long]$qwenSummary.totalTokens -eq 40 -and
        [long]$flashSummary.totalTokens -eq 60)
}
Check 'rebuilt tasks/agreement/hits match the fixture' $summaryOk "tasks=$($rebuildSummary.tasks) agreement=$agreementPercent qwenHit=$($qwenSummary.hitRate) flashHit=$($flashSummary.hitRate) qwenChecks=$($qwenSummary.checksPassed) flashChecks=$($flashSummary.checksPassed) qwenTokens=$($qwenSummary.totalTokens) flashTokens=$($flashSummary.totalTokens)"
$rebuildText = ''
if ([IO.File]::Exists($rebuildTextPath)) { $rebuildText = [IO.File]::ReadAllText($rebuildTextPath) }
$textOk = ($rebuildText -match 'tasks=2' -and $rebuildText -match 'agreement=50%' -and
    $rebuildText -match 'hit qwen=100% flash=50%' -and
    $rebuildText -match 'checks qwen=2/2 flash=1/2' -and
    $rebuildText -match 'tokens qwen=40 flash=60')
Check 'rebuilt summary.txt carries the same numbers' $textOk "text=$($rebuildText -replace "`n", ';')"
