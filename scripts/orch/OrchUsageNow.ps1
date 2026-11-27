# OrchUsageNow.ps1 - the live, read-only half of `orch usage`: what is running now.
# Windows PowerShell 5.1 only. Process queries only; nothing is stopped here.

. (Join-Path $PSScriptRoot 'OrchUsageLive.ps1')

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

function Get-OrchUsageLineCount {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return 0 }
    $fs = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $buf = New-Object byte[] 65536
        $count = [long]0
        $last = -1
        while ($true) {
            $n = $fs.Read($buf, 0, $buf.Length)
            if ($n -le 0) { break }
            for ($i = 0; $i -lt $n; $i++) { if ($buf[$i] -eq 10) { $count++ } }
            $last = $buf[$n - 1]
        }
        if ($last -ne -1 -and $last -ne 10) { $count++ }
        return [int]$count
    } catch { return 0 }
    finally { if ($null -ne $fs) { $fs.Dispose() } }
}

function Read-OrchUsageTailLines {
    param([string] $Path, [int] $MaxBytes = 262144)
    if (-not [IO.File]::Exists($Path)) { return @() }
    $fs = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $take = [Math]::Min([long]$MaxBytes, [long]$fs.Length)
        if ($take -le 0) { return @() }
        $null = $fs.Seek(-$take, [IO.SeekOrigin]::End)
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
    } finally { if ($null -ne $fs) { $fs.Dispose() } }
    $text = (New-Object Text.UTF8Encoding($false)).GetString($bytes, 0, $read)
    $lines = @($text -split "`n")
    if ($take -lt ([IO.FileInfo]$Path).Length -and $lines.Count -gt 1) { $lines = @($lines[1..($lines.Count - 1)]) }
    return @($lines)
}

function Read-OrchUsageHeadLines {
    param([string] $Path, [int] $MaxBytes = 131072)
    if (-not [IO.File]::Exists($Path)) { return @() }
    $fs = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        $take = [Math]::Min([long]$MaxBytes, [long]$fs.Length)
        if ($take -le 0) { return @() }
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
    } finally { if ($null -ne $fs) { $fs.Dispose() } }
    return @(((New-Object Text.UTF8Encoding($false)).GetString($bytes, 0, $read)) -split "`n")
}

function ConvertFrom-OrchUsageJsonLine {
    param([string] $Line)
    $text = ([string]$Line).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    try { return (ConvertFrom-Json -InputObject $text -ErrorAction Stop) } catch { return $null }
}

function Get-OrchUsageClaudeCustomTitle {
    param([string] $Path)
    $lines = @(Read-OrchUsageTailLines $Path 524288)
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $line = [string]$lines[$i]
        if ($line.IndexOf('"customTitle"', [StringComparison]::Ordinal) -lt 0) { continue }
        $obj = ConvertFrom-OrchUsageJsonLine $line
        if ($null -ne $obj -and [string]$obj.type -eq 'custom-title' -and
            -not [string]::IsNullOrWhiteSpace([string]$obj.customTitle)) { return ([string]$obj.customTitle).Trim() }
    }
    return ''
}

function Get-OrchUsageClaudeFirstUserText {
    param([string] $Path)
    foreach ($line in @(Read-OrchUsageHeadLines $Path 131072)) {
        $line = [string]$line
        if ($line.IndexOf('"type":"user"', [StringComparison]::Ordinal) -lt 0 -and
            $line.IndexOf('"type": "user"', [StringComparison]::Ordinal) -lt 0) { continue }
        $obj = ConvertFrom-OrchUsageJsonLine $line
        if ($null -eq $obj -or [string]$obj.type -ne 'user' -or $null -eq $obj.message) { continue }
        $content = $obj.message.content
        $text = ''
        if ($content -is [string]) { $text = $content }
        else {
            foreach ($part in @($content)) {
                if ($null -ne $part -and [string]$part.type -eq 'text') { $text += [string]$part.text + ' ' }
            }
        }
        $text = Get-OrchUsagePrivateTitle $text
        if (-not [string]::IsNullOrWhiteSpace($text)) { return $text }
    }
    return ''
}

