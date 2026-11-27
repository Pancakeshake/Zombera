<#
.SYNOPSIS
    Proves the folded-state snapshot (events.state.json) of the orch event store.
.DESCRIPTION
    Builds small stores under this lab's test-state and calls Read-OrchState in-process.
    A read with a valid snapshot must return exactly the state a full replay returns,
    parse only the lines appended after the snapshot, and fold nothing. A flipped prefix
    byte, a garbage snapshot, a broken tail and an unterminated last line must each fall
    back to a full read with the same state, and the gate must see the same holder.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('eventsnap-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$full = [IO.Path]::GetFullPath($StateRoot)
$prefix = [IO.Path]::GetFullPath($labRoot).TrimEnd('\') + '\'
if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing a test root outside the lab: $full"
}
$StateRoot = $full
$null = New-Item -ItemType Directory -Path $StateRoot -Force

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')

# Count how often a state read falls back to the full fold.
$script:origFold = (Get-Command ConvertTo-OrchState).ScriptBlock
$script:foldCalls = 0
function ConvertTo-OrchState {
    param([object[]] $Events, [string] $Health = 'ok')
    $script:foldCalls++
    return (& $script:origFold -Events $Events -Health $Health)
}

$utf8 = New-Object Text.UTF8Encoding($false)
$source = @([IO.File]::ReadAllLines((Join-Path $labRoot 'state\events.jsonl')))
if ($source.Count -lt 42) { throw "fixture needs 42 source events, found $($source.Count)" }
$source = @($source[0..41])

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function New-Store([string] $Name, [int] $Lines = 40, [bool] $FinalLf = $true) {
    $dir = Join-Path $StateRoot $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    $text = (@($source[0..($Lines - 1)]) -join "`n")
    if ($FinalLf) { $text += "`n" }
    [IO.File]::WriteAllText((Join-Path $dir 'events.jsonl'), $text, $utf8)
    return $dir
}
function Get-StateKey($State) {
    return (ConvertTo-Json -InputObject $State -Depth 8 -Compress)
}
function Get-ResultKey($Read) {
    return ('{0}|{1}|{2}' -f [string]$Read.Health, [int]$Read.BadLine, (Get-StateKey $Read.State))
}
function Read-StateSafe([string] $Root) {
    try { return [pscustomobject]@{ Ok = $true; Read = (Read-OrchState $Root); Error = '' } }
    catch { return [pscustomobject]@{ Ok = $false; Read = $null; Error = $_.Exception.Message } }
}
function Read-FullState([string] $Root) {
    $store = Read-OrchStore $Root
    return [pscustomobject]@{ Store = $store; State = (& $script:origFold -Events $store.Events -Health $store.Health) }
}

# 1-2: a cold state read matches a full replay and writes the snapshot; a warm read
# returns the same state without parsing a line or folding anything.
$coldStore = New-Store 'cold'
$cold = Read-OrchState $coldStore
$fullState = Read-FullState $coldStore
Check 'a cold state read is ok' ([string]$cold.Health -ceq 'ok') ([string]$cold.Health)
Check 'a cold state read matches a full replay' ((Get-StateKey $cold.State) -ceq (Get-StateKey $fullState.State))
Check 'a cold state read creates events.state.json' ([IO.File]::Exists((Join-Path $coldStore 'events.state.json')))

$script:foldCalls = 0
$warm = Read-OrchState $coldStore
Check 'a warm state read folds nothing' ($script:foldCalls -eq 0) "foldCalls=$script:foldCalls"
Check 'a warm state read returns the same state' ((Get-StateKey $warm.State) -ceq (Get-StateKey $fullState.State))

# 3: two appended lines are the only lines parsed; the snapshot then names the full file.
[IO.File]::AppendAllText((Join-Path $coldStore 'events.jsonl'), ($source[40] + "`n" + $source[41] + "`n"), $utf8)
$script:foldCalls = 0
$grown = Read-OrchState $coldStore
$grownFull = Read-FullState $coldStore
Check 'a grown state read folds nothing' ($script:foldCalls -eq 0) "foldCalls=$script:foldCalls"
Check 'a grown state read matches a full replay, event by event' ((Get-StateKey $grown.State) -ceq (Get-StateKey $grownFull.State))
Check 'a grown state read ends at seq 42' ([int]$grown.State.lastSeq -eq 42) ([string]$grown.State.lastSeq)
$snap = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText((Join-Path $coldStore 'events.state.json')))
$snapFields = [string]$snap.mark
$snapInfo = $snapFields.Split(' ')
$storeLength = ([IO.FileInfo](Join-Path $coldStore 'events.jsonl')).Length
Check 'the snapshot mark names the full file length' ($snapInfo.Count -ge 2 -and [int]$snapInfo[0] -eq $storeLength) $snapFields
Check 'the snapshot mark names count 42' ($snapInfo.Count -ge 2 -and [int]$snapInfo[1] -eq 42) $snapFields

