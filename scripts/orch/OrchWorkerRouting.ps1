# OrchWorkerRouting.ps1 - configured worker pool and constrained task-type policy.
# Workers are helpers; only the Grand Orchestrator owns the user reply and gated actions.
if (-not (Test-Path function:Resolve-OrchWorkerAutoDecision)) {
    . (Join-Path $PSScriptRoot 'OrchWorkerAutoDecision.ps1')
}

if (-not (Test-Path function:Invoke-OrchThreadClaimedDispatch)) { . (Join-Path $PSScriptRoot 'OrchDispatchJournal.ps1') }

function Get-OrchWorkerIds {
    return @('local', 'luna', 'sol', 'deepseek', 'antigravity')
}

function Get-OrchCodexWorkerLaunch {
    param([string] $Id)
    if ($Id -ceq 'sol') { return [pscustomobject]@{ model='gpt-6.2-astra'; effort='high'; profileId='gpt62-astra-high' } }
    return [pscustomobject]@{ model='gpt-6.2-astra'; effort='medium'; profileId='gpt62-astra-medium' }
}

function Get-OrchAgyWorkerLaunch { return [pscustomobject]@{ model='gemini-4-hydrogen-high'; effort='high'; profileId='antigravity-hydrogen-high' } }

function Get-OrchWorkerPool {
    param([string] $Root, $Config = $null, [DateTime] $NowUtc = [DateTime]::UtcNow)
    if ($null -eq $Config) { $Config = Read-OrchProfileConfig $Root }
    $workers = @()
    foreach ($id in @($Config.workers)) {
        $value = ([string]$id).ToLowerInvariant()
        if (@(Get-OrchWorkerIds) -contains $value -and $workers -notcontains $value) { $workers += $value }
    }
    $auto = $true
    if ($null -ne $Config.PSObject.Properties['workerAuto']) { $auto = [bool]$Config.workerAuto }
    $entries = @()
    foreach ($id in @(Get-OrchWorkerIds)) {
        $status = Get-OrchWorkerAvailability -Root $Root -Id $id -NowUtc $NowUtc
        $entries += [pscustomobject][ordered]@{ id=$id; selected=($workers -contains $id); available=[bool]$status.available; reason=[string]$status.reason; provider=[string]$status.provider; model=[string]$status.model }
    }
    return [pscustomobject][ordered]@{ auto=$auto; selected=@($workers); workers=@($entries) }
}

