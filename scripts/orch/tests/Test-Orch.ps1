<#
.SYNOPSIS
    Offline tests for the phase 1 orch CLI. Runs orch.ps1 as child PowerShell 5.1 processes.
.DESCRIPTION
    Every state root is under <LabRoot>\test-state. A guard throws before any write
    if a root is outside the lab. Exit 0 only when all checks pass.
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
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchProcessTree.ps1')
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
}
$labRoot = $LabRoot
function Assert-OrchLabPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    $lab = [IO.Path]::GetFullPath($labRoot).TrimEnd('\') + '\'
    if (-not $full.StartsWith($lab, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a state root outside the lab: $full"
    }
    return $full
}
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('run-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$StateRoot = Assert-OrchLabPath $StateRoot
$orch = Join-Path $PSScriptRoot '..\orch.ps1'
$testSelf = $PSCommandPath
$psExe = Join-Path $PSHOME 'powershell.exe'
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

function Invoke-Child([string[]] $AllArgs) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@($AllArgs | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    try {
        $psi.StandardOutputEncoding = New-Object System.Text.UTF8Encoding($false)
        $psi.StandardErrorEncoding = New-Object System.Text.UTF8Encoding($false)
    } catch { }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $pCreated = $p.StartTime
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $t = Get-Date
    $exited = $p.WaitForExit(120000)
    $sec = ((Get-Date) - $t).TotalSeconds
    if (-not $exited) { $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $pCreated }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; sec = $sec }
}

function Invoke-OrchCli {
    param([string] $Root, [string[]] $OrchArgs)
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch) + $OrchArgs + @('-StateRoot', $Root)
    return Invoke-Child $all
}

function New-Case([string] $Name) {
    $dir = Assert-OrchLabPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

function New-GatedBooking([string] $Root, [string] $Name) {
    $path = Assert-OrchLabPath (Join-Path $Root $Name)
    $json = ConvertTo-Json -InputObject ([ordered]@{ runner = 'run.ps1'; gates = @('exit-code-0'); kind = 'editor' }) -Compress
    [IO.File]::WriteAllText($path, $json + "`n", (New-Object System.Text.UTF8Encoding($false)))
    return $path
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

function Get-LastUserSaySeq([string] $Root) {
    $seq = 0
    foreach ($e in (Read-Events $Root)) { if ([string]$e.cmd -ceq 'user.say') { $seq = [int]$e.seq } }
    return $seq
}

# Independent replay, deliberately not calling orch's own store code.
function Replay-State([object[]] $Events) {
    $bookings = @(); $byId = @{}; $holds = @(); $decisions = @(); $lastSeq = 0
    foreach ($e in @($Events)) {
        if ($null -eq $e) { continue }
        $lastSeq = [int]$e.seq
        switch ([string]$e.cmd) {
            'queue.book' {
                $b = [ordered]@{
                    id = [string]$e.id; owner = [string]$e.owner; kind = [string]$e.kind
                    booking = [string]$e.booking; note = $e.note; state = 'booked'
                    holder = $null; bookSeq = [int]$e.seq; goSeq = $null; releaseSeq = $null
                    result = $null; cancelSeq = $null
                }
                $bookings += $b; $byId[[string]$e.id] = $b
            }
            'queue.go' {
                if ($byId.ContainsKey([string]$e.id)) {
                    $b = $byId[[string]$e.id]; $b.state = 'holding'; $b.holder = $b.owner; $b.goSeq = [int]$e.seq
                }
            }
            'queue.release' {
                if ($byId.ContainsKey([string]$e.id)) {
                    $b = $byId[[string]$e.id]; $b.state = "released-$([string]$e.result)"
                    $b.holder = $null; $b.releaseSeq = [int]$e.seq; $b.result = [string]$e.result
                }
            }
            'queue.cancel' {
                if ($byId.ContainsKey([string]$e.id)) {
                    $b = $byId[[string]$e.id]; $b.state = 'cancelled'; $b.holder = $null; $b.cancelSeq = [int]$e.seq
                }
            }
            'hold.set' {
                $holds += [ordered]@{
                    name = [string]$e.name; reason = [string]$e.reason; actor = [string]$e.actor
                    since = [string]$e.utc; setSeq = [int]$e.seq
                }
            }
            'hold.clear' { $holds = @($holds | Where-Object { [string]$_.name -ne [string]$e.name }) }
            'decide.add' {
                $decisions += [ordered]@{
                    id = [string]$e.id; question = [string]$e.question; state = 'open'
                    addSeq = [int]$e.seq; answerSeq = $null; answerUserSeq = $null
                    answeredBy = $null; answeredAt = $null
                }
            }
            'decide.answer' {
                foreach ($d in $decisions) {
                    if ([string]$d.id -eq [string]$e.id -and [string]$d.state -eq 'open') {
                        $d.state = 'answered'; $d.answerSeq = [int]$e.seq
                        $d.answerUserSeq = [int]$e.userSeq; $d.answeredBy = [string]$e.actor
                        $d.answeredAt = [string]$e.utc
                    }
                }
            }
        }
    }
    $holding = $null
    foreach ($b in $bookings) { if ([string]$b.state -eq 'holding') { $holding = $b; break } }
    $holder = $null; $holderBooking = $null
    if ($null -ne $holding) { $holder = [string]$holding.holder; $holderBooking = [string]$holding.id }
    return [ordered]@{
        store = 'ok'; lastSeq = $lastSeq; holder = $holder; holderBooking = $holderBooking
        bookings = @($bookings); holds = @($holds); decisions = @($decisions)
    }
}

function Get-StateSignature($State) {
    return (ConvertTo-Json -InputObject $State -Depth 10 -Compress)
}

function Test-StateMatchesReplay([string] $Root) {
    $path = Join-Path $Root 'state.json'
    if (-not (Test-Path -LiteralPath $path)) { return $false }
    $actual = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8))
    $expected = Replay-State (Read-Events $Root)
    return ((Get-StateSignature $actual) -ceq (Get-StateSignature $expected))
}

