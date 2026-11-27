# OrchUsagePageChats.ps1 - the Chats tab and the Orch panel. Server-rendered rows
# are escaped; the small existing JS renderers fill the queue, holds and decisions.

. (Join-Path $PSScriptRoot 'OrchChats.ps1')
if (-not (Test-Path function:Get-OrchUsageChatSummaryRowHtml)) { . (Join-Path $PSScriptRoot 'OrchSummaryPage.ps1') }

$script:OrchUsageChatsCss = @'
.chat-list{display:flex;flex-direction:column}
.chats-row{display:grid;grid-template-columns:minmax(0,1fr) auto;gap:6px 12px;padding:10px 2px;border-top:1px solid var(--grid)}
.chats-row:first-child{border-top:0}
.chat-main{min-width:0}
.chat-title{font-weight:650;overflow-wrap:anywhere}
.chat-meta,.chat-status{color:var(--muted);font-size:11.5px;overflow-wrap:anywhere}
.chat-status{grid-column:1/-1}
.chat-badges{display:flex;gap:6px;align-items:start;flex-wrap:wrap;justify-content:flex-end}
.chat-badges .status{font-size:10.5px}
.chat-badges .carrier{color:var(--muted)}
.chat-badges .carrier.deepseek{color:var(--green);border-color:var(--green)}
.chat-badges .carrier.claude{color:var(--blue);border-color:var(--blue)}
'@

function Get-OrchUsageChatsTabLabel {
    param($View)
    return ('Chats (' + @($View.chats).Count + ')')
}

function Get-OrchUsageChatView {
    param([string] $Root)
    # The one visible error path lives in OrchChatView.ps1; never return a silent 0.
    if (Test-Path function:Get-OrchUsageChatViewResult) {
        return @((Get-OrchUsageChatViewResult -Root $Root).rows)
    }
    return @(Get-OrchChatRows -StateRoot $Root -IncludeArchived)
}

function Get-OrchUsageEventValue {
    param($Value, [int] $Max = 140)
    $text = ([string]$Value) -replace "`r?`n", ' '
    if ($text.Length -gt $Max) { $text = $text.Substring(0, $Max) + '...' }
    return $text
}

function Get-OrchUsageOrchPanel {
    param([string] $Root, $Store = $null, $State = $null)
    $panel = [ordered]@{
        store = 'missing'; queueActive = @(); queueDeadCount = 0; queueDeadNewest = @()
        holds = @(); decisions = @(); events = @()
    }
    if ($null -eq $Store) { $Store = Read-OrchStore $Root }
    $panel.store = [string]$Store.Health
    if ($null -eq $State) { $State = ConvertTo-OrchState -Events $Store.Events -Health $Store.Health }
    $deadStates = @('released-pass', 'released-fail', 'cancelled')
    $active = @($State.bookings | Where-Object { [string]$_.state -notin $deadStates } |
        Sort-Object @{ Expression = { if ([string]$_.state -eq 'holding') { 0 } else { 1 } } }, @{ Expression = { [int]$_.bookSeq } })
    $dead = @($State.bookings | Where-Object { [string]$_.state -in $deadStates })
    $dead = @($dead | Sort-Object @{ Expression = {
        $s = [int]$_.bookSeq
        if ($null -ne $_.releaseSeq) { $s = [int]$_.releaseSeq }
        if ($null -ne $_.cancelSeq -and [int]$_.cancelSeq -gt $s) { $s = [int]$_.cancelSeq }
        $s
    } } -Descending)
    $panel.queueDeadCount = $dead.Count
    $panel.queueDeadNewest = @($dead | Select-Object -First 3)
    $activeRows = @()
    foreach ($b in $active) {
        $activeRows += [ordered]@{
            id = [string]$b.id; state = [string]$b.state; owner = [string]$b.owner
            kind = [string]$b.kind; booking = [string]$b.booking; holder = $(if ($null -eq $b.holder) { '' } else { [string]$b.holder })
            bookSeq = [int]$b.bookSeq; releaseSeq = $b.releaseSeq; cancelSeq = $b.cancelSeq
        }
    }
    $panel.queueActive = @($activeRows)
    $panel.holds = @($state.holds | ForEach-Object { [ordered]@{ name = [string]$_.name; reason = [string]$_.reason; actor = [string]$_.actor; since = [string]$_.since } })
    $panel.decisions = @($state.decisions | Where-Object { [string]$_.state -eq 'open' } | ForEach-Object {
        [ordered]@{ id = [string]$_.id; question = [string]$_.question; options = @($_.options) }
    })
    $recent = @($store.Events | Select-Object -Last 20)
    $events = @()
    $i = 0
    while ($i -lt $recent.Count) {
        $first = $recent[$i]; $last = $first; $run = 1
        $key = [string]$first.actor + "`n" + [string]$first.cmd
        while (($i + $run) -lt $recent.Count) {
            $next = $recent[$i + $run]
            if (([string]$next.actor + "`n" + [string]$next.cmd) -cne $key) { break }
            $last = $next; $run++
        }
        $extra = ''
        foreach ($name in @('id', 'name', 'kind', 'area', 'result', 'status', 'to', 'from', 'deadPid')) {
            if (Test-OrchProp $last $name) {
                $value = Get-OrchUsageEventValue $last.$name 80
                if (-not [string]::IsNullOrWhiteSpace($value)) { $extra += ' ' + $name + '=' + $value }
            }
        }
        foreach ($name in @('reason', 'text', 'question')) {
            if (Test-OrchProp $last $name) {
                $value = Get-OrchUsageEventValue $last.$name 180
                if (-not [string]::IsNullOrWhiteSpace($value)) { $extra += ' ' + $name + '=' + $value }
            }
        }
        $events += [ordered]@{
            seq = [int]$first.seq; seqEnd = [int]$last.seq; utc = [string]$last.utc
            actor = [string]$last.actor; cmd = [string]$last.cmd; count = $run; extra = $extra.Trim()
        }
        $i += $run
    }
    $panel.events = @($events)
    return $panel
}

