# OrchMailIdentity.ps1 - the one mailbox process-identity proof and stop shared by the
# agent tick, mailbox liveness and urgent stop. Windows PowerShell 5.1 only.
#
# A reused PID is not a worker. The active record carries the actual process creation
# time captured from Win32_Process (CIM) when the run was registered; liveness and stop
# compare that exact identity again. A lower bound alone never proves identity.
#
# -ProcessTable is not a production path. The fake JSON seam below exists only under
# test-state, exactly like the fleet seam; production calls the house tree stop with no
# table so it really stops, while the seam only returns the IDs it would have stopped.

if (-not (Test-Path function:Stop-OrchProcessTree)) {
    . (Join-Path $PSScriptRoot 'OrchProcessTree.ps1')
}
if (-not (Test-Path function:Test-OrchUnderTestState)) {
    . (Join-Path $PSScriptRoot 'OrchStore.ps1')
}

$script:OrchMailIdentityFormat = 'yyyy-MM-ddTHH:mm:ss.fffffffZ'

# CIM returns a local DateTime with 6 meaningful fractional digits; .NET StartTime has 7.
# Both sides here are CIM strings formatted identically, so equality is exact and needs no
# tolerance. A caller that passes a .NET time is still formatted to the same 7 digits.
function ConvertTo-OrchMailIdentityTime {
    param($Value)
    if ($null -eq $Value) { return $null }
    if ($Value -is [datetime]) {
        $d = $Value
    } else {
        $text = [string]$Value
        if ([string]::IsNullOrWhiteSpace($text)) { return $null }
        try {
            $d = [DateTime]::Parse($text, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind)
        } catch { return $null }
    }
    if ($d -eq [DateTime]::MinValue) { return $null }
    if ($d.Kind -eq [DateTimeKind]::Utc) { return $d }
    # Match ConvertTo-OrchProcessTreeTime: an Unspecified clock is local, never UTC.
    if ($d.Kind -eq [DateTimeKind]::Unspecified) { return [DateTime]::SpecifyKind($d, [DateTimeKind]::Local).ToUniversalTime() }
    return $d.ToUniversalTime()
}

function ConvertTo-OrchMailIdentityUtc {
    param($Value)
    $d = ConvertTo-OrchMailIdentityTime $Value
    if ($null -eq $d) { return '' }
    return $d.ToString($script:OrchMailIdentityFormat, [Globalization.CultureInfo]::InvariantCulture)
}

function Test-OrchMailProcessSeam {
    param([string] $Root)
    $path = [string]$env:ORCH_TEST_MAIL_PROCESS_TABLE
    if ([string]::IsNullOrWhiteSpace($path)) { return $false }
    if (-not (Test-Path function:Test-OrchUnderTestState)) { return $false }
    return [bool](Test-OrchUnderTestState $Root)
}

# Win32_Process-shaped rows. Only a test-state root may read the JSON seam; a stray
# environment variable cannot replace the production table. The result separates a
# successful empty answer from a failed query: a broken seam must not look like death.
function Get-OrchMailProcessTableResult {
    param([string] $Root)
    $result = [pscustomobject]@{ Available = $false; Rows = @(); Error = '' }
    if (Test-OrchMailProcessSeam $Root) {
        $path = [string]$env:ORCH_TEST_MAIL_PROCESS_TABLE
        if (-not [IO.File]::Exists($path)) { $result.Error = 'test process table is missing'; return $result }
        $raw = ''
        try { $raw = [IO.File]::ReadAllText($path) } catch { $result.Error = 'test process table is unreadable'; return $result }
        $trim = $raw.Trim()
        if ([string]::IsNullOrWhiteSpace($trim) -or $trim -eq 'null') { $result.Error = 'test process table is empty'; return $result }
        try { $parsed = ConvertFrom-Json -InputObject $raw -ErrorAction Stop }
        catch { $result.Error = 'test process table is unreadable'; return $result }
        if ($null -eq $parsed) {
            # PowerShell 5.1 also returns null for the valid empty array [].
            if ($trim -eq '[]') { $result.Available = $true; return $result }
            $result.Error = 'test process table is not an array of rows'
            return $result
        }
        $flat = @()
        foreach ($row in @($parsed)) {
            if ($row -is [System.Array]) { foreach ($inner in $row) { $flat += $inner } }
            else { $flat += $row }
        }
        foreach ($row in @($flat)) {
            if ($null -eq $row -or $null -eq $row.PSObject.Properties['ProcessId']) {
                $result.Error = 'test process table row has no ProcessId'
                return $result
            }
        }
        $result.Available = $true
        $result.Rows = @($flat)
        return $result
    }
    try {
        $all = @(Get-CimInstance Win32_Process -ErrorAction Stop)
        $result.Available = $true
        $result.Rows = @($all)
        return $result
    } catch {
        $result.Error = $_.Exception.Message
        return $result
    }
}

