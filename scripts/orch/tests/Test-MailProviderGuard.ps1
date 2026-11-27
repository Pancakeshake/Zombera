# Test-MailProviderGuard.ps1 - independent provider-guard boundary for the mail bridge.
# Windows PowerShell 5.1 only. No provider/model/Unity/Blender/real process stop is used.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = [IO.Path]::GetFullPath((Join-Path $testBase ('mail-provider-guard-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)))
if (-not $root.StartsWith($testBase + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a root outside test-state: $root" }
$null = [IO.Directory]::CreateDirectory($root)
$script:passes = 0
$script:failures = 0
$guardPath = Join-Path $labRoot 'scripts\orch\OrchTestProviderGuard.ps1'

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

. (Join-Path $labRoot 'scripts\orch\OrchMailbox.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchMailCommand.ps1')
if (-not (Test-Path function:Assert-OrchTestProviderExecutor)) {
    . $guardPath
}

$savedDsh = $env:ORCH_MAIL_DSH_ENTRY
$savedTrip = $env:ORCH_TEST_MAIL_BRIDGE_TRIPWIRE
try {
    Write-Host "`n[blank-test-executor-refusal]"
    Remove-Item Env:\ORCH_MAIL_DSH_ENTRY -ErrorAction SilentlyContinue
    Remove-Item Env:\ORCH_TEST_MAIL_BRIDGE_TRIPWIRE -ErrorAction SilentlyContinue
    $c = [pscustomobject]@{ Dir = (Join-Path $root 'blank'); State = (Join-Path $root 'blank\state') }
    $null = [IO.Directory]::CreateDirectory($c.State)
    $task = Join-Path $c.Dir 'missing-task.md'
    $session = [pscustomobject]@{ fresh = $false; sessionId = 'session-guard'; labRoot = $c.Dir; workDir = $c.Dir }
    $message = ''
    try { $null = Start-OrchMailBridge -Root $c.State -Address 'worker' -Session $session -TaskFile $task -DshEntry '' }
    catch { $message = $_.Exception.Message }
    Check 'blank test-state executor is refused by the independent provider guard' (
        $message -match 'refusing deepseek launch from isolated test store without an explicit fake executor') "message=$message"
    Check 'refusal happens before the active-record/start side effect' (
        -not (Test-Path (Join-Path $c.State 'mail\worker\active.json')) -and
        -not (Test-Path (Join-Path $c.Dir 'artifacts\agent-bridge'))) 'a start side effect exists'

    Write-Host "`n[explicit-fake-js-accepted]"
    $fakeJs = Join-Path $c.Dir 'fake-deepseek-guard.js'
    Write-Text $fakeJs "// fake deepseek entry for the provider guard`r`n"
    $accepted = $true
    try { $null = Assert-OrchTestProviderExecutor -Root $c.State -Provider 'deepseek' -ExecutorPath $fakeJs }
    catch { $accepted = $false; $message = $_.Exception.Message }
    Check 'an explicit fake-*.js is accepted directly by the shared guard' $accepted "message=$message"

    Write-Host "`n[production-blank-allowed]"
    $nonTest = Join-Path $labRoot 'not-a-test-store'
    $allowed = $true
    try { $null = Assert-OrchTestProviderExecutor -Root $nonTest -Provider 'deepseek' -ExecutorPath '' }
    catch { $allowed = $false; $message = $_.Exception.Message }
    Check 'a non-test store keeps the production blank-executor allowance' $allowed "message=$message"
} finally {
    $env:ORCH_MAIL_DSH_ENTRY = $savedDsh
    $env:ORCH_TEST_MAIL_BRIDGE_TRIPWIRE = $savedTrip
}

Write-Host "`nmail-provider-guard: $script:passes passed, $script:failures failed"
Write-Host "evidence: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
