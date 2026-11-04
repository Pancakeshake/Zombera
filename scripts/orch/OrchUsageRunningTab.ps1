# OrchUsageRunningTab.ps1 - the Running tab's server-rendered initial rows.
# Windows PowerShell 5.1 only. Only rows whose running flag is true are emitted.

function Get-OrchUsageRunningTab {
    param($Processes)
    $rows = @($Processes | Where-Object { [bool]$_.running })
    $html = '<div id="running-list" class="process-list">'
    if ($rows.Count -eq 0) {
        $html += '<div class="empty" id="running-empty">Nothing running</div>'
    } else {
        foreach ($p in $rows) {
            $primary = [string]$p.label
            if ([string]::IsNullOrWhiteSpace($primary)) { $primary = [string]$p.title }
            $icons = Get-OrchUsageIconSpans $p.icons
            $meta = ConvertTo-OrchUsageHtmlText ([string]$p.sub)
            $extra = @()
            if (-not [string]::IsNullOrWhiteSpace([string]$p.area)) { $extra += 'area ' + [string]$p.area }
            if (-not [string]::IsNullOrWhiteSpace([string]$p.lab)) { $extra += 'lab ' + [string]$p.lab }
            if ($null -ne $p.ownedGlobs) { $extra += [string][int]$p.ownedGlobs + ' globs' }
            if ($extra.Count -gt 0) { $meta += ' · ' + (ConvertTo-OrchUsageHtmlText ($extra -join ' · ')) }
            $note = ''
            if (-not [string]::IsNullOrWhiteSpace([string]$p.note)) {
                $note = '<div class="meta">' + (ConvertTo-OrchUsageHtmlText ([string]$p.note)) + '</div>'
            }
            $timer = '<span class="epoch">' + (Format-OrchUsageClock $p.elapsedSeconds) + '</span>'
            if ($null -ne $p.startEpochMs) {
                $timer = '<span class="epoch" data-start="' + (ConvertTo-OrchUsageHtmlText ([string]$p.startEpochMs)) + '">' +
                    (Format-OrchUsageClock $p.elapsedSeconds) + '</span>'
            }
            $mail = ''
            if (-not [string]::IsNullOrWhiteSpace([string]$p.mailAddress)) {
                $mail = '<span class="pill mail" title="' + [string][int]$p.mailUrgent + ' urgent">' + [string][int]$p.mailWaiting + ' waiting</span>'
            }
            $over = ''
            if ([bool]$p.over) {
                $cls = $(if ([bool]$p.overRed) { 'pill over red' } else { 'pill over amber' })
                $over = '<span class="' + $cls + '">Over ' +
                    ([double]$p.overRatio).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'x</span>'
            }
            $html += '<div class="prow running-row" data-kind="' + (ConvertTo-OrchUsageHtmlText ([string]$p.kind)) + '">'
            $html += '<div class="t"><div class="title">' + $icons + (ConvertTo-OrchUsageHtmlText $primary) + '</div>'
            $html += '<div class="meta">' + $meta + '</div>' + $note + '</div>'
            $html += $timer
            $html += '<div class="pills"><span class="status running"><span class="ico">&#9654;</span>Running</span>' + $mail + $over + '</div>'
            $html += '</div>'
        }
    }
    $html += '</div>'
    return [pscustomobject]@{ Count = $rows.Count; Html = $html }
}
