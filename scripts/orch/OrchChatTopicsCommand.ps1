# OrchChatTopicsCommand.ps1 - `orch chats` listing plus `orch chats topics` and
# `orch chats topic set`. Windows PowerShell 5.1 only. Read-only except the explicit override.
function Invoke-OrchChatsCommand {
    param([string[]] $Tokens, [string] $Root)
    $tokensIn = @($Tokens)
    if ($tokensIn.Count -ge 1 -and ($tokensIn[0] -ieq 'topics' -or ($tokensIn[0] -ieq 'topic' -and $tokensIn.Count -ge 2 -and $tokensIn[1] -ieq 'set'))) {
        return (Invoke-OrchChatTopicsCommand -Tokens $tokensIn -Root $Root)
    }
    $parsed = ConvertTo-OrchArgs $Tokens
    $sessions = Get-OrchOpt $parsed 'sessionsroot'
    $projects = Get-OrchOpt $parsed 'projectsroot'
    $rows = @(Get-OrchChatRows -StateRoot $Root -SessionsRoot $(if ($sessions) { $sessions } else { '' }) -ProjectsRoot $(if ($projects) { $projects } else { '' }))
    $lines = @()
    foreach ($r in @($rows)) {
        $lines += ([string]$r.name + ' | ' + [string]$r.state + ' | ' + [string]$r.carrier + ' | ' + [string]$r.lastActivityUtc + ' | ' + [string]$r.branch + ' | ' + [string]$r.status)
    }
    return (New-OrchOutput $lines @($rows))
}

function Invoke-OrchChatTopicsCommand {
    param([string[]] $Tokens, [string] $Root)
    $tokensIn = @($Tokens)
    if ($tokensIn.Count -ge 1 -and $tokensIn[0] -ieq 'topics') {
        if (-not (Test-Path function:Get-OrchChatTopicsReport)) {
            . (Join-Path $PSScriptRoot 'OrchChatTopics.ps1')
        }
        $report = Get-OrchChatTopicsReport $Root
        $lines = @()
        foreach ($topic in @($report.topics)) {
            $lines += ([string]$topic.label + ' (' + [string][int]$topic.count + ')')
            foreach ($name in @($topic.chats)) { $lines += ('  ' + [string]$name) }
        }
        if ($lines.Count -eq 0) { $lines = @('(no topics yet; run orch usage watch or set one with orch chats topic set)') }
        return (New-OrchOutput $lines $report)
    }
    if (-not (Test-Path function:Set-OrchChatTopicOverride)) {
        . (Join-Path $PSScriptRoot 'OrchChatTopics.ps1')
    }
    $tail = @()
    if ($tokensIn.Count -gt 2) { $tail = @($tokensIn[2..($tokensIn.Count - 1)]) }
    $parsed = ConvertTo-OrchArgs $tail
    $chat = Require-OrchValue (Get-OrchOpt $parsed 'chat') '-Chat'
    $topic = Require-OrchValue (Get-OrchOpt $parsed 'topic') '-Topic'
    $set = Set-OrchChatTopicOverride -Root $Root -Chat $chat -Topic $topic
    return (New-OrchOutput ("chat topic: " + [string]$set.chat + ' -> ' + [string]$set.topic + ' (user)') $set)
}
