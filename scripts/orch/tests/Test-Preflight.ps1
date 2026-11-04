<#
.SYNOPSIS
    Offline tests for `orch preflight` and the read-only editor snapshot.

.DESCRIPTION
    Every state root, fixture, stub and build output is under
    A:\ZomberaTemp\orch-lab\test-state; the guard throws before any write outside it.
    The editor CLI is always a .cmd stub under test-state that prints canned JSON and
    writes a marker, so no editor is started. Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = (Join-Path 'A:\ZomberaTemp\orch-lab\test-state' ('pf-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))

$ErrorActionPreference = 'Stop'
$labRoot = 'A:\ZomberaTemp\orch-lab'
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$preflightCs = Join-Path $labRoot 'scripts\orch\preflight\EditorPreflight.cs'
$psExe = Join-Path $PSHOME 'powershell.exe'
$null = New-Item -ItemType Directory -Path $StateRoot -Force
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
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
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

function Invoke-Preflight([string] $Root, [string[]] $PreflightArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($orch, 'preflight') + $PreflightArgs + @('-StateRoot', $Root)) $Vars
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs) {
    return Invoke-Host (@($orch) + $OrchArgs + @('-StateRoot', $Root))
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

function New-Store([string] $Name) {
    $dir = New-Case $Name
    $r = Invoke-OrchCli $dir @('log', 'seed', '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not seed store $dir : $($r.err)" }
    return $dir
}

function Write-Text([string] $Path, [string] $Text) {
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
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

function New-GitRepo([string] $Dir) {
    $repo = Join-Path $Dir 'repo'
    $null = New-Item -ItemType Directory -Path $repo -Force
    Write-Text (Join-Path $repo 'a.txt') 'base-a'
    Write-Text (Join-Path $repo 'b.txt') 'base-b'
    $null = & git -C $repo init -q 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t add -A 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t commit -qm base 2>&1
    return $repo
}

function New-EmptyDirs([string] $Dir) {
    $saves = Join-Path $Dir 'saves'
    $jobs = Join-Path $Dir 'jobs'
    $null = New-Item -ItemType Directory -Path $saves -Force
    $null = New-Item -ItemType Directory -Path $jobs -Force
    Write-Text (Join-Path $jobs 'last-job.txt') "running=false`n"
    return [pscustomobject]@{ saves = $saves; jobs = $jobs }
}

function Get-BaseArgs([string] $Repo, [string] $Saves, [string] $Jobs, [switch] $Editor, [string] $Exe = '') {
    $a = @('-Repo', $Repo, '-SavesDir', $Saves, '-JobsDir', $Jobs,
        '-CpuSample', '5', '-MinFreeGB', '0', '-BlenderNames', 'zzz-no-such-blender',
        '-PlayerNames', 'zzz-no-such-player', '-Actor', 'tester')
    if (-not $Editor) { $a = @('-Offline') + $a }
    if ($Exe) { $a += @('-UnityExe', $Exe) }
    return $a
}

function New-EditorPayload([string] $Kind) {
    $p = [ordered]@{
        isPlaying = $false; isCompiling = $false; isUpdating = $false
        activeScene = [ordered]@{ name = 'Boot'; path = 'Assets/00_Scenes/00_Game/Boot.unity'; isDirty = $false; isLoaded = $true }
        scenes = @([ordered]@{ name = 'Boot'; path = 'Assets/00_Scenes/00_Game/Boot.unity'; isDirty = $false; isLoaded = $true })
        tildeRoots = @(); hiddenRoots = @()
        dirtyAssets = [ordered]@{ count = 0; sample = @(); budgetExhausted = $false }
    }
    switch ($Kind) {
        'playing' { $p.isPlaying = $true }
        'compiling' { $p.isCompiling = $true }
        'updating' { $p.isUpdating = $true }
        'dirty-boot' { $p.activeScene = [ordered]@{ name = 'Boot'; path = 'Assets/00_Scenes/00_Game/Boot.unity'; isDirty = $true; isLoaded = $true } }
        'world' { $p.scenes = @($p.scenes[0], [ordered]@{ name = 'World'; path = 'Assets/00_Scenes/00_Game/World.unity'; isDirty = $false; isLoaded = $true }) }
        'tilde' { $p.tildeRoots = @('~Probe') }
        'hidden' { $p.hiddenRoots = @('Secret') }
        'dirty-assets' { $p.dirtyAssets = [ordered]@{ count = 2; sample = @('Assets/a.mat', 'Assets/b.mat'); budgetExhausted = $false } }
    }
    return (ConvertTo-Json -InputObject $p -Compress -Depth 6)
}

# A .cmd stub: type the canned CLI JSON, write a marker and the exact argument tail.
# It is never an editor and never needs a child PowerShell argument round trip.
function New-EditorStub([string] $Dir, [string] $Inner) {
    $stub = Join-Path $Dir 'stub.cmd'
    $payload = Join-Path $Dir 'payload.json'
    $body = "@echo off`r`n> `"%~dp0ran.txt`" echo ran`r`n> `"%~dp0args.txt`" echo %*`r`ntype `"%~dp0payload.json`"`r`nexit /b 0`r`n"
    Write-Text $stub $body
    $obj = [pscustomobject]@{ exe = $stub; marker = (Join-Path $Dir 'ran.txt'); args = (Join-Path $Dir 'args.txt'); payload = $payload }
    Set-EditorPayload $obj $Inner
    return $obj
}

function Set-EditorPayload($Stub, [string] $Inner) {
    $outer = ConvertTo-Json -InputObject ([ordered]@{ result = $Inner }) -Compress
    Write-Text $Stub.payload $outer
    Remove-Item -LiteralPath $Stub.marker -Force -ErrorAction SilentlyContinue
}

# --- git checks --------------------------------------------------------------------
function Test-GitChecks {
    Write-Host 'git: staged index trips; a matching status baseline passes and a new file trips'
    $d = New-Case 'git'
    $repo = New-GitRepo $d
    $dirs = New-EmptyDirs $d
    $args = Get-BaseArgs $repo $dirs.saves $dirs.jobs
    $r = Invoke-Preflight $d $args
    Check 'clean repo: index PASS and exit 0' ($r.exit -eq 0 -and $r.out -match 'PASS git-index-empty') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'no -StatusBaseline: INFO, not a failure' ($r.out -match 'INFO git-status-baseline no baseline given') $r.out

    Write-Text (Join-Path $repo 'a.txt') 'staged-change'
    $null = & git -C $repo add a.txt 2>&1
    $r = Invoke-Preflight $d $args
    Check 'staged file: index FAIL, names a.txt, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL git-index-empty' -and $r.out -match 'a\.txt') "exit=$($r.exit) $($r.out)"
    $null = & git -C $repo -c user.name=t -c user.email=t@t commit -qm change 2>&1
    $r = Invoke-Preflight $d $args
    Check 'committed: index PASS again' ($r.exit -eq 0 -and $r.out -match 'PASS git-index-empty') "exit=$($r.exit) $($r.out)"

    $baseline = Join-Path $d 'status-baseline.txt'
    Write-Text $baseline ''
    $r = Invoke-Preflight $d ($args + @('-StatusBaseline', $baseline))
    Check 'empty baseline against clean status: PASS' ($r.exit -eq 0 -and $r.out -match 'PASS git-status-baseline') "exit=$($r.exit) $($r.out)"
    Write-Text (Join-Path $repo 'c.txt') 'untracked'
    $r = Invoke-Preflight $d ($args + @('-StatusBaseline', $baseline))
    Check 'new untracked file: status FAIL, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL git-status-baseline') "exit=$($r.exit) $($r.out)"
}

# --- saves baseline -----------------------------------------------------------------
function Test-SavesChecks {
    Write-Host 'saves: manifest round trip; changed, added and removed files are named'
    $d = New-Store 'saves'
    $dirs = New-EmptyDirs $d
    Write-Text (Join-Path $dirs.saves 'a.sav') 'alpha'
    Write-Text (Join-Path $dirs.saves 'b.sav') 'beta'
    $args = Get-BaseArgs (New-GitRepo $d) $dirs.saves $dirs.jobs
    $r = Invoke-OrchCli $d @('preflight', 'baseline-saves', '-SavesDir', $dirs.saves, '-Actor', 'tester')
    $manifest = Join-Path $d 'baselines\saves.json'
    Check 'baseline-saves: exit 0 and manifest under the state root' ($r.exit -eq 0 -and (Test-Path -LiteralPath $manifest)) "exit=$($r.exit) $($r.err)"
    $m = $null
    try { $m = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($manifest, [Text.Encoding]::UTF8)) } catch { }
    $files = @($m.files)
    Check 'manifest carries path, size and sha256 for both files' ($null -ne $m -and $files.Count -eq 2 -and @($files | Where-Object { $_.path -and $_.size -and ([string]$_.sha256).Length -eq 64 }).Count -eq 2) "manifest=$($r.out)"
    $baselineEvents = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'preflight.baseline' })
    Check 'baseline-saves logs preflight.baseline with the file count' ($baselineEvents.Count -eq 1 -and [int]$baselineEvents[0].files -eq 2)

    $r = Invoke-Preflight $d $args
    Check 'unchanged fixture: saves PASS' ($r.exit -eq 0 -and $r.out -match 'PASS saves-baseline files=2') "exit=$($r.exit) $($r.out)"
    Check 'the volume flush is recorded as INFO, never as a failure' ($r.out -match 'INFO flush (ok|unavailable)') $r.out

    Write-Text (Join-Path $dirs.saves 'a.sav') 'ALPHA'
    $changed = Invoke-Preflight $d $args
    Check 'changed byte (same size): FAIL and names a.sav' ($changed.exit -eq 2 -and $changed.out -match 'FAIL saves-baseline' -and $changed.out -match 'a\.sav') "exit=$($changed.exit) $($changed.out)"
    $control = Invoke-Preflight $d $args @{ ORCH_TEST_SAVES_SKIP = '1' }
    Write-Host '  must-detect: the lab-only skip switch makes the changed-byte comparison pass'
    Check 'must-detect control detected: skip flips FAIL to PASS, normal path still FAILs' ($control.exit -eq 0 -and $control.out -match 'PASS saves-baseline control: comparison skipped' -and $changed.exit -eq 2) "control=$($control.exit) normal=$($changed.exit)"

    Write-Text (Join-Path $dirs.saves 'a.sav') 'alpha'
    Write-Text (Join-Path $dirs.saves 'c.sav') 'gamma'
    $r = Invoke-Preflight $d $args
    Check 'added file: FAIL and names c.sav' ($r.exit -eq 2 -and $r.out -match 'added=1' -and $r.out -match 'c\.sav') "exit=$($r.exit) $($r.out)"
    Remove-Item -LiteralPath (Join-Path $dirs.saves 'c.sav') -Force
    Remove-Item -LiteralPath (Join-Path $dirs.saves 'b.sav') -Force
    $r = Invoke-Preflight $d $args
    Check 'removed file: FAIL and names b.sav' ($r.exit -eq 2 -and $r.out -match 'removed=1' -and $r.out -match 'b\.sav') "exit=$($r.exit) $($r.out)"

    $d2 = New-Case 'saves-none'
    $dirs2 = New-EmptyDirs $d2
    $r = Invoke-Preflight $d2 (Get-BaseArgs (New-GitRepo $d2) $dirs2.saves $dirs2.jobs)
    Check 'no manifest: INFO, not a failure' ($r.exit -eq 0 -and $r.out -match 'INFO saves-baseline no manifest') "exit=$($r.exit) $($r.out)"
}

