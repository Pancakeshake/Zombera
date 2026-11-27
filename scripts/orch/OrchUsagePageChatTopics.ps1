# OrchUsagePageChatTopics.ps1 - server-side topic grouping, the By topic / By parent switch,
# the older toggle and the shared sidebar row renderer. All data strings are escaped.
# Windows PowerShell 5.1 only.
$script:OrchUsageChatTopicScriptRoot = $PSScriptRoot

# Local fallbacks keep this file usable on its own (old fixture suites dot-source one file).
# When OrchUsagePageChatHtml.ps1 is loaded its identical functions replace these.
if (-not (Test-Path function:ConvertTo-OrchUsageChatText)) {
    function ConvertTo-OrchUsageChatText {
        param($Value)
        if ($null -eq $Value) { return '' }
        return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
    }
}
if (-not (Test-Path function:Get-OrchUsageChatValue)) {
    function Get-OrchUsageChatValue {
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
}
if (-not (Test-Path function:Format-OrchUsageChatAgo)) {
    function ConvertTo-OrchUsageChatTopicDate {
        param([string] $Stamp)
        if ([string]::IsNullOrWhiteSpace($Stamp)) { return [DateTime]::MinValue }
        try {
            return [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
        } catch { return [DateTime]::MinValue }
    }
    function Format-OrchUsageChatAgo {
        param([string] $Stamp)
        $d = ConvertTo-OrchUsageChatTopicDate $Stamp
        if ($d -eq [DateTime]::MinValue) { return '' }
        $s = ([DateTime]::UtcNow - $d.ToUniversalTime()).TotalSeconds
        if ($s -lt 0) { $s = 0 }
        if ($s -lt 60) { return 'just now' }
        if ($s -lt 3600) { return ([long][math]::Floor($s / 60.0)).ToString() + 'm' }
        if ($s -lt 86400) { return ([long][math]::Floor($s / 3600.0)).ToString() + 'h' }
        if ($s -lt 604800) { return ([long][math]::Floor($s / 86400.0)).ToString() + 'd' }
        return $d.ToLocalTime().ToString('MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    }
}

# These two modules have no dot-source back-references, so loading them here is cycle-safe.
# The action menu gets a local fallback only when ChatTree is not loaded (old fixture suites
# dot-source one file); the real ChatTree function wins whenever it is present.
if (-not (Test-Path function:Get-OrchUsageProviderMark)) {
    . (Join-Path $script:OrchUsageChatTopicScriptRoot 'OrchUsagePageChatMarks.ps1')
}
if (-not (Test-Path function:Get-OrchChatActionList)) {
    . (Join-Path $script:OrchUsageChatTopicScriptRoot 'OrchChatTree.ps1')
}
if (-not (Test-Path function:Get-OrchUsageChatActionMenuHtml)) {
    function Get-OrchUsageChatActionMenuHtml {
        param([string] $Name, [bool] $ServerMode, [string] $Driver = '')
        $actions = @()
        if (Test-Path function:Get-OrchChatActionsForDriver) { $actions = @(Get-OrchChatActionsForDriver $Driver) }
        elseif (Test-Path function:Get-OrchChatActionList) { $actions = @(Get-OrchChatActionList) }
        else {
            $actions = @(
                [ordered]@{ action = 'chat-send'; label = 'Send message' },
                [ordered]@{ action = 'chat-handoff'; label = 'Request handoff' },
                [ordered]@{ action = 'chat-pause'; label = 'Pause' },
                [ordered]@{ action = 'chat-resume'; label = 'Resume' }
            )
        }
        $html = '<div class="chat-action-wrap"><button type="button" class="chat-icon-btn chat-action-toggle" data-chat-menu="' +
            (ConvertTo-OrchUsageChatText $Name) + '" aria-label="Actions for ' + (ConvertTo-OrchUsageChatText $Name) +
            '" aria-expanded="false">&#8942;</button><div class="chat-action-menu" data-action-menu="' +
            (ConvertTo-OrchUsageChatText $Name) + '" hidden>'
        foreach ($a in $actions) {
            $disabled = $(if ($ServerMode) { '' } else { ' disabled' })
            $html += '<button type="button" class="chat-action" data-chat-action="' + (ConvertTo-OrchUsageChatText $a.action) +
                '" data-chat-action-name="' + (ConvertTo-OrchUsageChatText $Name) + '"' + $disabled + '>' +
                (ConvertTo-OrchUsageChatText $a.label) + '</button>'
        }
        if (-not $ServerMode) { $html += '<div class="chat-action-note">actions off</div>' }
        $html += '</div></div>'
        return $html
    }
}

function Get-OrchUsageChatTopicAssignRecord {
    param($Topics, [string] $Name)
    if ($null -eq $Topics -or [string]::IsNullOrWhiteSpace($Name)) { return $null }
    $assign = Get-OrchUsageChatValue $Topics 'assign' $null
    if ($null -eq $assign) { return $null }
    return (Get-OrchUsageChatValue $assign $Name $null)
}

function Get-OrchUsageChatTopicId {
    param($Topics, [string] $Label)
    foreach ($t in @(Get-OrchUsageChatValue $Topics 'topics' @())) {
        if ($null -eq $t) { continue }
        if ([string](Get-OrchUsageChatValue $t 'label' '') -ne $Label) { continue }
        $id = [string](Get-OrchUsageChatValue $t 'id' '')
        if (-not [string]::IsNullOrWhiteSpace($id)) { return $id }
    }
    $id = ([string]$Label).ToLowerInvariant()
    $id = [regex]::Replace($id, '[^a-z0-9]+', '-').Trim('-')
    if ($id.Length -gt 50) { $id = $id.Substring(0, 50).Trim('-') }
    if ([string]::IsNullOrWhiteSpace($id)) { $id = 'other' }
    return $id
}

# The synthetic fleet container is skipped; otherwise own assignment wins, then a real parent
# chat's assignment, then the deterministic keyword rules (a title-only local fallback when
# OrchChatTopics.ps1 is not loaded).
function Get-OrchUsageChatTopicLabel {
    param($Topics, $Node)
    if ($null -eq $Node) { return 'Other' }
    $name = [string](Get-OrchUsageChatValue $Node 'name' '')
    # The synthetic fleet container is never a topic row, even when the page map rules it.
    if ($name -eq 'deepseek-fleet') { return '' }
    $own = Get-OrchUsageChatTopicAssignRecord $Topics $name
    if ($null -ne $own) {
        $topic = [string](Get-OrchUsageChatValue $own 'topic' '')
        if (-not [string]::IsNullOrWhiteSpace($topic)) { return $topic }
    }
    $parent = [string](Get-OrchUsageChatValue $Node 'parent' '')
    if (-not [string]::IsNullOrWhiteSpace($parent) -and $parent -ne 'grandplan' -and $parent -ne 'deepseek-fleet') {
        $fromParent = Get-OrchUsageChatTopicAssignRecord $Topics $parent
        if ($null -ne $fromParent) {
            $topic = [string](Get-OrchUsageChatValue $fromParent 'topic' '')
            if (-not [string]::IsNullOrWhiteSpace($topic)) { return $topic }
        }
    }
    $title = [string](Get-OrchUsageChatValue $Node 'title' '')
    if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
    $label = ''
    if (Test-Path function:Get-OrchChatTopicRuleLabel) {
        try { $label = [string](Get-OrchChatTopicRuleLabel $title '') } catch { $label = '' }
    }
    if ($name -eq 'grandplan') { return 'Orchestration & tooling' }
    if ([string]::IsNullOrWhiteSpace($label)) { return 'Other' }
    return $label
}

function Get-OrchUsageChatTopicGroups {
    param($Tree, $Topics)
    if ($null -eq $Topics) { return @() }
    $topicEntries = @(Get-OrchUsageChatValue $Topics 'topics' @())
    $assign = Get-OrchUsageChatValue $Topics 'assign' $null
    $assignCount = 0
    if ($assign -is [System.Collections.IDictionary]) { $assignCount = $assign.Count }
    elseif ($null -ne $assign) { $assignCount = @($assign.PSObject.Properties).Count }
    if ($topicEntries.Count -eq 0 -and $assignCount -eq 0) { return @() }

    $order = @()
    foreach ($l in @(Get-OrchUsageChatValue $Topics 'labels' @())) {
        $label = [string]$l
        if (-not [string]::IsNullOrWhiteSpace($label) -and $order -notcontains $label) { $order += $label }
    }
    $byLabel = [ordered]@{}
    foreach ($node in @($Tree)) {
        if ($null -eq $node) { continue }
        $name = [string](Get-OrchUsageChatValue $node 'name' '')
        if ($name -eq 'deepseek-fleet' -or $name -eq 'grandplan') { continue }
        $label = [string](Get-OrchUsageChatTopicLabel $Topics $node)
        if ([string]::IsNullOrWhiteSpace($label)) { continue }
        $rows = @()
        if ($byLabel.Contains($label)) { $rows = @($byLabel[$label]) }
        $rows += ,$node
        $byLabel[$label] = $rows
    }
    if ($byLabel.Count -eq 0) { return @() }
    foreach ($label in @($byLabel.Keys)) {
        if ($order -notcontains $label) { $order += $label }
    }

    $groups = @()
    foreach ($label in $order) {
        if (-not $byLabel.Contains($label)) { continue }
        $rows = @($byLabel[$label])
        if ($rows.Count -eq 0) { continue }
        $running = 0
        foreach ($node in $rows) {
            $state = ([string](Get-OrchUsageChatValue $node 'state' '')).ToLowerInvariant()
            if ($state -eq 'running' -or $state -eq 'working') { $running++ }
        }
        $groups += ,([pscustomobject]@{
            Id = (Get-OrchUsageChatTopicId $Topics $label)
            Label = $label
            Rows = $rows
            Count = $rows.Count
            Running = $running
        })
    }
    return $groups
}

function Get-OrchUsageChatProviderBadge {
    param([string] $Driver)
    $d = ([string]$Driver).ToLowerInvariant()
    if ($d -notin @('claude', 'deepseek', 'qwen', 'codex')) { $d = 'claude' }
    $name = 'Claude'
    if ($d -eq 'deepseek') { $name = 'DeepSeek' }
    elseif ($d -eq 'qwen') { $name = 'Qwen' }
    elseif ($d -eq 'codex') { $name = 'Codex' }
    return '<span class="chat-provider ' + $d + '">' + (ConvertTo-OrchUsageChatText $name) + '</span>'
}

function Get-OrchUsageChatTopicSwitchHtml {
    return '<div class="chat-side-switch" id="chat-side-switch" role="group" aria-label="Chat grouping"><button type="button" class="chat-view-btn" data-chat-view="topic" aria-pressed="true">By topic</button><button type="button" class="chat-view-btn" data-chat-view="parent" aria-pressed="false">By parent</button></div>'
}

function Get-OrchUsageChatOlderToggleHtml {
    return '<label class="chat-older-toggle" title="DeepSeek work ended more than 24 h ago"><input type="checkbox" id="chat-older-toggle"> show older</label>'
}

# One sidebar row. This is the only row renderer: parent mode and topic mode share it, so the
# old data-chat-node / data-archived hooks survive unchanged; data-older is the new hook.
function Get-OrchUsageChatTreeRowHtml {
    param($Node, [string] $Selected, [bool] $ServerMode, [int] $Depth = -1, [switch] $ProviderText)
    $name = [string](Get-OrchUsageChatValue $Node 'name' '')
    $title = [string](Get-OrchUsageChatValue $Node 'title' '')
    if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
    $stateWord = [string](Get-OrchUsageChatValue $Node 'state' '')
    $parent = [string](Get-OrchUsageChatValue $Node 'parent' '')
    $row = Get-OrchUsageChatValue $Node 'row' $null
    $depth = $Depth
    if ($depth -lt 0) { $depth = [int](Get-OrchUsageChatValue $Node 'depth' 0) }
    if ($depth -lt 0) { $depth = 0 }
    $archived = [bool](Get-OrchUsageChatValue $Node 'isArchived' $false)
    $older = [bool](Get-OrchUsageChatValue $Node 'isOlder' $false)
    if (-not $older) { $older = [bool](Get-OrchUsageChatValue $row 'isOlder' $false) }
    $hidden = ''
    if ($archived -or $older) { $hidden = ' hidden' }
    $current = $(if ($name -eq $Selected) { 'true' } else { 'false' })
    $hasChildren = [bool](Get-OrchUsageChatValue $Node 'hasChildren' $false)
    $nameEscaped = ConvertTo-OrchUsageChatText $name
    $parentEscaped = ConvertTo-OrchUsageChatText $parent
    $stateEscaped = ConvertTo-OrchUsageChatText $stateWord
    $titleEscaped = ConvertTo-OrchUsageChatText $title

    $html = '<div class="chat-tree-node" data-chat-node="' + $nameEscaped +
        '" data-depth="' + [string]$depth + '" data-parent="' + $parentEscaped +
        '" data-archived="' + (([string]$archived).ToLowerInvariant()) +
        '" data-older="' + (([string]$older).ToLowerInvariant()) + '"' + $hidden + '>'
    $html += '<div class="chat-tree-row" style="padding-left:' + [string](4 + $depth * 14) + 'px">'
    if ($hasChildren) {
        $html += '<button type="button" class="chat-collapse" data-collapse="' + $nameEscaped +
            '" aria-label="Collapse ' + $titleEscaped + '" aria-expanded="true">▾</button>'
    } else {
        $html += '<span class="chat-collapse-spacer" aria-hidden="true"></span>'
    }
    $html += '<button type="button" class="chat-row state-' + $stateEscaped +
        '" data-chat-name="' + $nameEscaped + '" data-depth="' + [string]$depth +
        '" data-parent="' + $parentEscaped + '" data-state="' +
        $stateEscaped + '" aria-current="' + $current + '">'
    $html += (Get-OrchUsageProviderMark ([string](Get-OrchUsageChatValue $Node 'driver' '')) -Root:($name -eq 'grandplan'))
    if ($ProviderText) { $html += (Get-OrchUsageChatProviderBadge ([string](Get-OrchUsageChatValue $Node 'driver' ''))) }
    $html += '<span class="chat-dot ' + $stateEscaped + '" aria-hidden="true"></span>'
    $html += '<span class="chat-row-title">' + $titleEscaped + '</span>'
    $html += '<span class="chat-row-side"><span class="chat-state-word">' + $stateEscaped + '</span>'
    $age = Format-OrchUsageChatAgo ([string](Get-OrchUsageChatValue $row 'lastUtc' ''))
    if ($age) { $html += '<span class="chat-when">' + (ConvertTo-OrchUsageChatText $age) + '</span>' }
    $html += '</span></button>'
    if ($archived) { $html += '<span class="chat-archived-tag">archived</span>' }
    $html += (Get-OrchUsageChatActionMenuHtml $name $ServerMode ([string](Get-OrchUsageChatValue $Node 'driver' '')))
    $html += '</div>'
    if ($hasChildren) {
        $html += '<span class="chat-run-kids" data-run-kids="' + $nameEscaped + '" hidden></span>'
    }
    $html += '</div>'
    return $html
}

function Get-OrchUsageChatTopicGroupsHtml {
    param($Groups, [string] $Selected, [bool] $ServerMode)
    $html = ''
    foreach ($group in @($Groups)) {
        if ($null -eq $group) { continue }
        $id = [string](Get-OrchUsageChatValue $group 'Id' '')
        $label = [string](Get-OrchUsageChatValue $group 'Label' '')
        $rows = @(Get-OrchUsageChatValue $group 'Rows' @())
        $count = [int](Get-OrchUsageChatValue $group 'Count' $rows.Count)
        $running = [int](Get-OrchUsageChatValue $group 'Running' 0)
        $html += '<div class="chat-topic" data-chat-topic="' + (ConvertTo-OrchUsageChatText $id) + '">'
        $html += '<button type="button" class="chat-topic-head" data-topic-toggle="' + (ConvertTo-OrchUsageChatText $id) +
            '" aria-expanded="true"><span class="chat-topic-caret">▾</span><span class="chat-topic-label">' +
            (ConvertTo-OrchUsageChatText $label) + '</span><span class="chat-topic-count">' + [string]$count + '</span>'
        if ($running -gt 0) {
            $html += '<span class="chat-topic-running">● ' + [string]$running + ' running</span>'
        }
        $html += '</button><div class="chat-topic-rows">'
        foreach ($node in $rows) {
            if ($null -eq $node) { continue }
            $html += (Get-OrchUsageChatTreeRowHtml -Node $node -Selected $Selected -ServerMode $ServerMode -Depth 0 -ProviderText)
        }
        $html += '</div></div>'
    }
    return $html
}

function Get-OrchUsageChatTopicCapNote {
    param([int] $Omitted, [int] $Shown)
    if ($Omitted -le 0) { return '' }
    return '<div class="chat-cap-note" id="chat-cap-note">showing ' + [string]$Shown + ' DeepSeek rows; ' + [string]$Omitted + ' left out</div>'
}
