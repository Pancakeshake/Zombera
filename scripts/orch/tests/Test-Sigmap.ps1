<#
.SYNOPSIS
    Offline tests for SigMap brief context, `orch sigmap` and preflight index health.
.DESCRIPTION
    Every fixture and override lives under A:\ZomberaTemp\orch-lab\test-state.
    A fake sigmap is the only command used, except the final read-only live smoke.
    Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('sm-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$agents = Join-Path $labRoot 'scripts\agents'
$module = Join-Path $agents 'SigmapContext.ps1'
$invokeDeepSeek = Join-Path $agents 'Invoke-DeepSeek.ps1'
$invokeCodex = Join-Path $agents 'Invoke-Codex.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else {
        $script:failures++
        if ($Detail.Length -gt 300) { $Detail = $Detail.Substring(0, 300) }
        Write-Host "  FAIL  $What  $Detail"
    }
}

function Write-Text([string] $Path, [string] $Text) {
    $dir = Split-Path -Parent $Path
    if ($dir) { $null = New-Item -ItemType Directory -Path $dir -Force }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $StateRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit($LimitSec * 1000)) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr }
}

function New-FakeSigmap([string] $Dir) {
    $path = Join-Path $Dir 'fake-sigmap.ps1'
    $body = @'
$ErrorActionPreference = 'Stop'
$query = ''
$health = $false
for ($i = 0; $i -lt $args.Count; $i++) {
    if ($args[$i] -eq '--query' -and $i + 1 -lt $args.Count) { $query = [string]$args[$i + 1]; $i++ }
    elseif ($args[$i] -eq '--health') { $health = $true }
}
if ($env:ORCH_TEST_SIGMAP_LOG) {
    [IO.File]::AppendAllText($env:ORCH_TEST_SIGMAP_LOG, $query + "`n")
}
$mode = [string]$env:ORCH_TEST_SIGMAP_MODE
if ($health) {
    if ($mode -eq 'health-bad') { Write-Output 'not json'; exit 0 }
    Write-Output '{"score":87}'
    exit 0
}
if ($mode -eq 'exit2') { exit 2 }
if ($mode -eq 'stdin') {
    $null = [Console]::In.ReadToEnd()
    Write-Output '{"query":"stdin","results":[{"rank":1,"file":"Assets/Stdin.cs","score":1,"sigs":[]}]}'
    exit 0
}
if ($mode -eq 'sleep-tree') {
    if ($env:ORCH_TEST_SIGMAP_PID) { [IO.File]::WriteAllText($env:ORCH_TEST_SIGMAP_PID, [string]$PID) }
    $child = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList @('-NoProfile', '-Command', 'Start-Sleep -Seconds 30') -PassThru -WindowStyle Hidden
    if ($env:ORCH_TEST_SIGMAP_CHILD_PID) { [IO.File]::WriteAllText($env:ORCH_TEST_SIGMAP_CHILD_PID, [string]$child.Id) }
    Start-Sleep -Seconds 30
    exit 0
}
if ($mode -eq 'nonjson') { Write-Output 'this is not json'; exit 0 }
if ($mode -eq 'sleep') { Start-Sleep -Seconds 10; exit 0 }
$json = ''
if ($mode -eq 'tie') {
    $json = '{"query":"' + $query + '","results":[{"rank":1,"file":"Assets/Game/High.cs","score":5,"sigs":["High()"]},{"rank":2,"file":"Assets/Game/TieA.cs","score":4,"sigs":["TieA()"]},{"rank":3,"file":"Assets/Game/TieB.cs","score":4,"sigs":["TieB()"]}]}'
} elseif ($mode -eq 'hints') {
    if ($query -eq 'Alpha') { $json = '{"query":"Alpha","results":[{"rank":1,"file":"Assets/Tests/AlphaTests.cs","score":2,"sigs":["Alpha()"]},{"rank":2,"file":"Assets/Game/Alpha.cs","score":1,"sigs":["Alpha()"]}]}' }
    elseif ($query -eq 'Beta') { $json = '{"query":"Beta","results":[{"rank":1,"file":"Assets/Tests/BetaTests.cs","score":2,"sigs":["Beta()"]},{"rank":2,"file":"Assets/Game/Beta.cs","score":1,"sigs":["Beta()"]}]}' }
    else { $json = '{"query":"' + $query + '","results":[{"rank":1,"file":"Assets/Game/Other.cs","score":1,"sigs":["Other()"]}]}' }
} else {
    $json = '{"query":"' + $query + '","results":[{"rank":1,"file":"Assets/Game/' + $query + '.cs","score":9,"sigs":["Echo()"]}]}'
}
if ($env:ORCH_TEST_SIGMAP_ASK -eq '1') {
    [IO.File]::WriteAllText($env:ORCH_TEST_SIGMAP_ASK_FILE, $json, (New-Object Text.UTF8Encoding($false)))
    Start-Sleep -Milliseconds 800
    exit 0
}
Write-Output $json
'@
    Write-Text $path $body
    return $path
}

