# OrchChatSendRecovery.ps1 - reconcile an incomplete chat-send nonce from server-owned
# job, pending and terminal evidence. It never invokes Execute and never launches.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Read-OrchDispatchJournal)) { . (Join-Path $PSScriptRoot 'OrchDispatchJournal.ps1') }
if (-not (Test-Path function:Read-OrchThreadMessagesTail)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Read-OrchThreadPending)) { . (Join-Path $PSScriptRoot 'OrchThreadsTurns.ps1') }

function Test-OrchChatRecoverySafeFile {
    param([string] $Root, [string] $Path)
    if (-not (Test-OrchDispatchSafePath $Root $Path)) { return $false }
    try { return ((([IO.File]::GetAttributes($Path)) -band [IO.FileAttributes]::ReparsePoint) -eq 0) } catch { return $false }
}

function Read-OrchChatRecoveryPending {
    param([string] $Root, [string] $Name, [string] $MessageId)
    if ([string]::IsNullOrWhiteSpace($Name) -or -not (Test-Path function:Get-OrchThreadDir)) { return $null }
    try {
        $dir = Get-OrchThreadDir $Root $Name
        $path = Join-Path $dir ('.pending-' + $MessageId + '.json')
        if (-not [IO.File]::Exists($path)) { return $null }
        if (-not (Test-OrchChatRecoverySafeFile $Root $path)) { return $null }
        return (Read-OrchThreadPending $path)
    } catch { return $null }
}

function Get-OrchChatRecoveryRows {
    param([string] $Root, [string] $Name)
    try { return @(Read-OrchThreadMessagesTail -Root $Root -Name $Name -Last 2000 -MaxBytes 1048576) } catch { return @() }
}

function Find-OrchChatRecoveryRow {
    param($Rows, [string] $MessageId)
    foreach ($row in @($Rows)) {
        if ([string]$row.id -ceq $MessageId) { return $row }
    }
    return $null
}

function Find-OrchChatRecoverySystemRow {
    param($Rows, [string] $MessageId)
    foreach ($name in @('run-failed:', 'run-interrupted:', 'run-unknown:', 'run-not-started:')) {
        $want = $name + $MessageId
        foreach ($row in @($Rows)) {
            if ([string]$row.from -ceq 'system' -and [string]$row.sourceId -ceq $want) { return $row }
        }
    }
    return $null
}

function New-OrchChatRecoveredReceipt {
    param([string] $ClientSendId, [string] $ServerMessageId, [string] $Status, [bool] $Ok, [string] $Note, $Row = $null)
    $receipt = [ordered]@{
        ok = $Ok; action = 'chat-send'; clientSendId = $ClientSendId
        id = $ServerMessageId; serverMessageId = $ServerMessageId; status = $Status; note = $Note
    }
    if ($null -ne $Row) {
        $route = [string]$Row.route
        if (-not [string]::IsNullOrWhiteSpace($route)) { $receipt.route = $route }
        $provider = [string]$Row.provider
        if (-not [string]::IsNullOrWhiteSpace($provider)) { $receipt.provider = $provider }
        $retryOf = [string]$Row.retryOf
        if (-not [string]::IsNullOrWhiteSpace($retryOf)) { $receipt.kind = 'chat-job'; $receipt.retryOf = $retryOf }
    }
    return (ConvertTo-OrchChatSendReceipt -Receipt $receipt -ClientSendId $ClientSendId -ServerMessageId $ServerMessageId)
}

