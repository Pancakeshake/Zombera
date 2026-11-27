# Test-MailIdentity.ps1 - mailbox process identity: reused PIDs, legacy records, liveness and stop.
# Windows PowerShell 5.1 only. Every process table is a fake JSON seam under test-state, so
# no real process is addressed by a fake PID. Exit 0 means every Check and MustDetect passed.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('mail-identity-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$script:address = 'worker'
$script:tablePath = Join-Path $root 'processes.json'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
$script:stopCalls = 0
$parentKey = 'Parent' + 'ProcessId'
$identityPath = Join-Path $labRoot 'scripts\orch\OrchMailIdentity.ps1'
$script:newCode = [IO.File]::Exists($identityPath)

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 10 -Compress) + "`n") }
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop) } catch { return $null }
}
function New-Row([int] $ProcId, [int] $ParentId, [object] $Created) {
    $row = [ordered]@{ ProcessId = $ProcId; Name = 'fake.exe'; CreationDate = $Created }
    $row[$parentKey] = $ParentId
    return $row
}
function Set-Table([object[]] $Rows) {
    Write-Json $script:tablePath @($Rows)
    $env:ORCH_TEST_MAIL_PROCESS_TABLE = $script:tablePath
}
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $state = Join-Path $dir 'state'
    $null = [IO.Directory]::CreateDirectory($state)
    return [pscustomobject]@{ Name = $Name; Dir = $dir; State = $state; Address = $script:address }
}
function Get-AddressDir($Case) { return (Join-Path (Join-Path $Case.State 'mail') $Case.Address) }
function Write-Active($Case, [int] $ProcId, [string] $Identity, [string] $RunDir, [bool] $Resuming = $true) {
    $record = [ordered]@{ pid = $ProcId; runDir = $RunDir; utc = '2026-11-07T02:00:00.000Z' }
    if (-not [string]::IsNullOrEmpty($Identity)) { $record.pidCreated = $Identity }
    if ($Resuming) { $record.resuming = $true }
    Write-Json (Join-Path (Get-AddressDir $Case) 'active.json') $record
}
function Get-Active($Case) { return (Read-Json (Join-Path (Get-AddressDir $Case) 'active.json')) }
function Write-Session($Case, [string] $RunDir, $LastExit, [int] $LastPid = 0, [string] $Identity = '') {
    $record = [ordered]@{ sessionId = 'session-fixture'; labRoot = $Case.Dir; workDir = $Case.Dir; lastRunDir = $RunDir; lastExit = $LastExit }
    if ($LastPid -gt 0) { $record.lastPid = $LastPid }
    if (-not [string]::IsNullOrEmpty($Identity)) { $record.lastPidCreated = $Identity }
    Write-Json (Join-Path (Get-AddressDir $Case) 'session.json') $record
}
function Write-Pending($Case, [bool] $Urgent = $false) {
    $id = 'msg-' + [guid]::NewGuid().ToString('N').Substring(0, 10)
    Write-Json (Join-Path (Get-AddressDir $Case) ('inbox\' + $id + '.json')) ([ordered]@{
        id = $id; utc = '2026-11-07T02:00:00.000Z'; from = 'user'; to = $Case.Address
        text = 'fixture mail'; urgent = $Urgent; status = 'pending'
    })
    return $id
}
function Write-Roster($Case) {
    Write-Json (Join-Path $Case.State 'agents\roster.json') ([ordered]@{
        version = 1; thread = 't1'; agents = @([ordered]@{ address = $Case.Address; role = 'fixture'; kind = 'agent'; lab = $Case.Dir }); claude = @()
    })
}
function Reset-Case($Case) {
    $dir = Get-AddressDir $Case
    foreach ($name in @('active.json', 'session.json')) {
        $path = Join-Path $dir $name
        if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }
    }
}

# --- load production code ---------------------------------------------------------
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchMailbox.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchMailCommand.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchAgentTick.ps1')
. (Join-Path $labRoot 'scripts\agents\BridgeMailbox.ps1')
if ($script:newCode) { . $identityPath }

