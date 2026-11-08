# Test-OrchQualitySnapshot.ps1 - offline tests for the read-only quality snapshot runner,
# its code/complexity/churn/agent scans and the usage quality-trend card reader/HTML.
# Every fixture is built under <LabRoot>\test-state\quality-<guid>; nothing outside that
# root is written. Uses only PowerShell 5.1 and git inside the temporary repos.

$ErrorActionPreference = 'Stop'
$script:CheckCount = 0
$script:FailCount = 0
$script:Utf8NoBom = New-Object Text.UTF8Encoding($false)

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')

function Check {
    param([string] $Name, [bool] $Condition, [string] $Detail = '')
    $script:CheckCount++
    if ($Condition) {
        Write-Output ('ok  ' + $Name)
    } else {
        $script:FailCount++
        $suffix = ''
        if (-not [string]::IsNullOrWhiteSpace($Detail)) { $suffix = ' [' + $Detail + ']' }
        Write-Output ('not ok  ' + $Name + $suffix)
    }
}

function Write-FixtureFile {
    param([string] $Path, [string] $Content)
    $dir = Split-Path -Parent $Path
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $text = [string]$Content
    if ($text.Length -gt 0 -and -not $text.EndsWith("`n")) { $text += "`n" }
    [IO.File]::WriteAllText($Path, $text, $script:Utf8NoBom)
}

function Add-FixtureLine {
    param([string] $Path, [string] $Line)
    [IO.File]::AppendAllText($Path, $Line + "`n", $script:Utf8NoBom)
}

function Invoke-Git {
    param([string] $Repo, [string[]] $GitArgs)
    $out = & git -C $Repo @GitArgs 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('git ' + ($GitArgs -join ' ') + ' failed: ' + (@($out) -join ' ')) }
    return (@($out) -join "`n")
}

function Add-Commit {
    param([string] $Repo, [string] $Message, [string] $Stamp, [switch] $AllowEmpty)
    $env:GIT_AUTHOR_DATE = $Stamp
    $env:GIT_COMMITTER_DATE = $Stamp
    $null = Invoke-Git $Repo @('add', '-A')
    if ($AllowEmpty) { $null = Invoke-Git $Repo @('commit', '--allow-empty', '-m', $Message, '--quiet') }
    else { $null = Invoke-Git $Repo @('commit', '-m', $Message, '--quiet') }
    return (Invoke-Git $Repo @('rev-parse', 'HEAD')).Trim()
}

function New-GitRepo {
    param([string] $Path)
    $null = [IO.Directory]::CreateDirectory($Path)
    $null = Invoke-Git $Path @('init', '-q')
    $null = Invoke-Git $Path @('config', 'user.email', 'quality@example.invalid')
    $null = Invoke-Git $Path @('config', 'user.name', 'Quality Fixture')
    $null = Invoke-Git $Path @('config', 'core.autocrlf', 'false')
    $null = Invoke-Git $Path @('config', 'commit.gpgsign', 'false')
}

function New-CommentLines {
    param([int] $Count, [string] $Prefix)
    $lines = New-Object System.Collections.Generic.List[string]
    for ($i = 1; $i -le $Count; $i++) { $lines.Add('// ' + $Prefix + ' line ' + $i) }
    return $lines.ToArray()
}

function Invoke-Runner {
    param(
        [string] $RepoRoot, [string] $StateRoot, [string] $Since,
        $BudgetSec = $null, [switch] $RunTests
    )
    $runner = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\Invoke-OrchQualitySnapshot.ps1'))
    $runnerArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $runner,
        '-RepoRoot', $RepoRoot, '-StateRoot', $StateRoot)
    if (-not [string]::IsNullOrWhiteSpace($Since)) { $runnerArgs += @('-Since', $Since) }
    if ($null -ne $BudgetSec) { $runnerArgs += @('-BudgetSec', [string]$BudgetSec) }
    if ($RunTests) { $runnerArgs += '-RunTests' }
    $oldErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = & powershell @runnerArgs 2>&1
        $exitCode = $LASTEXITCODE
    } finally { $ErrorActionPreference = $oldErrorAction }
    return [pscustomobject]@{ ExitCode = $exitCode; Output = (@($out) -join "`n") }
}