function Test-HappyPath {
    Write-Host 'happy: every command, then state.json against a fresh replay'
    $c = New-Case 'happy'
    $r = Invoke-OrchCli $c @('queue', 'book', 'b1', '-Owner', 'alice', '-Kind', 'editor', '-Booking', (New-GatedBooking $c 'b1.json'), '-Actor', 'alice')
    Check 'book b1' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'book', 'b2', '-Owner', 'bob', '-Kind', 'commit', '-Booking', (New-GatedBooking $c 'b2.json'), '-Actor', 'bob')
    Check 'book b2 with a gated booking file' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'list')
    Check 'queue list: order and booked states' ($r.exit -eq 0 -and $r.out -match 'b1' -and $r.out -match 'b2' -and $r.out -match 'booked') "exit=$($r.exit) $($r.out)"
    $r = Invoke-OrchCli $c @('queue', 'go', 'b1', '-Actor', 'alice')
    Check 'go b1' ($r.exit -eq 0 -and $r.out -match 'holder=alice') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'release', 'b1', '-Result', 'pass', '-Actor', 'alice')
    Check 'release b1 pass' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'go', 'b2', '-Actor', 'bob')
    Check 'go b2' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'release', 'b2', '-Result', 'fail', '-Actor', 'bob')
    Check 'release b2 fail' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'book', 'b3', '-Owner', 'carol', '-Kind', 'blender', '-Booking', 'b3.md', '-Actor', 'carol')
    Check 'book b3' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'cancel', 'b3', '-Note', 'not needed', '-Actor', 'carol')
    Check 'cancel b3' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'set', 'bridge-launch', '-Reason', 'freeze', '-Actor', 'orchestrator')
    Check 'set bridge-launch' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'list')
    Check 'hold list shows bridge-launch' ($r.exit -eq 0 -and $r.out -match 'bridge-launch' -and $r.out -match 'freeze') "exit=$($r.exit) $($r.out)"
    $r = Invoke-OrchCli $c @('hold', 'clear', 'bridge-launch', '-Actor', 'orchestrator')
    Check 'clear bridge-launch' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'set', 'commits', '-Reason', 'review', '-Actor', 'orchestrator')
    Check 'set commits' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'clear', 'commits', '-Actor', 'orchestrator')
    Check 'clear commits' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'set', 'blender', '-Reason', 'render', '-Actor', 'orchestrator')
    Check 'set blender' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'clear', 'blender', '-Actor', 'orchestrator')
    Check 'clear blender' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'set', 'editor', '-Reason', 'user control', '-Actor', 'user')
    Check 'set editor' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('user', 'say', '-Words', 'lift the editor hold', '-Chat', 'chat', '-Actor', 'user')
    Check 'user say for editor hold' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $seq = Get-LastUserSaySeq $c
    $r = Invoke-OrchCli $c @('hold', 'clear', 'editor', '-UserSeq', [string]$seq, '-Actor', 'chat')
    Check 'clear editor with the user.say seq' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('decide', 'add', 'd1', '-Question', 'ship it?', '-Options', 'yes;no', '-Actor', 'orchestrator')
    Check 'decide add d1' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('decide', 'list')
    Check 'decide list shows d1 open' ($r.exit -eq 0 -and $r.out -match 'd1' -and $r.out -match 'ship it') "exit=$($r.exit) $($r.out)"
    $r = Invoke-OrchCli $c @('user', 'say', '-Words', 'yes, ship it', '-Chat', 'chat', '-Actor', 'user')
    Check 'user say answers d1' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $seq = Get-LastUserSaySeq $c
    $r = Invoke-OrchCli $c @('decide', 'answer', 'd1', '-UserSeq', [string]$seq, '-Actor', 'chat')
    Check 'decide answer d1' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('log', 'happy path complete', '-Actor', 'orchestrator')
    Check 'log' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('status', '-Json')
    Check 'status -Json is one JSON object' ($r.exit -eq 0 -and @($r.out -split "`r?`n" | Where-Object { $_.Trim() }).Count -eq 1 -and $r.out.Trim().StartsWith('{')) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'status carries the machine line' ($r.out -match 'machine: memFree=\S+ cpu=\S+ blender=\d+/') $r.out
    $state = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $c 'state.json'), [Text.Encoding]::UTF8))
    Check 'booking states replay to released-pass, released-fail, cancelled' (@($state.bookings | Where-Object { $_.id -eq 'b1' -and $_.state -eq 'released-pass' }).Count -eq 1 -and @($state.bookings | Where-Object { $_.id -eq 'b2' -and $_.state -eq 'released-fail' }).Count -eq 1 -and @($state.bookings | Where-Object { $_.id -eq 'b3' -and $_.state -eq 'cancelled' }).Count -eq 1)
    Check 'holds empty and d1 answered' (@($state.holds).Count -eq 0 -and @($state.decisions | Where-Object { $_.id -eq 'd1' -and $_.state -eq 'answered' }).Count -eq 1)
    Check 'state.json equals a fresh replay of events.jsonl' (Test-StateMatchesReplay $c)
    return $c
}

