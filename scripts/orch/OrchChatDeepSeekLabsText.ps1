# OrchChatDeepSeekLabsText.ps1 - text caps for the DeepSeek lab rows embedded in the page.
# Split out of OrchChatDeepSeekLabs.ps1 to keep each partial under 500 lines.
# Windows PowerShell 5.1 only. Never launches, writes a run or calls a provider.
if (-not (Get-Variable -Name OrchChatDeepSeekLabTextLimit -Scope Script -ErrorAction SilentlyContinue)) {
    $script:OrchChatDeepSeekLabTextLimit = 160
    $script:OrchChatDeepSeekLabRunLimit = 60
}

function Limit-OrchChatDeepSeekLabText {
    param([string] $Text, [int] $Limit = -1)
    if ($Limit -lt 0) { $Limit = $script:OrchChatDeepSeekLabTextLimit }
    $value = [string]$Text
    if ($Limit -le 0 -or $value.Length -le $Limit) { return $value }
    if ($Limit -le 3) { return $value.Substring(0, $Limit) }
    return $value.Substring(0, $Limit - 3).TrimEnd() + '...'
}

function Add-OrchChatDeepSeekLabOlderNote {
    param([string] $Title, [int] $Older, [int] $Limit = -1)
    if ($Limit -lt 0) { $Limit = $script:OrchChatDeepSeekLabTextLimit }
    $note = ' (' + [string]$Older + ' older runs)'
    $text = [string]$Title
    if ($Limit -le 0 -or ($text.Length + $note.Length) -le $Limit) { return $text + $note }
    $available = [Math]::Max(0, $Limit - $note.Length - 3)
    if ($available -le 0) { return $note.TrimStart() }
    $base = $text
    if ($base.Length -gt $available) { $base = $base.Substring(0, $available).TrimEnd() }
    return $base + $note + '...'
}

function Format-OrchChatDeepSeekLabTitle {
    param([string] $LabName, [string] $BriefTitle, [int] $Limit = -1)
    if ($Limit -lt 0) { $Limit = $script:OrchChatDeepSeekLabTextLimit }
    $brief = [string]$BriefTitle
    $brief = [regex]::Replace($brief, '^Brief\s+[^:]+:\s*', '')
    if ([string]::IsNullOrWhiteSpace($brief)) { $brief = 'DeepSeek runs' }
    $title = ([string]$LabName).Trim() + ' - ' + $brief.Trim()
    return (Limit-OrchChatDeepSeekLabText -Text $title -Limit $Limit)
}

function Format-OrchChatDeepSeekLabRunTitle {
    param($Run, [int] $Limit = -1)
    if ($Limit -lt 0) { $Limit = $script:OrchChatDeepSeekLabTextLimit }
    $head = [string](Get-OrchChatDeepSeekLabValue $Run 'TaskHead' '')
    $head = [regex]::Replace($head, '^#+\s*', '').Trim()
    if ([string]::IsNullOrWhiteSpace($head)) { $head = 'run ' + [string](Get-OrchChatDeepSeekLabValue $Run 'Name' '') }
    return (Limit-OrchChatDeepSeekLabText -Text $head -Limit $Limit)
}
