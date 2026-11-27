# OrchPlaygroundSessions.ps1 - Fast bounded tail reader for live Claude Desktop sessions.
# Reads ONLY the tail of recently modified session .jsonl files under ~/.claude/projects/
# (using FileShare.ReadWrite, never locking active sessions) to extract each live session's
# real title, active tool, active subagent count, latest assistant update, and live
# mcp__ccd_turn__update_plan / TodoWrite checklist items.
# Windows PowerShell 5.1 only.

$script:OrchPgSessionsCache = $null
$script:OrchPgSessionsCacheUtc = [DateTime]::MinValue

function Read-OrchPgTailText {
    param([string] $Path, [int] $MaxBytes = 3145728)
    $fs = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $len = $fs.Length
        if ($len -le 0) { return '' }
        $take = [int][Math]::Min([long]$MaxBytes, $len)
        if ($len -gt $take) { $null = $fs.Seek($len - $take, [IO.SeekOrigin]::Begin) }
        $buf = New-Object byte[] $take
        $read = $fs.Read($buf, 0, $take)
        return [Text.Encoding]::UTF8.GetString($buf, 0, $read)
    } catch { return '' }
    finally { if ($null -ne $fs) { $fs.Dispose() } }
}

function Get-OrchPgClaudeSessionSummary {
    param([IO.FileInfo] $File, [DateTime] $NowUtc)
    $id = [IO.Path]::GetFileNameWithoutExtension($File.Name)
    $ageSec = [int][Math]::Max(0, [Math]::Round(($NowUtc - $File.LastWriteTimeUtc).TotalSeconds))
    $tail = Read-OrchPgTailText -Path $File.FullName -MaxBytes 3145728
    if ([string]::IsNullOrWhiteSpace($tail)) { return $null }

    $title = ''
    $mTitle = [regex]::Matches($tail, '"customTitle"\s*:\s*"((?:[^"\\]|\\.)*)"')
    if ($mTitle.Count -gt 0) {
        try { $title = ConvertFrom-Json ('"' + $mTitle[$mTitle.Count - 1].Groups[1].Value + '"') } catch { $title = $mTitle[$mTitle.Count - 1].Groups[1].Value }
    }
    if ([string]::IsNullOrWhiteSpace($title)) {
        $head = Read-OrchPgTailText -Path $File.FullName -MaxBytes 16384
        $mHead = [regex]::Match($head, '"customTitle"\s*:\s*"((?:[^"\\]|\\.)*)"')
        if ($mHead.Success) {
            try { $title = ConvertFrom-Json ('"' + $mHead.Groups[1].Value + '"') } catch { $title = $mHead.Groups[1].Value }
        }
    }

    # Extract latest plan checklist (mcp__ccd_turn__update_plan or TodoWrite)
    $checklist = @()
    $planHits = [regex]::Matches($tail, '"(?:items|todos)"\s*:\s*(\[\s*\{[^\]]*?"content"[^\]]*?\])')
    if ($planHits.Count -gt 0) {
        $rawArr = $planHits[$planHits.Count - 1].Groups[1].Value
        try {
            $parsed = ConvertFrom-Json -InputObject $rawArr -ErrorAction Stop
            foreach ($it in @($parsed | Select-Object -First 8)) {
                if ($null -eq $it -or [string]::IsNullOrWhiteSpace([string]$it.content)) { continue }
                $checklist += [pscustomobject][ordered]@{
                    content = ([string]$it.content).Trim()
                    status  = ([string]$it.status).Trim().ToLowerInvariant()
                }
            }
        } catch { }
    }

    # Scan last ~20 lines for latest assistant text, active tool call, and wrap_up state
    $lines = $tail -split "`r?`n"
    $startIdx = [Math]::Max(1, $lines.Length - 45)
    $lastText = ''; $lastTool = ''; $lastToolDetail = ''; $wrappedUp = $false; $lastStop = ''
    for ($i = $startIdx; $i -lt $lines.Length; $i++) {
        $ln = $lines[$i]
        if ([string]::IsNullOrWhiteSpace($ln) -or $ln.Length -gt 65536) { continue }
        if ($ln.IndexOf('"type":"assistant"') -lt 0 -and $ln.IndexOf('"type": "assistant"') -lt 0) { continue }
        try {
            $obj = ConvertFrom-Json -InputObject $ln -ErrorAction Stop
            if ($null -eq $obj.message) { continue }
            if ($null -ne $obj.message.stop_reason) { $lastStop = [string]$obj.message.stop_reason }
            foreach ($c in @($obj.message.content)) {
                if ($null -eq $c) { continue }
                if ([string]$c.type -eq 'text' -and -not [string]::IsNullOrWhiteSpace([string]$c.text)) {
                    $t = ([regex]::Replace(([string]$c.text).Trim(), '\s+', ' '))
                    if ($t.Length -gt 240) { $t = $t.Substring(0, 237) + '...' }
                    $lastText = $t
                } elseif ([string]$c.type -eq 'tool_use') {
                    $tn = [string]$c.name
                    if ($tn -eq 'mcp__ccd_turn__wrap_up') {
                        $wrappedUp = $true; $lastTool = 'wrap_up'; $lastToolDetail = ''
                    } elseif ($tn -ne 'mcp__ccd_turn__update_plan' -and $tn -ne 'TodoWrite') {
                        $wrappedUp = $false; $lastTool = $tn
                        $det = ''
                        if ($null -ne $c.input) {
                            foreach ($k in @('description', 'command', 'pattern', 'file_path', 'prompt')) {
                                $p = $c.input.PSObject.Properties[$k]
                                if ($null -ne $p -and -not [string]::IsNullOrWhiteSpace([string]$p.Value)) {
                                    $det = ([regex]::Replace(([string]$p.Value).Trim(), '\s+', ' '))
                                    break
                                }
                            }
                        }
                        if ($det.Length -gt 96) { $det = $det.Substring(0, 93) + '...' }
                        $lastToolDetail = $det
                    }
                }
            }
        } catch { }
    }

    # Count active subagents modified in last 15 minutes
    $subCount = 0
    $subDir = Join-Path (Join-Path $File.DirectoryName $id) 'subagents'
    if ([IO.Directory]::Exists($subDir)) {
        try {
            foreach ($sf in [IO.Directory]::GetFiles($subDir, 'agent-*.jsonl')) {
                $sAge = ($NowUtc - ([IO.File]::GetLastWriteTimeUtc($sf))).TotalSeconds
                if ($sAge -le 900) { $subCount++ }
            }
        } catch { }
    }

    $isWaiting = ($lastTool -eq 'Monitor') -or ($lastText -match 'heavy=wait|waiting for|CPU is at')
    $isRunning = (-not $wrappedUp) -and ($ageSec -le 900 -or $subCount -gt 0)
    $status = if ($wrappedUp) { 'Completed' } elseif ($isWaiting -and $ageSec -gt 120) { 'Waiting' } elseif ($isRunning) { 'Running' } else { 'Idle' }

    return [pscustomobject][ordered]@{
        id              = $id
        title           = if (-not [string]::IsNullOrWhiteSpace($title)) { $title } else { ('Claude session ' + $id.Substring(0, 8)) }
        status          = $status
        running         = [bool]($isRunning -and -not $wrappedUp)
        ageSeconds      = $ageSec
        lastUtc         = $File.LastWriteTimeUtc.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
        activeTool      = if (-not [string]::IsNullOrWhiteSpace($lastToolDetail)) { ($lastTool + ': ' + $lastToolDetail) } else { $lastTool }
        summary         = $lastText
        activeSubagents = $subCount
        checklist       = @($checklist)
    }
}

