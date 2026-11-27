# Test-ControlCentreFull.ps1 - offline lab verification for Phases 2, 3 & 4:
# Simulations Hub (catalog, playtest ledger, safe runner), Command Diagnostics (p50/p95/drift,
# multi-agent CLI sources, token-saver health), and Multi-Agent Context Bus (compact digests & routing).
# Windows PowerShell 5.1 only. All writes stay strictly under <LabRoot>\test-state.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = $repo }
$utf8 = New-Object Text.UTF8Encoding($false)

. (Join-Path $repo 'scripts\orch\OrchStore.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchServeDispatch.ps1')
. (Join-Path $repo 'scripts\orch\OrchUsagePageHtml.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlCentre.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlSimsHtml.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlSimsScript.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlDiagHtml.ps1')
. (Join-Path $repo 'scripts\orch\OrchControlDiagScript.ps1')

$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-Fix([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, $utf8)
}

$state = Join-Path $repo ('test-state\control-full-' + [guid]::NewGuid().ToString('N'))
$proj = Join-Path $state 'proj'
$orchRoot = Join-Path $state 'orch'
$null = New-Item -ItemType Directory -Path $proj -Force
$null = New-Item -ItemType Directory -Path $orchRoot -Force

try {
    # Phase 2 fixtures: sim entry file + playtest latest/ledger + offline-tests last-run.json
    Write-Fix (Join-Path $proj 'tools\offline-combat\Run-Tests.ps1') "Write-Host 'ok'`n"
    Write-Fix (Join-Path $proj 'artifacts\playtest\latest.txt') ("20261125-100000-run`noutcome=joined+settled joinedMs=38200 settleFrames=12 settleP50ms=145.5 warnings=4 errors=0 exceptions=0`n")
    $ledger = @(
        '# Play-test loop ledger', '',
        '| runId | label | joinedMs | TerrainGen | NavMesh | Buildings | Players | Zombies | load p95 | load >100ms | settle p50 | settle p95 | drawCalls p95 | gcAlloc p95 | W | E | X | opts |',
        '|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|',
        '| 20261124-090000-run | run | 42000 | 10 | 120 | absent | 200 | 0 | 900 | 10 | 180.2 | 260.4 | 4200 | 100000 | 5 | 0 | 0 | baseline |',
        '| 20261125-100000-run | run | 38200 | 9 | 110 | absent | 180 | 0 | 850 | 8 | 145.5 | 210.1 | 4100 | 95000 | 4 | 0 | 0 | baseline |'
    ) -join "`n"
    Write-Fix (Join-Path $proj 'artifacts\playtest\ledger.md') ($ledger + "`n")
    Write-Fix (Join-Path $proj 'artifacts\offline-tests\last-run.json') '{"generatedAt":"2026-11-25T10:00:00Z","suites":[{"name":"combat","pass":14,"fail":0,"knownBug":0,"seconds":4.2,"buildError":null}],"totals":{"suites":1,"pass":14,"fail":0,"verdict":"PASS"}}'

    # Phase 3 fixtures: cli.json with antigravity, codex, claude, deepseek records & a 3x latency regression on dotnet test
    $now = [DateTime]::UtcNow
    $old1 = $now.AddDays(-3).ToString('o'); $old2 = $now.AddDays(-2).ToString('o')
    $rec1 = $now.AddHours(-2).ToString('o'); $rec2 = $now.AddHours(-1).ToString('o')
    $cliObj = [ordered]@{
        version = 1
        records = @(
            [ordered]@{ source='antigravity'; file='f1'; sourceId='1'; startUtc=$old1; seenUtc=$old1; tool='dotnet'; command='dotnet test A.csproj'; durationMs=1000; timed=$true; exit=0 }
            [ordered]@{ source='codex';       file='f2'; sourceId='2'; startUtc=$old2; seenUtc=$old2; tool='dotnet'; command='dotnet test B.csproj'; durationMs=1100; timed=$true; exit=0 }
            [ordered]@{ source='antigravity'; file='f3'; sourceId='3'; startUtc=$rec1; seenUtc=$rec1; tool='dotnet'; command='dotnet test C.csproj'; durationMs=3200; timed=$true; exit=1 }
            [ordered]@{ source='claude';      file='f4'; sourceId='4'; startUtc=$rec2; seenUtc=$rec2; tool='dotnet'; command='dotnet test D.csproj'; durationMs=3400; timed=$true; exit=1 }
            [ordered]@{ source='deepseek';    file='f5'; sourceId='5'; startUtc=$rec2; seenUtc=$rec2; tool='git';    command='git status';           durationMs=120;  timed=$true; exit=0 }
        )
    }
    Write-Fix (Join-Path $orchRoot 'usage\cli.json') (ConvertTo-Json -InputObject $cliObj -Depth 6)

    # Phase 1 minimal fixtures for building-check & world-seed digest tests
    Write-Fix (Join-Path $proj 'artifacts\offline-world\building-library\catalog.json') '{"schema":"zombera.offline-city-buildings/1","models":{"bad-house":{"name":"bad house","obj":"a.obj","checks":{"check_overlaps":2,"check_layout_shell":0,"check_layout_roofs":0,"check_part_reuse":1}}}}'

    # 1. Phase 2: Simulations catalog, playtest telemetry, offline-tests & safe dry-run
    $sims = Get-OrchControlSimsData -Root $orchRoot -ProjectRoot $proj
    $combat = @($sims.sims | Where-Object { $_.id -eq 'combat' })[0]
    Check 'Phase 2 catalog discovers 14 offline labs, marks existing entries ready, parses playtest ledger & offline-tests' `
        ($sims.total -eq 14 -and $null -ne $combat -and $combat.available -and $sims.playtest.rows.Count -eq 2 -and
         $sims.playtest.latest.joinedMs -eq 38200 -and $sims.offlineTests.verdict -eq 'PASS') `
        "total=$($sims.total) rows=$($sims.playtest.rows.Count) verdict=$($sims.offlineTests.verdict)"

    $runSim = Invoke-OrchServeControlRunSim -Body ([pscustomobject]@{ simId = 'combat' }) -Root $orchRoot -ProjectRoot $proj
    $badSim = $false
    try { $null = Invoke-OrchServeControlRunSim -Body ([pscustomobject]@{ simId = 'not-a-real-sim' }) -Root $orchRoot -ProjectRoot $proj } catch { $badSim = $true }
    Check 'Phase 2 safe sim runner logs dry-run history in test-state and rejects unknown simId' `
        ($runSim.ok -and $runSim.testMode -and $badSim -and @(Read-OrchControlSimHistory -Root $orchRoot).Count -eq 1) ''

    # 2. Phase 3: Command Diagnostics (multi-agent sources + p50/p95 + drift regression detection)
    $diag = Get-OrchControlDiagData -Root $orchRoot -NowUtc $now
    $dn = @($diag.commands.verbs | Where-Object { $_.verb -eq 'dotnet test' })[0]
    Check 'Phase 3 diagnostics attributes antigravity+codex sources and flags dotnet test 3x drift + 50% fail rate' `
        ($diag.commands.available -and $null -ne $dn -and $dn.regressed -and $dn.driftRatio -ge 3.0 -and
         $dn.failRatePct -eq 50.0 -and ($dn.sources -contains 'antigravity') -and ($dn.sources -contains 'codex')) `
        "drift=$($dn.driftRatio) fail=$($dn.failRatePct) src=$($dn.sources -join ',')"

    # 3. Phase 4: Unified Context Bus (all 4 kinds, auto cost-aware routing, <= 1600 char budget, history ledger)
    $dCli = Invoke-OrchServeControlSendDigestUnified -Body ([pscustomobject]@{ kind='cli-slowdown'; targetId='dotnet test'; agent='auto' }) -Root $orchRoot -ProjectRoot $proj
    $dSim = Invoke-OrchServeControlSendDigestUnified -Body ([pscustomobject]@{ kind='sim-failure'; targetId='combat'; agent='auto' }) -Root $orchRoot -ProjectRoot $proj
    $dBld = Invoke-OrchServeControlSendDigestUnified -Body ([pscustomobject]@{ kind='building-check'; targetId='bad-house'; agent='auto' }) -Root $orchRoot -ProjectRoot $proj
    $dWld = Invoke-OrchServeControlSendDigestUnified -Body ([pscustomobject]@{ kind='world-seed'; targetId=''; agent='antigravity-neon-xhigh' }) -Root $orchRoot -ProjectRoot $proj
    $dHist = @(Read-OrchControlDigestHistory -Root $orchRoot -Limit 10)
    Check 'Phase 4 Context Bus builds <=400-token packets across all 4 kinds with cost-aware auto routing & override' `
        ($dCli.ok -and $dCli.routedTarget -eq 'deepseek' -and $dCli.chars -le 1600 -and
         $dSim.ok -and $dSim.routedTarget -eq 'deepseek' -and $dSim.chars -le 1600 -and
         $dBld.ok -and $dBld.routedTarget -eq 'antigravity-flash-medium' -and $dBld.chars -le 1600 -and
         $dWld.ok -and $dWld.routedTarget -eq 'antigravity-neon-xhigh' -and $dHist.Count -eq 4) `
        "cli=$($dCli.routedTarget)/$($dCli.chars) bld=$($dBld.routedTarget) wld=$($dWld.routedTarget) hist=$($dHist.Count)"

    # 4. Unified aggregator + HTML/CSS/JS safety + node --check
    $cc = Get-OrchControlCentreData -Root $orchRoot -ProjectRoot $proj
    $simsHtml = Get-OrchControlSimsHtml $cc.sims
    $diagHtml = Get-OrchControlDiagHtml $cc
    $allCss = (Get-OrchControlSimsCss) + "`n" + (Get-OrchControlDiagCss)
    $allJs = (Get-OrchControlSimsScript) + "`n" + (Get-OrchControlDiagScript)
    $jsFile = Join-Path $state 'control-p234.js'
    [IO.File]::WriteAllText($jsFile, $allJs, $utf8)
    $nodeOk = $true
    $nodeCmd = Get-Command node -ErrorAction SilentlyContinue
    if ($null -ne $nodeCmd) { & $nodeCmd.Source --check $jsFile 2>&1 | Out-Null; $nodeOk = ($LASTEXITCODE -eq 0) }
    $noUrl = ($simsHtml -notmatch 'https?://') -and ($diagHtml -notmatch 'https?://') -and ($allCss -notmatch 'https?://') -and ($allJs -notmatch 'https?://')
    Check 'Phases 2-4 HTML/CSS/JS have ARIA panels, zero external URLs, and pass node --check' `
        ($simsHtml.Contains('id="panel-sims"') -and $diagHtml.Contains('id="diag-verbs-card"') -and $diagHtml.Contains('id="diag-digests-card"') -and $noUrl -and $nodeOk) `
        "noUrl=$noUrl node=$nodeOk"
} finally {
    Remove-Item -LiteralPath $state -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "control centre full: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
exit 0
