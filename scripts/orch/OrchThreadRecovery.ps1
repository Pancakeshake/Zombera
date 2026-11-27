# OrchThreadRecovery.ps1 - honest classification of pending jobs that have no terminal
# provider record. It never launches and never turns uncertainty into retry evidence.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchDispatchJobStatus)) { . (Join-Path $PSScriptRoot 'OrchDispatchJournal.ps1') }

function Test-OrchThreadPendingFileSafe {
    param([string] $Root, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $base = [IO.Path]::GetFullPath((Join-Path $Root 'threads')).TrimEnd('\')
        $full = [IO.Path]::GetFullPath($Path)
        if (-not $full.StartsWith($base + '\', [StringComparison]::OrdinalIgnoreCase)) { return $false }
        return (Test-OrchDispatchSafePath -Root $Root -Path $full)
    } catch { return $false }
}

# A provider is known to have started only when the pending record carries a PID or a
# recorded creation identity. A PID alone is not ownership, but it is enough to know the
# old code attempted a start.
function Test-OrchThreadPendingStarted {
    param($Pending)
    if ($null -eq $Pending) { return $false }
    $procId = 0
    if ($null -ne $Pending.PSObject.Properties['pid']) { [int]::TryParse([string]$Pending.pid, [ref]$procId) | Out-Null }
    if ($procId -gt 0) { return $true }
    foreach ($name in @('processCreationUtc', 'processStartTicks')) {
        if ($null -ne $Pending.PSObject.Properties[$name] -and -not [string]::IsNullOrWhiteSpace([string]$Pending.$name)) { return $true }
    }
    return $false
}

# Returns State (not-started|interrupted|unknown) and whether the pending file can be
# retired. Only a prepared/not-started record is provably never dispatched.
function Get-OrchThreadMissingOutcome {
    param([string] $Root, $Pending)
    $id = [string]$Pending.messageId
    $journal = $null
    if (-not [string]::IsNullOrWhiteSpace($id)) {
        try { $journal = Get-OrchDispatchJobStatus -Root $Root -JobId $id } catch { $journal = $null }
    }
    if ($null -ne $journal -and [bool]$journal.corrupt) {
        return [pscustomobject]@{ state='unknown'; reason='the durable dispatch journal is unreadable'; removePending=$false }
    }
    $state = ''
    if ($null -ne $journal -and [bool]$journal.exists) { $state = [string]$journal.state }
    switch ($state) {
        'prepared' { return [pscustomobject]@{ state='not-started'; reason='accepted but never dispatched'; removePending=$true } }
        'not-started' { return [pscustomobject]@{ state='not-started'; reason='the launcher refused before starting a provider'; removePending=$true } }
        'dispatching' { return [pscustomobject]@{ state='unknown'; reason='the dispatch claim was written but no provider identity was recorded'; removePending=$false } }
        'running' { return [pscustomobject]@{ state='interrupted'; reason='the tracked provider is no longer verifiably live'; removePending=$false } }
        'unknown' { return [pscustomobject]@{ state='unknown'; reason='the launch outcome is not verifiable'; removePending=$false } }
        'interrupted' { return [pscustomobject]@{ state='interrupted'; reason='the provider ended without a terminal result'; removePending=$false } }
        'invalid' { return [pscustomobject]@{ state='unknown'; reason='the dispatch journal is unreadable'; removePending=$false } }
    }
    $pendingState = [string]$Pending.state
    if ($pendingState -eq 'prepared' -or $pendingState -eq 'not-started') {
        return [pscustomobject]@{ state='not-started'; reason='accepted but never dispatched'; removePending=$true }
    }
    if (Test-OrchThreadPendingStarted $Pending) {
        return [pscustomobject]@{ state='interrupted'; reason='a provider was started but no terminal result is readable'; removePending=$false }
    }
    return [pscustomobject]@{ state='unknown'; reason='no durable provider identity or terminal result is readable'; removePending=$false }
}

# Explicit terminal failure only. Missing ok/exit fields and guard-shaped refusals are
# not proof of failure and must never become retry-eligible.
function Test-OrchThreadTerminalFailureProof {
    param($Record)
    if ($null -eq $Record) { return $false }
    if ($null -ne $Record.PSObject.Properties['ok'] -and $Record.ok -is [bool] -and -not [bool]$Record.ok) { return $true }
    if ($null -ne $Record.PSObject.Properties['exitCode']) {
        $exit = 0
        if ([int]::TryParse([string]$Record.exitCode, [ref]$exit) -and $exit -ne 0) { return $true }
    }
    foreach ($flag in @('timedOut', 'startHung', 'emptyRun')) {
        if ($null -ne $Record.PSObject.Properties[$flag] -and [bool]$Record.$flag) { return $true }
    }
    foreach ($guardName in @('slotGuard', 'liveGuard')) {
        $guard = $null
        if ($null -ne $Record.PSObject.Properties[$guardName]) { $guard = $Record.$guardName }
        if ($null -ne $guard -and $null -ne $guard.PSObject.Properties['tripped'] -and [bool]$guard.tripped) { return $true }
    }
    foreach ($err in @($Record.errors)) {
        if ([string]$err -match '(?i)dead start|timed out|turn still open|failed turn|live guard|slot rules|empty run') { return $true }
    }
    return $false
}

function Add-OrchThreadOutcomeRow {
    param([string] $Root, [string] $Name, [string] $State, [string] $Reason, [string] $MessageId)
    if ([string]::IsNullOrWhiteSpace($Name)) { return }
    $text = $State + ': ' + $Reason
    $null = Add-OrchThreadSystem -Root $Root -Name $Name -Text $text -SourceId ('run-' + $State + ':' + $MessageId)
}

function Set-OrchThreadDispatchOutcome {
    param([string] $Root, [string] $MessageId, [string] $State, [string] $Reason = '')
    if ([string]::IsNullOrWhiteSpace($MessageId)) { return }
    if (Test-Path function:Set-OrchDispatchOutcome) {
        $null = Set-OrchDispatchOutcome -Root $Root -JobId $MessageId -State $State -Reason $Reason
    }
}
