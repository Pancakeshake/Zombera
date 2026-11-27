# OrchThreadGrandPlan.ps1 - the Grand Orchestrator thread: file/event updates and its turns.
# Windows PowerShell 5.1 only. Updates are file/event reads; only a user message starts an AI call.

if (-not (Test-Path function:Invoke-OrchThreadClaimedDispatch)) { . (Join-Path $PSScriptRoot 'OrchDispatchJournal.ps1') }

if (-not (Test-Path function:Add-OrchThreadMessage)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Invoke-OrchThreadActions)) { . (Join-Path $PSScriptRoot 'OrchThreadActions.ps1') }
if (-not (Test-Path function:Add-OrchThreadDelegations)) { . (Join-Path $PSScriptRoot 'OrchThreadsDelegations.ps1') }
if (-not (Test-Path function:Add-OrchGrandPlanFeed)) { . (Join-Path $PSScriptRoot 'OrchGrandPlanFeed.ps1') }
if (-not (Test-Path function:Get-OrchGrandPlanDesktopFeedCandidates)) { . (Join-Path $PSScriptRoot 'OrchGrandPlanDesktopFeed.ps1') }

function Get-OrchGrandPlanCursorPath {
    param([string] $Root)
    return (Join-Path (Get-OrchThreadDir $Root 'grandplan') 'cursor.json')
}

function Read-OrchGrandPlanCursor {
    param([string] $Root)
    $path = Get-OrchGrandPlanCursorPath $Root
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]@{ lastEventSeq = 0; feed = [pscustomobject]@{} } }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        $seq = 0
        if ($null -ne $obj.PSObject.Properties['lastEventSeq']) { $null = [int]::TryParse([string]$obj.lastEventSeq, [ref]$seq) }
        $feed = [pscustomobject]@{}
        if ($null -ne $obj.PSObject.Properties['feed'] -and $null -ne $obj.feed) { $feed = $obj.feed }
        $inputs = ''
        if ($null -ne $obj.PSObject.Properties['inputs']) { $inputs = [string]$obj.inputs }
        return [pscustomobject]@{ lastEventSeq = $seq; feed = $feed; inputs = $inputs }
    } catch { return [pscustomobject]@{ lastEventSeq = 0; feed = [pscustomobject]@{}; inputs = '' } }
}

function Write-OrchGrandPlanCursor {
    param([string] $Root, [int] $LastEventSeq, $Feed = $null, [string] $Inputs = '')
    $dir = Get-OrchThreadDir $Root 'grandplan'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $record = [ordered]@{ lastEventSeq = $LastEventSeq; updatedUtc = (New-OrchThreadUtc); feed = $(if ($null -ne $Feed) { $Feed } else { [ordered]@{} }); inputs = [string]$Inputs }
    Write-OrchTextAtomic -Path (Get-OrchGrandPlanCursorPath $Root) -Text ((ConvertTo-Json -InputObject $record -Depth 6) + "`n")
}

function Get-OrchGrandPlanContentHash {
    param([string] $Path, [switch] $DropUpdatedUtc)
    if (-not [IO.File]::Exists($Path)) { return 'missing' }
    try { $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } catch { return 'unreadable' }
    # The chat cache is rewritten every pass with a new updatedUtc; every other byte is stable.
    if ($DropUpdatedUtc) { $text = [regex]::Replace($text, '"updatedUtc"\s*:\s*"[^"]*"', '') }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text)))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

