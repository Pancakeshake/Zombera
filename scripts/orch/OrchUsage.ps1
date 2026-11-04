# OrchUsage.ps1 - `orch usage`, the HTML page, and the single-instance watcher.
# Windows PowerShell 5.1 only. The watcher never calls an AI service: it only rereads files.

function Get-OrchUsageSessionName {
    param($Session, $Names)
    if ($null -eq $Session) { return '' }
    $id = [string]$Session.id
    if ($Names.ContainsKey($id)) { return [string]$Names[$id] }
    $text = [string]$Session.project
    if (-not [string]::IsNullOrWhiteSpace([string]$Session.branch)) { $text += ' / ' + [string]$Session.branch }
    return $text
}

function Format-OrchUsageSeconds {
    param($Value)
    if ($null -eq $Value) { return '-' }
    return ([double]$Value).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 's'
}

function Get-OrchUsagePriceCost {
    param($Prices, $Row)
    if ($null -eq $Prices) { return $null }
    # cacheWrite has no separate price key; bill it at the input rate.
    return (([double]$Row.input + [double]$Row.cacheWrite) * $Prices.input +
        [double]$Row.cacheRead * $Prices.cacheRead + [double]$Row.output * $Prices.output) / 1000000.0
}

function Get-OrchUsageTextReport {
    param([string] $Root, $Totals, $Now, [string] $Since, [string] $By)
    $names = Read-OrchUsageNames $Root
    $prices = Read-OrchUsagePrices $Root
    $today = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $lines = @(
        "usage updated=$($Totals.updatedUtc) catchingUp=$($Totals.catchingUp) bytesRead=$($Totals.bytesRead)"
    )
    $tc = New-OrchUsageTotalsZero
    $td = New-OrchUsageTotalsZero
    foreach ($d in @($Totals.days)) {
        if ([string]$d.date -eq $today) {
            if ([string]$d.provider -eq 'claude') { Add-OrchUsageDayTotals $tc $d }
            if ([string]$d.provider -eq 'deepseek') { Add-OrchUsageDayTotals $td $d }
        }
    }
    $crShare = 0.0
    if ([long]$tc.total -gt 0) { $crShare = [math]::Round(100.0 * [double]$tc.cacheRead / [double]$tc.total, 1) }
    $lines += "today claude tokens=$(Format-OrchUsageNumber $tc.total) input=$(Format-OrchUsageNumber $tc.input) cacheWrite=$(Format-OrchUsageNumber $tc.cacheWrite) cacheRead=$(Format-OrchUsageNumber $tc.cacheRead) output=$(Format-OrchUsageNumber $tc.output) cacheReadShare=$crShare%"
    $dsCost = 'price not set'
    if ($null -ne $prices) { $dsCost = Format-OrchUsageMoney (Get-OrchUsagePriceCost $prices $td) }
    $lines += "today deepseek tokens=$(Format-OrchUsageNumber $td.total) input=$(Format-OrchUsageNumber $td.input) cacheWrite=$(Format-OrchUsageNumber $td.cacheWrite) cacheRead=$(Format-OrchUsageNumber $td.cacheRead) output=$(Format-OrchUsageNumber $td.output) price=$dsCost"
    if ($By -eq 'day') {
        $lines += 'tokens per day:'
        $shown = @($Totals.days | Where-Object { [string]::IsNullOrWhiteSpace($Since) -or [string]$_.date -ge $Since } |
            Sort-Object date -Descending | Select-Object -First 10)
        if ($shown.Count -eq 0) { $lines += '  (none)' }
        foreach ($d in $shown) {
            $lines += "  $($d.date) $($d.provider) steps=$($d.messages) input=$($d.input) cacheWrite=$($d.cacheWrite) cacheRead=$($d.cacheRead) output=$($d.output)"
        }
    } elseif ($By -eq 'run') {
        $lines += 'deepseek runs (newest 10):'
        $shown = @($Totals.runs | Where-Object { [string]::IsNullOrWhiteSpace($Since) -or [string]$_.start -ge $Since } | Select-Object -First 10)
        if ($shown.Count -eq 0) { $lines += '  (none)' }
        foreach ($r in $shown) {
            $cost = 'price not set'
            if ($null -ne $prices) { $cost = Format-OrchUsageMoney (Get-OrchUsagePriceCost $prices $r) }
            $lines += "  $($r.folder) kind=$($r.kind) status=$($r.status) elapsed=$(Format-OrchUsageSeconds $r.elapsed) tokens=$(Format-OrchUsageNumber $r.total) steps=$($r.steps) price=$cost $($r.brief)"
        }
    } else {
        $lines += 'top chats (10 by tokens):'
        $shown = @($Totals.sessions | Where-Object {
            [string]::IsNullOrWhiteSpace($Since) -or [string]::IsNullOrWhiteSpace([string]$_.last) -or [string]$_.last.Substring(0, 10) -ge $Since
        } | Sort-Object total -Descending | Select-Object -First 10)
        if ($shown.Count -eq 0) { $lines += '  (none)' }
        foreach ($s in $shown) {
            $lines += "  $(Get-OrchUsageSessionName $s $names) messages=$($s.messages) input=$($s.input) cacheWrite=$($s.cacheWrite) cacheRead=$($s.cacheRead) output=$($s.output) total=$($s.total) cacheReadShare=$($s.cacheReadShare)% last=$($s.last)"
        }
    }
    $lines += 'now:'
    $lines += "  claude=$( @($Now.claude).Count ) deepseek=$( @($Now.deepseek | Where-Object { $_.status -eq 'running' }).Count ) editorProcesses=$($Now.editor.processCount) blender=$($Now.blender.count) player=$($Now.player.count)"
    $lines += 'editor queue:'
    $shown = @($Totals.bookings | Select-Object -Last 10)
    if ($shown.Count -eq 0) { $lines += '  (none)' }
    foreach ($b in $shown) {
        $lines += "  $($b.id) $($b.state) what=$($b.booking) wait=$(Format-OrchUsageSeconds $b.waitSeconds) hold=$(Format-OrchUsageSeconds $b.holdSeconds)"
    }
    $c = $Totals.checks
    if ($c.available) {
        $lines += "checks today runs=$($c.todayRuns) pass=$($c.todayPassRuns) fail=$($c.todayFailRuns)"
    } else { $lines += 'checks: (no results ledger)' }
    return @($lines)
}