$script:realStop = (Get-Command Stop-OrchProcessTree).ScriptBlock
function Use-StopSpy { Set-Item -Path function:Stop-OrchProcessTree -Value { param($RootId, [datetime] $StartedAfter = [datetime]::MinValue, [object[]] $ProcessTable) $script:stopCalls++; return @() } }
function Use-RealStop { Set-Item -Path function:Stop-OrchProcessTree -Value $script:realStop }
Use-StopSpy

function Invoke-New([string] $Name, [scriptblock] $Body) {
    if (-not $script:newCode) { Check "$Name (new helper present)" $false 'scripts\orch\OrchMailIdentity.ps1 is absent'; return }
    & $Body
}

# The old path, reproduced as the must-detect oracle: a live reused PID is called live
# because resuming is set, and the walk selects every descendant by parent id.
function Get-OldPathResult([object[]] $Table, [int] $ProcId) {
    $falseLive = ($null -ne (@($Table | Where-Object { [int]$_.ProcessId -eq $ProcId } | Select-Object -First 1)))
    $seen = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($ProcId)
    while ($queue.Count -gt 0) {
        $id = [int]$queue.Dequeue()
        [void]$seen.Add($id)
        foreach ($p in @($Table)) {
            if ([int]$p[$parentKey] -eq $id) { $queue.Enqueue([int]$p.ProcessId) }
        }
    }
    return [pscustomobject]@{ FalseLive = $falseLive; Stopped = @($seen) }
}

Write-Host "`n[old-path-reused-pid]"
$c = New-Case 'old-path'
$oldIdentity = '2026-11-06T23:00:00.0000000Z'
$newIdentity = '2026-11-07T01:00:00.0000000Z'
$table = @(
    (New-Row 900200 1 $newIdentity),
    (New-Row 900201 900200 '2026-11-07T01:00:01.0000000Z')
)
Set-Table $table
Write-Active $c 900200 $oldIdentity 'run-old' $true
$old = Get-OldPathResult $table 900200
MustDetect 'the old path calls the same-PID-later-creation record live' ($old.FalseLive) "oldLive=$($old.FalseLive)"
MustDetect 'the old path selects the unrelated child of the reused PID' ($old.Stopped -contains 900201) "stopped=$($old.Stopped -join ',')"

Invoke-New 'proof separates match, reused and unverified' {
    $proof = Get-OrchMailProcessIdentityProof -Root $c.State -ProcessId 900200 -PidCreated $oldIdentity
    Check 'a same-PID-later-creation row is reused, not live' ($proof.State -eq 'reused') "state=$($proof.State)"
    $stop = Stop-OrchMailRecordedProcess -Root $c.State -ProcessId 900200 -PidCreated $oldIdentity
    Check 'a reused record stops nothing' ($stop.Stopped.Count -eq 0) "stopped=$(@($stop.Stopped) -join ',')"
}

Write-Host "`n[capture-round-trip]"
Invoke-New 'active capture stores the real creation identity' {
    $c = New-Case 'capture'
    $created = '2026-11-07T03:04:05.1234567Z'
    Set-Table @((New-Row 910100 1 $created))
    Set-OrchMailActive -Root $c.State -Address $c.Address -ProcessId 910100 -RunDir 'run-capture' -Resuming
    $active = Get-Active $c
    Check 'active.json carries pidCreated' ($null -ne $active -and -not [string]::IsNullOrWhiteSpace([string]$active.pidCreated)) ($active | ConvertTo-Json -Compress)
    Check 'pidCreated is the CIM creation time, 7 digits, not the record clock' ($null -ne $active -and [string]$active.pidCreated -eq $created -and [string]$active.pidCreated -ne [string]$active.utc) "created=$([string]$active.pidCreated) utc=$([string]$active.utc)"
    $roundTrip = ConvertTo-OrchMailIdentityUtc ([string]$active.pidCreated)
    Check 'identity serialization round-trips at tick precision' ($roundTrip -eq $created) "round=$roundTrip"
    $proof = Get-OrchMailProcessIdentityProof -Root $c.State -ProcessId 910100 -PidCreated ([string]$active.pidCreated)
    Check 'the captured identity proves a match' ($proof.State -eq 'match') "state=$($proof.State)"
    Set-Table @((New-Row 910100 1 '2026-11-07T03:04:05.1234568Z'))
    $near = Get-OrchMailProcessIdentityProof -Root $c.State -ProcessId 910100 -PidCreated ([string]$active.pidCreated)
    Check 'one tick later is reused, never accepted by a lower bound' ($near.State -eq 'reused') "state=$($near.State)"
}

