# OrchThreadState.ps1 - the contract's chat object for /api/state and the static page.
# Windows PowerShell 5.1 only. Read-only: no thread, event or page file is changed here.

if (-not (Test-Path function:Read-OrchThreadMessages)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Get-OrchThreadDelegations)) { . (Join-Path $PSScriptRoot 'OrchThreadsDelegations.ps1') }
if (-not (Test-Path function:New-OrchChatTree)) { . (Join-Path $PSScriptRoot 'OrchChatTree.ps1') }
if (-not (Test-Path function:Get-OrchChatSummaryMap)) { . (Join-Path $PSScriptRoot 'OrchSummaryStore.ps1') }
# T22a: DeepSeek rows and the topic map are read-only page data.
if (-not (Test-Path function:Add-OrchChatDeepSeekInfos)) { . (Join-Path $PSScriptRoot 'OrchChatDeepSeek.ps1') }
if (-not (Test-Path function:Get-OrchChatTopicsPageMap)) { . (Join-Path $PSScriptRoot 'OrchChatTopics.ps1') }
if (-not (Test-Path function:Get-OrchCodexThreadMessages)) { . (Join-Path $PSScriptRoot 'OrchCodexChat.ps1') }
if (-not (Test-Path function:Get-OrchChatOps)) { . (Join-Path $PSScriptRoot 'OrchChatOps.ps1') }
if (-not (Test-Path function:Resolve-OrchChatRows)) { . (Join-Path $PSScriptRoot 'OrchChatStatus.ps1') }
if (-not (Test-Path function:Get-OrchOrchestratorCatalog)) { . (Join-Path $PSScriptRoot 'OrchOrchestratorProfiles.ps1') }

function Get-OrchThreadLastMessage {
    param([string] $Root, [string] $Name)
    $messages = @(Read-OrchThreadMessagesTail -Root $Root -Name $Name -Last 1)
    if ($messages.Count -eq 0) { return $null }
    return $messages[0]
}

function Get-OrchChatThreadsSnapshot {
    # Static page: the last few messages of every thread, embedded once.
    param([string] $Root, [int] $Last = 30)
    $out = [ordered]@{}
    $base = Get-OrchThreadsRoot $Root
    if (-not [IO.Directory]::Exists($base)) { return $out }
    foreach ($dir in @([IO.Directory]::GetDirectories($base))) {
        $name = [IO.Path]::GetFileName($dir)
        if ($name -notmatch $script:OrchThreadNamePattern) { continue }
        $out[$name] = @(Read-OrchThreadMessages -Root $Root -Name $name -Last $Last)
    }
    return $out
}

function Get-OrchThreadSummary {
    param([string] $Root)
    $summary = [ordered]@{}
    $base = Get-OrchThreadsRoot $Root
    if (-not [IO.Directory]::Exists($base)) { return $summary }
    foreach ($dir in @([IO.Directory]::GetDirectories($base))) {
        $name = [IO.Path]::GetFileName($dir)
        if ($name -notmatch $script:OrchThreadNamePattern) { continue }
        $last = Get-OrchThreadLastMessage $Root $name
        $text = ''
        $from = ''
        $utc = ''
        if ($null -ne $last) {
            $text = Get-OrchThreadSnippet ([string]$last.text) 160
            $from = [string]$last.from
            $utc = [string]$last.utc
        }
        $summary[$name] = [ordered]@{
            name = $name; lastFrom = $from; utc = $utc; lastUtc = $utc; text = $text
            pending = (Get-OrchThreadPending -Root $Root -Name $name)
        }
    }
    return $summary
}

function Get-OrchThreadLabsFromInfo {
    param([string] $Text)
    return @(Get-OrchThreadLabsFromHandoff $Text)
}

