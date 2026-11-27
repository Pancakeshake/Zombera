# OrchUserCommands.ps1 - the user's own words and clicks.
# Windows PowerShell 5.1 only. `-WordsFile` exists because a shell re-quotes -Words.

function Read-OrchWordsFile {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { Throw-Orch 3 'usage: -WordsFile needs a path' }
    $full = [IO.Path]::GetFullPath($Path)
    if (-not [IO.File]::Exists($full)) { Throw-Orch 3 "usage: -WordsFile not found: $Path" }
    $text = [IO.File]::ReadAllText($full, [Text.Encoding]::UTF8)
    return ($text -replace '(\r\n|\n|\r)$', '')
}

function Invoke-UserSay {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    Assert-OrchNotAgentActor $Root $Actor 'write user.say'
    $hasWords = $Parsed.Options.ContainsKey('words')
    $hasFile = $Parsed.Options.ContainsKey('wordsfile')
    if ($hasWords -eq $hasFile) { Throw-Orch 3 'usage: exactly one of -Words or -WordsFile is required' }
    if ($hasWords) { $words = [string]$Parsed.Options['words'] }
    else { $words = Read-OrchWordsFile ([string]$Parsed.Options['wordsfile']) }
    $chat = Require-OrchValue (Require-OrchOpt $Parsed 'chat') '-Chat'
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        return [ordered]@{ cmd = 'user.say'; words = $words; chat = $chat }
    }
    return (New-OrchOutput "recorded user.say seq=$($r.Event.seq)" $r.Event)
}

# AUS Eastern: AEDT in daylight time, AEST otherwise. Takes a wall-clock date in that zone.
function Get-OrchUserRecordZone {
    param([datetime] $When)
    $tz = [TimeZoneInfo]::FindSystemTimeZoneById('AUS Eastern Standard Time')
    if ($tz.IsDaylightSavingTime($When)) { return 'AEDT' }
    return 'AEST'
}

function Format-OrchUserRecordLogLine {
    param([string] $Chat, [int] $Seq, [string] $Words, [string] $Note)
    $tz = [TimeZoneInfo]::FindSystemTimeZoneById('AUS Eastern Standard Time')
    $now = [TimeZoneInfo]::ConvertTime([DateTimeOffset]::UtcNow, $tz)
    $flat = ([string]$Words) -replace '(\r\n|\n|\r|\t)', ' '
    if ($flat.Length -gt 200) { $flat = $flat.Substring(0, 200) + '...' }
    $stamp = $now.ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    return ('- ' + $stamp + ' ' + (Get-OrchUserRecordZone $now.DateTime) + ' ' + $Chat +
        ': seq ' + [string]$Seq + ' (user: "' + $flat + '") -> ' + $Note)
}

# Append only: the existing bytes are read to pick the line end, never rewritten.
function Add-OrchUserRecordLogLine {
    param([string] $Path, [string] $Line)
    $bytes = [IO.File]::ReadAllBytes($Path)
    $crlf = $false
    for ($i = 0; $i -lt ($bytes.Length - 1); $i++) {
        if ($bytes[$i] -eq 13 -and $bytes[$i + 1] -eq 10) { $crlf = $true; break }
    }
    $eol = "`n"
    if ($crlf) { $eol = "`r`n" }
    $text = ''
    if ($bytes.Length -gt 0 -and $bytes[$bytes.Length - 1] -ne 10) { $text += $eol }
    $text += $Line + $eol
    [IO.File]::AppendAllText($Path, $text, (New-Object Text.UTF8Encoding($false)))
}

