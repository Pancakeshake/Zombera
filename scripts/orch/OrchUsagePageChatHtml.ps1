# OrchUsagePageChatHtml.ps1 - server-rendered Chat view: sidebar, messages, board, composer.
# Every value that comes from orch-chat-data goes through ConvertTo-OrchUsageChatText.
. (Join-Path $PSScriptRoot 'OrchUsagePageChatMarks.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatTree.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatMedia.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatDate.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageChatComposerHtml.ps1')
if (-not (Test-Path function:Get-OrchUsageChatSummaryHtml)) { . (Join-Path $PSScriptRoot 'OrchSummaryPage.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundHtml)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundHtml.ps1') }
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

function ConvertTo-OrchUsageChatText {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function ConvertTo-OrchUsageChatJson {
    param($Value)
    $json = ConvertTo-Json -InputObject $Value -Depth 24 -Compress
    $json = $json.Replace('&', '\u0026').Replace('<', '\u003c').Replace('>', '\u003e')
    $json = $json.Replace(([string][char]0x2028), '\u2028').Replace(([string][char]0x2029), '\u2029')
    return $json
}

# Topics arrive as dictionaries or PSObjects; read one chat's related names without assuming a shape.
function Get-OrchUsageChatRelatedNames {
    param($Topics, [string] $Chat)
    $related = $null
    if ($null -ne $Topics) {
        if ($Topics -is [System.Collections.IDictionary]) {
            if ($Topics.Contains('related')) { $related = $Topics['related'] }
        } else {
            $p = $Topics.PSObject.Properties['related']
            if ($null -ne $p) { $related = $p.Value }
        }
    }
    if ($null -eq $related) { return @() }
    $names = $null
    if ($related -is [System.Collections.IDictionary]) {
        if ($related.Contains($Chat)) { $names = $related[$Chat] }
    } else {
        $p = $related.PSObject.Properties[$Chat]
        if ($null -ne $p) { $names = $p.Value }
    }
    $out = @()
    foreach ($name in @($names)) {
        if ($null -eq $name) { continue }
        $text = [string]$name
        if (-not [string]::IsNullOrWhiteSpace($text)) { $out += $text }
    }
    return $out
}

function ConvertTo-OrchUsageChatDate {
    param([string] $Stamp)
    if ([string]::IsNullOrWhiteSpace($Stamp)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)
    } catch { return [DateTime]::MinValue }
}

function Format-OrchUsageChatAgo {
    param([string] $Stamp)
    $d = ConvertTo-OrchUsageChatDate $Stamp
    if ($d -eq [DateTime]::MinValue) { return '' }
    $s = ([DateTime]::UtcNow - $d.ToUniversalTime()).TotalSeconds
    if ($s -lt 0) { $s = 0 }
    if ($s -lt 60) { return 'just now' }
    if ($s -lt 3600) { return ([long][math]::Floor($s / 60.0)).ToString() + 'm' }
    if ($s -lt 86400) { return ([long][math]::Floor($s / 3600.0)).ToString() + 'h' }
    if ($s -lt 604800) { return ([long][math]::Floor($s / 86400.0)).ToString() + 'd' }
    return $d.ToLocalTime().ToString('MM-dd', [Globalization.CultureInfo]::InvariantCulture)
}