# --- processes, cpu, disk, job queue ------------------------------------------------
function Test-EnvironmentChecks {
    Write-Host 'env: process names, cpu threshold, disk floor and last-job running flag'
    $d = New-Case 'env'
    $dirs = New-EmptyDirs $d
    $args = Get-BaseArgs (New-GitRepo $d) $dirs.saves $dirs.jobs
    $r = Invoke-Preflight $d ($args + @('-BlenderNames', 'powershell'))
    Check 'running blender name (powershell): FAIL, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL no-blender') "exit=$($r.exit) $($r.out)"
    $r = Invoke-Preflight $d ($args + @('-BlenderNames', 'zzz-no-such-blender'))
    Check 'absent blender name: PASS' ($r.exit -eq 0 -and $r.out -match 'PASS no-blender') "exit=$($r.exit) $($r.out)"
    $r = Invoke-Preflight $d ($args + @('-PlayerNames', 'powershell'))
    Check 'running player name (powershell): FAIL, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL no-player') "exit=$($r.exit) $($r.out)"
    $r = Invoke-Preflight $d ($args + @('-PlayerNames', 'zzz-no-such-player'))
    Check 'absent player name: PASS' ($r.exit -eq 0 -and $r.out -match 'PASS no-player') "exit=$($r.exit) $($r.out)"

    $r = Invoke-Preflight $d ($args + @('-CpuSample', '99'))
    Check 'canned cpu 99 over max 85: FAIL' ($r.exit -eq 2 -and $r.out -match 'FAIL cpu') "exit=$($r.exit) $($r.out)"
    $r = Invoke-Preflight $d ($args + @('-CpuSample', '10'))
    Check 'canned cpu 10 under max 85: PASS' ($r.exit -eq 0 -and $r.out -match 'PASS cpu') "exit=$($r.exit) $($r.out)"

    $r = Invoke-Preflight $d ($args + @('-MinFreeGB', '999999'))
    Check 'disk floor too high: disk-c and disk-a FAIL, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL disk-c' -and $r.out -match 'FAIL disk-a') "exit=$($r.exit) $($r.out)"
    $r = Invoke-Preflight $d $args
    Check 'disk floor 0: disk-c and disk-a PASS' ($r.exit -eq 0 -and $r.out -match 'PASS disk-c' -and $r.out -match 'PASS disk-a') "exit=$($r.exit) $($r.out)"

    $busy = Join-Path $d 'jobs-busy'
    $null = New-Item -ItemType Directory -Path $busy -Force
    Write-Text (Join-Path $busy 'last-job.txt') "job=x`nrunning=true`n"
    $r = Invoke-Preflight $d ($args + @('-JobsDir', $busy))
    Check 'last-job running=true: FAIL, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL job-queue-idle') "exit=$($r.exit) $($r.out)"
    $empty = Join-Path $d 'jobs-empty'
    $null = New-Item -ItemType Directory -Path $empty -Force
    $r = Invoke-Preflight $d ($args + @('-JobsDir', $empty))
    Check 'missing last-job.txt: INFO, exit 0' ($r.exit -eq 0 -and $r.out -match 'INFO job-queue-idle') "exit=$($r.exit) $($r.out)"

    $slow = @('-Offline', '-Repo', (Join-Path $d 'repo'), '-SavesDir', $dirs.saves, '-JobsDir', $dirs.jobs,
        '-CpuMax', '100', '-MinFreeGB', '0', '-BlenderNames', 'zzz-no-such-blender', '-PlayerNames', 'zzz-no-such-player')
    $r = Invoke-Preflight $d $slow
    Check 'real 3-sample cpu average under 100: PASS' ($r.exit -eq 0 -and $r.out -match 'PASS cpu avg=') "exit=$($r.exit) $($r.out)"
}

