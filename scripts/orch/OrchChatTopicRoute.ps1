# OrchChatTopicRoute.ps1 - resolve the existing topic+provider chat for a user message.
# Windows PowerShell 5.1 only. Read-only: no file, process, model or network write.
# The caller forwards; this file only classifies the text and picks the most recent chat.

if (-not (Get-Command Get-OrchChatTopicTextMatch -ErrorAction SilentlyContinue) -or
    -not (Get-Command Read-OrchChatTopicsStore -ErrorAction SilentlyContinue)) {
    . (Join-Path $PSScriptRoot 'OrchChatTopics.ps1')
}

$script:OrchTopicRouteMinConfidence = 0.75

# Explicit profile providers are canonical here: claude* -> claude, gpt*/codex -> codex.
function ConvertTo-OrchTopicRouteProvider {
    param([string] $Provider, [string] $Model = '', [string] $ProfileId = '')
    $p = ([string]$Provider).Trim().ToLowerInvariant()
    if ($p.StartsWith('claude')) { return 'claude' }
    if ($p.StartsWith('gpt') -or $p.StartsWith('codex')) { return 'codex' }
    $text = (([string]$Model) + ' ' + ([string]$ProfileId)).Trim().ToLowerInvariant()
    if ($text -match '(^|\s)claude') { return 'claude' }
    if ($text -match '(^|\s)(gpt|codex)') { return 'codex' }
    return ''
}

function Get-OrchTopicRouteRowProvider {
    param($Row)
    if ($null -eq $Row) { return '' }
    $carrier = ([string](Get-OrchChatTopicProp $Row 'carrier')).Trim().ToLowerInvariant()
    if ($carrier -in @('claude', 'codex', 'deepseek', 'qwen')) { return $carrier }
    $model = ([string](Get-OrchChatTopicProp $Row 'model')).Trim().ToLowerInvariant()
    $title = ([string](Get-OrchChatTopicProp $Row 'title')).Trim().ToLowerInvariant()
    $text = $carrier + ' ' + $model + ' ' + $title
    if ($text -match 'codex|gpt-?[0-9]') { return 'codex' }
    if ($text -match 'claude|anthropic') { return 'claude' }
    if ($text -match 'deepseek') { return 'deepseek' }
    if ($text -match 'qwen|local[- ]?model|ollama') { return 'qwen' }
    return ''
}

# Worker runs, the synthetic fleet node and DeepSeek rows are never routing targets.
function Test-OrchTopicRouteWorkerRow {
    param($Row, [string] $Name)
    if ([string]::IsNullOrWhiteSpace($Name)) { return $true }
    if ($Name -ieq 'grandplan' -or $Name -ieq 'deepseek-fleet') { return $true }
    if ($Name -match '^(fleet|run|lab-run)-') { return $true }
    $parent = [string](Get-OrchChatTopicProp $Row 'parent')
    if ($parent -ieq 'deepseek-fleet') { return $true }
    $role = ([string](Get-OrchChatTopicProp $Row 'role')).ToLowerInvariant()
    if ($role -eq 'worker') { return $true }
    $kind = ([string](Get-OrchChatTopicProp $Row 'kind')).ToLowerInvariant()
    if ($kind -in @('worker', 'run', 'lab')) { return $true }
    if ([bool](Get-OrchChatTopicProp $Row 'readOnly')) { return $true }
    return $false
}

function Get-OrchTopicRouteChatRows {
    param([string] $Root)
    if (-not (Get-Command Get-OrchChatRows -ErrorAction SilentlyContinue)) { return @() }
    try { return @(Get-OrchChatRows -StateRoot $Root -IncludeArchived -NoWriteCache) } catch { return @() }
}

