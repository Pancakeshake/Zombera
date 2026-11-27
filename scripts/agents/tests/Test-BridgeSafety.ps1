<#
.SYNOPSIS
    Tests the bridge's fail-closed start, Job Object, slot rules and hashed batch delta. No dsh, Unity or Blender.

.DESCRIPTION
    Runs the real Invoke-DeepSeek.ps1 and Invoke-DeepSeekBatch.ps1 against fake-dsh.js in a scratch
    folder under -ScratchParent. The "Blender" here is a copy of node.exe named fakeblender.exe and
    reached through BRIDGE_BLENDER_NAMES, so nothing called blender.exe ever runs and the
    one-Blender cap is never touched. Every process it stops is one it started; a decoy node must
    survive. Exit 0 means all passed.

        hole 1  Test-FailClosed       no -LabRoot or -Live: refused before anything starts
        hole 3  Test-HashedDelta      an already-dirty file edited again shows in changes.txt
        hole 4  Test-Orphans          a child whose parent exited is ended with the run
        hole 5  Test-SlotText/Runs    Unity and Blender calls trip unless allowed; quoted text does not
        empty   Test-EmptyRun         dsh exits 0 with no answer: exit 5, not 0
        24 h    Test-RunLimit         the run limit, and a report-only alarm on a quiet run

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/agents/tests/Test-BridgeSafety.ps1
#>
[CmdletBinding()]
param([string] $Only, [string] $ScratchParent = 'A:\ZomberaTemp')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-DeepSeek.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$fakeDsh = Join-Path $PSScriptRoot 'fake-dsh.js'
$psExe = Join-Path $PSHOME 'powershell.exe'
$root = Join-Path $ScratchParent ('bridge-safety-test-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$orch = Join-Path (Split-Path $agents) 'orch\orch.ps1'
# Every child bridge must resolve its default orch root to a fresh, empty folder under the
# lab's test-state, so this suite never reads the live store. The scratch root stays as it was.
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$labTestState = Join-Path $labRoot 'test-state'
$script:testDefaultRoot = Join-Path $labTestState ('bridge-safety-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $script:testDefaultRoot -Force
$script:previousDefaultRoot = $env:ORCH_TEST_DEFAULT_ROOT
$env:ORCH_TEST_DEFAULT_ROOT = $script:testDefaultRoot
# A default SigMap now runs per brief; point the hook at a missing fixture so no test reaches the real one.
$script:previousTestSigmap = $env:ORCH_TEST_SIGMAP
$env:ORCH_TEST_SIGMAP = Join-Path $labTestState ('bridge-safety-no-sigmap-' + $PID + '.ps1')
# Fake runs must not append to the lab's shared prompt-budget ledger.
$script:previousPromptLedger = $env:ORCH_BRIDGE_PROMPT_LEDGER
$env:ORCH_BRIDGE_PROMPT_LEDGER = Join-Path $labTestState ('bridge-safety-prompt-budget-' + $PID + '.ndjson')
$fakeBlender = Join-Path $root 'fakeblender.exe'
Copy-Item (Get-Command node).Source $fakeBlender
$live = @(if ((Get-Command $bridge).Parameters.ContainsKey('Live')) { '-Live' })
$batchLive = @(if ((Get-Command $batch).Parameters.ContainsKey('Live')) { '-Live' })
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
    $psi.EnvironmentVariables['BRIDGE_BLENDER_NAMES'] = 'fakeblender'
    $psi.EnvironmentVariables['ORCH_TEST_DEFAULT_ROOT'] = $script:testDefaultRoot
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
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $lines = @($stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') })
    $records = @($lines | ForEach-Object { $_ | ConvertFrom-Json })
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); sec = $sec; stderr = $stderr
                              record = ($records | Select-Object -Last 1); records = $records }
}

function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    Set-Content (Join-Path $dir 'brief.md') 'fake brief'
    return $dir
}

function Invoke-Bridge([string] $Dir, [string] $Mode, [string[]] $BridgeArgs, [hashtable] $Vars = @{}) {
    $v = @{ FAKE_DSH_MODE = $Mode; FAKE_DSH_COUNTER = (Join-Path $Dir 'launches.txt'); FAKE_DSH_CHILD_PID = (Join-Path $Dir 'child.pid') }
    foreach ($k in $Vars.Keys) { $v[$k] = $Vars[$k] }
    return Invoke-Host (@($bridge, '-TaskFile', (Join-Path $Dir 'brief.md'), '-WorkDir', $Dir, '-DshEntry', $fakeDsh, '-ResultJson') + $BridgeArgs) $v
}