# The identity of every file/row source the update reads. Equal means the same pass would
# add nothing, so a refresh pass can return before the 3 MB thread and 4 MB row cache parse.
function Get-OrchGrandPlanInputs {
    param([string] $Root, [int] $LastEventSeq)
    $parts = New-Object 'System.Collections.Generic.List[string]'
    $parts.Add('gp-inputs-v1')
    $parts.Add('seq:' + [string]$LastEventSeq)
    $threads = Get-OrchThreadsRoot $Root
    $threadFiles = @()
    if ([IO.Directory]::Exists($threads)) {
        $threadFiles = @([IO.Directory]::GetFiles($threads, 'thread.jsonl', [IO.SearchOption]::AllDirectories) | Sort-Object)
    }
    foreach ($path in $threadFiles) {
        $info = [IO.FileInfo]$path
        $parts.Add('thread:' + $path.ToLowerInvariant() + ':' + [string]$info.Length + ':' + [string]$info.LastWriteTimeUtc.Ticks)
    }
    $events = Join-Path $Root 'events.jsonl'
    if ([IO.File]::Exists($events)) {
        $info = [IO.FileInfo]$events
        $parts.Add('events:' + [string]$info.Length + ':' + [string]$info.LastWriteTimeUtc.Ticks)
    } else { $parts.Add('events:missing') }
    # These files are rewritten with identical content on quiet passes, so compare content.
    # shortcut: desktop rows reach the cache through the page pass, so a new external
    # message can wait one pass; upgrade to a row-source stamp if that lag matters.
    foreach ($name in @('fleet\state.json', 'threads\delegation-cursor.json', 'usage\chats-cache.json', 'usage\codex-chats-cache.json')) {
        $path = Join-Path $Root $name
        $parts.Add('file:' + $name + ':' + (Get-OrchGrandPlanContentHash -Path $path -DropUpdatedUtc:($name -eq 'usage\chats-cache.json')))
    }
    $bridge = Get-OrchThreadBridgeRoot $Root
    # shortcut: bridge run files are write-once, so a run directory's mtime stands for its
    # task/summary/provider; upgrade if a run file is ever rewritten in place.
    foreach ($base in @($bridge, (Join-Path $bridge 'runs'))) {
        if (-not [IO.Directory]::Exists($base)) { continue }
        foreach ($dir in @([IO.Directory]::GetDirectories($base) | Sort-Object)) {
            if ([IO.Path]::GetFileName($dir) -notmatch '^\d{8}-\d{6}-\d+$') { continue }
            $parts.Add('bridge:' + $dir.ToLowerInvariant() + ':' + [string][IO.Directory]::GetLastWriteTimeUtc($dir).Ticks)
        }
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($parts -join "`n"))))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

# Every source id, not the newest 500: the read parses the whole file either way, and a
# missing id costs one more full read per old bridge run (897 reads, 30 minutes a pass).
function Get-OrchGrandPlanSourceSet {
    param([string] $Root)
    $set = @{}
    foreach ($m in @(Read-OrchThreadMessages -Root $Root -Name 'grandplan')) {
        $sid = [string]$m.sourceId
        if (-not [string]::IsNullOrWhiteSpace($sid)) { $set[$sid] = $true }
    }
    return $set
}

function Get-OrchGrandPlanEventText {
    param($Evt)
    $cmd = [string]$Evt.cmd
    switch ($cmd) {
        'queue.book' { return ('queue: booked ' + [string]$Evt.id + ' owner=' + [string]$Evt.owner) }
        'queue.go' { return ('queue: ' + [string]$Evt.id + ' is holding the slot') }
        'queue.release' { return ('queue: ' + [string]$Evt.id + ' released ' + [string]$Evt.result) }
        'queue.cancel' { return ('queue: ' + [string]$Evt.id + ' cancelled') }
        'hold.set' { return ('hold: ' + [string]$Evt.name + ' set (' + [string]$Evt.reason + ')') }
        'hold.clear' { return ('hold: ' + [string]$Evt.name + ' cleared') }
        'decide.add' { return ('decision: ' + [string]$Evt.question) }
        'decide.answer' { return ('decision: ' + [string]$Evt.id + ' answered by ' + [string]$Evt.actor) }
        'decide.withdraw' { return ('decision: ' + [string]$Evt.id + ' closed by ' + [string]$Evt.actor) }
        default { return ('event: ' + $cmd) }
    }
}