# Returns Receipt plus Complete (persist this receipt) and State. Ambiguous or
# not-started outcomes stay checking so later durable evidence can still converge.
function Resolve-OrchChatSendRecovery {
    param([string] $Root, [string] $ClientSendId, [string] $ServerMessageId, [string] $Name, [string] $PayloadHash = '', [bool] $Active = $false)
    $result = [pscustomobject]@{ Receipt=$null; Complete=$false; State='unknown'; Reason='' }
    $record = $null
    try { $record = Read-OrchChatSendNonce -Root $Root -ClientSendId $ClientSendId } catch { $record = $null }
    if ($null -eq $record) {
        $result.Reason = 'no durable reservation is readable'
        if ($Active) {
            $result.State = 'checking'
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $ServerMessageId 'checking' $true 'the original request is still executing; it will not be launched again')
        }
        return $result
    }
    if ($null -ne $record.PSObject.Properties['receipt'] -and $null -ne $record.receipt) {
        $result.Receipt = ConvertTo-OrchChatSendReceipt -Receipt $record.receipt -ClientSendId $ClientSendId -ServerMessageId ([string]$record.serverMessageId)
        $result.Complete = $false; $result.State = [string]$record.status
        return $result
    }
    $id = [string]$record.serverMessageId
    if ([string]::IsNullOrWhiteSpace($id)) { $id = [string]$record.messageId }
    if ([string]::IsNullOrWhiteSpace($id)) { $id = $ServerMessageId }
    $threadName = [string]$record.name
    if ([string]::IsNullOrWhiteSpace($threadName)) { $threadName = $Name }
    if ([string]::IsNullOrWhiteSpace($id) -or -not (Test-OrchDispatchJobId $id)) {
        $result.Reason = 'the reservation has no usable stable job id'
        if ($Active) {
            $result.State = 'checking'
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'checking' $true 'the original request is still executing; it will not be launched again')
        } else {
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'unknown' $false 'the accepted request has no reconcilable job identity; it will not be launched again')
        }
        return $result
    }
    $journal = $null
    try { $journal = Get-OrchDispatchJobStatus -Root $Root -JobId $id } catch { $journal = $null }
    $rows = @(Get-OrchChatRecoveryRows -Root $Root -Name $threadName)
    $row = Find-OrchChatRecoveryRow $rows $id
    $system = Find-OrchChatRecoverySystemRow $rows $id
    $pending = Read-OrchChatRecoveryPending -Root $Root -Name $threadName -MessageId $id
    $state = ''
    if ($null -ne $journal -and $journal.exists -and -not $journal.corrupt) { $state = [string]$journal.state }
    # The execution lease is authoritative while the original is still running. Do not
    # turn its in-flight prepared/dispatching record into a false unknown or not-started.
    if ($Active -and $state -notin @('completed', 'failed', 'running')) {
        $result.State = 'checking'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'checking' $true 'the original request is still executing; it will not be launched again' $row)
        return $result
    }
    if ($state -eq 'completed') {
        $result.State = 'completed'; $result.Complete = $true
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'completed' $true 'recovered from the durable completed job record' $row)
        return $result
    }
    if ($state -eq 'failed') {
        $result.State = 'failed'; $result.Complete = $true
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'failed' $false 'recovered from the durable failed job record; no automatic retry was started' $row)
        return $result
    }
    if ($state -eq 'interrupted') {
        $result.State = 'interrupted'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'interrupted' $false 'the original launch ended without a terminal result; it will not be launched again' $row)
        return $result
    }
    if ($state -eq 'unknown' -or $state -eq 'invalid') {
        $result.State = 'unknown'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'unknown' $false 'the launch boundary is uncertain; the original job will not be launched again' $row)
        return $result
    }
    if ($state -eq 'dispatching') {
        $result.State = 'dispatching'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'dispatching' $false 'the dispatch claim exists but no running identity was recorded; awaiting reconciliation, no second launch' $row)
        return $result
    }
    if ($state -eq 'prepared' -or $state -eq 'not-started') {
        $result.State = 'not-started'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'not-started' $false 'the request was accepted but no provider was started; safe recovery is a new request or an explicit operator reconciliation, never an automatic replay' $row)
        return $result
    }
    if ($state -eq 'running') {
        $result.State = 'running'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'running' $true 'a matching provider identity was recorded; the original job is still tracked' $row)
        return $result
    }
    # Legacy evidence without a journal.
    if ($null -ne $pending) {
        $pendingState = [string]$pending.state
        if ($pendingState -eq 'prepared' -or $pendingState -eq 'not-started') {
            $result.State = 'not-started'
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'not-started' $false 'the request was accepted but no provider was started; safe recovery is a new request or an explicit operator reconciliation, never an automatic replay' $row)
            return $result
        }
        $procId = 0
        if ($null -ne $pending.PSObject.Properties['pid']) { [int]::TryParse([string]$pending.pid, [ref]$procId) | Out-Null }
        $verified = $false
        if ($procId -gt 0) {
            try {
                $table = @(Get-OrchChatOpsProcessTable -Root $Root)
                $bound = $true
                if (-not (Test-OrchUnderTestState $Root)) { $bound = ($table.Count -gt 0) }
                $identity = Test-OrchChatRecordedProcess -ProcId $procId -StartedLowerUtc ([string]$pending.startedLowerBoundUtc) `
                    -ProcessCreationUtc ([string]$pending.processCreationUtc) -ProcessStartTicks ([string]$pending.processStartTicks) `
                    -ExpectedPath ([string]$pending.processExpectedPath) -Marker ([string]$pending.processMarker) `
                    -ProcessTable $table -TableBound $bound
                $verified = [bool]$identity.verified
            } catch { $verified = $false }
        }
        if ($verified) {
            $result.State = 'running'
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'running' $true 'a matching provider identity is still live; the original job is still tracked' $row)
            return $result
        }
        $result.State = 'interrupted'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'interrupted' $false 'the tracked provider is not verifiably live and no terminal result is readable; it will not be launched again' $row)
        return $result
    }
    if ($null -ne $system) {
        $source = [string]$system.sourceId
        if ($source.StartsWith('run-failed:')) {
            $result.State = 'failed'; $result.Complete = $true
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'failed' $false 'recovered from the recorded terminal failure; no automatic retry was started' $row)
            return $result
        }
        if ($source.StartsWith('run-interrupted:')) {
            $result.State = 'interrupted'
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'interrupted' $false 'the original launch ended without a terminal result; it will not be launched again' $row)
            return $result
        }
        if ($source.StartsWith('run-not-started:')) {
            $result.State = 'not-started'
            $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'not-started' $false 'no provider was started; safe recovery is a new request or an explicit operator reconciliation, never an automatic replay' $row)
            return $result
        }
        $result.State = 'unknown'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'unknown' $false 'the launch outcome is not verifiable; it will not be launched again' $row)
        return $result
    }
    if ($null -ne $row) {
        $result.State = 'accepted'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'accepted' $true 'the original send is recorded on the server; no second launch will run' $row)
        return $result
    }
    if ($Active) {
        $result.State = 'checking'
        $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'checking' $true 'the original request is still executing; it will not be launched again')
        return $result
    }
    $result.State = 'unknown'
    $result.Reason = 'no terminal, pending or accepted row is readable'
    $result.Receipt = (New-OrchChatRecoveredReceipt $ClientSendId $id 'unknown' $false 'the original request has no readable outcome yet; it will not be launched again')
    return $result
}