function Get-Snapshot {
    param([string] $StateRoot)
    $path = Join-Path $StateRoot 'usage\quality-snapshot.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    return (Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json)
}

function Get-Metric {
    param($Snapshot, [string] $Id)
    if ($null -eq $Snapshot) { return $null }
    foreach ($metric in @($Snapshot.metrics)) { if ($metric.id -eq $Id) { return $metric } }
    return $null
}

function Get-FileHashMap {
    param([string] $Path)
    $map = @{}
    if (-not [IO.Directory]::Exists($Path)) { return $map }
    $prefix = $Path.TrimEnd('\')
    foreach ($file in [IO.Directory]::EnumerateFiles($Path, '*', [IO.SearchOption]::AllDirectories)) {
        $rel = $file.Substring($prefix.Length + 1)
        $map[$rel] = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    }
    return $map
}

function Get-HashMapDifference {
    param($Before, $After)
    $diff = New-Object System.Collections.Generic.List[string]
    foreach ($key in $Before.Keys) {
        if (-not $After.ContainsKey($key) -or $After[$key] -ne $Before[$key]) { $diff.Add($key) }
    }
    foreach ($key in $After.Keys) { if (-not $Before.ContainsKey($key)) { $diff.Add($key) } }
    return $diff.ToArray()
}

function Get-NewKeys {
    param($Before, $After)
    return @($After.Keys | Where-Object { -not $Before.ContainsKey($_) })
}

$script:MetricIds = @(
    'cs.files-over-500', 'cs.new-over-500', 'ps.files-over-500', 'ps.new-over-500',
    'cs.methods-cc-over-15', 'cs.new-methods-cc-over-15', 'cs.todo-hack', 'ps.missing-header',
    'rework-rate', 'revert-commits', 'deepseek.task-wall-p50', 'deepseek.task-wall-p95',
    'deepseek.success-rate', 'deepseek.cache-read-share', 'deepseek.cost-per-task',
    'orch-tests.pass', 'orch-tests.fail', 'orch-tests.wall-seconds'
)

# ---------------------------------------------------------------------------
# Complexity unit cases (real module, dot-sourced only inside this process).
# ---------------------------------------------------------------------------
. (Join-Path $PSScriptRoot '..\OrchQualityComplexity.ps1')
. (Join-Path $PSScriptRoot '..\OrchQualityAgents.ps1')
. (Join-Path $PSScriptRoot '..\OrchUsageQualityTrend.ps1')
. (Join-Path $PSScriptRoot 'fixtures\quality\QualityTrendFixture.ps1')

$complexityCases = @(
    @{ Name = 'Flat'; Score = 0
       Text = 'public int Flat(int x) { return x + 1; }' },
    @{ Name = 'Nested'; Score = 3
       Text = 'public int Nested(int n) { for (int i = 0; i < n; i++) { if (i > 0) { return i; } } return 0; }' },
    @{ Name = 'Chain'; Score = 1
       Text = 'public bool Chain(bool a, bool b, bool c) { return a && b && c; }' },
    @{ Name = 'Noisy'; Score = 0
       Text = 'public void Noisy() { // if for while && ||' + "`n" + '    var s = "if for while && ||"; /* if for */ }' },
    @{ Name = 'Busy'; Score = 21
       Text = 'public void Busy(int x) { for (int a=0;a<x;a++) { for (int b=0;b<x;b++) { for (int c=0;c<x;c++) { if (a>0) { if (b>0) { if (c>0) { x++; } } } } } } }' }
)
foreach ($case in $complexityCases) {
    $found = @(Get-OrchQualityCsharpMethods $case.Text | Where-Object { $_.method -eq $case.Name })
    $score = if ($found.Count -eq 1) { $found[0].score } else { -999 }
    Check ('complexity ' + $case.Name + ' scores ' + $case.Score) ($score -eq $case.Score) ('score=' + $score + ' matches=' + $found.Count)
}

# ---------------------------------------------------------------------------
# Fixture: main repo with size, complexity, churn, revert and agent history.
# ---------------------------------------------------------------------------
$root = Join-Path $labRoot ('test-state\quality-' + [guid]::NewGuid().ToString('N'))
$repo = Join-Path $root 'repo'
$state = Join-Path $root 'state'
$savedAuthor = $env:GIT_AUTHOR_DATE
$savedCommitter = $env:GIT_COMMITTER_DATE
try {
    New-GitRepo $repo

    $legacy = @(New-CommentLines 599 'legacy') + @('public int LegacyOne(int x) { return x + 1; }')
    Write-FixtureFile (Join-Path $repo 'Assets\01_Game\LegacyBig.cs') ($legacy -join "`n")
    $grow = @(New-CommentLines 399 'grow') + @('public int GrowOne(int x) { return x + 1; }')
    Write-FixtureFile (Join-Path $repo 'Assets\01_Game\Grow.cs') ($grow -join "`n")
    $complex = @(
        'public int Flat(int x) { return x + 1; }',
        'public int Nested(int n) { for (int i = 0; i < n; i++) { if (i > 0) { return i; } } return 0; }',
        'public bool Chain(bool a, bool b, bool c) { return a && b && c; }',
        'public void Noisy() {',
        '    // if for while && || ?:',
        '    var s = "if for while && ||";',
        '    /* if for */',
        '}'
    )
    Write-FixtureFile (Join-Path $repo 'Assets\01_Game\Complex.cs') ($complex -join "`n")
    Write-FixtureFile (Join-Path $repo 'scripts\orch\Header.ps1') "# header`nWrite-Output 'header'"
    Write-FixtureFile (Join-Path $repo 'scripts\orch\NoHeader.ps1') "param()`nWrite-Output 'no header'"
    $c1 = Add-Commit $repo 'fixture baseline' '2026-01-01T00:00:00Z'

    $grow2 = @(New-CommentLines 519 'grow') + @('public int GrowOne(int x) { return x + 1; }')
    Write-FixtureFile (Join-Path $repo 'Assets\01_Game\Grow.cs') ($grow2 -join "`n")
    $busy = 'public void Busy(int x) { for (int a=0;a<x;a++) { for (int b=0;b<x;b++) { for (int c=0;c<x;c++) { if (a>0) { if (b>0) { if (c>0) { x++; } } } } } } }'
    $newBig = @('// TODO: split this file before it grows again', $busy) + @(New-CommentLines 508 'newbig')
    Write-FixtureFile (Join-Path $repo 'Assets\01_Game\NewBig.cs') ($newBig -join "`n")
    Write-FixtureFile (Join-Path $repo 'Assets\01_Game\Rework.cs') 'rework one'
    Write-FixtureFile (Join-Path $repo 'Assets\01_Game\Stable.cs') 'stable one'
    $c2 = Add-Commit $repo 'grow and add big files' '2026-01-01T01:00:00Z'

    Add-FixtureLine (Join-Path $repo 'Assets\01_Game\Rework.cs') 'rework two'
    $null = Add-Commit $repo 'rework again' '2026-01-01T02:00:00Z'
    Add-FixtureLine (Join-Path $repo 'Assets\01_Game\Rework.cs') 'rework three'
    $null = Add-Commit $repo 'rework third time' '2026-01-01T03:00:00Z'
    $null = Add-Commit $repo 'Revert: empty undo' '2026-01-01T04:00:00Z' -AllowEmpty

    $runA = Join-Path $repo 'artifacts\agent-bridge\run-a'
    Write-FixtureFile (Join-Path $runA 'summary.txt') "elapsed: 10s`nexit: 0"
    Write-FixtureFile (Join-Path $runA 'events.ndjson') (
        '{"type":"status","usage":{"inputTokens":100,"outputTokens":10,"cacheReadTokens":40,"cacheWriteTokens":0,"totalTokens":150}}' + "`n" +
        '{"type":"status","usage":{"inputTokens":50,"outputTokens":5,"cacheReadTokens":10,"cacheWriteTokens":0,"totalTokens":65}}')
    $runB = Join-Path $repo 'artifacts\agent-bridge\run-b'
    Write-FixtureFile (Join-Path $runB 'summary.txt') "elapsed: 30s`nexit: 1"
    $agentStamp = [DateTime]::SpecifyKind([datetime]'2026-01-02T00:00:00', [DateTimeKind]::Utc)
    [IO.Directory]::SetLastWriteTimeUtc($runA, $agentStamp)
    [IO.Directory]::SetLastWriteTimeUtc($runB, $agentStamp)

    # Churn-only repo: three one-line edits to Rework, Stable untouched since baseline.
    $churnRepo = Join-Path $root 'churn-repo'
    $churnState = Join-Path $root 'churn-state'
    New-GitRepo $churnRepo
    Write-FixtureFile (Join-Path $churnRepo 'Rework.cs') 'rework one'
    Write-FixtureFile (Join-Path $churnRepo 'Stable.cs') 'stable one'
    $churnC1 = Add-Commit $churnRepo 'churn baseline' '2026-01-01T00:00:00Z'
    Add-FixtureLine (Join-Path $churnRepo 'Rework.cs') 'rework two'
    $null = Add-Commit $churnRepo 'churn edit two' '2026-01-01T01:00:00Z'
    Add-FixtureLine (Join-Path $churnRepo 'Rework.cs') 'rework three'
    $null = Add-Commit $churnRepo 'churn edit three' '2026-01-01T02:00:00Z'
    Add-FixtureLine (Join-Path $churnRepo 'Rework.cs') 'rework four'
    $null = Add-Commit $churnRepo 'churn edit four' '2026-01-01T03:00:00Z'
    $null = Add-Commit $churnRepo 'Revert: empty undo' '2026-01-01T04:00:00Z' -AllowEmpty

    $emptyRepo = Join-Path $root 'empty-repo'
    $null = [IO.Directory]::CreateDirectory($emptyRepo)

    # -----------------------------------------------------------------------
    # Main snapshot: writes stay under the state root, repo bytes never change.
    # -----------------------------------------------------------------------
    $beforeFiles = Get-FileHashMap $root
    $beforeRepo = Get-FileHashMap $repo
    $run = Invoke-Runner -RepoRoot $repo -StateRoot $state -Since $c1
    $afterFiles = Get-FileHashMap $root
    $afterRepo = Get-FileHashMap $repo
    Check 'runner exits 0 on the main fixture' ($run.ExitCode -eq 0) $run.Output

    $changedRepo = @(Get-HashMapDifference $beforeRepo $afterRepo)
    Check 'snapshot run leaves every repo file byte-identical' ($changedRepo.Count -eq 0) ($changedRepo -join ', ')
    $newFiles = @(Get-NewKeys $beforeFiles $afterFiles)
    $outsideState = @($newFiles | Where-Object {
        $full = [IO.Path]::GetFullPath((Join-Path $root $_))
        -not $full.StartsWith($state + '\', [StringComparison]::OrdinalIgnoreCase)
    })
    Check 'every file created by the runner is under StateRoot' ($outsideState.Count -eq 0) ($outsideState -join ', ')
    $snapPath = Join-Path $state 'usage\quality-snapshot.json'
    $histPath = Join-Path $state 'usage\quality-history.jsonl'
    Check 'runner writes quality-snapshot.json and quality-history.jsonl' (
        [IO.File]::Exists($snapPath) -and [IO.File]::Exists($histPath)) $snapPath

    $snap = Get-Snapshot $state
    $csOver = Get-Metric $snap 'cs.files-over-500'
    $csNew = Get-Metric $snap 'cs.new-over-500'
    $psOver = Get-Metric $snap 'ps.files-over-500'
    $methods = Get-Metric $snap 'cs.methods-cc-over-15'
    $newMethods = Get-Metric $snap 'cs.new-methods-cc-over-15'
    $todo = Get-Metric $snap 'cs.todo-hack'
    $missing = Get-Metric $snap 'ps.missing-header'
    $rework = Get-Metric $snap 'rework-rate'
    $reverts = Get-Metric $snap 'revert-commits'
    $p50 = Get-Metric $snap 'deepseek.task-wall-p50'
    $p95 = Get-Metric $snap 'deepseek.task-wall-p95'
    $success = Get-Metric $snap 'deepseek.success-rate'
    $cache = Get-Metric $snap 'deepseek.cache-read-share'
    $cost = Get-Metric $snap 'deepseek.cost-per-task'
    $testPass = Get-Metric $snap 'orch-tests.pass'
    $testFail = Get-Metric $snap 'orch-tests.fail'
    $testWall = Get-Metric $snap 'orch-tests.wall-seconds'

    $actualIds = @($snap.metrics | ForEach-Object { $_.id })
    Check 'main snapshot exposes the 18 expected metric ids' (
        $actualIds.Count -eq $script:MetricIds.Count -and
        @($script:MetricIds | Where-Object { $actualIds -notcontains $_ }).Count -eq 0)
    Check 'main snapshot is complete (partial=false)' ($null -ne $snap -and -not [bool]$snap.partial)
    Check 'cs.files-over-500 = 3' ($null -ne $csOver -and [int]$csOver.value -eq 3) ('value=' + $csOver.value)
    Check 'cs.new-over-500 = 2' ($null -ne $csNew -and [int]$csNew.value -eq 2) ('value=' + $csNew.value)
    Check 'ps.files-over-500 = 0' ($null -ne $psOver -and [int]$psOver.value -eq 0) ('value=' + $psOver.value)
    Check 'cs.methods-cc-over-15 >= 1' ($null -ne $methods -and [int]$methods.value -ge 1) ('value=' + $methods.value)
    Check 'cs.new-methods-cc-over-15 >= 1' ($null -ne $newMethods -and [int]$newMethods.value -ge 1) ('value=' + $newMethods.value)
    Check 'cs.todo-hack >= 1' ($null -ne $todo -and [int]$todo.value -ge 1) ('value=' + $todo.value)
    Check 'ps.missing-header = 1' ($null -ne $missing -and [int]$missing.value -eq 1) ('value=' + $missing.value)
    Check 'main rework-rate is a percent value' (
        $null -ne $rework -and $null -ne $rework.value -and [double]$rework.value -ge 0 -and [double]$rework.value -le 100) ('value=' + $rework.value)
    Check 'revert-commits = 1' ($null -ne $reverts -and [int]$reverts.value -eq 1) ('value=' + $reverts.value)
    Check 'deepseek.task-wall-p50 = 10' ($null -ne $p50 -and [math]::Abs([double]$p50.value - 10) -lt 0.001) ('value=' + $p50.value)
    Check 'deepseek.task-wall-p95 = 30' ($null -ne $p95 -and [math]::Abs([double]$p95.value - 30) -lt 0.001) ('value=' + $p95.value)
    Check 'deepseek.success-rate = 50' ($null -ne $success -and [math]::Abs([double]$success.value - 50) -lt 0.001) ('value=' + $success.value)
    Check 'deepseek.cache-read-share = 23.26' ($null -ne $cache -and [math]::Abs([double]$cache.value - 23.26) -lt 0.001) ('value=' + $cache.value)
    Check 'deepseek.cost-per-task is null' ($null -ne $cost -and $null -eq $cost.value) ('value=' + $cost.value)
    Check 'orch-tests.pass is null without -RunTests' ($null -ne $testPass -and $null -eq $testPass.value) ('value=' + $testPass.value)
    Check 'orch-tests.fail is null without -RunTests' ($null -ne $testFail -and $null -eq $testFail.value) ('value=' + $testFail.value)
    Check 'orch-tests.wall-seconds is null without -RunTests' ($null -ne $testWall -and $null -eq $testWall.value) ('value=' + $testWall.value)

    # -----------------------------------------------------------------------
    # Empty agent repo: no artifacts directory means no tasks and null values.
    # -----------------------------------------------------------------------
    $emptyScan = Get-OrchQualityAgentScan -RepoRoot $emptyRepo
    Check 'empty agent scan has tasks=0' ([int]$emptyScan.tasks -eq 0) ('tasks=' + $emptyScan.tasks)
    Check 'empty agent scan values are all null' (
        $null -eq $emptyScan.wallP50 -and $null -eq $emptyScan.wallP95 -and
        $null -eq $emptyScan.successRate -and $null -eq $emptyScan.cacheReadShare -and
        $null -eq $emptyScan.costPerTask) 'expected five null metrics'

    # -----------------------------------------------------------------------
    # Churn-only repo: two re-edited lines out of three changed lines = 66.67%.
    # -----------------------------------------------------------------------
    $churnRun = Invoke-Runner -RepoRoot $churnRepo -StateRoot $churnState -Since $churnC1
    $churnSnap = Get-Snapshot $churnState
    $churnRework = Get-Metric $churnSnap 'rework-rate'
    $churnReverts = Get-Metric $churnSnap 'revert-commits'
    Check 'churn-only runner exits 0' ($churnRun.ExitCode -eq 0) $churnRun.Output
    Check 'churn-only rework-rate = 66.67 (+/- 0.1)' (
        $null -ne $churnRework -and [math]::Abs([double]$churnRework.value - 66.67) -le 0.1) ('value=' + $churnRework.value)
    Check 'churn-only revert-commits = 1' ($null -ne $churnReverts -and [int]$churnReverts.value -eq 1) ('value=' + $churnReverts.value)

    # -----------------------------------------------------------------------
    # Budget exhaustion writes a partial snapshot and exactly one history line.
    # -----------------------------------------------------------------------
    $stateBudget = Join-Path $root 'state-budget'
    $budgetRun = Invoke-Runner -RepoRoot $repo -StateRoot $stateBudget -Since $c1 -BudgetSec 0
    $budgetSnap = Get-Snapshot $stateBudget
    $budgetHist = Join-Path $stateBudget 'usage\quality-history.jsonl'
    Check 'budget runner exits 0' ($budgetRun.ExitCode -eq 0) $budgetRun.Output
    Check 'budget snapshot has partial=true' ($null -ne $budgetSnap -and [bool]$budgetSnap.partial -eq $true)
    Check 'budget snapshot has at least one partial metric' (
        $null -ne $budgetSnap -and @($budgetSnap.metrics | Where-Object { [bool]$_.partial }).Count -ge 1)
    Check 'budget history has exactly one line' (
        [IO.File]::Exists($budgetHist) -and [IO.File]::ReadAllLines($budgetHist).Count -eq 1)

    # -----------------------------------------------------------------------
    # History cap: 370 seeded lines + one new line keep exactly the last 365.
    # -----------------------------------------------------------------------
    $capState = Join-Path $root 'state-cap'
    $capUsage = Join-Path $capState 'usage'
    $null = [IO.Directory]::CreateDirectory($capUsage)
    $seedLine = '{"version":"orch-quality-history-v1","generatedUtc":"2026-01-01T00:00:00Z","partial":false,"values":{}}'
    $seedLines = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt 370; $i++) { $seedLines.Add($seedLine) }
    Write-FixtureFile (Join-Path $capUsage 'quality-history.jsonl') (($seedLines -join "`n") + "`n")
    $capRun = Invoke-Runner -RepoRoot $repo -StateRoot $capState -Since $c1
    $capSnap = Get-Snapshot $capState
    $capHist = Join-Path $capUsage 'quality-history.jsonl'
    $capLines = @([IO.File]::ReadAllLines($capHist))
    Check 'history cap runner exits 0' ($capRun.ExitCode -eq 0) $capRun.Output
    Check 'history cap keeps exactly 365 lines' ($capLines.Count -eq 365) ('lines=' + $capLines.Count)
    $lastOk = $false
    if ($capLines.Count -gt 0 -and $null -ne $capSnap) {
        try {
            $lastEntry = $capLines[$capLines.Count - 1] | ConvertFrom-Json
            $lastOk = ($lastEntry.version -eq 'orch-quality-history-v1' -and
                $lastEntry.generatedUtc -eq $capSnap.generatedUtc)
        } catch { $lastOk = $false }
    }
    Check 'history cap last line is the new snapshot' $lastOk

    # -----------------------------------------------------------------------
    # Card reader / HTML: real snapshot first, then manual state roots.
    # -----------------------------------------------------------------------
    $trend = Get-OrchUsageQualityTrend -StateRoot $state
    Check 'card: main snapshot is available' ($trend.available -eq $true)
    Check 'card: main snapshot has 18 rows' (@($trend.rows).Count -eq 18)
    Check 'card: main snapshot reports one snapshot' ([int]$trend.snapshots -eq 1)
    $blank = $true
    foreach ($row in @($trend.rows)) {
        if ($null -ne $row.vsLast -or $null -ne $row.vsFirst) { $blank = $false }
    }
    Check 'card: one snapshot leaves every comparison blank' $blank
    $html = Get-OrchUsageQualityTrendHtml -StateRoot $state
    $head = '<th>Metric</th><th>Now</th><th>vs last %</th><th>vs first %</th><th>Trend</th><th>Snapshots</th><th>Age</th>'
    Check 'card HTML has the exact trend headers' ($html.Contains($head))
    Check 'card HTML has the trend title' ($html.Contains('Speed &amp; code quality trend'))

    $nowUtc = [DateTimeOffset]::UtcNow
    $t1 = $nowUtc.AddHours(-2).ToString('o')
    $t2 = $nowUtc.AddHours(-1).ToString('o')
    $past = $nowUtc.AddMinutes(-30).ToString('o')
    $baseHistory = @(
        [pscustomobject]@{ generatedUtc = $t1; values = @{ 'cs.files-over-500' = 10; 'deepseek.success-rate' = 50 } },
        [pscustomobject]@{ generatedUtc = $t2; values = @{ 'cs.files-over-500' = 8; 'deepseek.success-rate' = 60 } }
    )
    $m1 = Join-Path $root 'manual-better'
    Write-ManualState -StateRoot $m1 -History $baseHistory `
        -SnapshotValues @{ 'cs.files-over-500' = 8; 'deepseek.success-rate' = 60 } -GeneratedUtc $t2
    $trend1 = Get-OrchUsageQualityTrend -StateRoot $m1
    $csRow = Get-TrendRow $trend1 'cs.files-over-500'
    $dsRow = Get-TrendRow $trend1 'deepseek.success-rate'
    Check 'card: lower-better drop is +20.0 vsLast' ($null -ne $csRow -and [math]::Abs([double]$csRow.vsLast - 20.0) -lt 0.001) ('vsLast=' + $csRow.vsLast)
    Check 'card: lower-better drop is better' ($null -ne $csRow -and $csRow.trend -eq 'better')
    Check 'card: higher-better rise is +20.0 vsLast' ($null -ne $dsRow -and [math]::Abs([double]$dsRow.vsLast - 20.0) -lt 0.001) ('vsLast=' + $dsRow.vsLast)
    Check 'card: higher-better rise is better' ($null -ne $dsRow -and $dsRow.trend -eq 'better')
    Check 'card: two comparable snapshots' ([int]$trend1.snapshots -eq 2) ('snapshots=' + $trend1.snapshots)
    $html1 = Get-OrchUsageQualityTrendHtml -StateRoot $m1
    Check 'card: better HTML shows +20.0% and Better' ($html1.Contains('+20.0%') -and $html1.Contains('Better'))

    $m2 = Join-Path $root 'manual-worse'
    Write-ManualState -StateRoot $m2 -History $baseHistory `
        -SnapshotValues @{ 'cs.files-over-500' = 12; 'deepseek.success-rate' = 40 } -GeneratedUtc $t2
    $trend2 = Get-OrchUsageQualityTrend -StateRoot $m2
    $csRow2 = Get-TrendRow $trend2 'cs.files-over-500'
    $dsRow2 = Get-TrendRow $trend2 'deepseek.success-rate'
    Check 'card: lower-better rise is -20.0 vsLast' ($null -ne $csRow2 -and [math]::Abs([double]$csRow2.vsLast + 20.0) -lt 0.001) ('vsLast=' + $csRow2.vsLast)
    Check 'card: lower-better rise is worse' ($null -ne $csRow2 -and $csRow2.trend -eq 'worse')
    Check 'card: higher-better fall is -20.0 vsLast' ($null -ne $dsRow2 -and [math]::Abs([double]$dsRow2.vsLast + 20.0) -lt 0.001) ('vsLast=' + $dsRow2.vsLast)
    Check 'card: higher-better fall is worse' ($null -ne $dsRow2 -and $dsRow2.trend -eq 'worse')
    $html2 = Get-OrchUsageQualityTrendHtml -StateRoot $m2
    Check 'card: worse HTML shows -20.0% and Worse' ($html2.Contains('-20.0%') -and $html2.Contains('Worse'))

    $m3 = Join-Path $root 'manual-single'
    Write-ManualState -StateRoot $m3 -SnapshotValues @{ 'cs.files-over-500' = 8 } -GeneratedUtc $past
    $html3 = Get-OrchUsageQualityTrendHtml -StateRoot $m3
    $row3 = Get-HtmlRow $html3 'cs.files-over-500'
    $dashes = ([regex]::Matches($row3, '—')).Count
    Check 'card: single snapshot row has two blank comparisons' ($dashes -eq 2) ('dashes=' + $dashes)
    Check 'card: single snapshot row has no signed percentage' (-not ($row3 -match '[+-][0-9.]+%')) $row3

    $m4 = Join-Path $root 'manual-escape'
    Write-ManualState -StateRoot $m4 -GeneratedUtc $past -SnapshotValues @{ 'cs.files-over-500' = 8 } `
        -MeasuredOverrides @{ 'cs.files-over-500' = '<img src=x onerror=alert(1)>'; 'cs.new-over-500' = '<script>alert(1)</script>' }
    $html4 = Get-OrchUsageQualityTrendHtml -StateRoot $m4
    Check 'card HTML escapes an img payload' ($html4.Contains('&lt;img') -and -not $html4.Contains('<img'))
    Check 'card HTML escapes a script payload' ($html4.Contains('&lt;script') -and -not $html4.Contains('<script>'))

    $m5 = Join-Path $root 'manual-future'
    Write-ManualState -StateRoot $m5 -GeneratedUtc $nowUtc.AddDays(1).ToString('o') -SnapshotValues @{ 'cs.files-over-500' = 8 }
    $trend5 = Get-OrchUsageQualityTrend -StateRoot $m5
    Check 'card: future generatedUtc is unavailable' ($trend5.available -eq $false)

    $m6 = Join-Path $root 'manual-unknown-metric'
    Write-ManualState -StateRoot $m6 -GeneratedUtc $past -SnapshotValues @{ 'cs.files-over-500' = 8 } -ExtraMetricId 'bogus.metric'
    $trend6 = Get-OrchUsageQualityTrend -StateRoot $m6
    Check 'card: unknown metric id is unavailable' ($trend6.available -eq $false)

    $m7 = Join-Path $root 'manual-unknown-history'
    $badHistory = @([pscustomobject]@{ generatedUtc = $t1; values = @{ 'cs.files-over-500' = 8; 'bogus.metric' = 1 } })
    Write-ManualState -StateRoot $m7 -History $badHistory -GeneratedUtc $t2 -SnapshotValues @{ 'cs.files-over-500' = 8 }
    $trend7 = Get-OrchUsageQualityTrend -StateRoot $m7
    Check 'card: unknown history id leaves one snapshot' ($trend7.available -eq $true -and [int]$trend7.snapshots -eq 1) ('available=' + $trend7.available + ' snapshots=' + $trend7.snapshots)

    $m8 = Join-Path $root 'manual-oversized'
    Write-ManualState -StateRoot $m8 -GeneratedUtc $past -SnapshotValues @{ 'cs.files-over-500' = 8 } -PaddingBytes 270000
    $size = (Get-Item -LiteralPath (Join-Path $m8 'usage\quality-snapshot.json')).Length
    $trend8 = Get-OrchUsageQualityTrend -StateRoot $m8
    Check 'card: oversized snapshot is unavailable' ($size -gt 262144 -and $trend8.available -eq $false) ('bytes=' + $size)
} catch {
    Check 'suite completed without an unhandled error' $false $_.Exception.Message
} finally {
    $env:GIT_AUTHOR_DATE = $savedAuthor
    $env:GIT_COMMITTER_DATE = $savedCommitter
    if ([IO.Directory]::Exists($root)) {
        $fullRoot = [IO.Path]::GetFullPath($root)
        $testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state'))
        if ($fullRoot.StartsWith($testState + '\', [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $fullRoot -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Output ('totalChecks: ' + $script:CheckCount)
if ($script:FailCount -gt 0) { exit 1 }
exit 0