# Scan thread replies, fleet finished records and queue/hold/decision events since the
# cursor. One system line per source, deduped by sourceId so a re-scan posts nothing.
function Update-OrchGrandPlanThread {
    param([string] $Root, [switch] $SkipUnchanged)
    $result = [ordered]@{ feed = 0; desktopFeed = 0; threadReplies = 0; fleet = 0; events = 0; delegations = 0; lastEventSeq = 0 }
    $cursor = Read-OrchGrandPlanCursor $Root
    # Opt-in for the refresh loops: an unchanged source set can add nothing, so skip the
    # full parse. Rows/caches are still built by the page pass just before this one.
    if ($SkipUnchanged -and -not [string]::IsNullOrWhiteSpace([string]$cursor.inputs)) {
        $current = ''
        try { $current = Get-OrchGrandPlanInputs -Root $Root -LastEventSeq ([int]$cursor.lastEventSeq) } catch { $current = '' }
        if ([string]::IsNullOrWhiteSpace($current) -eq $false -and $current -eq [string]$cursor.inputs) {
            $result.skipped = $true
            $result.lastEventSeq = [int]$cursor.lastEventSeq
            return $result
        }
    }
    $seen = Get-OrchGrandPlanSourceSet $Root
    $rows = @(Get-OrchThreadRows $Root)
    $base = Get-OrchThreadsRoot $Root
    $feed = $null
    if ([IO.Directory]::Exists($base)) {
        $feed = Get-OrchGrandPlanFeedCandidates -Root $Root -Rows $rows -Cursor $cursor
        $result.feed = [int](Add-OrchGrandPlanFeed -Root $Root -Candidates @($feed.Candidates))
        $result.threadReplies = [int]$result.feed
    }
    # Desktop rows are already normalized by Get-OrchThreadRows; the adapter consumes
    # row.messages/media and never rescans rollouts. This runs outside the threads-dir
    # guard because a desktop-only state may have no local thread directory. On adapter
    # failure preserve the existing desktop namespace and last-good feed; do not persist
    # an empty/reset cursor.
    $desktopFeed = $null
    try { $desktopFeed = Get-OrchGrandPlanDesktopFeedCandidates -Root $Root -Rows $rows -Cursor $cursor } catch { $result.desktopFeedError = [string]$_.Exception.Message }
    if ($null -ne $desktopFeed) {
        $desktopAdded = [int](Add-OrchGrandPlanFeed -Root $Root -Candidates @($desktopFeed.Candidates))
        $result.desktopFeed = $desktopAdded
        $result.feed = [int]$result.feed + $desktopAdded
    }
    $fleetPath = Join-Path $Root 'fleet\state.json'
    if ([IO.File]::Exists($fleetPath)) {
        try { $fleet = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($fleetPath, [Text.Encoding]::UTF8)) -ErrorAction Stop }
        catch { $fleet = $null }
        if ($null -ne $fleet) {
            foreach ($job in @($fleet.jobs)) {
                if ([string]$job.state -ne 'finished') { continue }
                $runDir = [string]$job.runDir
                $key = [string]$job.id + ':' + $runDir
                if ([string]::IsNullOrWhiteSpace($runDir)) { $key = [string]$job.id + ':' + [string]$job.finishedUtc }
                $sid = 'fleet:' + $key
                if ($seen.ContainsKey($sid)) { continue }
                $text = ([string]$job.area + ': fleet finished result=' + [string]$job.result + ' run=' + $runDir)
                $snippet = Get-OrchThreadSnippet $text 200
                $added = Add-OrchThreadSystem -Root $Root -Name 'grandplan' -Text $snippet -SourceId $sid -Ref ([string]$job.area)
                if ([bool]$added.Added) { $seen[$sid] = $true; $result.fleet++ }
            }
        }
    }
    $events = @()
    try { $events = @((Read-OrchStore $Root).Events) } catch { $events = @() }
    $wanted = @('queue.book', 'queue.go', 'queue.release', 'queue.cancel', 'hold.set', 'hold.clear', 'decide.add', 'decide.answer', 'decide.withdraw')
    $maxSeq = [int]$cursor.lastEventSeq
    foreach ($evt in @($events)) {
        $seq = [int]$evt.seq
        if ($seq -gt $maxSeq) { $maxSeq = $seq }
        if ($seq -le [int]$cursor.lastEventSeq) { continue }
        if ([string]$evt.cmd -notin $wanted) { continue }
        $sid = 'event:' + [string]$seq
        if ($seen.ContainsKey($sid)) { continue }
        $text = Get-OrchGrandPlanEventText $evt
        $snippet = Get-OrchThreadSnippet $text 200
        $added = Add-OrchThreadSystem -Root $Root -Name 'grandplan' -Text $snippet -SourceId $sid
        if ([bool]$added.Added) { $seen[$sid] = $true; $result.events++ }
    }
    $result.lastEventSeq = $maxSeq
    try { $result.delegations = [int](Add-OrchThreadDelegations -Root $Root -Events $events -Rows $rows -Seen $seen) } catch { $result.delegations = 0 }
    $feedCursor = @{}
    if ($null -ne $cursor -and $null -ne $cursor.PSObject.Properties['feed'] -and $null -ne $cursor.feed) {
        foreach ($p in @($cursor.feed.PSObject.Properties)) { $feedCursor[[string]$p.Name] = [string]$p.Value }
    }
    if ($null -ne $feed -and $null -ne $feed.Cursor) {
        $localFeedCursor = Copy-OrchGrandPlanDesktopMap $feed.Cursor
        foreach ($key in @($localFeedCursor.Keys)) { $feedCursor[[string]$key] = [string]$localFeedCursor[$key] }
    }
    if ($null -ne $desktopFeed -and $null -ne $desktopFeed.DesktopCursor) {
        try { $feedCursor = Merge-OrchGrandPlanDesktopFeedCursor -FeedCursor $feedCursor -DesktopCursor $desktopFeed.DesktopCursor } catch { }
    }
    $inputs = ''
    try { $inputs = Get-OrchGrandPlanInputs -Root $Root -LastEventSeq $maxSeq } catch { $inputs = '' }
    try { Write-OrchGrandPlanCursor $Root $maxSeq $feedCursor $inputs } catch { }
    return $result
}