# 4: a flipped byte behind a valid snapshot must match a cold read of the same bytes.
$path = Join-Path $coldStore 'events.jsonl'
$bytes = [IO.File]::ReadAllBytes($path)
$lines = @(Get-OrchStoreLines $bytes)
$bytes[$lines[4].Start] = [byte][char]'#'
[IO.File]::WriteAllBytes($path, $bytes)
$flipped = Read-OrchState $coldStore
[IO.File]::Delete((Join-Path $coldStore 'events.state.json'))
$flippedCold = Read-FullState $coldStore
Check 'a flipped prefix line is not trusted from the snapshot' ((Get-ResultKey $flipped) -ceq (Get-ResultKey ([pscustomobject]@{ Health = $flippedCold.Store.Health; BadLine = $flippedCold.Store.BadLine; State = $flippedCold.State }))) ("$($flipped.Health)/$($flipped.BadLine) vs $($flippedCold.Store.Health)/$($flippedCold.Store.BadLine)")
Check 'the flipped prefix line is corrupt at line 5' ([string]$flipped.Health -ceq 'corrupt' -and [int]$flipped.BadLine -eq 5) ([string]$flipped.Health)

# 5: a garbage snapshot falls back to a full read without throwing.
$markStore = New-Store 'snapmark'
$null = Read-OrchState $markStore
$before = Read-FullState $markStore
[IO.File]::WriteAllText((Join-Path $markStore 'events.state.json'), 'garbage', $utf8)
$garbage = Read-StateSafe $markStore
Check 'a garbage snapshot does not throw' $garbage.Ok $garbage.Error
Check 'a garbage snapshot matches a full replay' ($garbage.Ok -and (Get-StateKey $garbage.Read.State) -ceq (Get-StateKey $before.State))