. $module
. (Join-Path $labRoot 'scripts\orch\OrchSigmap.ps1')
. (Join-Path $PSScriptRoot 'Test-SigmapSignatures.ps1')

function Test-TiesAndBlock {
    Write-Host 'format: tied ranks are listed and marked; the block stays under 2,500 chars'
    $env:ORCH_TEST_SIGMAP_MODE = 'tie'
    $r = Get-SigmapQuery -Question 'tie' -Repo $StateRoot -Top 8
    Check 'three fixture results: ok=true and two tied ranks 2,3' ($r.ok -and @($r.results).Count -eq 3 -and (@($r.tied) -join ',') -eq '2,3') "ok=$($r.ok) tied=$($r.tied -join ',') err=$($r.error)"
    $block = Format-SigmapContext $r
    Check 'block identifies itself as hints and marks the tied group' ($block.StartsWith('## Start here (SigMap retrieval hints only; verify AGENTS.md and source)') -and $block -match 'TieA\.cs.*same score: order is arbitrary' -and $block -match 'TieB\.cs.*same score: order is arbitrary') $block

    $results = @()
    for ($i = 1; $i -le 30; $i++) {
        $sigs = @()
        for ($j = 1; $j -le 20; $j++) { $sigs += "Method$j(int a, string b) -> int" }
        $results += [pscustomobject]@{ rank = $i; file = "Assets/Game/VeryLongDirectory/File$i.cs"; score = [double](100 - $i); sigs = $sigs }
    }
    $big = [pscustomobject]@{ ok = $true; results = @($results); tied = @() }
    $bigBlock = Format-SigmapContext $big
    Check '30 results x 20 signatures: block under 2,500 chars' ($bigBlock.Length -le 2500 -and $bigBlock.Length -gt 100) "length=$($bigBlock.Length)"
    Check 'a failed query formats as an empty block' ((Format-SigmapContext ([pscustomobject]@{ ok = $false })) -eq '')
}

function Test-QueryFailures {
    Write-Host 'query failures: non-JSON, timeout and missing command return ok=false without throwing'
    $env:ORCH_TEST_SIGMAP_MODE = 'nonjson'
    $threw = $false; $r = $null
    try { $r = Get-SigmapQuery -Question 'bad' -Repo $StateRoot } catch { $threw = $true }
    Check 'non-JSON output: ok=false, no throw, empty block' (-not $threw -and -not $r.ok -and $r.error -and (Format-SigmapContext $r) -eq '') "threw=$threw ok=$($r.ok) err=$($r.error)"

    $env:ORCH_TEST_SIGMAP_MODE = 'sleep'
    $threw = $false; $r = $null
    try { $r = Get-SigmapQuery -Question 'slow' -Repo $StateRoot -TimeoutSec 2 } catch { $threw = $true }
    Check 'timeout: ok=false naming timeout, no throw, empty block' (-not $threw -and -not $r.ok -and $r.error -match 'timeout' -and (Format-SigmapContext $r) -eq '') "threw=$threw ok=$($r.ok) err=$($r.error)"

    $env:ORCH_TEST_SIGMAP_MODE = 'echo'
    $env:ORCH_TEST_SIGMAP_MISSING = '1'
    try { $r = Get-SigmapQuery -Question 'missing' -Repo $StateRoot } finally { Remove-Item Env:\ORCH_TEST_SIGMAP_MISSING -ErrorAction SilentlyContinue }
    Check 'missing command: ok=false naming the command, empty block' (-not $r.ok -and $r.error -match 'not found' -and (Format-SigmapContext $r) -eq '') "ok=$($r.ok) err=$($r.error)"
}

