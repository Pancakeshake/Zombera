# OrchThreadActions.ps1 - run a GrandPlan reply's whitelist through the manager rules.
# Windows PowerShell 5.1 only. thread-send is handled here; every other action is handed
# to OrchManagerActions.ps1's validator/executor, never re-implemented.

if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Add-OrchThreadMessage)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Invoke-OrchManagerAction)) { . (Join-Path $PSScriptRoot 'OrchManagerActions.ps1') }
if (-not (Test-Path function:Get-OrchMode)) { . (Join-Path $PSScriptRoot 'OrchMode.ps1') }
if (-not (Test-Path function:Read-OrchThreadActionLedger)) { . (Join-Path $PSScriptRoot 'OrchThreadActionLedger.ps1') }

function New-OrchThreadActionResult {
    param([string] $Kind, [string] $Status, [string] $Reason = '', [string] $Detail = '')
    return [pscustomobject]@{ Kind = $Kind; Status = $Status; Reason = $Reason; Detail = $Detail }
}

function Write-OrchThreadShadow {
    param([string] $Root, $Results)
    $dir = Join-Path $Root 'shadow'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $stamp = (New-OrchThreadUtc).Replace(':', '-').Replace('.', '-')
    $path = Join-Path $dir ($stamp + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.json')
    $record = [ordered]@{ utc = (New-OrchThreadUtc); mode = 'shadow'; actions = @($Results) }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $record -Depth 10) + "`n")
    return $path
}

function Add-OrchThreadActionResultLine {
    param([string] $Root, $Result, [string] $SourceId)
    $kind = [string]$Result.Kind
    if ([string]::IsNullOrWhiteSpace($kind)) { $kind = 'action' }
    $line = 'action ' + $kind + ': ' + [string]$Result.Status
    if (-not [string]::IsNullOrWhiteSpace([string]$Result.Reason)) { $line += ' ' + [string]$Result.Reason }
    elseif (-not [string]::IsNullOrWhiteSpace([string]$Result.Detail)) { $line += ' ' + [string]$Result.Detail }
    if ([string]::IsNullOrWhiteSpace($SourceId)) { $SourceId = 'action:' + [guid]::NewGuid().ToString('N') }
    return (Add-OrchThreadSystem -Root $Root -Name 'grandplan' -Text $line -SourceId $SourceId)
}

# Validate and run one parsed actions block. In claude mode nothing runs; in shadow mode
# every action is recorded under shadow\ only; in deepseek mode thread-send starts a
# worker chosen from the checked pool, and the rest go through Invoke-OrchManagerAction.
# Resolve the frozen original-human upload IDs immediately before a NEW pending
# worker start. Completed/uncertain/legacy replays never reach this function call.
function Resolve-OrchThreadFrozenAttachments {
    param([string] $Root, $InputContext, [string] $ParentMessageId, [string] $ParentClientSendId)
    if ($null -eq $InputContext) { return @() }
    $imageError = [string]$InputContext.error
    if (-not [string]::IsNullOrWhiteSpace($imageError)) {
        throw ('original image input is unavailable (' + $imageError + ')')
    }
    $ids = @($InputContext.imageIds)
    if ($ids.Count -eq 0) { return @() }
    $frozenParent = [string]$InputContext.parentMessageId
    $frozenClient = [string]$InputContext.parentClientSendId
    if ([string]::IsNullOrWhiteSpace($frozenParent) -or [string]::IsNullOrWhiteSpace($frozenClient)) {
        throw 'original image lineage is unavailable'
    }
    if ((-not [string]::IsNullOrWhiteSpace($ParentMessageId) -and $ParentMessageId -cne $frozenParent) -or
        (-not [string]::IsNullOrWhiteSpace($ParentClientSendId) -and $ParentClientSendId -cne $frozenClient)) {
        throw 'original image lineage changed'
    }
    if (-not (Test-Path function:Resolve-OrchChatUploadIds)) {
        . (Join-Path $PSScriptRoot 'OrchChatUploads.ps1')
    }
    $resolved = @(Resolve-OrchChatUploadIds -Root $Root -Ids $ids)
    if ($resolved.Count -ne $ids.Count) { throw 'original image input could not be resolved completely' }
    for ($i = 0; $i -lt $ids.Count; $i++) {
        if ([string]$resolved[$i].id -cne [string]$ids[$i]) { throw 'original image input resolved to different media' }
    }
    return @($resolved)
}

