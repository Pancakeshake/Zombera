# OrchFleetBooking.ps1 - fleet editor booking: validate runner/gates, record queue.book,
# notify the configured Queue chat once.

if (-not (Test-Path function:Set-OrchFleetJobField)) { . (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1') }
if (-not (Test-Path function:Get-OrchBookingData)) { . (Join-Path $PSScriptRoot 'OrchQueueGo.ps1') }
if (-not (Test-Path function:Send-OrchMailMessage)) { . (Join-Path $PSScriptRoot 'OrchMailbox.ps1') }
if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

function Get-OrchFleetQueueChat {
    param([string] $Root)
    $config = Read-OrchFleetConfig $Root
    if ($null -eq $config) { return '' }
    if ($null -eq $config.PSObject.Properties['queueChat']) { return '' }
    return ([string]$config.queueChat).Trim()
}

function Test-OrchFleetQueueEvent {
    param([string] $Root, [string] $Command, [string] $BookingId)
    if ([string]::IsNullOrWhiteSpace($BookingId)) { return $false }
    $store = Read-OrchStore $Root
    foreach ($evt in @($store.Events)) {
        if ($null -eq $evt) { continue }
        if ([string]$evt.cmd -ceq $Command -and [string]$evt.bookingId -ceq $BookingId) { return $true }
    }
    return $false
}

function New-OrchFleetEditorBooking {
    param([string] $Root, $Job)
    $id = 'fleet-' + [string]$Job.id
    $gate = Test-OrchBookingGates ([string]$Job.taskFile)
    if (-not $gate.ok) {
        Set-OrchFleetJobField $Job 'state' 'booking-refused'
        Set-OrchFleetJobField $Job 'bookingId' ''
        Set-OrchFleetRefusal $Root $Job ([string]$gate.reason)
        $detail = ([string]$gate.reason) -replace '^booking has ', ''
        return [pscustomobject]@{
            Id = ''; Refused = $true; Reason = [string]$gate.reason
            Text = "refused: fleet job $($Job.id) editor task $detail; add 'runner:' and 'gates:' lines to the task file"
            Runner = ''; Gates = @()
        }
    }
    $data = $gate.data
    $null = Add-OrchFleetEventRaw $Root 'queue.book' ([ordered]@{
        id = $id; owner = [string]$Job.area; kind = 'editor'; booking = [string]$Job.taskFile
        runner = [string]$data.runner; gates = @($data.gates); note = 'fleet booking request'
    })
    Set-OrchFleetJobField $Job 'state' 'booking'
    Set-OrchFleetJobField $Job 'bookingId' $id
    return [pscustomobject]@{
        Id = $id; Refused = $false; Reason = ''
        Text = "booked $id area=$($Job.area) runner=$($data.runner) gates=$(@($data.gates) -join ',')"
        Runner = [string]$data.runner; Gates = @($data.gates)
    }
}

function Send-OrchFleetBookingNote {
    param([string] $Root, $Job, $Booking)
    $bookingId = [string]$Booking.Id
    if ([string]::IsNullOrWhiteSpace($bookingId)) { return '' }
    $chat = Get-OrchFleetQueueChat $Root
    if ([string]::IsNullOrWhiteSpace($chat)) {
        if (-not (Test-OrchFleetQueueEvent $Root 'fleet.queue-unaddressed' $bookingId)) {
            $lock = Enter-OrchLock $Root
            try {
                if (-not (Test-OrchFleetQueueEvent $Root 'fleet.queue-unaddressed' $bookingId)) {
                    $null = Add-OrchFleetEventRaw $Root 'fleet.queue-unaddressed' ([ordered]@{
                        id = [string]$Job.id; area = [string]$Job.area; bookingId = $bookingId; taskFile = [string]$Job.taskFile
                    })
                    $state = Read-OrchFleetState $Root
                    $stored = Find-OrchFleetJob $state ([string]$Job.id)
                    if ($null -ne $stored) { Set-OrchFleetJobField $stored 'queueUnaddressed' $true }
                    Write-OrchFleetState $Root $state
                    Sync-OrchFleetDerived $Root
                }
            } finally { Exit-OrchLock $lock }
        }
        return ''
    }
    # The booking id is the idempotency key: a second tick never sends a second note.
    if (Test-OrchFleetQueueEvent $Root 'fleet.queue-notified' $bookingId) { return '' }
    $gates = @($Booking.Gates)
    $text = @(
        "fleet booking $bookingId",
        "area: $([string]$Job.area)",
        "runner: $([string]$Booking.Runner)",
        "gates: $($gates -join ', ')",
        "task: $([string]$Job.taskFile)"
    ) -join "`n"
    $mailId = ''
    $err = ''
    try { $mailId = [string](Send-OrchMailMessage -Root $Root -From 'fleet' -To $chat -Text $text -Urgent $false) }
    catch { $err = [string]$_.Exception.Message }
    $lock = Enter-OrchLock $Root
    try {
        if ([string]::IsNullOrWhiteSpace($mailId)) {
            if ([string]::IsNullOrWhiteSpace($err)) { $err = 'mail send returned no id' }
            $null = Add-OrchFleetEventRaw $Root 'fleet.queue-notify-failed' ([ordered]@{
                id = [string]$Job.id; area = [string]$Job.area; bookingId = $bookingId; chat = $chat; reason = $err
            })
        } else {
            $null = Add-OrchFleetEventRaw $Root 'fleet.queue-notified' ([ordered]@{
                id = [string]$Job.id; area = [string]$Job.area; bookingId = $bookingId; chat = $chat
                mailId = $mailId; runner = [string]$Booking.Runner; gates = $gates; taskFile = [string]$Job.taskFile
            })
            $state = Read-OrchFleetState $Root
            $stored = Find-OrchFleetJob $state ([string]$Job.id)
            if ($null -ne $stored) {
                Set-OrchFleetJobField $stored 'queueChat' $chat
                Set-OrchFleetJobField $stored 'queueMailId' $mailId
            }
            Write-OrchFleetState $Root $state
        }
        Sync-OrchFleetDerived $Root
    } finally { Exit-OrchLock $lock }
    return $mailId
}