function Test-Rules {
    Write-Host 'rules: slot, holder, cancel and editor hold'
    $c = New-Case 'rules'
    $null = Invoke-OrchCli $c @('queue', 'book', 'a', '-Owner', 'alice', '-Kind', 'editor', '-Booking', (New-GatedBooking $c 'a.json'), '-Actor', 'alice')
    $null = Invoke-OrchCli $c @('queue', 'book', 'b', '-Owner', 'bob', '-Kind', 'editor', '-Booking', (New-GatedBooking $c 'b.json'), '-Actor', 'bob')
    $r = Invoke-OrchCli $c @('queue', 'go', 'a', '-Actor', 'alice')
    Check 'alice holds a' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'go', 'b', '-Actor', 'bob')
    Check 'go b refused while a holds the slot' ($r.exit -eq 2 -and $r.err -match 'slot is held') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'release', 'a', '-Result', 'pass', '-Actor', 'bob')
    Check 'release by a non-holder refused' ($r.exit -eq 2 -and $r.err -match 'only the current holder') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'cancel', 'a', '-Actor', 'alice')
    Check 'cancel of a holding booking refused' ($r.exit -eq 2 -and $r.err -match 'must be released') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'release', 'a', '-Result', 'pass', '-Actor', 'alice')
    Check 'holder release a' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('hold', 'set', 'editor', '-Reason', 'user', '-Actor', 'user')
    Check 'set editor hold' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('queue', 'go', 'b', '-Actor', 'bob')
    Check 'go refused during a hold' ($r.exit -eq 2 -and $r.err -match 'hold') "exit=$($r.exit) $($r.err)"
}