function Invoke-OrchThreadActionOnce {
    param([string] $Root, $Action, [string] $Mode, [string] $ParentMessageId, [string] $ParentClientSendId,
        [string] $WorkerMessageId, $InputContext = $null)
    $kind = [string]$Action.action
    if ($mode -eq 'claude') { return (New-OrchThreadActionResult $kind 'refused' 'claude mode: managers do nothing') }
    if ($kind -eq 'thread-send') {
        if ($mode -eq 'shadow') { return (New-OrchThreadActionResult $kind 'shadow' '' ('would thread-send ' + [string]$Action.name)) }
        $text = [string]$Action.text
        if ([string]::IsNullOrWhiteSpace($text)) { return (New-OrchThreadActionResult $kind 'refused' 'refused: thread-send text is empty') }
        $unsupported = @()
        foreach ($field in @('attachmentIds', 'attachments', 'imageIds', 'images', 'image', 'media',
            'path', 'paths', 'replyTo', 'sourceId', 'parentMessageId', 'parentClientSendId')) {
            if ($null -eq $Action.PSObject.Properties[$field]) { continue }
            $value = $Action.$field
            if ($null -eq $value) { continue }
            if ($value -is [string] -and [string]::IsNullOrWhiteSpace($value)) { continue }
            if ($value -is [System.Collections.IEnumerable] -and $value -isnot [string] -and @($value).Count -eq 0) { continue }
            $unsupported += $field
        }
        if ($unsupported.Count -gt 0) {
            return (New-OrchThreadActionResult $kind 'refused' ('refused: thread-send does not accept model-supplied ' + ($unsupported -join ',')))
        }
        $attachments = @()
        try { $attachments = @(Resolve-OrchThreadFrozenAttachments -Root $Root -InputContext $InputContext -ParentMessageId $ParentMessageId -ParentClientSendId $ParentClientSendId) }
        catch { return (New-OrchThreadActionResult $kind 'refused' ('refused: ' + $_.Exception.Message)) }
        try { if (-not (Test-Path function:Start-OrchThreadWorkerTurn)) { . (Join-Path $PSScriptRoot 'OrchWorkerRouting.ps1') } }
        catch { return (New-OrchThreadActionResult $kind 'refused' ('worker routing unavailable: ' + $_.Exception.Message)) }
        try { $config = Read-OrchProfileConfig $Root }
        catch { return (New-OrchThreadActionResult $kind 'refused' ('worker configuration unavailable: ' + $_.Exception.Message)) }
        $selectedWorker = ''
        if ($null -ne $Action.PSObject.Properties['worker']) { $selectedWorker = [string]$Action.worker }
        try {
            $sent = Start-OrchThreadWorkerTurn -Root $Root -Name ([string]$Action.name) -Text $text -MessageId $WorkerMessageId `
                -WorkerId $selectedWorker -WorkerAuto ([bool]$config.workerAuto) -Workers @($config.workers) `
                -RequestedProfile 'worker-pool' -RoutingReason 'Grand Orchestrator thread-send action' `
                -ParentMessageId $ParentMessageId -ParentClientSendId $ParentClientSendId -Attachments @($attachments)
        } catch { return (New-OrchThreadActionResult $kind 'uncertain' ('dispatch outcome unknown: ' + $_.Exception.Message)) }
        try { if (Test-Path function:Add-OrchManagerEvent) { $null = Add-OrchManagerEvent $Root 'thread.send' @{ name = [string]$Action.name; to = [string]$Action.name; text = $text } 'grandplan' } } catch { }
        $status = [string]$sent.status
        if ($status -eq 'sent' -or $status -eq 'held') {
            $detail = 'posted to ' + [string]$Action.name + ' status=' + $status
            $why = [string]$sent.reason
            $reason = $detail
            if (-not [string]::IsNullOrWhiteSpace($why)) { $reason += '; why: ' + $why }
            return (New-OrchThreadActionResult $kind 'executed' $reason $detail)
        }
        if ($status -eq 'failed' -or [string]::IsNullOrWhiteSpace($status)) { return (New-OrchThreadActionResult $kind 'uncertain' ('dispatch outcome unknown: ' + [string]$sent.note)) }
        return (New-OrchThreadActionResult $kind $status ([string]$sent.note))
    }
    try {
        if ($mode -eq 'shadow') { return (Invoke-OrchManagerAction -Root $Root -Action $Action -Shadow) }
        return (Invoke-OrchManagerAction -Root $Root -Action $Action)
    } catch { return (New-OrchThreadActionResult $kind 'uncertain' ('action outcome unknown: ' + $_.Exception.Message)) }
}

function Invoke-OrchThreadActions {
    param([string] $Root, $Actions, [string] $SourceId = '', [string] $ParentMessageId = '',
        [string] $ParentClientSendId = '', [switch] $LegacyReply, $InputContext = $null)
    $list = @()
    if ($Actions -is [string]) {
        if (Test-Path function:Get-OrchThreadActionBlock) {
            $block = Get-OrchThreadActionBlock ([string]$Actions)
            $list = @($block.actions)
        }
    } elseif ($Actions -is [System.Collections.IDictionary] -and $Actions.Contains('actions')) { $list = @($Actions['actions']) }
    elseif ($null -ne $Actions -and $null -ne $Actions.PSObject.Properties['actions']) { $list = @($Actions.actions) }
    else { $list = @($Actions) }
    $list = @($list | Where-Object { $null -ne $_ })
    if ([string]::IsNullOrWhiteSpace($SourceId)) { $SourceId = 'actions:' + [guid]::NewGuid().ToString('N') }
    $mode = 'claude'
    try { $mode = Get-OrchMode $Root } catch { $mode = 'claude' }
    if ($list.Count -eq 0) { return [pscustomobject]@{ mode=$mode; actions=@(); shadow=''; attemptedCount=0; recoveredCount=0; repairedLines=0 } }
    $prepared = Read-OrchThreadActionLedger -Root $Root -SourceId $SourceId -Actions $list -Legacy ([bool]$LegacyReply) `
        -InputContext $InputContext -ParentMessageId $ParentMessageId -ParentClientSendId $ParentClientSendId
    $mutex = Enter-OrchThreadActionLedgerMutex $prepared.Path
    try {
        if (([IO.FileInfo]$prepared.Path).Length -gt 262144) { throw 'action ledger exceeds size limit' }
        $ledger = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($prepared.Path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        Assert-OrchThreadActionLedgerRecord -Root $Root -Path $prepared.Path -Ledger $ledger -SourceId $SourceId -Actions $list `
            -ParentMessageId $ParentMessageId -ParentClientSendId $ParentClientSendId
    $frozenInput = $null
    if ([int]$ledger.version -eq 2 -and $null -ne $ledger.PSObject.Properties['input']) { $frozenInput = $ledger.input }
    if ($null -ne $frozenInput) {
        $frozenParent = [string]$frozenInput.parentMessageId
        $frozenClient = [string]$frozenInput.parentClientSendId
        if (-not [string]::IsNullOrWhiteSpace($frozenParent)) { $ParentMessageId = $frozenParent }
        if (-not [string]::IsNullOrWhiteSpace($frozenClient)) { $ParentClientSendId = $frozenClient }
    }
    $results = @()
    $attemptedCount = 0; $recoveredCount = 0; $repairedLines = 0
    $index = 0
    foreach ($action in $list) {
        $index++
        $entry = $ledger.actions[$index - 1]
        $wasCompleted = [string]$entry.state -eq 'completed'
        $kind = [string]$action.action
        if ($index -gt 5 -and [string]$entry.state -eq 'pending') { $r = New-OrchThreadActionResult $kind 'refused' 'at most 5 actions per reply'; $entry.state='completed'; $entry.result=$r; Save-OrchThreadActionLedger $Root $prepared.Path $ledger }
        elseif ([string]$entry.state -eq 'started') { $entry.state='uncertain'; $entry.result=(New-OrchThreadActionResult $kind 'uncertain' 'dispatch was interrupted after it started; not retried'); Save-OrchThreadActionLedger $Root $prepared.Path $ledger; $r=$entry.result; $recoveredCount++ }
        elseif ([string]$entry.state -eq 'pending') {
            $attemptedCount++
            $entry.state='started'; Save-OrchThreadActionLedger $Root $prepared.Path $ledger
            $r = Invoke-OrchThreadActionOnce -Root $Root -Action $action -Mode $mode -ParentMessageId $ParentMessageId `
                -ParentClientSendId $ParentClientSendId -WorkerMessageId ([string]$entry.workerMessageId) -InputContext $frozenInput
            if ([string]$r.Status -eq 'uncertain') { $entry.state='uncertain' } else { $entry.state='completed' }
            $entry.result=$r; Save-OrchThreadActionLedger $Root $prepared.Path $ledger
        }
        elseif ([string]$entry.state -eq 'legacy-unknown') { $r=New-OrchThreadActionResult $kind 'unknown' 'legacy action result unavailable; not replayed' }
        elseif ([string]$entry.state -eq 'completed') { $r=$entry.result }
        elseif ([string]$entry.state -eq 'uncertain') { $r=$entry.result }
        else { throw 'action ledger has invalid state' }
        $results += $r
        if ([string]$entry.state -in @('completed','uncertain','legacy-unknown')) {
            $line = Add-OrchThreadActionResultLine -Root $Root -Result $r -SourceId ($SourceId + ':action:' + [string]$index)
            if ($wasCompleted -and [string]$entry.state -eq 'completed' -and $null -ne $line -and $line.PSObject.Properties['Added'] -and [bool]$line.Added) { $repairedLines++ }
        }
        if ([string]$entry.state -in @('uncertain','legacy-unknown')) {
            $detail = if ([string]$entry.state -eq 'uncertain') { 'action ' + [string]$index + ' outcome is uncertain; later actions remain pending and were not run' } else { 'legacy action ' + [string]$index + ' lacks result evidence; later actions were not replayed' }
            $recoveryLine = Add-OrchThreadActionResultLine -Root $Root -Result (New-OrchThreadActionResult 'recovery' ([string]$entry.state) $detail) -SourceId ($SourceId + ':recovery')
            if ([string]$entry.state -eq 'legacy-unknown' -and $null -ne $recoveryLine -and $recoveryLine.PSObject.Properties['Added'] -and [bool]$recoveryLine.Added) { $recoveredCount++ }
            break
        }
    }
    $shadowPath = ''
    if ($mode -eq 'shadow' -and $list.Count -gt 0) {
        try { $shadowPath = Write-OrchThreadShadow -Root $Root -Results $results } catch { }
    }
    return [pscustomobject]@{ mode = $mode; actions = @($results); shadow = $shadowPath; attemptedCount=$attemptedCount; recoveredCount=$recoveredCount; repairedLines=$repairedLines }
    } finally { Exit-OrchThreadActionLedgerMutex $mutex }
}
