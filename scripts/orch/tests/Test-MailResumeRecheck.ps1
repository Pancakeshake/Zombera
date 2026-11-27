# Test-MailResumeRecheck.ps1 - stale/replacement claim recheck inside Resume-OrchMailAddress.
# Windows PowerShell 5.1 only. Fakes only: no provider/model/Unity/Blender/real stop call.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('mail-resume-recheck-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0
$script:launches = 0
$script:stubRunDir = ''
$script:injected = $false
$script:realClear = $null

. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchMailbox.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchMailCommand.ps1')
. (Join-Path $PSScriptRoot 'MailBridgeTestGuard.ps1')

$script:savedTable = $env:ORCH_TEST_MAIL_PROCESS_TABLE
$script:bridgeGuard = New-MailBridgeTestGuard -Root $root
$script:fakeDsh = $script:bridgeGuard.DshEntry

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 8 -Compress) + "`n") }
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop) } catch { return $null }
}
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $state = Join-Path $dir 'state'
    $null = [IO.Directory]::CreateDirectory($state)
    return [pscustomobject]@{ Name = $Name; Dir = $dir; State = $state; Address = 'worker' }
}
function Get-AddressDir($Case) { return (Join-Path (Join-Path $Case.State 'mail') $Case.Address) }
function Set-Table([object[]] $Rows) {
    $path = Join-Path $root 'processes.json'
    Write-Json $path @($Rows)
    $env:ORCH_TEST_MAIL_PROCESS_TABLE = $path
}
function New-Row([int] $ProcId, [string] $Created) {
    return [ordered]@{ ProcessId = $ProcId; Name = 'fake.exe'; CreationDate = $Created }
}
function Write-ActiveRecord($Case, [int] $ProcId, [string] $Identity, [string] $RunDir, [bool] $Resuming) {
    $record = [ordered]@{ pid = $ProcId; runDir = $RunDir; utc = '2026-11-07T02:00:00.000Z'; resuming = $Resuming }
    if (-not [string]::IsNullOrEmpty($Identity)) { $record.pidCreated = $Identity }
    Write-Json (Join-Path (Get-AddressDir $Case) 'active.json') $record
}
function Get-Active($Case) { return (Read-Json (Join-Path (Get-AddressDir $Case) 'active.json')) }
function Write-Session($Case, [string] $RunDir) {
    Write-Json (Join-Path (Get-AddressDir $Case) 'session.json') ([ordered]@{
        sessionId = 'session-fixture'; labRoot = $Case.Dir; workDir = $Case.Dir
        lastRunDir = $RunDir; lastExit = 0; utc = '2026-11-07T02:00:00.000Z'
    })
}
function Write-Pending($Case) {
    $id = 'msg-' + [guid]::NewGuid().ToString('N').Substring(0, 10)
    Write-Json (Join-Path (Get-AddressDir $Case) ('inbox\' + $id + '.json')) ([ordered]@{
        id = $id; utc = '2026-11-07T02:00:00.000Z'; from = 'user'; to = $Case.Address
        text = 'fixture mail'; urgent = $false; status = 'pending'
    })
    return $id
}
function Get-FolderCount($Case, [string] $Folder) {
    $dir = Join-Path (Get-AddressDir $Case) $Folder
    if (-not [IO.Directory]::Exists($dir)) { return 0 }
    return @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
}
function Assert-FakeBridge {
    $ok = Assert-MailBridgeTestFake
    Check 'the intended fake Start-OrchMailBridge is installed before the fixture' $ok
    return $ok
}
function Set-StubRun($Case) {
    $script:stubRunDir = Join-Path $Case.Dir 'stub-run'
    $null = [IO.Directory]::CreateDirectory($script:stubRunDir)
}