function Test-BriefAssembly {
    Write-Host 'brief: no parameter is byte-identical; with a question the block is appended and recorded'
    $env:ORCH_TEST_SIGMAP_MODE = 'echo'
    $task = @('implement', 'zombie damage')
    $baseline = ($task -join ' ').Trim()
    $plain = Get-DeepSeekBriefText -Task $task
    Check 'brief assembly preserves inline task prefix and appends ctx guidance once' ($plain.StartsWith($baseline, [StringComparison]::Ordinal) -and ([regex]::Matches($plain, 'ctx-guidance:v1:begin')).Count -eq 1) "got='$plain'"
    $taskPath = Join-Path $StateRoot 'whitespace-task.txt'
    $exactTask = "`r`n  original task words  `r`n"
    [IO.File]::WriteAllText($taskPath, $exactTask, (New-Object Text.UTF8Encoding($false)))
    $fileBrief = Get-DeepSeekBriefText -TaskFile $taskPath
    Check 'task file leading and trailing whitespace is preserved exactly and helper runs once' ($fileBrief.StartsWith($exactTask, [StringComparison]::Ordinal) -and ([regex]::Matches($fileBrief, 'ctx-guidance:v1:begin')).Count -eq 1) ''
    $invokeText = [IO.File]::ReadAllText($invokeDeepSeek, [Text.Encoding]::UTF8)
    Check 'Invoke-DeepSeek exposes -SigmapQuestion and dot-sources SigmapContext.ps1' ($invokeText -match '\$SigmapQuestion' -and $invokeText -match 'SigmapContext\.ps1')

    $dir = New-Case 'brief'
    $added = Add-SigmapContextToBrief -BriefText $plain -Question 'where is damage' -RunDir $dir
    $saved = Join-Path $dir 'sigmap-context.md'
    Check 'with a question: brief contains the block' ($added.BriefText -match '## Start here \(SigMap retrieval hints only; verify AGENTS\.md and source\)' -and $added.BriefText -match 'Assets/Game/where is damage\.cs') $added.BriefText
    Check 'with a question: sigmap-context.md holds the appended block' ((Test-Path -LiteralPath $saved) -and ([IO.File]::ReadAllText($saved, [Text.Encoding]::UTF8)).StartsWith('## Start here')) "saved=$saved"
    Check 'with a question: the trace names ok, files and secs' ($added.Trace -match '^sigmap: ok=true files=1 secs=[0-9.]+$') $added.Trace
    $env:ORCH_TEST_SIGMAP_MODE = 'nonjson'
    $failedDir = New-Case 'brief-fail'
    $failed = Add-SigmapContextToBrief -BriefText $plain -Question 'bad' -RunDir $failedDir
    Check 'a failed query leaves the brief unchanged and records why' ($failed.BriefText -ceq $plain -and $failed.Trace -match '^sigmap: ok=false files=0 secs=.* error=' -and -not (Test-Path -LiteralPath (Join-Path $failedDir 'sigmap-context.md'))) $failed.Trace
}

