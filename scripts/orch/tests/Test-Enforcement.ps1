<#
.SYNOPSIS
    Offline tests for orch enforcement in the bridge, the batch and orch commit. No dsh, Unity or network.

.DESCRIPTION
    Every state root, git repo and scratch file is under <LabRoot>\test-state. The guard
    at the top throws before any write if a path leaves it. Scripts run as child PowerShell 5.1
    processes so exit codes are real. Exit 0 only when every check passes.

    Tests 1 (bridge parts), 2, 3, 4, 7, 8 and the bridge must-detect control live here.
    The Unity gate has its own file, Test-UnityGate.ps1.
#>
[CmdletBinding()]
param(
    [string] $LabRoot = '',
    [string] $StateRoot = ''
)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
}
$labRoot = $LabRoot
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('enf-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = Assert-TestPath $StateRoot
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$bridge = Join-Path $labRoot 'scripts\agents\Invoke-DeepSeek.ps1'
$batch = Join-Path $labRoot 'scripts\agents\Invoke-DeepSeekBatch.ps1'
$fakeDsh = Join-Path $labRoot 'scripts\agents\tests\fake-dsh.js'
$orchGateCode = Join-Path $labRoot 'scripts\orch\OrchGateCommands.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 180) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $StateRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $lines = @($stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') })
    $records = @($lines | ForEach-Object { $_ | ConvertFrom-Json })
    return [pscustomobject]@{
        exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr
        record = ($records | Select-Object -Last 1); records = $records
    }
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs) {
    $all = @($orch) + $OrchArgs + @('-StateRoot', $Root)
    return Invoke-Host $all
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    [IO.File]::WriteAllText((Join-Path $dir 'brief.md'), 'fake brief', (New-Object Text.UTF8Encoding($false)))
    return $dir
}

