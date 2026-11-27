# OrchUsagePageChatOps.ps1 - the seven top-bar operational chips.
# Every value is escaped; unknown stays "unknown", never 0 or 100.
# Windows PowerShell 5.1 only.

function Format-OrchUsageChatOpsMoney {
    param($Value, [string] $Currency)
    if ($null -eq $Value) { return '' }
    $n = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$n)) { return '' }
    $text = '$' + $n.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
    if (-not [string]::IsNullOrWhiteSpace($Currency)) { $text += ' ' + $Currency }
    return $text
}

function Get-OrchUsageChatOpsMarkHtml {
    param([string] $Name, [string] $Label)
    $key = ([string]$Name).ToLowerInvariant()
    if ($key -in @('claude', 'deepseek', 'codex', 'qwen', 'ollama', 'antigravity')) { return (Get-OrchUsageProviderMark -Driver $key) }
    if ($key -in @('unity', 'blender')) {
        return '<span class="chat-ops-icon ico ico-' + $key + '" role="img" aria-label="' + (ConvertTo-OrchUsageChatText $Label) + '" title="' + (ConvertTo-OrchUsageChatText $Label) + '"></span>'
    }
    return '<span class="chat-agent-mark chat-agent-mark-neutral" aria-hidden="true"></span>'
}

function New-OrchUsageTopChipHtml {
    param([string] $Id, [string] $Label, [string] $Icon, [string] $Value, [string] $Title = '', [string] $QuotaLevel = '')
    $titleAttr = ''
    if (-not [string]::IsNullOrWhiteSpace($Title)) { $titleAttr = ' title="' + (ConvertTo-OrchUsageChatText $Title) + '"' }
    $weeklyAttr = ''
    if ($Id -like 'weekly-*') { $weeklyAttr = ' data-weekly="' + (ConvertTo-OrchUsageChatText $Id.Substring(7)) + '"' }
    $levelAttr = ''
    if (-not [string]::IsNullOrWhiteSpace($QuotaLevel)) { $levelAttr = ' data-quota-level="' + (ConvertTo-OrchUsageChatText $QuotaLevel) + '"' }
    return '<span class="top-chip" data-op="' + (ConvertTo-OrchUsageChatText $Id) + '"' + $weeklyAttr + $levelAttr + ' role="listitem">' +
        '<span class="top-chip-key">' + (Get-OrchUsageChatOpsMarkHtml $Icon $Label) +
        '<span class="top-chip-label">' + (ConvertTo-OrchUsageChatText $Label) + '</span></span>' +
        '<span class="top-chip-value"' + $titleAttr + '>' + (ConvertTo-OrchUsageChatText $Value) + '</span></span>'
}