# --- editor JSON checks -------------------------------------------------------------
function Test-EditorChecks {
    Write-Host 'editor: one canned JSON per failure, then a clean PASS set'
    $d = New-Case 'editor'
    $dirs = New-EmptyDirs $d
    $repo = New-GitRepo $d
    $stub = New-EditorStub $d (New-EditorPayload 'clean')
    $args = Get-BaseArgs $repo $dirs.saves $dirs.jobs -Editor -Exe $stub.exe
    $r = Invoke-Preflight $d $args
    Check 'clean editor: exit 0 and every check PASS' ($r.exit -eq 0 -and $r.out -match 'PASS editor-not-playing' -and $r.out -match 'PASS editor-not-compiling' -and $r.out -match 'PASS boot-open-clean' -and $r.out -match 'PASS world-unloaded' -and $r.out -match 'PASS no-tilde-roots' -and $r.out -match 'PASS no-hidden-roots') "exit=$($r.exit) $($r.out)"
    Check 'the stub was called' (Test-Path -LiteralPath $stub.marker)
    $callArgs = ''
    if (Test-Path -LiteralPath $stub.args) { $callArgs = [IO.File]::ReadAllText($stub.args) }
    Check 'the CLI got run_script, the source file, the entry and the project path' ($callArgs -match 'run_script' -and $callArgs -match 'EditorPreflight\.cs' -and $callArgs -match 'EditorPreflight\.Run' -and $callArgs -match '--project-path') $callArgs

    $cases = @(
        @('playing', 'FAIL editor-not-playing'),
        @('compiling', 'FAIL editor-not-compiling'),
        @('updating', 'FAIL editor-not-compiling'),
        @('dirty-boot', 'FAIL boot-open-clean'),
        @('world', 'FAIL world-unloaded'),
        @('tilde', 'FAIL no-tilde-roots'),
        @('hidden', 'FAIL no-hidden-roots')
    )
    foreach ($case in $cases) {
        Set-EditorPayload $stub (New-EditorPayload $case[0])
        $r = Invoke-Preflight $d $args
        Check "$($case[0]):$($case[1]), exit 2" ($r.exit -eq 2 -and $r.out -match ([regex]::Escape($case[1]))) "exit=$($r.exit) $($r.out)"
    }

    Set-EditorPayload $stub (New-EditorPayload 'dirty-assets')
    $r = Invoke-Preflight $d $args
    Check 'dirty assets without -NoDirtyAssets: INFO with count and sample' ($r.exit -eq 0 -and $r.out -match 'INFO dirty-assets count=2' -and $r.out -match 'Assets/a\.mat') "exit=$($r.exit) $($r.out)"
    $r = Invoke-Preflight $d ($args + @('-NoDirtyAssets'))
    Check 'dirty assets with -NoDirtyAssets: FAIL, exit 2' ($r.exit -eq 2 -and $r.out -match 'FAIL dirty-assets') "exit=$($r.exit) $($r.out)"
    Set-EditorPayload $stub (New-EditorPayload 'clean')
    $r = Invoke-Preflight $d ($args + @('-NoDirtyAssets'))
    Check 'clean assets with -NoDirtyAssets: PASS' ($r.exit -eq 0 -and $r.out -match 'PASS dirty-assets') "exit=$($r.exit) $($r.out)"

    Set-EditorPayload $stub (New-EditorPayload 'clean')
    Remove-Item -LiteralPath $stub.marker -Force -ErrorAction SilentlyContinue
    $offline = Get-BaseArgs $repo $dirs.saves $dirs.jobs -Exe $stub.exe
    $r = Invoke-Preflight $d $offline
    Check '-Offline skips the editor and reports INFO editor skipped' ($r.exit -eq 0 -and $r.out -match 'INFO editor skipped') "exit=$($r.exit) $($r.out)"
    Check '-Offline never calls the stub' (-not (Test-Path -LiteralPath $stub.marker))
}