function Test-ConcurrentQueries {
    Write-Host 'concurrency: two jobs get their own answers; the ask-like control is detected'
    $env:ORCH_TEST_SIGMAP_MODE = 'echo'
    $jobA = Start-Job -ScriptBlock {
        param($module, $fake, $state, $q)
        $env:ORCH_TEST_SIGMAP = $fake
        $env:ORCH_TEST_SIGMAP_MODE = 'echo'
        . $module
        Get-SigmapQuery -Question $q -Repo $state -Top 3
    } -ArgumentList $module, $env:ORCH_TEST_SIGMAP, $StateRoot, 'question-alpha'
    $jobB = Start-Job -ScriptBlock {
        param($module, $fake, $state, $q)
        $env:ORCH_TEST_SIGMAP = $fake
        $env:ORCH_TEST_SIGMAP_MODE = 'echo'
        . $module
        Get-SigmapQuery -Question $q -Repo $state -Top 3
    } -ArgumentList $module, $env:ORCH_TEST_SIGMAP, $StateRoot, 'question-beta'
    try {
        $null = Wait-Job -Job @($jobA, $jobB) -Timeout 40
        $a = Receive-Job -Job $jobA
        $b = Receive-Job -Job $jobB
    } finally { Remove-Job -Job @($jobA, $jobB) -Force -ErrorAction SilentlyContinue }
    Check 'two concurrent calls each keep their own question' ($a.ok -and $b.ok -and $a.question -eq 'question-alpha' -and $b.question -eq 'question-beta' -and $a.results[0].file -match 'question-alpha' -and $b.results[0].file -match 'question-beta') "a=$($a.question)/$($a.results[0].file) b=$($b.question)/$($b.results[0].file)"

    $shared = Join-Path (New-Case 'ask-control') 'shared.json'
    $env:ORCH_TEST_SIGMAP_ASK = '1'
    $env:ORCH_TEST_SIGMAP_ASK_FILE = $shared
    $jobC = Start-Job -ScriptBlock {
        param($module, $fake, $state, $q, $askFile)
        $env:ORCH_TEST_SIGMAP = $fake
        $env:ORCH_TEST_SIGMAP_MODE = 'echo'
        $env:ORCH_TEST_SIGMAP_ASK = '1'
        $env:ORCH_TEST_SIGMAP_ASK_FILE = $askFile
        . $module
        Get-SigmapQuery -Question $q -Repo $state -Top 3
    } -ArgumentList $module, $env:ORCH_TEST_SIGMAP, $StateRoot, 'control-alpha', $shared
    $jobD = Start-Job -ScriptBlock {
        param($module, $fake, $state, $q, $askFile)
        $env:ORCH_TEST_SIGMAP = $fake
        $env:ORCH_TEST_SIGMAP_MODE = 'echo'
        $env:ORCH_TEST_SIGMAP_ASK = '1'
        $env:ORCH_TEST_SIGMAP_ASK_FILE = $askFile
        . $module
        Get-SigmapQuery -Question $q -Repo $state -Top 3
    } -ArgumentList $module, $env:ORCH_TEST_SIGMAP, $StateRoot, 'control-beta', $shared
    try {
        $null = Wait-Job -Job @($jobC, $jobD) -Timeout 40
        $c = Receive-Job -Job $jobC
        $d = Receive-Job -Job $jobD
    } finally {
        Remove-Job -Job @($jobC, $jobD) -Force -ErrorAction SilentlyContinue
        Remove-Item Env:\ORCH_TEST_SIGMAP_ASK -ErrorAction SilentlyContinue
        Remove-Item Env:\ORCH_TEST_SIGMAP_ASK_FILE -ErrorAction SilentlyContinue
    }
    $lost = ($c.results[0].file -notmatch 'control-alpha') -or ($d.results[0].file -notmatch 'control-beta')
    Check 'must-detect control detected: ask-like shared output loses one concurrent answer' $lost "c=$($c.question)/$($c.results[0].file) d=$($d.question)/$($d.results[0].file)"
}

function Test-Hints {
    Write-Host 'hints: public methods are queried, only test files are returned, at most five queries'
    $dir = New-Case 'hints'
    $repo = Join-Path $dir 'repo'
    $source = @'
public class Fixture
{
    public void Alpha() { }
    public int Beta(int x) { return x; }
    public string Gamma() { return ""; }
    public bool Delta() { return false; }
    public void Epsilon() { }
    public void Zeta() { }
    public void Eta() { }
}
'@
    Write-Text (Join-Path $repo 'Assets\Game\Fixture.cs') $source
    $log = Join-Path $dir 'queries.log'
    Write-Text $log ''
    $env:ORCH_TEST_SIGMAP_REPO = $repo
    $env:ORCH_TEST_SIGMAP_MODE = 'hints'
    $env:ORCH_TEST_SIGMAP_LOG = $log
    try { $tests = @(Get-OrchSigmapHints -ChangedFile 'Assets/Game/Fixture.cs') }
    finally {
        Remove-Item Env:\ORCH_TEST_SIGMAP_REPO -ErrorAction SilentlyContinue
        Remove-Item Env:\ORCH_TEST_SIGMAP_LOG -ErrorAction SilentlyContinue
    }
    Check 'only fixture test files are returned' ($tests.Count -eq 2 -and ($tests -join ',') -match 'AlphaTests\.cs' -and ($tests -join ',') -match 'BetaTests\.cs' -and ($tests -join ',') -notmatch 'Assets/Game/Alpha\.cs') ($tests -join ',')
    $queries = @([IO.File]::ReadAllLines($log, [Text.Encoding]::UTF8) | Where-Object { $_ })
    Check 'at most five public methods are queried' ($queries.Count -le 5 -and $queries.Count -ge 2) "queries=$($queries -join ',')"
}

