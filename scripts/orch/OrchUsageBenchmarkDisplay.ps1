# Presentation helpers for compact benchmark and Unity-check cards.
function Get-OrchUsageBenchmarkSummaryItemHtml {
    param([string] $Label, [string] $Value, [string] $Detail = '')
    return '<div class="benchmark-summary-item"><span>' + (Get-OrchUsageBenchmarkText $Label 48) + '</span><strong>' + (Get-OrchUsageBenchmarkText $Value 64) + '</strong><small>' + (Get-OrchUsageBenchmarkText $Detail 96) + '</small></div>'
}

function Get-OrchUsageBenchmarkCatalogSummaryHtml {
    param([int] $Count, $Results)
    if ($null -ne $Results -and $Results.available) { return Get-OrchUsageBenchmarkResultSummaryHtml $Results }
    $html = '<div class="benchmark-summary" role="group" aria-label="Benchmark catalog summary">'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'Status' ($Count.ToString() + ' Not run') 'No catalog measurements recorded'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'Duration' '—' 'No measured durations'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'vs last' '—' 'No history recorded'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'since first' '—' 'No history recorded'
    return $html + '</div>'
}

function Get-OrchUsageBenchmarkResultTotals {
    param([object[]] $Rows)
    $eligible = 0; $recorded = 0; $total = [double]0; $overflow = $false
    foreach ($row in $Rows) {
        if ($null -eq $row -or -not $row.recorded) { continue }
        $eligible++
        if ($null -eq $row.bridgeDurationMs -or -not (Test-OrchUsageBenchmarkNumber $row.bridgeDurationMs $true $false)) { continue }
        $recorded++; $total += [double]$row.bridgeDurationMs
        if ([double]::IsInfinity($total) -or [double]::IsNaN($total)) { $overflow = $true }
    }
    return [pscustomobject]@{ eligible=$eligible; recorded=$recorded; total=$total; overflow=$overflow }
}

function Get-OrchUsageBenchmarkResultTotalDisplay {
    param([object[]] $Rows)
    $totals = Get-OrchUsageBenchmarkResultTotals $Rows
    if ($totals.eligible -eq 0 -or $totals.recorded -eq 0 -or $totals.overflow) {
        $detail = if ($totals.eligible -eq 0) { 'No run records' } elseif ($totals.overflow) { 'Total unavailable: numeric overflow' } else { '0 of ' + $totals.eligible.ToString() + ' record durations recorded' }
        return [pscustomobject]@{ text='—'; detail=$detail }
    }
    $detail = $totals.recorded.ToString() + ' of ' + $totals.eligible.ToString() + ' record durations recorded'
    if ($totals.recorded -lt $totals.eligible) { $detail = 'Partial · ' + $detail }
    return [pscustomobject]@{ text=($totals.total.ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) + ' ms'); detail=$detail }
}
function Get-OrchUsageBenchmarkResultSummaryHtml {
    param($Results)
    $counts = @{ passed=0; failed=0; 'manual-passed'=0; 'manual-failed'=0; 'needs-review'=0; unavailable=0; 'execution-failed'=0; 'not-run'=0 }
    foreach ($row in @($Results.rows)) { if ($counts.ContainsKey([string]$row.status)) { $counts[[string]$row.status]++ } }
    $statusParts = @()
    foreach ($status in @('passed','failed','manual-passed','manual-failed','needs-review','unavailable','execution-failed','not-run')) {
        if ($counts[$status] -eq 0) { continue }
        $label = Get-OrchUsageBenchmarkResultLabel $status
        $statusParts += '<span class="summary-status status-' + $status + '">' + [string]$counts[$status] + ' ' + (Get-OrchUsageBenchmarkText $label 24) + '</span>'
    }
    $statusMarkup = if ($statusParts.Count -eq 0) { 'No results' } else { $statusParts -join '<span class="summary-separator" aria-hidden="true">·</span>' }
    $duration = Get-OrchUsageBenchmarkResultTotalDisplay @($Results.rows)
    $html = '<div class="benchmark-summary" role="group" aria-label="Benchmark result summary for all catalog tasks"><div class="benchmark-summary-item benchmark-status-summary"><span>Status</span><strong>' + $statusMarkup + '</strong></div>'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'Bridge total' $duration.text $duration.detail
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'vs last' '—' 'No history recorded'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'since first' '—' 'No history recorded'
    return $html + '</div>'
}

function Get-OrchUsageBenchmarkResultStatusHtml {
    param([string] $Status)
    $class = switch ($Status) {
        'passed' {'status-passed'} 'failed' {'status-failed'}
        'manual-passed' {'status-manual-passed'} 'manual-failed' {'status-manual-failed'}
        'needs-review' {'status-needs-review'} 'unavailable' {'status-unavailable'}
        'execution-failed' {'status-execution-failed'} default {'status-not-run'}
    }
    $label = Get-OrchUsageBenchmarkResultLabel $Status
    return '<span class="benchmark-result-status ' + $class + '"><span class="unity-check-dot" aria-hidden="true"></span>' + (Get-OrchUsageBenchmarkText $label 24) + '</span>'
}

function Get-OrchUsageBenchmarkUnityTotals {
    param([object[]] $Checks)
    $counts = @{ passed = 0; failed = 0; blocked = 0; 'not-run' = 0 }
    $eligible = 0; $recorded = 0; $total = [double]0; $overflow = $false
    foreach ($check in $Checks) {
        if ($null -eq $check) { continue }
        $status = [string]$check.status
        if ($counts.ContainsKey($status)) { $counts[$status]++ }
        if ($status -notin @('passed', 'failed')) { continue }
        $eligible++
        if ($null -eq $check.durationMs) { continue }
        $recorded++
        $total += [double]$check.durationMs
        if ([double]::IsInfinity($total) -or [double]::IsNaN($total)) { $overflow = $true }
    }
    return [pscustomobject]@{ counts=$counts; eligible=$eligible; recorded=$recorded; total=$total; overflow=$overflow }
}

