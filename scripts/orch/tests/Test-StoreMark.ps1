<#
.SYNOPSIS
    Proves the events.checked validated-prefix mark of the orch event store.
.DESCRIPTION
    Builds small stores under this lab's test-state and calls Read-OrchStore in-process.
    A warm read must validate only the lines appended since the last good read, and any
    broken or foreign mark must fall back to a cold read with the same result.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('storemark-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$full = [IO.Path]::GetFullPath($StateRoot)
$prefix = [IO.Path]::GetFullPath($labRoot).TrimEnd('\') + '\'
if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "refusing a test root outside the lab: $full"
}
$StateRoot = $full
$null = New-Item -ItemType Directory -Path $StateRoot -Force

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')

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
function Get-MarkText([string] $Root) {
    return [IO.File]::ReadAllText((Join-Path $Root 'events.checked'))
}
function Get-EventText($Events) {
    return @(@($Events) | ForEach-Object { ConvertTo-Json -InputObject $_ -Depth 8 -Compress })
}
function Get-ResultKey($Store) {
    $count = @($Store.Events).Count
    return ('{0}|{1}|{2}|{3}' -f [string]$Store.Health, [int]$Store.BadLine, [int]$Store.BadStart, [int]$count)
}
function Read-Safe([string] $Root) {
    try { return [pscustomobject]@{ Ok = $true; Store = (Read-OrchStore $Root); Error = '' } }
    catch { return [pscustomobject]@{ Ok = $false; Store = $null; Error = $_.Exception.Message } }
}
function Check-Events([string] $What, $Expected, $Actual) {
    $want = @(Get-EventText $Expected)
    $got = @(Get-EventText $Actual)
    $same = ($want.Count -eq $got.Count)
    if ($same) {
        for ($i = 0; $i -lt $want.Count; $i++) { if ($want[$i] -cne $got[$i]) { $same = $false; break } }
    }
    Check $What $same "count=$($got.Count) want=$($want.Count)"
}

# 1-4: cold, warm, counting wrapper, appended lines and the new mark.
$store = New-Store 'warm'
$cold = Read-OrchStore $store
Check 'a cold read is ok' ([string]$cold.Health -ceq 'ok') ([string]$cold.Health)
Check 'a cold read returns 40 events' (@($cold.Events).Count -eq 40) (@($cold.Events).Count)
Check 'a cold read creates events.checked' ([IO.File]::Exists((Join-Path $store 'events.checked')))

$warm = Read-OrchStore $store
Check-Events 'a warm read returns the cold events, event by event' $cold.Events $warm.Events

$script:origShape = (Get-Command Test-OrchEventShape).ScriptBlock
$script:shapeCalls = 0
function Test-OrchEventShape {
    param($Evt)
    $script:shapeCalls++
    return (& $script:origShape $Evt)
}
$script:shapeCalls = 0
$warm = Read-OrchStore $store
Check 'a warm read with no new lines validates no prefix line' ($script:shapeCalls -eq 0) "calls=$script:shapeCalls"

[IO.File]::AppendAllText((Join-Path $store 'events.jsonl'), ($source[40] + "`n" + $source[41] + "`n"), $utf8)
$script:shapeCalls = 0
$grown = Read-OrchStore $store
Check 'a warm read validates exactly the two new lines' ($script:shapeCalls -eq 2) "calls=$script:shapeCalls"
Check 'the grown read is ok with 42 events' ([string]$grown.Health -ceq 'ok' -and @($grown.Events).Count -eq 42) ([string]$grown.Health)
$markText = Get-MarkText $store
$markFields = $markText.Split(' ')
$storeLength = ([IO.FileInfo](Join-Path $store 'events.jsonl')).Length
Check 'the mark names the new length' ($markFields.Count -ge 2 -and [int]$markFields[0] -eq $storeLength) $markText
Check 'the mark names count 42' ($markFields.Count -ge 2 -and [int]$markFields[1] -eq 42) $markText

# 5: a flipped byte behind a valid mark must match a cold read of the same bytes.
$path = Join-Path $store 'events.jsonl'
$bytes = [IO.File]::ReadAllBytes($path)
$lines = @(Get-OrchStoreLines $bytes)
$bytes[$lines[4].Start] = [byte][char]'#'
[IO.File]::WriteAllBytes($path, $bytes)
$stale = Read-OrchStore $store
[IO.File]::Delete((Join-Path $store 'events.checked'))
$sameBytes = Read-OrchStore $store
Check 'a flipped line behind a stale mark matches a cold read' ((Get-ResultKey $stale) -ceq (Get-ResultKey $sameBytes)) ((Get-ResultKey $stale) + ' vs ' + (Get-ResultKey $sameBytes))
Check 'the flipped line is corrupt at line 5' ([string]$stale.Health -ceq 'corrupt' -and [int]$stale.BadLine -eq 5) ([string]$stale.Health)

# 6: a broken last line after a valid mark stays tail-corrupt and keeps the mark.
$tailStore = New-Store 'tail'
$null = Read-OrchStore $tailStore
$tailMark = Get-MarkText $tailStore
[IO.File]::AppendAllText((Join-Path $tailStore 'events.jsonl'), "{`"seq`:`n", $utf8)
$tail = Read-OrchStore $tailStore
Check 'a broken last line is tail-corrupt' ([string]$tail.Health -ceq 'tail-corrupt') ([string]$tail.Health)
Check 'a broken last line is line 41' ([int]$tail.BadLine -eq 41) ([int]$tail.BadLine)
Check 'a broken last line keeps the 40 valid events' (@($tail.Events).Count -eq 40) (@($tail.Events).Count)
Check 'a broken last line keeps the old mark' ((Get-MarkText $tailStore) -ceq $tailMark)

# 7: garbage and a changed count both fall back to a cold read without throwing.
$markStore = New-Store 'mark'
$markCold = Read-OrchStore $markStore
$coldKey = Get-ResultKey $markCold
$checked = Join-Path $markStore 'events.checked'
[IO.File]::WriteAllText($checked, 'garbage', $utf8)
$garbage = Read-Safe $markStore
Check 'a garbage mark does not throw' $garbage.Ok $garbage.Error
$garbageDetail = if ($garbage.Ok) { Get-ResultKey $garbage.Store } else { $garbage.Error }
Check 'a garbage mark matches a cold read' ($garbage.Ok -and (Get-ResultKey $garbage.Store) -ceq $coldKey) $garbageDetail
$markBytes = [IO.File]::ReadAllBytes((Join-Path $markStore 'events.jsonl'))
$goodParts = (Get-OrchStoreMark $markBytes $markBytes.Length 40).Split(' ')
$goodParts[1] = '41'
[IO.File]::WriteAllText($checked, ($goodParts -join ' '), $utf8)
$wrongCount = Read-Safe $markStore
Check 'a changed count does not throw' $wrongCount.Ok $wrongCount.Error
$wrongCountDetail = if ($wrongCount.Ok) { Get-ResultKey $wrongCount.Store } else { $wrongCount.Error }
Check 'a changed count matches a cold read' ($wrongCount.Ok -and (Get-ResultKey $wrongCount.Store) -ceq $coldKey) $wrongCountDetail

# 8: an unterminated last line is read ok and never gets a mark.
$openStore = New-Store 'open' 40 $false
$openBytes = [IO.File]::ReadAllBytes((Join-Path $openStore 'events.jsonl'))
Check 'the unterminated fixture really has no final LF' ($openBytes[$openBytes.Length - 1] -ne 10)
$open = Read-OrchStore $openStore
Check 'a store whose last byte is not LF is ok with 40 events' ([string]$open.Health -ceq 'ok' -and @($open.Events).Count -eq 40) ([string]$open.Health)
Check 'a store whose last byte is not LF gets no mark' (-not [IO.File]::Exists((Join-Path $openStore 'events.checked')))

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