function Get-OrchTopicRouteActivityTicks {
    param($Row)
    $text = [string](Get-OrchChatTopicProp $Row 'lastActivityUtc')
    if ([string]::IsNullOrWhiteSpace($text)) { return [long]0 }
    $parsed = [DateTime]::MinValue
    $styles = [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal
    if ([DateTime]::TryParse($text, [Globalization.CultureInfo]::InvariantCulture, $styles, [ref]$parsed)) { return $parsed.Ticks }
    return [long]0
}

function Resolve-OrchTopicTarget {
    param([string] $Root, [string] $Text, [string] $Provider)
    $providerOut = ConvertTo-OrchTopicRouteProvider -Provider $Provider
    $result = [ordered]@{
        topic = ''; provider = $providerOut; targetChat = ''; reason = ''; confidence = 0.0
    }
    try {
        if ([string]::IsNullOrWhiteSpace($providerOut)) {
            $result.reason = 'provider is not routable (claude or codex only); staying with the grand orchestrator'
            return [pscustomobject]$result
        }
        if ([string]::IsNullOrWhiteSpace($Text)) {
            $result.reason = 'text is empty; staying with the grand orchestrator'
            return [pscustomobject]$result
        }
        $match = Get-OrchChatTopicTextMatch -Text $Text
        $topic = [string]$match.topic
        $confidence = 0.0
        try { $confidence = [double]$match.confidence } catch { $confidence = 0.0 }
        $result.topic = $topic
        $result.confidence = $confidence
        if ([string]::IsNullOrWhiteSpace($topic) -or $topic -eq 'Other') {
            $result.reason = 'topic is Other; no topic chat to route to'
            return [pscustomobject]$result
        }
        if ($confidence -lt [double]$script:OrchTopicRouteMinConfidence) {
            $result.reason = ('confidence ' + $confidence.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture) +
                ' for topic "' + $topic + '" is below ' + [string]$script:OrchTopicRouteMinConfidence +
                '; staying with the grand orchestrator')
            return [pscustomobject]$result
        }
        $store = Read-OrchChatTopicsStore $Root
        $assign = $store.assign
        if ($null -eq $assign) {
            $result.reason = 'topics.json has no chat assignments; staying with the grand orchestrator'
            return [pscustomobject]$result
        }
        $keys = @($assign.Keys)
        if ($keys.Count -eq 0) {
            $result.reason = 'topics.json has no chat assignments; staying with the grand orchestrator'
            return [pscustomobject]$result
        }
        $rows = @(Get-OrchTopicRouteChatRows $Root)
        if ($rows.Count -eq 0) {
            $result.reason = 'no existing chats are available; staying with the grand orchestrator'
            return [pscustomobject]$result
        }
        $rowByName = @{}
        foreach ($row in $rows) {
            if ($null -eq $row) { continue }
            $name = [string](Get-OrchChatTopicProp $row 'name')
            if ([string]::IsNullOrWhiteSpace($name)) { continue }
            $key = $name.ToLowerInvariant()
            if (-not $rowByName.ContainsKey($key)) { $rowByName[$key] = $row }
        }
        $chosen = $null; $chosenName = ''; $chosenTicks = [long]::MinValue; $candidates = 0
        foreach ($key in $keys) {
            $name = [string]$key
            if ([string]::IsNullOrWhiteSpace($name)) { continue }
            $node = Get-OrchChatTopicProp $assign $key
            if ($null -eq $node) { continue }
            $assigned = Resolve-OrchChatTopicSeedLabel ([string]$node.topic)
            if ($assigned -ine $topic) { continue }
            $rowKey = $name.ToLowerInvariant()
            if (-not $rowByName.ContainsKey($rowKey)) { continue }
            $row = $rowByName[$rowKey]
            if ([bool](Get-OrchChatTopicProp $row 'isArchived')) { continue }
            if (Test-OrchTopicRouteWorkerRow $row $name) { continue }
            if ((Get-OrchTopicRouteRowProvider $row) -ne $providerOut) { continue }
            $candidates++
            $ticks = Get-OrchTopicRouteActivityTicks $row
            if ($null -eq $chosen -or $ticks -gt $chosenTicks) {
                $chosen = $row; $chosenName = $name; $chosenTicks = $ticks
            }
        }
        if ($null -eq $chosen) {
            $result.reason = ('topic "' + $topic + '" has no existing ' + $providerOut +
                ' chat assigned in topics.json; staying with the grand orchestrator')
            return [pscustomobject]$result
        }
        $result.targetChat = $chosenName
        $result.reason = ('topic "' + $topic + '" matched ' + [string]$candidates + ' existing ' + $providerOut +
            ' chat(s); selected "' + $chosenName + '" (most recent activity)')
        return [pscustomobject]$result
    } catch {
        $result.targetChat = ''
        $result.reason = 'topic route failed: ' + $_.Exception.Message + '; staying with the grand orchestrator'
        return [pscustomobject]$result
    }
}

