# OrchUsagePageChatOps.ps1 - compact operational cards at the top of the Info rail.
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
    if ($key -in @('claude', 'deepseek', 'codex', 'qwen', 'ollama')) { return (Get-OrchUsageProviderMark -Driver $key) }
    if ($key -in @('unity', 'blender')) {
        return '<span class="chat-ops-icon ico ico-' + $key + '" role="img" aria-label="' + (ConvertTo-OrchUsageChatText $Label) + '" title="' + (ConvertTo-OrchUsageChatText $Label) + '"></span>'
    }
    return '<span class="chat-agent-mark chat-agent-mark-neutral" aria-hidden="true"></span>'
}

function New-OrchUsageChatOpsRowHtml {
    param([string] $Id, [string] $Label, [string] $Icon, [string] $Value, [string] $Title = '')
    $titleAttr = ''
    if (-not [string]::IsNullOrWhiteSpace($Title)) { $titleAttr = ' title="' + (ConvertTo-OrchUsageChatText $Title) + '"' }
    return '<div class="chat-rail-row" data-op="' + (ConvertTo-OrchUsageChatText $Id) + '"><span class="k chat-ops-key">' +
        (Get-OrchUsageChatOpsMarkHtml $Icon $Label) + '<span>' + (ConvertTo-OrchUsageChatText $Label) + '</span></span><span class="v"' + $titleAttr + '>' +
        (ConvertTo-OrchUsageChatText $Value) + '</span></div>'
}

