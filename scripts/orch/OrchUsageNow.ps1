# OrchUsageNow.ps1 - the live, read-only half of `orch usage`: what is running now.
# Windows PowerShell 5.1 only. Process queries only; nothing is stopped here.

function Get-OrchUsageProcessRows {
    param([string] $Name)
    $rows = @()
    foreach ($p in @(Get-Process -Name $Name -ErrorAction SilentlyContinue)) {
        $start = ''
        try { $start = $p.StartTime.ToString('yyyy-MM-ddTHH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) } catch { }
        $rows += [pscustomobject]@{ id = [int]$p.Id; name = [string]$p.ProcessName; start = $start }
    }
    return @($rows | Sort-Object start)
}

function Get-OrchUsageProcessBlock {
    param([string] $Name)
    $rows = @(Get-OrchUsageProcessRows $Name)
    return [ordered]@{ count = @($rows).Count; starts = @($rows | ForEach-Object { [string]$_.start }) }
}

function Test-OrchUsageLiveMarker {
    param([int] $ProcId, [string] $Marker)
    if ($ProcId -le 0) { return $false }
    $cim = $null
    try { $cim = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcId" -ErrorAction SilentlyContinue } catch { }
    if ($null -eq $cim) { return $false }
    $cmd = [string]$cim.CommandLine
    if ([string]::IsNullOrWhiteSpace($cmd)) { return $false }
    return ($cmd.IndexOf($Marker, [StringComparison]::OrdinalIgnoreCase) -ge 0)
}

# Reads only the tail. A transcript written minutes ago can still be waiting on a tool call.
function Get-OrchUsageLastTranscriptLine {
    param([string] $Path)
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try {
            $take = [Math]::Min([long]262144, [long]$fs.Length)
            if ($take -le 0) { return $null }
            $null = $fs.Seek(-$take, [IO.SeekOrigin]::End)
            $bytes = New-Object byte[] ([int]$take)
            $read = 0
            while ($read -lt $take) {
                $n = $fs.Read($bytes, $read, [int]($take - $read))
                if ($n -le 0) { break }
                $read += $n
            }
        } finally { $fs.Dispose() }
        $text = (New-Object Text.UTF8Encoding($false)).GetString($bytes, 0, $read)
        $lines = @($text -split "`n")
        for ($i = $lines.Count - 1; $i -ge 0; $i--) {
            $line = $lines[$i].Trim()
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try { return (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { return $null }
        }
    } catch { }
    return $null
}

function Test-OrchUsagePendingTool {
    param($Obj)
    if ($null -eq $Obj -or [string]$Obj.type -ne 'assistant' -or $null -eq $Obj.message) { return $false }
    foreach ($part in @($Obj.message.content)) {
        if ($null -ne $part -and [string]$part.type -eq 'tool_use') { return $true }
    }
    return $false
}

function Get-OrchUsageClaudeNow {
    param([string] $Root, $Totals)
    $names = Read-OrchUsageNames $Root
    $byId = @{}
    if ($null -ne $Totals -and $null -ne $Totals.sessions) {
        foreach ($s in @($Totals.sessions)) { $byId[[string]$s.id] = $s }
    }
    $now = [DateTime]::UtcNow
    $rows = @()
    foreach ($file in @(Get-OrchUsageClaudeFiles $Root)) {
        $path = [string]$file.Path
        $lastWrite = [DateTime]::MinValue
        try { $lastWrite = ([IO.FileInfo]$path).LastWriteTimeUtc } catch { continue }
        $age = ($now - $lastWrite).TotalSeconds
        $recent = ($age -le 120)
        $obj = $null
        $pending = $false
        if (-not $recent) {
            $obj = Get-OrchUsageLastTranscriptLine $path
            $pending = Test-OrchUsagePendingTool $obj
        } else {
            # A very recent write is enough; do not scan a multi-megabyte tail again.
            $pending = $false
        }
        if (-not $recent -and -not $pending) { continue }
        $id = [IO.Path]::GetFileNameWithoutExtension($path)
        $session = $null
        if ($byId.ContainsKey($id)) { $session = $byId[$id] }
        $branch = ''
        $cwd = ''
        if ($null -ne $session) { $branch = [string]$session.branch; $cwd = [string]$session.cwd }
        if ($null -ne $obj) {
            if ((Test-OrchProp $obj 'gitBranch') -and -not [string]::IsNullOrWhiteSpace([string]$obj.gitBranch)) { $branch = [string]$obj.gitBranch }
            if ((Test-OrchProp $obj 'cwd') -and -not [string]::IsNullOrWhiteSpace([string]$obj.cwd)) { $cwd = [string]$obj.cwd }
        }
        $name = ''
        if ($names.ContainsKey($id)) { $name = [string]$names[$id] }
        if ([string]::IsNullOrWhiteSpace($name)) {
            $name = [string]$file.Project
            if (-not [string]::IsNullOrWhiteSpace($branch)) { $name += ' / ' + $branch }
        }
        $status = 'working'
        if ($pending -and -not $recent) { $status = 'awaiting tool' }
        $rows += [pscustomobject]@{
            id = $id; name = $name; project = [string]$file.Project; branch = $branch; cwd = $cwd
            last = $lastWrite.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
            ageSeconds = [math]::Round($age, 0); status = $status; nameSet = $names.ContainsKey($id)
        }
    }
    return @($rows | Sort-Object last -Descending)
}

function Get-OrchUsageDeepSeekNow {
    param([string] $Root)
    $now = [DateTime]::UtcNow
    $rows = @()
    foreach ($folder in @(Get-OrchUsageRunFolders $Root)) {
        $meta = Get-OrchUsageRunMeta $folder
        if ($meta.HasSummary) { continue }
        $live = Test-OrchUsageLiveMarker $meta.Pid 'Invoke-DeepSeek'
        $status = 'stopped without report'
        if ($live) { $status = 'running' }
        $elapsed = $null
        if ($meta.Start -ne [DateTime]::MinValue) { $elapsed = [math]::Round(($now - $meta.Start.ToUniversalTime()).TotalSeconds, 0) }
        $rows += [pscustomobject]@{
            folder = $meta.Name; brief = $meta.Brief; kind = $(if ($meta.Lab) { 'lab' } else { 'live' })
            status = $status; pid = $meta.Pid; elapsedSeconds = $elapsed
            start = $(if ($meta.Start -eq [DateTime]::MinValue) { '' } else { $meta.Start.ToString('yyyy-MM-ddTHH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) })
        }
    }
    # Running first, then the most recent stopped-without-report rows. The cap keeps a
    # long history of abandoned folders from burying the live run.
    $running = @($rows | Where-Object { $_.status -eq 'running' } | Sort-Object start -Descending)
    $stopped = @($rows | Where-Object { $_.status -ne 'running' } | Sort-Object start -Descending)
    if ($stopped.Count -gt 12) { $stopped = @($stopped[0..11]) }
    return @($running + $stopped)
}

function Get-OrchUsageJob {
    param([string] $Root)
    $path = Get-OrchUsageEditorJobPath $Root
    $job = [ordered]@{ running = $false; job = ''; startedUtc = ''; elapsedSeconds = $null; available = $false }
    if (-not [IO.File]::Exists($path)) { return $job }
    $job.available = $true
    $map = @{}
    foreach ($line in @([IO.File]::ReadLines($path))) {
        $at = ([string]$line).IndexOf('=')
        if ($at -le 0) { continue }
        $map[([string]$line).Substring(0, $at).Trim()] = ([string]$line).Substring($at + 1).Trim()
    }
    $job.job = [string]$map['job']
    $job.startedUtc = [string]$map['startedUtc']
    $job.running = ([string]$map['running'] -eq 'true')
    if ($job.running -and -not [string]::IsNullOrWhiteSpace([string]$job.startedUtc)) {
        try {
            $started = [DateTime]::Parse([string]$job.startedUtc, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
            $job.elapsedSeconds = [math]::Round(([DateTime]::UtcNow - $started.ToUniversalTime()).TotalSeconds, 0)
        } catch { }
    }
    return $job
}

function Get-OrchUsageQueueNow {
    param([string] $Root)
    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    $booked = @()
    foreach ($b in @($state.bookings)) {
        if ([string]$b.state -ne 'booked') { continue }
        $booked += [pscustomobject]@{ id = [string]$b.id; owner = [string]$b.owner; kind = [string]$b.kind; booking = [string]$b.booking }
    }
    $open = @($state.decisions | Where-Object { [string]$_.state -eq 'open' } | ForEach-Object {
        [pscustomobject]@{ id = [string]$_.id; question = [string]$_.question }
    })
    return [pscustomobject]@{ state = $state; booked = @($booked); decisions = @($open) }
}

function Get-OrchUsageNow {
    param([string] $Root, $Totals)
    $queue = Get-OrchUsageQueueNow $Root
    $holder = $null
    if ($null -ne $queue.state.holder) {
        $holder = [pscustomobject]@{
            owner = [string]$queue.state.holder; id = [string]$queue.state.holderBooking
        }
    }
    $holds = @($queue.state.holds | ForEach-Object {
        [pscustomobject]@{ name = [string]$_.name; reason = [string]$_.reason; since = [string]$_.since }
    })
    $editorProcesses = @(Get-OrchUsageProcessRows 'Unity')
    return [ordered]@{
        updatedUtc = (Get-OrchUtc)
        claude = @(Get-OrchUsageClaudeNow $Root $Totals)
        deepseek = @(Get-OrchUsageDeepSeekNow $Root)
        editor = [ordered]@{
            holder = $holder; holds = @($holds); job = (Get-OrchUsageJob $Root)
            processCount = @($editorProcesses).Count
            starts = @($editorProcesses | ForEach-Object { [string]$_.start })
        }
        blender = (Get-OrchUsageProcessBlock 'Blender')
        player = (Get-OrchUsageProcessBlock 'Zombera')
        queue = @($queue.booked)
        decisions = @($queue.decisions)
    }
}
