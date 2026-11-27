# OrchThreads.ps1 - the append-only per-system thread store and the public send entry.
# Windows PowerShell 5.1 only. Partials keep every file under 500 lines; the Turn,
# Claude and collection helpers are dot-sourced at the bottom after the store exists.


if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Invoke-OrchMutation)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }
if (-not (Test-Path function:Get-OrchMode)) { . (Join-Path $PSScriptRoot 'OrchMode.ps1') }

$script:OrchThreadNamePattern = '^[a-z0-9][a-z0-9-]{0,39}$'
$script:OrchThreadMaxText = 12000
$script:OrchThreadReplyMax = 4000
$script:OrchThreadClipped = 1500
$script:OrchThreadTailCache = @{}
$script:OrchThreadMessagesCache = @{}

function Get-OrchThreadsRoot {
    param([string] $Root)
    return (Join-Path $Root 'threads')
}

function Assert-OrchThreadName {
    param([string] $Name)
    if ([string]::IsNullOrWhiteSpace($Name) -or $Name -notmatch $script:OrchThreadNamePattern) {
        Throw-Orch 3 "chat: name must be [a-z0-9-]{1,40}: '$Name'"
    }
    return $Name
}

function Get-OrchThreadDir {
    param([string] $Root, [string] $Name)
    Assert-OrchThreadName $Name | Out-Null
    return (Join-Path (Get-OrchThreadsRoot $Root) $Name)
}

function Get-OrchThreadPath {
    param([string] $Root, [string] $Name)
    return (Join-Path (Get-OrchThreadDir $Root $Name) 'thread.jsonl')
}

function New-OrchThreadId {
    return [guid]::NewGuid().ToString()
}

function New-OrchThreadUtc {
    return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

# One named mutex per thread file. Cross-process append/dedupe is the point.
function Enter-OrchThreadMutex {
    param([string] $Path)
    $sha = [Security.Cryptography.SHA1]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Path.ToLowerInvariant())) }
    finally { $sha.Dispose() }
    $name = 'Local\OrchThread_' + ([BitConverter]::ToString($bytes)).Replace('-', '')
    $mutex = New-Object System.Threading.Mutex -ArgumentList @($false, $name)
    try {
        $got = $mutex.WaitOne(15000)
    } catch [System.Threading.AbandonedMutexException] {
        $got = $true
    }
    if (-not $got) {
        $mutex.Dispose()
        Throw-Orch 4 "chat: thread is busy: $Path"
    }
    return $mutex
}

function Exit-OrchThreadMutex {
    param($Mutex)
    if ($null -eq $Mutex) { return }
    try { $null = $Mutex.ReleaseMutex() } catch { }
    try { $Mutex.Dispose() } catch { }
}

function Read-OrchThreadMessages {
    param([string] $Root, [string] $Name, [int] $Last = 0)
    $path = Get-OrchThreadPath $Root $Name
    if (-not [IO.File]::Exists($path)) { return @() }
    # Grandplan's thread.jsonl is ~3 MB and one refresh reads it three times (message count,
    # info row, page snapshot). Reuse the parse while path+length+ticks are unchanged.
    $length = [long]([IO.FileInfo]$path).Length
    $ticks = [long][IO.File]::GetLastWriteTimeUtc($path).Ticks
    $hit = $script:OrchThreadMessagesCache[$path]
    if ($null -ne $hit -and [long]$hit.Length -eq $length -and [long]$hit.Ticks -eq $ticks) {
        $list = @($hit.Messages)
    } else {
        $list = @()
        foreach ($line in @([IO.File]::ReadLines($path, [Text.Encoding]::UTF8))) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try {
                $obj = ConvertFrom-Json -InputObject $line -ErrorAction Stop
                if ($null -ne $obj) { $list += $obj }
            } catch { }
        }
        if ($script:OrchThreadMessagesCache.Count -gt 256) { $script:OrchThreadMessagesCache = @{} }
        $script:OrchThreadMessagesCache[$path] = [pscustomobject]@{ Length = $length; Ticks = $ticks; Messages = @($list) }
    }
    if ($Last -gt 0 -and $list.Count -gt $Last) {
        $from = $list.Count - $Last
        return @($list[$from..($list.Count - 1)])
    }
    return @($list)
}

