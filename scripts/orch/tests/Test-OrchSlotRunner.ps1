# Test-OrchSlotRunner.ps1 - fake-only suite for `orch slot` and `unity.recompile`.
# A scratch git repo is the live repo; the only editor is a PowerShell fake via -TestExecutorPath.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$runRoot = Join-Path $testState ('slot-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runRoot -Force
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchLabPaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchFleetCommon.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchQueueGo.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchSlot.ps1')
$script:passes = 0; $script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Case([string] $Name) {
    $dir = Join-Path $runRoot $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Run-Git([string[]] $GitArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $out = @(& git.exe -C $script:repo @GitArgs 2>&1 | ForEach-Object { [string]$_ }) }
    finally { $ErrorActionPreference = $old }
    return [pscustomobject]@{ exit = $LASTEXITCODE; out = ($out -join "`n") }
}
function Reset-Repo {
    $null = Run-Git @('reset', '--hard', 'HEAD')
    $null = Run-Git @('clean', '-fdq')
}
function Get-Sha([string] $Path) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([IO.File]::ReadAllBytes($Path)))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}
function New-Slot([string] $Name, [hashtable] $Overrides = @{}) {
    $dir = Case $Name
    $patchPath = Join-Path $dir 'fix.diff'
    [IO.File]::WriteAllBytes($patchPath, $script:patchBytes)
    $fields = [ordered]@{
        id = $Name; actor = 'tester'; expectedHead = $script:head; patch = 'fix.diff'
        patchSha256 = $script:patchSha; testFilter = ''; testFilterType = ''
    }
    foreach ($key in $Overrides.Keys) { $fields[$key] = $Overrides[$key] }
    if ($Overrides.ContainsKey('patchSource')) {
        [IO.File]::Copy([string]$Overrides['patchSource'], $patchPath, $true)
        $fields['patch'] = 'fix.diff'; $fields['patchSha256'] = (Get-Sha $patchPath)
    }
    if ($Overrides.ContainsKey('drop')) {
        foreach ($name in @($Overrides['drop'])) { $fields.Remove($name) }
    }
    $path = Join-Path $dir 'slot.json'
    [IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $fields -Depth 6),
        (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{ Dir = $dir; Path = $path; Id = [string]$fields['id'] }
}
function Add-Event([string] $Root, [string] $Cmd, [hashtable] $Fields) {
    $path = Join-Path $Root 'events.jsonl'
    $seq = 1
    if (Test-Path -LiteralPath $path) { $seq = @(Get-Content -LiteralPath $path | Where-Object { $_.Trim() }).Count + 1 }
    $event = [ordered]@{ seq = $seq; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = $Cmd }
    foreach ($key in $Fields.Keys) { $event[$key] = $Fields[$key] }
    [IO.File]::AppendAllText($path, (($event | ConvertTo-Json -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function New-Store([string] $Name, [string] $Id, [string] $Actor) {
    $root = Join-Path (Case 'stores') $Name
    $null = New-Item -ItemType Directory -Path $root -Force
    Add-Event $root 'queue.book' @{ id = $Id; owner = $Actor; kind = 'editor'; booking = 'fake.json' }
    Add-Event $root 'queue.go' @{ id = $Id }
    return $root
}
function Get-State($Run) { return ([IO.File]::ReadAllText((Join-Path $Run.Data.runDir 'state.json'), [Text.Encoding]::UTF8) | ConvertFrom-Json) }
function Get-Steps($State) { return @($State.steps) }
function Invoke-Run($Slot, [string] $Mode, [string] $Store, [hashtable] $Extra = @{}) {
    $env:ORCH_SLOT_FAKE_MODE = $Mode
    Remove-Item -LiteralPath (Join-Path $fakeDir 'recompile-count.txt') -ErrorAction SilentlyContinue
    $args = @{ Booking = $Slot.Path; RepoRoot = $script:repo; StateRoot = $Store
        TestExecutorPath = $script:fake; TestEditorLogPath = $script:log; PollIntervalSeconds = 0.05 }
    foreach ($key in $Extra.Keys) { $args[$key] = $Extra[$key] }
    return Invoke-OrchSlotRun @args
}
function Invoke-Rollback($Slot, [string] $Store, [string] $Mode = 'recompile-clean') {
    $env:ORCH_SLOT_FAKE_MODE = $Mode
    return Invoke-OrchSlotRollback -Booking $Slot.Path -RepoRoot $script:repo -StateRoot $Store `
        -TestExecutorPath $script:fake -TestEditorLogPath $script:log -PollIntervalSeconds 0.05
}
function Invoke-SlotCli([string[]] $Tokens) {
    $out = & $psExe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labRoot 'scripts\orch\orch.ps1') @Tokens 2>&1
    return [pscustomobject]@{ exit = $LASTEXITCODE; out = (($out | ForEach-Object { [string]$_ }) -join "`n") }
}
function Hook-Text([string] $Name, [string] $Body) {
    $path = Join-Path $runRoot $Name
    [IO.File]::WriteAllText($path, $Body, (New-Object Text.UTF8Encoding($false)))
    return $path
}

# Scratch repo: a tracked test file, one modified file, one deleted file, and a new .cs test.
$script:repo = Join-Path $runRoot 'repo'
$null = New-Item -ItemType Directory -Path $script:repo -Force
$null = Run-Git @('init', '-q')
$null = Run-Git @('config', 'user.email', 'slot@test.local')
$null = Run-Git @('config', 'user.name', 'slot test')
$assets = Join-Path $script:repo 'Assets'
$null = New-Item -ItemType Directory -Path (Join-Path $assets 'Tests\Foo') -Force
[IO.File]::WriteAllText((Join-Path $assets 'One.txt'), "one`ntwo`n", (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $assets 'DeleteMe.txt'), "gone soon`n", (New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $assets 'Tests\Foo\FooTests.cs'),
    "namespace Zombera.Tests.Foo`n{`n    public class FooTests`n    {`n        public void Bar() { }`n    }`n}`n",
    (New-Object Text.UTF8Encoding($false)))
$null = Run-Git @('add', '-A')
$null = Run-Git @('commit', '-qm', 'base')
[IO.File]::WriteAllText((Join-Path $assets 'One.txt'), "one`nchanged`nthree`n", (New-Object Text.UTF8Encoding($false)))
[IO.File]::Delete((Join-Path $assets 'DeleteMe.txt'))
$null = New-Item -ItemType Directory -Path (Join-Path $assets 'Tests\New') -Force
[IO.File]::WriteAllText((Join-Path $assets 'Tests\New\NewTests.cs'),
    "namespace Zombera.Tests.New`n{`n    public class NewTests`n    {`n        public void Qux() { }`n    }`n}`n",
    (New-Object Text.UTF8Encoding($false)))
foreach ($meta in @('Tests\New.meta', 'Tests\New\NewTests.cs.meta')) {
    [IO.File]::WriteAllText((Join-Path $assets $meta), "fileFormatVersion: 2`n", (New-Object Text.UTF8Encoding($false)))
}
$null = Run-Git @('add', '-A')
$patchPath = Join-Path $runRoot 'fix.diff'
$null = Run-Git @('diff', '--cached', '--binary', ('--output=' + $patchPath))
$script:patchBytes = [IO.File]::ReadAllBytes($patchPath)
$script:patchSha = Get-Sha $patchPath
Reset-Repo
$script:head = (Run-Git @('rev-parse', 'HEAD')).out.Trim()
$badApply = Join-Path $runRoot 'badapply.diff'
[IO.File]::WriteAllText($badApply, "diff --git a/Assets/One.txt b/Assets/One.txt`n--- a/Assets/One.txt`n+++ b/Assets/One.txt`n@@ -1,1 +1,1 @@`n-this line is not there`n+new`n",
    (New-Object Text.UTF8Encoding($false)))
$env:ORCH_REPO_ROOT = $script:repo

# Fake unity: every mode appends to a shared Editor.log.
$fakeDir = Join-Path $runRoot 'fake'
$null = New-Item -ItemType Directory -Path $fakeDir -Force
$script:fake = Join-Path $fakeDir 'fake-unity.ps1'
$script:log = Join-Path $fakeDir 'Editor.log'
[IO.File]::WriteAllText($script:log, "start`n", (New-Object Text.UTF8Encoding($false)))
$env:ORCH_SLOT_FAKE_LOG = $script:log
$fakeBody = @'
$ErrorActionPreference = 'Stop'
$fakeDir = Split-Path -Parent $PSCommandPath
$line = $args -join ' '
[IO.File]::AppendAllText((Join-Path $fakeDir 'calls.txt'), $line + "`n", (New-Object Text.UTF8Encoding($false)))
function Add-Log([string] $Text) {
    $fs = New-Object IO.FileStream($env:ORCH_SLOT_FAKE_LOG, [IO.FileMode]::Append, [IO.FileAccess]::Write, ([IO.FileShare]::ReadWrite))
    try { $bytes = [Text.Encoding]::UTF8.GetBytes($Text + "`n"); $fs.Write($bytes, 0, $bytes.Length) } finally { $fs.Dispose() }
}
$mode = [string]$env:ORCH_SLOT_FAKE_MODE
if ($line -match 'recompile') {
    $countFile = Join-Path $fakeDir 'recompile-count.txt'
    $count = 0
    if (Test-Path -LiteralPath $countFile) { $count = [int](Get-Content -LiteralPath $countFile -Raw) }
    $count++; [IO.File]::WriteAllText($countFile, [string]$count, (New-Object Text.UTF8Encoding($false)))
    if ($mode -eq 'recompile-nomarkers') { Add-Log 'Tundra build ok'; exit 0 }
    if ($mode -eq 'recompile-cs') { Add-Log 'Assets/New.cs(1,1): error CS0117: X does not contain Y'; exit 1 }
    if ($mode -eq 'recompile-csc-twice' -or ($mode -eq 'recompile-csc-once' -and $count -eq 1)) {
        Add-Log 'Tundra build failed'; Add-Log 'Script Compilation Error for: Assets/New.cs'; exit -1
    }
    Add-Log 'Begin MonoManager ReloadAssembly'; Add-Log 'Domain Reload Profiling'
    if ($mode -eq 'recompile-lock') { [Console]::Out.WriteLine('lock busy: pid 1936 since 2026-11-17T01:34:01.474Z'); exit 4 }
    exit 0
}
if ($line -match 'ClearForTests') { [Console]::Out.WriteLine('{"result":0}'); exit 0 }
if ($line -match 'run_tests') {
    if ($mode -eq 'tests-none') { [Console]::Out.WriteLine('{"data":{"result":{"passed":0,"failed":0,"skipped":0}}}'); exit 0 }
    if ($mode -eq 'tests-timeout') { [Console]::Out.WriteLine("Pipeline command 'run_tests' timed out after 30000ms"); exit 0 }
    if ($mode -eq 'tests-fail') { [Console]::Out.WriteLine('{"data":{"result":{"passed":1,"failed":2,"skipped":0}}}'); exit 0 }
    [Console]::Out.WriteLine('{"data":{"result":{"passed":3,"failed":0,"skipped":1}}}'); exit 0
}
if ($line -match 'isCompiling') {
    if ($mode -eq 'compiling') { [Console]::Out.WriteLine('{"data":{"result":{"success":true,"result":"isCompiling=True isPlaying=False isPaused=False dirtyOpenScenes=1"}}}'); exit 0 }
    [Console]::Out.WriteLine('{"data":{"result":{"success":true,"result":"isCompiling=False isPlaying=False isPaused=False dirtyOpenScenes=1"}}}'); exit 0
}
[Console]::Error.WriteLine('unknown fake mode'); exit 99
'@
[IO.File]::WriteAllText($script:fake, $fakeBody, (New-Object Text.UTF8Encoding($false)))

Write-Host '1: slot check, one copy of the offline rules'
Reset-Repo
$good = New-Slot 'check-ok'
$check = Test-OrchSlotBookingData -Path $good.Path -RepoRoot $script:repo
Check 'check accepts a valid booking' ($check.ok) (@($check.reasons) -join '; ')
foreach ($field in @('id', 'actor', 'expectedHead', 'patch', 'patchSha256')) {
    $slot = New-Slot ("missing-$field") @{ drop = @($field) }
    $r = Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo
    Check "missing $field is refused" ((-not $r.ok) -and ((@($r.reasons) -join ' ') -match [regex]::Escape($field))) (@($r.reasons) -join '; ')
}
$slot = New-Slot 'bad-head' @{ expectedHead = ('0' * 40) }
Check 'a wrong HEAD is refused' (-not (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok)
$slot = New-Slot 'bad-sha' @{ patchSha256 = ('0' * 64) }
Check 'a patch sha mismatch is refused' (-not (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok)
$slot = New-Slot 'bad-apply' @{ patchSource = $badApply }
Check 'a patch that does not apply is refused' (-not (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok)
[IO.File]::AppendAllText((Join-Path $assets 'One.txt'), "dirty`n")
$slot = New-Slot 'dirty-path'
$r = Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo
Check 'a dirty touched path is refused' ((-not $r.ok) -and ((@($r.reasons) -join ' ') -match 'dirty'))
Reset-Repo
$slot = New-Slot 'hook-missing' @{ hook = 'nope.ps1' }
Check 'a missing hook is refused' (-not (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok)
$slot = New-Slot 'gate-no-filter'
$r = Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo -Gates @('tests-pass')
Check 'tests-pass without a filter names both' ((-not $r.ok) -and ((@($r.reasons) -join ' ') -match 'tests-pass') -and ((@($r.reasons) -join ' ') -match 'testFilter'))
$slot = New-Slot 'filter-short' @{ testFilter = 'Zombera.Tests.Foo' }
Check 'namespace as testName matches no test' (-not (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok)
$slot = New-Slot 'filter-name' @{ testFilter = 'Zombera.Tests.Foo.FooTests.Bar' }
Check 'Namespace.Class.Method as testName matches' (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok
$slot = New-Slot 'filter-ns' @{ testFilter = 'Zombera.Tests.Foo'; testFilterType = 'namespace' }
Check 'namespace filter matches' (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok
$slot = New-Slot 'filter-added' @{ testFilter = 'Zombera.Tests.New.NewTests.Qux' }
Check 'a test added by the patch matches' (Test-OrchSlotBookingData -Path $slot.Path -RepoRoot $script:repo).ok
$extra = "diff --git a/Assets/Tests/Other/Extra.cs b/Assets/Tests/Other/Extra.cs`nnew file mode 100644`n--- /dev/null`n+++ b/Assets/Tests/Other/Extra.cs`n@@ -0,0 +1 @@`n+// extra`n"
$extraMeta = "diff --git a/Assets/Tests/Other/Extra.cs.meta b/Assets/Tests/Other/Extra.cs.meta`nnew file mode 100644`n--- /dev/null`n+++ b/Assets/Tests/Other/Extra.cs.meta`n@@ -0,0 +1 @@`n+fileFormatVersion: 2`n"
foreach ($case in @(@{ name = 'no-file-meta'; body = $extra; want = 'Assets/Tests/Other/Extra.cs.meta' },
                    @{ name = 'no-folder-meta'; body = $extra + $extraMeta; want = 'Assets/Tests/Other.meta' })) {
    $diff = Join-Path $runRoot ($case.name + '.diff')
    [IO.File]::WriteAllText($diff, $case.body, (New-Object Text.UTF8Encoding($false)))
    $r = Test-OrchSlotBookingData -Path (New-Slot $case.name @{ patchSource = $diff }).Path -RepoRoot $script:repo
    Check "$($case.name) is refused naming $($case.want)" ((-not $r.ok) -and ((@($r.reasons) -join ' ') -match ([regex]::Escape($case.want) + '(\s|$)'))) (@($r.reasons) -join '; ')
}
$cli = Invoke-SlotCli @('slot', 'check', '-Booking', $good.Path, '-StateRoot', $testState)
Check 'orch slot check exits 0 when ok' ($cli.exit -eq 0) "exit=$($cli.exit) $($cli.out)"
$badCli = New-Slot 'check-cli-bad' @{ expectedHead = ('0' * 40) }
$cli = Invoke-SlotCli @('slot', 'check', '-Booking', $badCli.Path, '-StateRoot', $testState)
Check 'orch slot check exits 1 when not ok' ($cli.exit -eq 1) "exit=$($cli.exit) $($cli.out)"

Write-Host '2: queue go resolves the slot booking'
function Queue-Go([string] $Name, [string] $Runner, $SlotFields) {
    $dir = Case $Name
    $slot = New-Slot $Name $SlotFields
    $md = Join-Path $dir 'booking.md'
    [IO.File]::WriteAllText($md, ("Runner: $Runner`n`nGates:`n- tests-pass`n"), (New-Object Text.UTF8Encoding($false)))
    $store = Join-Path (Case 'stores') ('queue-' + $Name)
    $null = New-Item -ItemType Directory -Path $store -Force
    Add-Event $store 'queue.book' @{ id = $Name; owner = 'tester'; kind = 'editor'; booking = $md }
    $state = ConvertTo-OrchState @((Read-OrchStore $store).Events) 'ok'
    return (Get-OrchQueueGoValidation -Root $store -State $state -Id $Name)
}
Reset-Repo
$r = Queue-Go 'queue-bad' 'orch slot run -Booking slot.json' @{ drop = @('expectedHead') }
Check 'queue go refuses a bad slot with its reason' ((-not $r.ok) -and $r.reason -match 'slot booking:' -and $r.reason -match 'expectedHead') $r.reason
$r = Queue-Go 'queue-good' 'orch slot run -Booking slot.json' @{ testFilter = 'Zombera.Tests.Foo.FooTests.Bar' }
Check 'queue go accepts a good slot' $r.ok $r.reason
$r = Queue-Go 'queue-other' 'orch land -Lab A:\ZomberaTemp\x' @{}
Check 'a different runner is unchanged' $r.ok $r.reason

Write-Host '3: preflight holder and editor state'
Reset-Repo
$slot = New-Slot 'preflight-holder' @{ id = 'preflight-holder' }
$store = New-Store 'preflight-holder' 'preflight-holder' 'other'
$callsBefore = if (Test-Path (Join-Path $fakeDir 'calls.txt')) { (Get-Content (Join-Path $fakeDir 'calls.txt')).Count } else { 0 }
$run = Invoke-Run $slot 'recompile-clean' $store
$state = Get-State $run
Check 'a different holder is blocked with exit 6' ($run.ExitCode -eq 6 -and $state.result -eq 'blocked') "exit=$($run.ExitCode) result=$($state.result)"
$callsAfter = if (Test-Path (Join-Path $fakeDir 'calls.txt')) { (Get-Content (Join-Path $fakeDir 'calls.txt')).Count } else { 0 }
Check 'a blocked preflight starts no editor' ($callsAfter -eq $callsBefore)
Check 'a blocked preflight leaves the repo untouched' ((Run-Git @('status', '--porcelain')).out.Trim() -eq '')
$slot = New-Slot 'preflight-compiling' @{ id = 'preflight-compiling' }
$store = New-Store 'preflight-compiling' 'preflight-compiling' 'tester'
$run = Invoke-Run $slot 'compiling' $store
$state = Get-State $run
Check 'isCompiling fails before backup' ($run.ExitCode -eq 1 -and @($state.steps)[0].status -eq 'failed' -and -not (Test-Path (Join-Path $run.Data.runDir 'backup'))) "exit=$($run.ExitCode)"
Check 'a failed preflight leaves the repo untouched' ((Run-Git @('status', '--porcelain')).out.Trim() -eq '')

Write-Host '4: recompile verdicts and Keep'
Reset-Repo
$slot = New-Slot 'keep-clean' @{ id = 'keep-clean' }
$store = New-Store 'keep-clean' 'keep-clean' 'tester'
$holder = New-Object IO.FileStream($script:log, [IO.FileMode]::Open, [IO.FileAccess]::Write, ([IO.FileShare]::ReadWrite))
try { $run = Invoke-Run $slot 'recompile-clean' $store } finally { $holder.Dispose() }
$state = Get-State $run
$steps = Get-Steps $state
Check 'a clean reload passes through Keep' ($run.ExitCode -eq 0 -and $state.result -eq 'pass') "exit=$($run.ExitCode) $($state.result)"
Check 'a held Editor.log is still read' ((@($steps | Where-Object { $_.name -eq 'recompile' })[0].status) -eq 'passed')
Check 'the release line is printed' (($run.Text -join "`n") -match 'orch queue release keep-clean -Result pass -Actor "tester"')
Check 'Keep leaves the patch applied' ((Test-Path (Join-Path $assets 'Tests\New\NewTests.cs')) -and -not (Test-Path (Join-Path $assets 'DeleteMe.txt')))
Check 'state.json has every step exactly once' ((@($steps | ForEach-Object { $_.name }) -join ',') -eq 'preflight,backup,apply,recompile,tests,hook,keep')
Check 'every step entry is final' (@($steps | Where-Object { -not $_.utc -or $_.status -notin @('passed','failed','skipped') }).Count -eq 0)
Check 'no state temp file is left behind' (-not (Test-Path (Join-Path $run.Data.runDir 'state.json.tmp')))
$rb = Invoke-Rollback $slot $store
$state = Get-State $rb
Check 'rollback of a kept run restores it' ($rb.ExitCode -eq 1 -and $state.rollback -eq 'complete') "exit=$($rb.ExitCode) $($state.rollback)"
Check 'rollback makes the repo byte-clean' ((Run-Git @('status', '--porcelain')).out.Trim() -eq '')
Check 'rollback removes the folder Apply created' ((-not (Test-Path (Join-Path $assets 'Tests\New'))) -and (Test-Path (Join-Path $assets 'Tests\Foo')))
Reset-Repo
$null = New-Item -ItemType Directory -Path (Join-Path $assets 'Tests\New') -Force
$slot = New-Slot 'keep-dir-existed' @{ id = 'keep-dir-existed' }
$store = New-Store 'keep-dir-existed' 'keep-dir-existed' 'tester'
$run = Invoke-Run $slot 'recompile-clean' $store
$rb = Invoke-Rollback $slot $store
Check 'rollback keeps a folder that existed before Apply' ($rb.ExitCode -eq 1 -and (Test-Path (Join-Path $assets 'Tests\New'))) "exit=$($rb.ExitCode)"

foreach ($case in @(
        @{ name = 'lock-busy'; mode = 'recompile-lock'; expect = 0; code = '' },
        @{ name = 'cs-error'; mode = 'recompile-cs'; expect = 1; code = 'compile-errors' },
        @{ name = 'csc-once'; mode = 'recompile-csc-once'; expect = 0; code = '' },
        @{ name = 'csc-twice'; mode = 'recompile-csc-twice'; expect = 1; code = 'csc-crash' },
        @{ name = 'no-reload'; mode = 'recompile-nomarkers'; expect = 1; code = 'no-reload' })) {
    Reset-Repo
    $slot = New-Slot $case.name @{ id = $case.name; reloadWaitSeconds = 1 }
    if ($case.name -ne 'no-reload') { $slot = New-Slot $case.name @{ id = $case.name } }
    $store = New-Store $case.name $case.name 'tester'
    $run = Invoke-Run $slot $case.mode $store
    $state = Get-State $run
    Check "$($case.name) exits $($case.expect)" ($run.ExitCode -eq $case.expect) "exit=$($run.ExitCode) $($state.result)"
    $recompileStep = @((Get-Steps $state) | Where-Object { $_.name -eq 'recompile' })[0]
    if ($case.code) { Check "$($case.name) fails $($case.code)" ($recompileStep.errorCode -eq $case.code) $recompileStep.errorCode }
    elseif ($case.name -eq 'csc-once') { Check 'a csc crash is retried once' ($recompileStep.detail -match 'attempts=2') $recompileStep.detail }
    if ($case.expect -eq 0) {
        Check "$($case.name) keeps the patch" (Test-Path (Join-Path $assets 'Tests\New\NewTests.cs'))
    } else {
        Check "$($case.name) rolls back" ($state.rollback -eq 'complete' -and (Run-Git @('status', '--porcelain')).out.Trim() -eq '')
    }
}

Write-Host '5: editmode tests'
foreach ($case in @(
        @{ name = 'tests-none'; mode = 'tests-none'; code = 'no-tests' },
        @{ name = 'tests-timeout'; mode = 'tests-timeout'; code = 'client-timeout' },
        @{ name = 'tests-fail'; mode = 'tests-fail'; code = 'tests-failed' })) {
    Reset-Repo
    $slot = New-Slot $case.name @{ id = $case.name; testFilter = 'Zombera.Tests.Foo.FooTests.Bar' }
    $store = New-Store $case.name $case.name 'tester'
    $run = Invoke-Run $slot $case.mode $store
    $state = Get-State $run
    $testStep = @((Get-Steps $state) | Where-Object { $_.name -eq 'tests' })[0]
    Check "$($case.name) fails $($case.code) and rolls back" ($run.ExitCode -eq 1 -and $testStep.errorCode -eq $case.code -and $state.rollback -eq 'complete') "exit=$($run.ExitCode) $($testStep.errorCode)"
}
$calls = @(Get-Content (Join-Path $fakeDir 'calls.txt'))
Check 'no test call uses the batch test verb' (@($calls | Where-Object { $_ -match '(^|\s)test(\s|$)' }).Count -eq 0)
Check 'tests are driven by run_tests' (@($calls | Where-Object { $_ -match 'run_tests' }).Count -gt 0)

Write-Host '6: hook'
$hookPass = Hook-Text 'hook-pass.ps1' 'param([string]$RunDir,[string]$Slot,[string]$Actor) [IO.File]::WriteAllText((Join-Path $RunDir "hook-ran.txt"), "$Slot|$Actor")'
Reset-Repo
$slot = New-Slot 'hook-pass' @{ id = 'hook-pass'; hook = $hookPass }
$store = New-Store 'hook-pass' 'hook-pass' 'tester'
$run = Invoke-Run $slot 'recompile-clean' $store
Check 'hook exit 0 passes' ($run.ExitCode -eq 0 -and (Test-Path (Join-Path $run.Data.runDir 'hook-ran.txt'))) "exit=$($run.ExitCode)"
$hookFail = Hook-Text 'hook-fail.ps1' 'exit 3'
Reset-Repo
$slot = New-Slot 'hook-fail' @{ id = 'hook-fail'; hook = $hookFail }
$store = New-Store 'hook-fail' 'hook-fail' 'tester'
$run = Invoke-Run $slot 'recompile-clean' $store
$state = Get-State $run
$hookStep = @((Get-Steps $state) | Where-Object { $_.name -eq 'hook' })[0]
Check 'hook exit 3 fails hook-exit and rolls back' ($run.ExitCode -eq 1 -and $hookStep.errorCode -eq 'hook-exit' -and $state.rollback -eq 'complete') "exit=$($run.ExitCode) $($hookStep.errorCode)"
$hookSleep = Hook-Text 'hook-sleep.ps1' 'param([string]$RunDir) [IO.File]::WriteAllText((Join-Path $RunDir "hook.pid"), [string]$PID); Start-Sleep -Seconds 20'
Reset-Repo
$slot = New-Slot 'hook-timeout' @{ id = 'hook-timeout'; hook = $hookSleep; hookTimeoutSec = 2 }
$store = New-Store 'hook-timeout' 'hook-timeout' 'tester'
$run = Invoke-Run $slot 'recompile-clean' $store
$state = Get-State $run
$hookStep = @((Get-Steps $state) | Where-Object { $_.name -eq 'hook' })[0]
$hookPid = 0
try { $hookPid = [int]([IO.File]::ReadAllText((Join-Path $run.Data.runDir 'hook.pid'))) } catch { }
$alive = $false
if ($hookPid -gt 0) { $alive = $null -ne (Get-Process -Id $hookPid -ErrorAction SilentlyContinue) }
Check 'a hook past its timeout is killed' ($run.ExitCode -eq 1 -and $hookStep.errorCode -eq 'hook-timeout' -and -not $alive) "exit=$($run.ExitCode) pid=$hookPid alive=$alive"

Write-Host '7: rollback does not lie'
Reset-Repo
$slot = New-Slot 'rollback-locked' @{ id = 'rollback-locked' }
$store = New-Store 'rollback-locked' 'rollback-locked' 'tester'
$run = Invoke-Run $slot 'recompile-clean' $store
$path = Join-Path $assets 'One.txt'
$lock = New-Object IO.FileStream($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::Read))
try { $rb = Invoke-Rollback $slot $store } finally { $lock.Dispose() }
$state = Get-State $rb
Check 'a locked restore is exit 2 and incomplete' ($rb.ExitCode -eq 2 -and $state.rollback -eq 'incomplete') "exit=$($rb.ExitCode) $($state.rollback)"
Reset-Repo
$slot = New-Slot 'rollback-changed' @{ id = 'rollback-changed' }
$store = New-Store 'rollback-changed' 'rollback-changed' 'tester'
$run = Invoke-Run $slot 'recompile-clean' $store
$backupFile = Join-Path (Join-Path $run.Data.runDir 'backup') 'Assets\One.txt'
[IO.File]::WriteAllText($backupFile, "tampered`n", (New-Object Text.UTF8Encoding($false)))
$rb = Invoke-Rollback $slot $store
$state = Get-State $rb
Check 'a changed backup is exit 2 and incomplete' ($rb.ExitCode -eq 2 -and $state.rollback -eq 'incomplete') "exit=$($rb.ExitCode) $($state.rollback)"
Reset-Repo

Remove-Item Env:ORCH_SLOT_FAKE_MODE -ErrorAction SilentlyContinue
Remove-Item Env:ORCH_REPO_ROOT -ErrorAction SilentlyContinue
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0