function Add-OrchUsageLog {
    param([string] $Root, [string] $Text)
    $path = Join-Path (Join-Path $Root 'usage') 'watch.log'
    try {
        $dir = [IO.Path]::GetDirectoryName($path)
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        [IO.File]::AppendAllText($path, (Get-OrchUtc) + ' ' + $Text + "`r`n", (New-Object Text.UTF8Encoding($false)))
    } catch { }
}

function Enter-OrchUsageWatchLock {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'watch.lock'
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    for ($i = 0; $i -lt 4; $i++) {
        try {
            $fs = New-Object IO.FileStream($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try {
                $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes([string]$PID)
                $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true)
            } finally { $fs.Dispose() }
            return $true
        } catch {
            $existing = 0
            try { $null = [int]::TryParse(([IO.File]::ReadAllText($path)).Trim(), [ref]$existing) } catch { }
            $alive = $false
            if ($existing -gt 0) { $alive = ($null -ne (Get-Process -Id $existing -ErrorAction SilentlyContinue)) }
            if ($alive) { return $false }
            try { [IO.File]::Delete($path) } catch { return $false }
        }
    }
    return $false
}

function Exit-OrchUsageWatchLock {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'usage') 'watch.lock'
    try {
        if ([IO.File]::Exists($path) -and ([IO.File]::ReadAllText($path)).Trim() -eq [string]$PID) { [IO.File]::Delete($path) }
    } catch { }
}

function Invoke-OrchUsageWatch {
    param([string] $Root, [int] $NowSeconds, [int] $TotalsSeconds)
    if ($NowSeconds -lt 1 -or $TotalsSeconds -lt 1) { Throw-Orch 3 'usage: watch intervals must be positive seconds' }
    if (-not (Enter-OrchUsageWatchLock $Root)) { Throw-Orch 2 'usage watch: another watcher is already running' }
    $usageDir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
    $flag = Join-Path $usageDir 'stop.flag'
    if ([IO.File]::Exists($flag)) {
        # A previous watcher may have exited before consuming its stop flag. Removing this
        # exact flag here prevents a fresh watcher from stopping before its first render.
        try { [IO.File]::Delete($flag) } catch { }
    }
    Add-OrchUsageLog $Root "watch start pid=$PID now=${NowSeconds}s totals=${TotalsSeconds}s"
    $stopSeen = $false
    try {
        $nextTotals = [DateTime]::MinValue
        $nextNow = [DateTime]::MinValue
        while (-not $stopSeen) {
            if ([IO.File]::Exists($flag)) { $stopSeen = $true; break }
            if ([DateTime]::UtcNow -ge $nextTotals) {
                $totals = Update-OrchUsage $Root
                $nextTotals = [DateTime]::UtcNow.AddSeconds($TotalsSeconds)
            }
            $now = Get-OrchUsageNow $Root $totals
            $null = Write-OrchUsagePage $Root $totals $now '' 'session'
            Add-OrchUsageLog $Root "page updated claude=$(@($now.claude).Count) deepseek=$(@($now.deepseek).Count) catchingUp=$($totals.catchingUp)"
            $nextNow = [DateTime]::UtcNow.AddSeconds($NowSeconds)
            while ([DateTime]::UtcNow -lt $nextNow) {
                Start-Sleep -Seconds 1
                if ([IO.File]::Exists($flag)) { $stopSeen = $true; break }
            }
        }
    } catch {
        Add-OrchUsageLog $Root ('watch error ' + $_.Exception.Message)
        throw
    } finally {
        if ($stopSeen -or [IO.File]::Exists($flag)) {
            # Delete only this watcher's stop flag. A flag left behind would stop the
            # next watcher before it rendered, so consuming it is part of stopping.
            try { if ([IO.File]::Exists($flag)) { [IO.File]::Delete($flag) } } catch { }
        }
        Exit-OrchUsageWatchLock $Root
        Add-OrchUsageLog $Root 'watch stop'
    }
    return (New-OrchOutput 'usage watch: stopped' ([ordered]@{ stopped = $true }))
}

