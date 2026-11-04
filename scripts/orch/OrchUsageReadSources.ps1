# OrchUsageReadSources.ps1 - per-source parsers and totals rebuilding for usage.
function Add-OrchUsageTranscriptLine {
    param($Rec, $Obj, [long] $LineOffset, $Seen, [bool] $NoDedupe)
    if ($null -eq $Obj) { return }
    $type = ''
    if (Test-OrchProp $Obj 'type') { $type = [string]$Obj.type }
    $stamp = ''
    if (Test-OrchProp $Obj 'timestamp') { $stamp = [string]$Obj.timestamp }
    $when = [DateTime]::UtcNow
    if (-not [string]::IsNullOrWhiteSpace($stamp)) {
        try {
            $when = [DateTime]::Parse($stamp, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
            $stamp = Get-OrchUsageUtcStamp $when
            if ([string]::IsNullOrWhiteSpace([string]$Rec.agg.first) -or $stamp -lt [string]$Rec.agg.first) {
                $Rec.agg.first = $stamp
            }
            if ([string]::IsNullOrWhiteSpace([string]$Rec.agg.last) -or $stamp -gt [string]$Rec.agg.last) {
                $Rec.agg.last = $stamp
            }
        } catch { $stamp = '' }
    }
    if ((Test-OrchProp $Obj 'cwd') -and [string]::IsNullOrWhiteSpace([string]$Rec.agg.cwd)) {
        $Rec.agg.cwd = [string]$Obj.cwd
    }
    if ((Test-OrchProp $Obj 'gitBranch') -and [string]::IsNullOrWhiteSpace([string]$Rec.agg.branch)) {
        $Rec.agg.branch = [string]$Obj.gitBranch
    }
    if ($type -ne 'assistant' -or -not (Test-OrchProp $Obj 'message')) { return }
    $message = $Obj.message
    if ($null -eq $message -or -not (Test-OrchProp $message 'usage')) { return }
    $id = ''
    if (Test-OrchProp $message 'id') { $id = [string]$message.id }
    if (-not [string]::IsNullOrWhiteSpace($id)) {
        if (-not $NoDedupe -and $Seen.Contains($id)) { return }
        if (-not $Seen.Contains($id)) { $null = $Seen.Add($id) }
    }
    $u = $message.usage
    $inTok = Get-OrchUsageLong $u.input_tokens
    $cwTok = Get-OrchUsageLong $u.cache_creation_input_tokens
    $crTok = Get-OrchUsageLong $u.cache_read_input_tokens
    $outTok = Get-OrchUsageLong $u.output_tokens
    $thinkTok = [long]0
    if (Test-OrchProp $u 'output_tokens_details') {
        $thinkTok = Get-OrchUsageLong $u.output_tokens_details.thinking_tokens
    }
    $Rec.agg.messages = [long]$Rec.agg.messages + 1
    $Rec.agg.input = [long]$Rec.agg.input + $inTok
    $Rec.agg.cacheWrite = [long]$Rec.agg.cacheWrite + $cwTok
    $Rec.agg.cacheRead = [long]$Rec.agg.cacheRead + $crTok
    $Rec.agg.output = [long]$Rec.agg.output + $outTok
    $Rec.agg.thinking = [long]$Rec.agg.thinking + $thinkTok
    $day = $when.ToLocalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    if (-not $Rec.agg.days.ContainsKey($day)) {
        $Rec.agg.days[$day] = @{
            messages = [long]0; input = [long]0; cacheWrite = [long]0; cacheRead = [long]0
            output = [long]0; thinking = [long]0
        }
    }
    $d = $Rec.agg.days[$day]
    $d.messages = [long]$d.messages + 1
    $d.input = [long]$d.input + $inTok
    $d.cacheWrite = [long]$d.cacheWrite + $cwTok
    $d.cacheRead = [long]$d.cacheRead + $crTok
    $d.output = [long]$d.output + $outTok
    $d.thinking = [long]$d.thinking + $thinkTok
}

function Add-OrchUsageRunLine {
    param($Rec, $Obj)
    if ($null -eq $Obj -or -not (Test-OrchProp $Obj 'usage')) { return }
    $u = $Obj.usage
    $inTok = Get-OrchUsageLong $u.inputTokens
    $outTok = Get-OrchUsageLong $u.outputTokens
    $crTok = Get-OrchUsageLong $u.cacheReadTokens
    $cwTok = Get-OrchUsageLong $u.cacheWriteTokens
    $totTok = Get-OrchUsageLong $u.totalTokens
    # Observed on real runs: each event is a per-step report, not a running total.
    # 25826+5760+69=31655, 989+31616+135=32740, 142+32640+157=32939. Sum the steps.
    $Rec.run.input = [long]$Rec.run.input + $inTok
    $Rec.run.output = [long]$Rec.run.output + $outTok
    $Rec.run.cacheRead = [long]$Rec.run.cacheRead + $crTok
    $Rec.run.cacheWrite = [long]$Rec.run.cacheWrite + $cwTok
    $Rec.run.total = [long]$Rec.run.total + $totTok
    $Rec.run.steps = [long]$Rec.run.steps + 1
}

function Get-OrchUsageChecks {
    param([string] $Root)
    $path = Get-OrchResultsPath $Root
    $result = [ordered]@{
        available = [IO.File]::Exists($path); todayRuns = 0; todayPassRuns = 0
        todayFailRuns = 0; totalRecords = 0
    }
    if (-not $result.available) { return $result }
    $read = Read-OrchResults $Root
    $result.totalRecords = @($read.Records).Count
    $today = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $runs = @{}
    foreach ($rec in @($read.Records)) {
        $run = [string]$rec.runId
        if ([string]::IsNullOrWhiteSpace($run)) { $run = 'record-' + [string]$rec.seq }
        if (-not $runs.ContainsKey($run)) { $runs[$run] = [pscustomobject]@{ Today = $false; Pass = $true } }
        $isToday = $false
        if (Test-OrchProp $rec 'utc') {
            try {
                $when = [DateTime]::Parse([string]$rec.utc, [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::RoundtripKind)
                $isToday = ($when.ToLocalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture) -eq $today)
            } catch { }
        }
        if ($isToday) { $runs[$run].Today = $true }
        if ([string]$rec.status -ne 'pass') { $runs[$run].Pass = $false }
    }
    foreach ($key in @($runs.Keys)) {
        if (-not $runs[$key].Today) { continue }
        $result.todayRuns++
        if ($runs[$key].Pass) { $result.todayPassRuns++ } else { $result.todayFailRuns++ }
    }
    return $result
}

function Get-OrchUsageEditorBookings {
    param([string] $Root)
    $store = Read-OrchStore $Root
    $items = @{}
    $nowUtc = [DateTime]::UtcNow
    foreach ($evt in @($store.Events)) {
        $cmd = [string]$evt.cmd
        $id = ''
        if (Test-OrchProp $evt 'id') { $id = [string]$evt.id }
        if ($cmd -eq 'queue.book' -and [string]$evt.kind -eq 'editor') {
            $items[$id] = [ordered]@{
                id = $id; owner = [string]$evt.owner; booking = [string]$evt.booking
                state = 'booked'; bookUtc = [string]$evt.utc; goUtc = ''; releaseUtc = ''
                result = ''; waitSeconds = $null; holdSeconds = $null; open = $true
            }
        } elseif ($items.ContainsKey($id)) {
            $b = $items[$id]
            if ($cmd -eq 'queue.go') { $b.state = 'holding'; $b.goUtc = [string]$evt.utc; $b.open = $true }
            elseif ($cmd -eq 'queue.release') {
                $b.state = 'released-' + [string]$evt.result; $b.releaseUtc = [string]$evt.utc
                $b.result = [string]$evt.result; $b.open = $false
            } elseif ($cmd -eq 'queue.cancel') { $b.state = 'cancelled'; $b.open = $false }
        }
    }
    $list = @()
    foreach ($key in @($items.Keys)) {
        $b = $items[$key]
        $book = [DateTime]::MinValue; $go = [DateTime]::MinValue; $release = [DateTime]::MinValue
        if (-not [string]::IsNullOrWhiteSpace([string]$b.bookUtc)) {
            try { $book = [DateTime]::Parse([string]$b.bookUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } catch { }
        }
        if (-not [string]::IsNullOrWhiteSpace([string]$b.goUtc)) {
            try { $go = [DateTime]::Parse([string]$b.goUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } catch { }
        }
        if (-not [string]::IsNullOrWhiteSpace([string]$b.releaseUtc)) {
            try { $release = [DateTime]::Parse([string]$b.releaseUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } catch { }
        }
        if ($book -ne [DateTime]::MinValue) {
            $end = $nowUtc
            if ($go -ne [DateTime]::MinValue) { $end = $go }
            $b.waitSeconds = [math]::Round(($end - $book).TotalSeconds, 1)
        }
        if ($go -ne [DateTime]::MinValue) {
            $end = $nowUtc
            if ($release -ne [DateTime]::MinValue) { $end = $release }
            $b.holdSeconds = [math]::Round(($end - $go).TotalSeconds, 1)
        }
        $list += [pscustomobject]$b
    }
    return @($list | Sort-Object @{ Expression = { [string]$_.bookUtc } })
}

function Build-OrchUsageTotals {
    param([string] $Root, $Cursor, [bool] $CatchingUp, [long] $BytesRead)
    $sessionMap = @{}
    $dayMap = @{}
    foreach ($path in @($Cursor.files.Keys)) {
        $rec = $Cursor.files[$path]
        if ([string]$rec.kind -ne 'transcript') { continue }
        $a = $rec.agg
        $id = [string]$a.id
        if ([string]::IsNullOrWhiteSpace($id)) { $id = [IO.Path]::GetFileNameWithoutExtension($path) }
        if (-not $sessionMap.ContainsKey($id)) {
            $sessionMap[$id] = [ordered]@{
                id = $id; project = [string]$a.project; cwd = ''; branch = ''
                first = ''; last = ''; messages = [long]0; input = [long]0
                cacheWrite = [long]0; cacheRead = [long]0; output = [long]0; thinking = [long]0
            }
        }
        $s = $sessionMap[$id]
        if ([string]::IsNullOrWhiteSpace([string]$s.project)) { $s.project = [string]$a.project }
        if ([string]::IsNullOrWhiteSpace([string]$s.cwd)) { $s.cwd = [string]$a.cwd }
        if ([string]::IsNullOrWhiteSpace([string]$s.branch)) { $s.branch = [string]$a.branch }
        if (-not [string]::IsNullOrWhiteSpace([string]$a.first) -and
            ([string]::IsNullOrWhiteSpace([string]$s.first) -or [string]$a.first -lt [string]$s.first)) { $s.first = [string]$a.first }
        if (-not [string]::IsNullOrWhiteSpace([string]$a.last) -and
            ([string]::IsNullOrWhiteSpace([string]$s.last) -or [string]$a.last -gt [string]$s.last)) { $s.last = [string]$a.last }
        foreach ($n in @('messages', 'input', 'cacheWrite', 'cacheRead', 'output', 'thinking')) {
            $s[$n] = [long]$s[$n] + [long]$a[$n]
        }
        foreach ($day in @($a.days.Keys)) {
            $key = [string]$day + '|claude'
            if (-not $dayMap.ContainsKey($key)) {
                $dayMap[$key] = [ordered]@{ date = [string]$day; provider = 'claude'; messages = [long]0
                    input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0; thinking = [long]0 }
            }
            $d = $dayMap[$key]; $sd = $a.days[$day]
            foreach ($n in @('messages', 'input', 'cacheWrite', 'cacheRead', 'output', 'thinking')) {
                $d[$n] = [long]$d[$n] + [long]$sd[$n]
            }
        }
    }
    $runs = @()
    foreach ($folder in @(Get-OrchUsageRunFolders $Root)) {
        $meta = Get-OrchUsageRunMeta $folder
        $eventsPath = Join-Path $folder 'events.ndjson'
        $rec = $null
        if ($Cursor.files.ContainsKey($eventsPath)) { $rec = $Cursor.files[$eventsPath] }
        $r = New-OrchUsageRunAgg
        if ($null -ne $rec -and $null -ne $rec.run) { $r = $rec.run }
        $run = [ordered]@{
            folder = $meta.Name; path = $meta.Folder; brief = $meta.Brief
            kind = $(if ($meta.Lab) { 'lab' } else { 'live' }); start = ''
            elapsed = $meta.Elapsed; exit = $meta.Exit; status = $meta.Status
            input = [long]$r.input; cacheRead = [long]$r.cacheRead; cacheWrite = [long]$r.cacheWrite
            output = [long]$r.output; total = [long]$r.total; steps = [long]$r.steps
        }
        if ($meta.Start -ne [DateTime]::MinValue) {
            $run.start = $meta.Start.ToString('yyyy-MM-ddTHH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
            $day = $meta.Start.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
            if ([long]$r.input + [long]$r.output + [long]$r.cacheRead + [long]$r.cacheWrite -gt 0) {
                $key = $day + '|deepseek'
                if (-not $dayMap.ContainsKey($key)) {
                    $dayMap[$key] = [ordered]@{ date = $day; provider = 'deepseek'; messages = [long]0
                        input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0; thinking = [long]0 }
                }
                $d = $dayMap[$key]
                $d.messages = [long]$d.messages + [long]$r.steps
                $d.input = [long]$d.input + [long]$r.input
                $d.cacheWrite = [long]$d.cacheWrite + [long]$r.cacheWrite
                $d.cacheRead = [long]$d.cacheRead + [long]$r.cacheRead
                $d.output = [long]$d.output + [long]$r.output
            }
        }
        $runs += [pscustomobject]$run
    }
    $sessions = @()
    foreach ($s in @($sessionMap.Values)) {
        $total = [long]$s.input + [long]$s.cacheRead + [long]$s.cacheWrite + [long]$s.output
        $share = 0.0
        if ($total -gt 0) { $share = [math]::Round(100.0 * [double]$s.cacheRead / [double]$total, 1) }
        $sessions += [pscustomobject]@{
            id = [string]$s.id; project = [string]$s.project; cwd = [string]$s.cwd
            branch = [string]$s.branch; first = [string]$s.first; last = [string]$s.last
            messages = [long]$s.messages; input = [long]$s.input; cacheWrite = [long]$s.cacheWrite
            cacheRead = [long]$s.cacheRead; output = [long]$s.output; thinking = [long]$s.thinking
            total = [long]$total; cacheReadShare = $share
        }
    }
    $days = @($dayMap.Values | Sort-Object date, provider)
    $bookings = @(Get-OrchUsageEditorBookings $Root)
    return [ordered]@{
        version = 1; updatedUtc = (Get-OrchUtc); catchingUp = $CatchingUp
        bytesRead = $BytesRead; budgetBytes = 0
        sessions = @($sessions); days = @($days); runs = @($runs | Sort-Object start -Descending)
        bookings = @($bookings); checks = (Get-OrchUsageChecks $Root)
    }
}
