# OrchManagerPacketChats.ps1 - the Chats packet section and the handoff-root resolution.
# Windows PowerShell 5.1 only. Reads only INDEX.md and <name>.status.md from the handoff root.

if (-not (Test-Path function:Get-OrchHandoffRootPath)) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
$script:OrchHandoffDefaultRoot = Get-OrchHandoffRootPath
$script:OrchChatsSectionMaxBytes = 1000

function ConvertTo-OrchHandoffPath {
    param([string] $Path)
    $full = [IO.Path]::GetFullPath(([string]$Path).Trim())
    if ($full.Length -gt 3) { $full = $full.TrimEnd('\') }
    return $full
}

# -HandoffRoot wins, then <stateRoot>\handoff-root.txt (one line), then the default.
function Get-OrchManagerHandoffRoot {
    param([string] $Root, [string] $HandoffRoot = '')
    if (-not [string]::IsNullOrWhiteSpace($HandoffRoot)) { return (ConvertTo-OrchHandoffPath $HandoffRoot) }
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $file = Join-Path $Root 'handoff-root.txt'
        if ([IO.File]::Exists($file)) {
            try {
                foreach ($line in [IO.File]::ReadAllLines($file, [Text.Encoding]::UTF8)) {
                    $text = ([string]$line).Trim()
                    if ($text.Length -gt 0) { return (ConvertTo-OrchHandoffPath $text) }
                }
            } catch { }
        }
    }
    return (ConvertTo-OrchHandoffPath $script:OrchHandoffDefaultRoot)
}

function Read-OrchChatStatusFile {
    param([string] $Path)
    $status = ''; $waiting = ''; $next = ''; $present = $false
    if ([IO.File]::Exists($Path)) {
        $present = $true
        try {
            foreach ($line in [IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8)) {
                $text = [string]$line
                $m = [regex]::Match($text, '(?i)^\s*status\s*:\s*(.*?)\s*$')
                if ($m.Success) { $status = $m.Groups[1].Value; continue }
                $m = [regex]::Match($text, '(?i)^\s*waiting-on\s*:\s*(.*?)\s*$')
                if ($m.Success) { $waiting = $m.Groups[1].Value; continue }
                $m = [regex]::Match($text, '(?i)^\s*next\s*:\s*(.*?)\s*$')
                if ($m.Success) { $next = $m.Groups[1].Value; continue }
            }
        } catch { }
    }
    return [pscustomobject]@{ status = $status; waiting = $waiting; next = $next; present = $present }
}

# INDEX.md is markdown: pipe rows, table rows or "- name state status notes runs" lines.
function Get-OrchChatIndexRows {
    param([string] $Path)
    $rows = @()
    if (-not [IO.File]::Exists($Path)) { return @() }
    $order = 0
    foreach ($raw in [IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8)) {
        $line = ([string]$raw).Trim()
        if ($line.Length -eq 0 -or $line.StartsWith('#')) { continue }
        $cells = @()
        if ($line.Contains('|')) {
            $cells = @($line.Trim('|').Split('|') | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
        } else {
            $text = $line -replace '^[-*+]\s+', ''
            $cells = @($text -split '\t+|\s{2,}' | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
            if ($cells.Count -le 1) { $cells = @($text -split '\s+') }
        }
        if ($cells.Count -eq 0) { continue }
        $name = [string]$cells[0]
        $link = [regex]::Match($name, '^[-*+]?\s*\[([a-z0-9-]{1,40})\]')
        if ($link.Success) { $name = $link.Groups[1].Value }
        $name = $name -replace '^[-*+]\s+', ''
        $name = ($name -replace '^[\[`*_]+', '') -replace '[\]`*_]+$', ''
        $name = $name.Trim()
        if ($name -notmatch '^[a-z0-9-]{1,40}$') { continue }
        if ($name -in @('name', 'chat', 'area', 'chats')) { continue }
        $state = ''; $status = ''; $waiting = ''; $notes = ''; $runs = ''
        if ($cells.Count -gt 1) { $state = [string]$cells[1] }
        if ($cells.Count -gt 2) { $status = [string]$cells[2] }
        if ($cells.Count -gt 3) { $notes = [string]$cells[3] }
        if ($cells.Count -gt 4) { $runs = [string]$cells[4] }
        foreach ($cell in $cells) {
            $m = [regex]::Match($cell, '(?i)^state\s*[=:]\s*(.+)$')
            if ($m.Success) { $state = $m.Groups[1].Value; continue }
            $m = [regex]::Match($cell, '(?i)^status\s*[=:]\s*(.+)$')
            if ($m.Success) { $status = $m.Groups[1].Value; continue }
            $m = [regex]::Match($cell, '(?i)^waiting-on\s*[=:]\s*(.+)$')
            if ($m.Success) { $waiting = $m.Groups[1].Value; continue }
        }
        $rows += [pscustomobject]@{
            name = $name; state = $state; status = $status; waiting = $waiting
            notes = $notes; runs = $runs; order = $order
        }
        $order++
    }
    return @($rows)
}

# One compact line per chat, newest/most-active first, inside the ~1 KB section budget.
# The marker says exactly how many chats the section dropped.
function Get-OrchPacketChatLines {
    param([string] $Root, [string] $HandoffRoot = '')
    try {
        $handoff = Get-OrchManagerHandoffRoot -Root $Root -HandoffRoot $HandoffRoot
        if (-not [IO.Directory]::Exists($handoff)) { return @('(no handoff root)') }
        $indexPath = Join-Path $handoff 'INDEX.md'
        if (-not [IO.File]::Exists($indexPath)) { return @('(no chats)') }
        $rows = @(Get-OrchChatIndexRows $indexPath)
        if ($rows.Count -eq 0) { return @('(no chats)') }
        $items = @()
        foreach ($row in $rows) {
            $statusPath = Join-Path $handoff ($row.name + '.status.md')
            $statusFile = Read-OrchChatStatusFile $statusPath
            $state = [string]$row.state
            $status = [string]$row.status
            if (-not [string]::IsNullOrWhiteSpace($statusFile.status)) { $status = $statusFile.status }
            $waiting = [string]$statusFile.waiting
            if ([string]::IsNullOrWhiteSpace($waiting)) { $waiting = [string]$row.waiting }
            $when = [DateTime]::MinValue
            try {
                if ([IO.File]::Exists($statusPath)) { $when = [IO.File]::GetLastWriteTimeUtc($statusPath) }
            } catch { }
            $active = 0
            if (($state + ' ' + $status) -match '(?i)\b(running|active|working|starting|queued)\b') { $active = 1 }
            $items += [pscustomobject]@{
                name = $row.name; state = $state; status = $status; waiting = $waiting
                when = $when; active = $active; order = [int]$row.order
            }
        }
        $sorted = @($items | Sort-Object @{ Expression = 'active'; Descending = $true },
            @{ Expression = 'when'; Descending = $true }, @{ Expression = 'order'; Descending = $false })
        $room = $script:OrchChatsSectionMaxBytes - (Get-OrchPacketBytes "## Chats`r`n") - 2
        $lines = New-Object 'System.Collections.Generic.List[string]'
        foreach ($chat in $sorted) {
            $parts = @('-' + ' ' + $chat.name)
            if (-not [string]::IsNullOrWhiteSpace($chat.state)) { $parts += ('state=' + (Format-OrchPacketValue $chat.state 30)) }
            if (-not [string]::IsNullOrWhiteSpace($chat.status)) { $parts += ('status=' + (Format-OrchPacketValue $chat.status 40)) }
            if (-not [string]::IsNullOrWhiteSpace($chat.waiting) -and $chat.waiting -notin @('-', 'none', 'null')) {
                $parts += ('waiting-on=' + (Format-OrchPacketValue $chat.waiting 40))
            }
            $line = $parts -join ' '
            $remaining = $sorted.Count - $lines.Count - 1
            $marker = ''
            if ($remaining -gt 0) { $marker = "- ($remaining more chats dropped)" }
            $test = (@($lines) + @($line) + @($marker)) -join "`r`n"
            if ((Get-OrchPacketBytes $test) -gt $room) { break }
            $lines.Add($line)
        }
        $dropped = $sorted.Count - $lines.Count
        if ($dropped -gt 0) { $lines.Add("- ($dropped more chats dropped)") }
        return @($lines)
    } catch { return @('(chats unreadable)') }
}
