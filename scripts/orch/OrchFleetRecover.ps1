# OrchFleetRecover.ps1 - resolve a stale 'starting' fleet reservation from bridge records.
# Windows PowerShell 5.1 only. This file reads the lab's artifacts/agent-bridge run dirs,
# their task.txt/summary.txt, and the fleet header. It never looks at a process name
# and it never stops or kills anything.

if (-not (Test-Path function:Set-OrchFleetJobField)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Test-Path function:Add-OrchFleetEventRaw)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Test-Path function:Get-OrchUtc)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

function Get-OrchFleetStartWindowSeconds { return 300 }

# UTC now minus startRequestedUtc (RoundtripKind). 0.0 means the stamp is missing or unreadable.
function Get-OrchFleetStartAgeSeconds {
    param($Job)
    if ($null -eq $Job) { return 0.0 }
    $text = [string]$Job.startRequestedUtc
    if ([string]::IsNullOrWhiteSpace($text)) { return 0.0 }
    try {
        $when = [DateTime]::Parse($text, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
        return [double]([DateTime]::UtcNow - $when.ToUniversalTime()).TotalSeconds
    } catch { return 0.0 }
}

# Find the bridge run dir the crashed start left behind. The fleet header written by
# Start-OrchFleetRun is the link: its trimmed text must equal the candidate's task.txt
# (or be carried by summary.txt as "task: <header>"). The run dir stamp is local time.
function Find-OrchFleetStartEvidence {
    param([string] $Root, $Job)
    $result = [pscustomobject]@{
        Found = $false; Pid = 0; RunDir = ''; Lab = ''; HeaderPath = ''
        StartedUtc = ''; Evidence = @(); Reason = ''
    }
    if ($null -eq $Job) { $result.Reason = 'no job was supplied'; return $result }
    $id = [string]$Job.id
    if ([string]::IsNullOrWhiteSpace($id)) { $result.Reason = 'the job has no id, so there is no fleet header to link'; return $result }

    $runsDir = Join-Path (Join-Path $Root 'fleet') 'runs'
    $headerPath = Join-Path $runsDir ($id + '-task.md')
    $result.HeaderPath = $headerPath
    if (-not [IO.File]::Exists($headerPath)) {
        $result.Reason = "start header not found: $headerPath"
        return $result
    }

    $lab = [string]$Job.labRoot
    if ([string]::IsNullOrWhiteSpace($lab) -or -not [IO.Directory]::Exists($lab)) {
        $lab = ''
        if (Test-Path function:Resolve-OrchFleetLabPath) {
            try { $lab = [string](Resolve-OrchFleetLabPath $Root $Job) } catch { $lab = '' }
        }
    }
    $result.Lab = $lab
    if ([string]::IsNullOrWhiteSpace($lab) -or -not [IO.Directory]::Exists($lab)) {
        $result.Reason = "no lab exists for area '$([string]$Job.area)', so no bridge records could be searched; header: $headerPath"
        return $result
    }

    $headerText = ''
    try { $headerText = ([IO.File]::ReadAllText($headerPath, [Text.Encoding]::UTF8)).Trim() }
    catch {
        $result.Reason = "the fleet header could not be read: $headerPath ($($_.Exception.Message))"
        return $result
    }
    if ([string]::IsNullOrWhiteSpace($headerText)) {
        $result.Reason = "the fleet header is empty, so no bridge record can be linked: $headerPath"
        return $result
    }

    # Only run dirs at or after the reservation time minus two minutes can belong to it.
    $cutoff = $null
    $startText = [string]$Job.startRequestedUtc
    if (-not [string]::IsNullOrWhiteSpace($startText)) {
        try {
            $requested = [DateTime]::Parse($startText, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind)
            $cutoff = $requested.ToUniversalTime().AddMinutes(-2)
        } catch { $cutoff = $null }
    }

    $bridge = Join-Path $lab 'artifacts\agent-bridge'
    $candidates = @()
    if ([IO.Directory]::Exists($bridge)) {
        try {
            foreach ($dir in @([IO.Directory]::GetDirectories($bridge))) {
                $name = [IO.Path]::GetFileName($dir)
                $m = [regex]::Match($name, '^(\d{8}-\d{6})-(\d+)$')
                if (-not $m.Success) { continue }
                $procId = 0
                if (-not [int]::TryParse($m.Groups[2].Value, [ref]$procId) -or $procId -le 0) { continue }
                $local = [DateTime]::MinValue
                try {
                    $local = [DateTime]::ParseExact($m.Groups[1].Value, 'yyyyMMdd-HHmmss',
                        [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None)
                } catch { continue }
                $candidates += [pscustomobject]@{
                    Name = $name; FullName = $dir; Pid = $procId; StampUtc = $local.ToUniversalTime()
                }
            }
        } catch { }
    }
    $candidates = @($candidates | Sort-Object -Property StampUtc -Descending)

    $recentNames = @()
    $hits = @()
    foreach ($candidate in $candidates) {
        if ($null -ne $cutoff -and $candidate.StampUtc -lt $cutoff) { continue }
        $recentNames += [string]$candidate.Name
        $taskPath = Join-Path $candidate.FullName 'task.txt'
        $matchedBy = ''
        if ([IO.File]::Exists($taskPath)) {
            try {
                $taskText = ([IO.File]::ReadAllText($taskPath, [Text.Encoding]::UTF8)).Trim()
                if ([string]::Equals($taskText, $headerText, [StringComparison]::Ordinal)) { $matchedBy = 'task.txt' }
            } catch { }
        }
        if ([string]::IsNullOrWhiteSpace($matchedBy)) {
            $summaryPath = Join-Path $candidate.FullName 'summary.txt'
            if ([IO.File]::Exists($summaryPath)) {
                try {
                    $summaryText = [IO.File]::ReadAllText($summaryPath, [Text.Encoding]::UTF8)
                    if ($summaryText.Contains('task: ' + $headerText)) { $matchedBy = 'summary.txt' }
                } catch { }
            }
        }
        if (-not [string]::IsNullOrWhiteSpace($matchedBy)) {
            $hits += [pscustomobject]@{
                Name = $candidate.Name; FullName = $candidate.FullName; Pid = $candidate.Pid
                StampUtc = $candidate.StampUtc; MatchedBy = $matchedBy
            }
        }
    }

    if ($hits.Count -eq 0) {
        $recentText = '(none)'
        if ($recentNames.Count -gt 0) {
            $shown = @($recentNames | Select-Object -First 10)
            $recentText = $shown -join ', '
            if ($recentNames.Count -gt $shown.Count) { $recentText += " (+$($recentNames.Count - $shown.Count) more)" }
        }
        $where = $bridge
        if (-not [IO.Directory]::Exists($bridge)) { $where = "$bridge (bridge root not found)" }
        $result.Evidence = @("header: $headerPath", "bridge root: $where")
        $result.Reason = "searched bridge run dirs under $where for the trimmed header '$headerPath' " +
            "(task.txt equality, then summary.txt 'task: ' trace); recent candidates: $recentText"
        return $result
    }

    $best = @($hits | Sort-Object -Property StampUtc -Descending | Select-Object -First 1)[0]
    $taskPath = Join-Path $best.FullName 'task.txt'
    $evidence = @(
        "runDir: $($best.Name)"
        "runDirPath: $($best.FullName)"
        "task.txt: $taskPath"
        "header: $headerPath"
    )
    if ($best.MatchedBy -eq 'summary.txt') { $evidence += "summary.txt: $(Join-Path $best.FullName 'summary.txt')" }
    $stderrPath = Join-Path $best.FullName 'stderr.txt'
    if ([IO.File]::Exists($stderrPath)) { $evidence += "stderr.txt: $stderrPath" }
    $result.Found = $true
    $result.Pid = [int]$best.Pid
    $result.RunDir = [string]$best.FullName
    $result.StartedUtc = $best.StampUtc.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    $result.Evidence = @($evidence)
    $result.Reason = ''
    return $result
}

# Adopt the bridge when its record matches; otherwise keep the reservation resolved as
# start-lost with the searched evidence. Never start, stop or kill a process here.
function Resolve-OrchFleetStartReservation {
    param([string] $Root, $Job)
    $found = Find-OrchFleetStartEvidence $Root $Job
    if ($found.Found) {
        $runDir = [string]$found.RunDir
        Set-OrchFleetJobField $Job 'state' 'running'
        Set-OrchFleetJobField $Job 'pid' ([int]$found.Pid)
        Set-OrchFleetJobField $Job 'pidCreated' (Get-OrchFleetProcessCreated $Root ([int]$found.Pid))
        Set-OrchFleetJobField $Job 'runDir' $runDir
        Set-OrchFleetJobField $Job 'labRoot' ([string]$found.Lab)
        Set-OrchFleetJobField $Job 'headerPath' ([string]$found.HeaderPath)
        Set-OrchFleetJobField $Job 'stdoutPath' (Join-Path (Join-Path (Join-Path $Root 'fleet') 'runs') ([string]$Job.id + '.out.txt'))
        Set-OrchFleetJobField $Job 'stderrPath' (Join-Path (Join-Path (Join-Path $Root 'fleet') 'runs') ([string]$Job.id + '.err.txt'))
        Set-OrchFleetJobField $Job 'startedUtc' ([string]$found.StartedUtc)
        Set-OrchFleetJobField $Job 'lastRefusedReason' ''
        Set-OrchFleetJobField $Job 'refusedUtc' ''
        $null = Add-OrchFleetEventRaw $Root 'fleet.adopted' ([ordered]@{
            id = [string]$Job.id; area = [string]$Job.area; pid = [int]$found.Pid
            runDir = $runDir; evidence = @($found.Evidence)
        })
        return [pscustomobject]@{
            Action = 'adopted'; Found = $true; Pid = [int]$found.Pid; RunDir = $runDir
            StartedUtc = [string]$found.StartedUtc; Evidence = @($found.Evidence)
        }
    }

    $reason = 'start reservation lost: ' + [string]$found.Reason
    Set-OrchFleetJobField $Job 'state' 'start-lost'
    Set-OrchFleetJobField $Job 'lastRefusedReason' $reason
    Set-OrchFleetJobField $Job 'refusedUtc' (Get-OrchUtc)
    Set-OrchFleetJobField $Job 'startLostEvidence' @($found.Evidence)
    $null = Add-OrchFleetEventRaw $Root 'fleet.start-lost' ([ordered]@{
        id = [string]$Job.id; area = [string]$Job.area
        reason = [string]$found.Reason; evidence = @($found.Evidence)
    })
    return [pscustomobject]@{
        Action = 'start-lost'; Found = $false; Reason = [string]$found.Reason
        Evidence = @($found.Evidence)
    }
}