Write-Host "`n[real-current-process]"
Invoke-New 'a real CIM capture accepts the legitimate current process' {
    $savedTable = $env:ORCH_TEST_MAIL_PROCESS_TABLE
    try {
        Remove-Item Env:\ORCH_TEST_MAIL_PROCESS_TABLE -ErrorAction SilentlyContinue
        $c = New-Case 'real-self'
        Set-OrchMailActive -Root $c.State -Address $c.Address -ProcessId $PID -Resuming
        $active = Get-Active $c
        $created = [string]$active.pidCreated
        Check 'a real current process records a 7-digit creation identity' (-not [string]::IsNullOrWhiteSpace($created) -and $created.EndsWith('Z')) "created=$created"
        Check 'the real identity is not the record clock' ($created -ne [string]$active.utc) "created=$created utc=$($active.utc)"
        $proof = Get-OrchMailProcessIdentityProof -Root $c.State -ProcessId $PID -PidCreated $created
        Check 'CIM-to-CIM equality accepts the legitimate current process' ($proof.State -eq 'match') "state=$($proof.State) stored=$($proof.StoredIdentity) current=$($proof.CurrentIdentity)"
        Check 'the proof keeps a UTC DateTime for the house stop' ($null -ne $proof.Created -and $proof.Created.Kind -eq [DateTimeKind]::Utc -and (ConvertTo-OrchMailIdentityUtc $proof.Created) -eq $created) "created=$($proof.Created)"
        $unspecified = [datetime]::SpecifyKind([datetime]'2026-11-07T01:00:00.1234567', [DateTimeKind]::Unspecified)
        $houseTime = (ConvertTo-OrchProcessTreeTime $unspecified).ToString('yyyy-MM-ddTHH:mm:ss.fffffffZ', [Globalization.CultureInfo]::InvariantCulture)
        Check 'Unspecified time follows the house local interpretation' ((ConvertTo-OrchMailIdentityUtc $unspecified) -eq $houseTime) "ours=$(ConvertTo-OrchMailIdentityUtc $unspecified) house=$houseTime"
    } finally {
        if ($null -ne $savedTable) { $env:ORCH_TEST_MAIL_PROCESS_TABLE = $savedTable }
    }
}

Write-Host "`n[bridge-registration-session]"
Invoke-New 'bridge registration captures identity and completion persists it' {
    $savedAddress = $env:ORCH_AGENT_ADDRESS
    $savedRoot = $env:ORCH_STATE_ROOT
    $savedTable = $env:ORCH_TEST_MAIL_PROCESS_TABLE
    try {
        Remove-Item Env:\ORCH_TEST_MAIL_PROCESS_TABLE -ErrorAction SilentlyContinue
        $c = New-Case 'bridge'
        $runDir = Join-Path $c.Dir '20261108-010101-4321'
        $null = [IO.Directory]::CreateDirectory($runDir)
        $mailRoot = Register-BridgeMailboxRun -StateRoot $c.State -Address $c.Address -RunDir $runDir
        $active = Get-Active $c
        Check 'bridge registration records the real bridge PID and identity' ($null -ne $active -and [int]$active.pid -eq $PID -and -not [string]::IsNullOrWhiteSpace([string]$active.pidCreated)) ($active | ConvertTo-Json -Compress)
        Complete-BridgeMailboxRun -Root $mailRoot -Address $c.Address -RunDir $runDir -SessionId 'session-bridge' -LabRoot $c.Dir -WorkDir $c.Dir -TaskFile '' -ExitCode 0 -SkipDelivery
        $session = Read-Json (Join-Path (Get-AddressDir $c) 'session.json')
        Check 'completion persists lastPid and the same creation identity' ($null -ne $session -and [int]$session.lastPid -eq $PID -and [string]$session.lastPidCreated -eq [string]$active.pidCreated) ($session | ConvertTo-Json -Compress)
        Check 'completion compare-clears its own active record' ($null -eq (Get-Active $c)) 'active remains'
    } finally {
        $env:ORCH_AGENT_ADDRESS = $savedAddress
        $env:ORCH_STATE_ROOT = $savedRoot
        if ($null -ne $savedTable) { $env:ORCH_TEST_MAIL_PROCESS_TABLE = $savedTable }
    }
}