# --- hold and missing exe -----------------------------------------------------------
function Test-Gates {
    Write-Host 'gates: hold editor refuses the editor part, -Offline still runs, no exe is exit 3'
    $d = New-Store 'hold'
    $dirs = New-EmptyDirs $d
    $repo = New-GitRepo $d
    $stub = New-EditorStub $d (New-EditorPayload 'clean')
    $null = Invoke-OrchCli $d @('hold', 'set', 'editor', '-Reason', 'test hold', '-Actor', 'tester')
    $r = Invoke-Preflight $d (Get-BaseArgs $repo $dirs.saves $dirs.jobs -Editor -Exe $stub.exe)
    Check 'hold editor: exit 6, held: editor, stub not called' ($r.exit -eq 6 -and $r.err -match 'held: editor' -and -not (Test-Path -LiteralPath $stub.marker)) "exit=$($r.exit) $($r.err)"
    $r = Invoke-Preflight $d (Get-BaseArgs $repo $dirs.saves $dirs.jobs -Exe $stub.exe)
    Check '-Offline under hold editor: exit 0, offline checks run, stub not called' ($r.exit -eq 0 -and $r.out -match 'INFO editor skipped' -and -not (Test-Path -LiteralPath $stub.marker)) "exit=$($r.exit) $($r.out)"
    $events = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'preflight' })
    Check 'a refused editor part still records ok=false, failed=editor' ($events.Count -ge 1 -and $events[0].ok -eq $false -and @($events[0].failed) -contains 'editor') "events=$($events | ConvertTo-Json -Depth 4)"

    $d = New-Store 'noexe'
    $dirs = New-EmptyDirs $d
    $r = Invoke-Preflight $d (Get-BaseArgs (New-GitRepo $d) $dirs.saves $dirs.jobs -Editor)
    Check 'test-state root without -UnityExe: exit 3' ($r.exit -eq 3 -and $r.err -match 'test state root needs -UnityExe') "exit=$($r.exit) $($r.err)"
}