# 6: a broken last line is tail-corrupt, keeps the good state and keeps the old snapshot.
$tailStore = New-Store 'tail'
$null = Read-OrchState $tailStore
$tailSnap = [IO.File]::ReadAllText((Join-Path $tailStore 'events.state.json'))
[IO.File]::AppendAllText((Join-Path $tailStore 'events.jsonl'), "{`"seq`":`n", $utf8)
$tail = Read-OrchState $tailStore
$tailFull = Read-FullState $tailStore
Check 'a broken last line is tail-corrupt' ([string]$tail.Health -ceq 'tail-corrupt') ([string]$tail.Health)
Check 'a broken last line is line 41' ([int]$tail.BadLine -eq 41) ([string]$tail.BadLine)
Check 'a broken last line keeps the 40-event state' ((Get-StateKey $tail.State) -ceq (Get-StateKey $tailFull.State))
Check 'a broken last line keeps the old snapshot' ([IO.File]::ReadAllText((Join-Path $tailStore 'events.state.json')) -ceq $tailSnap)

# 7: an unterminated last line is read ok and never gets a snapshot.
$openStore = New-Store 'open' 40 $false
$open = Read-OrchState $openStore
Check 'a store whose last byte is not LF is ok' ([string]$open.Health -ceq 'ok' -and [int]$open.State.lastSeq -eq 40) ([string]$open.Health)
Check 'a store whose last byte is not LF gets no snapshot' (-not [IO.File]::Exists((Join-Path $openStore 'events.state.json')))

# 8: resuming a snapshot must fold every command shape on the snapshot's own bookings.
$resumeStore = Join-Path $StateRoot 'resume'
$null = New-Item -ItemType Directory -Path $resumeStore -Force
$head = @(
    [ordered]@{ seq = 1; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'hold.set'; name = 'editor'; reason = 'maintenance' },
    [ordered]@{ seq = 2; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.book'; id = 'b1'; owner = 'me'; kind = 'editor'; booking = 'BOOKING-b1.md' },
    [ordered]@{ seq = 3; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.book'; id = 'b2'; owner = 'me'; kind = 'blender'; booking = 'BOOKING-b2.md' },
    [ordered]@{ seq = 4; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.go'; id = 'b2' }
)
foreach ($e in $head) { Add-OrchEvent -Root $resumeStore -Event $e }
$null = Read-OrchState $resumeStore
$tailEvents = @(
    [ordered]@{ seq = 5; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.go'; id = 'b1' },
    [ordered]@{ seq = 6; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.release'; id = 'b1'; result = 'pass' },
    [ordered]@{ seq = 7; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.amend'; id = 'b2'; booking = 'BOOKING-b2-v2.md'; note = 'moved' },
    [ordered]@{ seq = 8; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'hold.clear'; name = 'editor' },
    [ordered]@{ seq = 9; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'decide.add'; id = 'ask-1'; question = 'One?' },
    [ordered]@{ seq = 10; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'decide.answer'; id = 'ask-1'; userSeq = 9 },
    [ordered]@{ seq = 11; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'decide.add'; id = 'ask-2'; question = 'Two?' },
    [ordered]@{ seq = 12; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'decide.withdraw'; id = 'ask-2'; reason = 'answered in chat' }
)
foreach ($e in $tailEvents) { Add-OrchEvent -Root $resumeStore -Event $e }
$script:foldCalls = 0
$resumed = Read-OrchState $resumeStore
$resumeFull = Read-FullState $resumeStore
Check 'resuming folds nothing' ($script:foldCalls -eq 0) "foldCalls=$script:foldCalls"
Check 'resuming matches a full replay of every command shape' ((Get-StateKey $resumed.State) -ceq (Get-StateKey $resumeFull.State))
Check 'resuming keeps the snapshot booking and its release' (
    @($resumed.State.bookings | Where-Object { [string]$_.id -eq 'b1' -and [string]$_.state -eq 'released-pass' }).Count -eq 1)
Check 'resuming applies the amend to the snapshot booking' (
    @($resumed.State.bookings | Where-Object { [string]$_.id -eq 'b2' -and [string]$_.booking -eq 'BOOKING-b2-v2.md' }).Count -eq 1)
Check 'resuming keeps the holder and clears the hold' (
    [string]$resumed.State.holder -ceq 'me' -and [string]$resumed.State.holderBooking -ceq 'b2' -and @($resumed.State.holds).Count -eq 0)
Check 'resuming closes both decisions' (
    @($resumed.State.decisions | Where-Object { [string]$_.id -eq 'ask-1' -and [string]$_.state -eq 'answered' }).Count -eq 1 -and
    @($resumed.State.decisions | Where-Object { [string]$_.id -eq 'ask-2' -and [string]$_.state -eq 'withdrawn' }).Count -eq 1)

# 9: the gate sees the same holder and holds from a snapshot as from a full replay.
$gateStore = Join-Path $StateRoot 'gate'
$null = New-Item -ItemType Directory -Path $gateStore -Force
$gateEvents = @(
    [ordered]@{ seq = 1; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'hold.set'; name = 'editor'; reason = 'maintenance' },
    [ordered]@{ seq = 2; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.book'; id = 'b1'; owner = 'me'; kind = 'editor'; booking = 'BOOKING.md' },
    [ordered]@{ seq = 3; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'queue.go'; id = 'b1' }
)
foreach ($e in $gateEvents) { Add-OrchEvent -Root $gateStore -Event $e }
$gateCold = Get-OrchGate -StateRoot $gateStore
[IO.File]::Delete((Join-Path $gateStore 'events.checked'))
$script:foldCalls = 0
$gateWarm = Get-OrchGate -StateRoot $gateStore
Check 'the gate reads the snapshot instead of folding' ($script:foldCalls -eq 0) "foldCalls=$script:foldCalls"
Check 'the gate keeps the same holder identity' (
    ([string]$gateCold.holder.id -ceq [string]$gateWarm.holder.id) -and
    ([string]$gateCold.holder.kind -ceq [string]$gateWarm.holder.kind) -and
    ([string]$gateCold.holder.owner -ceq [string]$gateWarm.holder.owner)) ([string]$gateWarm.holder.id)
Check 'the gate keeps the same holds' ([string]$gateCold.holds['editor'] -ceq [string]$gateWarm.holds['editor']) ([string]$gateWarm.holds['editor'])
Check 'the gate keeps the same health' ([string]$gateCold.health -ceq [string]$gateWarm.health) ([string]$gateWarm.health)

# 10: the status text and the serialized state are identical from both paths.
$statusStore = New-Store 'status' 42
$null = Read-OrchState $statusStore
$statusFull = Read-FullState $statusStore
$statusSnap = Read-OrchState $statusStore
$statusTextFull = Get-OrchStatusText -State $statusFull.State -Events @($statusFull.Store.Events) -Health 'ok'
$statusTextSnap = Get-OrchStatusText -State $statusSnap.State -Events @($statusFull.Store.Events) -Health 'ok'
Check 'the status text is unchanged by the snapshot' ($statusTextFull -ceq $statusTextSnap)
Check 'the serialized state is unchanged by the snapshot' ((Get-StateKey $statusFull.State) -ceq (Get-StateKey $statusSnap.State))

# 11: the status tail read returns exactly the last events of a full replay, including an
# unterminated last line, a corrupt tail it must not include, and a line larger than the
# first 64 KB chunk.
$tailReadStore = New-Store 'tailread' 42
$tailRead = Read-OrchState $tailReadStore
$tailFullEvents = @((Read-OrchStore $tailReadStore).Events)
$tailGot = @(Read-OrchEventTail -Root $tailReadStore -LastSeq ([int]$tailRead.State.lastSeq))
function Get-EventKey($events) { return (@($events | ForEach-Object { $_ | ConvertTo-Json -Compress }) -join "`n") }
Check 'the status tail equals the last 10 events of a full read' ((Get-EventKey $tailGot) -ceq (Get-EventKey @($tailFullEvents[($tailFullEvents.Count - 10)..($tailFullEvents.Count - 1)])))
Check 'the status tail stops at 10 events' ($tailGot.Count -eq 10) ("count=$($tailGot.Count)")

$openTailStore = New-Store 'tailunterminated' 40 $false
$openTail = Read-OrchState $openTailStore
$openTailGot = @(Read-OrchEventTail -Root $openTailStore -LastSeq ([int]$openTail.State.lastSeq))
$openTailFull = @((Read-OrchStore $openTailStore).Events)
Check 'an unterminated last line is in the status tail' ((Get-EventKey $openTailGot) -ceq (Get-EventKey @($openTailFull[($openTailFull.Count - 10)..($openTailFull.Count - 1)])))

$badTailGot = @(Read-OrchEventTail -Root $tailStore -LastSeq ([int]$tail.State.lastSeq) -End ([int]$tail.BadStart))
Check 'a tail-corrupt store never tails the bad line' ([int]$badTailGot[$badTailGot.Count - 1].seq -eq [int]$tail.State.lastSeq -and $badTailGot.Count -eq 10) ("count=$($badTailGot.Count) last=$([int]$badTailGot[$badTailGot.Count - 1].seq)")

$bigStore = Join-Path $StateRoot 'tailbig'
$null = New-Item -ItemType Directory -Path $bigStore -Force
for ($i = 1; $i -le 12; $i++) {
    $text = $(if ($i -eq 12) { 'x' * 200000 } else { 'small' })
    Add-OrchEvent -Root $bigStore -Event ([ordered]@{ seq = $i; utc = (Get-OrchUtc); actor = 'bench'; cmd = 'log'; text = $text })
}
$bigRead = Read-OrchState $bigStore
$bigGot = @(Read-OrchEventTail -Root $bigStore -LastSeq ([int]$bigRead.State.lastSeq))
Check 'a tail larger than the first chunk still returns 10 events' ($bigGot.Count -eq 10 -and [int]$bigGot[9].seq -eq 12 -and ([string]$bigGot[9].text).Length -eq 200000) ("count=$($bigGot.Count)")

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
