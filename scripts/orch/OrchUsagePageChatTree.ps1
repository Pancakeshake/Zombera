# OrchUsagePageChatTree.ps1 - render the one-root chat tree, provider marks and the fixed
# per-chat action menu. All data strings are escaped; no asset is downloaded.
# Windows PowerShell 5.1 only.
if (-not (Test-Path function:New-OrchChatTree)) { . (Join-Path $PSScriptRoot 'OrchChatTree.ps1') }
if (-not (Test-Path function:Get-OrchUsageProviderMark)) { . (Join-Path $PSScriptRoot 'OrchUsagePageChatMarks.ps1') }
# Topics is dot-sourced once, guarded; it never dot-sources this file, so there is no cycle.
if (-not (Test-Path function:Get-OrchUsageChatTopicLabel)) { . (Join-Path $PSScriptRoot 'OrchUsagePageChatTopics.ps1') }

function Get-OrchUsageChatTree {
    param($Groups)
    $infos = @()
    foreach ($g in @($Groups)) {
        if ($null -eq $g) { continue }
        $title = [string](Get-OrchUsageChatValue $g 'group' '')
        $seen = @()
        foreach ($r in @(Get-OrchUsageChatValue $g 'rows' @())) {
            if ($null -eq $r) { continue }
            $depth = 0
            $rawDepth = Get-OrchUsageChatValue $r 'depth' 0
            if (-not [int]::TryParse([string]$rawDepth, [ref]$depth) -or $depth -lt 0) { $depth = 0 }
            $parent = [string](Get-OrchUsageChatValue $r 'parent' '')
            if ([string]::IsNullOrWhiteSpace($parent) -and $depth -gt 0) {
                for ($i = $seen.Count - 1; $i -ge 0; $i--) {
                    if ([int]$seen[$i].depth -eq ($depth - 1)) { $parent = [string]$seen[$i].name; break }
                }
            }
            $item = [ordered]@{}
            if ($r -is [System.Collections.IDictionary]) {
                foreach ($k in @($r.Keys)) { $item[[string]$k] = $r[$k] }
            } else {
                foreach ($p in @($r.PSObject.Properties)) { $item[[string]$p.Name] = $p.Value }
            }
            $item['depth'] = $depth
            if (-not [string]::IsNullOrWhiteSpace($parent)) { $item['parent'] = $parent }
            $item['group'] = $title
            $infos += ,$item
            $seen += ,([pscustomobject]@{ name = [string]$item['name']; depth = $depth })
        }
    }
    return @(New-OrchChatTree -Infos $infos)
}

function Get-OrchUsageChatTreeSelected {
    param($Tree, [string] $Selected)
    foreach ($node in @($Tree)) { if ([string]$node.name -eq $Selected) { return $node } }
    return $null
}

# The action buttons depend only on server mode and driver, not on the chat name. Build once
# per page process and substitute the escaped name, which is what the 185-row sidebar paid for.
$script:OrchUsageChatActionMenuCache = @{}

function Get-OrchUsageChatActionMenuHtml {
    param([string] $Name, [bool] $ServerMode, [string] $Driver = '')
    $key = ([string]$Driver).ToLowerInvariant() + '|' + [string]$ServerMode
    $entry = $null
    if ($script:OrchUsageChatActionMenuCache.ContainsKey($key)) { $entry = $script:OrchUsageChatActionMenuCache[$key] }
    if ($null -eq $entry) {
        $actions = @()
        if (-not [string]::IsNullOrWhiteSpace($Driver) -and (Test-Path function:Get-OrchChatActionsForDriver)) {
            $actions = @(Get-OrchChatActionsForDriver $Driver)
        } else {
            $actions = @(Get-OrchChatActionList)
        }
        $buttons = ''
        foreach ($a in @($actions)) {
            $disabled = $(if ($ServerMode) { '' } else { ' disabled' })
            $buttons += '<button type="button" class="chat-action" data-chat-action="' + (ConvertTo-OrchUsageChatText $a.action) +
                '" data-chat-action-name="__CHAT_NAME__"' + $disabled + '>' +
                (ConvertTo-OrchUsageChatText $a.label) + '</button>'
        }
        $note = $(if ($ServerMode) { '' } else { '<div class="chat-action-note">actions off</div>' })
        $entry = [pscustomobject]@{ Buttons = $buttons; Note = $note }
        $script:OrchUsageChatActionMenuCache[$key] = $entry
    }
    $escaped = ConvertTo-OrchUsageChatText $Name
    return '<div class="chat-action-wrap"><button type="button" class="chat-icon-btn chat-action-toggle" data-chat-menu="' +
        $escaped + '" aria-label="Actions for ' + $escaped +
        '" aria-expanded="false">&#8942;</button><div class="chat-action-menu" data-action-menu="' +
        $escaped + '" hidden>' + $entry.Buttons.Replace('__CHAT_NAME__', $escaped) + $entry.Note + '</div></div>'
}