# --- unhealthy store ----------------------------------------------------------------
function Test-UnhealthyStore {
    Write-Host 'store: an unhealthy store refuses preflight before any check; -Offline stays read-only'
    $d = New-Store 'store-unhealthy'
    $dirs = New-EmptyDirs $d
    $repo = New-GitRepo $d
    $stub = New-EditorStub $d (New-EditorPayload 'clean')
    $null = Invoke-OrchCli $d @('log', 'two', '-Actor', 'tester')
    $ep = Join-Path $d 'events.jsonl'
    # Same corrupt-store construction as Test-Enforcement.ps1, applied to the last line.
    $lines = [IO.File]::ReadAllLines($ep, [Text.Encoding]::UTF8)
    $lines[$lines.Count - 1] = '{"broken":'
    Write-Text $ep (($lines -join "`n") + "`n")
    $before = [IO.File]::ReadAllBytes($ep)

    $r = Invoke-Preflight $d (Get-BaseArgs $repo $dirs.saves $dirs.jobs -Editor -Exe $stub.exe)
    Check 'unhealthy store: exit 6, output names store' ($r.exit -eq 6 -and $r.err -match 'held: store \(store=') "exit=$($r.exit) $($r.err)"
    Check 'unhealthy store: the editor stub was NOT called' (-not (Test-Path -LiteralPath $stub.marker))

    $r = Invoke-Preflight $d (Get-BaseArgs $repo $dirs.saves $dirs.jobs -Exe $stub.exe)
    $after = [IO.File]::ReadAllBytes($ep)
    Check 'unhealthy store with -Offline: exit 0 or 2, never 6' ($r.exit -ne 6 -and ($r.exit -eq 0 -or $r.exit -eq 2)) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'unhealthy store with -Offline: the offline checks ran' ($r.out -match 'INFO editor skipped') "exit=$($r.exit) $($r.out)"
    Check 'unhealthy store with -Offline: events.jsonl is byte-identical' (([Convert]::ToBase64String($before)) -ceq ([Convert]::ToBase64String($after)))
}