function New-PreflightFixture {
    param([string] $Name)
    $dir = New-Case $Name
    $repo = Join-Path $dir 'repo'
    $null = New-Item -ItemType Directory -Path $repo -Force
    Write-Text (Join-Path $repo 'Assets\Game\A.cs') 'public class A { public void M() { } }'
    Write-Text (Join-Path $repo 'a.txt') 'base'
    $null = & git -C $repo init -q 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t add -A 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t commit -qm base 2>&1
    $saves = Join-Path $dir 'saves'
    $jobs = Join-Path $dir 'jobs'
    $null = New-Item -ItemType Directory -Path $saves -Force
    $null = New-Item -ItemType Directory -Path $jobs -Force
    Write-Text (Join-Path $jobs 'last-job.txt') "running=false`n"
    $index = Join-Path $repo '.sigmap\context.md'
    Write-Text $index 'index'
    $extractor = Join-Path $dir 'csharp.js'
    Write-Text $extractor 'const typeRe = /(?:(?:abstract|sealed|static|partial)\s+)*/;'
    return [pscustomobject]@{ Dir = $dir; Repo = $repo; Saves = $saves; Jobs = $jobs; Index = $index; Extractor = $extractor }
}

function Invoke-SigmapPreflight($f, [hashtable] $More = @{}) {
    $args = @('-Offline', '-Repo', $f.Repo, '-SavesDir', $f.Saves, '-JobsDir', $f.Jobs,
        '-CpuSample', '5', '-MinFreeGB', '0', '-BlenderNames', 'zzz-no-such-blender',
        '-PlayerNames', 'zzz-no-such-player', '-Actor', 'tester', '-StateRoot', $f.Dir)
    $vars = @{
        ORCH_TEST_SIGMAP = $env:ORCH_TEST_SIGMAP
        ORCH_TEST_SIGMAP_EXTRACTOR = $f.Extractor
        ORCH_TEST_SIGMAP_MODE = 'health'
    }
    foreach ($k in $More.Keys) { $vars[$k] = $More[$k] }
    return Invoke-Host (@($orch, 'preflight') + $args) $vars
}

function Test-PreflightLines {
    Write-Host 'preflight: index age, partial patch and health are INFO only, never a blocking result'
    $f = New-PreflightFixture 'preflight'
    [IO.File]::SetLastWriteTimeUtc($f.Index, (Get-Date).ToUniversalTime().AddHours(-3))
    $r = Invoke-SigmapPreflight $f
    Check 'patch present and health score are reported as INFO' ($r.out -match 'INFO sigmap-partial-patch present' -and $r.out -match 'INFO sigmap-health score=87') $r.out
    Check 'an older index reports stale by hours and preflight still exits 0' ($r.exit -eq 0 -and $r.out -match 'INFO sigmap-index-age stale by [0-9.]+h') "exit=$($r.exit) $($r.out)"
    Check 'the SigMap lines cannot produce FAIL' ($r.out -notmatch 'FAIL sigmap-') $r.out

    Write-Text $f.Extractor 'const typeRe = /class/;'
    [IO.File]::SetLastWriteTimeUtc($f.Index, (Get-Date).ToUniversalTime().AddHours(3))
    $r = Invoke-SigmapPreflight $f
    Check 'patch missing is named with the AGENTS.md remedy' ($r.out -match 'INFO sigmap-partial-patch MISSING \(reapply, see AGENTS\.md section 6\)') $r.out
    Check 'an index newer than the last .cs commit is fresh' ($r.out -match 'INFO sigmap-index-age fresh' -and $r.exit -eq 0) "exit=$($r.exit) $($r.out)"

    $r = Invoke-SigmapPreflight $f @{ ORCH_TEST_SIGMAP_MODE = 'health-bad' }
    Check 'health failure is unavailable, not a FAIL' ($r.exit -eq 0 -and $r.out -match 'INFO sigmap-health health unavailable' -and $r.out -notmatch 'FAIL sigmap-') "exit=$($r.exit) $($r.out)"
}