function Get-OrchPlaygroundLiveSessions {
    param([int] $MaxSessions = 8, [int] $MaxAgeMinutes = 45, [int] $CacheSeconds = 5)
    $now = [DateTime]::UtcNow
    if ($null -ne $script:OrchPgSessionsCache -and ($now - $script:OrchPgSessionsCacheUtc).TotalSeconds -lt $CacheSeconds) {
        return @($script:OrchPgSessionsCache)
    }
    $projDir = Join-Path (Join-Path (Join-Path $env:USERPROFILE '.claude') 'projects') 'A--Zombera'
    if (-not [IO.Directory]::Exists($projDir)) { return @() }
    $cutoff = $now.AddMinutes(-$MaxAgeMinutes)
    $files = @(Get-ChildItem -LiteralPath $projDir -Filter '*.jsonl' -File -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTimeUtc -ge $cutoff } |
        Sort-Object LastWriteTimeUtc -Descending |
        Select-Object -First $MaxSessions)
    $out = @()
    foreach ($f in $files) {
        $item = Get-OrchPgClaudeSessionSummary -File $f -NowUtc $now
        if ($null -ne $item) { $out += $item }
    }
    $script:OrchPgSessionsCache = @($out)
    $script:OrchPgSessionsCacheUtc = $now
    return @($out)
}