function Get-ChildPid([string] $Dir) {
    $f = Join-Path $Dir 'child.pid'
    for ($i = 0; $i -lt 20 -and -not (Test-Path $f); $i++) { Start-Sleep -Milliseconds 200 }
    if (-not (Test-Path $f)) { return 0 }
    return [int](Get-Content $f -Raw)
}

function Get-Launches([string] $Dir) {
    $f = Join-Path $Dir 'launches.txt'
    if (-not (Test-Path $f)) { return 0 }
    return [int](Get-Content $f -Raw)
}

# A fake dsh on PATH, as the batch finds the real one.
function New-FakeShim([string] $Dir) {
    $shim = Join-Path $Dir 'npm'
    $null = New-Item -ItemType Directory -Path (Join-Path $shim 'node_modules\@deepseek-ai\dsh\lib') -Force
    Copy-Item $fakeDsh (Join-Path $shim 'node_modules\@deepseek-ai\dsh\lib\bin.js')
    Set-Content (Join-Path $shim 'dsh.ps1') '# fake shim'
    return $shim
}

# --- hole 1 -------------------------------------------------------------------
function Test-FailClosed {
    Write-Host 'hole 1: a run that declares neither a lab nor live is refused'
    $d = New-Case 'undeclared'
    $r = Invoke-Bridge $d 'healthy' @()
    Check 'exit 3, says why' ($r.exit -eq 3 -and $r.stderr -match 'refusing to start') "exit=$($r.exit) $($r.stderr)"
    Check 'dsh never launched, no run dir' (-not (Test-Path (Join-Path $d 'launches.txt')) -and -not (Test-Path (Join-Path $d 'artifacts')))

    $d = New-Case 'both'
    $r = Invoke-Bridge $d 'healthy' @('-Live', '-LabRoot', $d)
    Check 'both -LabRoot and -Live: exit 3' ($r.exit -eq 3 -and -not (Test-Path (Join-Path $d 'launches.txt'))) "exit=$($r.exit)"

    $d = New-Case 'declared-live'
    $r = Invoke-Bridge $d 'healthy' $live
    Check '-Live runs as before' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer') "exit=$($r.exit) $($r.stderr)"
    $isLive = $agents.TrimEnd('\') -eq 'A:\Zombera\scripts\agents'
    Check "warns exactly when not run from the live scripts (live: $isLive)" (($r.stderr -match 'WARNING running the copy') -ne $isLive) $r.stderr

    Write-Host 'hole 1: a batch with one undeclared task starts none of them'
    $d = New-Case 'batch-undeclared'
    $lab = Join-Path $d 'lab'; $null = New-Item -ItemType Directory $lab -Force
    $prot = Join-Path $d 'live'; $null = New-Item -ItemType Directory $prot -Force
    $shim = New-FakeShim $d
    [System.IO.File]::WriteAllText((Join-Path $d 'tasks.json'), (ConvertTo-Json @(@{ id = 'lab'; brief = 'x'; labRoot = $lab }, @{ id = 'bare'; brief = 'x' }) -Compress))
    $vars = @{ FAKE_DSH_MODE = 'healthy'; FAKE_DSH_COUNTER = (Join-Path $d 'launches.txt'); PATH = "$shim;$env:PATH" }
    $r = Invoke-Host @($batch, '-TasksFile', (Join-Path $d 'tasks.json'), '-OutDir', (Join-Path $d 'out'), '-ProtectedRoot', $prot) $vars
    Check 'batch fails, names the task, nothing launched' ($r.exit -ne 0 -and $r.stderr -match 'bare' -and -not (Test-Path (Join-Path $d 'launches.txt'))) "exit=$($r.exit) $($r.stderr)"

    [System.IO.File]::WriteAllText((Join-Path $d 'tasks.json'), (ConvertTo-Json @(@{ id = 'lab'; brief = 'x'; labRoot = $lab }, @{ id = 'bare'; brief = 'x'; live = $true }) -Compress))
    $r = Invoke-Host @($batch, '-TasksFile', (Join-Path $d 'tasks.json'), '-OutDir', (Join-Path $d 'out'), '-ProtectedRoot', $prot) $vars
    Check 'one lab task and one "live": true task both run' (@($r.records | Where-Object { $_.ok }).Count -eq 2) "$($r.records | ConvertTo-Json -Depth 3) $($r.stderr)"
}

# --- hole 3 -------------------------------------------------------------------
function Test-HashedDelta {
    Write-Host 'hole 3: an already-dirty file edited again, and another writer, during a live batch'
    $d = New-Case 'delta'
    $repo = Join-Path $d 'repo'
    $null = New-Item -ItemType Directory $repo -Force
    foreach ($n in 'mine.txt', 'theirs.txt', 'quiet.txt') { Set-Content (Join-Path $repo $n) 'committed' }
    $null = & git -C $repo init -q 2>&1
    $null = & git -C $repo add -A 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t commit -qm base 2>&1
    foreach ($n in 'mine.txt', 'theirs.txt', 'quiet.txt') { Set-Content (Join-Path $repo $n) 'dirty before the batch' }
    $shim = New-FakeShim $d
    Set-Content (Join-Path $d 'brief.md') 'x'
    [System.IO.File]::WriteAllText((Join-Path $d 'tasks.json'), '[{"id":"one","brief":"x"}]')
    $theirs = Join-Path $repo 'theirs.txt'
    $body = "Start-Sleep -Seconds 3; Set-Content '$theirs' 'another chat'"
    $w = Start-Process -FilePath $psExe -ArgumentList '-NoProfile', '-Command', "`"$body`"" -PassThru -WindowStyle Hidden
    $vars = @{ FAKE_DSH_MODE = 'write-file'; FAKE_PLANT = (Join-Path $repo 'mine.txt'); FAKE_DSH_QUIET_MS = '8000'; PATH = "$shim;$env:PATH" }
    $out = Join-Path $d 'out'
    $r = Invoke-Host (@($batch, '-TasksFile', (Join-Path $d 'tasks.json'), '-WorkDir', $repo, '-OutDir', $out, '-MaxParallel', '1') + $batchLive) $vars
    $mine = @(Get-Content (Join-Path $out 'changes.txt') -ErrorAction SilentlyContinue)
    $other = @(Get-Content (Join-Path $out 'changes-other.txt') -ErrorAction SilentlyContinue)
    Check 'the task''s edit of a dirty file is in changes.txt' (@($mine | Where-Object { $_ -match '^modified mine\.txt\s+<- one$' }).Count -eq 1) "changes.txt: $($mine -join ' | ') $($r.stderr)"
    Check 'the other writer is kept apart in changes-other.txt' (@($other | Where-Object { $_ -eq 'modified theirs.txt' }).Count -eq 1 -and -not ($mine -match 'theirs')) "other: $($other -join ' | ')"
    Check 'an untouched dirty file is in neither' (-not (($mine + $other) -match 'quiet'))
    Stop-Process -Id $w.Id -Force -ErrorAction SilentlyContinue
}

# --- hole 4 -------------------------------------------------------------------
function Test-Orphans {
    Write-Host 'hole 4: a shell starts a child and exits; the run then times out'
    $d = New-Case 'orphan-timeout'
    $r = Invoke-Bridge $d 'orphan' (@('-TimeoutSec', '6') + $live)
    $child = Get-ChildPid $d
    Start-Sleep -Milliseconds 500
    Check 'exit 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.stderr)"
    Check 'the orphan is gone with the run' ($child -gt 0 -and -not (Test-Alive $child)) "child=$child"
    if ($child) { Stop-Process -Id $child -Force -ErrorAction SilentlyContinue }

    Write-Host 'hole 4: dsh answers and exits, leaving the orphan running'
    $d = New-Case 'orphan-exit'
    $r = Invoke-Bridge $d 'orphan' $live @{ FAKE_ORPHAN_THEN = 'answer' }
    $child = Get-ChildPid $d
    Start-Sleep -Milliseconds 500
    Check 'exit 0, the leftover is listed and ended' ($r.exit -eq 0 -and @($r.record.job.leftover).Count -ge 1 -and $r.record.job.leftoverEnded) "exit=$($r.exit) $($r.record.job | ConvertTo-Json)"
    Check 'the orphan is gone' ($child -gt 0 -and -not (Test-Alive $child)) "child=$child"
    if ($child) { Stop-Process -Id $child -Force -ErrorAction SilentlyContinue }

    Write-Host 'hole 4: -KeepChildren leaves it running, and says so'
    $d = New-Case 'orphan-keep'
    $r = Invoke-Bridge $d 'orphan' (@('-KeepChildren') + $live) @{ FAKE_ORPHAN_THEN = 'answer' }
    $child = Get-ChildPid $d
    Start-Sleep -Milliseconds 500
    Check 'exit 0, listed, still alive' ($r.exit -eq 0 -and @($r.record.job.leftover).Count -ge 1 -and (Test-Alive $child)) "exit=$($r.exit) child=$child"
    if ($child) { Stop-Process -Id $child -Force -ErrorAction SilentlyContinue }

    Write-Host 'hole 4: Blender count in the record'
    $d = New-Case 'blender-count'
    $r = Invoke-Bridge $d 'fake-blender' (@('-AllowBlender') + $live) @{ FAKE_BLENDER_EXE = $fakeBlender }
    $child = Get-ChildPid $d
    Start-Sleep -Milliseconds 500
    Check 'allowed: exit 0, blenderPeak 1, ended at exit' ($r.exit -eq 0 -and $r.record.slotGuard.blenderPeak -eq 1 -and -not (Test-Alive $child)) "exit=$($r.exit) $($r.record.slotGuard | ConvertTo-Json)"
    if ($child) { Stop-Process -Id $child -Force -ErrorAction SilentlyContinue }
}

# --- hole 5 -------------------------------------------------------------------
function Test-SlotText {
    Write-Host 'hole 5: the command rules'
    function Write-Trace([string] $m) { }
    . (Join-Path $agents 'SlotRules.ps1')
    $cases = @(
        @('unity command eval "return 1;" --project-path A:\Zombera', 'unity'),
        @('& "$env:LOCALAPPDATA\Unity\bin\unity.exe" status', 'unity'),
        @('cd A:\Zombera; unity recompile --project-path A:\Zombera', 'unity'),
        @('powershell -File scripts\Run-UnityJob.ps1 -EvalFile AgentScripts\x.cs', 'unity'),
        @('curl.exe -s http://localhost:24566/p/abc', 'unity'),
        @('python scripts/agents/unity_diag_live.py --once', 'unity'),
        @('& "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" --background a.blend', 'blender'),
        @('cmd /c blender --background --python x.py', 'blender'),
        @('Start-Process blender -ArgumentList "--background"', 'blender'),
        @('rg -n "unity command" docs/unity-cli-setup.md', ''),
        @('Get-Process blender, unity -ErrorAction SilentlyContinue', ''),
        @('Get-Content scripts\blender\riprap_kit.py | Select-Object -First 5', ''),
        @('git log --grep unity --oneline', ''),
        @('python scripts\blender\preview_kit.py --out a.png', ''),
        @('dotnet build tools\offline-world\Unity.Stubs.csproj', ''),
        @('$t = "live RunAll not executed (unity forbidden)"', ''),                                   # old trips
        @('Write-Output ''done; unity command eval was not run''', ''),                              # old trips
        @('git commit -m "Guard: (blender --background) is refused"', ''),                           # old trips
        @("@'`nunity command eval 1`n'@ | Set-Content a.txt", ''),                                    # old trips
        @("@`"`nblender --background `$x`n`"@ | Set-Content b.txt", ''),                              # old trips
        @('echo "skip; unity status"', '', 'bash'),                                                   # old trips
        @("cat > notes.md <<'EOF'`nunity command list`nEOF", '', 'bash'),                             # old trips
        @('powershell -Command "Write-Output ''unity forbidden''"', ''),
        @('Write-Output "see Run-UnityJob.ps1 in the docs"', ''),                                     # old trips
        @(('Select-String -Path ' + (Join-Path $labRoot 'scripts\Run-UnityJob.ps1') + ' -Pattern ''unity.call|durationMs|startUtc|events.jsonl|Invoke-OrchMutation|Add-OrchEvent'' -ErrorAction SilentlyContinue | Select-Object LineNumber,Line'), ''), # path-only false positive
        @('powershell -NoProfile -File A:\Zombera\scripts\Run-UnityJob.ps1 -EvalFile x.cs', 'unity'),
        @('& "A:\Zombera\scripts\agents\Restart-Unity.ps1" -Wait', 'unity'),
        @('python A:\Zombera\scripts\agents\unity_diag_live.py --once', 'unity'),
        @('cmd /c "unity command list"', 'unity'),
        @('powershell -Command "unity command eval 1"', 'unity'),
        @('bash -c ''blender -b x.blend''', 'blender'),
        @('Invoke-Expression "unity status"', 'unity'),
        @('iex ''unity status''', 'unity'),
        @('Write-Output "$(unity status)"', 'unity'),
        @('echo "$(blender --version)"', 'blender', 'bash'),
        @('echo "`blender --version`"', 'blender', 'bash'),
        @('& "C:\Program Files\Unity\Hub\Editor\6000.0.1f1\Editor\Unity.exe" -batchmode', 'unity'),
        @('Start-Process -FilePath "blender.exe" -ArgumentList ''-b''', 'blender'),
        @('$b = "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe"; & $b -b', 'blender'),
        @('Invoke-RestMethod "http://localhost:24566/p/abc"', 'unity'),
        @('powershell -File "scripts\Run-UnityJob.ps1" -EvalFile x.cs', 'unity'),
        @('& "A:\Zombera\scripts\Run-UnityJob.ps1" -EvalFile x.cs', 'unity'),
        @('(unity status)', 'unity'),
        @('$x = ''a''; unity command list', 'unity'),
        @('Write-Output "a""b"; unity status', 'unity'),
        @('Write-Output "a`"b"; unity status', 'unity'),
        @('echo "it''s"; blender -b', 'blender', 'bash'),
        @('rg -c "unity command" docs\unity-cli-setup.md', ''),
        @('grep -c unity a.txt', '', 'bash'),
        @('grep -c "blender -b" notes.txt', '', 'bash'),
        @('"unity status" | Out-File a.txt', ''),                     # old trips
        @('$names = @("unity")', ''),                                 # old trips
        @('Start-Process git -ArgumentList "log --grep unity"', ''),
        @('powershell -NoProfile -ExecutionPolicy Bypass -Command "unity command list"', 'unity'),
        @('Start-Process powershell -ArgumentList ''-Command "unity status"''', 'unity'),
        @('cmd.exe /c "blender -b x.blend"', 'blender'),
        @('& pwsh -c ''unity status''', 'unity'),
        @('bash -c "unity status"', 'unity'),
        @('ls; "C:\tools\blender.exe" -b', 'blender', 'bash'),
        @('. "C:\Program Files\Unity\Hub\Editor\6000.0.1f1\Editor\Unity.exe" -batchmode', 'unity')
    )
    foreach ($c in $cases) {
        $slot = New-SlotGuard $false $false
        $shell = 'pwsh'
        if ($c.Count -gt 2) { $shell = $c[2] }
        Test-SlotCommand $slot $c[0] $shell
        $got = if (-not $slot.tripped) { '' } elseif ($slot.rule -match '^unity') { 'unity' } else { 'blender' }
        Check "rule: $($c[0]) -> $(if ($c[1]) { $c[1] } else { 'no trip' })" ($got -eq $c[1]) "got '$got' $($slot.rule)"
    }
    $fixture = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'fixtures\slot-worldlab-brief19.ndjson') -Raw
    $line = @($fixture -split "`r?`n")[0]
    $slot = New-SlotGuard $false $false
    Add-SlotToolEvent $slot $line
    Check 'World Lab brief-19 proof append (quoted "(unity forbidden)") does not trip' (-not $slot.tripped) "rule=$($slot.rule)"
    $line = ([ordered]@{ type = 'tool_call'; callId = 'call_positive_pwsh'; tool = 'pwsh'; input = @{ command = 'unity command list' } } | ConvertTo-Json -Compress)
    $slot = New-SlotGuard $false $false
    Add-SlotToolEvent $slot $line
    Check 'a pwsh tool call that runs unity command trips' ($line.StartsWith('{"type":"tool_call"') -and $slot.tripped) "rule=$($slot.rule)"
    $line = ([ordered]@{ type = 'tool_call'; callId = 'call_positive_bash'; tool = 'bash'; input = @{ command = 'echo "$(blender --version)"' } } | ConvertTo-Json -Compress)
    $slot = New-SlotGuard $false $false
    Add-SlotToolEvent $slot $line
    Check 'a bash tool call that runs blender in $( ) trips' ($line.StartsWith('{"type":"tool_call"') -and $slot.tripped) "rule=$($slot.rule)"
    $long = 'cmd /q ' + ('a' * 40) + ' x'
    $long2 = 'powershell -NoProfile ' + ('b' * 40) + ' x'
    $long3 = 'Start-Process powershell -ArgumentList ' + ('c' * 40) + ' x'
    foreach ($t in @($long, $long2, $long3)) {
        $slot = New-SlotGuard $false $false
        $sw = [Diagnostics.Stopwatch]::StartNew()
        Test-SlotCommand $slot $t
        $sw.Stop()
        Check "no backtracking blow-up: $($t.Substring(0, 25))" ((-not $slot.tripped) -and ($sw.ElapsedMilliseconds -lt 1000)) "$($sw.ElapsedMilliseconds) ms"
    }
    $slot = New-SlotGuard $true $false
    Test-SlotCommand $slot 'unity command eval "1"'
    Check '-AllowUnity lifts the Unity rule only' (-not $slot.tripped)
    Test-SlotCommand $slot 'blender --background'
    Check '... and Blender still trips' ($slot.tripped)
}

