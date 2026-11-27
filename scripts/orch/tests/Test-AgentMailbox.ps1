<#
.SYNOPSIS
    Tests the T23a agent mailbox contract: agent sender identity, the agent write guard,
    per-thread caps/decisions, --thread parsing and the read-only thread/roster commands.

.DESCRIPTION
    Every state root is under test-state\agent-mailbox-<stamp>. The new and old code are
    each loaded once in a child PowerShell host and driven through Invoke-OrchDispatch; the
    real CLI entry is exercised for the --thread/positional send. No bridge is launched.
    Exit 0 means every Check and MustDetect passed.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/orch/tests/Test-AgentMailbox.ps1
#>
[CmdletBinding()]
param()
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$ErrorActionPreference = 'Stop'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID
$root = Join-Path $testBase ('agent-mailbox-' + $stamp)
$null = New-Item -ItemType Directory -Path $root -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$oldRoot = Join-Path $labRoot 'test-state\before-t23a'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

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
function Start-Host([string[]] $HostArgs, [hashtable] $Vars = @{}) {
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
    return [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync() }
}
function Wait-Host($H, [int] $LimitSec = 120) {
    $exited = $H.Process.WaitForExit($LimitSec * 1000)
    if (-not $exited) { Stop-Process -Id $H.Process.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($H.Out.Wait(5000)) { $stdout = $H.Out.Result } } catch { }
    try { if ($H.Err.Wait(5000)) { $stderr = $H.Err.Result } } catch { }
    $code = -999; if ($H.Process.HasExited) { $code = $H.Process.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    return Wait-Host (Start-Host $HostArgs $Vars) $LimitSec
}
function Get-LastJson([string] $Text) {
    $lines = @($Text -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last 1)
    if ($lines.Count -eq 0) { return $null }
    try { return ($lines[0] | ConvertFrom-Json) } catch { return $null }
}

$harnessPath = Join-Path $root 'mail-harness.ps1'
$harness = @'
param([string] $LabRoot, [string] $OldRoot, [string] $Root, [switch] $Old)
$ErrorActionPreference = 'Stop'
$orchDir = if ($Old) { Join-Path $OldRoot 'scripts\orch' } else { Join-Path $LabRoot 'scripts\orch' }
. (Join-Path $orchDir 'OrchStore.ps1')
. (Join-Path $orchDir 'OrchCommands.ps1')
if ($Old) {
    . (Join-Path $orchDir 'OrchDispatch.ps1')
    . (Join-Path $orchDir 'OrchMailCommand.ps1')
} else {
    . (Join-Path $orchDir 'OrchAgents.ps1')
    . (Join-Path $orchDir 'OrchMailThreads.ps1')
    . (Join-Path $orchDir 'OrchMailCommand.ps1')
    . (Join-Path $orchDir 'OrchDispatch.ps1')
}
$utf8 = New-Object Text.UTF8Encoding($false)
function Invoke-Case {
    param([string] $Noun, [string] $Verb, [string[]] $Tokens, [string] $State, [string] $Actor = '')
    try {
        $r = Invoke-OrchDispatch -Noun $Noun -Verb $Verb -Tokens $Tokens -Actor $Actor -Root $State -Explicit $true
        return [pscustomobject]@{ Code = 0; Text = [string]$r.Text; Data = $r.Data }
    } catch {
        $ex = $_.Exception; $code = 1
        while ($null -ne $ex) {
            if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit']; break }
            $ex = $ex.InnerException
        }
        return [pscustomobject]@{ Code = $code; Text = ''; Data = $null; Error = $_.Exception.Message }
    }
}
function Get-Events([string] $State) {
    $path = Join-Path $State 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $out = @()
    foreach ($line in @(Get-Content -LiteralPath $path -ErrorAction SilentlyContinue)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $out += ($line | ConvertFrom-Json) } catch { }
    }
    return @($out)
}
function Get-Message([string] $State, [string] $Address) {
    $dir = Join-Path $State ('mail\' + $Address + '\inbox')
    if (-not [IO.Directory]::Exists($dir)) { return $null }
    $file = @(Get-ChildItem -LiteralPath $dir -Filter '*.json' -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1)
    if ($file.Count -eq 0) { return $null }
    try { return (Get-Content -LiteralPath $file[0].FullName -Raw | ConvertFrom-Json) } catch { return $null }
}
function Get-Thread([string] $State, [string] $Thread) {
    $path = Join-Path $State ('threads\' + $Thread + '.json')
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json) } catch { return $null }
}
function Get-Open([string] $State, [string] $Id) {
    $ev = @(Get-Events $State)
    $added = @($ev | Where-Object { [string]$_.cmd -eq 'decide.add' -and [string]$_.id -eq $Id }).Count
    $answered = @($ev | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq $Id }).Count
    return ($added -gt 0 -and $answered -eq 0)
}
function New-State([string] $Name, [int] $TurnCap = 20, [int] $TokenCap = 200000) {
    $dir = Join-Path $Root $Name
    $agents = Join-Path $dir 'agents'
    if (-not [IO.Directory]::Exists($agents)) { $null = [IO.Directory]::CreateDirectory($agents) }
    $roster = [ordered]@{
        version = 1; thread = 't1'
        agents = @(
            [ordered]@{ address = 'coder-a'; role = 'r'; kind = 'agent'; lab = '' },
            [ordered]@{ address = 'coder-b'; role = 'r'; kind = 'agent'; lab = '' })
        claude = @([ordered]@{ address = 'orch-chatbar'; role = 'c'; kind = 'claude' })
    }
    [IO.File]::WriteAllText((Join-Path $agents 'roster.json'), ((ConvertTo-Json -InputObject $roster -Depth 8) + "`n"), $utf8)
    $caps = [ordered]@{ turnCap = $TurnCap; tokenCap = $TokenCap }
    [IO.File]::WriteAllText((Join-Path $dir 'threads.json'), ((ConvertTo-Json -InputObject $caps -Compress) + "`n"), $utf8)
    return $dir
}
$facts = @{}
if (-not $Old) {
    $c1 = New-State 'new-c1'
    $r = Invoke-Case 'msg' 'send' @('-To', 'orchestrator', '--thread', 't1', '-Words', 'yes d1') $c1 'coder-a'
    $m = Get-Message $c1 'orchestrator'
    $e = @(Get-Events $c1 | Where-Object { [string]$_.cmd -eq 'mail.sent' } | Select-Object -Last 1)
    $facts['n1'] = @{ code = $r.Code; from = [string]$m.from; eventActor = [string]$e.actor; eventFrom = [string]$e.from }

    $c2 = New-State 'new-c2'
    $r = Invoke-Case 'user' 'say' @('-Words', 'yes d1', '-Chat', 'x') $c2 'coder-a'
    $ev = @(Get-Events $c2)
    $facts['n2'] = @{ code = $r.Code; userSayCount = @($ev | Where-Object { [string]$_.cmd -eq 'user.say' }).Count }

    $c3 = New-State 'new-c3'
    $add = Invoke-Case 'decide' 'add' @('d1', '-Question', 'Proceed?') $c3 'user'
    $say = Invoke-Case 'user' 'say' @('-Words', 'yes d1', '-Chat', 'x') $c3 'user'
    $seq = 0
    foreach ($ev in @(Get-Events $c3)) { if ([string]$ev.cmd -eq 'user.say') { $seq = [int]$ev.seq } }
    $answer = Invoke-Case 'decide' 'answer' @('d1', '-UserSeq', [string]$seq) $c3 'coder-a'
    $ev = @(Get-Events $c3)
    $answered = @($ev | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq 'd1' }).Count
    $facts['n3'] = @{ add = $add.Code; say = $say.Code; seq = $seq; answer = $answer.Code; answerCount = $answered; open = (Get-Open $c3 'd1') }

    $r = Invoke-Case 'msg' 'send' @('-To', 'orchestrator', '--thread', 't1', '-Words', 'yes d1') $c3 'coder-a'
    $m = Get-Message $c3 'orchestrator'
    $ev = @(Get-Events $c3)
    $answered = @($ev | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq 'd1' }).Count
    $facts['n4'] = @{ code = $r.Code; from = [string]$m.from; open = (Get-Open $c3 'd1'); answerCount = $answered }

    $c5 = New-State 'new-c5' 4 50
    $exits = @()
    for ($i = 0; $i -lt 5; $i++) {
        $actor = @('coder-a', 'coder-b')[$i % 2]
        $r = Invoke-Case 'msg' 'send' @('-To', 'orchestrator', '--thread', 't1', '-Words', ('m' + $i)) $c5 $actor
        $exits += [int]$r.Code
    }
    $t = Get-Thread $c5 't1'
    $ev = @(Get-Events $c5)
    $closed = @($ev | Where-Object { [string]$_.cmd -eq 'thread.closed' -and [string]$_.thread -eq 't1' }).Count
    $facts['n5'] = @{ exits = @($exits); turns = [int]$t.turns; closed = [bool]$t.closed; reason = [string]$t.closedReason; decision = [string]$t.decisionId; closedEvent = $closed; decisionOpen = (Get-Open $c5 'thread-t1') }

    $c6 = New-State 'new-c6' 20 50
    $r = Invoke-Case 'msg' 'send' @('-To', 'orchestrator', '--thread', 'tok', '-Words', ('x' * 400)) $c6 'coder-a'
    $t = Get-Thread $c6 'tok'
    $facts['n6'] = @{ code = $r.Code; closed = [bool]$t.closed; reason = [string]$t.closedReason; decision = [string]$t.decisionId; decisionOpen = (Get-Open $c6 'thread-tok') }

    $click = Invoke-Case 'user' 'click' @('-Words', 'yes') $c3 'coder-a'
    $hold = Invoke-Case 'hold' 'clear' @('bridge-launch') $c3 'coder-a'
    $facts['nX'] = @{ click = $click.Code; hold = $hold.Code }

    $null = New-State 'new-c7'
    $al = Invoke-Case 'agents' 'list' @() $c5 ''
    $facts['n8'] = @{ code = $al.Code; text = $al.Text }
    $tl = Invoke-Case 'thread' 'list' @() $c5 ''
    $ts = Invoke-Case 'thread' 'show' @('t1') $c5 ''
    $facts['n9'] = @{ list = $tl.Code; listText = $tl.Text; show = $ts.Code; showText = $ts.Text }
} else {
    $o1 = New-State 'old-c1'
    $r = Invoke-Case 'msg' 'send' @('-To', 'orchestrator', '-Words', 'yes d1') $o1 'coder-a'
    $m = Get-Message $o1 'orchestrator'
    $e = @(Get-Events $o1 | Where-Object { [string]$_.cmd -eq 'mail.sent' } | Select-Object -Last 1)
    $facts['o1'] = @{ code = $r.Code; from = [string]$m.from; eventFrom = [string]$e.from }

    $o2 = New-State 'old-c2'
    $r = Invoke-Case 'user' 'say' @('-Words', 'yes d1', '-Chat', 'x') $o2 'coder-a'
    $ev = @(Get-Events $o2)
    $sayEvent = @($ev | Where-Object { [string]$_.cmd -eq 'user.say' } | Select-Object -Last 1)
    $facts['o2'] = @{ code = $r.Code; userSayCount = @($ev | Where-Object { [string]$_.cmd -eq 'user.say' }).Count; actor = [string]$sayEvent.actor }

    $o3 = New-State 'old-c3'
    $add = Invoke-Case 'decide' 'add' @('d1', '-Question', 'Proceed?') $o3 'user'
    $say = Invoke-Case 'user' 'say' @('-Words', 'yes d1', '-Chat', 'x') $o3 'user'
    $seq = 0
    foreach ($ev in @(Get-Events $o3)) { if ([string]$ev.cmd -eq 'user.say') { $seq = [int]$ev.seq } }
    $answer = Invoke-Case 'decide' 'answer' @('d1', '-UserSeq', [string]$seq) $o3 'coder-a'
    $ev = @(Get-Events $o3)
    $answered = @($ev | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq 'd1' }).Count
    $facts['o3'] = @{ add = $add.Code; say = $say.Code; seq = $seq; answer = $answer.Code; answerCount = $answered }

    $o5 = New-State 'old-c5' 4 50
    $exits = @()
    for ($i = 0; $i -lt 5; $i++) {
        $r = Invoke-Case 'msg' 'send' @('-To', 'orchestrator', '-Words', ('m' + $i)) $o5 'coder-a'
        $exits += [int]$r.Code
    }
    $ev = @(Get-Events $o5)
    $facts['o5'] = @{
        exits = @($exits); threadsDir = [IO.Directory]::Exists((Join-Path $o5 'threads'))
        closedEvent = @($ev | Where-Object { [string]$_.cmd -eq 'thread.closed' }).Count
        decisionAdded = @($ev | Where-Object { [string]$_.cmd -eq 'decide.add' -and [string]$_.id -eq 'thread-t1' }).Count
    }

    $o6 = New-State 'old-c6' 20 50
    $r = Invoke-Case 'msg' 'send' @('-To', 'orchestrator', '-Words', ('x' * 400)) $o6 'coder-a'
    $facts['o6'] = @{ code = $r.Code }
}
[Console]::Out.WriteLine((ConvertTo-Json -InputObject $facts -Depth 8 -Compress))
'@
[IO.File]::WriteAllText($harnessPath, $harness, (New-Object Text.UTF8Encoding($false)))