function Get-OrchGrandPlanLab {
    param([string] $Root)
    if (Test-OrchUnderTestState $Root) { return (Join-Path $Root 'threads-labs\grandplan') }
    return 'A:\ZomberaTemp\threads\grandplan'
}

if (-not (Test-Path function:New-OrchGrandPlanSourceSnapshot)) {
    . (Join-Path $PSScriptRoot 'OrchThreadGrandPlanLabSnapshot.ps1')
}

function Get-OrchThreadStatusText {
    param([string] $Root)
    if (Test-Path function:Invoke-OrchStatus) {
        try { return [string](Invoke-OrchStatus $Root).Text } catch { }
    }
    try {
        $store = Read-OrchStore $Root
        $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
        return [string](Get-OrchStatusText -State $state -Events $store.Events -Health $store.Health)
    } catch { return 'status unavailable: ' + $_.Exception.Message }
}

function Get-OrchGrandPlanDecisionText {
    param($State)
    $decisionLines = @()
    if ($null -ne $State) {
        foreach ($d in @($State.decisions | Where-Object { [string]$_.state -eq 'open' })) {
            $decisionLines += ('- ' + [string]$d.id + ': ' + [string]$d.question)
        }
    }
    if ($decisionLines.Count -eq 0) { $decisionLines = @('(none)') }
    return ($decisionLines -join "`r`n")
}

function New-OrchGrandPlanTurnTask {
    param([string] $Root, [string] $Text)
    $dir = Get-OrchThreadDir $Root 'grandplan'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $rules = Get-OrchThreadRulesText
    $indexPath = Join-Path (Get-OrchThreadHandoffRoot $Root) 'INDEX.md'
    $indexText = ''
    if ([IO.File]::Exists($indexPath)) { $indexText = [IO.File]::ReadAllText($indexPath, [Text.Encoding]::UTF8) }
    $status = Get-OrchThreadStatusText $Root
    $state = $null
    try { $state = (Get-OrchReadState $Root).State } catch { $state = $null }
    $decisionText = Get-OrchGrandPlanDecisionText -State $state
    $history = @(Read-OrchThreadMessages -Root $Root -Name 'grandplan' -Last 20)
    $lab = Get-OrchGrandPlanLab $Root
    $snapshot = New-OrchGrandPlanSourceSnapshot -Root $Root -Lab $lab -IndexPath $indexPath
    $lines = @(
        '# Grand Orchestrator turn',
        ('CODE_REPO_ROOT (read-only): ' + $snapshot.repoRoot),
        ('STATE_ROOT (orchestrator state): ' + $Root),
        ('WORK_LAB (orchestrator working directory): ' + $lab),
        ('source snapshot: ' + $snapshot.root),
        ('source map: ' + $snapshot.mapPath),
        ('Codex carrier source (when this profile uses Codex): ' + $snapshot.carrierPath),
        'Orchestrator responsibility: route and review. Workers implement only in their owned labs. Treat CODE_REPO_ROOT and STATE_ROOT as read-only; WORK_LAB is context for this turn and is not the project source root.',
        '',
        '## Rules (hard)',
        $rules,
        ('Rules file in source snapshot: ' + $snapshot.rulesPath),
        '',
        '## Handoff INDEX.md',
        ('state path: ' + $indexPath),
        ('snapshot path: ' + $snapshot.indexPath),
        $(if ($snapshot.indexAvailable) { $indexText } else { '(no handoff INDEX.md exists at STATE_ROOT\handoff\INDEX.md; do not infer or fabricate it)' }),
        '',
        '## orch status',
        $status,
        '',
        '## Open decisions',
        $decisionText,
        '',
        '## Last 20 grandplan messages'
    )
    if ($history.Count -eq 0) { $lines += '(none)' } else { $lines += @(Format-OrchThreadHistory $history 2000) }
    $lines += @(
        '## User message',
        $Text,
        '',
        '## How to answer',
        '- Answer the user first, briefly.',
        '- Do at most one step of work.',
        '- Never call the editor, Blender, a commit or a hold change yourself. Book through orch instead.',
        '- End with one line: REPLY: <your short answer>',
        '- You may end with at most five actions in one JSON block of this exact shape:',
        '{"actions":[{"action":"thread-send","name":"system-name","text":"message","worker":"local|luna|sol|deepseek|antigravity"}]}',
        '- Omit worker in Auto mode; when Auto is off, choose only one checked, available worker ID.',
        '- The orchestrator selects one worker for each thread-send; workers cannot claim user consent or execute gated actions.'
    )
    if (-not (Test-Path function:Add-OrchSharedPromptPolicy)) {
        . (Join-Path $PSScriptRoot 'OrchPromptPolicies.ps1')
    }
    $policyRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
    $taskText = Add-OrchSharedPromptPolicy -Root $policyRoot -Text (($lines -join "`r`n") + "`r`n") -Role 'orchestrator'
    $n = 1
    foreach ($f in @([IO.Directory]::GetFiles($dir, 'turn-*.md'))) {
        $b = [IO.Path]::GetFileNameWithoutExtension($f)
        $parsed = 0
        if ($b -match '^turn-(\d+)$' -and [int]::TryParse($Matches[1], [ref]$parsed) -and $parsed -ge $n) { $n = $parsed + 1 }
    }
    $path = Join-Path $dir ('turn-' + [string]$n + '.md')
    Write-OrchTextAtomic -Path $path -Text $taskText
    return [pscustomobject]@{ Path = $path; Text = $taskText; Lab = $lab; IndexPath = $indexPath; Rules = $rules; Snapshot = $snapshot.root; SourceMap = $snapshot.mapPath }
}