function Test-SlotRuns {
    Write-Host 'hole 5: through the tool-call path'
    $d = New-Case 'slot-unity'
    $r = Invoke-Bridge $d 'shell-text' $live @{ FAKE_SHELL_TEXT = 'unity command eval "return 1;" --project-path A:\Zombera'; FAKE_DSH_QUIET_MS = '15000' }
    Check 'a unity call: exit 4, stopped in seconds' ($r.exit -eq 4 -and $r.record.slotGuard.tripped -and $r.sec -lt 12) "exit=$($r.exit) sec=$($r.sec) $($r.stderr)"

    $d = New-Case 'slot-unity-allowed'
    $r = Invoke-Bridge $d 'shell-text' (@('-AllowUnity') + $live) @{ FAKE_SHELL_TEXT = 'unity command eval "return 1;"'; FAKE_DSH_QUIET_MS = '2000' }
    Check '-AllowUnity: exit 0' ($r.exit -eq 0 -and -not $r.record.slotGuard.tripped) "exit=$($r.exit) $($r.stderr)"

    $d = New-Case 'slot-negative'
    $r = Invoke-Bridge $d 'shell-text' $live @{ FAKE_SHELL_TEXT = 'rg -n "unity command" docs; Get-Process blender'; FAKE_DSH_QUIET_MS = '2000' }
    Check 'talking about Unity and Blender: exit 0' ($r.exit -eq 0 -and -not $r.record.slotGuard.tripped) "exit=$($r.exit) $($r.stderr)"

    Write-Host 'hole 5: through the process tree'
    $d = New-Case 'slot-blender-proc'
    $r = Invoke-Bridge $d 'fake-blender' $live @{ FAKE_BLENDER_EXE = $fakeBlender; FAKE_DSH_QUIET_MS = '15000' }
    $child = Get-ChildPid $d
    Start-Sleep -Milliseconds 500
    Check 'a Blender started by a script: exit 4, and it is gone' ($r.exit -eq 4 -and $r.record.slotGuard.rule -match 'blender process' -and -not (Test-Alive $child)) "exit=$($r.exit) $($r.record.slotGuard | ConvertTo-Json)"
    if ($child) { Stop-Process -Id $child -Force -ErrorAction SilentlyContinue }

    Write-Host 'hole 5: the batch''s per-task field'
    $d = New-Case 'slot-batch'
    $shim = New-FakeShim $d
    [System.IO.File]::WriteAllText((Join-Path $d 'tasks.json'), (ConvertTo-Json @(@{ id = 'allowed'; brief = 'x'; live = $true; allowUnity = $true }, @{ id = 'plain'; brief = 'x'; live = $true }) -Compress))
    $vars = @{ FAKE_DSH_MODE = 'shell-text'; FAKE_SHELL_TEXT = 'unity command eval "1"'; FAKE_DSH_QUIET_MS = '2000'; PATH = "$shim;$env:PATH" }
    $r = Invoke-Host @($batch, '-TasksFile', (Join-Path $d 'tasks.json'), '-WorkDir', $d, '-OutDir', (Join-Path $d 'out'), '-MaxParallel', '1') $vars
    $byId = @{}; foreach ($rec in $r.records) { $byId[$rec.id] = $rec }
    Check '"allowUnity": true runs, the other task trips' ($byId['allowed'].exitCode -eq 0 -and $byId['plain'].exitCode -eq 4) "$($r.records | ConvertTo-Json -Depth 3) $($r.stderr)"
}