function Get-OrchUsageChatsHtml {
    param($View)
    $rows = @($View.chats)
    $orch = $View.orch
    $summaries = $null
    if ($null -ne $View.chat) {
        if ($View.chat -is [System.Collections.IDictionary]) { $summaries = $View.chat['summaries'] }
        elseif ($null -ne $View.chat.PSObject.Properties['summaries']) { $summaries = $View.chat.summaries }
    }
    $html = '<section class="panel" id="panel-chats" role="tabpanel" aria-labelledby="tab-chats"><div class="stack">'
    $html += '<section class="card" id="chats-card"><div class="card-head"><span>Chats</span><span>working and waiting first · then last activity</span></div><div class="chat-list" id="chats-list">'
    if ($rows.Count -eq 0) {
        $html += '<div class="empty">No chats found for this state root.</div>'
    } else {
        foreach ($r in @($rows)) {
            $state = [string]$r.state
            if ($state -notin @('working', 'waiting', 'idle')) { $state = 'idle' }
            $carrier = [string]$r.carrier
            if ($carrier -notin @('claude', 'deepseek')) { $carrier = 'claude' }
            $title = ConvertTo-OrchUsageHtmlText ([string]$r.title)
            $name = ConvertTo-OrchUsageHtmlText ([string]$r.name)
            $branch = ConvertTo-OrchUsageHtmlText ([string]$r.branch)
            $status = ConvertTo-OrchUsageHtmlText ([string]$r.status)
            $age = ConvertTo-OrchUsageHtmlText ([string]$r.lastActivityAge)
            $meta = $(if ([string]::IsNullOrWhiteSpace([string]$r.branch)) { 'no branch' } else { [string]$r.branch })
            $meta = ConvertTo-OrchUsageHtmlText $meta
            $html += '<div class="chats-row state-' + $state + '" data-chat="' + $name + '">'
            $html += '<div class="chat-main"><div class="chat-title">' + $title + '</div>'
            $html += '<div class="chat-meta">' + $name + ' · ' + $meta + ' · ' + [string][int]$r.turns + ' turns · ' + $age + ' ago</div></div>'
            $html += '<div class="chat-badges"><span class="status ' + $state + '">' + (ConvertTo-OrchUsageHtmlText $state) + '</span>'
            $html += '<span class="pill carrier ' + $carrier + '">' + (ConvertTo-OrchUsageHtmlText $carrier) + '</span></div>'
            $html += '<div class="chat-status">' + $(if ([string]::IsNullOrWhiteSpace([string]$r.status)) { '(no status)' } else { $status }) + '</div>'
            $html += (Get-OrchUsageChatSummaryRowHtml $summaries ([string]$r.name))
            $html += '</div>'
        }
    }
    $html += '</div></section>'
    $html += '<section class="card" id="orch-panel"><div class="card-head"><span>Orch</span><span>queue · holds · decisions · last 20 events</span></div>'
    $html += '<div class="card-head"><span>Queue</span><span id="queue-dead">released/cancelled: ' + [string][int]$orch.queueDeadCount + ' total</span></div>'
    $html += '<div class="table-scroll"><table id="queue-table"></table></div>'
    $html += '<div class="card-head"><span>Holds</span></div><div id="holds-body"></div>'
    $html += '<div class="card-head"><span>Open decisions</span></div><div id="decisions-body"></div>'
    $html += '<div class="card-head"><span>Last 20 events</span><span>runs of the same actor+cmd collapsed</span></div>'
    $html += '<div class="table-scroll"><table id="orch-events-table"><thead><tr><th>seq</th><th>time</th><th>actor</th><th>cmd</th><th>count</th><th>detail</th></tr></thead><tbody>'
    if (@($orch.events).Count -eq 0) {
        $html += '<tr><td class="empty" colspan="6">(no events)</td></tr>'
    } else {
        foreach ($e in @($orch.events)) {
            $seq = [string][int]$e.seq
            if ([int]$e.seqEnd -gt [int]$e.seq) { $seq += '..' + [string][int]$e.seqEnd }
            $html += '<tr><td>' + (ConvertTo-OrchUsageHtmlText $seq) + '</td><td>' + (ConvertTo-OrchUsageHtmlText ([string]$e.utc)) + '</td><td>' + (ConvertTo-OrchUsageHtmlText ([string]$e.actor)) + '</td><td>' + (ConvertTo-OrchUsageHtmlText ([string]$e.cmd)) + '</td><td class="num">' + [string][int]$e.count + '</td><td>' + (ConvertTo-OrchUsageHtmlText ([string]$e.extra)) + '</td></tr>'
        }
    }
    $html += '</tbody></table></div><p class="note">Queue shows active rows first; dead rows are a count plus the newest three. Events are read from events.jsonl, not a model.</p>'
    $html += '</section></div></section>'
    return $html
}