function Get-OrchMailProcessTable {
    param([string] $Root)
    return @((Get-OrchMailProcessTableResult $Root).Rows)
}

function Get-OrchMailProcessRowResult {
    param([string] $Root, [int] $ProcessId)
    $result = [pscustomobject]@{ Available = $false; Row = $null; Error = '' }
    if ($ProcessId -le 0) { $result.Available = $true; return $result }
    if (Test-OrchMailProcessSeam $Root) {
        $table = Get-OrchMailProcessTableResult $Root
        if (-not $table.Available) { $result.Error = $table.Error; return $result }
        $rows = @($table.Rows | Where-Object { [int]$_.ProcessId -eq $ProcessId } | Select-Object -First 1)
        if ($rows.Count -gt 0) { $result.Row = $rows[0] }
        $result.Available = $true
        return $result
    }
    try {
        $row = Get-CimInstance Win32_Process -Filter "ProcessId=$ProcessId" -ErrorAction Stop
        $result.Available = $true
        $result.Row = $row
        return $result
    } catch {
        $result.Error = $_.Exception.Message
        return $result
    }
}

function Get-OrchMailProcessRow {
    param([string] $Root, [int] $ProcessId)
    return (Get-OrchMailProcessRowResult -Root $Root -ProcessId $ProcessId).Row
}

# Capture the real creation time. The record clock, the run-folder stamp and "now" are
# deliberately not inputs here; a process that already exited captures no identity.
function Get-OrchMailProcessCreationIdentity {
    param([string] $Root, [int] $ProcessId, [System.Diagnostics.Process] $Process)
    if ($ProcessId -le 0) { return '' }
    if ($null -ne $Process) { try { $null = $Process.Handle } catch { } }
    $row = Get-OrchMailProcessRow -Root $Root -ProcessId $ProcessId
    if ($null -eq $row) { return '' }
    return (ConvertTo-OrchMailIdentityUtc $row.CreationDate)
}