function Get-OrchThreadMessageCount {
    param([string] $Root, [string] $Name)
    return @(Read-OrchThreadMessages -Root $Root -Name $Name).Count
}

# Bounded tail read for polling. Read-OrchThreadMessages parses the whole file; the feed
# and the embedded root snapshot must not do that on every refresh.
function Read-OrchThreadMessagesTail {
    param([string] $Root, [string] $Name, [int] $Last = 40, [int] $MaxBytes = 1048576)
    $path = Get-OrchThreadPath $Root $Name
    if (-not [IO.File]::Exists($path)) { return @() }
    if ($Last -le 0) { return @() }
    $fs = $null
    try {
        $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $length = [long]$fs.Length
        if ($length -le 0) { return @() }
        $ticks = [long]0
        try { $ticks = [IO.File]::GetLastWriteTimeUtc($path).Ticks } catch { }
        $cacheKey = $path.ToLowerInvariant() + '|' + [string]$Last
        $hit = $script:OrchThreadTailCache[$cacheKey]
        if ($null -ne $hit -and [long]$hit.Length -eq $length -and [long]$hit.Ticks -eq $ticks) {
            return @($hit.Messages)
        }
        $take = [Math]::Min([long]$MaxBytes, $length)
        $start = $length - $take
        $null = $fs.Seek($start, [IO.SeekOrigin]::Begin)
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
        $text = (New-Object Text.UTF8Encoding($false, $false)).GetString($bytes, 0, $read)
        if ($start -eq 0) { $text = $text.TrimStart([char]0xFEFF) }
        if ($start -gt 0) {
            $nl = $text.IndexOf([char]10)
            if ($nl -lt 0) { return @() }
            $text = $text.Substring($nl + 1)
        }
        $lines = @($text -split "`n")
        $list = @()
        for ($i = $lines.Count - 1; $i -ge 0; $i--) {
            $line = ([string]$lines[$i]).Trim()
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try {
                $obj = ConvertFrom-Json -InputObject $line -ErrorAction Stop
                if ($null -ne $obj) { $list = @($obj) + $list }
            } catch { }
            if ($list.Count -ge $Last) { break }
        }
        if ($script:OrchThreadTailCache.Count -gt 256) { $script:OrchThreadTailCache = @{} }
        $script:OrchThreadTailCache[$cacheKey] = [pscustomobject]@{ Length = $length; Ticks = $ticks; Messages = @($list) }
        return @($list)
    } catch { return @() } finally { if ($null -ne $fs) { $fs.Dispose() } }
}

function Find-OrchThreadMessage {
    param([string] $Root, [string] $Name, [string] $Id, [string] $SourceId)
    foreach ($m in @(Read-OrchThreadMessages -Root $Root -Name $Name)) {
        if (-not [string]::IsNullOrWhiteSpace($Id) -and [string]$m.id -ceq $Id) { return $m }
        if (-not [string]::IsNullOrWhiteSpace($SourceId) -and [string]$m.sourceId -ceq $SourceId) { return $m }
    }
    return $null
}

function New-OrchThreadAppendResult {
    param($Message, [bool] $Added)
    return [pscustomobject]@{
        Message = $Message; Added = $Added
        id = $Message.id; utc = $Message.utc; from = $Message.from; route = $Message.route
        text = $Message.text; runDir = $Message.runDir; sessionId = $Message.sessionId
        status = $Message.status; ref = $Message.ref; sourceId = $Message.sourceId
    }
}