Write-Host "`n[missing-malformed-legacy]"
Invoke-New 'no stop seam is called for an unprovable record' {
    $cases = @(
        @('missing', 920100, $newIdentity, @()),
        @('malformed', 920101, 'not-a-date', @((New-Row 920101 1 $newIdentity))),
        @('legacy', 920102, '', @((New-Row 920102 1 $newIdentity)))
    )
    foreach ($item in $cases) {
        $c = New-Case ('bad-' + [string]$item[0])
        Set-Table @($item[3])
        Write-Active $c ([int]$item[1]) ([string]$item[2]) ('run-' + [string]$item[0]) $true
        $script:stopCalls = 0
        $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
        $expected = if ([string]$item[0] -eq 'missing') { 'dead' } else { 'uncertain' }
        Check ("$($item[0]) status is $expected") ($status.State -eq $expected) "state=$($status.State)"
        $stop = Stop-OrchMailRecordedProcess -Root $c.State -ProcessId ([int]$item[1]) -PidCreated ([string]$item[2])
        Check ("$($item[0]) identity stops nothing and calls no stop seam") ($stop.Stopped.Count -eq 0 -and $script:stopCalls -eq 0) "stopped=$(@($stop.Stopped) -join ',') calls=$script:stopCalls"
        Check ("$($item[0]) record is left in place") ($null -ne (Get-Active $c)) "active missing"
    }
}

Write-Host "`n[query-failure]"
Invoke-New 'a failed process query is unknown, not death' {
    $c = New-Case 'query-failure'
    Set-Table @((New-Row 925100 1 $newIdentity))
    Write-Active $c 925100 $newIdentity 'run-query-failure' $true
    Write-Text $script:tablePath '{ this is not JSON'
    $env:ORCH_TEST_MAIL_PROCESS_TABLE = $script:tablePath
    $query = Get-OrchMailProcessTableResult -Root $c.State
    Check 'a malformed seam is unavailable, not an empty table' (-not $query.Available -and -not [string]::IsNullOrWhiteSpace([string]$query.Error)) "available=$($query.Available) error=$($query.Error)"
    $proof = Get-OrchMailProcessIdentityProof -Root $c.State -ProcessId 925100 -PidCreated $newIdentity
    Check 'a failed query is unverified, never dead' ($proof.State -eq 'unverified' -and -not [string]::IsNullOrWhiteSpace([string]$proof.Error)) "state=$($proof.State) error=$($proof.Error)"
    $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
    Check 'a failed query makes the record uncertain' ($status.State -eq 'uncertain') "state=$($status.State)"
    $script:stopCalls = 0
    $stop = Stop-OrchMailRecordedProcess -Root $c.State -ProcessId 925100 -PidCreated $newIdentity
    Check 'a failed query stops nothing and calls no stop seam' ($stop.State -eq 'unverified' -and $stop.Stopped.Count -eq 0 -and $script:stopCalls -eq 0) "state=$($stop.State) calls=$script:stopCalls"
    Check 'a failed query leaves the active record in place' ($null -ne (Get-Active $c)) 'active missing'
}