function Invoke-OrchUsageStop {
    param([string] $Root)
    $usageDir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
    $flag = Join-Path $usageDir 'stop.flag'
    Write-OrchTextAtomic -Path $flag -Text ((Get-OrchUtc) + "`n")
    return (New-OrchOutput "usage watch: stop requested ($flag)" ([ordered]@{ stop = $true; flag = $flag }))
}

function Invoke-OrchUsageReport {
    param([string] $Root, [string] $Since, [string] $By, [bool] $Html)
    $totals = Update-OrchUsage $Root
    $now = Get-OrchUsageNow $Root $totals
    if ($Html) {
        $written = Write-OrchUsagePage $Root $totals $now $Since $By
        $text = "usage page $($written.Path) bytes=$($written.Bytes)"
        return (New-OrchOutput $text ([ordered]@{
            path = $written.Path; bytes = $written.Bytes; updatedUtc = [string]$totals.updatedUtc
            catchingUp = [bool]$totals.catchingUp
        }))
    }
    $text = Get-OrchUsageTextReport $Root $totals $now $Since $By
    $names = Read-OrchUsageNames $Root
    $sessionData = @()
    foreach ($s in @($totals.sessions)) {
        $copy = $s.PSObject.Copy()
        $copy | Add-Member -NotePropertyName name -NotePropertyValue (Get-OrchUsageSessionName $s $names) -Force
        $sessionData += $copy
    }
    $data = [ordered]@{
        updatedUtc = [string]$totals.updatedUtc; catchingUp = [bool]$totals.catchingUp
        bytesRead = [long]$totals.bytesRead; budgetBytes = [long]$totals.budgetBytes
        sessions = @($sessionData); days = @($totals.days); runs = @($totals.runs)
        bookings = @($totals.bookings); checks = $totals.checks; now = $now
    }
    return (New-OrchOutput $text $data)
}

function Invoke-OrchUsageCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    if ($Verb -eq 'watch') {
        if ((Get-OrchOpt $parsed 'stop') -eq 'true') { return (Invoke-OrchUsageStop $Root) }
        $nowSeconds = 15; $totalsSeconds = 60
        $raw = Get-OrchOpt $parsed 'nowseconds'
        if (-not [string]::IsNullOrWhiteSpace($raw)) {
            if (-not [int]::TryParse($raw, [ref]$nowSeconds) -or $nowSeconds -lt 1) { Throw-Orch 3 'usage: -NowSeconds must be a positive integer' }
        }
        $raw = Get-OrchOpt $parsed 'totalsseconds'
        if (-not [string]::IsNullOrWhiteSpace($raw)) {
            if (-not [int]::TryParse($raw, [ref]$totalsSeconds) -or $totalsSeconds -lt 1) { Throw-Orch 3 'usage: -TotalsSeconds must be a positive integer' }
        }
        return (Invoke-OrchUsageWatch $Root $nowSeconds $totalsSeconds)
    }
    $by = Get-OrchOpt $parsed 'by'
    if ([string]::IsNullOrWhiteSpace($by)) { $by = 'session' }
    if ($by -notin @('session', 'day', 'run')) { Throw-Orch 3 'usage: -By must be session|day|run' }
    $since = Get-OrchOpt $parsed 'since'
    if (-not [string]::IsNullOrWhiteSpace($since)) {
        $d = [DateTime]::MinValue
        if (-not [DateTime]::TryParseExact($since, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::None, [ref]$d)) { Throw-Orch 3 'usage: -Since must be yyyy-MM-dd' }
    }
    $html = ((Get-OrchOpt $parsed 'html') -eq 'true')
    return (Invoke-OrchUsageReport $Root $since $by $html)
}