function Get-OrchThreadBrain {
    param([string] $Root)
    $path = Join-Path (Get-OrchThreadsRoot $Root) 'brain.json'
    $brain = 'claude'; $session = ''; $codexSession = ''; $antigravitySession = ''
    if ([IO.File]::Exists($path)) {
        try {
            $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['brain']) {
                $value = ([string]$obj.brain).ToLowerInvariant()
                if ($value -in @('claude', 'deepseek', 'codex', 'antigravity')) { $brain = $value }
            }
            if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['claudeSession']) { $session = [string]$obj.claudeSession }
            if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['codexSession']) { $codexSession = [string]$obj.codexSession }
            if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['antigravitySession']) { $antigravitySession = [string]$obj.antigravitySession }
        } catch { }
    }
    return [pscustomobject]@{ brain = $brain; claudeSession = $session; codexSession = $codexSession; antigravitySession = $antigravitySession }
}

function Set-OrchThreadProviderSession {
    param([string] $Root, [string] $Provider, [string] $SessionId)
    if ([string]::IsNullOrWhiteSpace($SessionId)) { return }
    $brain = Get-OrchThreadBrain $Root; $dir = Get-OrchThreadsRoot $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $record = [ordered]@{ brain = [string]$brain.brain; claudeSession = $(if ($Provider -eq 'claude') { [string]$SessionId } else { [string]$brain.claudeSession }) }
    $codexVal = $(if ($Provider -eq 'codex') { [string]$SessionId } else { [string]$brain.codexSession })
    $agyVal = $(if ($Provider -eq 'antigravity') { [string]$SessionId } else { [string]$brain.antigravitySession })
    if (-not [string]::IsNullOrWhiteSpace($codexVal)) { $record['codexSession'] = $codexVal }
    if (-not [string]::IsNullOrWhiteSpace($agyVal)) { $record['antigravitySession'] = $agyVal }
    Write-OrchTextAtomic -Path (Join-Path $dir 'brain.json') -Text ((ConvertTo-Json -InputObject $record -Depth 4) + "`n")
}