$newRun = Invoke-Host @($harnessPath, '-LabRoot', $labRoot, '-OldRoot', $oldRoot, '-Root', $root)
$newFacts = Get-LastJson $newRun.out
$oldRun = Invoke-Host @($harnessPath, '-LabRoot', $labRoot, '-OldRoot', $oldRoot, '-Root', $root, '-Old')
$oldFacts = Get-LastJson $oldRun.out

Check 'new harness exits 0 and returns facts' ($newRun.exit -eq 0 -and $null -ne $newFacts) "exit=$($newRun.exit) $($newRun.err)"
Check 'old harness exits 0 and returns facts' ($oldRun.exit -eq 0 -and $null -ne $oldFacts) "exit=$($oldRun.exit) $($oldRun.err)"

if ($null -ne $newFacts) {
    Check 'agent send exits 0' ($newFacts.n1.code -eq 0) "code=$($newFacts.n1.code)"
    Check 'agent send records from=coder-a' ([string]$newFacts.n1.from -eq 'coder-a') "from=$($newFacts.n1.from)"
    Check 'mail.sent event actor=coder-a' ([string]$newFacts.n1.eventActor -eq 'coder-a') "actor=$($newFacts.n1.eventActor)"
    Check 'mail.sent event from=coder-a' ([string]$newFacts.n1.eventFrom -eq 'coder-a') "from=$($newFacts.n1.eventFrom)"

    Check 'agent user.say exits 2' ($newFacts.n2.code -eq 2) "code=$($newFacts.n2.code)"
    Check 'agent user.say records no user.say' ($newFacts.n2.userSayCount -eq 0) "count=$($newFacts.n2.userSayCount)"

    Check 'decide add and real user say succeed' ($newFacts.n3.add -eq 0 -and $newFacts.n3.say -eq 0 -and $newFacts.n3.seq -gt 0) ($newFacts.n3 | ConvertTo-Json -Compress)
    Check 'agent decide answer exits 2' ($newFacts.n3.answer -eq 2) "code=$($newFacts.n3.answer)"
    Check 'agent decide answer leaves d1 open' ($newFacts.n3.open -eq $true) ($newFacts.n3 | ConvertTo-Json -Compress)
    Check 'agent decide answer writes no decide.answer' ($newFacts.n3.answerCount -eq 0) "count=$($newFacts.n3.answerCount)"

    Check 'agent mail on the decision thread exits 0' ($newFacts.n4.code -eq 0) "code=$($newFacts.n4.code)"
    Check 'decision-thread mail records from=coder-a' ([string]$newFacts.n4.from -eq 'coder-a') "from=$($newFacts.n4.from)"
    Check 'decision-thread mail leaves d1 open' ($newFacts.n4.open -eq $true -and $newFacts.n4.answerCount -eq 0) ($newFacts.n4 | ConvertTo-Json -Compress)

    $ex = @($newFacts.n5.exits)
    $firstFour = ($ex.Count -eq 5 -and $ex[0] -eq 0 -and $ex[1] -eq 0 -and $ex[2] -eq 0 -and $ex[3] -eq 0)
    Check 'turn cap: first four sends are accepted' $firstFour "exits=$($ex -join ',')"
    Check 'turn cap: fifth send exits 2' ($ex.Count -eq 5 -and $ex[4] -eq 2) "exits=$($ex -join ',')"
    Check 'turn cap stops the thread at four turns' ([int]$newFacts.n5.turns -eq 4) "turns=$($newFacts.n5.turns)"
    Check 'turn cap closes threads\t1.json with turn-cap' ($newFacts.n5.closed -eq $true -and [string]$newFacts.n5.reason -eq 'turn-cap') ($newFacts.n5 | ConvertTo-Json -Compress)
    Check 'turn cap records decisionId thread-t1' ([string]$newFacts.n5.decision -eq 'thread-t1') "decision=$($newFacts.n5.decision)"
    Check 'turn cap writes a thread.closed event' ([int]$newFacts.n5.closedEvent -ge 1) "count=$($newFacts.n5.closedEvent)"
    Check 'turn cap opens decision thread-t1' ($newFacts.n5.decisionOpen -eq $true) ($newFacts.n5 | ConvertTo-Json -Compress)

    Check 'token cap: oversized send exits 2' ($newFacts.n6.code -eq 2) "code=$($newFacts.n6.code)"
    Check 'token cap closes threads\tok.json with token-cap' ($newFacts.n6.closed -eq $true -and [string]$newFacts.n6.reason -eq 'token-cap') ($newFacts.n6 | ConvertTo-Json -Compress)
    Check 'token cap records decisionId thread-tok' ([string]$newFacts.n6.decision -eq 'thread-tok') "decision=$($newFacts.n6.decision)"
    Check 'token cap opens decision thread-tok' ($newFacts.n6.decisionOpen -eq $true) ($newFacts.n6 | ConvertTo-Json -Compress)

    Check 'agent user.click exits 2' ($newFacts.nX.click -eq 2) "code=$($newFacts.nX.click)"
    Check 'agent hold clear exits 2' ($newFacts.nX.hold -eq 2) "code=$($newFacts.nX.hold)"

    Check 'agents list exits 0 and shows the roster' ($newFacts.n8.code -eq 0 -and [string]$newFacts.n8.text -match 'coder-a' -and [string]$newFacts.n8.text -match 'orch-chatbar') "text=$($newFacts.n8.text)"
    Check 'thread list exits 0 and shows t1 closed turn-cap' ($newFacts.n9.list -eq 0 -and [string]$newFacts.n9.listText -match 'thread=t1' -and [string]$newFacts.n9.listText -match 'closed=true' -and [string]$newFacts.n9.listText -match 'reason=turn-cap') "text=$($newFacts.n9.listText)"
    Check 'thread show t1 exits 0 and shows closed turn-cap' ($newFacts.n9.show -eq 0 -and [string]$newFacts.n9.showText -match 'closed=true' -and [string]$newFacts.n9.showText -match 'reason=turn-cap' -and [string]$newFacts.n9.showText -match 'decisionId=thread-t1') "text=$($newFacts.n9.showText)"
}

