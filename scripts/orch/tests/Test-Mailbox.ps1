<#
.SYNOPSIS
    Tests the DeepSeek mailbox: store, CLI, resume delivery, run-end delivery, limits, hub and bridge safety.

.DESCRIPTION
    Every state root is under A:\ZomberaTemp\orch-lab\test-state. Every DeepSeek launch uses
    fake-dsh.js through ORCH_MAIL_DSH_ENTRY, so no real run starts. A live run in a test is a
    test-owned PowerShell process; only its own PID tree is stopped. Exit 0 means all passed.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/orch/tests/Test-Mailbox.ps1
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('mailbox-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$bridge = Join-Path $labRoot 'scripts\agents\Invoke-DeepSeek.ps1'
$fakeDsh = Join-Path $labRoot 'scripts\agents\tests\fake-dsh.js'
$liveScript = Join-Path $root 'fake-live-run.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
if (-not (Test-Path function:Get-OrchMailProcessCreationIdentity)) {
    . (Join-Path $labRoot 'scripts\orch\OrchMailIdentity.ps1')
}
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
$script:decoy = $null

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Read-Text([string] $Path) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) }

function Write-Json([string] $Path, $Object) {
    Write-Text $Path ((ConvertTo-Json -InputObject $Object -Compress -Depth 10) + "`n")
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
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
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; sec = 0; exited = $exited }
}

function Invoke-Orch([string] $State, [string[]] $CliArgs, [hashtable] $Vars = @{}) {
    return Invoke-Host (@($orch) + $CliArgs + @('-StateRoot', $State)) $Vars
}

function Get-MailId($Result) {
    $line = @($Result.out -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 1)
    if ($line.Count -eq 0) { return '' }
    return $line[0].Trim()
}

function Send-Mail([string] $State, [string] $To, [string] $Text, [string] $From = 'user', [bool] $Urgent = $false, [string] $ReplyTo = '') {
    $a = @('msg', 'send', '-To', $To, '-Words', $Text)
    if ($From) { $a += @('-From', $From) }
    if ($Urgent) { $a += '-Urgent' }
    if ($ReplyTo) { $a += @('-ReplyTo', $ReplyTo) }
    return Invoke-Orch $State $a
}

