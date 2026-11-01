<#
.SYNOPSIS
    Tests the lab-only guard with planted writes under a scratch "live" tree. No dsh, Unity or real Assets.

.DESCRIPTION
    Every protected root is a throwaway folder passed as a parameter, never A:\Zombera\Assets, and
    every planted path is under it. Every process it stops is one it started, and a decoy `node`
    outside every chain must survive. Exit 0 means all passed.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/agents/tests/Test-LiveGuard.ps1
#>
[CmdletBinding()]
param([string] $Only, [string] $ScratchParent = 'A:\ZomberaTemp')

$ErrorActionPreference = 'Stop'
$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-DeepSeek.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$fakeDsh = Join-Path $PSScriptRoot 'fake-dsh.js'
$psExe = Join-Path $PSHOME 'powershell.exe'

$root = Join-Path $ScratchParent ('live-guard-test-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$script:failures = 0
$script:passes = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Test-Alive([int] $Id) { return [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.WorkingDirectory = $root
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
    $t = Get-Date
    $exited = $p.WaitForExit($LimitSec * 1000)
    $sec = ((Get-Date) - $t).TotalSeconds
    if (-not $exited) { Stop-TestChain $p.Id }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $line = $stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    $record = if ($line) { $line | ConvertFrom-Json } else { $null }
    return [pscustomobject]@{ exited = $exited; exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); sec = $sec; stderr = $stderr; record = $record }
}

function Stop-TestChain([int] $Id) {
    foreach ($c in @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$Id")) { Stop-TestChain $c.ProcessId }
    Stop-Process -Id $Id -Force -ErrorAction SilentlyContinue
}

# One scratch tree: a work dir for evidence, a lab, and a fake live repo holding the protected folder.
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $paths = [pscustomobject]@{
        dir = $dir; work = (Join-Path $dir 'work'); lab = (Join-Path $dir 'lab')
        repo = (Join-Path $dir 'live'); protected = (Join-Path $dir 'live\Assets')
        plant = (Join-Path $dir 'live\Assets\planted.cs')
    }
    foreach ($d in $paths.work, $paths.lab, $paths.protected) { $null = New-Item -ItemType Directory -Path $d -Force }
    Set-Content (Join-Path $paths.protected 'a.cs') 'existing'
    Set-Content (Join-Path $paths.work 'brief.md') 'fake brief'
    return $paths
}

function Invoke-GuardRun($case, [string] $Mode, [string[]] $Extra = @(), [hashtable] $More = @{}) {
    $vars = @{ FAKE_DSH_MODE = $Mode; FAKE_PLANT = $case.plant; FAKE_REPO = $case.repo; FAKE_PROTECTED = $case.protected
               FAKE_DSH_QUIET_MS = '12000' }
    foreach ($k in $More.Keys) { $vars[$k] = $More[$k] }
    $hostArgs = @($bridge, '-TaskFile', (Join-Path $case.work 'brief.md'), '-WorkDir', $case.work, '-DshEntry', $fakeDsh,
                  '-ResultJson', '-TimeoutSec', '90') + $Extra
    return Invoke-Host $hostArgs -Vars $vars
}

function Invoke-LabRun($case, [string] $Mode, [hashtable] $More = @{}) {
    return Invoke-GuardRun $case $Mode @('-LabRoot', $case.lab, '-ProtectedRoot', $case.protected) $More
}

# Someone outside this run's chain writes to live after a delay, as a chat in a Unity slot does.
function Start-OutsideWriter([string] $Path, [int] $DelaySec = 5) {
    $body = "Start-Sleep -Seconds $DelaySec; Set-Content '$Path' 'outside writer'"
    return Start-Process -FilePath $psExe -ArgumentList '-NoProfile', '-Command', "`"$body`"" -PassThru -WindowStyle Hidden
}

function Get-RunGone([string] $RunDir) {
    $f = Join-Path $RunDir 'live-writes.ndjson'
    if (-not (Test-Path $f)) { return $false }
    $ready = Get-Content $f | Where-Object { $_ -match '"ready"' } | Select-Object -First 1
    if (-not $ready) { return $false }
    return -not (Test-Alive ($ready | ConvertFrom-Json).pid)
}

# --- must trip ------------------------------------------------------------------
function Test-MustTrip {
    Write-Host 'must trip: the NavMesh case, the run''s edit tool on a live path'
    $c = New-Case 'edit-tool'
    $r = Invoke-LabRun $c 'guard-edit-tool'
    Check 'exit 4' ($r.exit -eq 4) "exit=$($r.exit) $($r.stderr)"
    Check 'reports path and time' ($r.record.liveGuard.path -eq $c.plant.ToLowerInvariant() -and $r.record.liveGuard.time) "$($r.record.liveGuard.path)"
    Check 'stopped the run, in seconds' ($r.record.liveGuard.stoppedRun -and $r.sec -lt 30) "sec=$($r.sec)"
    Check 'watcher gone afterwards' (Get-RunGone $r.record.runDir)

    Write-Host 'must trip: the melee case, git -C live --work-tree=... apply, then a write'
    $c = New-Case 'git-worktree'
    $r = Invoke-LabRun $c 'guard-git-worktree'
    Check 'exit 4' ($r.exit -eq 4) "exit=$($r.exit) $($r.stderr)"
    Check 'blames git' ($r.record.liveGuard.reason -match 'git') "$($r.record.liveGuard.reason)"
    Check 'names the changed file' ($r.record.liveGuard.path -eq $c.plant.ToLowerInvariant())

    Write-Host 'must trip: a shell command writes the file by name, msys path'
    $c = New-Case 'shell-file'
    $r = Invoke-LabRun $c 'guard-shell-file'
    Check 'exit 4' ($r.exit -eq 4) "exit=$($r.exit) $($r.stderr)"
}

# --- must not trip --------------------------------------------------------------
function Test-MustNotTrip {
    Write-Host 'must not trip: someone else writes to live, this run idle'
    $c = New-Case 'other-writer'
    $w = Start-OutsideWriter $c.plant
    $r = Invoke-LabRun $c 'guard-quiet'
    Check 'exit 0, answer kept' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer') "exit=$($r.exit) $($r.stderr)"
    Check 'not tripped, not stopped' (-not $r.record.liveGuard.tripped -and -not $r.record.liveGuard.stoppedRun)
    Check 'the write is reported, unattributed' (@($r.record.liveGuard.writes | Where-Object { $_.path -eq $c.plant -and $_.class -eq 'unattributed' }).Count -gt 0) ($r.record.liveGuard | ConvertTo-Json -Depth 4)
    Check 'ran its full 12 s' ($r.record.elapsedSec -ge 11.5) "$($r.record.elapsedSec)"
    Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue

    Write-Host 'must not trip: run reads and copies from live, git reads, while someone else writes'
    $c = New-Case 'reads-live'
    $w = Start-OutsideWriter $c.plant
    $r = Invoke-LabRun $c 'guard-reads-live'
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'not tripped; shown as suspect, the honest answer' (-not $r.record.liveGuard.tripped -and @($r.record.liveGuard.writes | Where-Object { $_.class -eq 'suspect' }).Count -gt 0) ($r.record.liveGuard | ConvertTo-Json -Depth 4)
    Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue

    Write-Host 'must not trip, and says so: write hidden in a script, cannot be tied to the run'
    $c = New-Case 'hidden-write'
    $r = Invoke-LabRun $c 'guard-hidden-write'
    Check 'exit 0, the known limit' ($r.exit -eq 0 -and -not $r.record.liveGuard.tripped) "exit=$($r.exit)"
    Check 'reported as suspect with path' (@($r.record.liveGuard.writes | Where-Object { $_.path -eq $c.plant -and $_.class -eq 'suspect' }).Count -gt 0)
    Check 'alarm on stderr' ($r.stderr -match 'ALARM')

    Write-Host 'must not trip: the World Lab case, a relative path now lands in the lab'
    $c = New-Case 'relative'
    $r = Invoke-LabRun $c 'guard-relative'
    Check 'exit 0, no writes seen' ($r.exit -eq 0 -and $r.record.liveGuard.writeCount -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'file in the lab, none in live' ((Test-Path (Join-Path $c.lab 'Assets\planted.txt')) -and -not (Test-Path (Join-Path $c.protected 'planted.txt')))

    Write-Host 'must not trip: a flood of outside writes, as a Unity import makes'
    $c = New-Case 'flood'
    $flood = Join-Path $c.protected 'flood'
    $body = "Start-Sleep -Seconds 4; `$null = New-Item -ItemType Directory '$flood'; 1..3000 | ForEach-Object { [IO.File]::WriteAllText('$flood\' + `$_ + '.txt', 'x') }"
    $w = Start-Process -FilePath $psExe -ArgumentList '-NoProfile', '-Command', "`"$body`"" -PassThru -WindowStyle Hidden
    $r = Invoke-LabRun $c 'guard-quiet' @{ FAKE_DSH_QUIET_MS = '15000' }
    Check 'exit 0, not tripped' ($r.exit -eq 0 -and -not $r.record.liveGuard.tripped) "exit=$($r.exit) $($r.stderr)"
    Check 'writes reported' ($r.record.liveGuard.writeCount -gt 0) "$($r.record.liveGuard.writeCount)"
    Check 'record stays small' (@($r.record.liveGuard.writes).Count -le 50)
    Check 'alarm lines are bounded' (([regex]::Matches($r.stderr, 'ALARM')).Count -le 5)
    Write-Host "        flood: writeCount=$($r.record.liveGuard.writeCount) lostChanges=$($r.record.liveGuard.lostChanges) watcher=$($r.record.liveGuard.watcher)"
    Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue

    Write-Host 'no -LabRoot: nothing changes'
    $c = New-Case 'no-lab'
    $w = Start-OutsideWriter $c.plant 1
    $r = Invoke-GuardRun $c 'healthy'
    Check 'exit 0, no guard, no watcher file' ($r.exit -eq 0 -and $null -eq $r.record.liveGuard -and -not (Test-Path (Join-Path $r.record.runDir 'live-writes.ndjson')))
    Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue
}

function Test-BadLab {
    Write-Host 'a bad lab root is a config error'
    $c = New-Case 'bad-lab'
    $r = Invoke-GuardRun $c 'healthy' @('-LabRoot', (Join-Path $c.dir 'missing'), '-ProtectedRoot', $c.protected)
    Check 'missing lab: exit 3' ($r.exit -eq 3) "exit=$($r.exit)"
    $r = Invoke-GuardRun $c 'healthy' @('-LabRoot', $c.protected, '-ProtectedRoot', $c.protected)
    Check 'lab is the protected root: exit 3' ($r.exit -eq 3)
    $r = Invoke-GuardRun $c 'healthy' @('-LabRoot', $c.repo, '-ProtectedRoot', $c.protected)
    Check 'lab holds the protected root: exit 3' ($r.exit -eq 3)
}

function Test-Rules {
    Write-Host 'attribution rules'
    function Write-Trace([string] $m) { }
    . (Join-Path $agents 'LiveGuard.ps1')
    $repo = 'a:\zombera'
    $cases = @(
        @('git -C A:\Zombera --work-tree=A:\ZomberaTemp\x apply f.patch', $true),
        @('git -C A:/Zombera apply f.patch', $true),
        @('git -C /a/Zombera apply f.patch', $true),
        @('git -C "A:\Zombera\" checkout -- Assets', $true),
        @('cd A:\Zombera; git apply f.patch', $true),
        @('git -C A:\Zombera apply --check f.patch', $false),
        @('git -C A:\Zombera status', $false),
        @('git -C A:\Zombera diff --output=x', $false),
        @('git -C A:\Zombera log --grep apply', $false),
        @('git -C A:\Zombera stash list', $false),
        @('git -C A:\ZomberaTemp\x apply f.patch', $false),
        @('git -C A:\Zombera-grandplan apply f.patch', $false),
        @('cd A:\ZomberaTemp\x; git apply A:\Zombera\f.patch', $false),
        @('cd A:\Zombera; cd A:\ZomberaTemp\x; git apply f.patch', $false)
    )
    foreach ($c in $cases) {
        $text = ConvertTo-GuardText $c[0]
        Check "git rule: $($c[0]) -> $($c[1])" ((Test-GitChangesLive $text $repo $false) -eq $c[1])
    }
    Check 'git rule: shell tool workdir in the repo counts' (Test-GitChangesLive 'git apply f.patch' $repo $true)
    Check 'path rule: sibling folder with the same prefix is not under the root' (-not (Test-UnderRoot 'a:\zombera\assets2\x.cs' 'a:\zombera\assets'))
    Check 'path rule: .. back into the root resolves' (Test-UnderRoot (Resolve-GuardPath '..\live\Assets\x.cs' 'a:\t\lab') 'a:\t\live\assets')
    Check 'path rule: worktree Assets is not live Assets' (-not (Test-UnderRoot (Resolve-GuardPath 'A:/Zombera/.claude/worktrees/x/Assets/y.cs' '') 'a:\zombera\assets'))
}

function Test-Batch {
    Write-Host 'batch passes the declaration through, per task and overall'
    $c = New-Case 'batch'
    $null = & git -C $c.work init -q 2>&1
    $tasksFile = Join-Path $c.work 'tasks.json'
    [System.IO.File]::WriteAllText($tasksFile, (ConvertTo-Json @(@{ id = 'one'; brief = 'fake'; labRoot = $c.lab }) -Depth 3 -Compress))
    $dshDir = Join-Path $c.dir 'npm'
    $null = New-Item -ItemType Directory -Path (Join-Path $dshDir 'node_modules\@deepseek-ai\dsh\lib') -Force
    Copy-Item $fakeDsh (Join-Path $dshDir 'node_modules\@deepseek-ai\dsh\lib\bin.js')
    Set-Content (Join-Path $dshDir 'dsh.ps1') '# fake shim'
    $vars = @{ FAKE_DSH_MODE = 'guard-edit-tool'; FAKE_PLANT = $c.plant; FAKE_REPO = $c.repo; PATH = "$dshDir;$env:PATH" }
    $hostArgs = @($batch, '-TasksFile', $tasksFile, '-WorkDir', $c.work, '-OutDir', (Join-Path $c.work 'out'),
                  '-ProtectedRoot', $c.protected, '-MaxParallel', '1', '-TimeoutSec', '90')
    $r = Invoke-Host $hostArgs -Vars $vars
    Check 'batch exits 0, record has exit 4 and the guard block' ($r.exit -eq 0 -and $r.record.exitCode -eq 4 -and $r.record.liveGuard.tripped) "$($r.stderr)"
    Check 'batch trace shows the failure' ($r.stderr -match 'FAILED \(4\)')
}

# --- run ------------------------------------------------------------------------
$decoy = Start-Process -FilePath node -ArgumentList '-e', '"setInterval(() => {}, 1000)"' -PassThru -WindowStyle Hidden
$cases = 'Test-Rules', 'Test-BadLab', 'Test-MustTrip', 'Test-MustNotTrip', 'Test-Batch'
try {
    foreach ($c in $cases) {
        if ($Only -and $c -notlike "*$Only*") { continue }
        & $c
    }
    Write-Host 'nothing outside the chain was stopped'
    Check 'decoy node is still alive' (Test-Alive $decoy.Id)
}
finally {
    Stop-Process -Id $decoy.Id -Force -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
exit 0
