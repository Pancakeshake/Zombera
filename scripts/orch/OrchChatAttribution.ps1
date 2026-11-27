# OrchChatAttribution.ps1 - bridge-run ownership that survives an empty first cursor.
# Uses the existing Get-OrchChatAttributedRuns over each row's transcript/notes text.
# Windows PowerShell 5.1 only. Read-only.

if (-not (Test-Path function:Get-OrchChatAttributedRuns)) {
    . (Join-Path $PSScriptRoot 'OrchHandoff.ps1')
}

function Get-OrchChatRowEvidence {
    param([string] $Root, $Row, [switch] $IncludeTranscript)
    $text = ''
    foreach ($name in @('title', 'firstUser', 'lastTurnReport', 'status', 'needsAction', 'spawnedFromTitle')) {
        if ($null -ne $Row -and $null -ne $Row.PSObject.Properties[$name]) {
            $text += "`n" + [string]$Row.$name
        }
    }
    # The live cache is the cheap path; the transcript tail adds tool_use text on demand.
    if (Test-Path function:Get-OrchChatTranscriptCacheRecord) {
        $cache = Get-OrchChatTranscriptCacheRecord $Root ([string]$Row.transcriptPath)
        foreach ($m in @($cache.messages)) { $text += "`n" + [string]$m.text }
    }
    $path = [string]$Row.transcriptPath
    if ($IncludeTranscript -and -not [string]::IsNullOrWhiteSpace($path) -and [IO.File]::Exists($path)) {
        try {
            $info = [IO.FileInfo]$path
            $take = [Math]::Min([long]262144, $info.Length)
            $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            try {
                if ($take -lt $info.Length) { $null = $fs.Seek(-$take, [IO.SeekOrigin]::End) }
                $bytes = New-Object byte[] ([int]$take)
                $read = $fs.Read($bytes, 0, [int]$take)
                $text += "`n" + (New-Object Text.UTF8Encoding($false)).GetString($bytes, 0, $read)
            } finally { $fs.Dispose() }
        } catch { }
    }
    return $text
}

# Existing attributions win. For every unmatched run try the bridge address, then the
# existing attributed-runs matcher against each row's transcript text.
function Get-OrchChatAttributedRunOwners {
    param([string] $Root, $Runs, $Rows, $Existing)
    $map = @{}
    if ($null -ne $Existing) {
        if ($Existing -is [System.Collections.IDictionary]) {
            foreach ($k in @($Existing.Keys)) { $map[[string]$k] = [string]$Existing[$k] }
        } else {
            foreach ($p in @($Existing.PSObject.Properties)) { $map[[string]$p.Name] = [string]$p.Value }
        }
    }
    # T18: a dispatched run records its chat before any transcript evidence exists.
    if (Test-Path function:Get-OrchDispatchAttribution) {
        try {
            $dispatch = Get-OrchDispatchAttribution -Root $Root
            $runs = $null
            if ($null -ne $dispatch) {
                if ($dispatch -is [System.Collections.IDictionary]) { $runs = $dispatch }
                elseif ($null -ne $dispatch.PSObject.Properties['runs']) { $runs = $dispatch.runs }
            }
            if ($null -ne $runs) {
                if ($runs -is [System.Collections.IDictionary]) {
                    foreach ($key in @($runs.Keys)) {
                        if (-not $map.ContainsKey([string]$key)) { $map[[string]$key] = [string]$runs[$key] }
                    }
                } else {
                    foreach ($p in @($runs.PSObject.Properties)) {
                        if (-not $map.ContainsKey([string]$p.Name)) { $map[[string]$p.Name] = [string]$p.Value }
                    }
                }
            }
        } catch { }
    }
    $evidence = @{}
    foreach ($run in @($Runs)) {
        if ($null -eq $run) { continue }
        $keys = @([string]$run.Path, [string]$run.Name, [string]$run.TaskFile) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        $hit = ''
        foreach ($key in @($keys)) { if ($map.ContainsKey($key)) { $hit = [string]$map[$key]; break } }
        if (-not [string]::IsNullOrWhiteSpace($hit)) { continue }
        $address = [string]$run.Address
        if (-not [string]::IsNullOrWhiteSpace($address)) {
            foreach ($row in @($Rows)) {
                if ([string]$row.name -ieq $address -or [string]$row.title -ieq $address -or [string]$row.address -ieq $address) { $hit = [string]$row.name; break }
            }
        }
        if ([string]::IsNullOrWhiteSpace($hit)) {
            foreach ($row in @($Rows)) {
                $name = [string]$row.name
                if ([string]::IsNullOrWhiteSpace($name)) { continue }
                if (-not $evidence.ContainsKey($name)) { $evidence[$name] = Get-OrchChatRowEvidence $Root $row }
                $probe = [pscustomobject]@{
                    Name = [string]$run.Name; Path = [string]$run.Path
                    Lab = [string]$run.Path; TaskFile = [string]$run.TaskFile
                }
                if ([string]::IsNullOrWhiteSpace($probe.TaskFile)) { $probe.TaskFile = [string]$run.Name }
                $hits = @(Get-OrchChatAttributedRuns @($probe) ([string]$evidence[$name]) @() 1)
                if ($hits.Count -eq 0) {
                    $more = Get-OrchChatRowEvidence -Root $Root -Row $row -IncludeTranscript
                    if ($more.Length -gt ([string]$evidence[$name]).Length) {
                        $hits = @(Get-OrchChatAttributedRuns @($probe) $more @() 1)
                    }
                }
                if ($hits.Count -gt 0) { $hit = $name; break }
            }
        }
        if ([string]::IsNullOrWhiteSpace($hit)) { continue }
        foreach ($key in @($keys)) { $map[$key] = $hit }
    }
    return $map
}