function Test-EditorHold {
    Write-Host 'editor hold: only a user.say seq clears it'
    $c = New-Case 'editor-hold'
    $null = Invoke-OrchCli $c @('hold', 'set', 'editor', '-Reason', 'user control', '-Actor', 'user')
    $r = Invoke-OrchCli $c @('hold', 'clear', 'editor', '-Actor', 'chat')
    Check 'clear editor without -UserSeq refused' ($r.exit -eq 2 -and $r.err -match 'requires -UserSeq') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('log', 'not user words', '-Actor', 'chat')
    $seq = (Read-Events $c | Select-Object -Last 1).seq
    $r = Invoke-OrchCli $c @('hold', 'clear', 'editor', '-UserSeq', [string]$seq, '-Actor', 'chat')
    Check 'clear editor with a non-user.say seq refused' ($r.exit -eq 2 -and $r.err -match 'not a user.say') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('user', 'say', '-Words', 'lift it', '-Chat', 'chat', '-Actor', 'chat')
    $seq = Get-LastUserSaySeq $c
    $r = Invoke-OrchCli $c @('hold', 'clear', 'editor', '-UserSeq', [string]$seq, '-Actor', 'chat')
    Check 'clear editor with the real user.say seq succeeds' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
}

function Test-Unicode {
    Write-Host 'unicode: user words round-trip byte-exact'
    $c = New-Case 'unicode'
    $one = 'yes plan it stop everything else going on'
    $two = 'café – ✓'
    $null = Invoke-OrchCli $c @('user', 'say', '-Words', $one, '-Chat', 'chat', '-Actor', 'chat')
    $null = Invoke-OrchCli $c @('user', 'say', '-Words', $two, '-Chat', 'chat', '-Actor', 'chat')
    $events = Read-Events $c
    $gotOne = [string]($events | Where-Object { $_.seq -eq 1 }).words
    $gotTwo = [string]($events | Where-Object { $_.seq -eq 2 }).words
    Check 'plain words exact' ([string]::Equals($gotOne, $one, [StringComparison]::Ordinal)) "got=$gotOne"
    Check 'café – ✓ exact' ([string]::Equals($gotTwo, $two, [StringComparison]::Ordinal)) "got=$gotTwo"
    $b1 = [Text.Encoding]::UTF8.GetBytes($one); $g1 = [Text.Encoding]::UTF8.GetBytes($gotOne)
    $b2 = [Text.Encoding]::UTF8.GetBytes($two); $g2 = [Text.Encoding]::UTF8.GetBytes($gotTwo)
    Check 'UTF-8 bytes exact for both' ([Convert]::ToBase64String($b1) -ceq [Convert]::ToBase64String($g1) -and [Convert]::ToBase64String($b2) -ceq [Convert]::ToBase64String($g2))
    $raw = [IO.File]::ReadAllBytes((Join-Path $c 'events.jsonl'))
    Check 'events.jsonl is UTF-8 without BOM and has no NUL' (-not ($raw.Length -ge 3 -and $raw[0] -eq 0xEF -and $raw[1] -eq 0xBB -and $raw[2] -eq 0xBF) -and @($raw | Where-Object { $_ -eq 0 }).Count -eq 0)
}

