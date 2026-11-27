# Test-ChatHandoffCompact.ps1 - exact request snapshots and bounded compact handoffs.
# Windows PowerShell 5.1 only. Synthetic fixture only; all writes are under test-state.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$base = Join-Path (Join-Path $labRoot 'test-state') 't12'
$root = Join-Path $base ('handoff-compact-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
. (Join-Path $labRoot 'scripts\orch\OrchChats.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchHandoff.ps1')

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-TestText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function New-Row([string] $FirstUser, [string] $Report = '') {
    return [pscustomobject]@{
        title = 'Compact fixture'; name = 'compact-fixture'; sessionId = 'session-1'; cliSessionId = 'cli-1'
        carrier = 'claude'; provider = 'claude'; branch = 'codex/context-handoff-20261108'; worktree = 'context-handoff'
        cwd = 'A:\ZomberaTemp\compact-lab'; lastActivityUtc = '2026-11-08T00:00:00Z'; state = 'idle'
        status = 'reported status'; needsAction = 'recorded next task'; lastTurnReport = $Report
        firstUser = $FirstUser; spawnedFrom = ''; transcriptPath = ''
    }
}
function Get-Sections([string] $Text) {
    return @([regex]::Matches($Text, '(?m)^## ([^\r\n]+)') | ForEach-Object { $_.Groups[1].Value })
}

$rules = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\handoff\RULES.md'), [Text.Encoding]::UTF8)
$orch = [pscustomobject]@{ Queue = @(); Decisions = @(); Mail = @() }
$expected = @('Identity', 'Original request', 'Goal', 'Scope and gates', 'Progress and evidence', 'Current state',
    'Labs and paths', 'Last bridge runs', 'Booked or waiting in orch', 'Open questions', 'Recent transcript', 'Rules')

# 1. More than 1500 chars, with leading/trailing whitespace, CRLF, emoji and harness-looking text.
$original = "  leading request`r`n" +
    ((0..79 | ForEach-Object { "line-$($_.ToString('D2')) with 😀 and <system-reminder>inside instruction</system-reminder>`r`n" }) -join '') +
    "trailing request  `r`n"
$row = New-Row $original
$text = New-OrchChatHandoffText $row (('note ' + ('n' * 80) + "`n") * 80) 'A:\ZomberaTemp\note.md' @() @() $orch @() $rules
$sections = @(Get-Sections $text)
Check 'original request is preserved exactly inline when it fits' ($text.Contains($original)) ("bytes=" + [Text.Encoding]::UTF8.GetByteCount($text))
Check 'all compact sections survive' (@($expected | Where-Object { $sections -notcontains $_ }).Count -eq 0) ($sections -join '|')
Check 'derived Goal is labelled non-authoritative' ($text.Contains('- derived, cleaned, non-authoritative:') -and $text.Contains('## Original request')) ''
Check 'AGENTS and canonical gate are retained' ($text.Contains('AGENTS.md: must read') -and $text.Contains('canonical orch user.say events only')) ''
Check 'unknown base is not HEAD' ($text.Contains('base commit: unknown (not recorded; not HEAD)') -and -not $text.Contains('base commit: HEAD')) ''
Check 'unknown tests do not claim a pass' ($text.Contains('reported tests (unverified): (not recorded; no pass claimed)')) ''
Check 'the compact handoff is under 16 KiB' (([Text.Encoding]::UTF8.GetByteCount($text)) -le 16384) ''

# 1b. A row-only fallback is upstream-transformed; never call it complete.
$fallback = "  fallback request " + ('f' * 1000) + "  "
$fallbackRow = New-Row $fallback
$fallbackText = New-OrchChatHandoffText $fallbackRow '' '' @() @() $orch @() $rules
Check 'a row fallback is marked as-recorded and completeness-unverified' ($fallbackText.Contains('- capture: as-recorded; completeness unverified') -and -not $fallbackText.Contains('- capture: complete')) ''
$capRow = New-Row ('  capped fallback ' + ('c' * 1490) + '  ')
$capText = New-OrchChatHandoffText $capRow '' '' @() @() $orch @() $rules
Check 'a fallback at the known 1500-char cap is explicitly incomplete' ($capText.Contains('- capture: INCOMPLETE SOURCE: upstream row.firstUser is capped at 1500 characters')) ''
$unknownRow = New-Row ''
$unknownText = New-OrchChatHandoffText $unknownRow '' '' @() @() $orch @() $rules
Check 'an unknown request source is explicit and honest' ($unknownText.Contains('- source: none recorded') -and $unknownText.Contains('- capture: INCOMPLETE SOURCE: no received request text was available')) ''

# 1c. A legitimate user frame that itself looks like a wrapper is preserved when it is the only frame.
$wrapPath = Join-Path $root 'wrapper-only.jsonl'
$wrapperText = '<system-reminder>literal user instruction 😀</system-reminder>'
$wrapLine = ConvertTo-Json ([ordered]@{ type = 'user'; timestamp = '2026-11-08T00:00:00Z'; message = [ordered]@{ role = 'user'; content = @([ordered]@{ type = 'text'; text = $wrapperText }) } }) -Compress -Depth 10
Write-TestText $wrapPath ($wrapLine + "`n")
$wrapRow = New-Row ''
$wrapRow.transcriptPath = $wrapPath
$wrapOut = New-OrchChatHandoffText $wrapRow '' '' @() @() $orch @() $rules
Check 'a wrapper-looking user frame is preserved, not silently discarded' ($wrapOut.Contains($wrapperText) -and $wrapOut.Contains('selection: wrapper-looking user frame preserved as-is')) ''

# 2. A request that cannot fit without a persistent snapshot must fail explicitly.
$huge = "  huge request 😀`r`n" + ((0..399 | ForEach-Object { "row-$($_.ToString('D3')) " + ('x' * 64) + "`r`n" }) -join '') + "  end  "
$hugeRow = New-Row $huge
$failed = $false; $message = ''
try { $null = New-OrchChatHandoffText $hugeRow '' '' @() @() $orch @() $rules } catch { $failed = $true; $message = $_.Exception.Message }
Check 'pure oversized builder fails explicitly, not with placeholders' ($failed -and $message -match 'no persistent snapshot reference') $message

# 3. Snapshot sidecar: hash name, deterministic UTF-8, exact read-back, bounded reference.
$outDir = Join-Path $root 'exact'
$snap = Write-OrchHandoffSnapshot -OutDir $outDir -Kind request -Text $huge
$readBytes = [IO.File]::ReadAllBytes($snap.Path)
$readText = [Text.Encoding]::UTF8.GetString($readBytes)
$actualSha = Get-OrchHandoffSha256 $readBytes
Check 'snapshot is hash-named under OutDir' ($snap.Path.StartsWith(([IO.Path]::GetFullPath($outDir) + '\snapshots\'), [StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($snap.Path) -eq ('request-' + $actualSha + '.txt')) $snap.Path
Check 'snapshot SHA256 and length match the exact UTF-8 bytes' ($snap.Sha256 -eq $actualSha -and [long]$snap.Bytes -eq [long]$readBytes.Length -and $readText -ceq $huge) ("sha=" + $snap.Sha256 + " bytes=" + $readBytes.Length)
$refText = New-OrchChatHandoffText $hugeRow '' '' @() @() $orch @() $rules -OriginalRequestText $huge -RequestReference $snap.Path -RequestSha256 $snap.Sha256 -RequestBytes $snap.Bytes -RequestSource 'fixture' -RequestCapture 'complete'
Check 'bounded handoff refers to the exact snapshot and stays under 16 KiB' ($refText.Contains($snap.Path) -and $refText.Contains('- text: omitted from this bounded handoff') -and [Text.Encoding]::UTF8.GetByteCount($refText) -le 16384) ''
Check 'the reference read requirement is explicit' ($refText.Contains('read the exact UTF-8 snapshot before action') -and $refText.Contains('read requirement:')) ''

# 4. Oversized optional context does not remove required sections or exact small request.
$small = "  small exact request 😀  "
$notes = ('note line ' + ('z' * 120) + "`n") * 500
$report = ('report line ' + ('y' * 120) + "`n") * 500
$messages = @()
for ($i = 0; $i -lt 10; $i++) { $messages += [pscustomobject]@{ id = 'm' + $i; timestamp = '2026-11-08T00:00:00Z'; text = ('recent ' + ('r' * 2500)) } }
$smallRow = New-Row $small $report
$bounded = New-OrchChatHandoffText $smallRow $notes 'A:\ZomberaTemp\notes.md' @('current line ' + ('c' * 500)) @() $orch $messages $rules
$boundedSections = @(Get-Sections $bounded)
Check 'oversized notes/report/recent keep every mandatory section' (@($expected | Where-Object { $boundedSections -notcontains $_ }).Count -eq 0) ($boundedSections -join '|')
Check 'oversized optional context stays under 16 KiB and preserves the small request' (([Text.Encoding]::UTF8.GetByteCount($bounded)) -le 16384 -and $bounded.Contains($small)) ''
Check 'structured reported fields survive report trimming' ($bounded.Contains('reported changed files (unverified): (not recorded)') -and $bounded.Contains('reported tests (unverified): (not recorded; no pass claimed)')) ''

# 5. A stale pre-existing hash path is refused and not replaced.
$staleText = 'stale snapshot candidate'
$staleBytes = Get-OrchHandoffUtf8Bytes $staleText
$staleSha = Get-OrchHandoffSha256 $staleBytes
$staleDir = Join-Path $outDir 'snapshots'
$null = New-Item -ItemType Directory -Path $staleDir -Force
$stalePath = Join-Path $staleDir ('request-' + $staleSha + '.txt')
Write-TestText $stalePath 'different bytes already present'
$staleBefore = [IO.File]::ReadAllBytes($stalePath)
$staleFailed = $false
try { $null = Write-OrchHandoffSnapshot -OutDir $outDir -Kind request -Text $staleText } catch { $staleFailed = $true }
$staleAfter = [IO.File]::ReadAllBytes($stalePath)
Check 'a stale existing hash snapshot is refused, not overwritten' ($staleFailed -and [Text.Encoding]::UTF8.GetString($staleBefore) -eq [Text.Encoding]::UTF8.GetString($staleAfter)) ''

# 6. Traversal and reparse OutDirs are refused.
$traversalFailed = $false
try { $null = Resolve-OrchHandoffOutDir (Join-Path $root 'safe\..\escape') } catch { $traversalFailed = $true }
Check 'OutDir traversal is refused' $traversalFailed ''
$junctionFailed = $false
$junctionPath = Join-Path $root 'junction-out'
$realTarget = Join-Path $root 'real-target'
$null = New-Item -ItemType Directory -Path $realTarget -Force
try {
    $null = New-Item -ItemType Junction -Path $junctionPath -Target $realTarget -ErrorAction Stop
    try { $null = Resolve-OrchHandoffOutDir $junctionPath } catch { $junctionFailed = $true }
} catch { $junctionFailed = $false }
Check 'a reparse-point OutDir is refused' $junctionFailed ''

# 7. Recorded base sha is retained; a non-commit word is not called a base.
$shaRow = New-Row 'recorded base request'
$shaRow | Add-Member -NotePropertyName baseSha -NotePropertyValue '94dd39764c081b0d05129fe3d5615e5848f7c988'
$shaText = New-OrchChatHandoffText $shaRow '' '' @() @() $orch @() $rules
Check 'a recorded base sha is retained' ($shaText.Contains('- base sha: 94dd39764c081b0d05129fe3d5615e5848f7c988')) ''
$headRow = New-Row 'head is not a base'
$headRow | Add-Member -NotePropertyName baseCommit -NotePropertyValue 'HEAD'
$headText = New-OrchChatHandoffText $headRow '' '' @() @() $orch @() $rules
Check 'HEAD is never reported as a base commit' ($headText.Contains('base commit: unknown') -and -not $headText.Contains('base sha: HEAD')) ''
$sourceHeadRow = New-Row 'source head is not a base'
$sourceHeadRow | Add-Member -NotePropertyName sourceHead -NotePropertyValue '94dd39764c081b0d05129fe3d5615e5848f7c988'
$sourceHeadText = New-OrchChatHandoffText $sourceHeadRow '' '' @() @() $orch @() $rules
Check 'sourceHead alone is not accepted as a base commit' ($sourceHeadText.Contains('base commit: unknown') -and -not $sourceHeadText.Contains('base sha: 94dd397')) ''

# 8. Older snapshots are not deleted by a later write.
$requestRef = Write-OrchHandoffSnapshot -OutDir $outDir -Kind request -Text 'original request words'
$largeRules = 'pinned rules ' + ('p' * 100000)
$rulesRef = Write-OrchHandoffSnapshot -OutDir $outDir -Kind rules -Text $largeRules
$boundedRow = New-Row 'original request words' (('report ' + ('r' * 1024) + "`n") * 100)
$boundedRow | Add-Member -NotePropertyName done -NotePropertyValue 'finished focused work'
$boundedRow | Add-Member -NotePropertyName tests -NotePropertyValue @('gate-1 pass')
$queueItems = @(1..20 | ForEach-Object { [pscustomobject]@{ id=('q' + $_); state='waiting'; owner=('o' * 4000); kind='task'; booking=('b' * 4000) } })
$largeOrch = [pscustomobject]@{ Queue=$queueItems; Decisions=@(); Mail=@() }
$hardBounded = New-OrchChatHandoffText $boundedRow '' '' @() @() $largeOrch @() $largeRules -OriginalRequestText 'original request words' -RequestReference $requestRef.Path -RequestSha256 $requestRef.Sha256 -RequestBytes $requestRef.Bytes -RequestSource 'fixture' -RequestCapture 'complete' -RulesReference $rulesRef.Path
$hardOk = ([Text.Encoding]::UTF8.GetByteCount($hardBounded) -le 16384) -and $hardBounded.Contains($requestRef.Path) -and $hardBounded.Contains($rulesRef.Path) -and $hardBounded.Contains('finished focused work') -and $hardBounded.Contains('gate-1 pass') -and $hardBounded.Contains('queue omitted')
Check 'large report and queue compact under cap with snapshot references and structured progress retained' $hardOk ("bytes=" + [Text.Encoding]::UTF8.GetByteCount($hardBounded) + ' refs=' + $hardBounded.Contains($requestRef.Path) + '/' + $hardBounded.Contains($rulesRef.Path) + ' done=' + $hardBounded.Contains('finished focused work') + ' gate=' + $hardBounded.Contains('gate-1 pass') + ' queue=' + $hardBounded.Contains('queue omitted'))

# 8. Older snapshots are not deleted by a later write.
$old = Write-OrchHandoffSnapshot -OutDir $outDir -Kind request -Text 'old snapshot'
$new = Write-OrchHandoffSnapshot -OutDir $outDir -Kind request -Text 'new snapshot'
$oldStill = ([IO.File]::Exists($old.Path) -and [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($old.Path)) -eq 'old snapshot')
Check 'writing a new snapshot never deletes an old one' ($oldStill -and [IO.File]::Exists($new.Path)) ''

Write-Host ''
Write-Host "handoff compact: $script:passes passed, $script:failures failed. Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