function Get-OrchUsageBenchmarkUnitySummaryHtml {
    param([object[]] $Checks)
    $totals = Get-OrchUsageBenchmarkUnityTotals $Checks
    $counts = $totals.counts
    $statusParts = @()
    foreach ($status in @('passed','blocked','failed','not-run')) {
        if ($counts[$status] -eq 0) { continue }
        $label = switch ($status) { 'passed' {'Passed'} 'blocked' {'Blocked'} 'failed' {'Failed'} default {'Not run'} }
        $statusParts += '<span class="summary-status status-' + $status + '">' + [string]$counts[$status] + ' ' + $label + '</span>'
    }
    $statusMarkup = if ($statusParts.Count -eq 0) { 'No checks' } else { $statusParts -join '<span class="summary-separator" aria-hidden="true">·</span>' }
    $display = Get-OrchUsageBenchmarkUnityTotalDisplay $totals
    $html = '<div class="benchmark-summary" role="group" aria-label="Unity check summary">'
    $html += '<div class="benchmark-summary-item benchmark-status-summary"><span>Status</span><strong>' + $statusMarkup + '</strong></div>'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'CLI total' $display.text $display.detail
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'vs last' '—' 'Comparable run totals not recorded'
    $html += Get-OrchUsageBenchmarkSummaryItemHtml 'since first' '—' 'Comparable run totals not recorded'
    return $html + '</div>'
}

function Get-OrchUsageBenchmarkUnityTotalDisplay {
    param($Totals)
    if ($Totals.eligible -eq 0) { return [pscustomobject]@{ text='—'; detail='No passed/failed checks' } }
    $detail = $Totals.recorded.ToString() + ' of ' + $Totals.eligible.ToString() + ' executed durations recorded'
    if ($Totals.overflow) { return [pscustomobject]@{ text='—'; detail='Total unavailable: numeric overflow' } }
    if ($Totals.recorded -eq 0) { return [pscustomobject]@{ text='—'; detail=$detail } }
    $text = $Totals.total.ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) + ' ms'
    if ($Totals.recorded -lt $Totals.eligible) { $detail = 'Partial · ' + $detail }
    else { $detail = $Totals.recorded.ToString() + ' of ' + $Totals.eligible.ToString() + ' executed durations recorded' }
    return [pscustomobject]@{ text=$text; detail=$detail }
}

function Get-OrchUsageBenchmarkGeneratedLabel {
    param($GeneratedUtc)
    $stamp = [DateTimeOffset]::MinValue
    if ([DateTimeOffset]::TryParse([string]$GeneratedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$stamp)) {
        $iso = $stamp.ToUniversalTime().ToString('o')
        $label = $stamp.ToUniversalTime().ToString('MMM d, HH:mm', [Globalization.CultureInfo]::InvariantCulture) + ' UTC'
        return [pscustomobject]@{ label=$label; iso=$iso }
    }
    return [pscustomobject]@{ label='—'; iso='' }
}

function Get-OrchUsageBenchmarkAgeInfo {
    param($CompletedUtc)
    if ([string]::IsNullOrWhiteSpace([string]$CompletedUtc)) { return [pscustomobject]@{ label='—'; title='Completion time not recorded' } }
    $completed = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse([string]$CompletedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$completed)) { return [pscustomobject]@{ label='—'; title='Completion timestamp invalid' } }
    $minutes = ([DateTimeOffset]::UtcNow - $completed.ToUniversalTime()).TotalMinutes
    if ($minutes -lt 0 -or [double]::IsInfinity($minutes) -or [double]::IsNaN($minutes)) { return [pscustomobject]@{ label='—'; title='Completion timestamp is in the future' } }
    $m = [long][math]::Floor($minutes)
    $ageLbl = if ($m -ge 1440) {
        $d = [long][math]::Floor($m / 1440)
        $h = [long][math]::Floor(($m % 1440) / 60)
        if ($h -gt 0) { "$($d)d $($h)h" } else { "$($d)d" }
    } elseif ($m -ge 60) {
        $h = [long][math]::Floor($m / 60)
        $rm = [long]($m % 60)
        if ($rm -gt 0) { "$($h)h $($rm)m" } else { "$($h)h" }
    } else { "$($m)m" }
    return [pscustomobject]@{ label=$ageLbl; title='Completed at ' + [string]$CompletedUtc + ' UTC' }
}

function Get-OrchUsageBenchmarkUnityStatusClass {
    param([string] $Status)
    switch ($Status) {
        'passed' { 'status-passed' }
        'blocked' { 'status-blocked' }
        'failed' { 'status-failed' }
        'not-run' { 'status-not-run' }
        default { 'status-unknown' }
    }
}

function Get-OrchUsageBenchmarkUnityStatusHtml {
    param([string] $Status)
    $label = switch ($Status) {
        'passed' { 'Passed' }
        'blocked' { 'Blocked' }
        'failed' { 'Failed' }
        'not-run' { 'Not run' }
        default { 'Unknown' }
    }
    $class = Get-OrchUsageBenchmarkUnityStatusClass $Status
    return '<span class="unity-check-status ' + $class + '"><span class="unity-check-dot" aria-hidden="true"></span>' + $label + '</span>'
}
