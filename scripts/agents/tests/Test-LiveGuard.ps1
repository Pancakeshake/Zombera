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

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\..\orch\OrchProcessTree.ps1')
$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-DeepSeek.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$fakeDsh = Join-Path $PSScriptRoot 'fake-dsh.js'
$psExe = Join-Path $PSHOME 'powershell.exe'

$root = Join-Path $ScratchParent ('live-guard-test-' + $PID)
# Child bridges must resolve the default orch root to a fresh, empty folder under the lab's
# test-state, never the live store.
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$labTestState = Join-Path $labRoot 'test-state'
$script:testDefaultRoot = Join-Path $labTestState ('live-guard-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $script:testDefaultRoot -Force
$script:previousDefaultRoot = $env:ORCH_TEST_DEFAULT_ROOT
$env:ORCH_TEST_DEFAULT_ROOT = $script:testDefaultRoot
# A default SigMap now runs per brief; point the hook at a missing fixture so no test reaches the real one.
$script:previousTestSigmap = $env:ORCH_TEST_SIGMAP
$env:ORCH_TEST_SIGMAP = Join-Path $labTestState ('live-guard-no-sigmap-' + $PID + '.ps1')
# Fake runs must not append to the lab's shared prompt-budget ledger.
$script:previousPromptLedger = $env:ORCH_BRIDGE_PROMPT_LEDGER
$env:ORCH_BRIDGE_PROMPT_LEDGER = Join-Path $labTestState ('live-guard-prompt-budget-' + $PID + '.ndjson')
# An older bridge without -Live gets nothing extra.
$live = @(if ((Get-Command $bridge).Parameters.ContainsKey('Live')) { '-Live' })
$null = New-Item -ItemType Directory -Path $root -Force
$script:failures = 0
$script:passes = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Test-Alive([int] $Id) { return [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120, [string] $Cwd = $root) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.WorkingDirectory = $Cwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.EnvironmentVariables['ORCH_TEST_DEFAULT_ROOT'] = $script:testDefaultRoot
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $t = Get-Date
    $exited = $p.WaitForExit($LimitSec * 1000)
    $sec = ((Get-Date) - $t).TotalSeconds
    if (-not $exited) { Stop-TestChain $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $line = $stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    $record = if ($line) { $line | ConvertFrom-Json } else { $null }
    return [pscustomobject]@{ exited = $exited; exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); sec = $sec; stderr = $stderr; record = $record }
}

function Stop-TestChain([int] $Id, [datetime] $StartedAfter = [datetime]::MinValue) {
    return @(Stop-OrchProcessTree -RootId $Id -StartedAfter $StartedAfter)
}

# One scratch tree: a work dir for evidence, a lab, and a fake live repo holding the protected folder.
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $paths = [pscustomobject]@{
        dir = $dir; work = (Join-Path $dir 'work'); lab = (Join-Path $dir 'lab')
        repo = (Join-Path $dir 'live'); protected = (Join-Path $dir 'live\Assets')
        plant = (Join-Path $dir 'live\Assets\planted.cs')
        roots = ('Assets', 'scripts', 'artifacts' | ForEach-Object { Join-Path $dir "live\$_" }) -join ';'
    }
    foreach ($d in @($paths.work, $paths.lab) + ($paths.roots -split ';')) { $null = New-Item -ItemType Directory -Path $d -Force }
    Set-Content (Join-Path $paths.protected 'a.cs') 'existing'
    Set-Content (Join-Path $paths.work 'brief.md') 'fake brief'
    return $paths
}

function Get-FakeVars($case, [string] $Mode, [hashtable] $More = @{}) {
    $vars = @{ FAKE_DSH_MODE = $Mode; FAKE_PLANT = $case.plant; FAKE_REPO = $case.repo; FAKE_PROTECTED = $case.protected
               FAKE_DSH_QUIET_MS = '12000' }
    foreach ($k in $More.Keys) { $vars[$k] = $More[$k] }
    return $vars
}