Write-Host "`n[acquisition-failure]"
Invoke-New 'process lookup and handle failures are unverified, not dead' {
    $savedTable = $env:ORCH_TEST_MAIL_PROCESS_TABLE
    try {
        Remove-Item Env:\ORCH_TEST_MAIL_PROCESS_TABLE -ErrorAction SilentlyContinue
        $c = New-Case 'acquire-failure'
        $realIdentity = Get-OrchMailProcessCreationIdentity -Root $c.State -ProcessId $PID
        Check 'the real current process has an identity before the simulated failure' (-not [string]::IsNullOrWhiteSpace($realIdentity)) "identity=$realIdentity"
        function Get-Process { param([int] $Id) return $null }
        $script:stopCalls = 0
        $stop = Stop-OrchMailRecordedProcess -Root $c.State -ProcessId $PID -PidCreated $realIdentity
        Remove-Item function:Get-Process -ErrorAction SilentlyContinue
        Check 'a process lookup failure is unverified and stops nothing' ($stop.State -eq 'unverified' -and $stop.Stopped.Count -eq 0 -and $script:stopCalls -eq 0) "state=$($stop.State) stopped=$($stop.Stopped -join ',')"
        if (-not ('OrchMailFakeProcessHandleTest' -as [type])) {
            Add-Type -TypeDefinition @'
public class OrchMailFakeProcessHandleTest {
    public bool HasExited { get { return false; } }
    public System.IntPtr Handle { get { throw new System.InvalidOperationException("access denied"); } }
    public void Dispose() { }
}
'@
        }
        $fake = New-Object OrchMailFakeProcessHandleTest
        function Get-Process { param([int] $Id) return $fake }
        $script:stopCalls = 0
        $stop = Stop-OrchMailRecordedProcess -Root $c.State -ProcessId $PID -PidCreated $realIdentity
        Remove-Item function:Get-Process -ErrorAction SilentlyContinue
        Check 'a handle acquisition failure is unverified and stops nothing' ($stop.State -eq 'unverified' -and $stop.Stopped.Count -eq 0 -and $script:stopCalls -eq 0) "state=$($stop.State) stopped=$($stop.Stopped -join ',')"
    } finally {
        Remove-Item function:Get-Process -ErrorAction SilentlyContinue
        if ($null -ne $savedTable) { $env:ORCH_TEST_MAIL_PROCESS_TABLE = $savedTable }
    }
}

Write-Host "`n[matching-tree]"
Invoke-New 'a matching root and its real children select the intended fake tree' {
    $c = New-Case 'match-tree'
    Set-Table @(
        (New-Row 930100 1 $newIdentity),
        (New-Row 930101 930100 '2026-11-07T01:00:01.0000000Z'),
        (New-Row 930102 930101 '2026-11-07T01:00:02.0000000Z'),
        (New-Row 930103 930100 '2026-11-06T23:00:00.0000000Z')
    )
    Write-Active $c 930100 $newIdentity 'run-match' $false
    Use-RealStop
    $stop = Stop-OrchMailRecordedProcess -Root $c.State -ProcessId 930100 -PidCreated $newIdentity
    $ids = @($stop.Stopped | ForEach-Object { [int]$_ })
    Check 'the matched root, child and grandchild are stopped' ($stop.State -eq 'match' -and $ids -contains 930100 -and $ids -contains 930101 -and $ids -contains 930102) "state=$($stop.State) ids=$($ids -join ',')"
    Check 'an orphan older than the root is not stopped' (-not ($ids -contains 930103)) "ids=$($ids -join ',')"
    Use-StopSpy
}

Write-Host "`n[self-ancestor-protection]"
Invoke-New 'the house helper still protects this process and its ancestors' {
    $c = New-Case 'protect'
    $rows = @(
        (New-Row 940100 1 $newIdentity),
        (New-Row 940101 940100 '2026-11-07T01:00:01.0000000Z'),
        (New-Row ([int]$PID) 940101 '2026-11-07T01:00:02.0000000Z')
    )
    Set-Table $rows
    Write-Active $c 940100 $newIdentity 'run-protect' $false
    Use-RealStop
    $stop = Stop-OrchMailRecordedProcess -Root $c.State -ProcessId 940100 -PidCreated $newIdentity
    $protected = Get-OrchProtectedProcessIds -Table $rows -CurrentId $PID
    Check 'the root is an ancestor of this process in the fixture' ($protected.ContainsKey(940100) -and $protected.ContainsKey([int]$PID)) "protected=$($protected.Keys -join ',')"
    Check 'stopping an ancestor of this process returns nothing' ($stop.Stopped.Count -eq 0) "stopped=$(@($stop.Stopped) -join ',')"
    Use-StopSpy
}

