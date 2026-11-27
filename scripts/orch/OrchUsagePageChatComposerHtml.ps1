# Compact composer markup, preserving the existing controls and action identifiers.
function Get-OrchUsageChatComposerHtml {
    param([string]$SelectedName, [string]$Title, [bool]$IsServer)
    $buttonLabel = if ($IsServer) { 'Send' } else { 'Copy command' }
    $note = if ($IsServer) { 'Enter sends · Shift+Enter adds a line' } else { 'Static page · Copy command copies the orch chat line' }
    $mode = if ($IsServer) { 'server' } else { 'static' }
    $target = ConvertTo-OrchUsageChatText $SelectedName
    $safeTitle = ConvertTo-OrchUsageChatText $Title
    $html = '<div class="chat-composer">'
    $html += '<div class="chat-composer-target sr-only" id="chat-composer-target" data-chat-target="' + $target + '">Message ' + $safeTitle + '</div>'
    $html += '<div class="chat-composer-toolbar"><div class="chat-composer-profiles"><label for="chat-profile">Model</label><select id="chat-profile" aria-label="Orchestrator model">'
    $html += '<option value="gpt62-astra-medium">GPT-6.2 Astra Medium</option><option value="deepseek-flash">DeepSeek Flash</option><option value="claude55-opus-high">Claude 5.5 Opus High</option><option value="gpt62-astra-high">GPT-6.2 Astra High</option><option value="antigravity-neon-xhigh">Antigravity Neon XHigh</option><option value="antigravity-hydrogen-high">Antigravity Hydrogen High</option><option value="antigravity-flash-medium">Antigravity Flash Medium</option></select>'
    $html += '<label class="chat-worker-auto"><input id="chat-worker-auto" type="checkbox" checked> Auto workers</label></div>'
    $html += '<fieldset class="chat-worker-pool"><legend>Workers</legend><label><input type="checkbox" name="chat-worker" value="local" checked> Local</label><label><input type="checkbox" name="chat-worker" value="luna" checked> Luna (Astra medium)</label><label><input type="checkbox" name="chat-worker" value="sol" checked> Sol (Astra high)</label><label><input type="checkbox" name="chat-worker" value="deepseek" checked> DeepSeek</label><label><input type="checkbox" name="chat-worker" value="antigravity" checked> Antigravity</label></fieldset>'
    $html += '<button type="button" class="chat-clean" id="chat-clean" aria-label="Preview a cleaned prompt">Clean prompt</button></div>'
    $html += '<div class="chat-composer-controls chat-composer-input"><button type="button" class="chat-attach" id="chat-attach" aria-label="Attach images">Attach images</button><input id="chat-file-input" type="file" accept="image/png,image/jpeg,image/webp,image/gif,.png,.jpg,.jpeg,.webp,.gif" multiple hidden><span id="chat-attachment-count" class="chat-attachment-count">0 / 4 images</span>'
    $html += '<textarea id="chat-input" rows="1" aria-label="Message" placeholder="Message ' + $safeTitle + '"></textarea><button type="button" class="btn chat-send" data-chat-mode="' + $mode + '" id="chat-send">' + (ConvertTo-OrchUsageChatText $buttonLabel) + '</button></div>'
    $html += '<div id="chat-composer-status" class="chat-composer-status" role="status" aria-live="polite"></div><div id="chat-attachments" class="chat-attachments" aria-label="Attached images"></div>'
    $html += '<div id="chat-routing-notice" class="chat-routing-notice" role="status" aria-live="polite" hidden></div>'
    $html += '<section id="chat-clean-preview" class="chat-clean-preview" aria-label="Cleaned prompt preview" hidden><div class="chat-clean-heading">Suggested prompt</div><pre id="chat-clean-draft"></pre><div class="chat-clean-actions"><button type="button" class="chat-clean-use" id="chat-clean-use">Use draft</button><button type="button" class="chat-clean-original" id="chat-clean-original">Send original</button><button type="button" class="chat-clean-cancel" id="chat-clean-cancel">Cancel preview</button></div></section>'
    $html += '<div class="chat-composer-footer"><div class="chat-clean-row"><span>Preview only · your original stays in the message box</span></div><span class="chat-send-note" id="chat-send-note" data-chat-mode="' + $mode + '">' + (ConvertTo-OrchUsageChatText $note) + '</span></div></div>'
    return $html
}