function Set-OrchThreadBrain {
    param([string] $Root, [string] $Brain, [string] $Session = '', [string] $CodexSession = '', [string] $AntigravitySession = '')
    $value = ([string]$Brain).ToLowerInvariant()
    if ($value -notin @('claude', 'deepseek', 'codex', 'antigravity')) { Throw-Orch 3 'chat: -Brain must be claude|deepseek|codex|antigravity' }
    $current = Get-OrchThreadBrain $Root
    if ([string]::IsNullOrWhiteSpace($Session)) { $Session = [string]$current.claudeSession }
    if ([string]::IsNullOrWhiteSpace($CodexSession)) { $CodexSession = [string]$current.codexSession }
    if ([string]::IsNullOrWhiteSpace($AntigravitySession)) { $AntigravitySession = [string]$current.antigravitySession }
    $dir = Get-OrchThreadsRoot $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $record = [ordered]@{ brain = $value; claudeSession = [string]$Session; codexSession = [string]$CodexSession; antigravitySession = [string]$AntigravitySession }
    Write-OrchTextAtomic -Path (Join-Path $dir 'brain.json') -Text ((ConvertTo-Json -InputObject $record -Depth 4) + "`n")
    $line = 'brain: ' + $value
    if (-not [string]::IsNullOrWhiteSpace($Session)) { $line += ' claudeSession=' + $Session }
    if (-not [string]::IsNullOrWhiteSpace($CodexSession)) { $line += ' codexSession=' + $CodexSession }
    if (-not [string]::IsNullOrWhiteSpace($AntigravitySession)) { $line += ' antigravitySession=' + $AntigravitySession }
    $null = Add-OrchThreadSystem -Root $Root -Name 'grandplan' -Text $line -SourceId ('brain:' + (New-OrchThreadUtc))
    return [pscustomobject]@{ brain = $value; claudeSession = [string]$Session; codexSession = [string]$CodexSession; antigravitySession = [string]$AntigravitySession }
}

# Pick Codex/Antigravity only for an explicit route (or configured brain),
# Claude only when the brain says so, the route is enabled, a session is known and that
# session is not mid-turn. Everything else is a DeepSeek turn with a reason.
function Resolve-OrchGrandPlanCarrier {
    param([string] $Root, [string] $Route = 'auto')
    $brain = Get-OrchThreadBrain $Root
    $routeValue = ([string]$Route).ToLowerInvariant()
    if ([string]::IsNullOrWhiteSpace($routeValue)) { $routeValue = 'auto' }
    if ($routeValue -eq 'codex' -or ($routeValue -eq 'auto' -and $brain.brain -eq 'codex')) { return [pscustomobject]@{ carrier = 'codex'; reason = $(if ($routeValue -eq 'codex') { 'route=codex' } else { 'brain=codex' }); brain = $brain; session = [string]$brain.codexSession } }
    if ($routeValue -eq 'antigravity' -or ($routeValue -eq 'auto' -and $brain.brain -eq 'antigravity')) { return [pscustomobject]@{ carrier = 'antigravity'; reason = $(if ($routeValue -eq 'antigravity') { 'route=antigravity' } else { 'brain=antigravity' }); brain = $brain; session = [string]$brain.antigravitySession } }
    if ($routeValue -eq 'deepseek') { return [pscustomobject]@{ carrier = 'deepseek'; reason = 'route=deepseek'; brain = $brain } }
    if ($routeValue -eq 'auto' -and $brain.brain -eq 'deepseek') {
        return [pscustomobject]@{ carrier = 'deepseek'; reason = 'brain=deepseek'; brain = $brain }
    }
    if (-not (Get-OrchThreadClaudeEnabled $Root)) {
        if ($routeValue -eq 'claude') { return [pscustomobject]@{ carrier = 'claude'; reason = 'route=claude'; brain = $brain } }
        return [pscustomobject]@{ carrier = 'deepseek'; reason = 'claude route disabled'; brain = $brain }
    }
    $session = [string]$brain.claudeSession
    if ([string]::IsNullOrWhiteSpace($session)) {
        $row = Get-OrchThreadRow $Root 'grandplan'
        if ($null -ne $row) { $session = [string]$row.cliSessionId }
    }
    if ([string]::IsNullOrWhiteSpace($session)) {
        return [pscustomobject]@{ carrier = 'deepseek'; reason = 'no claude session'; brain = $brain }
    }
    $working = $false
    foreach ($candidate in @(Get-OrchThreadRows $Root)) {
        if ([string]$candidate.cliSessionId -eq $session -and [string]$candidate.state -eq 'working') { $working = $true; break }
    }
    if ($working) {
        if ($routeValue -eq 'claude') { return [pscustomobject]@{ carrier = 'claude'; reason = 'claude session working'; brain = $brain; session = $session } }
        return [pscustomobject]@{ carrier = 'deepseek'; reason = 'claude session working'; brain = $brain }
    }
    $reason = 'brain=claude'
    if ($routeValue -eq 'claude') { $reason = 'route=claude' }
    return [pscustomobject]@{ carrier = 'claude'; reason = $reason; brain = $brain; session = $session }
}