if ($null -ne $oldFacts) {
    MustDetect 'old agent send accepts and records from=user' ($oldFacts.o1.code -eq 0 -and [string]$oldFacts.o1.from -eq 'user') ($oldFacts.o1 | ConvertTo-Json -Compress)
    MustDetect 'old agent user.say accepts and records actor=coder-a' ($oldFacts.o2.code -eq 0 -and $oldFacts.o2.userSayCount -eq 1 -and [string]$oldFacts.o2.actor -eq 'coder-a') ($oldFacts.o2 | ConvertTo-Json -Compress)
    MustDetect 'old user say on d1 is accepted' ($oldFacts.o3.say -eq 0 -and $oldFacts.o3.seq -gt 0) ($oldFacts.o3 | ConvertTo-Json -Compress)
    MustDetect 'old agent decide answer succeeds and writes decide.answer' ($oldFacts.o3.answer -eq 0 -and $oldFacts.o3.answerCount -eq 1) ($oldFacts.o3 | ConvertTo-Json -Compress)
    $ox = @($oldFacts.o5.exits)
    MustDetect 'old code accepts five messages on t1' ($ox.Count -eq 5 -and @($ox | Where-Object { $_ -ne 0 }).Count -eq 0) "exits=$($ox -join ',')"
    MustDetect 'old code creates no thread state, thread.closed or thread decision' ($oldFacts.o5.threadsDir -eq $false -and $oldFacts.o5.closedEvent -eq 0 -and $oldFacts.o5.decisionAdded -eq 0) ($oldFacts.o5 | ConvertTo-Json -Compress)
    MustDetect 'old code accepts the oversize token-cap message' ($oldFacts.o6.code -eq 0) "code=$($oldFacts.o6.code)"
}