function Get-OrchThreadStatusLines {
    param([string] $Path)
    $next = ''
    $waiting = ''
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) {
        return [pscustomobject]@{ next = ''; waitingOn = ''; text = '' }
    }
    $text = ''
    try { $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } catch { $text = '' }
    $m = [regex]::Match($text, '(?im)^\s*next:\s*(.+?)\s*$')
    if ($m.Success) { $next = $m.Groups[1].Value.Trim() }
    $m = [regex]::Match($text, '(?im)^\s*waiting[- ]on:\s*(.+?)\s*$')
    if ($m.Success) { $waiting = $m.Groups[1].Value.Trim() }
    return [pscustomobject]@{ next = $next; waitingOn = $waiting; text = $text }
}

function New-OrchThreadRowInfo {
    param([string] $Root, [string] $Name, $Row)
    if ($null -ne $Row -and $Row -is [System.Collections.IDictionary]) {
        $copy = [pscustomobject]@{}
        foreach ($key in @($Row.Keys)) { $copy | Add-Member -NotePropertyName ([string]$key) -NotePropertyValue $Row[$key] -Force }
        $Row = $copy
    }
    $title = $Name
    $branch = ''
    $state = 'idle'
    $carrier = 'claude'
    $status = ''
    $waitingOn = ''
    $lastActivity = ''
    $spawnedFrom = ''
    $spawnedFromId = ''
    $spawnedFromTitle = ''
    $sessionId = ''
    $model = ''
    $isArchived = $false
    $cliSessionId = ''
    $cwd = ''
    $address = ''
    $tokens = [long]0
    $tokensKnown = $false
    $tokenInput = [long]0; $tokenOutput = [long]0; $tokenCached = [long]0; $tokenReasoning = [long]0
    $messages = @()
    $archivedKnown = $false
    $kind = ''
    $run = ''
    $verifiedRunning = $false
    $statusLabel = ''
    $statusSource = ''
    $activityAgeSeconds = $null
    $parentName = ''
    $rowDepth = 0
    $statusActivityUtc = ''
    $pendingProvider = ''
    if ($null -ne $Row) {
        if (-not [string]::IsNullOrWhiteSpace([string]$Row.title)) { $title = [string]$Row.title }
        if ($null -ne $Row.PSObject.Properties['branch']) { $branch = [string]$Row.branch }
        if ($null -ne $Row.PSObject.Properties['state'] -and -not [string]::IsNullOrWhiteSpace([string]$Row.state)) { $state = [string]$Row.state }
        if ($null -ne $Row.PSObject.Properties['carrier'] -and -not [string]::IsNullOrWhiteSpace([string]$Row.carrier)) { $carrier = [string]$Row.carrier }
        if ($null -ne $Row.PSObject.Properties['status']) { $status = [string]$Row.status }
        if ($null -ne $Row.PSObject.Properties['needsAction']) { $waitingOn = [string]$Row.needsAction }
        if ($null -ne $Row.PSObject.Properties['lastActivityUtc']) { $lastActivity = [string]$Row.lastActivityUtc }
        if ($null -ne $Row.PSObject.Properties['spawnedFrom']) { $spawnedFrom = [string]$Row.spawnedFrom }
        if ($null -ne $Row.PSObject.Properties['spawnedFromId']) { $spawnedFromId = [string]$Row.spawnedFromId }
        if ($null -ne $Row.PSObject.Properties['spawnedFromTitle']) { $spawnedFromTitle = [string]$Row.spawnedFromTitle }
        if ($null -ne $Row.PSObject.Properties['sessionId']) { $sessionId = [string]$Row.sessionId }
        if ($null -ne $Row.PSObject.Properties['model']) { $model = [string]$Row.model }
        if ($null -ne $Row.PSObject.Properties['isArchived']) { $isArchived = [bool]$Row.isArchived }
        if ($null -ne $Row.PSObject.Properties['cliSessionId']) { $cliSessionId = [string]$Row.cliSessionId }
        if ($null -ne $Row.PSObject.Properties['cwd']) { $cwd = [string]$Row.cwd }
        if ($null -ne $Row.PSObject.Properties['address']) { $address = [string]$Row.address }
        if ($null -ne $Row.PSObject.Properties['tokens']) { $tokens = [long]$Row.tokens }
        if ($null -ne $Row.PSObject.Properties['tokensKnown']) { $tokensKnown = [bool]$Row.tokensKnown }
        if ($null -ne $Row.PSObject.Properties['tokenInput']) { $tokenInput = [long]$Row.tokenInput }
        if ($null -ne $Row.PSObject.Properties['tokenOutput']) { $tokenOutput = [long]$Row.tokenOutput }
        if ($null -ne $Row.PSObject.Properties['tokenCached']) { $tokenCached = [long]$Row.tokenCached }
        if ($null -ne $Row.PSObject.Properties['tokenReasoning']) { $tokenReasoning = [long]$Row.tokenReasoning }
        if ($null -ne $Row.PSObject.Properties['messages']) { $messages = @($Row.messages) }
        if ($null -ne $Row.PSObject.Properties['archivedKnown']) { $archivedKnown = [bool]$Row.archivedKnown }
        if ($null -ne $Row.PSObject.Properties['kind']) { $kind = [string]$Row.kind }
        if ($null -ne $Row.PSObject.Properties['run']) { $run = [string]$Row.run }
        if ($null -ne $Row.PSObject.Properties['verifiedRunning']) { $verifiedRunning = [bool]$Row.verifiedRunning }
        if ($null -ne $Row.PSObject.Properties['statusLabel']) { $statusLabel = [string]$Row.statusLabel }
        if ($null -ne $Row.PSObject.Properties['statusSource']) { $statusSource = [string]$Row.statusSource }
        if ($null -ne $Row.PSObject.Properties['activityAgeSeconds']) { $activityAgeSeconds = $Row.activityAgeSeconds }
        if ($null -ne $Row.PSObject.Properties['parent']) { $parentName = [string]$Row.parent }
        if ($null -ne $Row.PSObject.Properties['depth']) { $null = [int]::TryParse([string]$Row.depth, [ref]$rowDepth) }
        if ($null -ne $Row.PSObject.Properties['statusActivityUtc']) { $statusActivityUtc = [string]$Row.statusActivityUtc }
        if ($null -ne $Row.PSObject.Properties['pendingProvider']) { $pendingProvider = [string]$Row.pendingProvider }
    }
    if ($Name -eq 'grandplan') { $title = 'Grand Orchestrator' }
    $last = Get-OrchThreadLastMessage $Root $Name
    $messageCount = @(Read-OrchThreadMessages -Root $Root -Name $Name).Count
    $pending = Get-OrchThreadPending -Root $Root -Name $Name
    $lastUtc = Get-OrchChatStatusLatestStamp @($lastActivity, $statusActivityUtc)
    $lastFrom = ''
    $lastText = ''
    if ($null -ne $last) {
        $lastUtc = Get-OrchChatStatusLatestStamp @($last.utc, $lastActivity, $statusActivityUtc)
        $lastFrom = [string]$last.from
        $lastText = Get-OrchThreadSnippet ([string]$last.text) 160
    }
    # A pending file alone is not proof. Only the shared status resolver may grant
    # running; an unverified pending stays idle/activity.
    if ($pending -and $verifiedRunning) { $state = 'running' }
    # A live turn owns the pending provider selected by the shared resolver. Do not read
    # pendingFiles[0] here: a stale record must not override the verified live provider.
    if ($pending) {
        $chosenProvider = ([string]$pendingProvider).ToLowerInvariant()
        if ($chosenProvider -notin @('codex', 'deepseek', 'claude', 'antigravity') -and
            (Test-Path function:Get-OrchThreadPendingFiles)) {
            if (-not (Test-Path function:Test-OrchThreadPendingFileSafe)) { . (Join-Path $PSScriptRoot 'OrchThreadRecovery.ps1') }
            $pendingFiles = @(Get-OrchThreadPendingFiles -Root $Root -Name $Name | Where-Object { Test-OrchThreadPendingFileSafe -Root $Root -Path $_ })
            if ($pendingFiles.Count -gt 0) {
                $pendingRecord = Read-OrchThreadPending $pendingFiles[0]
                if ($null -ne $pendingRecord -and $null -ne $pendingRecord.PSObject.Properties['provider']) { $chosenProvider = ([string]$pendingRecord.provider).ToLowerInvariant() }
                if ($chosenProvider -notin @('codex', 'deepseek', 'claude', 'antigravity') -and $null -ne $pendingRecord -and $null -ne $pendingRecord.PSObject.Properties['route']) { $chosenProvider = ([string]$pendingRecord.route).ToLowerInvariant() }
            }
        }
        if ($chosenProvider -in @('codex', 'deepseek', 'claude', 'antigravity')) { $carrier = $chosenProvider }
    }
    return [pscustomobject]@{
        name = $Name; title = $title; state = $state; carrier = $carrier; lastUtc = $lastUtc
        lastFrom = $lastFrom; lastText = $lastText; pending = $pending; depth = $rowDepth; parent = $parentName
        messageCount = $messageCount; branch = $branch; status = $status; waitingOn = $waitingOn
        spawnedFrom = $spawnedFrom; spawnedFromId = $spawnedFromId; spawnedFromTitle = $spawnedFromTitle
        sessionId = $sessionId; model = $model; isArchived = $isArchived
        cliSessionId = $cliSessionId; cwd = $cwd; address = $address
        tokens = $tokens; tokensKnown = $tokensKnown
        tokenInput = $tokenInput; tokenOutput = $tokenOutput; tokenCached = $tokenCached; tokenReasoning = $tokenReasoning
        messages = @($messages); archivedKnown = $archivedKnown
        kind = $kind; run = $run; verifiedRunning = $verifiedRunning; statusLabel = $statusLabel
        statusSource = $statusSource; activityAgeSeconds = $activityAgeSeconds
        lastActivityUtc = $lastActivity; statusActivityUtc = $statusActivityUtc
    }
}