function Get-OrchUsageChatOpsHtml {
    param($Ops, [bool] $ServerMode)
    if ($null -eq $Ops) { return '<section class="chat-rail-card" data-rail="ops"><h3>Now</h3><div class="chat-rail-note">operational summary unavailable</div></section>' }
    $html = '<section class="chat-rail-card chat-ops" data-rail="ops"><h3>Now</h3>'
    # 1. Unity slot: queue order only; no reset/start time is invented.
    $unity = Get-OrchUsageChatValue $Ops 'unity' $null
    $holder = Get-OrchUsageChatValue $unity 'holder' $null
    $next = Get-OrchUsageChatValue $unity 'next' $null
    $slotText = 'free'
    if ($null -ne $holder) {
        $slotText = 'held by ' + [string](Get-OrchUsageChatValue $holder 'owner' '?')
        $kind = [string](Get-OrchUsageChatValue $holder 'kind' '')
        if ($kind) { $slotText += ' · ' + $kind }
    }
    $html += New-OrchUsageChatOpsRowHtml 'unity' 'Unity slot' 'unity' $slotText
    if ($null -ne $next) {
        $nextText = 'next ' + [string](Get-OrchUsageChatValue $next 'owner' '?')
        $nextKind = [string](Get-OrchUsageChatValue $next 'kind' '')
        if ($nextKind) { $nextText += ' · ' + $nextKind }
        $html += New-OrchUsageChatOpsRowHtml 'unity-next' 'Unity next' 'unity' $nextText
    }
    # 2. Blender count is desktop process activity, not a verified bridge identity.
    $blender = Get-OrchUsageChatValue $Ops 'blender' $null
    $count = Get-OrchUsageChatValue $blender 'count' 0
    $html += New-OrchUsageChatOpsRowHtml 'blender' 'Blender' 'blender' ([string]$count + ' running (activity)')
    # 3. Local Ollama: cached status plus the autostart record; never probed here.
    $ollama = Get-OrchUsageChatValue $Ops 'ollama' $null
    $ollamaText = 'unknown'
    $ollamaTitle = ''
    if ($null -ne $ollama) {
        $ollamaValue = [string](Get-OrchUsageChatValue $ollama 'value' 'unknown')
        if (-not [string]::IsNullOrWhiteSpace($ollamaValue)) { $ollamaText = $ollamaValue }
        if ([bool](Get-OrchUsageChatValue $ollama 'stale' $false)) { $ollamaText += ' · stale' }
        $ollamaTitle = [string](Get-OrchUsageChatValue $ollama 'title' '')
    }
    $html += New-OrchUsageChatOpsRowHtml 'ollama' 'Ollama' 'ollama' $ollamaText $ollamaTitle
    # 4. DeepSeek topped-up/paid balance, read from existing local data only.
    $balance = Get-OrchUsageChatValue $Ops 'balance' $null
    $money = Format-OrchUsageChatOpsMoney (Get-OrchUsageChatValue $balance 'toppedUp' $null) ([string](Get-OrchUsageChatValue $balance 'currency' ''))
    $balanceText = $(if ($money) { $money } else { 'unknown' })
    if ([bool](Get-OrchUsageChatValue $balance 'stale' $false)) { $balanceText += ' · stale' }
    $html += New-OrchUsageChatOpsRowHtml 'balance' 'DeepSeek paid' 'deepseek' $balanceText
    # 5. Weekly remaining only, one row per provider.
    $weekly = Get-OrchUsageChatValue $Ops 'weekly' $null
    foreach ($provider in @('codex', 'claude')) {
        $w = Get-OrchUsageChatValue $weekly $provider $null
        $label = 'unknown'
        if ($null -ne $w -and [bool](Get-OrchUsageChatValue $w 'available' $false) -and $null -ne (Get-OrchUsageChatValue $w 'leftPercent' $null)) {
            $pct = [double](Get-OrchUsageChatValue $w 'leftPercent' 0)
            $label = $pct.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture) + '% left'
            if ([string](Get-OrchUsageChatValue $w 'freshness' '') -eq 'manual') { $label += ' (manual)' }
            elseif ([bool](Get-OrchUsageChatValue $w 'stale' $false)) { $label += ' (stale)' }
        }
        $title = $provider + ' weekly window · '
        if ($null -ne $w) {
            $title += 'source=' + [string](Get-OrchUsageChatValue $w 'source' 'unknown') +
                ' asOf=' + [string](Get-OrchUsageChatValue $w 'asOfUtc' 'unknown') +
                ' window=' + [string](Get-OrchUsageChatValue $w 'windowSlot' '')
        } else { $title += 'unknown' }
        $weeklyRow = New-OrchUsageChatOpsRowHtml ('weekly-' + $provider) ($provider.Substring(0,1).ToUpperInvariant() + $provider.Substring(1) + ' weekly') $provider $label $title
        $html += $weeklyRow.Replace('data-op="weekly-' + $provider + '"', 'data-op="weekly-' + $provider + '" data-weekly="' + $provider + '"')
    }
    $html += '</section>'
    # 6. Running agents: verified bridge identities first; desktop work is labelled activity.
    $agents = @(Get-OrchUsageChatValue $Ops 'agents' @())
    $agentsHtml = ''
    foreach ($a in $agents) {
        if ($null -eq $a) { continue }
        $provider = ([string](Get-OrchUsageChatValue $a 'provider' '')).ToLowerInvariant()
        $name = [string](Get-OrchUsageChatValue $a 'name' '')
        $task = [string](Get-OrchUsageChatValue $a 'task' '')
        $status = [string](Get-OrchUsageChatValue $a 'status' '')
        $kind = [string](Get-OrchUsageChatValue $a 'kind' '')
        $verified = [bool](Get-OrchUsageChatValue $a 'verified' $false)
        $providerLabel = $provider
        switch ($provider) { 'codex' { $providerLabel = 'Codex' } 'deepseek' { $providerLabel = 'DeepSeek' } 'claude' { $providerLabel = 'Claude' } 'qwen' { $providerLabel = 'Qwen (local)' } 'local' { $providerLabel = 'Local' } 'ollama' { $providerLabel = 'Local' } }
        if ([string]::IsNullOrWhiteSpace($providerLabel)) { $providerLabel = 'Agent' }
        $agentLabel = $providerLabel + ' · ' + $name
        if ($kind -eq 'activity' -or -not $verified) { $statusText = 'Activity · unverified' }
        elseif ($status -eq 'running') { $statusText = 'Running · verified' }
        elseif ($status) { $statusText = $status + ' · verified' }
        else { $statusText = 'Status unavailable · verified' }
        $agentsHtml += '<div class="chat-rail-agent" data-agent="' + (ConvertTo-OrchUsageChatText $name) + '" data-provider="' + (ConvertTo-OrchUsageChatText $provider) + '">'
        $agentsHtml += '<button type="button" class="chat-agent-ref" data-chat-ref="' + (ConvertTo-OrchUsageChatText $name) + '" aria-label="Open ' + (ConvertTo-OrchUsageChatText $agentLabel) + ' chat" title="' + (ConvertTo-OrchUsageChatText $agentLabel) + '">'
        $agentsHtml += (Get-OrchUsageChatOpsMarkHtml $provider $providerLabel) + '<span class="chat-agent-title">' + (ConvertTo-OrchUsageChatText $agentLabel) + '</span></button>'
        $agentsHtml += '<div class="sub">' + (ConvertTo-OrchUsageChatText $statusText) + '</div><div class="chat-agent-task" title="' + (ConvertTo-OrchUsageChatText $task) + '">' + (ConvertTo-OrchUsageChatText $task) + '</div></div>'
    }
    if ([string]::IsNullOrWhiteSpace($agentsHtml)) { $agentsHtml = '<div class="chat-empty">(none verified)</div>' }
    $html += '<section class="chat-rail-card chat-agents" data-rail="agents"><h3>Running agents</h3>' + $agentsHtml + '</section>'
    return $html
}