# The fake is defined after every module load. Each fixture re-checks it immediately before
# delivery/resume so a later overwrite cannot silently reach the real bridge.
function Start-OrchMailBridge {
    param([string] $Root, [string] $Address, $Session, [string] $TaskFile, [string] $DshEntry)
    $null = '__FAKE_MAIL_BRIDGE__'
    $script:launches++
    return [pscustomobject]@{ ExitCode = 0; Stdout = ''; Stderr = ''; Record = $null; RunDir = $script:stubRunDir }
}

function Test-FullPathReplacement {
    Write-Host "`n[full-path-replacement-between-snapshot-and-resume]"
    $c = New-Case 'full-path'
    $runDir = Join-Path $c.Dir 'run'
    $null = [IO.Directory]::CreateDirectory($runDir)
    Write-Session $c $runDir
    $null = Write-Pending $c
    $oldIdentity = '2026-11-06T23:00:00.0000000Z'
    $oldCurrent = '2026-11-07T01:00:00.0000000Z'
    $newIdentity = '2026-11-07T02:00:00.0000000Z'
    Set-Table @((New-Row 960100 $oldCurrent), (New-Row 960200 $newIdentity))
    Write-ActiveRecord $c 960100 $oldIdentity 'old' $false
    Set-StubRun $c
    $script:launches = 0
    $script:injected = $false
    $script:realClear = (Get-Command Clear-OrchMailActive).ScriptBlock
    function Clear-OrchMailActive {
        param([string] $Root, [string] $Address, [int] $ProcessId = 0, $ExpectedRecord = $null)
        if (-not $script:injected) {
            $script:injected = $true
            Set-OrchMailActive -Root $Root -Address $Address -ProcessId 960200 -RunDir 'replacement' -Resuming
        }
        & $script:realClear -Root $Root -Address $Address -ProcessId $ProcessId -ExpectedRecord $ExpectedRecord
    }
    try {
        if (-not (Assert-FakeBridge)) { return }
        $out = [string](Invoke-OrchMailDeliver -Root $c.State -To $c.Address -DshEntry $script:fakeDsh).Text
        $active = Get-Active $c
        Check 'the replacement identity survives the full delivery path' (
            $null -ne $active -and [int]$active.pid -eq 960200 -and [string]$active.pidCreated -eq $newIdentity -and [string]$active.runDir -eq 'replacement') ($active | ConvertTo-Json -Compress)
        Check 'pending mail remains queued and nothing was delivered' ((Get-FolderCount $c 'inbox') -eq 1 -and (Get-FolderCount $c 'delivered') -eq 0) "inbox=$(Get-FolderCount $c 'inbox') delivered=$(Get-FolderCount $c 'delivered')"
        Check 'no bridge/provider launch happened' ($script:launches -eq 0) "launches=$script:launches"
        Check 'the stale outer path reports the live claim' ($out -match 'live') "out=$out"
    } finally {
        Set-Item -Path function:Clear-OrchMailActive -Value $script:realClear
    }
}