function Test-OrchSigmapCli {
    Write-Host 'cli: orch sigmap prints compact results and -Json prints the result object'
    $dir = New-Case 'cli'
    $vars = @{ ORCH_TEST_SIGMAP = $env:ORCH_TEST_SIGMAP; ORCH_TEST_SIGMAP_MODE = 'tie' }
    $jsonRun = Invoke-Host @($orch, 'sigmap', 'tie query', '-Top', '3', '-Json', '-StateRoot', $dir) $vars
    $obj = $null
    try { $obj = ConvertFrom-Json -InputObject $jsonRun.out } catch { }
    Check 'orch sigmap -Json returns the result object' ($jsonRun.exit -eq 0 -and $null -ne $obj -and $obj.ok -eq $true -and @($obj.results).Count -eq 3 -and (@($obj.tied) -join ',') -eq '2,3') "exit=$($jsonRun.exit) $($jsonRun.out) $($jsonRun.err)"
    $textRun = Invoke-Host @($orch, 'sigmap', 'tie query', '-Top', '3', '-StateRoot', $dir) $vars
    Check 'orch sigmap compact text carries a tied marker' ($textRun.exit -eq 0 -and $textRun.out -match 'tied' -and $textRun.out -match 'TieA\.cs') "exit=$($textRun.exit) $($textRun.out) $($textRun.err)"
}

function Test-ProcessSafety {
    Write-Host 'process: stdin closed at start, timeout kills the tree of that pid, exit 2 is not ok'
    $dir = New-Case 'process'
    $env:ORCH_TEST_SIGMAP_MODE = 'stdin'
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $r = Invoke-SigmapProcess @('--query', 'stdin', '--json') $StateRoot 5
    $clock.Stop()
    Check 'a fake that reads stdin returns at once' ($r.Ok -and $clock.Elapsed.TotalSeconds -lt 3) "ok=$($r.Ok) sec=$($clock.Elapsed.TotalSeconds) err=$($r.Error)"

    $env:ORCH_TEST_SIGMAP_MODE = 'sleep-tree'
    $parentFile = Join-Path $dir 'parent.pid'
    $childFile = Join-Path $dir 'child.pid'
    $env:ORCH_TEST_SIGMAP_PID = $parentFile
    $env:ORCH_TEST_SIGMAP_CHILD_PID = $childFile
    $r = Invoke-SigmapProcess @('--query', 'slow', '--json') $StateRoot 2
    Check 'a fake that sleeps past the timeout is reported timed out' ((-not $r.Ok) -and $r.TimedOut) "ok=$($r.Ok) timeout=$($r.TimedOut) err=$($r.Error)"
    for ($i = 0; $i -lt 30 -and -not ([IO.File]::Exists($parentFile) -and [IO.File]::Exists($childFile)); $i++) { Start-Sleep -Milliseconds 100 }
    $parentId = 0; $childId = 0
    try { $null = [int]::TryParse(([IO.File]::ReadAllText($parentFile)).Trim(), [ref]$parentId) } catch { }
    try { $null = [int]::TryParse(([IO.File]::ReadAllText($childFile)).Trim(), [ref]$childId) } catch { }
    Start-Sleep -Milliseconds 500
    $parentAlive = ($parentId -gt 0 -and $null -ne (Get-Process -Id $parentId -ErrorAction SilentlyContinue))
    $childAlive = ($childId -gt 0 -and $null -ne (Get-Process -Id $childId -ErrorAction SilentlyContinue))
    Check 'the timed-out process is gone' ($parentId -gt 0 -and -not $parentAlive) "pid=$parentId alive=$parentAlive"
    Check 'no child of the timed-out process is left alive' ($childId -gt 0 -and -not $childAlive) "child=$childId alive=$childAlive"
    if ($childAlive) { Stop-Process -Id $childId -Force -ErrorAction SilentlyContinue }

    $env:ORCH_TEST_SIGMAP_MODE = 'exit2'
    $r = Invoke-SigmapProcess @('--query', 'bad', '--json') $StateRoot 5
    Check 'a non-zero exit returns Ok=false with the code in Error' ((-not $r.Ok) -and [string]$r.Error -match 'exited 2') "ok=$($r.Ok) err=$($r.Error)"
}