function Get-OrchUsageTopChipsHtml {
    param($Ops)
    $html = '<div class="top-chips" id="orch-top-chips" role="list" aria-label="Operational status">'
    if ($null -eq $Ops) {
        $html += '<div class="nav-sys-wrap" id="nav-systems-wrap"><button type="button" class="nav-sys-btn" id="nav-systems-btn" aria-expanded="false" aria-haspopup="true"><span class="nav-sys-head"><span class="nav-sys-dot" id="nav-sys-dot" aria-hidden="true"></span><span>Systems</span><svg class="nav-chev" viewBox="0 0 16 16" width="12" height="12" aria-hidden="true"><path d="M4 6l4 4 4-4" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/></svg></span><span class="nav-sys-sub" id="nav-sys-sub">Unity unknown</span></button><div class="nav-sys-pop" id="nav-systems-pop" hidden>'
        foreach ($row in @(@('unity', 'Unity slot', 'unity'), @('unity-next', 'Unity next', 'unity'), @('blender', 'Blender', 'blender'), @('ollama', 'Ollama', 'ollama'))) {
            $html += New-OrchUsageTopChipHtml $row[0] $row[1] $row[2] 'unknown'
        }
        $html += '</div></div>'
        foreach ($row in @(
            @('balance', 'DeepSeek paid', 'deepseek'), @('weekly-codex', 'Codex weekly', 'codex'),
            @('weekly-claude', 'Claude weekly', 'claude'), @('antigravity', 'Antigravity', 'antigravity'))) {
            $html += New-OrchUsageTopChipHtml $row[0] $row[1] $row[2] 'unknown'
        }
        return $html + '</div>'
    }
    # 1. Systems dropdown popover (DOM-first for rail order compatibility; positioned after providers via CSS order)
    $unity = Get-OrchUsageChatValue $Ops 'unity' $null
    $holder = Get-OrchUsageChatValue $unity 'holder' $null
    $next = Get-OrchUsageChatValue $unity 'next' $null
    $slotText = 'free'
    if ($null -ne $holder) {
        $slotText = 'held by ' + [string](Get-OrchUsageChatValue $holder 'owner' '?')
        $kind = [string](Get-OrchUsageChatValue $holder 'kind' '')
        if ($kind) { $slotText += ' · ' + $kind }
    }
    $nextText = 'none'
    if ($null -ne $next) {
        $nextText = [string](Get-OrchUsageChatValue $next 'owner' '?')
        $nextKind = [string](Get-OrchUsageChatValue $next 'kind' '')
        if ($nextKind) { $nextText += ' · ' + $nextKind }
    }
    $blender = Get-OrchUsageChatValue $Ops 'blender' $null
    $count = Get-OrchUsageChatValue $blender 'count' 0
    $ollama = Get-OrchUsageChatValue $Ops 'ollama' $null
    $ollamaText = 'unknown'; $ollamaTitle = ''
    if ($null -ne $ollama) {
        $ollamaValue = [string](Get-OrchUsageChatValue $ollama 'value' 'unknown')
        if (-not [string]::IsNullOrWhiteSpace($ollamaValue)) { $ollamaText = $ollamaValue }
        if ([bool](Get-OrchUsageChatValue $ollama 'stale' $false)) { $ollamaText += ' · stale' }
        $ollamaTitle = [string](Get-OrchUsageChatValue $ollama 'title' '')
    }
    $sysSummary = ('Unity ' + ($slotText -replace '^held by\s+', '') + ' · Blender ' + [string]$count + ' running')
    $dotCls = if ($slotText -ne 'free') { 'nav-sys-dot busy' } else { 'nav-sys-dot' }
    $html += '<div class="nav-sys-wrap" id="nav-systems-wrap"><button type="button" class="nav-sys-btn" id="nav-systems-btn" aria-expanded="false" aria-haspopup="true"><span class="nav-sys-head"><span class="' + $dotCls + '" id="nav-sys-dot" aria-hidden="true"></span><span>Systems</span><svg class="nav-chev" viewBox="0 0 16 16" width="12" height="12" aria-hidden="true"><path d="M4 6l4 4 4-4" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/></svg></span><span class="nav-sys-sub" id="nav-sys-sub">' + (ConvertTo-OrchUsageChatText $sysSummary) + '</span></button><div class="nav-sys-pop" id="nav-systems-pop" hidden>'
    $html += New-OrchUsageTopChipHtml 'unity' 'Unity slot' 'unity' $slotText
    $html += New-OrchUsageTopChipHtml 'unity-next' 'Unity next' 'unity' $nextText
    $html += New-OrchUsageTopChipHtml 'blender' 'Blender' 'blender' ([string]$count + ' running (activity)')
    $html += New-OrchUsageTopChipHtml 'ollama' 'Ollama' 'ollama' $ollamaText $ollamaTitle
    $html += '</div></div>'
    # 2. DeepSeek topped-up/paid balance (Row 1 inline)
    $balance = Get-OrchUsageChatValue $Ops 'balance' $null
    $money = Format-OrchUsageChatOpsMoney (Get-OrchUsageChatValue $balance 'toppedUp' $null) ([string](Get-OrchUsageChatValue $balance 'currency' ''))
    $balanceText = $(if ($money) { $money } else { 'unknown' })
    if ([bool](Get-OrchUsageChatValue $balance 'stale' $false)) { $balanceText += ' · stale' }
    $html += New-OrchUsageTopChipHtml 'balance' 'DeepSeek paid' 'deepseek' $balanceText
    # 3. Codex & Claude weekly remaining (Row 1 inline)
    $weekly = Get-OrchUsageChatValue $Ops 'weekly' $null
    foreach ($provider in @('codex', 'claude')) {
        $w = Get-OrchUsageChatValue $weekly $provider $null
        $label = 'unknown'
        $qLevel = ''
        if ($null -ne $w -and [bool](Get-OrchUsageChatValue $w 'available' $false) -and $null -ne (Get-OrchUsageChatValue $w 'leftPercent' $null)) {
            $pct = [double](Get-OrchUsageChatValue $w 'leftPercent' 0)
            $label = $pct.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture) + '% left'
            if ([string](Get-OrchUsageChatValue $w 'freshness' '') -eq 'manual') { $label += ' (manual)' }
            elseif ([bool](Get-OrchUsageChatValue $w 'stale' $false)) { $label += ' (stale)' }
            if ($pct -lt 10.0) { $qLevel = 'crit' } elseif ($pct -lt 20.0) { $qLevel = 'warn' } else { $qLevel = 'ok' }
        }
        $title = $provider + ' weekly window · '
        if ($null -ne $w) {
            $title += 'source=' + [string](Get-OrchUsageChatValue $w 'source' 'unknown') +
                ' asOf=' + [string](Get-OrchUsageChatValue $w 'asOfUtc' 'unknown') +
                ' window=' + [string](Get-OrchUsageChatValue $w 'windowSlot' '')
        } else { $title += 'unknown' }
        $html += New-OrchUsageTopChipHtml ('weekly-' + $provider) ($provider.Substring(0,1).ToUpperInvariant() + $provider.Substring(1) + ' weekly') $provider $label $title $qLevel
    }
    # 4. Antigravity local usage & cache chip (Row 1 inline)
    $agy = Get-OrchUsageChatValue $Ops 'antigravity' $null
    $agyVal = [string](Get-OrchUsageChatValue $agy 'value' 'unknown')
    if ([string]::IsNullOrWhiteSpace($agyVal)) { $agyVal = 'unknown' }
    $agyTitle = [string](Get-OrchUsageChatValue $agy 'title' 'Antigravity local telemetry')
    $agyLevel = [string](Get-OrchUsageChatValue $agy 'quotaLevel' '')
    $html += New-OrchUsageTopChipHtml 'antigravity' 'Antigravity' 'antigravity' $agyVal $agyTitle $agyLevel
    return $html + '</div>'
}

# Older callers and tests still use the rail-card name; it now returns the top-bar chips.
function Get-OrchUsageChatOpsHtml {
    param($Ops, [bool] $ServerMode)
    return (Get-OrchUsageTopChipsHtml $Ops)
}