function Format-OrchUsageChatWhen {
    param([string] $Stamp)
    $d = ConvertTo-OrchUsageChatDate $Stamp
    if ($d -eq [DateTime]::MinValue) { return [string]$Stamp }
    $local = $d.ToLocalTime()
    if ($local.Date -eq (Get-Date).Date) {
        return $local.ToString('HH:mm', [Globalization.CultureInfo]::InvariantCulture)
    }
    return $local.ToString('MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchUsageChatStateName {
    param([string] $State)
    $s = ([string]$State).ToLowerInvariant()
    if ($s -eq 'working') { return 'running' }
    if ($s -in @('running', 'waiting', 'idle', 'activity')) { return $s }
    return 'idle'
}

function Get-OrchUsageChatData {
    param($Data)
    if ($null -eq $Data) { return [ordered]@{} }
    if ($Data -is [string]) {
        try { $Data = ConvertFrom-Json -InputObject $Data -ErrorAction Stop } catch { return [ordered]@{} }
    }
    $inner = Get-OrchUsageChatValue $Data 'chat' $null
    if ($null -ne $inner) { return $inner }
    return $Data
}

# Sidebar groups with grandplan pinned first. Input order is kept for every other row.
function Get-OrchUsageChatGroups {
    param($Chat)
    $groups = @()
    foreach ($g in @(Get-OrchUsageChatValue $Chat 'sidebar' @())) {
        if ($null -eq $g) { continue }
        $rows = @()
        foreach ($r in @(Get-OrchUsageChatValue $g 'rows' @())) {
            if ($null -ne $r) { $rows += ,$r }
        }
        $groups += ,([pscustomobject]@{ Title = [string](Get-OrchUsageChatValue $g 'group' ''); Rows = $rows })
    }
    $gp = $null
    for ($i = 0; $i -lt $groups.Count; $i++) {
        $keep = @()
        foreach ($r in @($groups[$i].Rows)) {
            if ($null -eq $gp -and [string](Get-OrchUsageChatValue $r 'name' '') -eq 'grandplan') { $gp = $r }
            else { $keep += ,$r }
        }
        $groups[$i].Rows = $keep
    }
    if ($null -ne $gp) {
        if ($groups.Count -eq 0) {
            $groups += ,([pscustomobject]@{ Title = 'Grand Orchestrator'; Rows = @($gp) })
        } elseif ($groups[0].Title -eq 'Grand Orchestrator') {
            $groups[0].Rows = @($gp) + @($groups[0].Rows)
        } else {
            $groups = @([pscustomobject]@{ Title = 'Grand Orchestrator'; Rows = @($gp) }) + $groups
        }
    }
    $out = @()
    foreach ($g in @($groups)) {
        if (@($g.Rows).Count -gt 0) { $out += ,$g }
    }
    return $out
}

function Get-OrchUsageChatRowMeta {
    param($Groups)
    $out = @()
    foreach ($g in @($Groups)) {
        $seen = @()
        foreach ($r in @($g.Rows)) {
            $depth = 0
            $rawDepth = Get-OrchUsageChatValue $r 'depth' 0
            if ([int]::TryParse([string]$rawDepth, [ref]$depth) -eq $false -or $depth -lt 0) { $depth = 0 }
            $parent = ''
            if ($depth -gt 0) {
                for ($i = $seen.Count - 1; $i -ge 0; $i--) {
                    if ($seen[$i].Depth -eq ($depth - 1)) { $parent = [string]$seen[$i].Name; break }
                }
            }
            $meta = [pscustomobject]@{
                Row = $r; Depth = $depth; Parent = $parent; Group = $g.Title
                Name = [string](Get-OrchUsageChatValue $r 'name' '')
            }
            $seen += $meta
            $out += $meta
        }
    }
    return $out
}

function Get-OrchUsageChatRunName {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    $name = [IO.Path]::GetFileName($Path.TrimEnd('\', '/'))
    return $name
}

function Get-OrchUsageChatStatePill {
    param([string] $State)
    $s = Get-OrchUsageChatStateName $State
    return '<span class="chat-state-pill ' + $s + '"><span class="chat-dot ' + $s + '"></span>' + (ConvertTo-OrchUsageChatText $s) + '</span>'
}

function Get-OrchUsageChatSidebarHtml {
    param($Groups, $Rows, [string] $Selected)
    $meta = @{}
    foreach ($m in @($Rows)) { if (-not $meta.ContainsKey($m.Name)) { $meta[$m.Name] = $m } }
    $html = ''
    foreach ($g in @($Groups)) {
        $html += '<div class="chat-group" data-chat-group="' + (ConvertTo-OrchUsageChatText $g.Title) + '">'
        $html += '<div class="chat-group-title">' + (ConvertTo-OrchUsageChatText $g.Title) + '</div>'
        foreach ($r in @($g.Rows)) {
            $name = [string](Get-OrchUsageChatValue $r 'name' '')
            $title = [string](Get-OrchUsageChatValue $r 'title' $name)
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            $state = Get-OrchUsageChatStateName ([string](Get-OrchUsageChatValue $r 'state' 'idle'))
            $carrier = ([string](Get-OrchUsageChatValue $r 'carrier' '')).ToLowerInvariant()
            if ($carrier -notin @('claude', 'deepseek', 'qwen', 'codex')) { $carrier = '' }
            $depth = 0; $parent = ''
            if ($meta.ContainsKey($name)) { $depth = [int]$meta[$name].Depth; $parent = [string]$meta[$name].Parent }
            $lastUtc = [string](Get-OrchUsageChatValue $r 'lastUtc' '')
            $ago = Format-OrchUsageChatAgo $lastUtc
            $current = $(if ($name -eq $Selected) { 'true' } else { 'false' })
            $html += '<button type="button" class="chat-row depth-' + [string]$depth + '" data-chat-name="' +
                (ConvertTo-OrchUsageChatText $name) + '" data-depth="' + [string]$depth + '" data-parent="' +
                (ConvertTo-OrchUsageChatText $parent) + '" aria-current="' + $current +
                '" style="padding-left:' + [string](6 + $depth * 13) + 'px">'
            $html += '<span class="chat-dot ' + $state + '" aria-hidden="true"></span>'
            $html += '<span class="chat-row-title">' + (ConvertTo-OrchUsageChatText $title) + '</span>'
            $html += '<span class="chat-row-side">'
            if ($carrier) {
                $carrierText = $(if ($carrier -eq 'codex') { 'Codex' } else { $carrier })
                $html += '<span class="chat-carrier ' + $carrier + '">' + (ConvertTo-OrchUsageChatText $carrierText) + '</span>'
            }
            if ($ago) { $html += '<span class="chat-when" title="' + (ConvertTo-OrchUsageChatText $lastUtc) + '">' + (ConvertTo-OrchUsageChatText $ago) + '</span>' }
            $html += '<span class="chat-unread" data-unread hidden></span>'
            $html += '</span></button>'
        }
        $html += '</div>'
    }
    if ([string]::IsNullOrWhiteSpace($html)) { $html = '<div class="chat-empty">No chats in this state root.</div>' }
    return $html
}

function Get-OrchUsageChatMessagesHtml {
    param($Messages, [string] $Driver = 'claude', [bool] $IsServer = $false)
    $html = ''
    $lastDay = ''
    foreach ($m in @($Messages)) {
        if ($null -eq $m) { continue }
        $from = ([string](Get-OrchUsageChatValue $m 'from' 'system')).ToLowerInvariant()
        if ($from -notin @('user', 'deepseek', 'claude', 'qwen', 'codex', 'system', 'grandplan')) { $from = 'system' }
        $route = ([string](Get-OrchUsageChatValue $m 'route' '')).ToLowerInvariant()
        $text = [string](Get-OrchUsageChatValue $m 'text' '')
        $utc = [string](Get-OrchUsageChatValue $m 'utc' '')
        $sourceUtc = [string](Get-OrchUsageChatValue $m 'sourceUtc' '')
        if (-not [string]::IsNullOrWhiteSpace($sourceUtc)) { $utc = $sourceUtc }
        $dateInfo = Get-OrchUsageChatDateInfo $utc
        if ($null -ne $dateInfo -and $dateInfo.key -ne $lastDay) {
            $html += Get-OrchUsageChatDateDividerHtml $dateInfo
            $lastDay = $dateInfo.key
        }
        $status = ([string](Get-OrchUsageChatValue $m 'status' '')).ToLowerInvariant()
        $mailId = [string](Get-OrchUsageChatValue $m 'mailId' '')
        if (-not [string]::IsNullOrWhiteSpace($mailId) -and -not [string]::IsNullOrWhiteSpace($script:OrchUsageChatMailRoot) -and (Test-Path function:Get-OrchChatMailDelivery)) {
            $delivery = Get-OrchChatMailDelivery -Root $script:OrchUsageChatMailRoot -Id $mailId
            if ($null -ne $delivery -and -not [string]::IsNullOrWhiteSpace([string]$delivery.status)) { $status = [string]$delivery.status }
        }
        $id = [string](Get-OrchUsageChatValue $m 'id' '')
        $runDir = [string](Get-OrchUsageChatValue $m 'runDir' '')
        $ref = [string](Get-OrchUsageChatValue $m 'ref' '')
        $msgDriver = $Driver
        if ($from -in @('claude', 'deepseek', 'qwen', 'codex')) { $msgDriver = $from }
        $dateAttribute = $(if ($null -ne $dateInfo) { ' data-message-utc="' + (ConvertTo-OrchUsageChatText $utc) + '"' } else { '' })
        $html += '<div class="chat-msg from-' + $from + '" data-message-id="' + (ConvertTo-OrchUsageChatText $id) + '" data-driver="' + (ConvertTo-OrchUsageChatText $msgDriver) + '"' + $dateAttribute + '>'
        $html += '<div class="chat-msg-head">'
        if ($from -ne 'user') { $html += (Get-OrchUsageProviderMark $msgDriver -Root:($from -eq 'system' -or $from -eq 'grandplan')) }
        $html += '<span class="chat-from">' + (ConvertTo-OrchUsageChatText $from) + '</span>'
        $html += (Get-OrchUsageChatFeedMetaHtml $m)
        if ($route -and $route -ne 'none') { $html += '<span class="chat-route-tag">' + (ConvertTo-OrchUsageChatText $route) + '</span>' }
        if ($utc) { $html += '<span class="chat-time" title="' + (ConvertTo-OrchUsageChatText $utc) + '">' + (ConvertTo-OrchUsageChatText (Format-OrchUsageChatWhen $utc)) + '</span>' }
        if ($status -and $status -ne 'done') { $html += '<span class="chat-status chat-delivery">' + (ConvertTo-OrchUsageChatText $status) + '</span>' }
        $html += '</div><div class="chat-text">' + (ConvertTo-OrchUsageChatText $text) + '</div>'
        $html += (Get-OrchUsageChatMediaHtml (Get-OrchUsageChatValue $m 'media' @()) $IsServer)
        if ($runDir) {
            $html += '<button type="button" class="chat-rundir" data-run-dir="' + (ConvertTo-OrchUsageChatText $runDir) +
                '" title="' + (ConvertTo-OrchUsageChatText $runDir) + '">run: ' + (ConvertTo-OrchUsageChatText (Get-OrchUsageChatRunName $runDir)) + '</button>'
        }
        if ($ref) {
            $html += '<button type="button" class="chat-ref" data-chat-ref="' + (ConvertTo-OrchUsageChatText $ref) + '">open ' + (ConvertTo-OrchUsageChatText $ref) + '</button>'
        }
        $html += '</div>'
    }
    return $html
}

function Get-OrchUsageChatTabHtml {
    param($Data = $null, [Nullable[bool]] $ServerMode = $null, [switch] $IncludeData, [switch] $SlimPlayground)
    $chat = Get-OrchUsageChatData $Data
    $script:OrchUsageChatMailRoot = [string](Get-OrchUsageChatValue $chat 'root' '')
    $isServer = $false
    if ($null -ne $ServerMode) { $isServer = [bool]$ServerMode }
    else { $isServer = [bool](Get-OrchUsageChatValue $chat 'serverMode' $false) }
    if ($SlimPlayground) {
        $slim = '<section class="panel chat-panel" id="panel-chat" role="tabpanel" aria-labelledby="tab-chat" data-chat-server="' + (([string]$isServer).ToLowerInvariant()) + '" data-pg-mode="playground">'
        $slim += (Get-OrchPlaygroundHtml -IsServer:$isServer)
        $slim += '<div class="chat-view" id="chat-view" hidden></div>'
        if ($IncludeData -and $null -ne $Data) {
            $slim += '<script type="application/json" id="orch-chat-data">' + (ConvertTo-OrchUsageChatJson $Data) + '</script>'
        }
        return $slim + '</section>'
    }
    $groups = @(Get-OrchUsageChatGroups $chat)
    $tree = @(Get-OrchUsageChatTree $groups)
    $rows = @()
    foreach ($node in @($tree)) {
        $rows += ,([pscustomobject]@{
            Row = $node.row; Name = [string]$node.name; Depth = [int]$node.depth
            Parent = [string]$node.parent; Group = 'Grand Orchestrator'; Driver = [string]$node.driver
            State = [string]$node.state; IsArchived = [bool]$node.isArchived
        })
    }
    $rowMap = @{}
    foreach ($m in $rows) { if (-not [string]::IsNullOrWhiteSpace($m.Name) -and -not $rowMap.ContainsKey($m.Name)) { $rowMap[$m.Name] = $m } }
    $selected = [string](Get-OrchUsageChatValue $chat 'selected' '')
    if ([string]::IsNullOrWhiteSpace($selected) -or -not $rowMap.ContainsKey($selected)) {
        if ($rowMap.ContainsKey('grandplan')) { $selected = 'grandplan' }
        elseif ($rows.Count -gt 0) { $selected = [string]$rows[0].Name }
        else { $selected = 'grandplan' }
    }
    $isServer = $false
    if ($null -ne $ServerMode) { $isServer = [bool]$ServerMode }
    else { $isServer = [bool](Get-OrchUsageChatValue $chat 'serverMode' $false) }
    $selectedRow = $null; $selectedMeta = $null
    if ($rowMap.ContainsKey($selected)) { $selectedMeta = $rowMap[$selected]; $selectedRow = $selectedMeta.Row }
    $infoMap = Get-OrchUsageChatValue $chat 'info' $null
    $selectedInfo = Get-OrchUsageChatValue $infoMap $selected $null
    $title = [string](Get-OrchUsageChatValue $selectedRow 'title' $selected)
    if ([string]::IsNullOrWhiteSpace($title)) { $title = $selected }
    $branch = [string](Get-OrchUsageChatValue $selectedInfo 'branch' '')
    $state = Get-OrchUsageChatStateName ([string](Get-OrchUsageChatValue $selectedRow 'state' 'idle'))
    $selectedDriver = $(if ($null -ne $selectedMeta) { [string]$selectedMeta.Driver } else { 'claude' })
    $handoff = [string](Get-OrchUsageChatValue $selectedInfo 'handoffText' '')
    if ([string]::IsNullOrWhiteSpace($handoff)) { $handoff = [string](Get-OrchUsageChatValue $selectedInfo 'handoffPath' '') }
    $threads = Get-OrchUsageChatValue $chat 'threads' $null
    $messages = @(Get-OrchUsageChatValue $threads $selected @())
    if ($messages.Count -gt 60) { $messages = @($messages[($messages.Count - 60)..($messages.Count - 1)]) }
    $chatsError = [string](Get-OrchUsageChatValue $chat 'chatsError' '')
    $codexError = [string](Get-OrchUsageChatValue $chat 'codexError' '')
    $topics = Get-OrchUsageChatValue $chat 'topics' $null
    $deepSeekOmitted = [int](Get-OrchUsageChatValue $chat 'deepSeekOmitted' 0)
    $relatedNames = @(Get-OrchUsageChatRelatedNames $topics $selected)
    $relatedHtml = '<div class="chat-related" id="chat-related" hidden></div>'
    if ($relatedNames.Count -gt 0) {
        $relatedText = (($relatedNames | ForEach-Object { ConvertTo-OrchUsageChatText $_ }) -join ', ')
        $relatedHtml = '<div class="chat-related" id="chat-related">related: ' + $relatedText + '</div>'
    }
    # One chat-head status line: server-down notice and/or chat data age over two minutes.
    $dataAge = ''
    $generated = ConvertTo-OrchUsageChatDate ([string](Get-OrchUsageChatValue $chat 'generatedUtc' ''))
    if ($generated -ne [DateTime]::MinValue) {
        $dataSeconds = ([DateTime]::UtcNow - $generated.ToUniversalTime()).TotalSeconds
        if ($dataSeconds -gt 120) {
            $ago = Format-OrchUsageChatAgo ([string](Get-OrchUsageChatValue $chat 'generatedUtc' ''))
            if (-not [string]::IsNullOrWhiteSpace($ago)) { $dataAge = 'data ' + $ago + ' old' }
        }
    }
    $offline = -not $isServer
    $statusHidden = $(if ($offline -or -not [string]::IsNullOrWhiteSpace($dataAge)) { '' } else { ' hidden' })
    $offlineHidden = $(if ($offline) { '' } else { ' hidden' })
    $ageHidden = $(if ([string]::IsNullOrWhiteSpace($dataAge)) { ' hidden' } else { '' })
    $html = '<section class="panel chat-panel" id="panel-chat" role="tabpanel" aria-labelledby="tab-chat" data-chat-server="' + (([string]$isServer).ToLowerInvariant()) + '" data-pg-mode="playground">'
    $html += (Get-OrchPlaygroundHtml -IsServer:$isServer)
    $html += '<div class="chat-view" id="chat-view">'
    $html += '<aside class="chat-sidebar" id="chat-sidebar" aria-label="Chats">' + (Get-OrchUsageChatTreeHtml $tree $selected $isServer $chatsError $topics ([int]$deepSeekOmitted) $codexError) + '<div class="chat-sidebar-resizer" id="chat-sidebar-resizer" role="separator" aria-orientation="vertical" aria-label="Resize chat sidebar" aria-valuemin="180" aria-valuemax="640" aria-valuenow="250" tabindex="0"></div></aside>'
    $html += '<div class="chat-main">'
    $html += '<header class="chat-head" id="chat-head" data-collapsed="false"><button type="button" class="chat-head-toggle" id="chat-head-toggle" aria-label="Collapse title area" aria-expanded="true"><span class="chat-head-toggle-icon" aria-hidden="true">▾</span><span class="chat-head-toggle-text" id="chat-head-toggle-text"></span></button><button type="button" class="chat-icon-btn chat-menu" id="chat-menu" aria-label="Open chat list" aria-expanded="false">☰</button>'
    $html += '<div class="chat-head-text"><h2 id="chat-title">' + (ConvertTo-OrchUsageChatText $title) + '</h2><div class="chat-head-meta">'
    $html += (Get-OrchUsageProviderMark $selectedDriver 'chat-head-mark' -Root:($selected -eq 'grandplan'))
    $html += '<span class="chat-branch" id="chat-branch">' + (ConvertTo-OrchUsageChatText $branch) + '</span>'
    $progressHidden = if ($isServer -and $selected -eq 'grandplan') { '' } else { ' hidden' }
    $html += '<span class="chat-progress-status" id="chat-progress-status" aria-live="polite"' + $progressHidden + '></span>'
    $html += '<span id="chat-state">' + (Get-OrchUsageChatStatePill $state) + '</span>' + $relatedHtml + '</div></div>'
    $html += '<div class="chat-head-actions"><button type="button" class="btn" id="chat-handoff" aria-expanded="false">Handoff</button></div>'
    $html += '<span class="chat-head-status" id="chat-head-status"' + $statusHidden + '>'
    $html += '<span class="chat-head-offline" id="chat-head-offline"' + $offlineHidden + '>actions off — orch serve not running</span>'
    $html += '<span class="chat-head-age" id="chat-head-age"' + $ageHidden + '>' + (ConvertTo-OrchUsageChatText $dataAge) + '</span>'
    $html += '</span></header>'
    $html += '<div class="chat-handoff-panel" id="chat-handoff-panel" hidden><div class="chat-handoff-head"><span class="label">Handoff · read-only</span>'
    $html += '<button type="button" class="chat-icon-btn" id="chat-handoff-close" aria-label="Close handoff">×</button></div><pre id="chat-handoff-text">' + (ConvertTo-OrchUsageChatText $handoff) + '</pre></div>'
    $html += (Get-OrchUsageChatSummaryHtml $chat)
    $html += '<div class="orch-rc-mount" id="chat-result-card-mount"></div>'
    $html += '<div class="orch-search-mount" id="chat-search-mount"></div>'
    $html += '<div class="chat-messages" id="chat-messages" aria-live="polite">' + (Get-OrchUsageChatMessagesHtml $messages $selectedDriver $isServer) + '</div>'
    $html += '<button type="button" class="chat-jump-latest" id="chat-jump-latest" hidden aria-label="Jump to latest chat activity">↓ Latest</button>'
    $pending = [bool](Get-OrchUsageChatValue $selectedRow 'pending' $false)
    $pendingHidden = $(if ($pending) { '' } else { ' hidden' })
    $pendingProvider = ([string](Get-OrchUsageChatValue $selectedRow 'carrier' $selectedDriver)).ToLowerInvariant()
    $pendingText = $(if ($pendingProvider -eq 'codex') { 'Codex working...' } elseif ($pendingProvider -eq 'claude') { 'Claude working...' } else { 'DeepSeek working...' })
    $html += '<div class="chat-pending" id="chat-pending"' + $pendingHidden + '>' + (ConvertTo-OrchUsageChatText $pendingText) + '</div>'
    $html += '<div class="chat-compose" id="chat-compose" data-collapsed="false"><button type="button" class="chat-compose-toggle" id="chat-compose-toggle" aria-expanded="true">Hide message bar</button><div class="chat-compose-body" id="chat-compose-body">'
    $html += '<section class="chat-highlights" id="chat-highlights" aria-label="Highlights" hidden><button type="button" class="chat-highlights-toggle" id="chat-highlights-toggle" aria-expanded="true">Highlights</button><ul class="chat-highlights-list" id="chat-highlights-list"></ul></section>'
    $html += (Get-OrchUsageChatComposerHtml -SelectedName $selected -Title $title -IsServer $isServer)
    $html += '</div></div>'
    $html += '</div>'
    $html += '</div>'
    if ($IncludeData -and $null -ne $Data) {
        $html += '<script type="application/json" id="orch-chat-data">' + (ConvertTo-OrchUsageChatJson $Data) + '</script>'
    }
    $html += '</section>'
    return $html
}