function Get-OrchUsageClaudeInfo {
    param([string] $Path, [DateTime] $LastWriteUtc)
    $title = Get-OrchUsageClaudeCustomTitle $Path
    if ([string]::IsNullOrWhiteSpace($title)) {
        $title = Get-OrchUsageClaudeFirstUserText $Path
        if ($title.Length -gt 60) { $title = $title.Substring(0, 60) }
    }
    if ([string]::IsNullOrWhiteSpace($title)) { $title = '(untitled chat)' }
    $pending = @{}
    $lastActive = [DateTime]::MinValue
    $lastKind = ''
    $lastAssistant = $null
    foreach ($line in @(Read-OrchUsageTailLines $Path 262144)) {
        $obj = ConvertFrom-OrchUsageJsonLine ([string]$line)
        if ($null -eq $obj) { continue }
        $type = [string]$obj.type
        if ($type -eq 'assistant' -and $null -ne $obj.message) {
            $stamp = $LastWriteUtc
            if (Test-OrchProp $obj 'timestamp') {
                try { $stamp = [DateTime]::Parse([string]$obj.timestamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { }
            }
            if ($stamp -gt $lastActive) { $lastActive = $stamp }
            $lastKind = 'assistant'; $lastAssistant = $obj
            foreach ($part in @($obj.message.content)) {
                if ($null -ne $part -and [string]$part.type -eq 'tool_use') {
                    $pending[[string]$part.id] = [pscustomobject]@{ name = [string]$part.name; at = $stamp }
                }
            }
        } elseif ($type -eq 'user' -and $null -ne $obj.message) {
            $stamp = $LastWriteUtc
            if (Test-OrchProp $obj 'timestamp') {
                try { $stamp = [DateTime]::Parse([string]$obj.timestamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { }
            }
            if ($stamp -gt $lastActive) { $lastActive = $stamp }
            $hasResult = $false
            foreach ($part in @($obj.message.content)) {
                if ($null -ne $part -and [string]$part.type -eq 'tool_result') {
                    $hasResult = $true
                    $pending.Remove([string]$part.tool_use_id)
                }
            }
            if ($hasResult) { $lastKind = 'tool_result' }
        }
    }
    if ($lastActive -eq [DateTime]::MinValue) { $lastActive = $LastWriteUtc }
    $age = [math]::Round(([DateTime]::UtcNow - $lastActive).TotalSeconds, 0)
    if ($age -lt 0) { $age = 0 }
    $status = 'idle'; $note = 'last active ' + (Format-OrchUsageAge $age)
    if ($pending.Count -gt 0) {
        $latest = @($pending.Values | Sort-Object at -Descending | Select-Object -First 1)[0]
        $toolAge = [math]::Round(([DateTime]::UtcNow - $latest.at).TotalSeconds, 0)
        if ($toolAge -lt 0) { $toolAge = 0 }
        $status = 'waiting'; $note = 'running tool ' + $latest.name + ' ' + (Format-OrchUsageClock $toolAge)
    } elseif ($lastKind -eq 'assistant') {
        $finished = $true
        foreach ($part in @($lastAssistant.message.content)) {
            if ($null -ne $part -and [string]$part.type -eq 'tool_use') { $finished = $false }
        }
        if (-not $finished) { $status = 'working'; $note = 'last active ' + (Format-OrchUsageAge $age) }
        elseif ($age -le 60) { $status = 'working'; $note = 'last active ' + (Format-OrchUsageAge $age) }
    } elseif ($age -le 60) {
        $status = 'working'; $note = 'last active ' + (Format-OrchUsageAge $age)
    }
    return [pscustomobject]@{ title = $title; status = $status; note = $note; ageSeconds = $age }
}

# The last line is checked only to decide whether an older transcript still waits on a
# tool call; the full tail is read only for rows that will be shown.
function Get-OrchUsageLastTranscriptLine {
    param([string] $Path)
    $lines = @(Read-OrchUsageTailLines $Path 262144)
    for ($i = $lines.Count - 1; $i -ge 0; $i--) {
        $line = ([string]$lines[$i]).Trim()
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        return (ConvertFrom-OrchUsageJsonLine $line)
    }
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

# Whether an older transcript still waits on a tool call changes only when the file does.
# The 256 KB tail read is cached by path + length + last-write ticks so a warm refresh
# does not re-read every transcript just to prove it is idle.
$script:OrchUsageNowCacheRoot = ''
$script:OrchUsageNowCacheLoaded = $false
$script:OrchUsageNowCache = @{}
$script:OrchUsageNowCacheSeen = @{}

function Read-OrchUsageNowCache {
    param([string] $Root)
    if ($script:OrchUsageNowCacheLoaded -and $script:OrchUsageNowCacheRoot -eq $Root) { return }
    $script:OrchUsageNowCacheRoot = $Root
    $script:OrchUsageNowCacheLoaded = $true
    $script:OrchUsageNowCache = @{}
    $script:OrchUsageNowCacheSeen = @{}
    $path = Join-Path (Join-Path $Root 'usage') 'claude-now-cache.json'
    if (-not [IO.File]::Exists($path)) { return }
    try {
        $doc = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $doc -or $null -eq $doc.files) { return }
        foreach ($p in @($doc.files.PSObject.Properties)) {
            $script:OrchUsageNowCache[[string]$p.Name] = [pscustomobject]@{
                Size = [long]$p.Value.size; Mtime = [long]$p.Value.mtime; Pending = [bool]$p.Value.pending
            }
        }
    } catch { }
}

function Save-OrchUsageNowCache {
    param([string] $Root)
    if (-not $script:OrchUsageNowCacheLoaded -or $script:OrchUsageNowCacheRoot -ne $Root) { return }
    if ($script:OrchUsageNowCacheSeen.Count -eq 0) { return }
    $files = [ordered]@{}
    foreach ($path in @($script:OrchUsageNowCacheSeen.Keys)) {
        $hit = $script:OrchUsageNowCache[$path]
        if ($null -eq $hit) { continue }
        $files[[string]$path] = [ordered]@{ size = [long]$hit.Size; mtime = [long]$hit.Mtime; pending = [bool]$hit.Pending }
    }
    $text = (ConvertTo-Json -InputObject ([ordered]@{ version = 1; files = $files }) -Depth 5 -Compress) + "`n"
    $target = Join-Path (Join-Path $Root 'usage') 'claude-now-cache.json'
    if (Test-Path function:Write-OrchTextAtomic) { Write-OrchTextAtomic -Path $target -Text $text }
    else { [IO.File]::WriteAllText($target, $text, (New-Object Text.UTF8Encoding($false))) }
}

function Get-OrchUsageClaudeNow {
    param([string] $Root, $Totals)
    $names = Read-OrchUsageNames $Root
    $byId = @{}
    if ($null -ne $Totals -and $null -ne $Totals.sessions) {
        foreach ($s in @($Totals.sessions)) { $byId[[string]$s.id] = $s }
    }
    Read-OrchUsageNowCache $Root
    $now = [DateTime]::UtcNow
    $rows = @()
    foreach ($file in @(Get-OrchUsageClaudeFiles $Root)) {
        $path = [string]$file.Path
        $lastWrite = [DateTime]::MinValue
        $length = [long]0
        try {
            $info = New-Object IO.FileInfo($path)
            $lastWrite = $info.LastWriteTimeUtc
            $length = [long]$info.Length
        } catch { continue }
        $age = ($now - $lastWrite).TotalSeconds
        $recent = ($age -le 120)
        $pending = $false
        if (-not $recent) {
            $hit = $script:OrchUsageNowCache[$path]
            if ($null -ne $hit -and [long]$hit.Size -eq $length -and [long]$hit.Mtime -eq $lastWrite.Ticks) {
                $pending = [bool]$hit.Pending
            } else {
                $pending = Test-OrchUsagePendingTool (Get-OrchUsageLastTranscriptLine $path)
                $script:OrchUsageNowCache[$path] = [pscustomobject]@{ Size = $length; Mtime = $lastWrite.Ticks; Pending = $pending }
            }
        }
        $script:OrchUsageNowCacheSeen[$path] = $true
        if (-not $recent -and -not $pending) { continue }
        $id = [IO.Path]::GetFileNameWithoutExtension($path)
        $session = $null
        if ($byId.ContainsKey($id)) { $session = $byId[$id] }
        $branch = ''
        $cwd = ''
        if ($null -ne $session) { $branch = [string]$session.branch; $cwd = [string]$session.cwd }
        $info = Get-OrchUsageClaudeInfo $path $lastWrite
        $start = $lastWrite
        if ($null -ne $session -and -not [string]::IsNullOrWhiteSpace([string]$session.first)) {
            try { $start = [DateTime]::Parse([string]$session.first, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime() } catch { }
        }
        $rows += [pscustomobject]@{
            id = $id; name = [string]$info.title; title = [string]$info.title
            project = [string]$file.Project; branch = $branch; cwd = $cwd; path = $path
            last = $lastWrite.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
            ageSeconds = [math]::Round($age, 0); status = [string]$info.status; note = [string]$info.note
            startUtc = $start.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
            first = $start.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
            nameSet = $names.ContainsKey($id)
        }
    }
    Save-OrchUsageNowCache $Root
    return @($rows | Sort-Object last -Descending)
}

function Get-OrchUsageRunTitle {
    param([string] $Folder)
    $path = Join-Path $Folder 'task.txt'
    if (-not [IO.File]::Exists($path)) { return '' }
    $lines = @()
    try { $script:OrchUsageFileOpens++; $lines = @([IO.File]::ReadLines($path) | Select-Object -First 80) } catch { return '' }
    foreach ($line in $lines) {
        $text = ([string]$line).Trim()
        if ($text -match '^#\s+(.+)$') { return $Matches[1].Trim() }
    }
    foreach ($line in $lines) {
        $text = ([string]$line).Trim()
        if ([string]::IsNullOrWhiteSpace($text)) { continue }
        if ($text -match '^(?i)PATHS:') { continue }
        if ($text -match '^(?i)Scope') { continue }
        if ($text -match '^(?i)-\s*The ONLY folder') { continue }
        if ($text.Length -gt 120) { $text = $text.Substring(0, 120) }
        return $text
    }
    return ''
}

function Get-OrchUsageDeepSeekNow {
    param([string] $Root, [int] $StoppedHours = 24)
    $now = [DateTime]::UtcNow
    $running = @()
    $stopped = @()
    $procSnapshot = Get-OrchUsageProcessSnapshot
    foreach ($folder in @(Get-OrchUsageRunFoldersFast $Root)) {
        if ($null -ne $script:OrchUsageSealedSummaryPaths -and $script:OrchUsageSealedSummaryPaths.ContainsKey($folder)) { continue }
        $meta = Get-OrchUsageRunMetaCached -Folder $folder -Root $Root
        if ($meta.HasSummary) { continue }
        $runProvider = [string]$meta.Provider
        if ([string]::IsNullOrWhiteSpace($runProvider)) { $runProvider = 'deepseek' }
        $runMarker = $(if ($runProvider -eq 'codex') { 'Invoke-Codex' } else { 'Invoke-DeepSeek' })
        $live = Test-OrchUsageRunLiveSnapshot $meta.Pid $runMarker $folder $now 120 $procSnapshot
        $elapsed = $null
        if ($meta.Start -ne [DateTime]::MinValue) { $elapsed = [math]::Round(($now - $meta.Start.ToUniversalTime()).TotalSeconds, 0) }
        # A run folder is only "in" a window when both its name (start) and its write
        # time are inside it. A folder created now for an old run therefore cannot look new.
        $recentTime = $meta.Start
        $folderTime = [DateTime]::MinValue
        try { $folderTime = ([IO.DirectoryInfo]$folder).LastWriteTime } catch { }
        if ($recentTime -eq [DateTime]::MinValue) { $recentTime = $folderTime }
        elseif ($folderTime -ne [DateTime]::MinValue -and $folderTime -lt $recentTime) { $recentTime = $folderTime }
        $eventsPath = Join-Path $folder 'events.ndjson'
        $lastWriteAge = $null
        try { $lastWriteAge = [math]::Round(($now - ([IO.FileInfo]$eventsPath).LastWriteTimeUtc).TotalSeconds, 0) } catch { }
        $row = [pscustomobject]@{
            folder = $meta.Name; path = $folder; brief = $meta.Brief; title = [string]$meta.Brief
            kind = $(if ($meta.Lab) { 'lab' } else { 'live' }); status = 'running'; pid = $meta.Pid
            provider = $runProvider
            elapsedSeconds = $elapsed; start = $(if ($meta.Start -eq [DateTime]::MinValue) { '' } else { $meta.Start.ToString('yyyy-MM-ddTHH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) })
            recentTime = $recentTime; eventsLines = 0; lastWriteAgeSeconds = $lastWriteAge
        }
        if ($live) {
            $row.eventsLines = Get-OrchUsageLineCount $eventsPath
            $running += $row
        } else {
            $row.status = 'stopped without report'
            $stopped += $row
        }
    }
    $cutoff = (Get-Date).AddHours(-[double]$StoppedHours)
    $recent = @($stopped | Where-Object { $_.recentTime -ge $cutoff } | Sort-Object start -Descending)
    $older = @($stopped | Where-Object { $_.recentTime -lt $cutoff })
    $oldest = ''
    if ($older.Count -gt 0) {
        $oldestTime = ($older | Sort-Object recentTime | Select-Object -First 1).recentTime
        $oldest = $oldestTime.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    }
    # Only live runs stay in "Running now"; stopped runs get their own recent/older split.
    return [pscustomobject]@{
        running = @($running | Sort-Object start -Descending)
        recent = @($recent)
        olderCount = [int]$older.Count
        oldest = $oldest
        hours = $StoppedHours
    }
}

function Get-OrchUsageJob {
    param([string] $Root)
    $path = Get-OrchUsageEditorJobPath $Root
    $job = [ordered]@{
        running = $false; job = ''; startedUtc = ''; elapsedSeconds = $null; available = $false
        finishedUtc = ''; ok = $null; totalMs = $null; error = ''; ageSeconds = $null; stale = $false
    }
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
    $job.finishedUtc = [string]$map['finishedUtc']
    $job.error = [string]$map['error']
    $job.running = ([string]$map['running'] -eq 'true')
    if ($map.ContainsKey('ok')) { $job.ok = ([string]$map['ok'] -eq 'true') }
    $total = 0
    if ($map.ContainsKey('totalMs') -and [int]::TryParse([string]$map['totalMs'], [ref]$total)) { $job.totalMs = $total }
    $nowUtc = [DateTime]::UtcNow
    if ($job.running -and -not [string]::IsNullOrWhiteSpace([string]$job.startedUtc)) {
        try {
            $started = [DateTime]::Parse([string]$job.startedUtc, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
            $job.elapsedSeconds = [math]::Round(($nowUtc - $started.ToUniversalTime()).TotalSeconds, 0)
            if ($job.elapsedSeconds -gt 1800) { $job.stale = $true }
        } catch { }
    }
    if (-not $job.running -and -not [string]::IsNullOrWhiteSpace([string]$job.finishedUtc)) {
        try {
            $finished = [DateTime]::Parse([string]$job.finishedUtc, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
            $job.ageSeconds = [math]::Round(($nowUtc - $finished.ToUniversalTime()).TotalSeconds, 0)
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
    $calls = @()
    $goTimes = @{}
    foreach ($evt in @($store.Events)) {
        if ([string]$evt.cmd -eq 'queue.go' -and -not [string]::IsNullOrWhiteSpace([string]$evt.id)) {
            $goTimes[[string]$evt.id] = [string]$evt.utc
        }
        if ([string]$evt.cmd -ne 'unity.call') { continue }
        $calls += [pscustomobject]@{
            seq = [int]$evt.seq; utc = [string]$evt.utc; startUtc = [string]$evt.startUtc
            durationMs = $evt.durationMs; slot = [string]$evt.slot
            actor = [string]$evt.actor; exit = $evt.exit
        }
    }
    if ($calls.Count -gt 50) { $calls = @($calls[($calls.Count - 50)..($calls.Count - 1)]) }
    return [pscustomobject]@{ state = $state; booked = @($booked); decisions = @($open); calls = @($calls); goTimes = $goTimes }
}

function Get-OrchUsageNow {
    param([string] $Root, $Totals, [int] $StoppedHours = 24)
    $queue = Get-OrchUsageQueueNow $Root
    $deepseekNow = Get-OrchUsageDeepSeekNow $Root $StoppedHours
    $holder = $null
    if ($null -ne $queue.state.holder) {
        $booking = $null
        foreach ($b in @($queue.state.bookings)) {
            if ([string]$b.id -ceq [string]$queue.state.holderBooking) { $booking = $b; break }
        }
        $holdingSince = ''
        $elapsed = $null
        if ($null -ne $booking) { $holdingSince = [string]$booking.goUtc }
        if ([string]::IsNullOrWhiteSpace($holdingSince) -and $queue.goTimes.ContainsKey([string]$queue.state.holderBooking)) {
            $holdingSince = [string]$queue.goTimes[[string]$queue.state.holderBooking]
        }
        if (-not [string]::IsNullOrWhiteSpace($holdingSince)) {
            try {
                $since = [DateTime]::Parse($holdingSince, [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::RoundtripKind)
                $elapsed = [math]::Round(([DateTime]::UtcNow - $since.ToUniversalTime()).TotalSeconds, 0)
            } catch { }
        }
        $holder = [pscustomobject]@{
            owner = [string]$queue.state.holder; id = [string]$queue.state.holderBooking
            booking = $(if ($null -ne $booking) { [string]$booking.booking } else { '' })
            kind = $(if ($null -ne $booking) { [string]$booking.kind } else { '' })
            since = $holdingSince; elapsedSeconds = $elapsed
        }
    }
    $holds = @($queue.state.holds | ForEach-Object {
        [pscustomobject]@{ name = [string]$_.name; reason = [string]$_.reason; since = [string]$_.since }
    })
    $editorProcesses = @(Get-OrchUsageProcessRows 'Unity')
    return [ordered]@{
        updatedUtc = (Get-OrchUtc)
        claude = @(Get-OrchUsageClaudeNow $Root $Totals)
        deepseek = @($deepseekNow.running)
        stopped = [ordered]@{
            hours = [int]$StoppedHours
            recent = @($deepseekNow.recent)
            olderCount = [int]$deepseekNow.olderCount
            oldest = [string]$deepseekNow.oldest
        }
        editor = [ordered]@{
            holder = $holder; holds = @($holds); job = (Get-OrchUsageJob $Root)
            processCount = @($editorProcesses).Count
            starts = @($editorProcesses | ForEach-Object { [string]$_.start })
        }
        blender = (Get-OrchUsageProcessBlock 'Blender')
        player = (Get-OrchUsageProcessBlock 'Zombera')
        queue = @($queue.booked)
        decisions = @($queue.decisions)
        calls = @($queue.calls)
    }
}
