# Test-UserRecord.ps1 - orch user record: one user.say, one log line, one optional ask card.
# Windows PowerShell 5.1 only. All state stays under this lab's test-state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $labRoot 'test-state') ('user-record-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$utf8 = New-Object Text.UTF8Encoding($false)
$script:passes = 0
$script:failures = 0
$script:lastError = ''
$script:lastCode = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Get-FileBase64([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return '' }
    return [Convert]::ToBase64String([IO.File]::ReadAllBytes($Path))
}
function Test-BytesStart([byte[]] $All, [byte[]] $Prefix) {
    if ($All.Length -lt $Prefix.Length) { return $false }
    for ($i = 0; $i -lt $Prefix.Length; $i++) { if ($All[$i] -ne $Prefix[$i]) { return $false } }
    return $true
}
function Invoke-Record([string[]] $Tokens, [string] $Actor = 'cli') {
    return (Invoke-UserRecord (ConvertTo-OrchArgs $Tokens) $root $Actor)
}
function Get-Snapshot {
    return [pscustomobject]@{
        Events = @((Read-OrchStore -Root $root).Events).Count
        Decisions = @((Get-OrchReadState $root).State.decisions).Count
        Log = Get-FileBase64 $logPath
    }
}
function Check-Refusal([string] $Name, [string[]] $Tokens, [int] $Expected) {
    $before = Get-Snapshot
    $code = 0
    $message = ''
    try { $null = Invoke-Record $Tokens }
    catch {
        $message = $_.Exception.Message
        $ex = $_.Exception
        while ($null -ne $ex) {
            if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit']; break }
            $ex = $ex.InnerException
        }
    }
    $after = Get-Snapshot
    Check $Name ($code -eq $Expected -and
        $after.Events -eq $before.Events -and $after.Decisions -eq $before.Decisions -and
        $after.Log -eq $before.Log) "code=$code want=$Expected error=$message"
}
function Invoke-ExpectError([scriptblock] $Block) {
    $script:lastError = ''
    $script:lastCode = 0
    try { $null = & $Block }
    catch {
        $script:lastError = $_.Exception.Message
        $ex = $_.Exception
        while ($null -ne $ex) {
            if ($ex.Data.Contains('OrchExit')) { $script:lastCode = [int]$ex.Data['OrchExit']; break }
            $ex = $ex.InnerException
        }
    }
    return $script:lastCode
}

. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreadCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchDispatch.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatAsk.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUserCommands.ps1')

$logPath = Join-Path (Join-Path $root 'logs') 'CURRENT.md'

# --- words only ---------------------------------------------------------------
$wordsOnly = Invoke-Record @('-Words', 'hello there', '-Chat', 'chat')
$says = @((Read-OrchStore -Root $root).Events | Where-Object { [string]$_.cmd -ceq 'user.say' })
Check 'words only writes one user.say and no log or card' (
    @($wordsOnly.Text).Count -eq 1 -and [string]$wordsOnly.Text[0] -eq ('recorded user.say seq=' + [string]$says[0].seq) -and
    $says.Count -eq 1 -and [string]$says[0].words -ceq 'hello there' -and [string]$says[0].chat -ceq 'chat' -and
    [int]$wordsOnly.Data.seq -eq [int]$says[0].seq -and
    $null -eq $wordsOnly.Data.logged -and $null -eq $wordsOnly.Data.askId -and
    @((Get-OrchReadState $root).State.decisions).Count -eq 0 -and
    -not [IO.File]::Exists($logPath)) "text=$(@($wordsOnly.Text) -join ' | ')"

# --- -Note: one appended line, prefix untouched, no final LF ------------------
$null = New-Item -ItemType Directory -Path (Split-Path $logPath -Parent) -Force
[IO.File]::WriteAllText($logPath, 'prefix without end', $utf8)
$before = [IO.File]::ReadAllBytes($logPath)
$noteRun = Invoke-Record @('-Words', 'note words', '-Chat', 'chat', '-Note', 'the note', '-LogFile', $logPath)
$after = [IO.File]::ReadAllBytes($logPath)
$added = [Text.Encoding]::UTF8.GetString($after, $before.Length, $after.Length - $before.Length)
$line = $added.Trim([char[]]"`r`n")
$linePattern = '^- \d{4}-\d{2}-\d{2} \d{2}:\d{2} (AEDT|AEST) chat: seq ' + [string]$noteRun.Data.seq +
    ' \(user: "note words"\) -> the note$'