function New-OrchThreadSidebarRow {
    param($Info, $Node)
    return [ordered]@{
        name = $Info.name; title = $Info.title; state = $Info.state; carrier = $Info.carrier
        driver = [string]$Node.driver; stateWord = [string]$Node.state
        lastUtc = $Info.lastUtc; lastFrom = $Info.lastFrom; lastText = $Info.lastText
        lastActivityUtc = [string](Get-OrchChatValue $Info 'lastActivityUtc' '')
        statusActivityUtc = [string](Get-OrchChatValue $Info 'statusActivityUtc' '')
        verifiedRunning = [bool](Get-OrchChatValue $Info 'verifiedRunning' $false)
        statusLabel = [string](Get-OrchChatValue $Info 'statusLabel' '')
        statusSource = [string](Get-OrchChatValue $Info 'statusSource' '')
        pending = $Info.pending; depth = [int]$Node.depth; parent = [string]$Node.parent
        childCount = [int]$Node.childCount; runningChildCount = [int]$Node.runningChildCount
        hasChildren = [bool]$Node.hasChildren; messageCount = $Info.messageCount
        isArchived = [bool]$Node.isArchived; sessionId = $Info.sessionId
        address = [string](Get-OrchChatValue $Info 'address' '')
        spawnedFromId = [string]$Info.spawnedFromId
        readOnly = [bool](Get-OrchChatValue $Info 'readOnly' $false)
        isOlder = [bool](Get-OrchChatValue $Info 'isOlder' $false)
        kind = [string](Get-OrchChatValue $Info 'kind' '')
        thread = [string](Get-OrchChatValue $Info 'thread' '')
        run = [string](Get-OrchChatValue $Info 'run' '')
        waitingOn = [string](Get-OrchChatValue $Info 'waitingOn' '')
    }
}