function Invoke-UserRecord {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    Assert-OrchNotAgentActor $Root $Actor 'write user.say'
    $hasWords = $Parsed.Options.ContainsKey('words')
    $hasFile = $Parsed.Options.ContainsKey('wordsfile')
    if ($hasWords -eq $hasFile) { Throw-Orch 3 'usage: exactly one of -Words or -WordsFile is required' }
    if ($hasWords) { $words = [string]$Parsed.Options['words'] }
    else { $words = Read-OrchWordsFile ([string]$Parsed.Options['wordsfile']) }
    $chat = Require-OrchValue (Require-OrchOpt $Parsed 'chat') '-Chat'

    $hasNote = $Parsed.Options.ContainsKey('note')
    $hasLog = $Parsed.Options.ContainsKey('logfile')
    if ($hasLog -and -not $hasNote) { Throw-Orch 3 'user record: -LogFile needs -Note' }
    $note = ''
    $logPath = $null
    if ($hasNote) {
        $note = ([string]$Parsed.Options['note']).Trim()
        if ($note.Length -lt 1 -or $note.Length -gt 600) {
            Throw-Orch 3 'user record: -Note must be 1..600 characters'
        }
        if ($note -match '[\x00-\x1f\x7f]') {
            Throw-Orch 3 'user record: -Note must be one line without control characters'
        }
        if ($hasLog) { $logPath = [IO.Path]::GetFullPath([string]$Parsed.Options['logfile']) }
        else { $logPath = [IO.Path]::GetFullPath((Join-Path $Root 'artifacts\agent-bridge\CURRENT.md')) }
        if (-not [IO.File]::Exists($logPath)) { Throw-Orch 2 ('user record: log file not found: ' + $logPath) }
    }

    $hasAsk = $Parsed.Options.ContainsKey('ask')
    $hasOptions = $Parsed.Options.ContainsKey('options')
    $hasContext = $Parsed.Options.ContainsKey('context')
    $hasThread = $Parsed.Options.ContainsKey('thread')
    $hasFrom = $Parsed.Options.ContainsKey('from')
    if ($hasAsk -and -not $hasOptions) { Throw-Orch 3 'user record: -Ask needs -Options' }
    if (-not $hasAsk -and ($hasOptions -or $hasContext -or $hasThread -or $hasFrom)) {
        Throw-Orch 3 'user record: -Options, -Context, -Thread and -From need -Ask'
    }
    $askText = ''
    $askOptions = ''
    $askContext = ''
    $askThread = ''
    $askFrom = ''
    if ($hasAsk) {
        if (-not (Test-Path function:Invoke-OrchChatAskCommand)) { . (Join-Path $PSScriptRoot 'OrchChatAsk.ps1') }
        $askText = Get-OrchChatAskText ([string]$Parsed.Options['ask']) '-Ask' 300
        $null = Get-OrchChatAskOptionList $Parsed.Options
        $askOptions = [string]$Parsed.Options['options']
        $askContext = Get-OrchChatAskContext $Parsed.Options
        $askThread = Get-OrchChatAskThread $Parsed.Options
        Assert-OrchThreadName $askThread | Out-Null
        $fromOpts = @{ from = $chat }
        if ($hasFrom) { $fromOpts['from'] = [string]$Parsed.Options['from'] }
        $askFrom = Get-OrchChatAskFrom $fromOpts
    }

    $say = Invoke-UserSay $Parsed $Root $Actor
    $seq = [int]$say.Data.seq
    $lines = @('recorded user.say seq=' + [string]$seq)
    $logged = $null
    if ($hasNote) {
        $line = Format-OrchUserRecordLogLine $chat $seq $words $note
        try { Add-OrchUserRecordLogLine $logPath $line }
        catch {
            $code = 2
            $ex = $_.Exception
            while ($null -ne $ex) {
                if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit']; break }
                $ex = $ex.InnerException
            }
            Throw-Orch $code ('user record: user.say seq=' + [string]$seq + ' is recorded; log append failed: ' + $_.Exception.Message)
        }
        $logged = $logPath
        $lines += ('logged ' + $logPath)
    }
    $askId = $null
    if ($hasAsk) {
        $askTokens = @('-Question', $askText, '-Options', $askOptions)
        if ($hasContext) { $askTokens += @('-Context', $askContext) }
        if ($hasThread) { $askTokens += @('-Thread', $askThread) }
        $askTokens += @('-From', $askFrom)
        try { $ask = Invoke-OrchChatAskCommand -Tokens $askTokens -Root $Root -Actor $Actor }
        catch {
            $code = 2
            $ex = $_.Exception
            while ($null -ne $ex) {
                if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit']; break }
                $ex = $ex.InnerException
            }
            Throw-Orch $code ('user record: user.say seq=' + [string]$seq + ' is recorded; ask failed: ' + $_.Exception.Message)
        }
        $askId = [string]$ask.Data.id
        $lines += [string]$ask.Text
    }
    return (New-OrchOutput $lines ([ordered]@{ seq = $seq; logged = $logged; askId = $askId }))
}

function Invoke-UserClick {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    Assert-OrchNotAgentActor $Root $Actor 'write user.click'
    if (-not $Parsed.Options.ContainsKey('words')) { Throw-Orch 3 'usage: -Words is required' }
    $words = [string]$Parsed.Options['words']
    $action = Get-OrchOpt $Parsed 'action'
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        return [ordered]@{ cmd = 'user.click'; words = $words; action = $action }
    }
    return (New-OrchOutput "recorded user.click seq=$($r.Event.seq)" $r.Event)
}
