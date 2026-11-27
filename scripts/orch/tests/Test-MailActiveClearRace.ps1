# Test-MailActiveClearRace.ps1 - coordinated writer-vs-clear for the per-address active mutex.
# Windows PowerShell 5.1 only. The writer is a fake child process that only writes an active
# record; no model, editor, worker dispatch, process-stop API or generic kill is used.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('mail-active-race-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

. (Join-Path $labRoot 'scripts\orch\OrchMailbox.ps1')
$script:savedProcessTable = $env:ORCH_TEST_MAIL_PROCESS_TABLE
Remove-Item Env:\ORCH_TEST_MAIL_PROCESS_TABLE -ErrorAction SilentlyContinue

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
function Write-Json([string] $Path, $Object) { Write-Text $Path ((ConvertTo-Json -InputObject $Object -Depth 8 -Compress) + "`n") }
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path)) -ErrorAction Stop) } catch { return $null }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function New-Case([string] $Name) {
    $dir = Join-Path $root $Name
    $state = Join-Path $dir 'state'
    $null = [IO.Directory]::CreateDirectory($state)
    return [pscustomobject]@{ Name = $Name; Dir = $dir; State = $state; Address = 'race-worker' }
}
function Get-AddressDir($Case) { return (Join-Path (Join-Path $Case.State 'mail') $Case.Address) }
function Write-OldRecord($Case, [int] $ProcId, [string] $Identity) {
    $record = [ordered]@{
        pid = $ProcId; runDir = 'old'; utc = '2026-11-07T02:00:00.000Z'; pidCreated = $Identity; resuming = $false
    }
    Write-Json (Join-Path (Get-AddressDir $Case) 'active.json') $record
    return (Get-OrchMailActive $Case.State $Case.Address)
}
function Start-Writer($Case, [string] $Signal, [int] $ProcId, [string] $RunDir) {
    $script:writerScript = Join-Path $root 'writer.ps1'
    if (-not [IO.File]::Exists($script:writerScript)) {
        Write-Text $script:writerScript @'
param([string] $LabRoot, [string] $State, [string] $Address, [string] $Signal, [int] $ProcessId, [string] $RunDir)
$ErrorActionPreference = 'Stop'
. (Join-Path $LabRoot 'scripts\orch\OrchMailbox.ps1')
$deadline = (Get-Date).AddSeconds(10)
while ((Get-Date) -lt $deadline -and -not [IO.File]::Exists($Signal + '.ready')) { Start-Sleep -Milliseconds 20 }
[IO.File]::WriteAllText($Signal + '.attempt', 'attempt')
Set-OrchMailActive -Root $State -Address $Address -ProcessId $ProcessId -RunDir $RunDir -Resuming
[IO.File]::WriteAllText($Signal + '.written', 'written')
'@
    }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $script:writerScript,
        '-LabRoot', $labRoot, '-State', $Case.State, '-Address', $Case.Address, '-Signal', $Signal,
        '-ProcessId', [string]$ProcId, '-RunDir', $RunDir) | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    return [pscustomobject]@{ Process = $p; Out = $out; Err = $err }
}
function Wait-Writer($Writer, [int] $LimitSec = 30) {
    $exited = $Writer.Process.WaitForExit($LimitSec * 1000)
    $stdout = ''; $stderr = ''
    try { if ($Writer.Out.Wait(5000)) { $stdout = $Writer.Out.Result } } catch { }
    try { if ($Writer.Err.Wait(5000)) { $stderr = $Writer.Err.Result } } catch { }
    $code = -999
    if ($Writer.Process.HasExited) { $code = $Writer.Process.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr; exited = $exited }
}
function Wait-File([string] $Path, [int] $Seconds = 10) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline -and -not [IO.File]::Exists($Path)) { Start-Sleep -Milliseconds 20 }
    return [IO.File]::Exists($Path)
}
# The pre-sync clear: read/compare, then delete without holding the active mutex and
# without re-reading. This is the semantic negative control, not production code.
function Clear-OldUnlocked($Case, $Snapshot, [string] $Signal) {
    $path = Join-Path (Get-AddressDir $Case) 'active.json'
    if (-not [IO.File]::Exists($path)) { return }
    $active = Get-OrchMailActive $Case.State $Case.Address
    if (-not (Test-OrchMailActiveRecordSame $active $Snapshot)) { return }
    Write-Text ($Signal + '.ready') 'ready'
    $null = Wait-File ($Signal + '.written') 10
    try { [IO.File]::Delete($path) } catch { }
}