function Invoke-FakeBridge($case, [string] $Mode, [string[]] $Extra, [hashtable] $More = @{}, [string] $Cwd = $root) {
    $hostArgs = @($bridge, '-TaskFile', (Join-Path $case.work 'brief.md'), '-DshEntry', $fakeDsh,
                  '-ResultJson', '-TimeoutSec', '90') + $Extra
    return Invoke-Host $hostArgs -Vars (Get-FakeVars $case $Mode $More) -Cwd $Cwd
}

function Invoke-GuardRun($case, [string] $Mode, [string[]] $Extra = @(), [hashtable] $More = @{}) {
    return Invoke-FakeBridge $case $Mode (@('-WorkDir', $case.work) + $Extra) $More
}

# No -WorkDir: a lab run's evidence belongs in the lab.
function Invoke-LabRun($case, [string] $Mode, [hashtable] $More = @{}, [string[]] $Extra = @(), [string] $Cwd = $root,
                       [string] $Roots = $case.protected, [string] $Lab = $case.lab) {
    return Invoke-FakeBridge $case $Mode (@('-LabRoot', $Lab, '-ProtectedRoot', $Roots) + $Extra) $More $Cwd
}

# A junction, which needs no admin. Removed with rmdir, which never recurses into the target.
function New-Junction([string] $Link, [string] $Target) {
    $null = New-Item -ItemType Directory (Split-Path $Link) -Force
    $null = & cmd /c mklink /J "$Link" "$Target" 2>&1
    return $Link
}
function Remove-Junction([string] $Link) { if (Test-Path $Link) { $null = & cmd /c rmdir "$Link" 2>&1 } }

