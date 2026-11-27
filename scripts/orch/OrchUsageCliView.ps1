# OrchUsageCliView.ps1 - derived CLI call views, percentiles, per-tool stats and Blender sources.

function Get-OrchUsagePercentile {
    param($Sorted, [double] $P)
    if ($null -eq $Sorted -or $Sorted.Count -eq 0) { return $null }
    $rank = [int][math]::Ceiling($P * $Sorted.Count)
    if ($rank -lt 1) { $rank = 1 }
    if ($rank -gt $Sorted.Count) { $rank = $Sorted.Count }
    return $Sorted[$rank - 1]
}

function Get-OrchUsageCliView {
    param($Records, $Running, $Suggestions, $SessionNames, $RunLabels, [DateTime] $NowUtc, $Ended = @())
    $available = @(Get-OrchUsageAvailableIcons)
    $cutoff = $NowUtc.AddHours(-24)
    $all = New-Object 'System.Collections.Generic.List[object]'
    foreach ($r in $Records) {
        $start = ConvertTo-OrchUsageCliDate ([string]$r.startUtc)
        $seen = ConvertTo-OrchUsageCliDate ([string]$r.seenUtc)
        $timed = [bool]$r.timed -and $null -ne $r.durationMs
        $dur = $null
        if ($timed) { $dur = [int]$r.durationMs }
        $tool = [string]$r.tool
        $command = [string]$r.command
        $suggested = Get-OrchUsageSuggestion $Suggestions $tool $command
        $ratio = 0.0; $over = $false; $red = $false
        if ($timed -and $suggested -gt 0) {
            $ratio = ([double]$dur / 1000.0) / $suggested
            $over = $ratio -gt 1.0; $red = $ratio -gt 3.0
        }
        $source = [string]$r.source
        $sourceId = [string]$r.sourceId
        $map = $SessionNames
        if ($source -eq 'deepseek') { $map = $RunLabels }
        $label = ''
        if ($null -ne $map -and $map.ContainsKey($sourceId)) { $label = [string]$map[$sourceId] }
        if ([string]::IsNullOrWhiteSpace($label)) { $label = $sourceId }
        if ([string]::IsNullOrWhiteSpace($label)) { $label = $source }
        $local = ''
        if ($start -ne [DateTime]::MinValue) { $local = $start.ToLocalTime().ToString('MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) }
        $icons = @(Get-OrchRowIcons $source $tool ($tool -eq 'blender') $available)
        $overText = ''
        if ($over) { $overText = (Format-OrchUsageDuration $dur) + ' / ' + (Format-OrchUsageDuration ($suggested * 1000.0)) + ' suggested' }
        $now = [ordered]@{
            source = $source; sourceId = $sourceId; sourceLabel = $label; tool = $tool; command = $command
            startUtc = [string]$r.startUtc; local = $local; durationMs = $dur
            durationText = (Format-OrchUsageDuration $dur); exit = $r.exit; timed = $timed
            running = $false; startEpochMs = $null; elapsedSeconds = $null
            suggestionSeconds = $suggested; over = $over; overRatio = $ratio; overRed = $red
            overText = $overText; icons = @($icons); seenUtc = [string]$r.seenUtc
        }
        $inWindow = $false
        if ($start -ne [DateTime]::MinValue) { $inWindow = ($start -ge $cutoff) }
        elseif ($seen -ne [DateTime]::MinValue) { $inWindow = ($seen -ge $cutoff) }
        if ($inWindow) { $all.Add($now) }
    }
    foreach ($p in $Running) {
        $start = ConvertTo-OrchUsageCliDate ([string]$p.startUtc)
        if ($start -eq [DateTime]::MinValue -or $start -lt $cutoff) { continue }
        $elapsed = [int](($NowUtc - $start).TotalSeconds)
        if ($elapsed -lt 0) { $elapsed = 0 }
        $tool = [string]$p.tool
        $command = [string]$p.command
        $suggested = Get-OrchUsageSuggestion $Suggestions $tool $command
        $ratio = 0.0; $over = $false; $red = $false
        if ($suggested -gt 0) {
            $ratio = [double]$elapsed / $suggested
            $over = $ratio -gt 1.0; $red = $ratio -gt 3.0
        }
        $source = [string]$p.source
        $sourceId = [string]$p.sourceId
        $map = $SessionNames
        if ($source -eq 'deepseek') { $map = $RunLabels }
        $label = ''
        if ($null -ne $map -and $map.ContainsKey($sourceId)) { $label = [string]$map[$sourceId] }
        if ([string]::IsNullOrWhiteSpace($label)) { $label = $sourceId }
        if ([string]::IsNullOrWhiteSpace($label)) { $label = $source }
        $overText = ''
        if ($over) { $overText = (Format-OrchUsageDuration ($elapsed * 1000.0)) + ' / ' + (Format-OrchUsageDuration ($suggested * 1000.0)) + ' suggested' }
        $icons = @(Get-OrchRowIcons $source $tool ($tool -eq 'blender') $available)
        $all.Add([ordered]@{
            source = $source; sourceId = $sourceId; sourceLabel = $label; tool = $tool; command = $command
            startUtc = [string]$p.startUtc; local = $start.ToLocalTime().ToString('MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
            durationMs = $null; durationText = (Format-OrchUsageDuration ($elapsed * 1000.0)); exit = $null; timed = $true
            running = $true; startEpochMs = [long]([DateTimeOffset]$start).ToUnixTimeMilliseconds(); elapsedSeconds = $elapsed
            suggestionSeconds = $suggested; over = $over; overRatio = $ratio; overRed = $red
            overText = $overText; icons = @($icons); seenUtc = [string]$p.startUtc
        })
    }
    $runningTop = @($all | Where-Object { $_.running -and [int]$_.elapsedSeconds -gt 30 } | Sort-Object { [int]$_.elapsedSeconds } -Descending)
    $finishedTop = @($all | Where-Object { -not $_.running -and $_.timed } | Sort-Object { [int]$_.durationMs } -Descending)
    $slowest24 = @(@($runningTop) + @($finishedTop) | Select-Object -First 10)
    $runningVisible = @($all | Where-Object { $_.running -and ($_.over -or [int]$_.elapsedSeconds -gt 30) } | Sort-Object { [int]$_.elapsedSeconds } -Descending)
    $top50 = @(@($runningVisible) + @($finishedTop) | Select-Object -First 50)
    $overList = @($all | Where-Object { $_.over } | Sort-Object { [double]$_.overRatio } -Descending)
    $stats = @()
    $tools = @($all | ForEach-Object { [string]$_.tool } | Sort-Object -Unique)
    foreach ($tool in $tools) {
        $items = @($all | Where-Object { [string]$_.tool -eq $tool })
        $durations = @($items | Where-Object { -not $_.running -and $_.timed } | ForEach-Object { [int]$_.durationMs } | Sort-Object)
        $p50 = Get-OrchUsagePercentile $durations 0.50
        $p95 = Get-OrchUsagePercentile $durations 0.95
        $max = $null
        if ($durations.Count -gt 0) { $max = $durations[$durations.Count - 1] }
        $total = [long]0
        foreach ($d in $durations) { $total += [long]$d }
        $untimed = @($items | Where-Object { -not $_.timed }).Count
        $stats += [ordered]@{
            tool = $tool; count = $items.Count; last24 = $items.Count
            running = @($items | Where-Object { $_.running }).Count
            p50Ms = $p50; p95Ms = $p95; maxMs = $max; totalMs = $total; untimed = $untimed
            p50Text = (Format-OrchUsageDuration $p50); p95Text = (Format-OrchUsageDuration $p95)
            maxText = (Format-OrchUsageDuration $max); totalText = (Format-OrchUsageDuration $total)
        }
    }
    $blender = @{}
    foreach ($x in $all) {
        if ([string]$x.tool -ne 'blender') { continue }
        $blender[([string]$x.source) + '|' + [string]$x.sourceId] = $true
        $blender[([string]$x.source) + '|' + [string]$x.sourceLabel] = $true
    }
    # Ended pending calls are re-labelled only; they never enter the running or timed rows.
    $unfinished = New-Object 'System.Collections.Generic.List[object]'
    foreach ($p in @($Ended)) {
        if ($null -eq $p) { continue }
        $source = [string]$p.source
        $sourceId = [string]$p.sourceId
        $map = $SessionNames
        if ($source -eq 'deepseek') { $map = $RunLabels }
        $label = ''
        if ($null -ne $map -and $map.ContainsKey($sourceId)) { $label = [string]$map[$sourceId] }
        if ([string]::IsNullOrWhiteSpace($label)) { $label = $sourceId }
        if ([string]::IsNullOrWhiteSpace($label)) { $label = $source }
        $start = ConvertTo-OrchUsageCliDate ([string]$p.startUtc)
        $local = ''
        if ($start -ne [DateTime]::MinValue) { $local = $start.ToLocalTime().ToString('MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) }
        $tool = [string]$p.tool
        $icons = @(Get-OrchRowIcons $source $tool ($tool -eq 'blender') $available)
        $unfinished.Add([ordered]@{
            source = $source; sourceId = $sourceId; sourceLabel = $label; tool = $tool
            command = [string]$p.command; startUtc = [string]$p.startUtc; local = $local
            rule = [string]$p.rule; icons = @($icons)
        })
    }
    $worst = 0.0
    if ($overList.Count -gt 0) { $worst = [double]$overList[0].overRatio }
    $notice = ''
    if ($null -ne $Suggestions) { $notice = [string]$Suggestions.Notice }
    return [ordered]@{
        slowest24 = @($slowest24); top50 = @($top50); stats = @($stats)
        over = [ordered]@{ count = $overList.Count; worstRatio = $worst; worst = @($overList | Select-Object -First 3) }
        untimed = @($all | Where-Object { -not $_.timed }).Count
        unfinished = $unfinished.ToArray()
        blenderSources = $blender; availableIcons = @($available)
        suggestionsNotice = $notice; cutoffUtc = (Get-OrchUsageUtcStamp $cutoff)
    }
}

function Test-OrchUsageCliBlenderSource {
    param($CliView, [string] $Source, [string] $SourceId)
    if ($null -eq $CliView -or $null -eq $CliView.blenderSources) { return $false }
    return $CliView.blenderSources.ContainsKey($Source + '|' + $SourceId)
}
