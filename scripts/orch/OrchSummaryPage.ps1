# OrchSummaryPage.ps1 - render one record status badge, the grounded draft, or the raw facts.
# Windows PowerShell 5.1 only. Every value is escaped and every fact links its source.

function ConvertTo-OrchSummaryHtml {
    param($Value)
    if (Test-Path function:ConvertTo-OrchUsageChatText) { return (ConvertTo-OrchUsageChatText $Value) }
    return (([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;'))
}

function Get-OrchSummaryMapValue {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $Default }
    return $p.Value
}

function ConvertTo-OrchChatSummaryMap {
    param($Summaries)
    $map = @{}
    if ($null -eq $Summaries) { return $map }
    if ($Summaries -is [System.Collections.IDictionary]) {
        foreach ($key in @($Summaries.Keys)) { $map[[string]$key] = $Summaries[$key] }
    } else {
        foreach ($p in @($Summaries.PSObject.Properties)) { $map[[string]$p.Name] = $p.Value }
    }
    return $map
}

function Get-OrchUsageChatSummarySourceHtml {
    param($Sources, [int] $Max = 6)
    $html = ''
    $n = 0
    foreach ($s in @($Sources)) {
        $src = [string]$s
        if ([string]::IsNullOrWhiteSpace($src)) { continue }
        if ($n -ge $Max) { break }
        $html += '<a class="chat-source" href="#" data-source="' + (ConvertTo-OrchSummaryHtml $src) + '" title="' +
            (ConvertTo-OrchSummaryHtml $src) + '">' + (ConvertTo-OrchSummaryHtml $src) + '</a> '
        $n++
    }
    return $html
}

function Get-OrchUsageChatSummaryCardHtml {
    param([string] $Name, $Record)
    if ($null -eq $Record) { return '' }
    $status = [string](Get-OrchSummaryMapValue $Record 'status')
    $grounded = [bool](Get-OrchSummaryMapValue $Record 'grounded' $false)
    $summary = [string](Get-OrchSummaryMapValue $Record 'summary')
    $sources = @(Get-OrchSummaryMapValue $Record 'sources' @())
    $facts = @(Get-OrchSummaryMapValue $Record 'facts' @())
    $html = '<article class="chat-summary-card" data-chat-summary="' + (ConvertTo-OrchSummaryHtml $Name) + '">'
    $html += '<div class="chat-summary-head"><span class="chat-summary-name">' + (ConvertTo-OrchSummaryHtml $Name) + '</span>'
    if (-not [string]::IsNullOrWhiteSpace($status)) {
        $html += '<span class="chat-record-status status-' + (ConvertTo-OrchSummaryHtml $status) + '">' + (ConvertTo-OrchSummaryHtml $status) + '</span>'
    }
    $html += '</div>'
    if ($grounded -and -not [string]::IsNullOrWhiteSpace($summary)) {
        $html += '<div class="chat-summary-line"><span class="chat-summary-label">draft (local model)</span>'
        $html += '<span class="chat-summary-text">' + (ConvertTo-OrchSummaryHtml $summary) + '</span></div>'
    } else {
        $html += '<div class="chat-summary-label">raw facts</div><ul class="chat-facts">'
        if (@($facts).Count -eq 0) { $html += '<li class="chat-empty">(no facts stored)</li>' }
        foreach ($f in @($facts)) {
            $text = [string](Get-OrchSummaryMapValue $f 'text')
            $source = [string](Get-OrchSummaryMapValue $f 'source')
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            $html += '<li><a class="chat-fact" href="#" data-source="' + (ConvertTo-OrchSummaryHtml $source) + '" title="' +
                (ConvertTo-OrchSummaryHtml $source) + '">' + (ConvertTo-OrchSummaryHtml $text) + '</a></li>'
        }
        $html += '</ul>'
    }
    $sourceHtml = Get-OrchUsageChatSummarySourceHtml $sources
    if (-not [string]::IsNullOrWhiteSpace($sourceHtml)) {
        $html += '<div class="chat-summary-sources">sources: ' + $sourceHtml + '</div>'
    }
    $html += '</article>'
    return $html
}

function Get-OrchUsageChatSummaryHtml {
    param($Chat)
    $summaries = Get-OrchUsageChatValue $Chat 'summaries' $null
    $map = ConvertTo-OrchChatSummaryMap $summaries
    if ($map.Count -eq 0) { return '' }
    $names = @()
    $seen = @{}
    foreach ($b in @(Get-OrchUsageChatValue $Chat 'board' @())) {
        $n = [string](Get-OrchUsageChatValue $b 'name' '')
        if (-not [string]::IsNullOrWhiteSpace($n) -and -not $seen.ContainsKey($n)) { $seen[$n] = $true; $names += $n }
    }
    if ($names.Count -eq 0) { foreach ($k in @($map.Keys)) { $names += [string]$k } }
    $cards = ''
    foreach ($n in @($names)) {
        if (-not $map.ContainsKey($n)) { continue }
        $cards += Get-OrchUsageChatSummaryCardHtml $n $map[$n]
    }
    if ([string]::IsNullOrWhiteSpace($cards)) { return '' }
    return '<section class="chat-summaries" id="chat-summaries"><div class="card-head"><span>Record summaries</span><span>facts by code · words by the local model · checked</span></div>' + $cards + '</section>'
}

function Get-OrchUsageChatSummaryRowHtml {
    param($Summaries, [string] $Name)
    $map = ConvertTo-OrchChatSummaryMap $Summaries
    if (-not $map.ContainsKey($Name)) { return '' }
    $rec = $map[$Name]
    $status = [string](Get-OrchSummaryMapValue $rec 'status')
    $grounded = [bool](Get-OrchSummaryMapValue $rec 'grounded' $false)
    $summary = [string](Get-OrchSummaryMapValue $rec 'summary')
    $html = '<div class="chat-summary-row" data-chat-summary-row="' + (ConvertTo-OrchSummaryHtml $Name) + '">'
    if (-not [string]::IsNullOrWhiteSpace($status)) {
        $html += '<span class="chat-record-status status-' + (ConvertTo-OrchSummaryHtml $status) + '">' + (ConvertTo-OrchSummaryHtml $status) + '</span> '
    }
    if ($grounded -and -not [string]::IsNullOrWhiteSpace($summary)) {
        $html += '<span class="chat-summary-label">draft (local model)</span> <span class="chat-summary-text">' + (ConvertTo-OrchSummaryHtml $summary) + '</span>'
        $sourceHtml = Get-OrchUsageChatSummarySourceHtml @(Get-OrchSummaryMapValue $rec 'sources' @()) 3
        if (-not [string]::IsNullOrWhiteSpace($sourceHtml)) { $html += ' <span class="chat-summary-sources">' + $sourceHtml + '</span>' }
    } else {
        $html += '<span class="chat-summary-label">raw facts</span> <span class="chat-facts chat-facts-inline">'
        $n = 0
        foreach ($f in @(Get-OrchSummaryMapValue $rec 'facts' @())) {
            if ($n -ge 3) { break }
            $text = [string](Get-OrchSummaryMapValue $f 'text')
            $source = [string](Get-OrchSummaryMapValue $f 'source')
            if ([string]::IsNullOrWhiteSpace($text)) { continue }
            $html += '<a class="chat-fact" href="#" data-source="' + (ConvertTo-OrchSummaryHtml $source) + '" title="' +
                (ConvertTo-OrchSummaryHtml $source) + '">' + (ConvertTo-OrchSummaryHtml $text) + '</a> '
            $n++
        }
        $html += '</span>'
    }
    return ($html + '</div>')
}
