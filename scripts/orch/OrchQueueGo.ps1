# OrchQueueGo.ps1 - the one queue-go check shared by the CLI and the manager action.
# Windows PowerShell 5.1 only. Read-only: this file never mutates the queue, never starts
# a booking and never writes events. Both callers prefix a refusal with "refused: ".

function Get-OrchBookingData {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) {
        return [pscustomobject]@{ runner = ''; gates = @(); kind = 'commit'; text = '' }
    }
    $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)
    $runner = ''
    $gates = @()
    $kind = 'commit'
    $json = $null
    try { $json = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $json = $null }
    if ($null -ne $json) {
        if (Test-OrchProp $json 'runner') { $runner = [string]$json.runner }
        if (Test-OrchProp $json 'gates') { $gates = @($json.gates | ForEach-Object { [string]$_ }) }
        if (Test-OrchProp $json 'kind') { $kind = [string]$json.kind }
    } else {
        $m = [regex]::Match($text, '(?im)^\s*runner\s*:\s*(.+?)\s*$')
        if ($m.Success) { $runner = $m.Groups[1].Value.Trim() }
        $inGates = $false
        foreach ($line in @($text -split "`r?`n")) {
            if ($line -match '(?im)^\s*gates?\s*:\s*$') { $inGates = $true; continue }
            if ($inGates -and $line -match '^\s*[-*]\s+(.+?)\s*$') { $gates += $Matches[1].Trim() }
            elseif ($inGates -and $line -match '^\s*\d+[.)]\s+(.+?)\s*$') { $gates += $Matches[1].Trim() }
            elseif ($inGates -and $line -match '^\S') { $inGates = $false }
        }
        $m = [regex]::Match($text, '(?im)^\s*kind\s*:\s*(editor|commit|blender)\s*$')
        if ($m.Success) { $kind = $m.Groups[1].Value.ToLowerInvariant() }
    }
    $gates = @($gates | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) })
    if ($kind -notin @('editor', 'commit', 'blender')) { $kind = 'commit' }
    if ($runner -and $kind -eq 'commit') { $kind = 'editor' }
    return [pscustomobject]@{ runner = $runner; gates = $gates; kind = $kind; text = $text }
}

function Test-OrchBookingGates {
    param([string] $Path)
    $data = Get-OrchBookingData $Path
    if ([string]::IsNullOrWhiteSpace($data.runner)) { return [pscustomobject]@{ ok = $false; reason = 'booking has no runner' } }
    if (@($data.gates).Count -eq 0) { return [pscustomobject]@{ ok = $false; reason = 'booking has no machine-checkable gates' } }
    return [pscustomobject]@{ ok = $true; reason = ''; data = $data }
}

# Read-only validation for queue-go. Returns ok/reason/booking/path and never mutates
# state; the CLI and the manager action both decide and act from this same result.
function Get-OrchQueueGoValidation {
    param([string] $Root, $State, [string] $Id)
    if ([string]::IsNullOrWhiteSpace($Id)) {
        return [pscustomobject]@{ ok = $false; reason = 'queue-go needs a bookingId'; booking = $null; path = '' }
    }
    $booking = $null
    foreach ($b in @($State.bookings)) { if ([string]$b.id -ceq $Id) { $booking = $b } }
    if ($null -eq $booking) {
        return [pscustomobject]@{ ok = $false; reason = "unknown booking '$Id'"; booking = $null; path = '' }
    }
    if ([string]$booking.state -ne 'booked') {
        return [pscustomobject]@{ ok = $false; reason = "booking '$Id' is not booked"; booking = $booking; path = '' }
    }
    if (@($State.holds).Count -gt 0) {
        return [pscustomobject]@{ ok = $false; reason = 'queue-go during a hold'; booking = $booking; path = '' }
    }
    foreach ($b in @($State.bookings)) {
        if ([string]$b.id -cne $Id -and [string]$b.state -eq 'holding') {
            return [pscustomobject]@{ ok = $false; reason = "slot is held by booking '$([string]$b.id)'"; booking = $booking; path = '' }
        }
    }
    $bookingPath = [string]$booking.booking
    if (-not [IO.Path]::IsPathRooted($bookingPath) -and -not [string]::IsNullOrWhiteSpace($bookingPath)) {
        if (Test-Path function:Get-OrchManagerAreaLab) {
            $ownerLab = Get-OrchManagerAreaLab $Root ([string]$booking.owner)
            if (-not [string]::IsNullOrWhiteSpace($ownerLab)) { $bookingPath = Join-Path $ownerLab $bookingPath }
        }
    }
    $gate = Test-OrchBookingGates $bookingPath
    if (-not $gate.ok) {
        return [pscustomobject]@{ ok = $false; reason = [string]$gate.reason; booking = $booking; path = $bookingPath }
    }
    $bookingData = Get-OrchBookingData $bookingPath
    $slotMatch = [regex]::Match([string]$bookingData.runner, '^orch slot run\s+-Booking\s+(.+)$')
    if ($slotMatch.Success) {
        if (-not (Test-Path function:Test-OrchSlotBookingData)) { . (Join-Path $PSScriptRoot 'OrchSlot.ps1') }
        $slotValue = $slotMatch.Groups[1].Value.Trim()
        if ($slotValue.Length -ge 2 -and (($slotValue.StartsWith('"') -and $slotValue.EndsWith('"')) -or
                ($slotValue.StartsWith("'") -and $slotValue.EndsWith("'")))) {
            $slotValue = $slotValue.Substring(1, $slotValue.Length - 2)
        }
        $slotPath = $slotValue
        if (-not [IO.Path]::IsPathRooted($slotPath)) {
            $slotPath = Join-Path ([IO.Path]::GetDirectoryName($bookingPath)) $slotPath
        }
        $slot = Test-OrchSlotBookingData -Path $slotPath -RepoRoot (Get-OrchLiveRepoRoot) -Gates @($bookingData.gates)
        if (-not $slot.ok) {
            return [pscustomobject]@{ ok = $false; reason = ('slot booking: ' + (@($slot.reasons) -join '; ')); booking = $booking; path = $bookingPath }
        }
    }
    return [pscustomobject]@{ ok = $true; reason = ''; booking = $booking; path = $bookingPath }
}