$identity = Get-OrchMailProcessCreationIdentity -Root (New-Case 'identity').State -ProcessId $PID
Check 'the harness process has a real creation identity' (-not [string]::IsNullOrWhiteSpace($identity)) "identity=$identity"

Write-Host "`n[root-lock-order]"
$c = New-Case 'root-lock-order'
$lock = Enter-OrchLock $c.State
try {
    Set-OrchMailActive -Root $c.State -Address $c.Address -ProcessId $PID -RunDir 'root-order'
    $active = Get-OrchMailActive $c.State $c.Address
    Clear-OrchMailActive -Root $c.State -Address $c.Address -ExpectedRecord $active
} finally { Exit-OrchLock $lock }
Check 'Set and Clear under the Root lock complete without deadlock' ($null -eq (Get-OrchMailActive $c.State $c.Address)) 'active remains'

function Invoke-FixedCase([string] $Name, [string] $Form) {
    $c = New-Case $Name
    $snapshot = Write-OldRecord $c $PID $identity
    $signal = Join-Path $c.Dir 'signal'
    $saved = $env:ORCH_TEST_MAIL_ACTIVE_CLEAR_SIGNAL
    try {
        $env:ORCH_TEST_MAIL_ACTIVE_CLEAR_SIGNAL = $signal
        $writer = Start-Writer $c $signal $PID ('replacement-' + $Form)
        if ($Form -eq 'expected') {
            Clear-OrchMailActive -Root $c.State -Address $c.Address -ExpectedRecord $snapshot
        } elseif ($Form -eq 'pid') {
            Clear-OrchMailActive -Root $c.State -Address $c.Address -ProcessId $PID
        } else {
            Clear-OrchMailActive -Root $c.State -Address $c.Address
        }
        $run = Wait-Writer $writer
        $active = Get-OrchMailActive $c.State $c.Address
        Check ("fixed $Form writer exits 0") ($run.exited -and $run.exit -eq 0) "exit=$($run.exit) err=$($run.err)"
        Check ("fixed $Form preserves the replacement written in the clear window") (
            $null -ne $active -and [string]$active.runDir -eq ('replacement-' + $Form) -and
            [int]$active.pid -eq $PID -and [string]$active.pidCreated -eq $identity) ($active | ConvertTo-Json -Compress)
    } finally {
        $env:ORCH_TEST_MAIL_ACTIVE_CLEAR_SIGNAL = $saved
    }
}

Write-Host "`n[fixed-expected]"
Invoke-FixedCase 'fixed-expected' 'expected'
Write-Host "`n[fixed-legacy-pid]"
Invoke-FixedCase 'fixed-legacy-pid' 'pid'
Write-Host "`n[fixed-no-filter]"
Invoke-FixedCase 'fixed-no-filter' 'none'

Write-Host "`n[old-unlocked-negative-control]"
$c = New-Case 'old-expected'
$snapshot = Write-OldRecord $c $PID $identity
$signal = Join-Path $c.Dir 'signal'
$writer = Start-Writer $c $signal $PID 'replacement-old'
Clear-OldUnlocked $c $snapshot $signal
$run = Wait-Writer $writer
$active = Get-OrchMailActive $c.State $c.Address
Check 'the negative-control writer really wrote its replacement' (Test-Path (Join-Path $c.Dir 'signal.written')) "exit=$($run.exit)"
MustDetect 'the old unlocked clear loses the replacement written after its compare' ($null -eq $active) "active=$($active | ConvertTo-Json -Compress) exit=$($run.exit)"

Write-Host "`nmail-active-race: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
Write-Host "evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