Check 'a note appends one line after a line end and keeps the prefix bytes' (
    $noteRun.Data.logged -ceq $logPath -and (Test-BytesStart $after $before) -and
    $added.StartsWith("`n") -and $added.EndsWith("`n") -and
    (@(($added.Trim([char[]]"`r`n")) -split "`r?`n").Count -eq 1) -and
    $line -match $linePattern -and
    @($noteRun.Text).Count -eq 2 -and [string]$noteRun.Text[1] -eq ('logged ' + $logPath)) "added=[$added] line=[$line]"

# --- a CRLF file gets a CRLF line --------------------------------------------
[IO.File]::WriteAllText($logPath, "one`r`ntwo`r`n", $utf8)
$before = [IO.File]::ReadAllBytes($logPath)
$crlfRun = Invoke-Record @('-Words', 'crlf words', '-Chat', 'chat', '-Note', 'crlf note', '-LogFile', $logPath)
$after = [IO.File]::ReadAllBytes($logPath)
$added = [Text.Encoding]::UTF8.GetString($after, $before.Length, $after.Length - $before.Length)
Check 'a CRLF log gets a CRLF line and no extra line end' (
    (Test-BytesStart $after $before) -and $added.StartsWith('- ') -and $added.EndsWith("`r`n") -and
    (@(($added.Trim([char[]]"`r`n")) -split "`r?`n").Count -eq 1)) "added=[$added]"

# --- long words with a line break are flattened and cut ----------------------
$longLog = Join-Path (Join-Path $root 'logs') 'long.md'
[IO.File]::WriteAllText($longLog, '', $utf8)
$longWords = ('a' * 120) + "`n" + ('b' * 130)
$flat = ('a' * 120) + ' ' + ('b' * 130)
$cut = $flat.Substring(0, 200) + '...'
$longRun = Invoke-Record @('-Words', $longWords, '-Chat', 'chat', '-Note', 'long note', '-LogFile', $longLog)
$longLine = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($longLog)).Trim([char[]]"`r`n")
Check '250 words with a line break become one 200-char user field plus ...' (
    $longLine.Contains('(user: "' + $cut + '")') -and
    (@($longLine -split "`r?`n").Count -eq 1) -and
    [int]$longRun.Data.seq -gt 0) "line=[$longLine]"

# --- -Note + -Ask ------------------------------------------------------------
$askLog = Join-Path (Join-Path $root 'logs') 'ask.md'
[IO.File]::WriteAllText($askLog, "existing`n", $utf8)
$askRun = Invoke-Record @('-Words', 'ask words', '-Chat', 'askchat', '-Note', 'ask note', '-LogFile', $askLog,
    '-Ask', 'Ship it?', '-Options', 'Yes|No', '-Context', 'ctx', '-Thread', 'rc1')
$askId = [string]$askRun.Data.askId
$decision = $null
foreach ($d in @((Get-OrchReadState $root).State.decisions)) { if ([string]$d.id -ceq $askId) { $decision = $d } }
$askAdds = @((Read-OrchStore -Root $root).Events | Where-Object {
    [string]$_.cmd -ceq 'decide.add' -and [string]$_.id -ceq $askId })