Write-Host "`n[compare-and-clear]"
Invoke-New 'an old snapshot cannot clear a replacement active record' {
    $c = New-Case 'clear'
    Set-Table @()
    Write-Active $c 950100 $oldIdentity 'run-old' $false
    $snapshot = Get-Active $c
    Write-Active $c 950100 $newIdentity 'run-new' $false
    Clear-OrchMailActive -Root $c.State -Address $c.Address -ExpectedRecord $snapshot
    $after = Get-Active $c
    Check 'the replacement record survives the old snapshot clear' ($null -ne $after -and [string]$after.pidCreated -eq $newIdentity -and [string]$after.runDir -eq 'run-new') ($after | ConvertTo-Json -Compress)
    Clear-OrchMailActive -Root $c.State -Address $c.Address -ExpectedRecord $after
    Check 'the matching snapshot still clears its own record' ($null -eq (Get-Active $c)) 'active remains'
}

Write-Host "`n[liveness-status]"
Invoke-New 'liveness distinguishes match, uncertain, reused and session fallback' {
    $c = New-Case 'live'
    Set-Table @(
        (New-Row 960100 1 $newIdentity),
        (New-Row 960200 1 $newIdentity)
    )
    Write-Active $c 960100 $newIdentity 'run-live' $true
    $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
    Check 'a matching active record is live' ($status.State -eq 'live' -and (Test-OrchMailRunLive $c.State $c.Address)) "state=$($status.State)"
    Write-Active $c 960100 '' 'run-legacy' $true
    $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
    Check 'a live legacy record with resuming is uncertain, not live' ($status.State -eq 'uncertain' -and -not (Test-OrchMailRunLive $c.State $c.Address)) "state=$($status.State)"
    Write-Active $c 960200 $oldIdentity 'run-reused' $true
    $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
    Check 'a reused record is not live' ($status.State -eq 'reused' -and -not (Test-OrchMailRunLive $c.State $c.Address)) "state=$($status.State)"
    Reset-Case $c
    $runDir = Join-Path $c.Dir 'run-session'
    $null = [IO.Directory]::CreateDirectory($runDir)
    Write-Session $c $runDir $null 960100 $newIdentity
    $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
    Check 'a session fallback with persisted identity is live' ($status.State -eq 'live' -and [string]$status.Source -eq 'session') "state=$($status.State) source=$($status.Source)"
    Write-Session $c $runDir $null 960100 ''
    $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
    Check 'a live legacy session is uncertain' ($status.State -eq 'uncertain') "state=$($status.State)"
    $ignored = Get-OrchMailRunStatus -Root $c.State -Address $c.Address -IgnoreRunDir $runDir
    Check 'the run-end ignore window still suppresses its own session' ($ignored.State -eq 'none') "state=$($ignored.State)"
    Write-Session $c $runDir 0 960100 $newIdentity
    $status = Get-OrchMailRunStatus -Root $c.State -Address $c.Address
    Check 'a finished session is not live' ($status.State -eq 'none') "state=$($status.State)"
}

Write-Host "`n[urgent-stop]"
Invoke-New 'urgent-stop proves identity before any stop' {
    $c = New-Case 'urgent-match'
    Set-Table @((New-Row 970100 1 $newIdentity), (New-Row 970101 970100 '2026-11-07T01:00:01.0000000Z'))
    Write-Active $c 970100 $newIdentity 'run-urgent' $true
    $runDir = Join-Path $c.Dir 'run-urgent'
    $null = [IO.Directory]::CreateDirectory($runDir)
    $session = [pscustomobject]@{ lastRunDir = $runDir }
    Use-RealStop
    $stopped = @(Stop-OrchMailLiveRun -Root $c.State -Address $c.Address -Session $session -ProcId 970100)
    Check 'a matched urgent stop returns the fake tree' ($stopped -contains 970100 -and $stopped -contains 970101) "stopped=$($stopped -join ',')"
    Check 'stopped-for-urgent is written only for a verified stop' (Test-Path (Join-Path $runDir 'stopped-for-urgent.txt'))
    $c = New-Case 'urgent-reused'
    Set-Table @((New-Row 970200 1 $newIdentity), (New-Row 970201 970200 '2026-11-07T01:00:01.0000000Z'))
    Write-Active $c 970200 $oldIdentity 'run-urgent-old' $true
    Use-StopSpy
    $script:stopCalls = 0
    $stopped = @(Stop-OrchMailLiveRun -Root $c.State -Address $c.Address -Session ([pscustomobject]@{ lastRunDir = $c.Dir }) -ProcId 970200)
    Check 'a reused urgent stop calls no stop seam' ($stopped.Count -eq 0 -and $script:stopCalls -eq 0) "stopped=$($stopped -join ',') calls=$script:stopCalls"
    Use-StopSpy
}

