# OrchChatStatusRows.ps1 - `.status.md` rows from the handoff folder, extracted from
# OrchChats.ps1 to keep the loader under the repository line limit.
# Windows PowerShell 5.1 only. Read-only.

function Get-OrchChatStatusLine {
    param([string] $Text, [int] $Max = 200)
    $line = ([string]$Text) -replace "`r?`n", ' '
    $line = $line.Trim()
    if ($line.Length -gt $Max) { $line = $line.Substring(0, $Max).TrimEnd() }
    return $line
}

function Get-OrchChatStatusFileRows {
    param([string] $HandoffRoot)
    $rows = @()
    if ([string]::IsNullOrWhiteSpace($HandoffRoot) -or -not [IO.Directory]::Exists($HandoffRoot)) { return @() }
    foreach ($file in @(Get-ChildItem -LiteralPath $HandoffRoot -File -Filter '*.status.md' -ErrorAction SilentlyContinue)) {
        $name = [IO.Path]::GetFileNameWithoutExtension($file.Name)
        if ($name.EndsWith('.status', [StringComparison]::OrdinalIgnoreCase)) { $name = $name.Substring(0, $name.Length - 7) }
        $lines = @([IO.File]::ReadAllLines($file.FullName, [Text.Encoding]::UTF8))
        $status = ''; $waiting = ''; $next = ''; $runDirs = ''
        foreach ($line in $lines) {
            if ($status -eq '' -and $line -match '^\s*status:\s*(.*)$') { $status = [string]$Matches[1] }
            elseif ($waiting -eq '' -and $line -match '^\s*waiting-on:\s*(.*)$') { $waiting = [string]$Matches[1] }
            elseif ($next -eq '' -and $line -match '^\s*next:\s*(.*)$') { $next = [string]$Matches[1] }
            elseif ($runDirs -eq '' -and $line -match '^\s*run-dirs:\s*(.*)$') { $runDirs = [string]$Matches[1] }
        }
        if ([string]::IsNullOrWhiteSpace($waiting) -or $waiting.Trim() -match '^(?i)(none|-|no)$') { $waiting = '' }
        $rows += [ordered]@{
            name = $name; title = $name; sessionId = ''; cliSessionId = ''; branch = ''; worktreeName = ''
            cwd = ''; originCwd = ''; lastActivityUtc = $file.LastWriteTimeUtc.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
            state = $(if (-not [string]::IsNullOrWhiteSpace($waiting)) { 'waiting' } else { 'idle' })
            turns = 0; status = (Get-OrchChatStatusLine $status); needsAction = $waiting
            spawnedFromTitle = ''; spawnedFromId = ''; transcriptPath = ''; carrier = 'deepseek'
            statusFile = $file.FullName; next = $next; runDirs = $runDirs
        }
    }
    return @($rows)
}