$askMessages = @(Read-OrchThreadMessages -Root $root -Name 'rc1')
$askLine = [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($askLog)).Trim([char[]]"`r`n")
Check 'note plus ask records the words, the line and one open matching card' (
    @($askRun.Text).Count -eq 3 -and
    [string]$askRun.Text[0] -eq ('recorded user.say seq=' + [string]$askRun.Data.seq) -and
    [string]$askRun.Text[1] -eq ('logged ' + $askLog) -and
    [string]$askRun.Text[2] -eq ($askId + ' asked thread=rc1') -and
    $askId -match '^ask-[0-9a-f]{12}$' -and $null -ne $decision -and
    [string]$decision.state -ceq 'open' -and
    $askAdds.Count -eq 1 -and [string]$askAdds[0].kind -ceq 'chat-ask' -and
    [string]$askAdds[0].question -ceq 'Ship it?' -and
    @($askAdds[0].options).Count -eq 2 -and [string]$askAdds[0].options[0] -ceq 'Yes' -and
    [string]$askAdds[0].options[1] -ceq 'No' -and
    [string]$askAdds[0].from -ceq 'askchat' -and
    $askMessages.Count -eq 1 -and [string]$askMessages[0].route -ceq 'ask' -and
    [string]$askMessages[0].ask.question -ceq 'Ship it?' -and
    [string]$askMessages[0].ask.from -ceq 'askchat' -and
    $askLine.Contains('askchat: seq ' + [string]$askRun.Data.seq + ' (user: "ask words") -> ask note')) `
    "text=$(@($askRun.Text) -join ' | ') state=$($decision.state) question=$($askAdds[0].question)"

# --- refusals leave events, log bytes and decisions unchanged ----------------
$wordsFile = Join-Path $root 'words.txt'
[IO.File]::WriteAllText($wordsFile, 'from file', $utf8)
$missing = Join-Path (Join-Path $root 'logs') 'missing.md'
Check-Refusal 'no words is refused' @('-Chat', 'chat') 3
Check-Refusal 'both -Words and -WordsFile is refused' @('-Words', 'x', '-WordsFile', $wordsFile, '-Chat', 'chat') 3
Check-Refusal 'a two-line note is refused' @('-Words', 'x', '-Chat', 'chat', '-Note', "two`nlines", '-LogFile', $logPath) 3
Check-Refusal 'a 601-character note is refused' @('-Words', 'x', '-Chat', 'chat', '-Note', ('n' * 601), '-LogFile', $logPath) 3
Check-Refusal '-LogFile without -Note is refused' @('-Words', 'x', '-Chat', 'chat', '-LogFile', $logPath) 3
Check-Refusal 'a missing log file is refused with exit 2' @('-Words', 'x', '-Chat', 'chat', '-Note', 'n', '-LogFile', $missing) 2
Check-Refusal '-Ask without -Options is refused' @('-Words', 'x', '-Chat', 'chat', '-Ask', 'q?') 3
Check-Refusal 'four options is refused' @('-Words', 'x', '-Chat', 'chat', '-Ask', 'q?', '-Options', 'A|B|C|D') 3
Check-Refusal 'a 41-character option is refused' @('-Words', 'x', '-Chat', 'chat', '-Ask', 'q?', '-Options', ('o' * 41)) 3
Check-Refusal 'a 301-character question is refused' @('-Words', 'x', '-Chat', 'chat', '-Ask', ('q' * 301), '-Options', 'Yes|No') 3
Check 'the missing log file was never created' (-not [IO.File]::Exists($missing))

# --- daylight label helper ---------------------------------------------------
$jan = [datetime]'2025-01-15 12:00:00'
$jul = [datetime]'2025-07-15 12:00:00'
Check 'the zone helper says AEDT in January and AEST in July' (
    (Get-OrchUserRecordZone $jan) -eq 'AEDT' -and (Get-OrchUserRecordZone $jul) -eq 'AEST') `
    "jan=$(Get-OrchUserRecordZone $jan) jul=$(Get-OrchUserRecordZone $jul)"

# --- an agent actor is refused the same way user say refuses it --------------
$null = New-Item -ItemType Directory -Path (Join-Path $root 'agents\coder-a') -Force
$beforeAgent = Get-Snapshot
$recordCode = Invoke-ExpectError { Invoke-Record -Tokens @('-Words', 'agent words', '-Chat', 'chat') -Actor 'coder-a' }
$recordError = $script:lastError
$sayCode = Invoke-ExpectError {
    Invoke-UserSay (ConvertTo-OrchArgs @('-Words', 'agent words', '-Chat', 'chat')) $root 'coder-a'
}
$sayError = $script:lastError
$afterAgent = Get-Snapshot
Check 'an agent actor is refused like user say and writes nothing' (
    $recordCode -eq 2 -and $sayCode -eq 2 -and $recordError -eq $sayError -and
    $afterAgent.Events -eq $beforeAgent.Events -and $afterAgent.Decisions -eq $beforeAgent.Decisions -and
    $afterAgent.Log -eq $beforeAgent.Log) "codes=$recordCode/$sayCode record=[$recordError] say=[$sayError]"

Write-Host "user record: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