function Test-InFolder([string] $Path, [string] $Folder) {
    return $Path -and $Path.StartsWith($Folder.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase)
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

    Write-Host '-Live, no lab: no guard'
    $c = New-Case 'no-lab'
    $w = Start-OutsideWriter $c.plant 1
    $r = Invoke-GuardRun $c 'healthy' $live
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

function Test-WorkDir {
    Write-Host 'must refuse: a -WorkDir outside the lab, before anything runs'
    $c = New-Case 'workdir-out'
    $sibling = "$($c.lab)2"
    $null = New-Item -ItemType Directory -Path $sibling -Force
    $outside = @(
        @('the live repo', $c.repo), @('the protected root', $c.protected),
        @('a sibling sharing the lab prefix', $sibling), @('a .. out of the lab', (Join-Path $c.lab '..\work'))
    )
    foreach ($o in $outside) {
        $r = Invoke-LabRun $c 'guard-edit-tool' -Extra @('-WorkDir', $o[1])
        Check "$($o[0]): exit 3, says why" ($r.exit -eq 3 -and $r.stderr -match 'outside the lab') "exit=$($r.exit) $($r.stderr)"
        Check "$($o[0]): nothing ran" (-not (Test-Path $c.plant) -and -not (Test-Path (Join-Path $o[1] 'artifacts\agent-bridge')))
    }

    Write-Host 'must not refuse: started in live with no -WorkDir, the case that wrote live'
    $c = New-Case 'workdir-default'
    $r = Invoke-LabRun $c 'guard-relative' -Cwd $c.repo
    Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'evidence in the lab' (Test-InFolder $r.record.runDir $c.lab) "$($r.record.runDir)"
    Check 'relative write in the lab' (Test-Path (Join-Path $c.lab 'Assets\planted.txt'))
    Check 'nothing in the folder it started in' (-not (Test-Path (Join-Path $c.repo 'artifacts\agent-bridge')) -and -not (Test-Path (Join-Path $c.protected 'planted.txt')))

    Write-Host 'must not refuse: a -WorkDir that is the lab or under it, however it is spelled'
    $c = New-Case 'workdir-in'
    $sub = Join-Path $c.lab 'evidence'
    $null = New-Item -ItemType Directory -Path $sub -Force
    $inside = @(
        @('the lab', $c.lab, $c.lab), @('a folder in the lab', $sub, $sub),
        @('upper case, forward slashes, trailing slash', ($c.lab.ToUpperInvariant().Replace('\', '/') + '/'), $c.lab)
    )
    foreach ($i in $inside) {
        $r = Invoke-LabRun $c 'guard-relative' -Extra @('-WorkDir', $i[1])
        Check "$($i[0]): exit 0, evidence there" ($r.exit -eq 0 -and (Test-InFolder $r.record.runDir $i[2])) "exit=$($r.exit) $($r.stderr) $($r.record.runDir)"
    }
    Check 'dsh still ran in the lab root, so a relative path is not nested' (-not (Test-Path (Join-Path $sub 'Assets')))

    Write-Host 'must trip: a -WorkDir under the lab does not soften the guard'
    $c = New-Case 'workdir-trip'
    $sub = Join-Path $c.lab 'evidence'
    $null = New-Item -ItemType Directory -Path $sub -Force
    $r = Invoke-LabRun $c 'guard-edit-tool' -Extra @('-WorkDir', $sub)
    Check 'exit 4' ($r.exit -eq 4) "exit=$($r.exit) $($r.stderr)"
}

# --- hole 2: several protected roots, links out of the lab --------------------
function Test-ProtectedRoots {
    Write-Host 'several roots: the run''s edit tool on live\scripts trips'
    $c = New-Case 'roots-scripts'
    $plant = Join-Path $c.repo 'scripts\planted.ps1'
    $r = Invoke-LabRun $c 'guard-edit-tool' @{ FAKE_PLANT = $plant } -Roots $c.roots
    Check 'exit 4, names the scripts path' ($r.exit -eq 4 -and $r.record.liveGuard.path -eq $plant.ToLowerInvariant()) "exit=$($r.exit) $($r.stderr)"

    Write-Host 'several roots: an outside write to live\artifacts is reported, never acted on'
    $c = New-Case 'roots-artifacts'
    $other = Join-Path $c.repo 'artifacts\other-chat.txt'
    $w = Start-OutsideWriter $other
    $r = Invoke-LabRun $c 'guard-quiet' -Roots $c.roots
    Check 'exit 0, reported unattributed' ($r.exit -eq 0 -and @($r.record.liveGuard.writes | Where-Object { $_.path -eq $other -and $_.class -eq 'unattributed' }).Count -gt 0) "exit=$($r.exit) $($r.stderr)"
    Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue

    Write-Host 'the default list is Assets, ProjectSettings, Packages, scripts, tools and artifacts'
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($bridge, [ref]$null, [ref]$null)
    $param = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq 'ProtectedRoot' }
    $text = "$($param.DefaultValue.Extent.Text)"
    Check 'all six named in the default' (@('Assets', 'ProjectSettings', 'Packages', 'scripts', 'tools', 'artifacts' | Where-Object { $text -notmatch "'$_'" }).Count -eq 0) $text
}

function Test-BatchOwnFiles {
    Write-Host 'a batch whose output sits in a protected root: its own markers are not live writes'
    $c = New-Case 'batch-own'
    $r = Invoke-FakeBatch $c 'guard-quiet' @(@{ id = 'one'; brief = 'fake'; labRoot = $c.lab }) @('-OutDir', (Join-Path $c.repo 'artifacts\batch-out'), '-ProtectedRoot', $c.roots)
    $own = @($r.record.liveGuard.writes | Where-Object { $_.path -like '*batch-out*' })
    Check 'exit 0, not tripped, no marker reported' ($r.record.exitCode -eq 0 -and -not $r.record.liveGuard.tripped -and $own.Count -eq 0) "$($r.record | ConvertTo-Json -Depth 4) $($r.stderr)"
}

function Test-LabLinks {
    Write-Host 'must refuse: a junction in the lab that leads into live'
    $c = New-Case 'link-out'
    $link = New-Junction (Join-Path $c.lab 'to-live') $c.protected
    try {
        $r = Invoke-LabRun $c 'guard-relative'
        Check 'exit 3, names the link' ($r.exit -eq 3 -and $r.stderr -match 'leads out of it') "exit=$($r.exit) $($r.stderr)"
        Check 'nothing ran' (-not (Test-Path (Join-Path $c.lab 'artifacts')) -and -not (Test-Path (Join-Path $c.protected 'planted.txt')))
    }
    finally { Remove-Junction $link }

    Write-Host 'must refuse: a junction to somewhere else outside the lab'
    $c = New-Case 'link-elsewhere'
    $null = New-Item -ItemType Directory (Join-Path $c.dir 'elsewhere') -Force
    $link = New-Junction (Join-Path $c.lab 'deep\to-elsewhere') (Join-Path $c.dir 'elsewhere')
    try { $r = Invoke-LabRun $c 'guard-relative'; Check 'exit 3' ($r.exit -eq 3) "exit=$($r.exit)" }
    finally { Remove-Junction $link }

    Write-Host 'must refuse: the lab root itself is a junction into live'
    $c = New-Case 'lab-is-link'
    $null = New-Item -ItemType Directory (Join-Path $c.protected 'sub') -Force
    $link = New-Junction (Join-Path $c.dir 'lab-link') (Join-Path $c.protected 'sub')
    try { $r = Invoke-LabRun $c 'guard-relative' -Lab $link; Check 'exit 3, inside the protected root' ($r.exit -eq 3 -and $r.stderr -match 'inside the protected root') "exit=$($r.exit) $($r.stderr)" }
    finally { Remove-Junction $link }

    Write-Host 'must not refuse: a junction that stays in the lab'
    $c = New-Case 'link-in'
    $null = New-Item -ItemType Directory (Join-Path $c.lab 'real') -Force
    $link = New-Junction (Join-Path $c.lab 'alias') (Join-Path $c.lab 'real')
    try { $r = Invoke-LabRun $c 'guard-relative'; Check 'exit 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)" }
    finally { Remove-Junction $link }
}

# --- hole 3, lab side: the exact diff ---------------------------------------------
function Test-LabBaseline {
    Write-Host '-LabBaseline: the exact lab diff, the bridge''s own evidence left out'
    $c = New-Case 'baseline'
    Set-Content (Join-Path $c.lab 'keep.txt') 'same'
    $r = Invoke-LabRun $c 'guard-relative' -Extra @('-LabBaseline')
    $lc = $r.record.labChanges
    Check 'exit 0, one change: the added file' ($r.exit -eq 0 -and $lc.count -eq 1 -and @($lc.changes)[0] -eq 'added Assets/planted.txt') "exit=$($r.exit) $($lc | ConvertTo-Json -Depth 3) $($r.stderr)"
    Check 'the diff holds its content' ((Test-Path "$($lc.diff)") -and (Get-Content "$($lc.diff)" -Raw) -match 'planted')
    Check 'the lab gets no .git of its own' (-not (Test-Path (Join-Path $c.lab '.git')))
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

# A batch started in the fake live repo, as a chat in A:\Zombera starts one.
function Invoke-FakeBatch($case, [string] $Mode, [object[]] $Tasks, [string[]] $Extra) {
    $tasksFile = Join-Path $case.work 'tasks.json'
    [System.IO.File]::WriteAllText($tasksFile, (ConvertTo-Json @($Tasks) -Depth 3 -Compress))
    $dshDir = Join-Path $case.dir 'npm'
    $null = New-Item -ItemType Directory -Path (Join-Path $dshDir 'node_modules\@deepseek-ai\dsh\lib') -Force
    Copy-Item $fakeDsh (Join-Path $dshDir 'node_modules\@deepseek-ai\dsh\lib\bin.js')
    Set-Content (Join-Path $dshDir 'dsh.ps1') '# fake shim'
    $null = & git -C $case.repo init -q 2>&1
    $roots = if ($Extra -contains '-ProtectedRoot') { @() } else { @('-ProtectedRoot', $case.protected) }
    $hostArgs = @($batch, '-TasksFile', $tasksFile, '-MaxParallel', '1', '-TimeoutSec', '90') + $roots + $Extra
    return Invoke-Host $hostArgs -Vars (Get-FakeVars $case $Mode @{ PATH = "$dshDir;$env:PATH" }) -Cwd $case.repo
}

function Test-Batch {
    Write-Host 'batch passes the declaration through, per task and overall'
    $c = New-Case 'batch'
    $r = Invoke-FakeBatch $c 'guard-edit-tool' @(@{ id = 'one'; brief = 'fake'; labRoot = $c.lab }) @('-OutDir', (Join-Path $c.work 'out'))
    Check 'batch exits 0, record has exit 4 and the guard block' ($r.exit -eq 0 -and $r.record.exitCode -eq 4 -and $r.record.liveGuard.tripped) "$($r.stderr)"
    Check 'batch trace shows the failure' ($r.stderr -match 'FAILED \(4\)')
    Check 'task lab: evidence there, none where it started' ((Test-InFolder $r.record.runDir $c.lab) -and -not (Test-Path (Join-Path $c.repo 'artifacts\agent-bridge'))) "$($r.record.runDir)"

    Write-Host 'batch -LabRoot with no -WorkDir, in a lab that is not a git repo'
    $c = New-Case 'batch-lab'
    $r = Invoke-FakeBatch $c 'guard-relative' @(@{ id = 'one'; brief = 'fake' }) @('-LabRoot', $c.lab)
    Check 'exit 0, evidence and batch output in the lab' ($r.exit -eq 0 -and $r.record.exitCode -eq 0 -and (Test-InFolder $r.record.runDir $c.lab) -and (Test-Path (Join-Path $c.lab 'artifacts\agent-bridge\batch-*'))) "exit=$($r.exit) $($r.stderr)"
    Check 'nothing where it started' (-not (Test-Path (Join-Path $c.repo 'artifacts\agent-bridge')))

    Write-Host 'batch with an explicit -WorkDir outside the lab is refused, per task'
    $c = New-Case 'batch-out'
    $r = Invoke-FakeBatch $c 'guard-edit-tool' @(@{ id = 'one'; brief = 'fake'; labRoot = $c.lab }) @('-WorkDir', $c.work, '-OutDir', (Join-Path $c.work 'out'))
    Check 'record has exit 3 and says why, nothing ran' ($r.record.exitCode -eq 3 -and "$($r.record.errors)" -match 'outside the lab' -and -not (Test-Path $c.plant)) "$($r.record | ConvertTo-Json -Depth 3) $($r.stderr)"
}

# --- run ------------------------------------------------------------------------
$decoy = Start-Process -FilePath node -ArgumentList '-e', '"setInterval(() => {}, 1000)"' -PassThru -WindowStyle Hidden
$cases = 'Test-Rules', 'Test-BadLab', 'Test-WorkDir', 'Test-ProtectedRoots', 'Test-LabLinks', 'Test-LabBaseline',
         'Test-MustTrip', 'Test-MustNotTrip', 'Test-Batch', 'Test-BatchOwnFiles'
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
    if ($null -eq $script:previousDefaultRoot) { Remove-Item -Path Env:\ORCH_TEST_DEFAULT_ROOT -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_DEFAULT_ROOT = $script:previousDefaultRoot }
    if ($null -eq $script:previousTestSigmap) { Remove-Item -Path Env:\ORCH_TEST_SIGMAP -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_SIGMAP = $script:previousTestSigmap }
    if ($null -eq $script:previousPromptLedger) { Remove-Item -Path Env:\ORCH_BRIDGE_PROMPT_LEDGER -ErrorAction SilentlyContinue }
    else { $env:ORCH_BRIDGE_PROMPT_LEDGER = $script:previousPromptLedger }
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
exit 0