# Called by the GrandPlan send path after the user message is recorded. It forwards
# through the existing dispatch/mailbox path; a "stayed" result means the caller keeps
# current behaviour and runs the configured GrandPlan turn.
function Invoke-OrchTopicRouteForward {
    param([string] $Root, [string] $Name, [string] $Text, [string] $MessageId, [string] $Actor, [string] $Provider)
    if (-not (Get-Command Add-OrchThreadSystem -ErrorAction SilentlyContinue) -or
        -not (Get-Command Find-OrchThreadMessage -ErrorAction SilentlyContinue)) {
        return [pscustomobject]@{
            ok = $false; id = $MessageId; status = 'stayed'; route = 'topic'; target = ''
            topic = ''; provider = ''; confidence = 0.0
            reason = 'thread store helpers are unavailable; staying with the grand orchestrator'
        }
    }
    $decision = $null
    try { $decision = Resolve-OrchTopicTarget -Root $Root -Text $Text -Provider $Provider } catch { $decision = $null }
    if ($null -eq $decision) {
        return [pscustomobject]@{
            ok = $false; id = $MessageId; status = 'stayed'; route = 'topic'; target = ''
            topic = ''; provider = ''; confidence = 0.0
            reason = 'topic router failed; staying with the grand orchestrator'
        }
    }
    $target = [string]$decision.targetChat
    $topic = [string]$decision.topic
    $providerOut = [string]$decision.provider
    $confidence = 0.0
    try { $confidence = [double]$decision.confidence } catch { $confidence = 0.0 }
    if ([string]::IsNullOrWhiteSpace($target)) {
        return [pscustomobject]@{
            ok = $false; id = $MessageId; status = 'stayed'; route = 'topic'; target = ''
            topic = $topic; provider = $providerOut; confidence = $confidence
            reason = [string]$decision.reason
        }
    }
    # The routing note is the idempotency marker: the same user message id is never
    # forwarded a second time, even if the caller repeats the send.
    $noteId = 'topic-route:' + $MessageId
    $prior = Find-OrchThreadMessage -Root $Root -Name $Name -SourceId $noteId
    if ($null -ne $prior) {
        return [pscustomobject]@{
            ok = $true; id = $MessageId; status = 'duplicate'; route = 'topic'; target = $target
            topic = $topic; provider = $providerOut; confidence = $confidence
            reason = 'already routed; duplicate forward suppressed'; note = [string]$prior.text
        }
    }
    if (-not (Get-Command Send-OrchDispatch -ErrorAction SilentlyContinue)) {
        $p = Join-Path $PSScriptRoot 'OrchDispatchSend.ps1'
        if (Test-Path -LiteralPath $p) { . $p }
    }
    if (-not (Get-Command Send-OrchDispatch -ErrorAction SilentlyContinue)) {
        return [pscustomobject]@{
            ok = $false; id = $MessageId; status = 'stayed'; route = 'topic'; target = $target
            topic = $topic; provider = $providerOut; confidence = $confidence
            reason = 'dispatch path is unavailable; staying with the grand orchestrator'
        }
    }
    $dispatchDecision = 'message-claude'
    if ($providerOut -eq 'codex') { $dispatchDecision = 'message-codex' }
    try {
        $parsed = [pscustomobject]@{ Positionals = @(); Options = @{ words = $Text; chat = $Name } }
        $say = Invoke-UserSay $parsed $Root $Actor
        $seq = [int]$say.Data.seq
        $sent = Send-OrchDispatch -Root $Root -Task $Text -UserSeq $seq -Actor $Actor -Target $target `
            -Decision $dispatchDecision -RequireSafeExisting -ExpectTarget $target
    } catch {
        $why = $_.Exception.Message
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -SourceId ('topic-route-failed:' + $MessageId) `
            -Text ('routing: stayed with the grand orchestrator; forward failed: ' + $why)
        return [pscustomobject]@{
            ok = $false; id = $MessageId; status = 'stayed'; route = 'topic'; target = $target
            topic = $topic; provider = $providerOut; confidence = $confidence
            reason = 'forward failed: ' + $why
        }
    }
    $status = [string]$sent.status
    if ($null -eq $sent -or -not [bool]$sent.ok -or $status -in @('needs-target', 'failed', 'held')) {
        $why = [string]$sent.note
        if ([string]::IsNullOrWhiteSpace($why)) { $why = 'dispatch refused' }
        $null = Add-OrchThreadSystem -Root $Root -Name $Name -SourceId ('topic-route-failed:' + $MessageId) `
            -Text ('routing: stayed with the grand orchestrator; ' + $why)
        return [pscustomobject]@{
            ok = $false; id = $MessageId; status = 'stayed'; route = 'topic'; target = $target
            topic = $topic; provider = $providerOut; confidence = $confidence
            reason = $why
        }
    }
    $note = 'routed to ' + $target + ' (topic ' + $topic + ', ' + $providerOut + ')'
    $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text $note -SourceId $noteId
    return [pscustomobject]@{
        ok = $true; id = [string]$sent.id; status = $status; note = $note; route = 'topic'
        target = $target; topic = $topic; provider = $providerOut; confidence = $confidence
        reason = [string]$decision.reason; decision = $dispatchDecision
    }
}