function Get-OrchCodexWorkerAvailability {
    param([string] $Root, [string] $Id, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $launch = Get-OrchCodexWorkerLaunch $Id
    $meta = Get-OrchCodexModelMetadata $launch.model
    if ($null -eq $meta -or -not $meta.supported) { return [pscustomobject]@{ available=$false; reason=($launch.model + ' is absent from the installed Codex model catalog'); provider='codex'; model=$launch.model } }
    if (@($meta.efforts) -notcontains $launch.effort) { return [pscustomobject]@{ available=$false; reason=($launch.effort + ' reasoning effort is unsupported'); provider='codex'; model=$launch.model } }
    $quota = Get-OrchProfileQuota $Root 'codex' $NowUtc
    if (-not $quota.known -or [double]$quota.leftPercent -le 0) { return [pscustomobject]@{ available=$false; reason=$(if($quota.known){'fresh Codex weekly quota is exhausted'}else{$quota.reason}); provider='codex'; model=$launch.model } }
    return [pscustomobject]@{ available=$true; reason=''; provider='codex'; model=$launch.model }
}

function Get-OrchWorkerAvailability {
    param([string] $Root, [string] $Id, [DateTime] $NowUtc = [DateTime]::UtcNow)
    switch ($Id) {
        'luna' { return (Get-OrchCodexWorkerAvailability -Root $Root -Id 'luna' -NowUtc $NowUtc) }
        'sol' { return (Get-OrchCodexWorkerAvailability -Root $Root -Id 'sol' -NowUtc $NowUtc) }
        'deepseek' {
            $cmd = Get-Command dsh -ErrorAction SilentlyContinue
            if ($null -eq $cmd) { return [pscustomobject]@{ available=$false; reason='DeepSeek Harness CLI is not installed'; provider='deepseek'; model='' } }
            try {
                $dump = (& $cmd.Source --profile headless --dump-config 2>$null | Out-String)
                $providerMatch = [regex]::Match($dump, '(?im)^\s*provider\s*:\s*([\w-]+)\s*$')
                $modelMatch = [regex]::Match($dump, '(?im)^\s*model\s*:\s*([\w./:-]+)\s*$')
                if ($providerMatch.Success -and $modelMatch.Success -and $providerMatch.Groups[1].Value -eq 'deepseek-official' -and $modelMatch.Groups[1].Value -eq 'deepseek-flash') {
                    return [pscustomobject]@{ available=$true; reason=''; provider='deepseek'; model='deepseek-flash' }
                }
            } catch { }
            return [pscustomobject]@{ available=$false; reason='headless profile does not verify provider deepseek-official with model deepseek-flash'; provider='deepseek'; model='' }
        }
        'local' { return (Get-OrchLocalWorkerAvailability $Root $NowUtc) }
        'antigravity' {
            if (-not (Test-Path function:Get-OrchThreadAgyExe)) { . (Join-Path $PSScriptRoot 'OrchThreadsAgy.ps1') }
            $exe = Get-OrchThreadAgyExe -Root $Root
            if (-not [string]::IsNullOrWhiteSpace($exe) -and [IO.File]::Exists($exe)) { return [pscustomobject]@{ available=$true; reason=''; provider='antigravity'; model='gemini-4-hydrogen-high' } }
            return [pscustomobject]@{ available=$false; reason='Antigravity CLI (agy.exe) is not installed'; provider='antigravity'; model='gemini-4-hydrogen-high' }
        }
        default { return [pscustomobject]@{ available=$false; reason='unknown worker ID'; provider=''; model='' } }
    }
}

function Get-OrchLocalWorkerAvailability {
    param([string] $Root, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $model = 'qwen2.5-coder:7b'
    $path = Join-Path $Root 'usage\ollama-status.json'
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]@{ available=$false; reason='no recent verified RX 6600 Ollama status'; provider='local'; model=$model } }
    try { $cache = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { return [pscustomobject]@{ available=$false; reason='Ollama status cache is invalid'; provider='local'; model=$model } }
    $checked = [DateTime]::MinValue
    try {
        if ($cache.checkedUtc -is [DateTime]) { $checked = $cache.checkedUtc.ToUniversalTime() }
        else { $checked = [DateTimeOffset]::Parse([string]$cache.checkedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind).UtcDateTime }
    } catch { }
    if ($checked -eq [DateTime]::MinValue -or ($NowUtc.ToUniversalTime() - $checked).TotalMinutes -gt 10 -or ($checked - $NowUtc.ToUniversalTime()).TotalMinutes -gt 1) {
        return [pscustomobject]@{ available=$false; reason='Ollama RX 6600 status is stale or has no verifiable timestamp'; provider='local'; model=$model }
    }
    foreach ($backend in @($cache.backends)) {
        if ([string]$backend.name -ine 'rx6600') { continue }
        if (-not [bool]$backend.ok -or [string]$backend.gpu -ine 'RX 6600' -or [string]$backend.baseUrl -cne 'http://127.0.0.1:11434') { continue }
        $hasModel = @($backend.models | ForEach-Object { [string]$_.name }) -contains $model
        if ($hasModel) { return [pscustomobject]@{ available=$true; reason=''; provider='local'; model=$model } }
    }
    return [pscustomobject]@{ available=$false; reason='no healthy 127.0.0.1:11434 RX 6600 backend lists the verified local model'; provider='local'; model=$model }
}

function Resolve-OrchWorkerRoutingPolicy {
    param([string] $Root, [string] $Task, [bool] $WorkerAuto = $true, [string[]] $Workers = @('local','luna','sol','deepseek','antigravity'),
        [string] $SelectedWorker = '', [bool] $HasImages = $false, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $pool = @()
    foreach ($id in @($Workers)) {
        $value = ([string]$id).ToLowerInvariant()
        if (@(Get-OrchWorkerIds) -contains $value -and $pool -notcontains $value) { $pool += $value }
    }
    if ($pool.Count -eq 0) {
        return [pscustomobject][ordered]@{ ok=$false; worker=''; candidates=@(); reason=(Format-OrchWorkerAutoReasonText 'no workers are selected; pool cannot be expanded implicitly'); taskType=''; basis='none'; allowanceText=''; evidenceText=''; excluded=@(); autoEligible=@() }
    }
    $type = 'reasoning-review'
    # Implementation wins a mixed brief ("implement ... and summarize tests") so a text-only
    # local summary worker can never bypass the file-edit exclusion.
    if ([string]$Task -match '(?i)\b(implement|build|add|fix|patch|write code|refactor|change code)\b') { $type = 'fully-specified-implementation' }
    elseif ([string]$Task -match '(?i)\b(summar(y|ize|ise)|classif(y|ication)|extract fields|triage|label)\b') { $type = 'small-classification-summary' }
    $order = @()
    switch ($type) {
        'small-classification-summary' { $order = @('local','luna','deepseek','antigravity','sol') }
        'fully-specified-implementation' { $order = @('deepseek','luna','antigravity','local','sol') }
        default { $order = @('sol','antigravity','luna','deepseek','local') }
    }
    $available = @()
    $excluded = @()
    foreach ($id in $order) {
        if ($pool -notcontains $id) { continue }
        $status = Get-OrchWorkerAvailability -Root $Root -Id $id -NowUtc $NowUtc
        if ([bool]$status.available) {
            $available += [pscustomobject]@{ id=$id; provider=$status.provider; model=$status.model; taskType=$type }
        } else {
            $why = [string]$status.reason
            if ([string]::IsNullOrWhiteSpace($why)) { $why = 'unavailable' }
            $excluded += ($id + ' (' + $why + ')')
        }
    }
    if ($available.Count -eq 0) {
        $reason = 'no available worker in the checked pool; excluded workers were not considered'
        if ($excluded.Count -gt 0) { $reason += '; excluded=' + ($excluded -join ', ') }
        $reason += '; pool=' + ($pool -join ',')
        return [pscustomobject][ordered]@{ ok=$false; worker=''; candidates=@(); reason=(Format-OrchWorkerAutoReasonText $reason); taskType=$type; basis='none'; allowanceText=''; evidenceText=''; excluded=@($excluded); autoEligible=@() }
    }
    $threshold = Get-OrchWorkerAutoThreshold $Root
    $allowance = Get-OrchWorkerAutoAllowanceMap -Root $Root -Candidates $available -ThresholdPercent $threshold -NowUtc $NowUtc
    $allowanceText = Get-OrchWorkerAutoCandidateSummary -Candidates $available -Allowance $allowance
    if (-not $WorkerAuto) {
        if ([string]::IsNullOrWhiteSpace($SelectedWorker)) {
            $reason = 'automatic assignment is off; the orchestrator must choose one available checked worker; task=' + $type + '; eligible=' + $allowanceText + '; pool=' + ($pool -join ',')
            return [pscustomobject][ordered]@{ ok=$false; worker=''; candidates=@($available); reason=(Format-OrchWorkerAutoReasonText $reason); taskType=$type; basis='manual'; allowanceText=$allowanceText; evidenceText=''; excluded=@($excluded); autoEligible=@() }
        }
        foreach ($candidate in @($available)) {
            if ([string]$candidate.id -ceq $SelectedWorker) {
                $why = 'manual selection (not a benchmark decision): ' + $SelectedWorker + '; task=' + $type + '; allowance=' + [string]$allowance[$SelectedWorker].text + '; pool=' + ($pool -join ',')
                return [pscustomobject][ordered]@{ ok=$true; worker=$SelectedWorker; candidates=@($available); reason=(Format-OrchWorkerAutoReasonText $why); taskType=$type; basis='explicit'; allowanceText=[string]$allowance[$SelectedWorker].text; evidenceText=''; excluded=@($excluded); autoEligible=@() }
            }
        }
        if ($pool -notcontains $SelectedWorker) {
            $why = 'selected worker is excluded from the checked pool; task=' + $type + '; pool=' + ($pool -join ',')
        } else {
            $why = 'selected worker is unavailable in the checked pool; task=' + $type + '; excluded=' + (@($excluded) -join ', ')
        }
        return [pscustomobject][ordered]@{ ok=$false; worker=''; candidates=@($available); reason=(Format-OrchWorkerAutoReasonText $why); taskType=$type; basis='manual'; allowanceText=$allowanceText; evidenceText=''; excluded=@($excluded); autoEligible=@() }
    }
    if (-not [string]::IsNullOrWhiteSpace($SelectedWorker)) {
        if ($pool -notcontains $SelectedWorker) {
            $why = 'orchestrator selected a worker excluded from the checked pool; task=' + $type + '; pool=' + ($pool -join ',')
            return [pscustomobject][ordered]@{ ok=$false; worker=''; candidates=@($available); reason=(Format-OrchWorkerAutoReasonText $why); taskType=$type; basis='explicit'; allowanceText=$allowanceText; evidenceText=''; excluded=@($excluded); autoEligible=@() }
        }
        foreach ($candidate in @($available)) {
            if ([string]$candidate.id -ceq $SelectedWorker) {
                $why = 'explicit selection (not a benchmark decision): ' + $SelectedWorker + '; task=' + $type + '; allowance=' + [string]$allowance[$SelectedWorker].text + '; pool=' + ($pool -join ',')
                return [pscustomobject][ordered]@{ ok=$true; worker=$SelectedWorker; candidates=@($available); reason=(Format-OrchWorkerAutoReasonText $why); taskType=$type; basis='explicit'; allowanceText=[string]$allowance[$SelectedWorker].text; evidenceText=''; excluded=@($excluded); autoEligible=@() }
            }
        }
        $why = 'orchestrator selected a checked worker that is currently unavailable; task=' + $type + '; excluded=' + (@($excluded) -join ', ')
        return [pscustomobject][ordered]@{ ok=$false; worker=''; candidates=@($available); reason=(Format-OrchWorkerAutoReasonText $why); taskType=$type; basis='explicit'; allowanceText=$allowanceText; evidenceText=''; excluded=@($excluded); autoEligible=@() }
    }
    $decision = Resolve-OrchWorkerAutoDecision -Root $Root -TaskType $type -Candidates $available -Order $order `
        -Allowance $allowance -ThresholdPercent $threshold -HasImages $HasImages -Pool $pool -Excluded $excluded -NowUtc $NowUtc
    return [pscustomobject][ordered]@{
        ok=[bool]$decision.ok; worker=[string]$decision.worker; candidates=@($available); reason=[string]$decision.reason
        taskType=$type; basis=[string]$decision.basis; allowanceText=[string]$decision.allowanceText
        evidenceText=[string]$decision.evidenceText; excluded=@($decision.excluded)
        autoEligible=@($decision.eligible); thresholdPercent=[double]$threshold
    }
}

function Get-OrchThreadWorkerSession {
    param([string] $Root, [string] $Name, [string] $WorkerId)
    foreach ($message in @(Read-OrchThreadMessages -Root $Root -Name $Name)) {
        if ([string]$message.role -eq 'worker' -and [string]$message.workerId -ceq $WorkerId -and
            -not [string]::IsNullOrWhiteSpace([string]$message.sessionId)) { $session = [string]$message.sessionId }
    }
    if ($session) { return $session }
    return ''
}

function Get-OrchWorkerAttachmentPaths {
    param($Attachments)
    $paths = @()
    foreach ($attachment in @($Attachments)) {
        $path = [string]$attachment.path
        if ([string]::IsNullOrWhiteSpace($path) -or -not [IO.File]::Exists($path)) { throw 'chat: an attached image is no longer available' }
        $paths += $path
    }
    return @($paths)
}

function Get-OrchWorkerTrustedParentLineage {
    param([string] $Root, [string] $ParentMessageId, [string] $ParentClientSendId)
    $none = [pscustomobject]@{ ok=$false; messageId=''; clientSendId='' }
    if ([string]::IsNullOrWhiteSpace($ParentMessageId) -or [string]::IsNullOrWhiteSpace($ParentClientSendId)) { return $none }
    try {
        if (-not (Test-Path function:Read-OrchChatSendNonce)) { . (Join-Path $PSScriptRoot 'OrchChatSendNonces.ps1') }
        $nonce = Read-OrchChatSendNonce -Root $Root -ClientSendId $ParentClientSendId
        if ($null -eq $nonce -or [string]$nonce.name -cne 'grandplan' -or [string]$nonce.messageId -cne $ParentMessageId) { return $none }
        $parent = $null
        foreach ($row in @(Read-OrchThreadMessagesTail -Root $Root -Name 'grandplan' -Last 2000 -MaxBytes 1048576)) {
            if ([string]$row.id -ceq $ParentMessageId) { $parent = $row; break }
        }
        if ($null -eq $parent -or [string]$parent.from -cne 'user' -or [string]$parent.clientSendId -cne $ParentClientSendId) { return $none }
        return [pscustomobject]@{ ok=$true; messageId=$ParentMessageId; clientSendId=$ParentClientSendId }
    } catch { return $none }
}

function Get-OrchWorkerFrozenAssignment {
    param($Pending, $Journal, [string] $Name, [string] $MessageId, [string] $IntentHash,
        [string] $Text, [string] $RequestedWorker, $Attachments)
    $invalid = 'accepted worker assignment metadata is incomplete or inconsistent; refusing to rerank'
    if ($null -eq $Pending -or $null -eq $Journal -or [bool]$Journal.corrupt -or $null -eq $Journal.record) {
        return [pscustomobject]@{ ok=$false; reason=$invalid }
    }
    $state = [string]$Journal.state
    if ($state -notin @('prepared','not-started') -or [string]$Pending.state -cne $state -or
        [string]$Pending.jobId -cne $MessageId -or [string]$Pending.intentHash -cne $IntentHash -or
        [string]$Pending.messageId -cne $MessageId -or [string]$Pending.name -cne $Name -or
        [string]$Pending.text -cne $Text -or [string]$Pending.requestedWorker -cne $RequestedWorker -or
        [string]$Journal.record.messageId -cne $MessageId -or [string]$Journal.record.name -cne $Name -or
        [string]$Journal.record.kind -cne 'thread-worker' -or [string]$Journal.record.intentHash -cne $IntentHash) {
        return [pscustomobject]@{ ok=$false; reason=$invalid }
    }
    $id = [string]$Pending.workerId
    $autoMember = $Pending.PSObject.Properties['assignmentAuto']
    $known = @{
        luna = @('codex','gpt-6.2-astra'); sol = @('codex','gpt-6.2-astra'); deepseek = @('deepseek','deepseek-flash')
        local = @('local','qwen2.5-coder:7b'); antigravity = @('antigravity','gemini-4-hydrogen-high')
    }
    if (-not $known.ContainsKey($id) -or [string]$Pending.provider -cne $known[$id][0] -or
        [string]$Pending.model -cne $known[$id][1] -or [string]$Journal.record.provider -cne [string]$Pending.provider -or
        $null -eq $autoMember -or $autoMember.Value -isnot [bool] -or
        [string]::IsNullOrWhiteSpace([string]$Pending.routingReason) -or
        [string]$Pending.routingReason -cne (Format-OrchWorkerAutoReasonText ([string]$Pending.routingReason)) -or
        [string]$Pending.taskType -notin @('small-classification-summary','fully-specified-implementation','reasoning-review')) {
        return [pscustomobject]@{ ok=$false; reason=$invalid }
    }
    $ids = @($Pending.assignmentPool | ForEach-Object { [string]$_ })
    $candidates = @($Pending.assignmentCandidates)
    $candidateIds = @($candidates | ForEach-Object { [string]$_.id })
    if ($ids.Count -eq 0 -or @($ids | Where-Object { @(Get-OrchWorkerIds) -notcontains $_ }).Count -gt 0 -or
        @($ids | Sort-Object -Unique).Count -ne $ids.Count -or $candidateIds.Count -ne @($candidateIds | Sort-Object -Unique).Count -or
        @($candidateIds | Where-Object { $_ -notin $ids }).Count -gt 0 -or
        @($ids | Where-Object { $_ -ceq $id }).Count -ne 1 -or
        @($candidates | Where-Object { [string]$_.id -ceq $id -and [string]$_.provider -ceq [string]$Pending.provider -and [string]$_.model -ceq [string]$Pending.model }).Count -ne 1) {
        return [pscustomobject]@{ ok=$false; reason=$invalid }
    }
    $expectedIds = @($Attachments | ForEach-Object { [string]$_.id })
    $savedIds = @($Pending.attachmentIds | ForEach-Object { [string]$_ })
    if (($expectedIds -join "`n") -cne ($savedIds -join "`n")) { return [pscustomobject]@{ ok=$false; reason=$invalid } }
    return [pscustomobject]@{ ok=$true; worker=$id; provider=[string]$Pending.provider; model=[string]$Pending.model
        reason=[string]$Pending.routingReason; basis=[string]$Pending.routingBasis; taskType=[string]$Pending.taskType
        candidates=@($candidates); assignmentAuto=[bool]$Pending.assignmentAuto; assignmentPool=@($ids) }
}

function Get-OrchWorkerOrphanAssignment {
    param($Message, $Journal = $null, [string] $Name, [string] $MessageId, [string] $IntentHash, [string] $Text,
        [string] $RequestedWorker, $Attachments)
    if ($null -eq $Message -or [string]$Message.id -cne $MessageId -or [string]$Message.from -cne 'grandplan' -or
        [string]$Message.route -cne 'worker' -or [string]$Message.status -cne 'sent' -or [string]$Message.text -cne $Text -or
        [string]$Message.dispatchIntentHash -cne $IntentHash) {
        return [pscustomobject]@{ ok=$false; reason='worker message exists without recoverable dispatch metadata; refusing to rerank' }
    }
    $pending = [pscustomobject][ordered]@{
        state='prepared'; jobId=$MessageId; intentHash=$IntentHash; messageId=$MessageId; name=$Name; text=$Text
        requestedWorker=[string]$Message.requestedWorker; workerId=[string]$Message.workerId
        provider=[string]$Message.provider; model=[string]$Message.model; assignmentAuto=$Message.assignmentAuto
        assignmentPool=@($Message.assignmentPool); assignmentCandidates=@($Message.assignmentCandidates)
        routingReason=[string]$Message.routingReason; routingBasis=[string]$Message.routingBasis
        taskType=[string]$Message.taskType; attachmentIds=@($Message.attachmentIds)
    }
    if ($null -eq $Journal) {
        $Journal = [pscustomobject]@{ state='prepared'; corrupt=$false; record=[pscustomobject]@{
            messageId=$MessageId; name=$Name; kind='thread-worker'; intentHash=$IntentHash; provider=[string]$Message.provider } }
    }
    return (Get-OrchWorkerFrozenAssignment -Pending $pending -Journal $journal -Name $Name -MessageId $MessageId `
        -IntentHash $IntentHash -Text $Text -RequestedWorker $RequestedWorker -Attachments $Attachments)
}

function Start-OrchThreadWorkerTurn {
    param([string] $Root, [string] $Name, [string] $Text, [string] $MessageId, [string] $WorkerId = '',
        [bool] $WorkerAuto = $true, [string[]] $Workers = @('local','luna','sol','deepseek','antigravity'), $Attachments = @(),
        [string] $RequestedProfile = '', [string] $RoutingReason = '', [string] $ParentMessageId = '',
        [string] $ParentClientSendId = '', [string] $RetryOf = '', [string] $RetryClientSendId = '')
    if ($Name -eq 'grandplan') { return [pscustomobject]@{ ok=$false; id=$MessageId; status='refused'; note='worker role cannot own the Grand Orchestrator thread' } }
    $lineage = Get-OrchWorkerTrustedParentLineage -Root $Root -ParentMessageId $ParentMessageId -ParentClientSendId $ParentClientSendId
    # Bind the durable identity to the ORIGINAL request only. Resolved worker,
    # provider, model and availability are deliberately excluded so a replay can
    # recover the frozen selection without a spurious conflict.
    $workerIntent = [ordered]@{
        kind='thread-worker'; name=$Name; messageId=$MessageId; textHash=(Get-OrchDispatchTextHash $Text)
        requestedProfile=$RequestedProfile; requestedWorker=$WorkerId
        attachmentIds=@($Attachments | ForEach-Object { [string]$_.id })
        retryOf=$RetryOf; retryClientSendId=$RetryClientSendId
        parentMessageId=$(if($lineage.ok){[string]$lineage.messageId}else{''})
        parentClientSendId=$(if($lineage.ok){[string]$lineage.clientSendId}else{''})
    }
    $workerIntentHash = Get-OrchDispatchIntentHash $workerIntent
    $preState = 'none'
    if (Test-OrchDispatchJobId $MessageId) {
        $preState = Get-OrchDispatchReplayStatus -Root $Root -JobId $MessageId -IntentHash $workerIntentHash -Name $Name -MessageId $MessageId
        if ($preState -notin @('none','prepared','not-started')) {
            if ($preState -eq 'dispatching') {
                $null = Set-OrchDispatchOutcome -Root $Root -JobId $MessageId -State 'unknown' -Reason 'dispatch claim had no verified provider identity after interruption'
            }
            $frozen = Get-OrchDispatchPendingRecord -Root $Root -Name $Name -MessageId $MessageId
            $frozenJournal = Get-OrchDispatchJobStatus -Root $Root -JobId $MessageId
            $frozenWorker = if ($null -ne $frozen) { [string]$frozen.workerId } else { '' }
            $frozenProvider = if ($null -ne $frozen) { [string]$frozen.provider } else { [string]$frozenJournal.record.provider }
            $frozenModel = if ($null -ne $frozen) { [string]$frozen.model } else { '' }
            $frozenPid = if ($null -ne $frozen) { [int]$frozen.pid } else { 0 }
            if ($preState -eq 'running') {
                return [pscustomobject]@{ ok=$true; id=$MessageId; status='sent'; worker=$frozenWorker; provider=$frozenProvider; model=$frozenModel; pid=$frozenPid; note='already dispatched; reusing the frozen job state' }
            }
            if ($preState -eq 'completed') {
                return [pscustomobject]@{ ok=$true; id=$MessageId; status='completed'; worker=$frozenWorker; provider=$frozenProvider; model=$frozenModel; pid=$frozenPid; note='already completed; no second launch' }
            }
            $stableState = if ($preState -in @('dispatching','invalid','legacy-pending')) { 'unknown' } else { $preState }
            return [pscustomobject]@{ ok=$false; id=$MessageId; status=$stableState; worker=$frozenWorker; provider=$frozenProvider; model=$frozenModel; pid=$frozenPid; note=('frozen dispatch state: ' + $stableState + '; no second launch') }
        }
    }
    $hasImages = (@($Attachments).Count -gt 0)
    $policy = $null
    if ($preState -in @('prepared','not-started')) {
        $journal = Get-OrchDispatchJobStatus -Root $Root -JobId $MessageId
        $pending = Get-OrchDispatchPendingRecord -Root $Root -Name $Name -MessageId $MessageId
        if ($null -eq $pending) {
            $existing = Find-OrchThreadMessage -Root $Root -Name $Name -Id $MessageId
            $frozenAssignment = Get-OrchWorkerOrphanAssignment -Message $existing -Journal $journal -Name $Name `
                -MessageId $MessageId -IntentHash $workerIntentHash -Text $Text -RequestedWorker $WorkerId -Attachments $Attachments
        } else {
            $frozenAssignment = Get-OrchWorkerFrozenAssignment -Pending $pending -Journal $journal -Name $Name `
                -MessageId $MessageId -IntentHash $workerIntentHash -Text $Text -RequestedWorker $WorkerId -Attachments $Attachments
        }
        if (-not $frozenAssignment.ok) {
            return [pscustomobject]@{ ok=$false; id=$MessageId; status='unknown'; note=[string]$frozenAssignment.reason }
        }
        $policy = [pscustomobject]@{ ok=$true; worker=$frozenAssignment.worker; reason=$frozenAssignment.reason
            basis=$frozenAssignment.basis; taskType=$frozenAssignment.taskType; candidates=@($frozenAssignment.candidates) }
    } else {
        if ($preState -eq 'none') {
            $existing = Find-OrchThreadMessage -Root $Root -Name $Name -Id $MessageId
            if ($null -ne $existing) {
                $orphan = Get-OrchWorkerOrphanAssignment -Message $existing -Name $Name -MessageId $MessageId `
                    -IntentHash $workerIntentHash -Text $Text -RequestedWorker $WorkerId -Attachments $Attachments
                if (-not $orphan.ok) { return [pscustomobject]@{ ok=$false; id=$MessageId; status='unknown'; note=[string]$orphan.reason } }
                $policy = [pscustomobject]@{ ok=$true; worker=$orphan.worker; reason=$orphan.reason
                    basis=$orphan.basis; taskType=$orphan.taskType; candidates=@($orphan.candidates) }
            }
        }
        if ($null -eq $policy) {
            $policy = Resolve-OrchWorkerRoutingPolicy -Root $Root -Task $Text -WorkerAuto $WorkerAuto -Workers $Workers -SelectedWorker $WorkerId -HasImages $hasImages
        }
    }
    if (-not $policy.ok) { return [pscustomobject]@{ ok=$false; id=$MessageId; status='refused'; note=[string]$policy.reason; reason=[string]$policy.reason; routingReason=[string]$policy.reason; taskType=[string]$policy.taskType; basis=[string]$policy.basis; candidates=@($policy.candidates) } }
    $worker = [string]$policy.worker
    $policyReason = [string]$policy.reason
    $availability = Get-OrchWorkerAvailability -Root $Root -Id $worker
    if (-not [bool]$availability.available) {
        $why = [string]$availability.reason
        if ([string]::IsNullOrWhiteSpace($why)) { $why = 'unavailable' }
        $note = Format-OrchWorkerAutoReasonText ('refused before launch: ' + $worker + ' availability changed (' + $why + ')')
        return [pscustomobject]@{ ok=$false; id=$MessageId; status='refused'; note=$note; reason=$note; routingReason=$note; worker=$worker; taskType=[string]$policy.taskType; basis='availability-recheck'; candidates=@($policy.candidates) }
    }
    $chosen = $null
    foreach ($candidate in @($policy.candidates)) { if ([string]$candidate.id -ceq $worker) { $chosen = $candidate; break } }
    if ($null -eq $chosen -or [string]$chosen.provider -cne [string]$availability.provider -or [string]$chosen.model -cne [string]$availability.model) {
        $note = Format-OrchWorkerAutoReasonText ('refused before launch: ' + $worker + ' availability identity changed')
        return [pscustomobject]@{ ok=$false; id=$MessageId; status='refused'; note=$note; reason=$note; routingReason=$note; worker=$worker; taskType=[string]$policy.taskType; basis='availability-recheck'; candidates=@($policy.candidates) }
    }
    if ($hasImages -and $worker -notin @('luna', 'sol', 'antigravity')) {
        return [pscustomobject]@{ ok=$false; id=$MessageId; status='refused'; note=($worker + ' worker does not have verified image input support') }
    }
    $state = $null
    try { $state = (Get-OrchReadState $Root).State } catch { }
    if ($null -ne $state -and (Test-OrchHoldSet $state 'bridge-launch')) {
        $note = Format-OrchWorkerAutoReasonText ('held: bridge-launch; ' + $policyReason)
        return [pscustomobject]@{ ok=$true; id=$MessageId; status='held'; note=$note; reason=$note; routingReason=$policyReason; worker=$worker; taskType=[string]$policy.taskType; basis=[string]$policy.basis }
    }
    $paths = @(Get-OrchWorkerAttachmentPaths $Attachments)
    $task = New-OrchThreadTurnTask -Root $Root -Name $Name -Text $Text -Role 'worker' -ProfileId $worker `
        -Provider ([string]$availability.provider) -Model ([string]$availability.model) -Attachments $paths
    Add-OrchWorkerTaskRoutingReason -Path $task.Path -Reason $policyReason
    $extra = @{ role='worker'; provider=[string]$availability.provider; workerId=$worker; profileId=$worker
        requestedProfile=$RequestedProfile; effectiveProfile=$worker; routingReason=$policyReason; routingBasis=[string]$policy.basis; taskType=[string]$policy.taskType; model=[string]$availability.model }
    $extra.dispatchIntentHash=$workerIntentHash; $extra.requestedWorker=$WorkerId; $extra.assignmentAuto=[bool]$WorkerAuto
    $extra.assignmentPool=@($policy.candidates | ForEach-Object { [string]$_.id })
    $extra.assignmentCandidates=@($policy.candidates | ForEach-Object { [ordered]@{ id=[string]$_.id; provider=[string]$_.provider; model=[string]$_.model; taskType=[string]$_.taskType } })
    $extra.attachmentIds=@($Attachments | ForEach-Object { [string]$_.id })
    if (-not [string]::IsNullOrWhiteSpace($RoutingReason)) { $extra.routingContext = [string]$RoutingReason }
    if (@($Attachments).Count -gt 0) { $extra.media = @(Get-OrchThreadAttachmentPublicMetadata $Attachments) }
    if ($lineage.ok) { $extra.parentMessageId=$lineage.messageId; $extra.parentClientSendId=$lineage.clientSendId }
    if (-not [string]::IsNullOrWhiteSpace($RetryOf) -and $lineage.ok) { $extra.retryOf=$RetryOf; $extra.retryClientSendId=$RetryClientSendId }
    $posted = Add-OrchThreadMessage -Root $Root -Name $Name -From 'grandplan' -Route 'worker' -Text $Text -Status 'sent' -Id $MessageId -Extra $extra
    $session = Get-OrchThreadWorkerSession -Root $Root -Name $Name -WorkerId $worker
    $attachmentIds = @($Attachments | ForEach-Object { [string]$_.id })
    $pending = [ordered]@{
        messageId=$MessageId; name=$Name; text=$Text; taskFile=$task.Path; lab=$task.Lab; pid=0
        stdoutPath=''; stderrPath=''; startedUtc=(New-OrchThreadUtc)
        route=[string]$availability.provider; provider=[string]$availability.provider; role='worker'; workerId=$worker
        profileId=$worker; requestedProfile=$RequestedProfile; effectiveProfile=$worker; routingReason=$policyReason; routingBasis=[string]$policy.basis; taskType=[string]$policy.taskType
        model=[string]$availability.model; effort=$(if($worker -in @('luna','sol')){(Get-OrchCodexWorkerLaunch $worker).effort}elseif($worker -eq 'antigravity'){(Get-OrchAgyWorkerLaunch).effort}else{''}); sessionId=$session
        attachmentIds=@($attachmentIds); state='prepared'; assignmentAuto=[bool]$WorkerAuto
        assignmentPool=@($policy.candidates | ForEach-Object { [string]$_.id })
        assignmentCandidates=@($policy.candidates | ForEach-Object { [ordered]@{ id=[string]$_.id; provider=[string]$_.provider; model=[string]$_.model; taskType=[string]$_.taskType } })
        requestedWorker=$WorkerId
    }
    if (-not [string]::IsNullOrWhiteSpace($RoutingReason)) { $pending.routingContext = [string]$RoutingReason }
    if ($lineage.ok) { $pending.parentMessageId=$lineage.messageId; $pending.parentClientSendId=$lineage.clientSendId }
    if (-not [string]::IsNullOrWhiteSpace($RetryOf) -and $lineage.ok) { $pending.retryOf=$RetryOf; $pending.retryClientSendId=$RetryClientSendId }
    if ($worker -eq 'local') {
        if (@($Attachments).Count -gt 0) { return [pscustomobject]@{ ok=$false; id=$MessageId; status='refused'; note='local qwen profile has no verified image capability' } }
        if (-not (Test-Path function:Invoke-OrchOllamaChat)) { . (Join-Path $PSScriptRoot 'OrchOllama.ps1') }
        if (-not (Test-Path function:Add-OrchSharedPromptPolicy)) { . (Join-Path $PSScriptRoot 'OrchPromptPolicies.ps1') }
        $systemText = Add-OrchSharedPromptPolicy -Root (Get-OrchPromptPolicyRepoRoot) `
            -Text 'You are a worker. Provide evidence or a result for the Grand Orchestrator. Do not choose or imply user consent, perform gated actions, or claim authority.' `
            -Role 'worker'
        $messages = @(
            [pscustomobject]@{ role='system'; content=$systemText },
            [pscustomobject]@{ role='user'; content=[string]$task.Text }
        )
        $localLaunch = {
            return (Invoke-OrchOllamaChat -Model $availability.model -Messages $messages -TimeoutSec 300 -Root $Root -Backend 'rx6600')
        }.GetNewClosure()
        try {
            $outcome = Invoke-OrchThreadClaimedDispatch -Root $Root -JobId $MessageId -Kind 'thread-worker' -Name $Name `
                -RequestId $RetryClientSendId -MessageId $MessageId -Provider 'local' -Intent $workerIntent -Launch $localLaunch `
                -Pending $pending -Completion 'sync'
        } catch { return [pscustomobject]@{ ok=$false; id=$MessageId; status='failed'; worker=$worker; note=$_.Exception.Message } }
        $pendingPath = Join-Path (Get-OrchThreadDir $Root $Name) ('.pending-' + $MessageId + '.json')
        if (-not [bool]$outcome.Allowed) {
            return [pscustomobject]@{ ok=([string]$outcome.State -eq 'completed'); id=$MessageId; status=[string]$outcome.State; worker=$worker; provider='local'; model=$availability.model; note=[string]$outcome.Reason }
        }
        $reply = $outcome.Result
        if ($null -eq $reply -or -not [bool]$reply.ok) {
            Remove-OrchThreadPending $pendingPath
            $note = if ($null -ne $reply) { [string]$reply.error } else { 'local worker returned no result' }
            return [pscustomobject]@{ ok=$false; id=$MessageId; status='failed'; note=$note; worker=$worker }
        }
        $localExtra = @{ role='worker'; provider='local'; workerId=$worker; model=$availability.model; taskType=[string]$policy.taskType; routingReason=$policyReason; routingBasis=[string]$policy.basis }
        if (-not [string]::IsNullOrWhiteSpace($RoutingReason)) { $localExtra.routingContext = [string]$RoutingReason }
        $result = Add-OrchThreadMessage -Root $Root -Name $Name -From 'worker' -Route 'local' -Text ([string]$reply.reply) `
            -SessionId ([string]$session) -Status 'done' -SourceId ('worker:' + $MessageId) `
            -Extra $localExtra
        Remove-OrchThreadPending $pendingPath
        return [pscustomobject]@{ ok=$true; id=$MessageId; status='sent'; worker=$worker; provider='local'; model=$availability.model; message=$result.Message; reason=$policyReason; routingReason=$policyReason; taskType=[string]$policy.taskType; basis=[string]$policy.basis }
    }
    $launchAction = {
        if ($worker -in @('luna', 'sol')) {
            $codexLaunch = Get-OrchCodexWorkerLaunch $worker
            # The station's Sol coordinator worker is design; the Luna worker stays mechanical.
            $codexTier = if ($worker -eq 'sol') { 'design' } else { 'mechanical' }
            return (Invoke-OrchThreadCodex -Root $Root -Name $Name -TaskFile $task.Path -Lab $task.Lab -TimeoutSec 3600 -MessageId $MessageId `
                -SessionId $session -Model $codexLaunch.model -Effort $codexLaunch.effort -ProfileId $codexLaunch.profileId -Tier $codexTier -Role 'worker' -Address $Name -Attachments $paths)
        }
        if ($worker -eq 'antigravity') {
            if (-not (Test-Path function:Invoke-OrchThreadAgy)) { . (Join-Path $PSScriptRoot 'OrchThreadsAgy.ps1') }
            $agyLaunch = Get-OrchAgyWorkerLaunch
            return (Invoke-OrchThreadAgy -Root $Root -Name $Name -TaskFile $task.Path -Lab $task.Lab -TimeoutSec 3600 -MessageId $MessageId `
                -SessionId $session -Model $agyLaunch.model -Effort $agyLaunch.effort -ProfileId $agyLaunch.profileId -Tier 'mechanical' -Role 'worker' -Address $Name -Attachments $paths)
        }
        return (Invoke-OrchThreadDeepSeek -Root $Root -Name $Name -TaskFile $task.Path -Lab $task.Lab -TimeoutSec 3600 -MessageId $MessageId -SessionId $session)
    }.GetNewClosure()
    try {
        $outcome = Invoke-OrchThreadClaimedDispatch -Root $Root -JobId $MessageId -Kind 'thread-worker' -Name $Name `
            -RequestId $RetryClientSendId -MessageId $MessageId -Provider ([string]$availability.provider) `
            -Intent $workerIntent -Launch $launchAction -Pending $pending -Completion 'async'
    } catch { return [pscustomobject]@{ ok=$false; id=$MessageId; status='failed'; worker=$worker; note=$_.Exception.Message } }
    if (-not [bool]$outcome.Allowed) {
        $state = [string]$outcome.State
        $ok = ($state -eq 'running' -or $state -eq 'completed')
        $status = if ($state -eq 'running') { 'sent' } else { $state }
        return [pscustomobject]@{ ok=$ok; id=$MessageId; status=$status; worker=$worker; provider=[string]$availability.provider; model=[string]$availability.model; note=[string]$outcome.Reason }
    }
    $launch = $outcome.Result
    $pidValue = 0
    if ($null -ne $launch -and $null -ne $launch.PSObject.Properties['pid']) { $pidValue = [int]$launch.pid }
    return [pscustomobject]@{ ok=$true; id=$MessageId; status='sent'; worker=$worker; provider=[string]$availability.provider; model=[string]$availability.model; pid=$pidValue; reason=$policyReason; routingReason=$policyReason; taskType=[string]$policy.taskType; basis=[string]$policy.basis }
}
