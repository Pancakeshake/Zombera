# OrchUsageCliPage.ps1 - server-rendered slowest-calls card, CLI tables and text block.
# Windows PowerShell 5.1 only. No control here stops or slows a call.

function Get-OrchUsageIconSpans {
    param($Icons)
    $html = ''
    foreach ($name in @($Icons)) {
        if ([string]::IsNullOrWhiteSpace([string]$name)) { continue }
        $html += '<span class="ico ico-' + (ConvertTo-OrchUsageHtmlText ([string]$name)) + '" aria-hidden="true"></span>'
    }
    return $html
}

function Get-OrchUsageOverPill {
    param($Call)
    if ($null -eq $Call -or -not [bool]$Call.over) { return '' }
    $cls = 'pill over amber'
    if ([bool]$Call.overRed) { $cls = 'pill over red' }
    $ratio = [double]$Call.overRatio
    return '<span class="' + $cls + '">Over ' + $ratio.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'x</span>'
}

function Get-OrchUsageRunningPill {
    param($Call)
    if ($null -eq $Call -or -not [bool]$Call.running) { return '' }
    return '<span class="pill running">Running</span>'
}

function Get-OrchUsageCliDurationHtml {
    param($Call)
    if ($null -ne $Call -and [bool]$Call.running) {
        return '<span class="cli-elapsed" data-cli-start="' + [string]$Call.startEpochMs + '">' +
            (ConvertTo-OrchUsageHtmlText ([string]$Call.durationText)) + '</span>'
    }
    return '<span class="cli-finished">' + (ConvertTo-OrchUsageHtmlText ([string]$Call.durationText)) + '</span>'
}

function Get-OrchUsageCliRowHtml {
    param($Call, [bool] $InTable = $false)
    $tool = ConvertTo-OrchUsageHtmlText ([string]$Call.tool)
    $source = ConvertTo-OrchUsageHtmlText (([string]$Call.source) + ' · ' + [string]$Call.sourceLabel)
    $command = ConvertTo-OrchUsageHtmlText ([string]$Call.command)
    $local = ConvertTo-OrchUsageHtmlText ([string]$Call.local)
    $icons = Get-OrchUsageIconSpans $Call.icons
    $dur = Get-OrchUsageCliDurationHtml $Call
    $run = Get-OrchUsageRunningPill $Call
    $over = Get-OrchUsageOverPill $Call
    $suggest = ''
    if ([bool]$Call.over) { $suggest = '<span class="suggest">' + (ConvertTo-OrchUsageHtmlText ([string]$Call.overText)) + '</span>' }
    if ($InTable) {
        $exit = '-'
        if ($null -ne $Call.exit) { $exit = [string]$Call.exit }
        return '<tr data-tool="' + $tool + '"><td class="num">' + $dur + ' ' + $run + '</td><td>' + $tool +
            '</td><td>' + $source + '</td><td>' + $icons + $command + '</td><td>' + $local +
            '</td><td class="num">' + (ConvertTo-OrchUsageHtmlText $exit) + '</td><td>' + $over + ' ' + $suggest + '</td></tr>'
    }
    return '<div class="cli-row" data-tool="' + $tool + '"><div class="cli-main"><div class="cli-cmd">' + $icons +
        $command + '</div><div class="cli-meta">' + $tool + ' · ' + $source + ' · ' + $local +
        '</div></div><div class="cli-time">' + $dur + ' ' + $run + ' ' + $over + ' ' + $suggest + '</div></div>'
}

function Get-OrchUsageSlowestHtml {
    param($Cli)
    $html = '<section class="card" id="slowest-card"><div class="card-head"><span>Slowest CLI calls · last 24 h</span><span>local time</span></div>'
    $rows = @($Cli.slowest24)
    if ($rows.Count -eq 0) {
        $html += '<div class="empty">No timed CLI calls in the last 24 h.</div>'
    } else {
        $html += '<div class="cli-list">'
        foreach ($c in $rows) { $html += (Get-OrchUsageCliRowHtml $c $false) }
        $html += '</div>'
    }
    $html += '<p class="note">Times are local. Over pills are suggestions only; nothing is stopped, refused or slowed.</p></section>'
    return $html
}

