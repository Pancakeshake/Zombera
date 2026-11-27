# OrchUsagePageChatMedia.ps1 - server HTML for chat images and feed provenance.
# Static/file output stays honest: it never embeds /media URLs or base64.

function Get-OrchUsageChatMediaHtml {
    param($Media, [bool] $IsServer)
    $html = ''
    foreach ($m in @($Media)) {
        if ($null -eq $m) { continue }
        $id = [string](Get-OrchUsageChatValue $m 'id' '')
        $alt = [string](Get-OrchUsageChatValue $m 'alt' '')
        $caption = [string](Get-OrchUsageChatValue $m 'caption' '')
        if ([string]::IsNullOrWhiteSpace($caption)) { $caption = $alt }
        $placeholder = [bool](Get-OrchUsageChatValue $m 'placeholder' $false)
        $reason = [string](Get-OrchUsageChatValue $m 'reason' '')
        $bytes = [long](Get-OrchUsageChatValue $m 'bytes' 0)
        if ($placeholder -or [string]::IsNullOrWhiteSpace($id)) {
            $why = $(if ($reason) { $reason } else { 'unsupported' })
            $html += '<div class="chat-media-placeholder" data-media-placeholder="' + (ConvertTo-OrchUsageChatText $why) + '">image unavailable (' + (ConvertTo-OrchUsageChatText $why) + ')'
            if ($bytes -gt 0) { $html += ' · ' + [string]$bytes + ' bytes' }
            $html += '</div>'
            continue
        }
        if (-not ($id -match '^[a-f0-9]{64}$')) { continue }
        if (-not $IsServer) {
            $html += '<div class="chat-media-static" data-media-id="' + (ConvertTo-OrchUsageChatText $id) + '">image · ' +
                (ConvertTo-OrchUsageChatText $(if ($alt) { $alt } else { 'attachment' })) + ' (available when served)</div>'
            continue
        }
        $url = '/media/' + $id
        $label = $(if ($alt) { $alt } else { 'chat image' })
        $html += '<figure class="chat-media" data-media-id="' + $id + '">'
        $html += '<a href="' + $url + '" target="_blank" rel="noopener noreferrer">'
        $html += '<img src="' + $url + '" alt="' + (ConvertTo-OrchUsageChatText $label) + '" width="320" height="200" loading="lazy" decoding="async">'
        $html += '</a>'
        if (-not [string]::IsNullOrWhiteSpace($caption)) {
            $html += '<figcaption>' + (ConvertTo-OrchUsageChatText $caption) + '</figcaption>'
        }
        $html += '</figure>'
    }
    return $html
}

function Get-OrchUsageChatFeedMetaHtml {
    param($Message)
    $provider = ([string](Get-OrchUsageChatValue $Message 'provider' '')).ToLowerInvariant()
    if ($provider -notin @('codex', 'deepseek', 'claude')) { return '' }
    $source = [string](Get-OrchUsageChatValue $Message 'sourceChat' '')
    $sourceTitle = [string](Get-OrchUsageChatValue $Message 'sourceTitle' '')
    $text = ''
    if ($provider -eq 'codex') { $text += (Get-OrchUsageProviderMark 'codex') }
    $label = if ($provider -eq 'codex') { 'Codex' } else { $provider }
    $text += '<span class="chat-feed-provider ' + $provider + '">' + (ConvertTo-OrchUsageChatText $label)
    if (-not [string]::IsNullOrWhiteSpace($sourceTitle)) { $text += ' · ' + (ConvertTo-OrchUsageChatText $sourceTitle) }
    elseif (-not [string]::IsNullOrWhiteSpace($source)) { $text += ' · ' + (ConvertTo-OrchUsageChatText $source) }
    $text += '</span>'
    return $text
}