# State: none | dead | reused | unverified | match. A legacy record has no identity and
# is unverified while its PID is alive; it is never promoted to match and never stopped.
# A failed query is unverified even when no row came back; only a successful empty answer
# proves death.
function Get-OrchMailProcessIdentityProof {
    param([string] $Root, [int] $ProcessId, [string] $PidCreated = '', $Process = $null)
    $result = [pscustomobject]@{
        State = 'none'; Pid = $ProcessId; StoredIdentity = ''; CurrentIdentity = ''; Created = $null; Process = $null; Error = ''
    }
    if ($ProcessId -le 0) { return $result }
    $result.StoredIdentity = ConvertTo-OrchMailIdentityUtc $PidCreated
    if ($null -ne $Process) {
        try { if ($Process.HasExited) { $result.State = 'dead'; return $result } }
        catch { $result.State = 'unverified'; $result.Error = 'process handle is unreadable'; return $result }
    }
    $rowResult = Get-OrchMailProcessRowResult -Root $Root -ProcessId $ProcessId
    if (-not $rowResult.Available) {
        $result.State = 'unverified'
        $result.Error = $rowResult.Error
        return $result
    }
    $row = $rowResult.Row
    if ($null -eq $row) {
        # A successful query with no row is dead, unless a held handle still says alive.
        if ($null -ne $Process) {
            try { if (-not $Process.HasExited) { $result.State = 'unverified'; return $result } }
            catch { $result.State = 'unverified'; return $result }
        }
        $result.State = 'dead'
        return $result
    }
    $current = ConvertTo-OrchMailIdentityUtc $row.CreationDate
    $result.CurrentIdentity = $current
    if ([string]::IsNullOrWhiteSpace($current)) { $result.State = 'unverified'; return $result }
    $result.Created = ConvertTo-OrchMailIdentityTime $row.CreationDate
    if ([string]::IsNullOrWhiteSpace($result.StoredIdentity)) { $result.State = 'unverified'; return $result }
    if ($current -cne $result.StoredIdentity) { $result.State = 'reused'; return $result }
    $result.Process = $Process
    $result.State = 'match'
    return $result
}

# Exact record compare used by Clear-OrchMailActive, so an old snapshot can never delete
# a newer active record that replaced it.
function Test-OrchMailActiveRecordSame {
    param($Current, $Snapshot)
    if ($null -eq $Current -or $null -eq $Snapshot) { return $false }
    foreach ($name in @('pid', 'pidCreated', 'utc', 'runDir', 'resuming')) {
        $a = ''
        $b = ''
        if ($null -ne $Current.PSObject.Properties[$name]) { $a = [string]$Current.$name }
        if ($null -ne $Snapshot.PSObject.Properties[$name]) { $b = [string]$Snapshot.$name }
        if ($a -cne $b) { return $false }
    }
    return $true
}

function Test-OrchMailRootProtected {
    param([string] $Root, [int] $ProcessId)
    if ($ProcessId -le 0) { return $false }
    if ($ProcessId -eq $PID) { return $true }
    $table = @(Get-OrchMailProcessTable $Root)
    return [bool](Get-OrchProtectedProcessIds -Table $table -CurrentId $PID).ContainsKey($ProcessId)
}

# Prove identity while holding the process handle, then stop through the one house tree
# helper. No generic process-kill fallback exists here. The production stop never passes
# a process table, so it really stops; only the test-state seam passes one. A process
# lookup that fails is unverified, never dead; only a successful empty answer is death.
function Stop-OrchMailRecordedProcess {
    param([string] $Root, [int] $ProcessId, [string] $PidCreated = '')
    $result = [pscustomobject]@{ State = 'none'; Pid = $ProcessId; Stopped = @(); Protected = $false; Identity = '' }
    if ($ProcessId -le 0) { return $result }
    $seam = Test-OrchMailProcessSeam $Root
    $owned = $null
    try {
        if (-not $seam) {
            $owned = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
            if ($null -eq $owned) {
                $rowResult = Get-OrchMailProcessRowResult -Root $Root -ProcessId $ProcessId
                if (-not $rowResult.Available -or $null -ne $rowResult.Row) { $result.State = 'unverified'; return $result }
                $result.State = 'dead'
                return $result
            }
            # PowerShell can turn a failing property getter into a null value instead of
            # an exception, so a zero handle is also an acquisition failure.
            $handle = $null
            try { $handle = $owned.Handle } catch { $handle = [IntPtr]::Zero }
            if ($null -eq $handle -or $handle -eq [IntPtr]::Zero) {
                $rowResult = Get-OrchMailProcessRowResult -Root $Root -ProcessId $ProcessId
                if (-not $rowResult.Available -or $null -ne $rowResult.Row) { $result.State = 'unverified'; return $result }
                $result.State = 'dead'
                return $result
            }
            try { if ($owned.HasExited) { $result.State = 'dead'; return $result } }
            catch { $result.State = 'unverified'; return $result }
        }
        $proof = Get-OrchMailProcessIdentityProof -Root $Root -ProcessId $ProcessId -PidCreated $PidCreated -Process $owned
        $result.State = $proof.State
        $result.Identity = $proof.StoredIdentity
        if ($proof.State -ne 'match' -or $null -eq $proof.Created) {
            if ($proof.State -eq 'match') { $result.State = 'unverified' }
            return $result
        }
        if ($seam) {
            $tableResult = Get-OrchMailProcessTableResult $Root
            if (-not $tableResult.Available) { $result.State = 'unverified'; return $result }
            $stopped = @(Stop-OrchProcessTree -RootId $ProcessId -StartedAfter $proof.Created -ProcessTable @($tableResult.Rows))
        } else {
            $stopped = @(Stop-OrchProcessTree -RootId $ProcessId -StartedAfter $proof.Created)
        }
        $result.Stopped = @($stopped | ForEach-Object { [int]$_ })
        if ($result.Stopped.Count -eq 0) { $result.Protected = [bool](Test-OrchMailRootProtected -Root $Root -ProcessId $ProcessId) }
        return $result
    } finally {
        if ($null -ne $owned) { try { $owned.Dispose() } catch { } }
    }
}