# --- json and the preflight event ---------------------------------------------------
function Test-JsonAndEvent {
    Write-Host 'json: one object with checks and ok; the preflight event carries the failure names'
    $d = New-Store 'json'
    $dirs = New-EmptyDirs $d
    $args = Get-BaseArgs (New-GitRepo $d) $dirs.saves $dirs.jobs
    $r = Invoke-Preflight $d ($args + @('-Json'))
    $one = @($r.out -split "`r?`n" | Where-Object { $_.Trim() })
    $obj = $null
    try { $obj = ConvertFrom-Json -InputObject $r.out } catch { }
    Check 'json ok: one line, object with ok=true and a checks array' ($r.exit -eq 0 -and $one.Count -eq 1 -and $null -ne $obj -and $obj.ok -eq $true -and @($obj.checks).Count -gt 0) "exit=$($r.exit) lines=$($one.Count) $($r.out)"
    $r = Invoke-Preflight $d ($args + @('-Json', '-MinFreeGB', '999999'))
    $obj = $null
    try { $obj = ConvertFrom-Json -InputObject $r.out } catch { }
    Check 'json failure: ok=false, exit 2, disk-c present' ($r.exit -eq 2 -and $null -ne $obj -and $obj.ok -eq $false -and @($obj.checks | Where-Object { $_.name -eq 'disk-c' -and $_.status -eq 'FAIL' }).Count -eq 1) "exit=$($r.exit) $($r.out)"
    $events = @(Read-Events $d | Where-Object { [string]$_.cmd -eq 'preflight' })
    $last = $events | Select-Object -Last 1
    Check 'preflight event: ok=false and failed names disk-c' ($events.Count -ge 2 -and $last.ok -eq $false -and @($last.failed) -contains 'disk-c') "events=$($events | ConvertTo-Json -Depth 4)"
}

# --- read-only proof ----------------------------------------------------------------
function Test-ReadOnly {
    Write-Host 'read-only: preflight creates no baselines and no store'
    $d = New-Case 'readonly'
    $dirs = New-EmptyDirs $d
    $r = Invoke-Preflight $d (Get-BaseArgs (New-GitRepo $d) $dirs.saves $dirs.jobs)
    Check 'preflight on a store-less root writes no events.jsonl' ($r.exit -eq 0 -and -not (Test-Path -LiteralPath (Join-Path $d 'events.jsonl'))) "exit=$($r.exit)"
    Check 'preflight creates no baselines folder when no manifest exists' (-not (Test-Path -LiteralPath (Join-Path $d 'baselines')))
}

