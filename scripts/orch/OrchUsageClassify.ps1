# OrchUsageClassify.ps1 - which tool did a CLI call really run?
# Windows PowerShell 5.1 only. Reads command text only; never starts anything.

# Split on ; && and newlines that are outside quotes. A quoted semicolon stays in one segment.
function Split-OrchUsageCommandSegments {
    param([string] $Command)
    $text = [string]$Command
    $segments = New-Object 'System.Collections.Generic.List[string]'
    $start = 0
    $i = 0
    $n = $text.Length
    $quote = [char]0
    while ($i -lt $n) {
        $c = $text[$i]
        if ($quote -ne [char]0) {
            if ($quote -eq [char]34 -and $c -eq '`') { $i += 2; continue }
            if ($c -eq $quote) { $quote = [char]0 }
            $i++
            continue
        }
        if ($c -eq [char]39 -or $c -eq [char]34) { $quote = $c; $i++; continue }
        if ($c -eq '`') { $i += 2; continue }
        if ($c -eq ';' -or $c -eq "`n" -or $c -eq "`r") {
            $segments.Add($text.Substring($start, $i - $start))
            $i++
            while ($i -lt $n -and ($text[$i] -eq "`n" -or $text[$i] -eq "`r")) { $i++ }
            $start = $i
            continue
        }
        if ($c -eq '&' -and $i + 1 -lt $n -and $text[$i + 1] -eq '&') {
            $segments.Add($text.Substring($start, $i - $start))
            $i += 2
            $start = $i
            continue
        }
        $i++
    }
    $segments.Add($text.Substring($start))
    return @($segments.ToArray())
}

# The first token, keeping a quoted token together.
function Get-OrchUsageFirstToken {
    param([string] $Text)
    $t = ([string]$Text).TrimStart()
    if ($t.Length -eq 0) { return '' }
    if ($t[0] -eq [char]34 -or $t[0] -eq [char]39) {
        $q = $t[0]
        $j = $t.IndexOf($q, 1)
        if ($j -gt 0) { return $t.Substring(0, $j + 1) }
        return $t
    }
    $m = [regex]::Match($t, '^\S+')
    if ($m.Success) { return $m.Value }
    return ''
}

function Get-OrchUsageProgramName {
    param([string] $Token)
    $base = ''
    try { $base = [IO.Path]::GetFileName(([string]$Token).Trim([char[]](34, 39))) }
    catch { $base = ([string]$Token).Trim([char[]](34, 39)) }
    return ([string]$base).ToLowerInvariant()
}

# A powershell/pwsh call with -File names the script; the script decides the tool id.
function Get-OrchUsagePowerShellFileTool {
    param([string] $Segment)
    $m = [regex]::Match([string]$Segment, '(?i)(?:^|\s)-file\s+(?:"([^"]+)"|''([^'']+)''|(\S+))')
    if (-not $m.Success) { return $null }
    $path = $m.Groups[1].Value
    if ([string]::IsNullOrWhiteSpace($path)) { $path = $m.Groups[2].Value }
    if ([string]::IsNullOrWhiteSpace($path)) { $path = $m.Groups[3].Value }
    $base = Get-OrchUsageProgramName $path
    if ($base -eq 'orch.ps1') { return 'orch' }
    if ($base -like 'invoke-deepseek*.ps1') { return 'deepseek' }
    if ($base -like 'invoke-agy*.ps1') { return 'antigravity' }
    return 'powershell'
}

function Get-OrchUsageCommandTool {
    param([string] $Command)
    $text = ([string]$Command).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return 'other' }
    foreach ($segment in @(Split-OrchUsageCommandSegments $text)) {
        $s = ([string]$segment).Trim()
        if ([string]::IsNullOrWhiteSpace($s)) { continue }
        # A location change or an assignment is setup, not the command being timed.
        if ($s -match '^(?i)(?:set-location|cd|pushd)\b') { continue }
        if ($s -match '^(?i)\s*(?:\$env:[A-Za-z_][A-Za-z0-9_]*|\$[A-Za-z_][A-Za-z0-9_:]*)\s*=') { continue }
        $command = $s
        if ($command -match '^&\s*(.*)$') { $command = $Matches[1].Trim() }
        elseif ($command -match '^\.\s+(.*)$') { $command = $Matches[1].Trim() }
        $first = Get-OrchUsageFirstToken $command
        $base = Get-OrchUsageProgramName $first
        if ([string]::IsNullOrWhiteSpace($base)) { continue }
        if ($base.EndsWith('.ps1')) {
            if ($base -eq 'orch.ps1') { return 'orch' }
            if ($base -like 'invoke-deepseek*.ps1') { return 'deepseek' }
            if ($base -like 'invoke-agy*.ps1') { return 'antigravity' }
            return 'powershell'
        }
        if ($base -match '^(powershell|pwsh)(\.exe)?$') {
            $fileTool = Get-OrchUsagePowerShellFileTool $command
            if ($null -ne $fileTool) { return $fileTool }
            return 'powershell'
        }
        if ($base -match '^agy(\.exe)?$') { return 'antigravity' }
        if ($base -match '^blender(\.exe)?$') { return 'blender' }
        if ($base -match '^unity(\.exe)?$') { return 'unity' }
        if ($base -match '^git(\.exe)?$') { return 'git' }
        if ($base -match '^(python|python3|py)(\.exe)?$') { return 'python' }
        if ($base -match '^node(\.exe)?$') { return 'node' }
        if ($base -match '^(bash|sh|zsh)(\.exe)?$') { return 'bash' }
        return 'other'
    }
    return 'other'
}