Write-Host "`n[agent-tick-stop]"
Invoke-New 'tick stop uses the same identity proof and compare-and-clear' {
    $c = New-Case 'tick-match'
    Write-Roster $c
    Set-Table @((New-Row 980100 1 $newIdentity), (New-Row 980101 980100 '2026-11-07T01:00:01.0000000Z'))
    Write-Active $c 980100 $newIdentity 'run-tick' $false
    Use-RealStop
    $pids = @(Stop-OrchAgentRuns -Root $c.State -Reason 'fixture' | ForEach-Object { [int]$_ })
    Check 'tick stop selects the matched fake tree' ($pids -contains 980100 -and $pids -contains 980101) "pids=$($pids -join ',')"
    Check 'tick stop compare-clears the matched record' ($null -eq (Get-Active $c)) 'active remains'
    $c = New-Case 'tick-reused'
    Write-Roster $c
    Set-Table @((New-Row 980200 1 $newIdentity), (New-Row 980201 980200 '2026-11-07T01:00:01.0000000Z'))
    Write-Active $c 980200 $oldIdentity 'run-tick-old' $false
    Use-StopSpy
    $script:stopCalls = 0
    $pids = @(Stop-OrchAgentRuns -Root $c.State -Reason 'fixture')
    Check 'tick stop leaves the unrelated reused tree alone' ($pids.Count -eq 0 -and $script:stopCalls -eq 0) "pids=$($pids -join ',') calls=$script:stopCalls"
    Check 'the stale reused record is cleared for normal dispatch' ($null -eq (Get-Active $c)) 'active remains'
    $c = New-Case 'tick-legacy'
    Write-Roster $c
    Set-Table @((New-Row 980300 1 $newIdentity))
    Write-Active $c 980300 '' 'run-tick-legacy' $true
    Use-StopSpy
    $script:stopCalls = 0
    $pids = @(Stop-OrchAgentRuns -Root $c.State -Reason 'fixture')
    Check 'a live legacy record stops nothing and is not cleared' ($pids.Count -eq 0 -and $script:stopCalls -eq 0 -and $null -ne (Get-Active $c)) "pids=$($pids -join ',') active=$($null -ne (Get-Active $c))"
}