# --- offline compile harness --------------------------------------------------------
function New-CompileProject([string] $Dir, [string] $Source) {
    $null = New-Item -ItemType Directory -Path $Dir -Force
    $template = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Library</OutputType>
    <TargetFramework>net10.0-windows</TargetFramework>
    <ImplicitUsings>disable</ImplicitUsings>
    <Nullable>disable</Nullable>
    <LangVersion>9</LangVersion>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <AssemblyName>EditorPreflightBuild</AssemblyName>
    <UnityManagedDir>C:\Program Files\Unity\Hub\Editor\6000.3.10f1\Editor\Data\Managed</UnityManagedDir>
    <UnityEngineDir>$(UnityManagedDir)\UnityEngine</UnityEngineDir>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="__SOURCE__" Link="EditorPreflight.cs" />
  </ItemGroup>
  <ItemGroup>
    <Reference Include="UnityEngine"><HintPath>$(UnityEngineDir)\UnityEngine.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="UnityEngine.CoreModule"><HintPath>$(UnityEngineDir)\UnityEngine.CoreModule.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="UnityEngine.SharedInternalsModule"><HintPath>$(UnityEngineDir)\UnityEngine.SharedInternalsModule.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="UnityEditor"><HintPath>$(UnityEngineDir)\UnityEditor.dll</HintPath><Private>false</Private></Reference>
    <Reference Include="UnityEditor.CoreModule"><HintPath>$(UnityEngineDir)\UnityEditor.CoreModule.dll</HintPath><Private>false</Private></Reference>
  </ItemGroup>
</Project>
'@
    $proj = Join-Path $Dir 'EditorPreflight.csproj'
    Write-Text $proj ($template.Replace('__SOURCE__', $Source))
    return $proj
}

function Invoke-DotnetBuild([string] $Project) {
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $text = (@(& dotnet build $Project --nologo -v:q 2>&1) -join "`n"); $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $oldEap }
    return [pscustomobject]@{ exit = $code; text = $text }
}

function Test-Compile {
    Write-Host 'compile: the editor script builds under LangVersion 9; a C# 10 feature fails'
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($null -eq $dotnet) { Check 'dotnet is available' $false 'dotnet not found'; return }
    $d = New-Case 'compile'
    $oldCli = $env:DOTNET_CLI_HOME; $oldPkg = $env:NUGET_PACKAGES
    $oldNo = $env:DOTNET_NOLOGO; $oldTele = $env:DOTNET_CLI_TELEMETRY_OPTOUT
    $env:DOTNET_CLI_HOME = Join-Path $d 'dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $d 'nuget'
    $env:DOTNET_NOLOGO = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    try {
        $source = [IO.File]::ReadAllText($preflightCs, [Text.Encoding]::UTF8)
        $r = Invoke-DotnetBuild (New-CompileProject (Join-Path $d 'good') $preflightCs)
        $dll = @(Get-ChildItem -LiteralPath (Join-Path $d 'good') -Recurse -Filter 'EditorPreflightBuild.dll' -ErrorAction SilentlyContinue)
        Check 'EditorPreflight.cs compiles under LangVersion 9' ($r.exit -eq 0 -and $dll.Count -ge 1) "exit=$($r.exit) $($r.text)"

        $negDir = Join-Path $d 'negative'
        $null = New-Item -ItemType Directory -Path $negDir -Force
        $negSource = Join-Path $negDir 'EditorPreflight.cs'
        Write-Text $negSource ("namespace NegativeControl;`r`n" + $source)
        $r = Invoke-DotnetBuild (New-CompileProject $negDir $negSource)
        Check 'negative control: file-scoped namespace fails under LangVersion 9 (CS8773)' ($r.exit -ne 0 -and $r.text -match 'CS8773') "exit=$($r.exit) $($r.text)"
    } finally {
        $env:DOTNET_CLI_HOME = $oldCli; $env:NUGET_PACKAGES = $oldPkg
        $env:DOTNET_NOLOGO = $oldNo; $env:DOTNET_CLI_TELEMETRY_OPTOUT = $oldTele
    }
}

try {
    Test-GitChecks
    Test-SavesChecks
    Test-EnvironmentChecks
    Test-EditorChecks
    Test-Gates
    Test-UnhealthyStore
    Test-JsonAndEvent
    Test-ReadOnly
    Test-Compile
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