function Test-WordsFile {
    Write-Host 'user say: -WordsFile round-trips quotes, dollars, backticks and non-ASCII'
    $c = New-Case 'words-file'
    $words = "He said `"please stop`" and 'go' for `$5 with ``ticks`` — café ✓"
    $path = Assert-OrchLabPath (Join-Path $c 'words.txt')
    [IO.File]::WriteAllText($path, $words + "`r`n", (New-Object Text.UTF8Encoding($true)))
    $r = Invoke-OrchCli $c @('user', 'say', '-WordsFile', $path, '-Chat', 'chat', '-Actor', 'chat')
    Check '-WordsFile exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $event = @(Read-Events $c | Where-Object { [string]$_.cmd -ceq 'user.say' } | Select-Object -Last 1)
    $got = $(if ($event.Count -eq 1) { [string]$event[0].words } else { '' })
    Check 'the event has the exact words, trailing newline trimmed' ($event.Count -eq 1 -and [string]::Equals($got, $words, [StringComparison]::Ordinal)) "got=$got"
    Check 'the event shape is the same as -Words' ($event.Count -eq 1 -and [string]$event[0].chat -eq 'chat' -and [string]$event[0].actor -eq 'chat') ($event | ConvertTo-Json -Depth 4)
    $both = Invoke-OrchCli $c @('user', 'say', '-Words', 'x', '-WordsFile', $path, '-Chat', 'chat', '-Actor', 'chat')
    Check 'both -Words and -WordsFile is refused' ($both.exit -eq 3 -and $both.err -match 'exactly one') "exit=$($both.exit) $($both.err)"
    $neither = Invoke-OrchCli $c @('user', 'say', '-Chat', 'chat', '-Actor', 'chat')
    Check 'neither -Words nor -WordsFile is refused' ($neither.exit -eq 3 -and $neither.err -match '-WordsFile|-Words') "exit=$($neither.exit) $($neither.err)"
}

function Test-PowerCut {
    Write-Host 'power cut: NUL tail is tail-corrupt, repair copies and recovers'
    $c = New-Case 'power-tail'
    $null = Invoke-OrchCli $c @('log', 'one', '-Actor', 'tester')
    $null = Invoke-OrchCli $c @('log', 'two', '-Actor', 'tester')
    $ep = Join-Path $c 'events.jsonl'
    $fs = New-Object IO.FileStream($ep, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $nul = New-Object byte[] 3; $fs.Write($nul, 0, 3); $fs.Flush($true) } finally { $fs.Dispose() }
    $r = Invoke-OrchCli $c @('status')
    Check 'status reports store=tail-corrupt' ($r.exit -eq 0 -and $r.out -match 'store=tail-corrupt') "exit=$($r.exit) $($r.out)"
    $r = Invoke-OrchCli $c @('log', 'blocked', '-Actor', 'tester')
    Check 'write refused with exit 5' ($r.exit -eq 5 -and $r.err -match 'tail-corrupt') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('store', 'repair', '-Actor', 'tester')
    Check 'store repair recovers' ($r.exit -eq 0 -and $r.out -match 'repaired tail') "exit=$($r.exit) $($r.err)"
    $bad = @(Get-ChildItem -LiteralPath $c -Filter 'events.jsonl.bad-*')
    Check 'events.jsonl.bad-<utc> exists with the bad bytes' ($bad.Count -eq 1 -and ([IO.File]::ReadAllBytes($bad[0].FullName).Length -eq 3)) "count=$($bad.Count)"
    $r = Invoke-OrchCli $c @('status')
    Check 'status is store=ok after repair' ($r.exit -eq 0 -and $r.out -match 'store=ok' -and $r.out -notmatch 'tail-corrupt') "exit=$($r.exit) $($r.out)"
    $r = Invoke-OrchCli $c @('log', 'after repair', '-Actor', 'tester')
    Check 'write works after repair' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'state still matches replay after repair' (Test-StateMatchesReplay $c)

    Write-Host 'power cut: a corrupt middle line is unrecoverable'
    $c = New-Case 'power-middle'
    $null = Invoke-OrchCli $c @('log', 'one', '-Actor', 'tester')
    $null = Invoke-OrchCli $c @('log', 'two', '-Actor', 'tester')
    $null = Invoke-OrchCli $c @('log', 'three', '-Actor', 'tester')
    $ep = Join-Path $c 'events.jsonl'
    $lines = [IO.File]::ReadAllLines($ep, [Text.Encoding]::UTF8)
    $lines[1] = '{"broken":'
    $enc = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($ep, (($lines -join "`n") + "`n"), $enc)
    $r = Invoke-OrchCli $c @('status')
    Check 'status reports store=corrupt' ($r.exit -eq 0 -and $r.out -match 'store=corrupt') "exit=$($r.exit) $($r.out)"
    $r = Invoke-OrchCli $c @('log', 'blocked', '-Actor', 'tester')
    Check 'write refused with exit 5' ($r.exit -eq 5 -and $r.err -match 'corrupt') "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('store', 'repair', '-Actor', 'tester')
    Check 'repair refused for a middle line' ($r.exit -eq 5 -and $r.err -match 'only for a corrupt tail') "exit=$($r.exit) $($r.err)"
    Check 'no bad-tail copy was made' (@(Get-ChildItem -LiteralPath $c -Filter 'events.jsonl.bad-*').Count -eq 0)
}