function Test-StaleObservation {
    Write-Host "`n[stale-observation-claim]"
    $identity = '2026-11-07T03:00:00.0000000Z'
    $c = New-Case 'stale-live'
    $runDir = Join-Path $c.Dir 'run'
    $null = [IO.Directory]::CreateDirectory($runDir)
    Write-Session $c $runDir
    $null = Write-Pending $c
    Set-Table @((New-Row 970100 $identity))
    Write-ActiveRecord $c 970100 $identity 'claim' $true
    $script:launches = 0
    Set-StubRun $c
    if (-not (Assert-FakeBridge)) { return }
    $result = Resume-OrchMailAddress -Root $c.State -Address $c.Address -DshEntry $script:fakeDsh
    $active = Get-Active $c
    Check 'a second resume sees the live claim and refuses' ($result -eq 'live') "result=$result"
    Check 'the live claim survives unchanged' ($null -ne $active -and [int]$active.pid -eq 970100 -and [string]$active.pidCreated -eq $identity) ($active | ConvertTo-Json -Compress)
    Check 'the stale resume moved no mail and launched nothing' ((Get-FolderCount $c 'inbox') -eq 1 -and (Get-FolderCount $c 'delivered') -eq 0 -and $script:launches -eq 0) "inbox=$(Get-FolderCount $c 'inbox') delivered=$(Get-FolderCount $c 'delivered') launches=$script:launches"

    $c2 = New-Case 'stale-uncertain'
    $runDir2 = Join-Path $c2.Dir 'run'
    $null = [IO.Directory]::CreateDirectory($runDir2)
    Write-Session $c2 $runDir2
    $null = Write-Pending $c2
    Set-Table @((New-Row 970200 $identity))
    Write-ActiveRecord $c2 970200 '' 'claim-legacy' $true
    $script:launches = 0
    Set-StubRun $c2
    if (-not (Assert-FakeBridge)) { return }
    $result = Resume-OrchMailAddress -Root $c2.State -Address $c2.Address -DshEntry $script:fakeDsh
    Check 'a second resume sees an uncertain claim and refuses' ($result -eq 'uncertain') "result=$result"
    Check 'the uncertain resume moved no mail and launched nothing' ((Get-FolderCount $c2 'inbox') -eq 1 -and (Get-FolderCount $c2 'delivered') -eq 0 -and $script:launches -eq 0) "inbox=$(Get-FolderCount $c2 'inbox') delivered=$(Get-FolderCount $c2 'delivered') launches=$script:launches"
}

function Test-PositiveResume {
    Write-Host "`n[positive-known-none-and-dead]"
    $c = New-Case 'positive-none'
    $runDir = Join-Path $c.Dir 'run'
    $null = [IO.Directory]::CreateDirectory($runDir)
    Write-Session $c $runDir
    $null = Write-Pending $c
    Set-Table @()
    $script:launches = 0
    Set-StubRun $c
    if (-not (Assert-FakeBridge)) { return }
    $result = Resume-OrchMailAddress -Root $c.State -Address $c.Address -DshEntry $script:fakeDsh
    Check 'known-none still delivers exactly once' ($result -eq 'delivered' -and $script:launches -eq 1 -and (Get-FolderCount $c 'inbox') -eq 0 -and (Get-FolderCount $c 'delivered') -eq 1) "result=$result launches=$script:launches"

    $c2 = New-Case 'positive-dead'
    $runDir2 = Join-Path $c2.Dir 'run'
    $null = [IO.Directory]::CreateDirectory($runDir2)
    Write-Session $c2 $runDir2
    $null = Write-Pending $c2
    Set-Table @()
    Write-ActiveRecord $c2 980100 '2026-11-06T23:00:00.0000000Z' 'dead' $false
    $script:launches = 0
    Set-StubRun $c2
    if (-not (Assert-FakeBridge)) { return }
    $result = Resume-OrchMailAddress -Root $c2.State -Address $c2.Address -DshEntry $script:fakeDsh
    Check 'known-dead still delivers exactly once' ($result -eq 'delivered' -and $script:launches -eq 1 -and (Get-FolderCount $c2 'inbox') -eq 0 -and (Get-FolderCount $c2 'delivered') -eq 1) "result=$result launches=$script:launches"
}

try {
    foreach ($name in @('Test-FullPathReplacement', 'Test-StaleObservation', 'Test-PositiveResume')) {
        try { & $name } catch { Check "$name completed without an exception" $false $_.Exception.Message }
    }
} finally {
    $hits = Complete-MailBridgeTestGuard $script:bridgeGuard
    Check 'real bridge spawn tripwire was never hit' (-not $hits.BridgeHit) "file=$($script:bridgeGuard.BridgeTripwire)"
    Check 'provider/dsh spawn tripwire was never hit' (-not $hits.DshHit) "file=$($script:bridgeGuard.DshTripwire)"
    $env:ORCH_TEST_MAIL_PROCESS_TABLE = $script:savedTable
}

Write-Host "`nmail-resume-recheck: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
Write-Host "evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