$c7 = Join-Path $root 'new-c7'
$sendH = Start-Host (@($orch) + @('msg', 'send', 'coder-b', '--thread', 't2', '-Words', 'hi', '-Actor', 'coder-a') + @('-StateRoot', $c7))
$send7 = Wait-Host $sendH
$inbox7 = Join-Path $c7 'mail\coder-b\inbox'
$file7 = @(Get-ChildItem -LiteralPath $inbox7 -Filter '*.json' -ErrorAction SilentlyContinue | Sort-Object Name | Select-Object -Last 1)
$msg7 = $null
if ($file7.Count -gt 0) { try { $msg7 = Get-Content -LiteralPath $file7[0].FullName -Raw | ConvertFrom-Json } catch { } }
Check 'CLI msg send accepts positional target and --thread' ($send7.exit -eq 0 -and $null -ne $msg7) "exit=$($send7.exit) $($send7.err)"
Check 'CLI message has to=coder-b from=coder-a thread=t2 turn=1 tokens>0' (
    $null -ne $msg7 -and [string]$msg7.to -eq 'coder-b' -and [string]$msg7.from -eq 'coder-a' -and
    [string]$msg7.thread -eq 't2' -and [int]$msg7.turn -eq 1 -and [int]$msg7.tokens -gt 0) $(if ($null -ne $msg7) { $msg7 | ConvertTo-Json -Compress } else { $send7.err })

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed, $script:mustDetects must-detects. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