function Test-Race {
    Write-Host 'race: two writers, 40 logs each'
    $c = New-Case 'race'
    $writer = Join-Path $c 'writer.ps1'
    $body = @'
param([string]$Orch, [string]$Root, [string]$Tag, [int]$Count)
for ($i = 1; $i -le $Count; $i++) {
    & $Orch 'log' "$Tag-$i" -Actor $Tag -StateRoot $Root | Out-Null
    if ($LASTEXITCODE -ne 0) { [Console]::Error.WriteLine("$Tag write $i exit $LASTEXITCODE"); exit $LASTEXITCODE }
}
exit 0
'@
    [IO.File]::WriteAllText($writer, $body, (New-Object System.Text.UTF8Encoding($false)))
    $common = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $writer, '-Orch', $orch, '-Root', $c)
    $p1 = Start-Process -FilePath $psExe -ArgumentList (@($common) + @('-Tag', 'w1', '-Count', '40')) -PassThru -WindowStyle Hidden
    $p1Created = $p1.StartTime
    $p2 = Start-Process -FilePath $psExe -ArgumentList (@($common) + @('-Tag', 'w2', '-Count', '40')) -PassThru -WindowStyle Hidden
    $p2Created = $p2.StartTime
    $done1 = $p1.WaitForExit(180000); $done2 = $p2.WaitForExit(180000)
    if (-not $done1) { $null = Stop-OrchProcessTree -RootId $p1.Id -StartedAfter $p1Created }
    if (-not $done2) { $null = Stop-OrchProcessTree -RootId $p2.Id -StartedAfter $p2Created }
    $p1.Refresh(); $p2.Refresh()
    Check 'both writers exit 0' ($p1.HasExited -and $p2.HasExited -and $p1.ExitCode -eq 0 -and $p2.ExitCode -eq 0) "p1=$($p1.ExitCode) p2=$($p2.ExitCode)"
    $events = Read-Events $c
    $seqs = @($events | ForEach-Object { [int]$_.seq })
    $unique = @($seqs | Sort-Object -Unique)
    $consecutive = $true
    for ($i = 0; $i -lt $unique.Count; $i++) { if ($unique[$i] -ne ($i + 1)) { $consecutive = $false } }
    Check 'exactly 80 new events' ($events.Count -eq 80) "count=$($events.Count)"
    Check 'seq values unique and consecutive 1..80' ($unique.Count -eq 80 -and $consecutive -and $seqs.Count -eq 80)
    $w1 = @($events | Where-Object { [string]$_.text -like 'w1-*' }).Count
    $w2 = @($events | Where-Object { [string]$_.text -like 'w2-*' }).Count
    Check '40 lines from each writer, none interleaved' ($w1 -eq 40 -and $w2 -eq 40) "w1=$w1 w2=$w2"
    Check 'state.json matches replay after the race' (Test-StateMatchesReplay $c)
}

