# OrchChatsText.ps1 - text clean-up shared by the chat rows and the handoff writer.
# Windows PowerShell 5.1 only. Pure string helpers; no I/O.

function Remove-OrchHarnessWrapper {
    # H1: harness wrappers are not the user's words. Drop system-reminder/ide blocks with
    # their contents; drop command/pasted_content tags but keep the text the user typed.
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $t = [string]$Text
    $t = [regex]::Replace($t, '(?is)<system-reminder\b[^>]*>.*?</system-reminder\s*>', '')
    $t = [regex]::Replace($t, '(?is)<system-reminder\b[^>]*/>', '')
    $t = [regex]::Replace($t, '(?is)<ide_[a-z0-9_-]+\b[^>]*>.*?</ide_[a-z0-9_-]+\s*>', '')
    $t = [regex]::Replace($t, '(?is)<ide_[a-z0-9_-]+\b[^>]*/>', '')
    $t = [regex]::Replace($t, '(?is)</?(?:command-[a-z0-9_-]+|local-command-[a-z0-9_-]+|pasted_content)\b[^>]*>', '')
    return ($t.Trim())
}

function Get-OrchHandoffSpawn {
    # H2: session metadata can point a chat at its own title; never print that as a parent.
    param($Row)
    if ($null -eq $Row) { return '' }
    $spawn = [string]$Row.spawnedFrom
    if ($spawn -ieq [string]$Row.title -or $spawn -ieq [string]$Row.name -or $spawn -ieq [string]$Row.sessionId) { return '' }
    return $spawn
}