# --- orch store isolation -------------------------------------------------------
function New-OrchStoreWithEditorHold([string] $Name) {
    $dir = Join-Path $script:testDefaultRoot $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    $r = Invoke-Host @($orch, 'log', 'seed', '-Actor', 'tester', '-StateRoot', $dir)
    if ($r.exit -ne 0) { throw "could not seed test store $dir : $($r.stderr)" }
    $r = Invoke-Host @($orch, 'hold', 'set', 'editor', '-Reason', 'test hold', '-Actor', 'tester', '-StateRoot', $dir)
    if ($r.exit -ne 0) { throw "could not set editor hold in $dir : $($r.stderr)" }
    return $dir
}

function Test-OrchIsolation {
    Write-Host 'orch isolation: the suite controls the default store'
    Check 'the default root is a fresh test-state folder with no store' (
        $script:testDefaultRoot.StartsWith(($labTestState.TrimEnd('\') + '\'), [System.StringComparison]::OrdinalIgnoreCase) -and
        -not (Test-Path -LiteralPath (Join-Path $script:testDefaultRoot 'events.jsonl'))) $script:testDefaultRoot

    $d = New-Case 'orch-default-clear'
    $r = Invoke-Bridge $d 'healthy' (@('-AllowUnity') + $live)
    Check '-AllowUnity runs against the isolated default root' ($r.exit -eq 0 -and -not $r.record.slotGuard.tripped) "exit=$($r.exit) $($r.stderr)"

    $store = New-OrchStoreWithEditorHold 'editor-hold'
    $d = New-Case 'orch-default-held'
    $r = Invoke-Bridge $d 'healthy' (@('-AllowUnity') + $live) @{ ORCH_TEST_DEFAULT_ROOT = $store }
    Check 'the same case exits 6 when that root holds editor' ($r.exit -eq 6 -and $r.stderr -match 'held: editor') "exit=$($r.exit) $($r.stderr)"
}

# --- 24 h limit, idle alarm ---------------------------------------------------------
function Get-ParamDefault([string] $Script, [string] $Name) {
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref]$null, [ref]$null)
    $p = $ast.ParamBlock.Parameters | Where-Object { $_.Name.VariablePath.UserPath -eq $Name }
    return "$($p.DefaultValue.Extent.Text)"
}

function Test-RunLimit {
    Write-Host '24 h: the run limit, and the start check left as it was'
    Check 'bridge -TimeoutSec defaults to 86400' ((Get-ParamDefault $bridge 'TimeoutSec') -eq '86400')
    Check 'batch -TimeoutSec defaults to 86400' ((Get-ParamDefault $batch 'TimeoutSec') -eq '86400')
    Check 'start check still 180 s, at both levels' ((Get-ParamDefault $bridge 'StartCapSec') -eq '180' -and (Get-ParamDefault $batch 'StartCapSec') -eq '180')
    $d = New-Case 'cap'
    $r = Invoke-Bridge $d 'healthy' (@('-TimeoutSec', '100000') + $live)
    Check 'more than 24 h asked: capped, and said so' ($r.exit -eq 0 -and $r.stderr -match 'capped at the 24 h') "exit=$($r.exit) $($r.stderr)"

    Write-Host '24 h: no event for a while raises an alarm and stops nothing'
    $d = New-Case 'idle'
    $r = Invoke-Bridge $d 'quiet-long' (@('-IdleAlarmSec', '3', '-StartCapSec', '2') + $live) @{ FAKE_DSH_QUIET_MS = '9000' }
    Check 'exit 0 with the answer, one alarm in record and trace' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer' -and $r.record.idle.alarms -eq 1 -and $r.stderr -match '\[idle\] ALARM') "exit=$($r.exit) $($r.record.idle | ConvertTo-Json) $($r.stderr)"
    Check 'longest quiet stretch recorded' ($r.record.idle.longestQuietSec -ge 8) "$($r.record.idle.longestQuietSec)"
    $d = New-Case 'idle-none'
    $r = Invoke-Bridge $d 'healthy' $live
    Check 'a chatty run: no alarm' ($r.exit -eq 0 -and $r.record.idle.alarms -eq 0) "exit=$($r.exit)"
}

# --- empty run ------------------------------------------------------------------
function Test-EmptyRun {
    Write-Host 'empty: dsh exits 0 with no answer and no tool call'
    $d = New-Case 'empty-final'
    $r = Invoke-Bridge $d 'empty-final' $live
    $n = Get-Launches $d
    Check 'exit 5, ok false, emptyRun true, says why' ($r.exit -eq 5 -and $r.record.exitCode -eq 5 -and $r.record.ok -eq $false -and $r.record.emptyRun -eq $true -and $r.record.toolCalls -eq 0 -and $r.stderr -match 'empty run') "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr)"
    Check 'no retry without -RetryEmpty' ($n -eq 1) "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr) launches=$n"

    $d = New-Case 'empty-retry'
    $r = Invoke-Bridge $d 'empty-final' (@('-RetryEmpty') + $live)
    $n = Get-Launches $d
    Check 'still exit 5 after the retry, 2 launches, emptyRetried' ($r.exit -eq 5 -and $n -eq 2 -and $r.record.emptyRetried -eq $true -and $r.stderr -match '\[empty\] attempt 1') "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr) launches=$n"

    $d = New-Case 'empty-once'
    $r = Invoke-Bridge $d 'empty-final-once' (@('-RetryEmpty') + $live)
    $n = Get-Launches $d
    Check 'the retry answers: exit 0, emptyRun false, emptyRetried true' ($r.exit -eq 0 -and $r.record.final -eq 'fake answer' -and $r.record.emptyRun -eq $false -and $r.record.emptyRetried -eq $true -and $n -eq 2) "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr) launches=$n"

    $d = New-Case 'empty-after-tools'
    $r = Invoke-Bridge $d 'empty-after-tools' (@('-RetryEmpty') + $live)
    $n = Get-Launches $d
    Check 'tools ran: exit 5, no retry, says -Continue' ($r.exit -eq 5 -and $r.record.toolCalls -eq 1 -and $r.record.emptyRun -eq $true -and $n -eq 1 -and $r.stderr -match 'then -Continue') "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr) launches=$n"

    $d = New-Case 'empty-healthy'
    $r = Invoke-Bridge $d 'healthy' $live
    Check 'a normal answer: emptyRun false, emptyRetried false' ($r.exit -eq 0 -and $r.record.emptyRun -eq $false -and $r.record.emptyRetried -eq $false) "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr)"

    $d = New-Case 'empty-fail'
    $r = Invoke-Bridge $d 'fail' $live
    Check 'a dsh failure stays exit 1, not empty' ($r.exit -eq 1 -and $r.record.emptyRun -eq $false) "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr)"

    Write-Host 'empty: a batch marks the task failed'
    $d = New-Case 'empty-batch'
    $shim = New-FakeShim $d
    [System.IO.File]::WriteAllText((Join-Path $d 'tasks.json'), (ConvertTo-Json @(@{ id = 'empty'; brief = 'x'; live = $true }) -Compress))
    $vars = @{ FAKE_DSH_MODE = 'empty-final'; FAKE_DSH_COUNTER = (Join-Path $d 'launches.txt'); PATH = "$shim;$env:PATH" }
    $r = Invoke-Host @($batch, '-TasksFile', (Join-Path $d 'tasks.json'), '-OutDir', (Join-Path $d 'out')) $vars
    Check 'batch: ok false, exit 5, emptyRun true, FAILED (5), empty run' ($r.record.ok -eq $false -and $r.record.exitCode -eq 5 -and $r.record.emptyRun -eq $true -and $r.stderr -match 'FAILED \(5\), empty run') "exit=$($r.exit) $($r.record | ConvertTo-Json -Compress) $($r.stderr)"
}

# --- run ------------------------------------------------------------------------
$decoy = Start-Process -FilePath node -ArgumentList '-e', '"setInterval(() => {}, 1000)"' -PassThru -WindowStyle Hidden
$cases = 'Test-FailClosed', 'Test-HashedDelta', 'Test-Orphans', 'Test-SlotText', 'Test-SlotRuns', 'Test-OrchIsolation', 'Test-RunLimit', 'Test-EmptyRun'
try {
    foreach ($c in $cases) {
        if ($Only -and $c -notlike "*$Only*") { continue }
        & $c
    }
    Write-Host 'nothing outside the run was stopped'
    Check 'decoy node is still alive' (Test-Alive $decoy.Id)
}
finally {
    Stop-Process -Id $decoy.Id -Force -ErrorAction SilentlyContinue
    Get-Process fakeblender -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $fakeBlender } | Stop-Process -Force -ErrorAction SilentlyContinue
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