function Get-OrchMailRunPid {
    param([string] $RunDir)
    if ([string]::IsNullOrWhiteSpace($RunDir)) { return 0 }
    $name = [IO.Path]::GetFileName($RunDir.TrimEnd('\'))
    $m = [regex]::Match($name, '^\d{8}-\d{6}-(\d+)$')
    if (-not $m.Success) { return 0 }
    return [int]$m.Groups[1].Value
}

# Live only when the recorded creation identity matches the current process. Legacy or
# malformed records that still have a live PID are uncertain, not live; a reused or dead
# record falls through to the session record and then to normal dispatch.
function Get-OrchMailRunStatus {
    param([string] $Root, [string] $Address, [string] $IgnoreRunDir = '')
    $none = [pscustomobject]@{ State = 'none'; Live = $false; Source = 'none'; Pid = 0; Identity = ''; Record = $null }
    $fallback = $none
    $active = Get-OrchMailActive $Root $Address
    if ($null -ne $active -and [int]$active.pid -gt 0) {
        $identity = ''
        if ($null -ne $active.PSObject.Properties['pidCreated']) { $identity = [string]$active.pidCreated }
        $proof = Get-OrchMailProcessIdentityProof -Root $Root -ProcessId ([int]$active.pid) -PidCreated $identity
        if ($proof.State -eq 'match') {
            return [pscustomobject]@{ State = 'live'; Live = $true; Source = 'active'; Pid = [int]$active.pid; Identity = $proof.StoredIdentity; Record = $active }
        }
        if ($proof.State -eq 'unverified') {
            return [pscustomobject]@{ State = 'uncertain'; Live = $false; Source = 'active'; Pid = [int]$active.pid; Identity = $proof.StoredIdentity; Record = $active }
        }
        if ($proof.State -in @('dead', 'reused')) {
            $fallback = [pscustomobject]@{ State = $proof.State; Live = $false; Source = 'active'; Pid = [int]$active.pid; Identity = $proof.StoredIdentity; Record = $active }
        }
    }
    $session = Get-OrchMailSession $Root $Address
    if ($null -eq $session -or [string]::IsNullOrWhiteSpace([string]$session.sessionId)) { return $fallback }
    $runDir = [string]$session.lastRunDir
    if (-not [string]::IsNullOrWhiteSpace($IgnoreRunDir) -and $runDir -eq $IgnoreRunDir) { return $fallback }
    if ($null -ne $session.PSObject.Properties['lastExit'] -and $null -ne $session.lastExit) { return $fallback }
    $procId = 0
    if ($null -ne $session.PSObject.Properties['lastPid']) { [void][int]::TryParse([string]$session.lastPid, [ref]$procId) }
    if ($procId -le 0) { $procId = Get-OrchMailRunPid $runDir }
    if ($procId -le 0) { return $fallback }
    $identity = ''
    if ($null -ne $session.PSObject.Properties['lastPidCreated']) { $identity = [string]$session.lastPidCreated }
    $proof = Get-OrchMailProcessIdentityProof -Root $Root -ProcessId $procId -PidCreated $identity
    $record = [pscustomobject]@{ pid = $procId; pidCreated = $identity; runDir = $runDir }
    if ($proof.State -eq 'match') {
        return [pscustomobject]@{ State = 'live'; Live = $true; Source = 'session'; Pid = $procId; Identity = $proof.StoredIdentity; Record = $record }
    }
    if ($proof.State -eq 'unverified') {
        return [pscustomobject]@{ State = 'uncertain'; Live = $false; Source = 'session'; Pid = $procId; Identity = $proof.StoredIdentity; Record = $record }
    }
    $state = if ($proof.State -eq 'reused') { 'reused' } else { 'dead' }
    return [pscustomobject]@{ State = $state; Live = $false; Source = 'session'; Pid = $procId; Identity = $proof.StoredIdentity; Record = $record }
}

function Test-OrchMailRunLive {
    param([string] $Root, [string] $Address, [string] $IgnoreRunDir = '')
    return [bool]((Get-OrchMailRunStatus -Root $Root -Address $Address -IgnoreRunDir $IgnoreRunDir).State -eq 'live')
}

# Urgent stop: prove the original identity before the house stop and compare-clear only
# the record that was checked. A missing/malformed/reused/legacy identity stops nothing.
function Stop-OrchMailLiveRun {
    param([string] $Root, [string] $Address, $Session, [int] $ProcId, $Record = $null, [string] $PidCreated = '')
    if ($ProcId -le 0) { return @() }
    if ($null -eq $Record) {
        $active = Get-OrchMailActive $Root $Address
        if ($null -ne $active -and [int]$active.pid -eq $ProcId) { $Record = $active }
        elseif ($null -ne $Session) {
            $Record = [pscustomobject]@{ pid = $ProcId; pidCreated = $PidCreated; runDir = [string]$Session.lastRunDir }
        }
    }
    if ($null -eq $Record) { return @() }
    $recordPid = [int]$Record.pid
    if ($recordPid -le 0) { $recordPid = $ProcId }
    $identity = ''
    if ($null -ne $Record.PSObject.Properties['pidCreated']) { $identity = [string]$Record.pidCreated }
    $stop = Stop-OrchMailRecordedProcess -Root $Root -ProcessId $recordPid -PidCreated $identity
    if ($stop.State -ne 'match' -or @($stop.Stopped).Count -eq 0) { return @() }
    for ($i = 0; $i -lt 50; $i++) {
        if (-not (Get-Process -Id $recordPid -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 200
    }
    Clear-OrchMailActive $Root $Address -ExpectedRecord $Record
    $runDir = ''
    if ($null -ne $Session) { $runDir = [string]$Session.lastRunDir }
    if ([string]::IsNullOrWhiteSpace($runDir) -and $null -ne $Record.PSObject.Properties['runDir']) { $runDir = [string]$Record.runDir }
    $stopped = @($stop.Stopped)
    if (-not [string]::IsNullOrWhiteSpace($runDir) -and [IO.Directory]::Exists($runDir)) {
        $text = "stopped-for-urgent`r`nutc=$(Get-OrchMailUtc)`r`naddress=$Address`r`npid=$recordPid`r`npids=$($stopped -join ',')`r`n"
        [IO.File]::WriteAllText((Join-Path $runDir 'stopped-for-urgent.txt'), $text, (New-Object Text.UTF8Encoding($false)))
    }
    Add-OrchMailEvent $Root 'mail.urgent-stop' ([ordered]@{ address = $Address; pid = $recordPid; pids = @($stopped) })
    return @($stopped)
}