function New-Store([string] $Name) {
    $dir = New-Case $Name
    $r = Invoke-OrchCli $dir @('log', 'seed', '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not seed store $dir : $($r.err)" }
    return $dir
}

function Read-Events([string] $Root) {
    $path = Join-Path $Root 'events.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $out = @()
    foreach ($line in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        if ($line.Length -gt 0) { $out += (ConvertFrom-Json -InputObject $line) }
    }
    return $out
}

function Set-Hold([string] $Root, [string] $Name) {
    $r = Invoke-OrchCli $Root @('hold', 'set', $Name, '-Reason', 'test hold', '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not set hold $Name : $($r.err)" }
}

function Clear-Hold([string] $Root, [string] $Name) {
    $r = Invoke-OrchCli $Root @('hold', 'clear', $Name, '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not clear hold $Name : $($r.err)" }
}

function Book-And-Go([string] $Root, [string] $Id, [string] $Kind, [string] $Owner) {
    $booking = Join-Path $Root 'booking.json'
    [IO.File]::WriteAllText($booking, '{"runner":"run.ps1","gates":["exit-code-0"],"kind":"editor"}', (New-Object Text.UTF8Encoding($false)))
    $r = Invoke-OrchCli $Root @('queue', 'book', $Id, '-Owner', $Owner, '-Kind', $Kind, '-Booking', $booking, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "book $Id failed: $($r.err)" }
    $r = Invoke-OrchCli $Root @('queue', 'go', $Id, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "go $Id failed: $($r.err)" }
}

function Invoke-Bridge([string] $Dir, [string] $Mode, [string[]] $BridgeArgs, [hashtable] $Vars = @{}) {
    $v = @{ FAKE_DSH_MODE = $Mode; FAKE_DSH_COUNTER = (Join-Path $Dir 'launches.txt'); FAKE_DSH_CHILD_PID = (Join-Path $Dir 'child.pid') }
    foreach ($k in $Vars.Keys) { $v[$k] = $Vars[$k] }
    $all = @($bridge, '-TaskFile', (Join-Path $Dir 'brief.md'), '-WorkDir', $Dir, '-DshEntry', $fakeDsh, '-ResultJson', '-Live') + $BridgeArgs
    return Invoke-Host $all $v
}

function New-FakeShim([string] $Dir) {
    $shim = Join-Path $Dir 'npm'
    $null = New-Item -ItemType Directory -Path (Join-Path $shim 'node_modules\@deepseek-ai\dsh\lib') -Force
    Copy-Item $fakeDsh (Join-Path $shim 'node_modules\@deepseek-ai\dsh\lib\bin.js')
    Set-Content (Join-Path $shim 'dsh.ps1') '# fake shim'
    return $shim
}

function Invoke-Batch([string] $Dir, [string] $TasksJson, [string[]] $BatchArgs, [hashtable] $Vars = @{}) {
    [IO.File]::WriteAllText((Join-Path $Dir 'tasks.json'), $TasksJson, (New-Object Text.UTF8Encoding($false)))
    $shim = New-FakeShim $Dir
    $v = @{ FAKE_DSH_MODE = 'healthy'; FAKE_DSH_COUNTER = (Join-Path $Dir 'launches.txt'); PATH = "$shim;$env:PATH" }
    foreach ($k in $Vars.Keys) { $v[$k] = $Vars[$k] }
    $all = @($batch, '-TasksFile', (Join-Path $Dir 'tasks.json'), '-WorkDir', $Dir, '-OutDir', (Join-Path $Dir 'out'), '-MaxParallel', '1') + $BatchArgs
    return Invoke-Host $all $v
}

function New-GitRepo([string] $Dir) {
    $repo = Join-Path $Dir 'repo'
    $null = New-Item -ItemType Directory -Path $repo -Force
    Set-Content (Join-Path $repo 'a.txt') 'base-a'
    Set-Content (Join-Path $repo 'b.txt') 'base-b'
    $null = & git -C $repo init -q 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t add -A 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t commit -qm base 2>&1
    return $repo
}

function Get-HeadCount([string] $Repo) {
    return [int](& git -C $Repo rev-list --count HEAD)
}

# --- 1. no store: silent for the default root, one notice for an explicit root -------
function Test-NoStore {
    Write-Host '1: a default root with no store is silent; an explicit empty root prints the notice'

    # Must-pass: the built-in default (pointed at a test folder) must add no stderr line at all.
    $d = New-Case 'nostore-default'
    $defaultRoot = Join-Path $d 'root'
    $null = New-Item -ItemType Directory -Path $defaultRoot -Force
    $r = Invoke-Bridge $d 'healthy' @() @{ ORCH_ROOT = ''; ORCH_TEST_DEFAULT_ROOT = $defaultRoot }
    Check 'default root: bridge runs as before' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer') "exit=$($r.exit) $($r.err)"
    Check 'default root: stderr has no orch: line' ($r.err -notmatch '(?im)^\s*orch:') $r.err

    # Must-trip: a named root with no store is a configuration mistake and still reports it.
    $d = New-Case 'nostore-bridge'
    $explicitRoot = Join-Path $d 'root'
    $null = New-Item -ItemType Directory -Path $explicitRoot -Force
    $r = Invoke-Bridge $d 'healthy' @('-StateRoot', $explicitRoot)
    Check 'explicit empty root: bridge runs as before' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer') "exit=$($r.exit) $($r.err)"
    Check 'explicit empty root: the notice is printed' ($r.err -match 'orch: no store at') $r.err

    $d = New-Case 'nostore-unity-flag'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-StateRoot', $d)
    Check 'no store: -AllowUnity needs neither slot nor holder' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"

    $d = New-Case 'nostore-batch'
    $tasks = '[{"id":"one","brief":"x","live":true}]'
    $r = Invoke-Batch $d $tasks @('-StateRoot', (Join-Path $d 'nostore-root'))
    Check 'batch runs as before and prints the notice' ($r.exit -eq 0 -and @($r.records)[0].ok -eq $true -and $r.err -match 'orch: no store at') "exit=$($r.exit) $($r.err) $($r.records | ConvertTo-Json -Depth 3)"
}

# --- 2. bridge-launch hold ----------------------------------------------------------
function Test-BridgeLaunchHold {
    Write-Host '2: hold bridge-launch refuses before dsh or a run dir'
    $d = New-Store 'launch-hold'
    Set-Hold $d 'bridge-launch'
    $r = Invoke-Bridge $d 'healthy' @('-StateRoot', $d)
    Check 'held: exit 6, names bridge-launch' ($r.exit -eq 6 -and $r.err -match 'held: bridge-launch') "exit=$($r.exit) $($r.err)"
    Check 'no run dir was written' (-not (Test-Path (Join-Path $d 'artifacts\agent-bridge')))
    Clear-Hold $d 'bridge-launch'
    $r = Invoke-Bridge $d 'healthy' @('-StateRoot', $d)
    Check 'cleared: the fake dsh starts' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer') "exit=$($r.exit) $($r.err)"
}

# --- 3. bridge -AllowUnity ----------------------------------------------------------
function Test-BridgeUnity {
    Write-Host '3: -AllowUnity needs the current editor holder and no editor hold'
    $d = New-Store 'unity-noslot'
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-StateRoot', $d)
    Check 'no slot: exit 6' ($r.exit -eq 6 -and $r.err -match 'held: editor') "exit=$($r.exit) $($r.err)"
    Check 'no run dir' (-not (Test-Path (Join-Path $d 'artifacts\agent-bridge')))

    $d = New-Store 'unity-wrongslot'
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-Slot', 'nope', '-StateRoot', $d)
    Check 'wrong slot: exit 6' ($r.exit -eq 6 -and $r.err -match 'not the current editor holder') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-blenderslot'
    Book-And-Go $d 'b1' 'blender' 'bob'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-Slot', 'b1', '-StateRoot', $d)
    Check 'slot of kind blender: exit 6' ($r.exit -eq 6 -and $r.err -match 'not editor') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-hold-editor'
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-Hold $d 'editor'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-Slot', 'e1', '-StateRoot', $d)
    Check 'hold editor wins over the right slot: exit 6' ($r.exit -eq 6 -and $r.err -match 'held: editor') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'unity-holder'
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-Slot', 'e1', '-StateRoot', $d)
    Check 'the editor holder starts the run' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer') "exit=$($r.exit) $($r.err)"
}

# --- 4. bridge -AllowBlender, batch slot precedence --------------------------------
function Test-BlenderAndBatchSlots {
    Write-Host '4: -AllowBlender hold, and a task slot beats the batch -Slot'
    $d = New-Store 'blender-hold'
    Set-Hold $d 'blender'
    $r = Invoke-Bridge $d 'healthy' @('-AllowBlender', '-StateRoot', $d)
    Check 'hold blender: exit 6' ($r.exit -eq 6 -and $r.err -match 'held: blender') "exit=$($r.exit) $($r.err)"
    Clear-Hold $d 'blender'
    $r = Invoke-Bridge $d 'healthy' @('-AllowBlender', '-StateRoot', $d)
    Check 'no hold: -AllowBlender starts without a slot' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"

    $d = New-Store 'batch-slots'
    Book-And-Go $d 'e1' 'editor' 'alice'
    $tasks = '[{"id":"own","brief":"x","live":true,"allowUnity":true,"slot":"e1"},{"id":"fallback","brief":"x","live":true,"allowUnity":true}]'
    $r = Invoke-Batch $d $tasks @('-AllowUnity', '-Slot', 'wrong', '-StateRoot', $d)
    $byId = @{}; foreach ($rec in $r.records) { $byId[[string]$rec.id] = $rec }
    Check 'the task slot wins: own runs' ($byId['own'].ok -eq $true -and $byId['own'].exitCode -eq 0) "$($r.records | ConvertTo-Json -Depth 3) $($r.err)"
    Check 'the batch fallback is still checked: fallback gets 6' ($byId['fallback'].ok -eq $false -and $byId['fallback'].exitCode -eq 6) "$($r.records | ConvertTo-Json -Depth 3) $($r.err)"
}

# --- 7. orch commit -----------------------------------------------------------------
function Test-Commit {
    Write-Host '7: orch commit refuses holds, holdings and a staged set it was not told about'
    $d = New-Case 'commit-hold'
    $repo = New-GitRepo $d
    $store = New-Store 'commit-hold-store'
    Set-Hold $store 'commits'
    Set-Content (Join-Path $repo 'a.txt') 'changed'
    $null = & git -C $repo add a.txt 2>&1
    $msg = Join-Path $d 'msg.txt'; Set-Content $msg 'change a'
    $before = Get-HeadCount $repo
    $r = Invoke-OrchCli $store @('commit', '-Paths', 'a.txt', '-MessageFile', $msg, '-Repo', $repo, '-Actor', 'tester')
    Check 'hold commits: exit 2' ($r.exit -eq 2 -and $r.err -match 'hold commits') "exit=$($r.exit) $($r.err)"
    Check 'hold commits: no commit made' ((Get-HeadCount $repo) -eq $before)

    $d = New-Case 'commit-holding'
    $repo = New-GitRepo $d
    $store = New-Store 'commit-holding-store'
    Book-And-Go $store 'h1' 'editor' 'alice'
    Set-Content (Join-Path $repo 'a.txt') 'changed'
    $null = & git -C $repo add a.txt 2>&1
    $msg = Join-Path $d 'msg.txt'; Set-Content $msg 'change a'
    $before = Get-HeadCount $repo
    $r = Invoke-OrchCli $store @('commit', '-Paths', 'a.txt', '-MessageFile', $msg, '-Repo', $repo, '-Actor', 'tester')
    Check 'a holding booking: exit 2' ($r.exit -eq 2 -and $r.err -match 'is holding') "exit=$($r.exit) $($r.err)"
    Check 'a holding booking: no commit made' ((Get-HeadCount $repo) -eq $before)

    $d = New-Case 'commit-extra'
    $repo = New-GitRepo $d
    $store = New-Store 'commit-extra-store'
    Set-Content (Join-Path $repo 'a.txt') 'changed-a'
    Set-Content (Join-Path $repo 'b.txt') 'changed-b'
    $null = & git -C $repo add a.txt b.txt 2>&1
    $msg = Join-Path $d 'msg.txt'; Set-Content $msg 'change a'
    $before = Get-HeadCount $repo
    $r = Invoke-OrchCli $store @('commit', '-Paths', 'a.txt', '-MessageFile', $msg, '-Repo', $repo, '-Actor', 'tester')
    Check 'staged set larger than -Paths: exit 2' ($r.exit -eq 2 -and $r.err -match 'does not equal') "exit=$($r.exit) $($r.err)"
    Check 'staged set larger than -Paths: no commit made' ((Get-HeadCount $repo) -eq $before)

    $d = New-Case 'commit-ok'
    $repo = New-GitRepo $d
    $store = New-Store 'commit-ok-store'
    Set-Content (Join-Path $repo 'a.txt') 'changed'
    $null = & git -C $repo add a.txt 2>&1
    $msg = Join-Path $d 'msg.txt'; Set-Content $msg 'change a'
    $r = Invoke-OrchCli $store @('commit', '-Paths', 'a.txt', '-MessageFile', $msg, '-Repo', $repo, '-Actor', 'tester')
    Check 'exact match: exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $sha = [string](& git -C $repo rev-parse HEAD); $sha = $sha.Trim()
    $body = [string](& git -C $repo log -1 --format=%B)
    $trailer = 'Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>'
    $count = ([regex]::Matches($body, [regex]::Escape($trailer))).Count
    Check 'the trailer is present exactly once' ($count -eq 1) "count=$count body=$body"
    $events = @(Read-Events $store | Where-Object { [string]$_.cmd -eq 'commit' })
    $evt = $events | Select-Object -Last 1
    Check 'a commit event carries the new sha and paths' ($events.Count -eq 1 -and [string]$evt.sha -eq $sha -and @($evt.paths) -contains 'a.txt') "events=$($events | ConvertTo-Json -Depth 4)"
    Check 'the test repo has no remote' (@(& git -C $repo remote).Count -eq 0)
    $src = [IO.File]::ReadAllText($orchGateCode)
    Check 'the commit source contains no git add/rm/reset/restore or a remote update' (($src -notmatch '(?i)git\s+(add|rm|reset|restore)') -and ($src -notmatch '(?i)\bpush\b'))
}

# --- 8. store health ----------------------------------------------------------------
function New-GateHelper([string] $Dir) {
    $helper = Join-Path $Dir 'gate.ps1'
    $body = @'
param([string] $Root, [string] $LabRoot)
. (Join-Path $LabRoot 'scripts\orch\OrchStore.ps1')
$g = Get-OrchGate -StateRoot $Root
[ordered]@{ present = $g.present; health = $g.health; holds = $g.holds; holder = $g.holder } | ConvertTo-Json -Compress -Depth 5
'@
    [IO.File]::WriteAllText($helper, $body, (New-Object Text.UTF8Encoding($false)))
    return $helper
}

function Test-StoreHealth {
    Write-Host '8: a writer finishing the tail inside the retry window is ok; a corrupt store fails closed'
    $d = New-Store 'tail-writer'
    $helper = New-GateHelper $d
    $line = ConvertTo-Json -InputObject ([ordered]@{
        seq = 2; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
        actor = 'writer'; cmd = 'log'; text = 'finished'
    }) -Compress
    $writer = Join-Path $d 'writer.ps1'
    $lineFile = Join-Path $d 'line.txt'
    [IO.File]::WriteAllText($lineFile, $line, (New-Object Text.UTF8Encoding($false)))
    $body = @'
param([string] $Path, [string] $LineFile, [int] $DelayMs)
$Line = [IO.File]::ReadAllText($LineFile, [Text.Encoding]::UTF8)
$half = [int]($Line.Length / 2)
$enc = New-Object System.Text.UTF8Encoding($false)
$fs = New-Object IO.FileStream($Path, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::ReadWrite)
try {
    $a = $enc.GetBytes($Line.Substring(0, $half)); $fs.Write($a, 0, $a.Length); $fs.Flush($true)
    Start-Sleep -Milliseconds $DelayMs
    $b = $enc.GetBytes($Line.Substring($half) + "`n"); $fs.Write($b, 0, $b.Length); $fs.Flush($true)
} finally { $fs.Dispose() }
'@
    [IO.File]::WriteAllText($writer, $body, (New-Object Text.UTF8Encoding($false)))
    $p = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $writer, '-Path', (Join-Path $d 'events.jsonl'), '-LineFile', $lineFile, '-DelayMs', '300') -PassThru -WindowStyle Hidden
    Start-Sleep -Milliseconds 40
    $r = Invoke-Host @($helper, '-Root', $d, '-LabRoot', $labRoot)
    if (-not $p.WaitForExit(5000)) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $g = $null
    try { $g = $r.out.Trim() | ConvertFrom-Json } catch { }
    Check 'a mid-append tail is retried to health ok' ($null -ne $g -and $g.health -eq 'ok') "gate=$($r.out) $($r.err)"
    Check 'both events are replayed' (@(Read-Events $d).Count -eq 2) "events=$(@(Read-Events $d).Count)"

    $d = New-Store 'corrupt-bridge'
    $null = Invoke-OrchCli $d @('log', 'two', '-Actor', 'tester')
    $ep = Join-Path $d 'events.jsonl'
    $lines = [IO.File]::ReadAllLines($ep, [Text.Encoding]::UTF8)
    $lines[0] = '{"broken":'
    [IO.File]::WriteAllText($ep, (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
    $r = Invoke-Bridge $d 'healthy' @('-StateRoot', $d)
    Check 'a corrupt store refuses the bridge with 6' ($r.exit -eq 6 -and $r.err -match 'held: store \(store=corrupt\)') "exit=$($r.exit) $($r.err)"
    Check 'a corrupt store leaves no run dir' (-not (Test-Path (Join-Path $d 'artifacts\agent-bridge')))

    $d = New-Store 'tail-stuck'
    $ep = Join-Path $d 'events.jsonl'
    $fs = New-Object IO.FileStream($ep, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $b = (New-Object Text.UTF8Encoding($false)).GetBytes('{"seq":2,'); $fs.Write($b, 0, $b.Length); $fs.Flush($true) } finally { $fs.Dispose() }
    $r = Invoke-Bridge $d 'healthy' @('-StateRoot', $d)
    Check 'a tail-corrupt store refuses after the retries' ($r.exit -eq 6 -and $r.err -match 'held: store \(store=tail-corrupt\)') "exit=$($r.exit) $($r.err)"
}

# --- 9. must-detect control ---------------------------------------------------------
function Test-MustDetectBridge {
    Write-Host '9: the allow-all test switch makes the bridge hold and slot checks fail'
    $d = New-Store 'control-hold'
    Book-And-Go $d 'e1' 'editor' 'alice'
    Set-Hold $d 'editor'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-Slot', 'e1', '-StateRoot', $d) @{ ORCH_TEST_GATE_ALLOW = '1' }
    Check 'control: hold editor would not refuse under allow-all' ($r.exit -ne 6 -and $r.record.final -eq 'fake answer') "exit=$($r.exit) $($r.err)"

    $d = New-Store 'control-slot'
    Book-And-Go $d 'e1' 'editor' 'alice'
    $r = Invoke-Bridge $d 'healthy' @('-AllowUnity', '-Slot', 'wrong', '-StateRoot', $d) @{ ORCH_TEST_GATE_ALLOW = '1' }
    Check 'control: wrong slot would not refuse under allow-all' ($r.exit -ne 6) "exit=$($r.exit) $($r.err)"
}

try {
    Test-NoStore
    Test-BridgeLaunchHold
    Test-BridgeUnity
    Test-BlenderAndBatchSlots
    Test-Commit
    Test-StoreHealth
    Test-MustDetectBridge
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