function Get-OrchUsageCliTablesHtml {
    param($Cli)
    $tools = @($Cli.top50 | ForEach-Object { [string]$_.tool } | Sort-Object -Unique)
    $html = '<section class="card" id="cli-card"><div class="card-head"><span>CLI calls · top 50</span><span>local time</span></div>'
    $html += '<div class="cli-filters" id="cli-filters"><button type="button" class="btn cli-filter" data-cli-filter="all">All</button>'
    foreach ($t in $tools) {
        $html += '<button type="button" class="btn cli-filter" data-cli-filter="' + (ConvertTo-OrchUsageHtmlText $t) + '">' + (ConvertTo-OrchUsageHtmlText $t) + '</button>'
    }
    $html += '</div><div class="table-scroll"><table id="cli-table"><thead><tr><th class="num">duration</th><th>tool</th><th>source</th><th>command</th><th>local</th><th class="num">exit</th><th>suggestion</th></tr></thead><tbody>'
    if (@($Cli.top50).Count -eq 0) {
        $html += '<tr><td colspan="7" class="empty">(none)</td></tr>'
    } else {
        foreach ($c in @($Cli.top50)) { $html += (Get-OrchUsageCliRowHtml $c $true) }
    }
    $html += '</tbody></table></div><p class="note">Filter buttons hide rows locally; no network call is made.</p></section>'
    $html += '<section class="card" id="cli-tool-card"><div class="card-head"><span>CLI calls by tool · last 24 h</span><span>nearest rank</span></div><div class="table-scroll"><table id="cli-tool-table"><thead><tr><th>tool</th><th class="num">count</th><th class="num">p50</th><th class="num">p95</th><th class="num">max</th><th class="num">total</th><th class="num">untimed</th><th class="num">last 24 h</th></tr></thead><tbody>'
    if (@($Cli.stats).Count -eq 0) {
        $html += '<tr><td colspan="8" class="empty">(none)</td></tr>'
    } else {
        foreach ($s in @($Cli.stats)) {
            $html += '<tr data-tool="' + (ConvertTo-OrchUsageHtmlText ([string]$s.tool)) + '"><td>' + (ConvertTo-OrchUsageHtmlText ([string]$s.tool)) +
                '</td><td class="num">' + [string]$s.count + '</td><td class="num">' + (ConvertTo-OrchUsageHtmlText ([string]$s.p50Text)) +
                '</td><td class="num">' + (ConvertTo-OrchUsageHtmlText ([string]$s.p95Text)) + '</td><td class="num">' + (ConvertTo-OrchUsageHtmlText ([string]$s.maxText)) +
                '</td><td class="num">' + (ConvertTo-OrchUsageHtmlText ([string]$s.totalText)) + '</td><td class="num">' + [string]$s.untimed +
                '</td><td class="num">' + [string]$s.last24 + '</td></tr>'
        }
    }
    $html += '</tbody></table></div>'
    if (-not [string]::IsNullOrWhiteSpace([string]$Cli.suggestionsNotice)) {
        $html += '<p class="note" id="cli-suggestion-note">' + (ConvertTo-OrchUsageHtmlText ([string]$Cli.suggestionsNotice)) + '</p>'
    }
    $html += '</section>'
    return $html
}

function Get-OrchUsageCliTextLines {
    param($Cli)
    $lines = @()
    $lines += 'slowest cli (24 h):'
    $shown = @($Cli.slowest24 | Select-Object -First 5)
    if ($shown.Count -eq 0) { $lines += '  (none)' }
    foreach ($c in $shown) {
        $extra = ''
        if ([bool]$c.running) { $extra += ' running' }
        if ([bool]$c.over) { $extra += ' over=' + ([double]$c.overRatio).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'x' }
        $lines += "  $($c.durationText) $($c.tool) $($c.source) $($c.command)$extra local=$($c.local)"
    }
    $lines += "over suggestion (24 h): $($Cli.over.count)"
    foreach ($c in @($Cli.over.worst)) {
        $lines += '  worst ' + ([double]$c.overRatio).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'x ' +
            $c.tool + ' ' + $c.command + ' (' + $c.durationText + ' / ' +
            (Format-OrchUsageDuration ([double]$c.suggestionSeconds * 1000.0)) + ' suggested)'
    }
    return @($lines)
}