function New-Session([string] $State, [string] $Address, [string] $SessionId, [string] $Lab, [string] $Work, [string] $RunDir, $LastExit) {
    $dir = Join-Path (Join-Path $State 'mail') $Address
    $null = New-Item -ItemType Directory -Path $dir -Force
    $record = [ordered]@{
        sessionId = $SessionId; labRoot = $Lab; workDir = $Work
        taskFile = (Join-Path $Work 'brief.md'); lastRunDir = $RunDir; lastExit = $LastExit; utc = (Get-Date).ToUniversalTime().ToString('o')
    }
    # A live run's session fallback must carry the bridge process's original identity.
    if ($null -eq $LastExit -and -not [string]::IsNullOrWhiteSpace($RunDir)) {
        $m = [regex]::Match([IO.Path]::GetFileName($RunDir.TrimEnd('\')), '^\d{8}-\d{6}-(\d+)$')
        if ($m.Success) {
            $lastPid = [int]$m.Groups[1].Value
            $record.lastPid = $lastPid
            $created = Get-OrchMailProcessCreationIdentity -Root $State -ProcessId $lastPid
            if (-not [string]::IsNullOrWhiteSpace($created)) { $record.lastPidCreated = $created }
        }
    }
    Write-Json (Join-Path $dir 'session.json') $record
}

function New-MailCase([string] $Name, [string] $Address = 'money-bounty') {
    $d = New-Case $Name
    $lab = Join-Path $d 'lab'; $work = Join-Path $lab 'work'
    $null = New-Item -ItemType Directory -Path $lab -Force
    $null = New-Item -ItemType Directory -Path $work -Force
    Write-Text (Join-Path $work 'brief.md') 'fake brief'
    $run = Join-Path $d 'run-dead'
    $null = New-Item -ItemType Directory -Path $run -Force
    Write-Text (Join-Path $run 'events.ndjson') '{"type":"status","phase":"turn_start"}' + "`n"
    Write-Text (Join-Path $run 'summary.txt') "elapsed: 1s`nexit: 0`n"
    New-Session $d $Address 'session-recorded' $lab $work $run 0
    return [pscustomobject]@{ Root = $d; Lab = $lab; Work = $work; Run = $run; Address = $Address }
}

function Get-Launches([string] $CaseRoot) {
    $f = Join-Path $CaseRoot 'launches.txt'
    if (-not (Test-Path $f)) { return 0 }
    return [int](Read-Text $f)
}

function Get-Count([string] $Path) {
    if (-not [IO.Directory]::Exists($Path)) { return 0 }
    return @(Get-ChildItem -LiteralPath $Path -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
}

function Wait-File([string] $Path, [int] $Tries = 50) {
    for ($i = 0; $i -lt $Tries -and -not (Test-Path -LiteralPath $Path); $i++) { Start-Sleep -Milliseconds 100 }
    return (Test-Path -LiteralPath $Path)
}

function Start-LiveRun([string] $CaseRoot, [string] $Address, [bool] $WithChild = $false) {
    Write-Text $liveScript @'
param([string] $ChildPidFile, [string] $Marker, [int] $Seconds)
if ($ChildPidFile) {
    $c = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 120' -PassThru -WindowStyle Hidden
    Set-Content -LiteralPath $ChildPidFile -Value $c.Id
}
Start-Sleep -Seconds $Seconds
'@
    $childFile = Join-Path $CaseRoot 'live-child.pid'
    $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $liveScript, '-Marker', 'Invoke-DeepSeek', '-Seconds', '120')
    if ($WithChild) { $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $liveScript, '-ChildPidFile', $childFile, '-Marker', 'Invoke-DeepSeek', '-Seconds', '120') }
    $parent = Start-Process -FilePath $psExe -ArgumentList $a -PassThru -WindowStyle Hidden
    $childId = 0
    if ($WithChild -and (Wait-File $childFile)) { $childId = [int](Read-Text $childFile) }
    $run = Join-Path $CaseRoot ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $parent.Id)
    $null = New-Item -ItemType Directory -Path $run -Force
    Write-Text (Join-Path $run 'events.ndjson') '{"type":"status","phase":"turn_start"}' + "`n"
    $runInfo = Join-Path $CaseRoot 'run-dead'
    $null = New-Item -ItemType Directory -Path $runInfo -Force
    $lab = Join-Path $CaseRoot 'lab'
    New-Session $CaseRoot $Address 'session-recorded' $lab (Join-Path $lab 'work') $run $null
    return [pscustomobject]@{ Parent = $parent; ChildId = $childId; Run = $run }
}

function Stop-OwnTree($Run) {
    if ($null -eq $Run) { return }
    if ($Run.ChildId -gt 0) { Stop-Process -Id $Run.ChildId -Force -ErrorAction SilentlyContinue }
    if ($null -ne $Run.Parent -and -not $Run.Parent.HasExited) { Stop-Process -Id $Run.Parent.Id -Force -ErrorAction SilentlyContinue }
}

function Test-Alive([int] $Id) { return [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }

# --- cases ------------------------------------------------------------------------

function Test-RoundTrip {
    Write-Host 'round trip: special text is byte-exact; list and read see it'
    $d = New-Case 'roundtrip'
    $text = "double `" quote; single ' apostrophe; dollar `$x; backtick ``tick; café 日本語"
    $file = Join-Path $d 'words.txt'
    Write-Text $file $text
    $r = Invoke-Orch $d @('msg', 'send', '-To', 'money-bounty', '-WordsFile', $file, '-From', 'vfx')
    Check 'send exits 0 and prints one id' ($r.exit -eq 0 -and (Get-MailId $r)) "exit=$($r.exit) $($r.err)"
    $id = Get-MailId $r
    $list = Invoke-Orch $d @('msg', 'list')
    Check 'list shows one pending for the address' ($list.exit -eq 0 -and $list.out -match 'money-bounty\s+pending=1') $list.out
    $read = Invoke-Orch $d @('msg', 'read', '-Id', $id)
    $msg = $null
    try { $msg = ConvertFrom-Json -InputObject $read.out -ErrorAction Stop } catch { }
    Check 'read returns the same text exactly' ($null -ne $msg -and [string]$msg.text -ceq $text) "read=$($read.out)"
    $plain = Send-Mail $d 'vfx' 'plain words' 'user'
    Check '-Words also sends and is pending' ($plain.exit -eq 0 -and (Get-MailId $plain) -ne $id)
    $bad = Invoke-Orch $d @('msg', 'send', '-To', 'vfx')
    Check 'neither -Words nor -WordsFile is a usage error naming both' ($bad.exit -eq 3 -and (($bad.out + $bad.err) -match '-WordsFile')) "exit=$($bad.exit) $($bad.err)"
    $both = Invoke-Orch $d @('msg', 'send', '-To', 'vfx', '-Words', 'x', '-WordsFile', $file)
    Check 'both -Words and -WordsFile is refused' ($both.exit -eq 3 -and (($both.out + $both.err) -match 'exactly one')) "exit=$($both.exit) $($both.err)"
    $big = Send-Mail $d 'vfx' ('x' * 17000)
    Check 'text over 16 KB is refused with the limit' ($big.exit -eq 3 -and (($big.out + $big.err) -match '16384')) "exit=$($big.exit) $($big.err)"
}

function Test-Corrupt {
    Write-Host 'corrupt files: zero-byte and truncated messages move to failed with a reason'
    $d = New-Case 'corrupt'
    $ok = Send-Mail $d 'vfx' 'still readable' 'user'
    $inbox = Join-Path (Join-Path $d 'mail\vfx') 'inbox'
    Write-Text (Join-Path $inbox 'zero.json') ''
    Write-Text (Join-Path $inbox 'truncated.json') '{"id":"truncated"'
    $list = Invoke-Orch $d @('msg', 'list')
    Check 'list still works' ($list.exit -eq 0) "exit=$($list.exit) $($list.err)"
    $failed = Join-Path (Join-Path $d 'mail\vfx') 'failed'
    Check 'zero-byte file is in failed' (Test-Path (Join-Path $failed 'zero.json'))
    Check 'truncated file is in failed' (Test-Path (Join-Path $failed 'truncated.json'))
    $reason = ''
    try { $reason = Read-Text (Join-Path $failed 'zero.json') } catch { }
    Check 'failed record says why' ($reason -match '(?i)reason') $reason
    $read = Invoke-Orch $d @('msg', 'read', '-Id', (Get-MailId $ok))
    Check 'the good message still reads' ($read.exit -eq 0 -and $read.out -match 'still readable')
}

function Test-ConcurrentSenders {
    Write-Host 'two senders at once: both land, ids unique, order stable'
    $d = New-Case 'concurrent'
    $h1 = Start-HostForTest (Send-MailArgs $d 'vfx' 'first') @{}
    $h2 = Start-HostForTest (Send-MailArgs $d 'vfx' 'second') @{}
    $r1 = Wait-HostForTest $h1 120
    $r2 = Wait-HostForTest $h2 120
    $ids = @((Get-MailId $r1), (Get-MailId $r2))
    Check 'both senders exit 0 with ids' ($r1.exit -eq 0 -and $r2.exit -eq 0 -and $ids[0] -and $ids[1]) "$($r1.err) $($r2.err)"
    Check 'ids are unique' ($ids[0] -ne $ids[1]) ($ids -join ',')
    $list = Invoke-Orch $d @('msg', 'list', '-To', 'vfx')
    Check 'list says two pending' ($list.out -match 'pending=2') $list.out
    $id1 = Invoke-Orch $d @('msg', 'read', '-Id', $ids[0])
    $id2 = Invoke-Orch $d @('msg', 'read', '-Id', $ids[1])
    Check 'both messages read by their ids' ($id1.exit -eq 0 -and $id2.exit -eq 0)
}

function Send-MailArgs([string] $State, [string] $To, [string] $Text) {
    return @($orch, 'msg', 'send', '-To', $To, '-Words', $Text, '-StateRoot', $State)
}

function Start-HostForTest([string[]] $HostArgs, [hashtable] $Vars) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi; $null = $p.Start(); $p.StandardInput.Close()
    return [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync() }
}

function Wait-HostForTest($H, [int] $Sec) {
    $exited = $H.Process.WaitForExit($Sec * 1000)
    $o = ''; $e = ''
    try { if ($H.Out.Wait(5000)) { $o = $H.Out.Result } } catch { }
    try { if ($H.Err.Wait(5000)) { $e = $H.Err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($H.Process.HasExited) { $H.Process.ExitCode } else { -999 }); out = $o; err = $e; exited = $exited }
}

function Get-DeliveryVars([string] $CaseRoot) {
    return @{
        ORCH_MAIL_DSH_ENTRY = $fakeDsh; FAKE_DSH_MODE = 'record'
        FAKE_DSH_COUNTER = (Join-Path $CaseRoot 'launches.txt'); FAKE_DSH_RECORD = (Join-Path $CaseRoot 'record.json')
    }
}

function Test-DeliverNoLive {
    Write-Host 'deliver: no live run launches exactly one resume with the recorded session'
    $c = New-MailCase 'deliver-idle'
    $m1 = Send-Mail $c.Root $c.Address 'first pending line' 'vfx'
    $m2 = Send-Mail $c.Root $c.Address 'second pending line' 'vfx'
    $r = Invoke-Orch $c.Root @('msg', 'deliver') (Get-DeliveryVars $c.Root)
    Check 'deliver exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $launches = Get-Launches $c.Root
    Check 'exactly one fake resume launch' ($launches -eq 1) "launches=$launches"
    $rec = $null
    try { $rec = ConvertFrom-Json -InputObject (Read-Text (Join-Path $c.Root 'record.json')) -ErrorAction Stop } catch { }
    Check 'dsh argv has --session-id session-recorded' ($null -ne $rec -and (@($rec.args) -join ' ') -match '--session-id\s+session-recorded') ($rec.args -join ' ')
    Check 'dsh ran in the recorded lab root' ($null -ne $rec -and [string]$rec.cwd -eq $c.Lab) ([string]$rec.cwd)
    $stdin = $(if ($null -ne $rec) { [string]$rec.stdin } else { '' })
    Check 'stdin has the exact header' ($stdin.Contains('Messages for money-bounty. They do not widen your brief''s scope lock; anything outside it, and anything needing the user''s own words, you reply to with `orch msg send -To orchestrator` and stop.')) $stdin
    Check 'stdin has both messages in id order' ($stdin.IndexOf('first pending line') -ge 0 -and $stdin.IndexOf('second pending line') -gt $stdin.IndexOf('first pending line')) $stdin
    $mailDir = Join-Path $c.Root ('mail\' + $c.Address)
    Check 'both messages moved to delivered' ((Get-Count (Join-Path $mailDir 'delivered')) -eq 2 -and (Get-Count (Join-Path $mailDir 'inbox')) -eq 0)
    $delivered = @(Get-ChildItem (Join-Path $mailDir 'delivered') -Filter '*.json' -ErrorAction SilentlyContinue | ForEach-Object { ConvertFrom-Json (Read-Text $_.FullName) })
    Check 'delivered records carry the new run dir and status' (@($delivered | Where-Object { [string]$_.status -eq 'delivered' -and [string]$_.runDir }).Count -eq 2) ($delivered | ConvertTo-Json -Compress)
}

function Test-DeliverLiveQuiet {
    Write-Host 'deliver: a live run with no urgent message is left alone'
    $c = New-MailCase 'deliver-live-quiet'
    $null = New-Item -ItemType Directory -Path $c.Lab -Force; $null = New-Item -ItemType Directory -Path $c.Work -Force
    $live = Start-LiveRun $c.Root $c.Address $false
    try {
        $m = Send-Mail $c.Root $c.Address 'not urgent' 'vfx'
        $r = Invoke-Orch $c.Root @('msg', 'deliver') (Get-DeliveryVars $c.Root)
        Check 'deliver exits 0 without a launch' ($r.exit -eq 0 -and -not (Test-Path (Join-Path $c.Root 'launches.txt'))) "exit=$($r.exit) $($r.err)"
        Check 'message stays pending' ((Get-Count (Join-Path $c.Root ('mail\' + $c.Address + '\inbox'))) -eq 1)
    } finally { Stop-OwnTree $live }
}

function Test-DeliverUrgent {
    Write-Host 'deliver: an urgent message stops only the run tree, then resumes'
    $c = New-MailCase 'deliver-urgent'
    $null = New-Item -ItemType Directory -Path $c.Lab -Force; $null = New-Item -ItemType Directory -Path $c.Work -Force
    $live = Start-LiveRun $c.Root $c.Address $true
    $sibling = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-Command', 'Start-Sleep -Seconds 120') -PassThru -WindowStyle Hidden
    try {
        $null = Send-Mail $c.Root $c.Address 'urgent now' 'user' $true
        $r = Invoke-Orch $c.Root @('msg', 'deliver') (Get-DeliveryVars $c.Root)
        Start-Sleep -Milliseconds 500
        Check 'the run and its child are stopped' (-not (Test-Alive $live.Parent.Id) -and ($live.ChildId -eq 0 -or -not (Test-Alive $live.ChildId))) "parent=$($live.Parent.Id) child=$($live.ChildId)"
        Check 'the sibling is not stopped' (Test-Alive $sibling.Id) "sibling=$($sibling.Id)"
        Check 'deliver launched one resume' ((Get-Launches $c.Root) -eq 1) $r.err
        Check 'stopped-for-urgent is recorded in the run dir' (Test-Path (Join-Path $live.Run 'stopped-for-urgent.txt'))
    } finally {
        Stop-OwnTree $live
        Stop-Process -Id $sibling.Id -Force -ErrorAction SilentlyContinue
    }
}

function Test-RunEndDelivery {
    Write-Host 'run end: a pending message triggers one automatic resume'
    $c = New-MailCase 'run-end'
    $null = Send-Mail $c.Root $c.Address 'waiting at run end' 'vfx'
    $vars = Get-DeliveryVars $c.Root
    $r = Invoke-Host @($bridge, '-TaskFile', (Join-Path $c.Work 'brief.md'), '-WorkDir', $c.Work, '-LabRoot', $c.Lab, '-StateRoot', $c.Root, '-Address', $c.Address, '-DshEntry', $fakeDsh, '-ResultJson') $vars
    Check 'addressed bridge exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $launches = Get-Launches $c.Root
    Check 'two launches: the run and its one resume' ($launches -eq 2) "launches=$launches"
    $session = $null
    try { $session = ConvertFrom-Json (Read-Text (Join-Path $c.Root ('mail\' + $c.Address + '\session.json'))) } catch { }
    Check 'session.json is recorded on finish' ($null -ne $session -and [string]$session.sessionId -eq 'session-fake' -and [int]$session.lastExit -eq 0) ($session | ConvertTo-Json -Compress)
    Check 'the message ends delivered' ((Get-Count (Join-Path $c.Root ('mail\' + $c.Address + '\delivered'))) -eq 1)
}

function Test-ResumeLimit {
    Write-Host 'resume limit: the sixth automatic resume is refused and logged'
    $c = New-MailCase 'resume-limit'
    $null = Send-Mail $c.Root $c.Address 'automatic only' 'vfx'
    Write-Json (Join-Path $c.Root ('mail\' + $c.Address + '\resume.json')) ([ordered]@{ consecutive = 5; utc = (Get-Date).ToUniversalTime().ToString('o') })
    $r = Invoke-Orch $c.Root @('msg', 'deliver') (Get-DeliveryVars $c.Root)
    Check 'deliver exits 0 and launches nothing' ($r.exit -eq 0 -and -not (Test-Path (Join-Path $c.Root 'launches.txt'))) "exit=$($r.exit) $($r.err)"
    Check 'the message stays pending' ((Get-Count (Join-Path $c.Root ('mail\' + $c.Address + '\inbox'))) -eq 1)
    $log = Join-Path $c.Root ('mail\' + $c.Address + '\resume-limit.log')
    Check 'resume-limit is logged' ((Test-Path $log) -and (Read-Text $log) -match 'resume-limit')
    $events = Join-Path $c.Root 'events.jsonl'
    Check 'resume-limit appears in events.jsonl' ((Test-Path $events) -and (Read-Text $events) -match 'resume-limit')
}

function Test-NoSession {
    Write-Host 'no session: pending stays, reported no session, exit 0'
    $d = New-Case 'no-session'
    $null = Send-Mail $d 'vfx' 'orphan message' 'user'
    $r = Invoke-Orch $d @('msg', 'deliver') (Get-DeliveryVars $d)
    Check 'exit 0 and says no session' ($r.exit -eq 0 -and $r.out -match 'no session') "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'message remains pending' ((Get-Count (Join-Path $d 'mail\vfx\inbox')) -eq 1)
    Check 'nothing launched' (-not (Test-Path (Join-Path $d 'launches.txt')))
}

function Test-NoAddressUnchanged {
    Write-Host 'no -Address: no mailbox files, and the bridge still has the old output shape'
    $d = New-Case 'no-address'
    $work = Join-Path $d 'work'; $null = New-Item -ItemType Directory -Path $work -Force
    Write-Text (Join-Path $work 'brief.md') 'fake brief'
    $hasAddress = (Get-Command $bridge).Parameters.ContainsKey('Address')
    Check 'the bridge exposes -Address (this is the new seam)' $hasAddress
    $vars = @{ FAKE_DSH_MODE = 'healthy'; FAKE_DSH_COUNTER = (Join-Path $d 'launches.txt') }
    $r = Invoke-Host @($bridge, '-TaskFile', (Join-Path $work 'brief.md'), '-WorkDir', $work, '-Live', '-StateRoot', (Join-Path $d 'orch-root'), '-ResultJson', '-DshEntry', $fakeDsh) $vars
    $rec = $null
    try { $rec = (($r.out -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1) | ConvertFrom-Json) } catch { }
    Check 'the old record fields are unchanged' ($r.exit -eq 0 -and $null -ne $rec -and $rec.final -eq 'fake answer' -and $rec.sessionId -eq 'session-fake' -and $rec.toolCalls -eq 1 -and $rec.exitCode -eq 0) "$($r.err)"
    Check 'no mail directory was written' ((-not (Test-Path (Join-Path $d 'mail'))) -and (-not (Test-Path (Join-Path $d 'orch-root\mail'))))
}

function Test-Orchestrator {
    Write-Host 'orchestrator: never auto-delivered, but listed'
    $c = New-MailCase 'orchestrator' 'orchestrator'
    $null = Send-Mail $c.Root 'orchestrator' 'for GrandPlan only' 'vfx' $true
    $r = Invoke-Orch $c.Root @('msg', 'deliver') (Get-DeliveryVars $c.Root)
    Check 'deliver exits 0 and does not launch' ($r.exit -eq 0 -and -not (Test-Path (Join-Path $c.Root 'launches.txt'))) "exit=$($r.exit) $($r.err)"
    Check 'orchestrator message stays pending' ((Get-Count (Join-Path $c.Root 'mail\orchestrator\inbox')) -eq 1)
    $list = Invoke-Orch $c.Root @('msg', 'list', '-To', 'orchestrator')
    Check 'list -To orchestrator still shows it' ($list.exit -eq 0 -and $list.out -match 'pending=1') $list.out
}

function Test-Hub {
    Write-Host 'hub: pill count, tile total, urgent title, and no message body in HTML'
    $d = New-Case 'hub'
    $c = New-MailCase 'hub-mail' 'vfx'
    $null = Send-Mail $c.Root 'vfx' 'SECRET MAIL BODY ONE' 'user' $true
    $null = Send-Mail $c.Root 'vfx' 'SECRET MAIL BODY TWO' 'user' $false
    $live = Start-LiveRun $c.Root 'vfx' $false
    $bridgeRoot = Join-Path $d 'bridge'
    $null = New-Item -ItemType Directory -Path $bridgeRoot -Force
    $runName = Split-Path $live.Run -Leaf
    $runDir = Join-Path $bridgeRoot $runName
    $null = New-Item -ItemType Directory -Path $runDir -Force
    Write-Text (Join-Path $runDir 'task.txt') "# Mail hub run`nbody`n"
    Write-Text (Join-Path $runDir 'events.ndjson') '{"type":"status","phase":"turn_start"}' + "`n"
    Write-Text (Join-Path $runDir 'address.txt') 'vfx'
    $vars = @{
        ORCH_TEST_USAGE_BRIDGE_ROOTS = $bridgeRoot; ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $d 'claude')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $d 'last-job.txt'); ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    }
    try {
        $r = Invoke-Orch $c.Root @('usage', '-Html') $vars
        $path = Join-Path $c.Root 'usage\index.html'
        $html = $(if (Test-Path $path) { Read-Text $path } else { '' })
        Check 'usage -Html exits 0' ($r.exit -eq 0 -and $html) "exit=$($r.exit) $($r.err)"
        Check 'the DeepSeek running row shows 2 waiting, title 1 urgent' ($html -match 'class="pill mail"[^>]*title="1 urgent"[^>]*>2 waiting</span>') $html
        Check 'the Mail waiting tile has the total' ($html -match 'id="tile-mail".*?<div class="big">2</div>') $html
        Check 'the orchestrator count is on the tile' ($html -match '0 for orchestrator')
        Check 'no message body appears in the HTML' (-not $html.Contains('SECRET MAIL BODY'))
    } finally { Stop-OwnTree $live }
}

function Test-BridgeSafety {
    Write-Host 'bridge safety: orch msg send passes, existing editor calls still trip'
    function Write-Trace([string] $m) { }
    . (Join-Path $labRoot 'scripts\agents\SlotRules.ps1')
    $slot = New-SlotGuard $false $false
    Test-SlotCommand $slot 'powershell -NoProfile -File A:\Zombera\scripts\orch\orch.ps1 msg send -To orchestrator -Words "hello"'
    $sent = Send-Mail (New-Case 'bridge-safety') 'orchestrator' 'hello' 'vfx'
    Check 'orch msg send from inside a run works and does not trip' ($sent.exit -eq 0 -and -not $slot.tripped) "exit=$($sent.exit) rule=$($slot.rule)"
    $trip = @('unity command eval "return 1;" --project-path A:\Zombera', '& "A:\Zombera\scripts\Run-UnityJob.ps1" -EvalFile x.cs', 'blender --background a.blend')
    foreach ($cmd in $trip) {
        $s = New-SlotGuard $false $false
        Test-SlotCommand $s $cmd
        Check "still trips: $cmd" ($s.tripped) $s.rule
    }
}

function Test-OrchestratorBridgeRun {
    Write-Host 'orchestrator bridge: -Address orchestrator registers, finishes and writes session.json'
    $c = New-MailCase 'orchestrator-bridge' 'orchestrator'
    $sessionPath = Join-Path $c.Root 'mail\orchestrator\session.json'
    Remove-Item -LiteralPath $sessionPath -Force
    $null = Send-Mail $c.Root 'orchestrator' 'router mail stays here' 'vfx' $true
    $vars = @{ FAKE_DSH_MODE = 'healthy'; FAKE_DSH_COUNTER = (Join-Path $c.Root 'launches.txt') }
    $r = Invoke-Host @($bridge, '-TaskFile', (Join-Path $c.Work 'brief.md'), '-WorkDir', $c.Work,
        '-LabRoot', $c.Lab, '-StateRoot', $c.Root, '-Address', 'orchestrator', '-DshEntry', $fakeDsh, '-ResultJson') $vars
    $session = $null
    try { $session = ConvertFrom-Json (Read-Text $sessionPath) } catch { }
    Check 'a bridge run with -Address orchestrator completes' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'the bridge writes mail\orchestrator\session.json' ($null -ne $session -and
        [string]$session.sessionId -eq 'session-fake' -and [int]$session.lastExit -eq 0) ($session | ConvertTo-Json -Compress)
    Check 'orchestrator mail is still never auto-delivered' (
        (Get-Count (Join-Path $c.Root 'mail\orchestrator\inbox')) -eq 1 -and (Get-Launches $c.Root) -eq 1)
    MustDetect 'the router session can be created through the bridge' ($r.exit -eq 0 -and $null -ne $session)
}

# --- run --------------------------------------------------------------------------
$cases = 'Test-RoundTrip', 'Test-Corrupt', 'Test-ConcurrentSenders', 'Test-DeliverNoLive', 'Test-DeliverLiveQuiet',
    'Test-DeliverUrgent', 'Test-RunEndDelivery', 'Test-ResumeLimit', 'Test-NoSession', 'Test-NoAddressUnchanged',
    'Test-Orchestrator', 'Test-OrchestratorBridgeRun', 'Test-Hub', 'Test-BridgeSafety'
try {
    foreach ($name in $cases) {
        if ($Only -and $name -notlike "*$Only*") { continue }
        & $name
    }
} finally {
    if ($null -ne $script:decoy) { Stop-Process -Id $script:decoy.Id -Force -ErrorAction SilentlyContinue }
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed, $script:mustDetects must-detects. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
exit 0
