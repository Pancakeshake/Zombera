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

function Invoke-UserClick {
    param($Parsed, [string] $Root, [string] $Actor)
    Require-OrchActor $Actor
    if (-not $Parsed.Options.ContainsKey('words')) { Throw-Orch 3 'usage: -Words is required' }
    $words = [string]$Parsed.Options['words']
    $action = Get-OrchOpt $Parsed 'action'
    $r = Invoke-OrchMutation -Root $Root -Actor $Actor -Build {
        param($state, $events)
        return [ordered]@{ cmd = 'user.click'; words = $words; action = $action }
    }
    return (New-OrchOutput "recorded user.click seq=$($r.Event.seq)" $r.Event)
}