function Test-Locks {
    Write-Host 'locks: stale PID takeover, live PID timeout'
    $c = New-Case 'locks'
    $lock = Join-Path $c '.lock'
    $dead = 999999
    $enc = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($lock, (ConvertTo-Json -InputObject ([ordered]@{ pid = $dead; utc = (Get-Date).ToUniversalTime().ToString('o'); host = 'test' }) -Compress), $enc)
    $r = Invoke-OrchCli $c @('log', 'takeover', '-Actor', 'tester')
    Check 'stale lock taken over, command runs' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $events = Read-Events $c
    $take = @($events | Where-Object { [string]$_.cmd -eq 'store.lock-takeover' -and [int]$_.deadPid -eq $dead })
    Check 'takeover event names the dead PID' ($take.Count -eq 1)
    Check 'lock released after the command' (-not (Test-Path -LiteralPath $lock))
    [IO.File]::WriteAllText($lock, (ConvertTo-Json -InputObject ([ordered]@{ pid = $PID; utc = (Get-Date).ToUniversalTime().ToString('o'); host = 'test' }) -Compress), $enc)
    try {
        $r = Invoke-OrchCli $c @('log', 'busy', '-Actor', 'tester')
        # T19a: the window is the whole child lifetime (PowerShell startup included), so a
        # loaded machine can add several seconds on top of the fixed 5 s lock wait. The
        # lower bound still proves the wait happened and exit 4 proves it did not hang.
        Check 'live lock waits about 5 s then exits 4' ($r.exit -eq 4 -and $r.sec -ge 4.4 -and $r.sec -le 20) "exit=$($r.exit) sec=$([math]::Round($r.sec, 1)) $($r.err)"
        Check 'busy message names the live PID and since' ($r.err -match "lock busy: pid $PID since") $r.err
    } finally {
        Remove-Item -LiteralPath $lock -Force -ErrorAction SilentlyContinue
    }
}

function Test-MustDetect($HappyRoot) {
    Write-Host 'must-detect: a hand-edited state.json must fail the replay check'
    $path = Join-Path $HappyRoot 'state.json'
    $state = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8))
    $state.holder = 'tampered-holder'
    $state.bookings[0].state = 'booked'
    $enc = New-Object System.Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($path, (ConvertTo-Json -InputObject $state -Depth 8), $enc)
    $matches = Test-StateMatchesReplay $HappyRoot
    if (-not $matches) { Write-Host '  must-detect: the replay check returned False on the tampered state (as required)' }
    Check 'the replay check catches state.json disagreeing with events' (-not $matches)
}

function Test-LabGuard {
    Write-Host 'guard: a state root outside the lab throws before writing'
    $outside = 'A:\ZomberaTemp\orch-outside-guard-' + $PID
    if (Test-Path -LiteralPath $outside) { throw "test path unexpectedly exists: $outside" }
    $r = Invoke-Child @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $testSelf, '-StateRoot', $outside)
    Check 'outside root throws' ($r.exit -ne 0 -and (($r.err + $r.out) -match 'outside the lab')) "exit=$($r.exit) $($r.err)"
    Check 'nothing was written outside the lab' (-not (Test-Path -LiteralPath $outside))
}

$root = Assert-OrchLabPath $StateRoot
$null = New-Item -ItemType Directory -Path $root -Force
$happy = $null
try {
    $happy = Test-HappyPath
    Test-Rules
    Test-EditorHold
    Test-Unicode
    Test-WordsFile
    Test-PowerCut
    Test-Race
    Test-Locks
    Test-MustDetect $happy
    Test-LabGuard
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
