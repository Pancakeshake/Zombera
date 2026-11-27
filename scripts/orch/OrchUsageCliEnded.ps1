# OrchUsageCliEnded.ps1 - which pending CLI calls can still be finished by their source?
# Read-only classification: nothing here stops a process or deletes a file.
# Windows PowerShell 5.1 only. Loaded by OrchUsageCli.ps1.

$script:OrchUsageCliEndedDefaultStaleMinutes = 30

function Get-OrchUsageCliStaleMinutes {
    param([string] $Root = '')
    $minutes = [int]$script:OrchUsageCliEndedDefaultStaleMinutes
    if (-not [string]::IsNullOrWhiteSpace($Root) -and
        (Test-Path function:Get-OrchUsageOverride)) {
        $raw = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_CLI_STALE_MINUTES'
        if (-not [string]::IsNullOrWhiteSpace($raw)) {
            $n = 0
            if ([int]::TryParse([string]$raw, [ref]$n) -and $n -gt 0) { return [int]$n }
        }
    }
    if ([string]::IsNullOrWhiteSpace($Root)) { return $minutes }
    $path = Join-Path (Join-Path $Root 'usage') 'cli-config.json'
    if (-not [IO.File]::Exists($path)) { return $minutes }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['staleMinutes']) {
            $n = 0
            if ([int]::TryParse([string]$obj.staleMinutes, [ref]$n) -and $n -gt 0) { return [int]$n }
        }
    } catch { }
    return $minutes
}

# Minutes since the file was written, or $null when it cannot be read.
function Get-OrchUsageCliFileAgeMinutes {
    param([string] $Path, [DateTime] $NowUtc)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    try { return (($NowUtc - ([IO.FileInfo]$Path).LastWriteTimeUtc).TotalMinutes) } catch { return $null }
}

# Run metadata comes from the reader when it is loaded; the plain parser is the fallback.
function Get-OrchUsageCliRunMetaInfo {
    param([string] $Folder)
    # The full reader meta calls Get-OrchUsageRunTitle (OrchUsageNow.ps1). Small consumers
    # such as Test-UsageCli load only the reader and the CLI ledger, so use the pid parser
    # there; final.txt/summary.txt are checked before this helper anyway.
    if ((Test-Path function:Get-OrchUsageRunMetaCached) -and
        (Test-Path function:Get-OrchUsageRunTitle)) {
        return (Get-OrchUsageRunMetaCached $Folder)
    }
    $name = [IO.Path]::GetFileName($Folder.TrimEnd('\'))
    $procId = 0
    $m = [regex]::Match($name, '^(\d{8})-(\d{6})-(\d+)$')
    if ($m.Success) { $procId = [int]$m.Groups[3].Value }
    return [pscustomobject]@{ Folder = $Folder; Name = $name; Pid = $procId }
}

# Returns '' while the call can still finish, otherwise a short rule sentence.
function Get-OrchUsageCliDeepSeekEndRule {
    param([string] $Path, [DateTime] $NowUtc, [int] $StaleMinutes, $Snapshot)
    $folder = [IO.Path]::GetDirectoryName([string]$Path)
    if ([string]::IsNullOrWhiteSpace($folder)) {
        try { $folder = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath([string]$Path)) } catch { return '' }
    }
    $finalPath = Join-Path $folder 'final.txt'
    if ([IO.File]::Exists($finalPath)) { return 'run ended: final.txt present' }
    $summaryPath = Join-Path $folder 'summary.txt'
    if ([IO.File]::Exists($summaryPath)) { return 'run ended: summary.txt present' }
    $meta = Get-OrchUsageCliRunMetaInfo $folder
    if ($null -ne $meta -and [int]$meta.Pid -gt 0) {
        $live = Test-OrchUsageRunLiveSnapshot ([int]$meta.Pid) 'Invoke-DeepSeek' $folder $NowUtc 120 $Snapshot
        if ($live) { return '' }
        return ('no live process (pid ' + [int]$meta.Pid + ')')
    }
    $eventsAge = Get-OrchUsageCliFileAgeMinutes $Path $NowUtc
    if ($null -ne $eventsAge -and $eventsAge -gt $StaleMinutes) {
        return ('events.ndjson stale > ' + $StaleMinutes + ' min')
    }
    return ''
}

# Returns '' while the call can still finish, otherwise a short rule sentence.
function Get-OrchUsageCliClaudeEndRule {
    param([string] $Path, $Pending, [DateTime] $NowUtc, [int] $StaleMinutes)
    if ($null -ne $Pending -and [string]$Pending.endedBy -eq 'later-result') {
        return 'later tool result in transcript'
    }
    $transcriptAge = Get-OrchUsageCliFileAgeMinutes $Path $NowUtc
    if ($null -ne $transcriptAge -and $transcriptAge -gt $StaleMinutes) {
        return ('transcript stale > ' + $StaleMinutes + ' min')
    }
    return ''
}

function Get-OrchUsageCliSplit {
    param($Cursor, [DateTime] $NowUtc, [string] $Root = '')
    $running = New-Object 'System.Collections.Generic.List[object]'
    $ended = New-Object 'System.Collections.Generic.List[object]'
    if ($null -eq $Cursor -or $null -eq $Cursor.files) {
        return [pscustomobject]@{ running = @(); ended = @() }
    }
    $staleMinutes = Get-OrchUsageCliStaleMinutes -Root $Root
    $snapshot = $null
    $snapshotReady = $false
    foreach ($path in @($Cursor.files.Keys)) {
        $rec = $Cursor.files[$path]
        if ($null -eq $rec.pending -or $rec.pending.Count -eq 0) { continue }
        foreach ($key in @($rec.pending.Keys)) {
            $p = $rec.pending[$key]
            if ($null -eq $p) { continue }
            $start = ConvertTo-OrchUsageCliDate ([string]$p.startUtc)
            if ($start -eq [DateTime]::MinValue) { continue }
            if (($NowUtc - $start).TotalHours -gt 48) { continue }
            $row = [ordered]@{
                source = [string]$p.source; sourceId = [string]$p.sourceId; file = $path
                tool = [string]$p.tool; command = [string]$p.command; startUtc = [string]$p.startUtc
            }
            $rule = ''
            if ([string]$p.source -eq 'deepseek') {
                if (-not $snapshotReady) {
                    if ((Get-Command Test-OrchUsageRunLiveSnapshot -ErrorAction SilentlyContinue) -eq $null -or
                        (Get-Command Get-OrchUsageProcessSnapshot -ErrorAction SilentlyContinue) -eq $null) {
                        $liveRoot = $script:OrchUsageScriptRoot
                        if ([string]::IsNullOrWhiteSpace($liveRoot)) { $liveRoot = $PSScriptRoot }
                        . (Join-Path $liveRoot 'OrchUsageLive.ps1')
                    }
                    $snapshot = Get-OrchUsageProcessSnapshot
                    $snapshotReady = $true
                }
                $rule = Get-OrchUsageCliDeepSeekEndRule -Path $path -NowUtc $NowUtc -StaleMinutes $staleMinutes -Snapshot $snapshot
            } elseif ([string]$p.source -eq 'claude') {
                $rule = Get-OrchUsageCliClaudeEndRule -Path $path -Pending $p -NowUtc $NowUtc -StaleMinutes $staleMinutes
            }
            if ([string]::IsNullOrEmpty($rule)) { $running.Add($row) }
            else {
                $row['rule'] = $rule
                $ended.Add($row)
            }
        }
    }
    return [pscustomobject]@{ running = @($running.ToArray()); ended = @($ended.ToArray()) }
}