# Parent mode has always been one Grand Orchestrator group. The rows themselves are rendered
# by the shared row helper in OrchUsagePageChatTopics.ps1 so both modes stay in lock step.
function Get-OrchUsageChatParentTreeContent {
    param($Tree, [string] $Selected, [bool] $ServerMode)
    $html = '<div class="chat-group" data-chat-group="Grand Orchestrator"><div class="chat-group-title">Grand Orchestrator</div>'
    if (@($Tree).Count -eq 0) {
        $html += '<div class="chat-empty">No chats in this state root.</div>'
    } else {
        foreach ($node in @($Tree)) {
            if ($null -eq $node) { continue }
            if ([string](Get-OrchUsageChatValue $node 'name' '') -eq 'grandplan') { continue }
            $html += (Get-OrchUsageChatTreeRowHtml -Node $node -Selected $Selected -ServerMode $ServerMode -ProviderText)
        }
    }
    $html += '</div>'
    return $html
}

# The server-rendered sidebar. data-* hooks are what the page script filters, collapses and
# switches. With topics the topic groups and the untouched parent tree are both emitted; the
# switch only appears when the real page supplied a topic map, so old fixture pages keep the
# exactly-one nav shape.
function Get-OrchUsageChatTreeHtml {
    param($Tree, [string] $Selected, [bool] $ServerMode, [string] $ChatsError = '', $Topics = $null, [int] $DeepSeekOmitted = 0, [string] $CodexError = '')
    $html = '<div class="chat-side-head"><span class="label">Chats</span>'
    $html += '<button type="button" class="chat-icon-btn" id="chat-sidebar-close" aria-label="Close chat list">×</button></div>'
    # The canonical root is a standalone pinned section: never inside the filter,
    # topic/parent lists, archive/older toggles or the scrolling groups.
    $rootNode = $null
    foreach ($node in @($Tree)) {
        if ($null -ne $node -and [string](Get-OrchUsageChatValue $node 'name' '') -eq 'grandplan') { $rootNode = $node; break }
    }
    $html += '<section class="chat-pinned" id="chat-pinned" aria-label="Grand Orchestrator">'
    $html += '<div class="chat-pinned-head">Grand Orchestrator</div><div class="chat-pinned-row" id="chat-pinned-row">'
    if ($null -ne $rootNode) {
        $html += (Get-OrchUsageChatTreeRowHtml -Node $rootNode -Selected $Selected -ServerMode $ServerMode -Depth 0 -ProviderText)
    } else {
        $html += '<div class="chat-empty">Grand Orchestrator is unavailable in this state root.</div>'
    }
    $html += '</div></section>'
    $html += '<input type="search" class="chat-filter" id="chat-filter" placeholder="Filter chats" aria-label="Filter chats">'
    $html += '<label class="chat-archived-toggle" title="Archived chats are hidden by default"><input type="checkbox" id="chat-archived-toggle"> show archived</label>'
    $groups = @()
    if ($null -ne $Topics -and (Test-Path function:Get-OrchUsageChatTopicGroups)) {
        $groups = @(Get-OrchUsageChatTopicGroups -Tree $Tree -Topics $Topics)
    }
    if ($groups.Count -gt 0) {
        $html += (Get-OrchUsageChatTopicSwitchHtml)
        $html += (Get-OrchUsageChatOlderToggleHtml)
        $shown = 0
        foreach ($node in @($Tree)) {
            if ($null -eq $node) { continue }
            $nodeName = [string](Get-OrchUsageChatValue $node 'name' '')
            if ($nodeName -eq 'deepseek-fleet') { continue }
            if (([string](Get-OrchUsageChatValue $node 'driver' '')).ToLowerInvariant() -eq 'deepseek') { $shown++ }
        }
        $html += (Get-OrchUsageChatTopicCapNote -Omitted $DeepSeekOmitted -Shown $shown)
        if (-not [string]::IsNullOrWhiteSpace($ChatsError)) {
            $html += '<div class="chat-error" id="chats-unavailable" role="alert">chats unavailable: ' +
                (ConvertTo-OrchUsageChatText $ChatsError) + '</div>'
        }
        if (-not [string]::IsNullOrWhiteSpace($CodexError)) {
            $html += '<div class="chat-error" id="codex-chats-unavailable" role="alert">codex chats unavailable: ' +
                (ConvertTo-OrchUsageChatText $CodexError) + '</div>'
        }
        $html += '<div class="chat-groups" id="chat-groups" data-mode="topic">'
        $html += '<div class="chat-topic-groups" id="chat-topic-groups">'
        $html += (Get-OrchUsageChatTopicGroupsHtml -Groups $groups -Selected $Selected -ServerMode $ServerMode)
        $html += '</div></div>'
    } else {
        if (-not [string]::IsNullOrWhiteSpace($ChatsError)) {
            $html += '<div class="chat-error" id="chats-unavailable" role="alert">chats unavailable: ' +
                (ConvertTo-OrchUsageChatText $ChatsError) + '</div>'
        }
        if (-not [string]::IsNullOrWhiteSpace($CodexError)) {
            $html += '<div class="chat-error" id="codex-chats-unavailable" role="alert">codex chats unavailable: ' +
                (ConvertTo-OrchUsageChatText $CodexError) + '</div>'
        }
        $html += '<nav class="chat-groups" id="chat-groups" aria-label="Chat themes">'
        $html += (Get-OrchUsageChatParentTreeContent -Tree $Tree -Selected $Selected -ServerMode $ServerMode)
        $html += '</nav>'
    }
    $html += '<p class="chat-side-note" id="chat-side-note">Grand Orchestrator is the one root · every chat nests under the chat that started it</p>'
    return $html
}