function Start-OrchThreadGrandPlanTurn {
    param([string] $Root, [string] $Name, [string] $Text, [string] $MessageId, [string] $Route = 'auto',
        [string] $RequestedProfile = '', [string] $ProfileId = '', [string] $RoutingReason = '',
        [bool] $WorkerAuto = $true, [string[]] $Workers = @('local','luna','sol','deepseek','antigravity'), $Attachments = @(), [string] $PromptDraft = '')
    if (-not [string]::IsNullOrWhiteSpace($ProfileId)) {
        if (-not (Test-Path function:Start-OrchThreadGrandPlanProfileTurn)) { . (Join-Path $PSScriptRoot 'OrchThreadGrandPlanProfiles.ps1') }
        return (Start-OrchThreadGrandPlanProfileTurn -Root $Root -Name $Name -Text $Text -MessageId $MessageId `
            -RequestedProfile $RequestedProfile -ProfileId $ProfileId -RoutingReason $RoutingReason `
            -WorkerAuto $WorkerAuto -Workers $Workers -Attachments $Attachments -PromptDraft $PromptDraft)
    }
    $grandIntent = [ordered]@{
        kind='thread-grandplan'; name=$Name; messageId=$MessageId; textHash=(Get-OrchDispatchTextHash $Text)
        requestedRoute=$Route; requestedProfile=$RequestedProfile
        attachmentIds=@($Attachments | ForEach-Object { [string]$_.id })
    }
    $grandIntentHash = Get-OrchDispatchIntentHash $grandIntent
    if (Test-OrchDispatchJobId $MessageId) {
        $preState = Get-OrchDispatchReplayStatus -Root $Root -JobId $MessageId -IntentHash $grandIntentHash -Name $Name -MessageId $MessageId
        if ($preState -notin @('none','prepared','not-started')) {
            if ($preState -eq 'dispatching') {
                $null = Set-OrchDispatchOutcome -Root $Root -JobId $MessageId -State 'unknown' -Reason 'dispatch claim had no verified provider identity after interruption'
            }
            $frozen = Get-OrchDispatchPendingRecord -Root $Root -Name $Name -MessageId $MessageId
            $frozenJournal = Get-OrchDispatchJobStatus -Root $Root -JobId $MessageId
            $frozenProvider = if ($null -ne $frozen) { [string]$frozen.provider } else { [string]$frozenJournal.record.provider }
            $frozenPid = if ($null -ne $frozen) { [int]$frozen.pid } else { 0 }
            if ($preState -eq 'running') { return [pscustomobject]@{ ok=$true; id=$MessageId; status='sent'; note='already dispatched; reusing the frozen job state'; pid=$frozenPid; carrier=$frozenProvider; provider=$frozenProvider } }
            if ($preState -eq 'completed') { return [pscustomobject]@{ ok=$true; id=$MessageId; status='completed'; note='already completed; no second launch'; pid=$frozenPid; carrier=$frozenProvider; provider=$frozenProvider } }
            $stableState = if ($preState -in @('dispatching','invalid','legacy-pending')) { 'unknown' } else { $preState }
            return [pscustomobject]@{ ok=$false; id=$MessageId; status=$stableState; note=('frozen dispatch state: ' + $stableState + '; no second launch'); pid=$frozenPid; carrier=$frozenProvider; provider=$frozenProvider }
        }
    }
    $state = $null
    try { $state = (Get-OrchReadState $Root).State } catch { $state = $null }
    if ($null -ne $state -and (Test-OrchHoldSet $state 'bridge-launch')) {
        $reason = ''
        foreach ($h in @($state.holds)) { if ([string]$h.name -ceq 'bridge-launch') { $reason = [string]$h.reason } }
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('held: bridge-launch (' + $reason + ')') -SourceId ('held:' + $MessageId)
        return [pscustomobject]@{ ok = $true; id = $MessageId; status = 'held'; note = ('held: bridge-launch (' + $reason + ')') }
    }
    $carrier = Resolve-OrchGrandPlanCarrier -Root $Root -Route $Route
    $task = New-OrchGrandPlanTurnTask -Root $Root -Text $Text
    $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('carrier: ' + $carrier.carrier + ' (' + $carrier.reason + ')') `
        -SourceId ('carrier:' + $MessageId)
    if ($carrier.carrier -eq 'claude') {
        $rows = @(Get-OrchThreadRows $Root)
        $sent = Send-OrchThreadToClaude -Root $Root -Name $Name -Text $Text -MessageId $MessageId `
            -Rows $rows -ForceSessionId ([string]$carrier.session) -AllowMissingRow -ExtraContext $task.Text
        if ([string]$sent.status -ne 'sent') {
            $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('answered: ' + [string]$sent.status + ' (' + [string]$sent.note + ')') `
                -SourceId ('answered:' + $MessageId)
            return $sent
        }
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('answered: claude (' + $carrier.reason + ')') `
            -SourceId ('answered:' + $MessageId)
        try {
            $block = Get-OrchThreadActionBlock ([string]$sent.reply)
            if ($block.ok -and @($block.actions).Count -gt 0) {
                $null = Invoke-OrchThreadActions -Root $Root -Actions $block.actions -SourceId ('gpclaude:' + $MessageId)
            }
        } catch { }
        return $sent
    }
    $provider = [string]$carrier.carrier
    $sessionId = [string]$carrier.session
    if ($provider -eq 'codex' -and -not (Test-Path function:Invoke-OrchThreadCodex)) { . (Join-Path $PSScriptRoot 'OrchThreadsCodex.ps1') }
    if ($provider -eq 'antigravity' -and -not (Test-Path function:Invoke-OrchThreadAgy)) { . (Join-Path $PSScriptRoot 'OrchThreadsAgy.ps1') }
    $pending = [ordered]@{
        messageId = $MessageId; name = $Name; text = $Text; taskFile = $task.Path; lab = $task.Lab
        pid = 0; stdoutPath = ''; stderrPath = ''; startedUtc = (New-OrchThreadUtc); route = $provider
        provider = $provider; sessionId = $sessionId; grandplan = $true; state = 'prepared'
    }
    $launchAction = {
        if ($provider -eq 'codex') { return (Invoke-OrchThreadCodex -Root $Root -Name $Name -TaskFile $task.Path -Lab $task.Lab -TimeoutSec 3600 -MessageId $MessageId -SessionId $sessionId -Tier 'design') }
        if ($provider -eq 'antigravity') { return (Invoke-OrchThreadAgy -Root $Root -Name $Name -TaskFile $task.Path -Lab $task.Lab -TimeoutSec 3600 -MessageId $MessageId -SessionId $sessionId -Tier 'design') }
        return (Invoke-OrchThreadDeepSeek -Root $Root -Name $Name -TaskFile $task.Path -Lab $task.Lab -TimeoutSec 3600 -MessageId $MessageId)
    }.GetNewClosure()
    $outcome = $null
    try {
        $outcome = Invoke-OrchThreadClaimedDispatch -Root $Root -JobId $MessageId -Kind 'thread-grandplan' -Name $Name `
            -MessageId $MessageId -Provider $provider -Intent $grandIntent -Launch $launchAction -Pending $pending -Completion 'async'
    } catch {
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('failed: ' + $_.Exception.Message) -SourceId ('launch-failed:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'failed'; note = $_.Exception.Message; task = $task.Path }
    }
    if (-not [bool]$outcome.Allowed) {
        $state = [string]$outcome.State
        if ($state -notin @('running', 'completed')) {
            $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ($state + ': ' + [string]$outcome.Reason) `
                -SourceId ('run-' + $state + ':' + $MessageId)
        }
        if ($state -in @('running', 'completed')) {
            $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('started: ' + $provider + ' (' + $carrier.reason + ')') `
                -SourceId ('started:' + $MessageId)
            return [pscustomobject]@{ ok = $true; id = $MessageId; status = 'sent'; note = ('already dispatched: ' + [string]$outcome.Reason); task = $task.Path; pid = 0; carrier = $provider; provider = $provider; sessionId = $sessionId }
        }
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = $state; note = [string]$outcome.Reason; task = $task.Path; carrier = $provider; provider = $provider; sessionId = $sessionId }
    }
    $launch = $outcome.Result
    $pidValue = 0
    if ($null -ne $launch -and $null -ne $launch.PSObject.Properties['pid']) { $pidValue = [int]$launch.pid }
    $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('started: ' + $provider + ' (' + $carrier.reason + ')') `
        -SourceId ('started:' + $MessageId)
    return [pscustomobject]@{ ok = $true; id = $MessageId; status = 'sent'; note = ('started turn=' + $task.Path); task = $task.Path; pid = $pidValue; carrier = $provider; provider = $provider; sessionId = $sessionId }
}

if (-not (Test-Path function:Start-OrchThreadGrandPlanProfileTurn)) { . (Join-Path $PSScriptRoot 'OrchThreadGrandPlanProfiles.ps1') }

. (Join-Path $PSScriptRoot 'OrchThreadGrandPlanReply.ps1')