function Test-LiveSmoke {
    # T19a: suites never read a live checkout. This smoke is opt-in and its repo/context
    # come from the environment; the default run is a lab-only skip.
    $repo = [string]$env:ORCH_TEST_SIGMAP_LIVE_REPO
    $context = [string]$env:ORCH_TEST_SIGMAP_LIVE_CONTEXT
    if ([string]::IsNullOrWhiteSpace($repo) -or [string]::IsNullOrWhiteSpace($context)) {
        Write-Host 'live smoke: skipped (T19a lab-only; set ORCH_TEST_SIGMAP_LIVE_REPO/CONTEXT to opt in)'
        return
    }
    Write-Host 'live smoke (opt-in): read-only query leaves the named context untouched'
    $savedFake = $env:ORCH_TEST_SIGMAP
    $savedMode = $env:ORCH_TEST_SIGMAP_MODE
    Remove-Item Env:\ORCH_TEST_SIGMAP -ErrorAction SilentlyContinue
    Remove-Item Env:\ORCH_TEST_SIGMAP_MODE -ErrorAction SilentlyContinue
    $beforeExists = Test-Path -LiteralPath $context
    $beforeLength = -1; $beforeTicks = -1
    if ($beforeExists) {
        $info = Get-Item -LiteralPath $context
        $beforeLength = [long]$info.Length
        $beforeTicks = [long]$info.LastWriteTimeUtc.Ticks
    }
    try { $r = Get-SigmapQuery -Question 'where is zombie damage calculated' -Repo $repo -Top 8 -TimeoutSec 20 }
    finally {
        if ($savedFake) { $env:ORCH_TEST_SIGMAP = $savedFake }
        if ($savedMode) { $env:ORCH_TEST_SIGMAP_MODE = $savedMode }
    }
    $found = @($r.results | Where-Object { ([string]$_.file).EndsWith('HealthRules.cs') }).Count -ge 1
    Check 'opt-in query returns ok=true and a HealthRules.cs result' ($r.ok -and $found) "ok=$($r.ok) err=$($r.error) files=$(@($r.results).Count)"
    $afterExists = Test-Path -LiteralPath $context
    $afterLength = -1; $afterTicks = -1
    if ($afterExists) {
        $info = Get-Item -LiteralPath $context
        $afterLength = [long]$info.Length
        $afterTicks = [long]$info.LastWriteTimeUtc.Ticks
    }
    Check 'opt-in query leaves the context file size and last-write time unchanged' ($beforeExists -eq $afterExists -and $beforeLength -eq $afterLength -and $beforeTicks -eq $afterTicks) "before=$beforeLength/$beforeTicks after=$afterLength/$afterTicks"
    Write-Host "  live smoke: secs=$($r.secs) files=$(@($r.results).Count) HealthRules=$found context-unchanged=$($beforeLength -eq $afterLength -and $beforeTicks -eq $afterTicks)"
}

$fake = New-FakeSigmap $StateRoot
$env:ORCH_TEST_SIGMAP = $fake
$env:ORCH_TEST_SIGMAP_MODE = 'echo'
try {
    Test-TiesAndBlock
    Test-QueryFailures
    Test-BriefAssembly
    Test-ConcurrentQueries
    Test-Hints
    Test-PreflightLines
    Test-OrchSigmapCli
    Test-ProcessSafety
    Test-SigmapSignatureCases
    Test-SigmapBriefPreservation
    Test-SigmapNativeShimArguments
    Test-SigmapIdentityMismatch
    Test-LiveSmoke
}
finally {
    foreach ($name in @('ORCH_TEST_SIGMAP', 'ORCH_TEST_SIGMAP_MODE', 'ORCH_TEST_SIGMAP_MISSING', 'ORCH_TEST_SIGMAP_ASK', 'ORCH_TEST_SIGMAP_ASK_FILE', 'ORCH_TEST_SIGMAP_REPO', 'ORCH_TEST_SIGMAP_LOG', 'ORCH_TEST_SIGMAP_EXTRACTOR', 'ORCH_TEST_SIGMAP_PID', 'ORCH_TEST_SIGMAP_CHILD_PID')) {
        Remove-Item ("Env:\" + $name) -ErrorAction SilentlyContinue
    }
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