# One root, one group: every chat is a sub-chat of the Grand Orchestrator.
function New-OrchThreadSidebar {
    param([string] $Root, $Infos, [switch] $SkipDeepMerge, [int] $DeepOmitted = 0, [int] $DeepTotal = 0, $StatusContext = $null)
    # T22a: DeepSeek threads, fleet jobs and bridge runs join the same one-root tree.
    $deep = [pscustomobject]@{ infos = @($Infos); omitted = [int]$DeepOmitted; total = [int]$DeepTotal }
    if (-not $SkipDeepMerge -and (Test-Path function:Add-OrchChatDeepSeekInfos)) {
        $deep = Add-OrchChatDeepSeekInfos -Root $Root -Infos $Infos
    }
    if (Test-Path function:Resolve-OrchChatRows) {
        if ($null -eq $StatusContext) { $StatusContext = Get-OrchChatStatusContext -Root $Root }
        $deep.infos = @(Resolve-OrchChatRows -Root $Root -Rows @($deep.infos) -Context $StatusContext)
    }
    $tree = @(New-OrchChatTree -Infos @($deep.infos))
    $rows = @()
    foreach ($node in @($tree)) {
        $info = $node.row
        if ($node.name -eq 'grandplan' -and $null -eq $info) {
            $info = New-OrchThreadRowInfo -Root $Root -Name 'grandplan' -Row $null
        }
        if ($null -eq $info) { continue }
        $rows += (New-OrchThreadSidebarRow $info $node)
    }
    if ($rows.Count -eq 0) {
        $gp = New-OrchThreadRowInfo -Root $Root -Name 'grandplan' -Row $null
        $tree = @(New-OrchChatTree -Infos @($gp))
        if ($tree.Count -gt 0) { $rows += (New-OrchThreadSidebarRow $gp $tree[0]) }
    }
    return @([ordered]@{
        group = 'Grand Orchestrator'; root = 'grandplan'; rows = @($rows)
        deepSeekOmitted = [int]$deep.omitted; deepSeekTotal = [int]$deep.total
    })
}