Write-Host "`n[deliver-uncertain-and-recovery]"
if ($script:newCode) {
    . (Join-Path $PSScriptRoot 'MailBridgeTestGuard.ps1')
    $script:bridgeGuard = New-MailBridgeTestGuard -Root $root
    $script:launches = 0
    $script:stubRunDir = ''
    function Start-OrchMailBridge {
        param([string] $Root, [string] $Address, $Session, [string] $TaskFile, [string] $DshEntry)
        $null = '__FAKE_MAIL_BRIDGE__'
        $script:launches++
        return [pscustomobject]@{ ExitCode = 0; Stdout = ''; Stderr = ''; Record = $null; RunDir = $script:stubRunDir }
    }
    $c = New-Case 'deliver-legacy'
    Write-Roster $c
    Set-Table @((New-Row 990100 1 $newIdentity))
    Write-Active $c 990100 '' 'run-legacy' $true
    $runDir = Join-Path $c.Dir 'run-session'
    $null = [IO.Directory]::CreateDirectory($runDir)
    Write-Session $c $runDir 0
    $null = Write-Pending $c $true
    $script:launches = 0
    if (-not (Assert-MailBridgeTestFake)) { throw 'test isolation: fake Start-OrchMailBridge is not installed' }
    $out = [string](Invoke-OrchMailDeliver -Root $c.State -To $c.Address -DshEntry $script:bridgeGuard.DshEntry).Text
    Check 'an uncertain urgent record is reported and not stopped or resumed' ($script:launches -eq 0 -and $out -match 'uncertain') "launches=$script:launches out=$out"
    Check 'the uncertain pending mail stays pending' (@(Get-ChildItem -LiteralPath (Join-Path (Get-AddressDir $c) 'inbox') -File -Filter '*.json' -ErrorAction SilentlyContinue).Count -eq 1)
    $c = New-Case 'deliver-reused'
    Write-Roster $c
    Set-Table @((New-Row 990200 1 $newIdentity))
    Write-Active $c 990200 $oldIdentity 'run-reused' $true
    $runDir = Join-Path $c.Dir 'run-session'
    $null = [IO.Directory]::CreateDirectory($runDir)
    $script:stubRunDir = Join-Path $c.Dir 'stub-run'
    $null = [IO.Directory]::CreateDirectory($script:stubRunDir)
    Write-Session $c $runDir 0
    $null = Write-Pending $c $false
    $script:launches = 0
    if (-not (Assert-MailBridgeTestFake)) { throw 'test isolation: fake Start-OrchMailBridge is not installed' }
    $out = [string](Invoke-OrchMailDeliver -Root $c.State -To $c.Address -DshEntry $script:bridgeGuard.DshEntry).Text
    Check 'a dead/reused record recovers to one normal resume' ($script:launches -eq 1 -and $out -match 'delivered') "launches=$script:launches out=$out"
    $c = New-Case 'deliver-query-failure'
    Write-Roster $c
    Set-Table @((New-Row 990300 1 $newIdentity))
    Write-Active $c 990300 $newIdentity 'run-query' $true
    Write-Text $script:tablePath '{ this is not JSON'
    $env:ORCH_TEST_MAIL_PROCESS_TABLE = $script:tablePath
    $runDir = Join-Path $c.Dir 'run-session'
    $null = [IO.Directory]::CreateDirectory($runDir)
    Write-Session $c $runDir 0
    $null = Write-Pending $c $true
    $script:launches = 0
    if (-not (Assert-MailBridgeTestFake)) { throw 'test isolation: fake Start-OrchMailBridge is not installed' }
    $out = [string](Invoke-OrchMailDeliver -Root $c.State -To $c.Address -DshEntry $script:bridgeGuard.DshEntry).Text
    Check 'a failed query does not stop or auto-resume' ($script:launches -eq 0 -and $out -match 'uncertain' -and $null -ne (Get-Active $c)) "launches=$script:launches active=$($null -ne (Get-Active $c)) out=$out"
    $c = New-Case 'deliver-dead'
    Write-Roster $c
    Set-Table @()
    Write-Active $c 990400 $newIdentity 'run-dead' $true
    $runDir = Join-Path $c.Dir 'run-session'
    $null = [IO.Directory]::CreateDirectory($runDir)
    $script:stubRunDir = Join-Path $c.Dir 'stub-run'
    $null = [IO.Directory]::CreateDirectory($script:stubRunDir)
    Write-Session $c $runDir 0
    $null = Write-Pending $c $false
    $script:launches = 0
    if (-not (Assert-MailBridgeTestFake)) { throw 'test isolation: fake Start-OrchMailBridge is not installed' }
    $out = [string](Invoke-OrchMailDeliver -Root $c.State -To $c.Address -DshEntry $script:bridgeGuard.DshEntry).Text
    Check 'a successful empty table proves death and recovers to one resume' ($script:launches -eq 1 -and $out -match 'delivered') "launches=$script:launches out=$out"
    $hits = Complete-MailBridgeTestGuard $script:bridgeGuard
    Check 'real bridge spawn tripwire was never hit' (-not $hits.BridgeHit)
    Check 'provider/dsh spawn tripwire was never hit' (-not $hits.DshHit)
}

Write-Host "`nmail-identity: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
Write-Host "evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