# Append one message. Dedupe by id and by sourceId; an empty sourceId never dedupes.
function Add-OrchThreadMessage {
    param(
        [string] $Root, [string] $Name, [string] $From = 'system', [string] $Route = 'none',
        [string] $Text = '', [string] $RunDir = '', [string] $SessionId = '', [string] $Status = 'done',
        [string] $Ref = '', [string] $SourceId = '', [string] $Id = '', $Extra = $null,
        [int] $DedupeLast = 0
    )
    Assert-OrchThreadName $Name | Out-Null
    if ([string]::IsNullOrWhiteSpace($Id)) { $Id = New-OrchThreadId }
    if ($Text.Length -gt $script:OrchThreadMaxText) { $Text = $Text.Substring(0, $script:OrchThreadMaxText) }
    $dir = Get-OrchThreadDir $Root $Name
    $path = Join-Path $dir 'thread.jsonl'
    $mutex = Enter-OrchThreadMutex $path
    try {
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $existing = $(if ($DedupeLast -gt 0) { @(Read-OrchThreadMessagesTail -Root $Root -Name $Name -Last $DedupeLast) } else { @(Read-OrchThreadMessages -Root $Root -Name $Name) })
        if (-not [string]::IsNullOrWhiteSpace($SourceId)) {
            foreach ($m in @($existing)) {
                if ([string]$m.sourceId -ceq $SourceId) {
                    return (New-OrchThreadAppendResult $m $false)
                }
            }
        }
        foreach ($m in @($existing)) {
            if ([string]$m.id -ceq $Id) { return (New-OrchThreadAppendResult $m $false) }
        }
        $clean = [ordered]@{
            id = $Id; utc = (New-OrchThreadUtc); from = $From; route = $Route; text = $Text
            runDir = $RunDir; sessionId = $SessionId; status = $Status; ref = $Ref; sourceId = $SourceId
        }
        if ($null -ne $Extra) {
            foreach ($k in @($Extra.Keys)) { $clean[[string]$k] = $Extra[$k] }
        }
        $json = ConvertTo-Json -InputObject $clean -Compress -Depth 8
        $fs = New-Object IO.FileStream($path, [IO.FileMode]::Append, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try {
            $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($json + "`n")
            $fs.Write($bytes, 0, $bytes.Length)
            $fs.Flush($true)
        } finally { $fs.Dispose() }
        $obj = ConvertFrom-Json -InputObject $json -ErrorAction Stop
        return (New-OrchThreadAppendResult $obj $true)
    } finally { Exit-OrchThreadMutex $mutex }
}

function Get-OrchThreadSnippet {
    param([string] $Text, [int] $Max = 200)
    $t = ([string]$Text) -replace '\s+', ' '
    $t = $t.Trim()
    if ($t.Length -gt $Max) { return $t.Substring(0, $Max) }
    return $t
}

function Add-OrchThreadSystem {
    param([string] $Root, [string] $Name, [string] $Text, [string] $SourceId = '', [string] $Ref = '', $Extra = $null, [int] $DedupeLast = 0)
    return (Add-OrchThreadMessage -Root $Root -Name $Name -From 'system' -Route 'none' -Text $Text `
        -Status 'done' -SourceId $SourceId -Ref $Ref -Extra $Extra -DedupeLast $DedupeLast)
}

# user.chat is the only event a chat send writes. It is deliberately not user.say.
function Add-OrchThreadUserChatEvent {
    param([string] $Root, [string] $Name, [string] $Route, [string] $Text, [string] $Actor = 'cli')
    if ([string]::IsNullOrWhiteSpace($Actor)) { $Actor = 'cli' }
    $work = {
        param($state, $events)
        return [ordered]@{ cmd = 'user.chat'; name = $Name; route = $Route; text = $Text }
    }.GetNewClosure()
    return (Invoke-OrchMutation -Root $Root -Actor $Actor -Build $work)
}

function Get-OrchThreadRows {
    param([string] $Root)
    if (Test-Path function:Get-OrchChatRows) {
        try { return @(Get-OrchChatRows -StateRoot $Root) } catch { return @() }
    }
    return @()
}

function Get-OrchThreadRow {
    param([string] $Root, [string] $Name, $Rows = $null)
    $all = $Rows
    if ($null -eq $all) { $all = @(Get-OrchThreadRows $Root) }
    foreach ($r in @($all)) {
        if ([string]$r.name -ieq $Name) { return $r }
    }
    return $null
}

function Get-OrchThreadTitle {
    param([string] $Root, [string] $Name, $Rows = $null)
    if ($Name -eq 'grandplan') { return 'Grand Orchestrator' }
    $row = Get-OrchThreadRow $Root $Name $Rows
    if ($null -ne $row -and -not [string]::IsNullOrWhiteSpace([string]$row.title)) { return [string]$row.title }
    return $Name
}

function Get-OrchThreadAttachmentPublicMetadata {
    param($Attachments)
    $out = @()
    foreach ($attachment in @($Attachments)) {
        if ($null -eq $attachment.public) {
            $out += [ordered]@{ id=[string]$attachment.id; mime=[string]$attachment.mime; alt=[string]$attachment.alt; source=[string]$attachment.source }
        } else { $out += $attachment.public }
    }
    return @($out)
}


# Root Auto uses the existing dispatch matcher/decision/send path. It records user.say
# only for the human root submission and never for agent/forwarded output.
function Invoke-OrchGrandPlanAutoRoute {
    param([string] $Root, [string] $Name, [string] $Text, [string] $MessageId, [string] $Actor)
    if (-not (Test-Path function:Send-OrchDispatch)) {
        $p = Join-Path $PSScriptRoot 'OrchDispatchSend.ps1'
        if (Test-Path -LiteralPath $p) { . $p }
    }
    if (-not (Test-Path function:Send-OrchDispatch)) { return $null }
    # Control, questions and general conversation stay with the configured GrandPlan
    # brain and never invoke the dispatcher/model ranker. Only a work-shaped request
    # is considered by the existing dispatch path.
    $control = $Text -match '(?i)^\s*(status|what|how|why|who|where|when|show|list|report|summari[sz]e|explain|help|pause|resume|hold|release|stop|cancel|approve|deny|decide|answer|clear|set|route|send|post|update|tell|are|is|can|could|should|would|do|does|did|hi|hello|thanks|thank you)\b' -or $Text.Contains('?')
    $work = $Text -match '(?i)^\s*(please\s+)?(fix|add|build|implement|change|refactor|create|write|patch|investigate|debug|test|update|remove|replace|move|rename|optimi[sz]e|improve|repair)\b'
    $workLike = $work -or ($Text -match '(?i)([A-Z]:\\|Assets[\\/]|scripts[\\/]|\.cs\b|\.ps1\b|\.js\b|\.json\b)')
    if ($control -and -not $work) { return $null }
    if (-not $workLike) { return $null }
    $pre = Send-OrchDispatch -Root $Root -Task $Text -Actor $Actor -Preflight
    $decision = [string]$pre.decision
    $target = [string]$pre.target
    $runner = [string]$pre.runnerUp
    $score = 0.0
    try { $score = [double]$pre.score } catch { $score = 0.0 }
    $safe = $decision -in @('resume-deepseek', 'message-claude', 'message-codex') -and
        -not [string]::IsNullOrWhiteSpace($target) -and $target -ne $Name
    if (-not $safe) {
        $why = 'no safe existing chat match for this request'
        if ($decision -in @('fresh', 'fresh-seeded')) { $why = 'no existing chat matched; starting a fresh chat was not requested' }
        $note = 'needs-target: ' + $why + '; nothing was sent. Choose an existing chat or use an explicit route.'
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text ('routing: ' + $note) -SourceId ('route:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'needs-target'; note = $note; route = 'auto'; target = '' }
    }
    try {
        $parsed = [pscustomobject]@{ Positionals = @(); Options = @{ words = $Text; chat = $Name } }
        $say = Invoke-UserSay $parsed $Root $Actor
        $seq = [int]$say.Data.seq
        $sent = Send-OrchDispatch -Root $Root -Task $Text -UserSeq $seq -Actor $Actor -Target $target -RequireSafeExisting -ExpectTarget $target
    } catch {
        $note = 'routing failed: ' + $_.Exception.Message + '; nothing was sent'
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text $note -SourceId ('route:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = 'failed'; note = $note; route = 'auto'; target = $target }
    }
    $status = [string]$sent.status
    if ([string]::IsNullOrWhiteSpace($status)) { $status = 'unknown' }
    $note = [string]$sent.note
    if ($status -eq 'needs-target' -or $status -eq 'failed') {
        $blocked = 'routing blocked: ' + $note
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text $blocked -SourceId ('route:' + $MessageId)
        return [pscustomobject]@{ ok = $false; id = $MessageId; status = $status; note = $note; route = 'auto'; target = $target; decision = $decision }
    }
    $text = 'routed to ' + $target + ' · ' + $status
    if (-not [string]::IsNullOrWhiteSpace($decision)) { $text += ' · ' + $decision }
    if (-not [string]::IsNullOrWhiteSpace($note)) { $text += ' · ' + $note }
    $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text $text -SourceId ('route:' + $MessageId)
    return [pscustomobject]@{ ok = [bool]$sent.ok; id = [string]$sent.id; status = $status; note = $note; route = 'auto'; target = $target; decision = $decision }
}

# Public send used by CLI, the server and GrandPlan thread-send.
function Send-OrchThreadMessage {
    param(
        [string] $Root, [string] $Name, [string] $Text, [string] $Route = 'auto',
        [string] $Actor = 'cli', [switch] $FromGrandPlan, [string] $ProfileId = '',
        [object] $WorkerAuto = $null, [string[]] $Workers = $null, $Attachments = @(),
        [ValidateSet('orchestrator','worker')][string] $Role = 'orchestrator', [string] $PromptDraft = '',
        [string] $ClientSendId = '', [string] $ClientPayloadHash = '', [string] $ServerMessageId = ''
    )
    Assert-OrchThreadName $Name | Out-Null
    if ([string]::IsNullOrWhiteSpace($Text) -and @($Attachments).Count -eq 0) { Throw-Orch 3 'chat: text or an image attachment is required' }
    if (@($Attachments).Count -gt 0 -and [string]::IsNullOrWhiteSpace($ProfileId)) {
        return [pscustomobject]@{ ok=$false; id=''; status='unavailable'; route='profile'; requestedProfile=''; effectiveProfile=''; routingReason='image attachments require an explicitly selected vision-capable coordinator profile'; reason='image attachments require an explicitly selected vision-capable coordinator profile' }
    }
    if ($Text.Length -gt 8000) { Throw-Orch 3 'chat: text is limited to 8000 characters' }
    if ($PromptDraft.Length -gt 8000) { Throw-Orch 3 'chat: derived prompt draft is limited to 8000 characters' }
    $resolved = Resolve-OrchThreadRoute -Text $Text -Route $Route
    $chosen = [string]$resolved.Route
    $body = [string]$resolved.Text
    $grandRoute = $Route
    if ([string]$Route -ieq 'auto') {
        if ($Text -match '^(?i)\s*@claude\b') { $grandRoute = 'claude' }
        elseif ($Text -match '^(?i)\s*@deepseek\b') { $grandRoute = 'deepseek' }
        elseif ($Text -match '^(?i)\s*@codex\b') { $grandRoute = 'codex' }
        elseif ($Text -match '^(?i)\s*@antigravity\b') { $grandRoute = 'antigravity' }
    }
    if ($chosen -in @('codex', 'antigravity') -and $Name -ne 'grandplan') {
        Throw-Orch 3 ('chat: the ' + $chosen + ' route is available on the Grand Orchestrator, not a sub-chat')
    }
    $profileResolution = $null
    $profileRoute = $chosen
    $topicReason = ''
    if ($Name -eq 'grandplan' -and -not [string]::IsNullOrWhiteSpace($ProfileId)) {
        # An explicit coordinator profile makes legacy @mentions context only; preserve the
        # exact user text in the message, event record and downstream task.
        $body = [string]$Text
        $profileResolution = Resolve-OrchEffectiveProfile -Root $Root -RequestedProfile $ProfileId
        if (-not $profileResolution.ok) {
            return [pscustomobject]@{ ok=$false; id=''; status='unavailable'; route='profile'; requestedProfile=$ProfileId; effectiveProfile=''; routingReason=[string]$profileResolution.reason; reason=[string]$profileResolution.reason }
        }
        $ProfileId = [string]$profileResolution.effectiveProfile
        $profileRoute = [string]$profileResolution.profile.provider
        if (@($Attachments).Count -gt 0 -and -not [bool]$profileResolution.profile.imageSupport) {
            return [pscustomobject]@{ ok=$false; id=''; status='unavailable'; route=$profileRoute; requestedProfile=[string]$profileResolution.requestedProfile; effectiveProfile=$ProfileId; routingReason='selected profile has no verified image input support'; reason='selected profile has no verified image input support' }
        }
        $selectionArgs = @{ Root=$Root; ProfileId=[string]$profileResolution.requestedProfile }
        if ($PSBoundParameters.ContainsKey('WorkerAuto')) { $selectionArgs['WorkerAuto'] = $WorkerAuto }
        if ($PSBoundParameters.ContainsKey('Workers')) { $selectionArgs['Workers'] = $Workers }
        $null = Set-OrchOrchestratorSelection @selectionArgs
    }
    $workerCatalog = $null
    if ($null -ne $profileResolution) {
        $workerCatalog = Get-OrchOrchestratorCatalog -Root $Root
        if (-not $PSBoundParameters.ContainsKey('WorkerAuto')) { $WorkerAuto = [bool]$workerCatalog.workerAuto }
        if ($null -eq $Workers) { $Workers = @($workerCatalog.workers) }
    }
    $id = if ([string]::IsNullOrWhiteSpace($ServerMessageId)) { New-OrchThreadId } else { $ServerMessageId }
    $from = 'user'
    if ($FromGrandPlan) { $from = 'grandplan' }
    $extra = @{ role=$Role }
    if (-not [string]::IsNullOrWhiteSpace($ClientSendId)) {
        $extra['clientSendId'] = $ClientSendId
        $extra['clientPayloadHash'] = $ClientPayloadHash
    }
    if (@($Attachments).Count -gt 0) { $extra['media'] = @(Get-OrchThreadAttachmentPublicMetadata $Attachments) }
    if (-not [string]::IsNullOrWhiteSpace($PromptDraft)) {
        $extra['promptDraft'] = @{ source='qwen'; derived=$true; canAuthorize=$false }
    }
    if ($null -ne $profileResolution) {
        $extra['requestedProfile'] = [string]$profileResolution.requestedProfile
        $extra['effectiveProfile'] = [string]$profileResolution.effectiveProfile
        $extra['routingReason'] = [string]$profileResolution.reason
        $extra['provider'] = [string]$profileResolution.profile.provider
        $extra['model'] = [string]$profileResolution.profile.model
        $extra['effort'] = [string]$profileResolution.profile.effort
    }
    $added = Add-OrchThreadMessage -Root $Root -Name $Name -From $from -Route $profileRoute -Text $body `
        -Status 'sent' -Id $id -Extra $extra
    $id = [string]$added.Message.id
    if ($from -eq 'user') {
        try { $null = Add-OrchThreadUserChatEvent -Root $Root -Name $Name -Route $profileRoute -Text $body -Actor $Actor } catch { }
    }
    if ($Name -eq 'grandplan' -and -not $FromGrandPlan -and $null -ne $profileResolution -and @($Attachments).Count -eq 0) {
        if (Test-Path function:Invoke-OrchTopicRouteForward) {
            $topicRoute = $null
            try {
                $topicRoute = Invoke-OrchTopicRouteForward -Root $Root -Name $Name -Text $body -MessageId $id -Actor $Actor `
                    -Provider ([string]$profileResolution.profile.provider)
            } catch {
                $topicReason = 'topic router failed: ' + $_.Exception.Message + '; staying with the grand orchestrator'
            }
            if ($null -ne $topicRoute) {
                $topicReason = [string]$topicRoute.reason
                if ([string]$topicRoute.status -ne 'stayed') { return $topicRoute }
            }
        }
    }
    if ($Name -eq 'grandplan' -and -not $FromGrandPlan -and $grandRoute -ieq 'auto' -and $null -eq $profileResolution) {
        $auto = Invoke-OrchGrandPlanAutoRoute -Root $Root -Name $Name -Text $body -MessageId $id -Actor $Actor
        if ($null -ne $auto) { return $auto }
    }
    if ($Name -eq 'grandplan' -and $null -ne $profileResolution) {
        $startArgs = @{ Root=$Root; Name=$Name; Text=$body; MessageId=$id; Route=$profileRoute
            RequestedProfile=[string]$profileResolution.requestedProfile; ProfileId=[string]$profileResolution.effectiveProfile
            RoutingReason=[string]$profileResolution.reason; Attachments=@($Attachments); WorkerAuto=[bool]$WorkerAuto; Workers=@($Workers); PromptDraft=$PromptDraft }
        $sent = Start-OrchThreadGrandPlanTurn @startArgs
        $sent | Add-Member -NotePropertyName requestedProfile -NotePropertyValue ([string]$profileResolution.requestedProfile) -Force
        $sent | Add-Member -NotePropertyName effectiveProfile -NotePropertyValue ([string]$profileResolution.effectiveProfile) -Force
        $sent | Add-Member -NotePropertyName routingReason -NotePropertyValue ([string]$profileResolution.reason) -Force
        if ($null -ne $sent -and -not [string]::IsNullOrWhiteSpace($topicReason)) {
            $sent | Add-Member -NotePropertyName topicRoutingReason -NotePropertyValue $topicReason -Force
        }
        return $sent
    }
    if ($Name -eq 'grandplan') {
        if (Test-Path function:Start-OrchThreadGrandPlanTurn) {
            return (Start-OrchThreadGrandPlanTurn -Root $Root -Name $Name -Text $body -MessageId $id -Route $grandRoute)
        }
        $r = Add-OrchThreadSystem -Root $Root -Name $Name -Text 'failed: grandplan turn is unavailable' -SourceId ('gp-missing:' + $id)
        return [pscustomobject]@{ ok = $false; id = $id; status = 'failed'; note = 'grandplan turn is unavailable'; message = $r.Message }
    }
    if ($profileRoute -eq 'claude') {
        return (Send-OrchThreadToClaude -Root $Root -Name $Name -Text $body -MessageId $id)
    }
    $rows = @(Get-OrchThreadRows $Root)
    return (Start-OrchThreadDeepSeekTurn -Root $Root -Name $Name -Text $body -MessageId $id -Rows $rows)
}

# Load the partials only after the store functions above are defined.
if (-not (Test-Path function:New-OrchThreadTurnTask)) { . (Join-Path $PSScriptRoot 'OrchThreadsTurns.ps1') }
if (-not (Test-Path function:Send-OrchThreadToClaude)) { . (Join-Path $PSScriptRoot 'OrchThreadsClaude.ps1') }
if (-not (Test-Path function:Invoke-OrchThreadCodex)) { . (Join-Path $PSScriptRoot 'OrchThreadsCodex.ps1') }
if (-not (Test-Path function:Invoke-OrchThreadAgy)) { . (Join-Path $PSScriptRoot 'OrchThreadsAgy.ps1') }
if (-not (Test-Path function:Collect-OrchThreadRuns)) { . (Join-Path $PSScriptRoot 'OrchThreadsCollect.ps1') }
if (-not (Test-Path function:Add-OrchThreadDelegations)) { . (Join-Path $PSScriptRoot 'OrchThreadsDelegations.ps1') }
if (-not (Test-Path function:Get-OrchOrchestratorCatalog)) { . (Join-Path $PSScriptRoot 'OrchOrchestratorProfiles.ps1') }
if (-not (Test-Path function:Start-OrchThreadWorkerTurn)) { . (Join-Path $PSScriptRoot 'OrchWorkerRouting.ps1') }
if (-not (Test-Path function:Invoke-OrchTopicRouteForward)) { . (Join-Path $PSScriptRoot 'OrchChatTopicRoute.ps1') }