function New-OrchThreadBoard {
    param($Infos)
    $rank = @{ running = 0; working = 0; waiting = 1; activity = 2; idle = 3 }
    $list = @()
    foreach ($info in @($Infos)) {
        $r = 2
        if ($rank.ContainsKey([string]$info.state)) { $r = [int]$rank[[string]$info.state] }
        $list += [pscustomobject]@{ Rank = $r; Info = $info }
    }
    $sorted = @($list | Sort-Object @{ Expression = { [int]$_.Rank } }, @{ Expression = { [string]$_.Info.title } })
    $rows = @()
    foreach ($item in @($sorted)) {
        $info = $item.Info
        $rows += [ordered]@{
            name = $info.name; title = $info.title; state = $info.state; carrier = $info.carrier
            status = $info.status; waitingOn = $info.waitingOn; lastUtc = $info.lastUtc
        }
    }
    return @($rows)
}

function New-OrchThreadInfo {
    param([string] $Root, $Infos, $State = $null)
    $state = $State
    if (-not $PSBoundParameters.ContainsKey('State')) {
        $state = $null
        try { $state = (Get-OrchReadState $Root).State } catch { $state = $null }
    }
    $bookings = @()
    $decisions = @()
    if ($null -ne $state) {
        $bookings = @($state.bookings)
        $decisions = @($state.decisions)
    }
    $info = [ordered]@{}
    foreach ($row in @($Infos)) {
        $name = [string]$row.name
        $title = [string]$row.title
        # Virtual/read-only rows (labs, fleet jobs, bridge runs) are page metadata, not
        # writable threads. Never resolve a thread path or read a handoff/status file for
        # them: the long lab id is a stable identity, not a mutable chat name.
        $readOnly = [bool](Get-OrchChatValue $row 'readOnly' $false)
        $handoffPath = ''
        $handoffText = ''
        $next = ''
        $waitingOn = [string](Get-OrchChatValue $row 'waitingOn' '')
        $runs = @()
        if (-not $readOnly) {
            $handoffPath = Get-OrchThreadHandoffPath $Root $name
            if ([IO.File]::Exists($handoffPath)) { $handoffText = [IO.File]::ReadAllText($handoffPath, [Text.Encoding]::UTF8) }
            $statusPath = Join-Path (Get-OrchThreadHandoffRoot $Root) ($name + '.status.md')
            $statusLines = Get-OrchThreadStatusLines $statusPath
            $next = $statusLines.next
            $waitingOn = $statusLines.waitingOn
            if ([string]::IsNullOrWhiteSpace($next)) { $next = '' }
            if ([string]::IsNullOrWhiteSpace($waitingOn)) { $waitingOn = [string](Get-OrchChatValue $row 'waitingOn' '') }
            foreach ($m in @(Read-OrchThreadMessages -Root $Root -Name $name)) {
                if ([string]::IsNullOrWhiteSpace([string]$m.runDir)) { continue }
                $runs += [ordered]@{ dir = [string]$m.runDir; utc = [string]$m.utc; result = [string]$m.status }
            }
            if ($runs.Count -gt 5) { $runs = @($runs[($runs.Count - 5)..($runs.Count - 1)]) }
        }
        $mine = @()
        $questions = @()
        if (-not $readOnly) {
            foreach ($b in @($bookings)) {
                $owner = [string]$b.owner
                if ($owner -ieq $name -or ($title.Length -ge 4 -and $owner.IndexOf($title, [StringComparison]::OrdinalIgnoreCase) -ge 0)) {
                    $mine += [ordered]@{ id = [string]$b.id; state = [string]$b.state }
                }
            }
            foreach ($d in @($decisions | Where-Object { [string]$_.state -eq 'open' })) {
                $q = [string]$d.question
                $hit = ($name -eq 'grandplan')
                if (-not $hit -and $q.IndexOf($title, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $hit = $true }
                if (-not $hit -and $name.Length -ge 4 -and $q.IndexOf($name, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $hit = $true }
                if ($hit) { $questions += $q }
            }
        }
        $info[$name] = [ordered]@{
            branch = [string]$row.branch; labs = @(Get-OrchThreadLabsFromInfo $handoffText)
            runs = @($runs); bookings = @($mine); questions = @($questions)
            next = $next; waitingOn = $waitingOn; handoffPath = $handoffPath
            address = [string](Get-OrchChatValue $row 'address' '')
            codexModel = [string](Get-OrchChatValue $row 'model' '')
            tokens = [long](Get-OrchChatValue $row 'tokens' 0)
            tokensKnown = [bool](Get-OrchChatValue $row 'tokensKnown' $false)
            archivedKnown = [bool](Get-OrchChatValue $row 'archivedKnown' $false)
            readOnly = [bool]$readOnly; kind = [string](Get-OrchChatValue $row 'kind' '')
            run = [string](Get-OrchChatValue $row 'run' ''); thread = [string](Get-OrchChatValue $row 'thread' '')
        }
    }
    return $info
}

function New-OrchThreadOrchInfo {
    param([string] $Root, [string] $Mode, $Rows = @(), [DateTime] $NowUtc = [DateTime]::UtcNow, $State = $null)
    $state = $State
    if (-not $PSBoundParameters.ContainsKey('State')) {
        $state = $null
        try { $state = (Get-OrchReadState $Root).State } catch { $state = $null }
    }
    $holds = @()
    $queue = @()
    $decisions = @()
    if ($null -ne $state) {
        foreach ($h in @($state.holds)) { $holds += [ordered]@{ name = [string]$h.name; reason = [string]$h.reason; since = [string]$h.since } }
        $all = @($state.bookings)
        $dead = @('released-pass', 'released-fail', 'cancelled')
        $active = @($all | Where-Object { [string]$_.state -notin $dead } | Sort-Object @{ Expression = { if ([string]$_.state -eq 'holding') { 0 } else { 1 } } })
        $finished = @($all | Where-Object { [string]$_.state -in $dead })
        foreach ($b in @($active) + @($finished)) {
            $queue += [ordered]@{ id = [string]$b.id; state = [string]$b.state; owner = [string]$b.owner }
        }
        foreach ($d in @($state.decisions | Where-Object { [string]$_.state -eq 'open' })) {
            $options = @()
            if ($null -ne $d.PSObject.Properties['options']) { $options = @($d.options | ForEach-Object { [string]$_ }) }
            $decisions += [ordered]@{ id = [string]$d.id; question = [string]$d.question; options = @($options) }
        }
    }
    $fleet = @()
    $fleetPath = Join-Path $Root 'fleet\state.json'
    if ([IO.File]::Exists($fleetPath)) {
        try { $fs = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($fleetPath, [Text.Encoding]::UTF8)) -ErrorAction Stop }
        catch { $fs = $null }
        if ($null -ne $fs) {
            foreach ($job in @($fs.jobs)) {
                if ([string]$job.state -in @('queued', 'running', 'booking')) {
                    $fleet += [ordered]@{ area = [string]$job.area; state = [string]$job.state }
                }
            }
        }
    }
    $running = @($fleet | Where-Object { [string]$_.state -eq 'running' }).Count
    $queued = @($fleet | Where-Object { [string]$_.state -eq 'queued' }).Count
    $budget = 'mode=' + $Mode + ' queue=' + $queued + ' running=' + $running
    $delegations = @()
    try { $delegations = @(Get-OrchThreadDelegations -Root $Root -Limit 50) } catch { $delegations = @() }
    $ops = $null
    try { $ops = Get-OrchChatOps -Root $Root -Mode $Mode -State $state -Rows $Rows -NowUtc $NowUtc } catch { $ops = $null }
    return [ordered]@{
        holds = @($holds); queue = @($queue); decisions = @($decisions); fleet = @($fleet)
        budget = $budget; delegations = @($delegations); ops = $ops
    }
}

# The contract's chat object. serverMode is true only for the served page.
function Get-OrchChatState {
    param([string] $Root, $Rows = $null, [switch] $ServerMode, [DateTime] $NowUtc = [DateTime]::UtcNow, $Store = $null, $State = $null)
    $allRows = $Rows
    $chatsError = ''
    $codexError = ''
    if ($null -eq $allRows) {
        if (Test-Path function:Get-OrchUsageChatViewResult) {
            $read = Get-OrchUsageChatViewResult -Root $Root
            $allRows = @($read.rows); $chatsError = [string]$read.error
            $codexError = [string](Get-OrchChatValue $read 'codexError' '')
        } else { $allRows = @(Get-OrchThreadRows $Root) }
    }
    $mode = 'claude'
    try { $mode = Get-OrchMode $Root } catch { $mode = 'claude' }
    # One process snapshot/clock resolves provider activity for the left rows, group
    # counts and the right Running Agents list. Cache age never grants running status.
    $statusContext = Get-OrchChatStatusContext -Root $Root -NowUtc $NowUtc
    $allRows = @(Resolve-OrchChatRows -Root $Root -Rows $allRows -Context $statusContext)
    $infos = @()
    $seen = @{}
    foreach ($r in @($allRows)) {
        $name = [string]$r.name
        $readOnly = [bool](Get-OrchChatValue $r 'readOnly' $false)
        # The real Grand Orchestrator session is the local root, not a sub-chat row.
        if (-not $readOnly -and [string]$r.title -eq 'Grand Orchestrator' -and $name -ne 'grandplan') { $name = 'grandplan' }
        if ([string]::IsNullOrWhiteSpace($name) -or $seen.ContainsKey($name)) { continue }
        $seen[$name] = $true
        # A virtual row is already safe page metadata. Do not enrich it through the
        # writable thread reader (whose name contract is stricter than its lab id).
        if ($readOnly) { $infos += $r; continue }
        $infos += (New-OrchThreadRowInfo -Root $Root -Name $name -Row $r)
    }
    if (-not $seen.ContainsKey('grandplan')) {
        $infos = @((New-OrchThreadRowInfo -Root $Root -Name 'grandplan' -Row $null)) + $infos
    }
    # The DeepSeek lab rows are part of the same left tree and the same right agents list.
    # Merge them once, then resolve every provider through the shared status resolver.
    $deep = [pscustomobject]@{ infos = @($infos); omitted = 0; total = 0 }
    if (Test-Path function:Add-OrchChatDeepSeekInfos) {
        try { $deep = Add-OrchChatDeepSeekInfos -Root $Root -Infos $infos } catch { $deep = [pscustomobject]@{ infos = @($infos); omitted = 0; total = 0 } }
    }
    $infos = @(Resolve-OrchChatRows -Root $Root -Rows @($deep.infos) -Context $statusContext)
    $allRowsForPage = @($infos)
    $sidebar = @(New-OrchThreadSidebar -Root $Root -Infos $infos -SkipDeepMerge -DeepOmitted ([int]$deep.omitted) -DeepTotal ([int]$deep.total) -StatusContext $statusContext)
    # One store snapshot for the info and orch sections. A caller that already read the
    # store passes both; otherwise this is one read instead of two identical reads.
    if (-not $PSBoundParameters.ContainsKey('State')) {
        $State = $null
        try {
            if ($null -ne $Store) { $State = ConvertTo-OrchState -Events $Store.Events -Health $Store.Health }
            else { $State = (Get-OrchReadState $Root).State }
        } catch { $State = $null }
    }
    $board = @(New-OrchThreadBoard $infos)
    $info = New-OrchThreadInfo -Root $Root -Infos $infos -State $State
    $orch = New-OrchThreadOrchInfo -Root $Root -Mode $mode -Rows $allRowsForPage -NowUtc $NowUtc -State $State
    $summaries = Get-OrchChatSummaryPageMap -Root $Root
    $topics = $null
    if (Test-Path function:Get-OrchChatTopicsPageMap) {
        try { $topics = Get-OrchChatTopicsPageMap -Root $Root -Rows $allRowsForPage } catch { $topics = $null }
    }
    $orchestrator = $null
    try { $orchestrator = Get-OrchOrchestratorCatalog -Root $Root -NowUtc $NowUtc } catch { $orchestrator = $null }
    $deepOmitted = 0
    if ($sidebar.Count -gt 0 -and $sidebar[0].Contains('deepSeekOmitted')) { $deepOmitted = [int]$sidebar[0]['deepSeekOmitted'] }
    # Codex detail is embedded once; a server reload can still merge /api/thread. The
    # Grand Orchestrator feed is always embedded (bounded) so the pinned root shows its
    # progress in the static page and the first served render without a fetch.
    $threads = [ordered]@{}
    try { $threads['grandplan'] = @(Read-OrchThreadMessagesTail -Root $Root -Name 'grandplan' -Last 40) } catch { $threads['grandplan'] = @() }
    foreach ($i in @($infos)) {
        if ([string]$i.name -eq 'grandplan') { continue }
        if ([string]::IsNullOrWhiteSpace([string](Get-OrchChatValue $i 'address' ''))) { continue }
        $threads[[string]$i.name] = @((Get-OrchChatValue $i 'messages' @()))
    }
    return [ordered]@{
        generatedUtc = (New-OrchThreadUtc); serverMode = [bool]$ServerMode; mode = $mode
        root = $Root; chatsError = $chatsError; codexError = $codexError
        sidebar = @($sidebar); board = @($board); info = $info; orch = $orch; summaries = $summaries
        topics = $topics; deepSeekOmitted = $deepOmitted; threads = $threads; orchestrator = $orchestrator
    }
}
