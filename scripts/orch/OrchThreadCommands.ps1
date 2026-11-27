# OrchThreadCommands.ps1 - `orch chat` CLI. Windows PowerShell 5.1 only.
# Options are parsed here so -Show and -State stay value-less without touching shared parsers.

if (-not (Test-Path function:Send-OrchThreadMessage)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Get-OrchChatState)) { . (Join-Path $PSScriptRoot 'OrchThreadState.ps1') }

function ConvertTo-OrchThreadOptions {
    param([string[]] $Tokens)
    $flags = @('show', 'state', 'help')
    $opts = @{}
    $pos = @()
    if ($null -ne $Tokens) {
        for ($i = 0; $i -lt $Tokens.Count; $i++) {
            $t = [string]$Tokens[$i]
            if ($t -match '^-([A-Za-z][A-Za-z0-9]*)$') {
                $name = $Matches[1].ToLowerInvariant()
                if ($name -in $flags) { $opts[$name] = 'true'; continue }
                if ($i + 1 -ge $Tokens.Count -or ([string]$Tokens[$i + 1]).StartsWith('-')) {
                    $opts[$name] = 'true'
                    continue
                }
                $i++
                $opts[$name] = [string]$Tokens[$i]
            } else { $pos += $t }
        }
    }
    return [pscustomobject]@{ Positionals = @($pos); Options = $opts }
}

function Get-OrchThreadStateJson {
    param([string] $Root)
    $chat = Get-OrchChatState -Root $Root
    $out = [ordered]@{
        chat = $chat; generatedUtc = $chat.generatedUtc; serverMode = $chat.serverMode
        mode = $chat.mode; sidebar = $chat.sidebar; board = $chat.board; info = $chat.info
        orch = $chat.orch; threads = (Get-OrchThreadSummary $Root)
    }
    return (ConvertTo-Json -InputObject $out -Depth 20 -Compress)
}

function Invoke-OrchThreadCommand {
    param([string] $Name, [string[]] $Tokens, [string] $Root, [string] $Actor = 'cli')
    $parsed = ConvertTo-OrchThreadOptions $Tokens
    $opts = $parsed.Options
    if ($opts.ContainsKey('help')) {
        return (New-OrchOutput @('usage: orch chat <name> -Text <text> [-Route auto|deepseek|claude|codex|antigravity]',
            '       orch chat <name> -Show [-Last N]',
            '       orch chat -State',
            '       orch chat -Brain claude|deepseek|codex|antigravity [-Session <cli id>]') ([ordered]@{ help = $true }))
    }
    if ($opts.ContainsKey('brain')) {
        $value = [string]$opts['brain']
        $session = ''
        if ($opts.ContainsKey('session')) { $session = [string]$opts['session'] }
        if ($value -eq 'true' -or [string]::IsNullOrWhiteSpace($value)) {
            $brain = Get-OrchThreadBrain -Root $Root
            return (New-OrchOutput (@('brain=' + $brain.brain, 'claudeSession=' + $brain.claudeSession, 'codexSession=' + $brain.codexSession, 'antigravitySession=' + $brain.antigravitySession)) $brain)
        }
        $set = Set-OrchThreadBrain -Root $Root -Brain $value -Session $session
        return (New-OrchOutput ('brain=' + $set.brain + ' claudeSession=' + $set.claudeSession + ' codexSession=' + $set.codexSession + ' antigravitySession=' + $set.antigravitySession) $set)
    }
    if ($opts.ContainsKey('state')) {
        $json = Get-OrchThreadStateJson $Root
        return (New-OrchOutput $json ([ordered]@{ json = $json }))
    }
    if ([string]::IsNullOrWhiteSpace($Name)) { Throw-Orch 3 'chat: a thread name or -State is required' }
    Assert-OrchThreadName $Name | Out-Null
    if ($opts.ContainsKey('show')) {
        $last = 20
        if ($opts.ContainsKey('last')) {
            if (-not [int]::TryParse([string]$opts['last'], [ref]$last) -or $last -lt 1 -or $last -gt 500) {
                Throw-Orch 3 'chat: -Last must be 1..500'
            }
        }
        $messages = @(Read-OrchThreadMessages -Root $Root -Name $Name -Last $last)
        $lines = @()
        if ($messages.Count -eq 0) { $lines += '(no messages)' }
        foreach ($m in $messages) {
            $lines += ('[' + [string]$m.utc + '] ' + [string]$m.from + ' (' + [string]$m.route + '):')
            $lines += [string]$m.text
        }
        return (New-OrchOutput $lines ([ordered]@{ name = $Name; messages = @($messages) }))
    }
    $text = ''
    if ($opts.ContainsKey('text')) { $text = [string]$opts['text'] }
    if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 3 'chat: -Text is required (or -Show/-State)' }
    $route = 'auto'
    if ($opts.ContainsKey('route')) { $route = [string]$opts['route'] }
    if ([string]::IsNullOrWhiteSpace($Actor)) { $Actor = 'cli' }
    $sent = Send-OrchThreadMessage -Root $Root -Name $Name -Text $text -Route $route -Actor $Actor
    $line = $Name + ' ' + [string]$sent.status + ' id=' + [string]$sent.id + ' route=' + [string]$sent.route
    if (-not [string]::IsNullOrWhiteSpace([string]$sent.note)) { $line += ' note=' + [string]$sent.note }
    return (New-OrchOutput $line $sent)
}
