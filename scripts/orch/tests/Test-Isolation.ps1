# Test-Isolation.ps1 - every suite stays on test-state fixtures; the live roots are optional.
# Must-detect: a usage run whose real transcript root is made unreadable still passes, and
# an explicit test seam proves that same sentinel root WOULD be read without the isolation.
# Windows PowerShell 5.1 only.
[CmdletBinding()]
param([string] $LabRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($LabRoot)) {
    $LabRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
} else {
    $LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
}
$testBase = [IO.Path]::GetFullPath((Join-Path $LabRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('isolation-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$testState = $testBase + '\'
$orch = Join-Path $LabRoot 'scripts\orch\orch.ps1'
$orchDir = Join-Path $LabRoot 'scripts\orch'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
$script:mustDetects = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:mustDetects++; Write-Host "  must-detect  $What" }
    else { $script:failures++; Write-Host "  FAIL must-detect $What  $Detail" }
}
function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Invoke-OrchUsage([string] $StateRoot, [hashtable] $Vars = @{}) {
    $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch, 'usage', '-Json', '-StateRoot', $StateRoot)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@($hostArgs) | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($key in $Vars.Keys) { $psi.EnvironmentVariables[$key] = [string]$Vars[$key] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(120000)
    if (-not $exited) { try { $p.Kill() } catch { } }
    $text = ''; $errText = ''
    try { if ($out.Wait(5000)) { $text = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $errText = $err.Result } } catch { }
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $text; err = $errText }
}
function New-DecoyTranscript([string] $SentinelHome, [string] $Id = 'decoy') {
    $dir = Join-Path $SentinelHome '.claude\projects\A--Zombera-sentinel'
    $line = '{"type":"assistant","timestamp":"2026-11-04T10:00:00.000Z","cwd":"SENTINEL_58MB","gitBranch":"main","message":{"id":"' + $Id + '","role":"assistant","content":[],"usage":{"input_tokens":987654,"cache_creation_input_tokens":0,"cache_read_input_tokens":0,"output_tokens":1,"output_tokens_details":{"thinking_tokens":0}}}}'
    Write-Text (Join-Path $dir ($Id + '.jsonl')) ($line + "`n")
    return $dir
}
function Get-SessionsInput($Data) {
    $sum = [long]0
    foreach ($s in @($Data.sessions)) { $sum += [long]$s.input }
    return $sum
}

Write-Host 'isolation: test-state roots are fixture-only; real roots are opt-in and unreadable-safe'

# 1. Positive control: the sentinel would be read if the test-state guard let the fallback run.
$goodHome = Join-Path $root 'sentinel-good'
$null = New-DecoyTranscript $goodHome 'decoy'
$goodState = Join-Path $root 'state-good'
$null = New-Item -ItemType Directory -Path $goodState -Force
$allowVars = @{
    USERPROFILE = $goodHome; ORCH_TEST_USAGE_ALLOW_REAL_ROOTS = '1'
    ORCH_TEST_USAGE_CLAUDE_ROOTS = ''; ORCH_TEST_USAGE_BRIDGE_ROOTS = ''
    ORCH_TEST_USAGE_EDITOR_JOB = ''; ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
}
$control = Invoke-OrchUsage $goodState $allowVars
$controlData = $null
try { $controlData = ConvertFrom-Json -InputObject $control.out -ErrorAction Stop } catch { }
MustDetect 'the sentinel transcript is readable only through the explicit fallback seam' (
    $control.exit -eq 0 -and $null -ne $controlData -and (Get-SessionsInput $controlData) -eq 987654) "exit=$($control.exit) $($control.err)"

# 2. Default: the same sentinel is invisible under test-state unless a suite names a fixture.
$isoState = Join-Path $root 'state-isolated'
$null = New-Item -ItemType Directory -Path $isoState -Force
$isoVars = @{
    USERPROFILE = $goodHome
    ORCH_TEST_USAGE_CLAUDE_ROOTS = ''; ORCH_TEST_USAGE_BRIDGE_ROOTS = ''
    ORCH_TEST_USAGE_EDITOR_JOB = ''; ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
}
$iso = Invoke-OrchUsage $isoState $isoVars
$isoData = $null
try { $isoData = ConvertFrom-Json -InputObject $iso.out -ErrorAction Stop } catch { }
Check 'a test-state usage run reads no live transcript by default' (
    $iso.exit -eq 0 -and $null -ne $isoData -and @($isoData.sessions).Count -eq 0 -and (Get-SessionsInput $isoData) -eq 0 -and
    -not $iso.out.Contains('SENTINEL_58MB') -and -not $iso.out.Contains('987654')) "exit=$($iso.exit) $($iso.err)"

# 3. The real root made unreadable: the suite still exits cleanly with a zero report.
$badHome = Join-Path $root 'sentinel-bad'
$null = New-Item -ItemType Directory -Path (Join-Path $badHome '.claude') -Force
Write-Text (Join-Path $badHome '.claude\projects') 'this is a file, not a project directory'
$badState = Join-Path $root 'state-unreadable'
$null = New-Item -ItemType Directory -Path $badState -Force
$badVars = @{
    USERPROFILE = $badHome; ORCH_TEST_USAGE_ALLOW_REAL_ROOTS = '1'
    ORCH_TEST_USAGE_CLAUDE_ROOTS = ''; ORCH_TEST_USAGE_BRIDGE_ROOTS = ''
    ORCH_TEST_USAGE_EDITOR_JOB = ''; ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
}
$bad = Invoke-OrchUsage $badState $badVars
$badData = $null
try { $badData = ConvertFrom-Json -InputObject $bad.out -ErrorAction Stop } catch { }
MustDetect 'a suite passes when the real transcript root is made unreadable' (
    $bad.exit -eq 0 -and $null -ne $badData -and @($badData.sessions).Count -eq 0 -and (Get-SessionsInput $badData) -eq 0) "exit=$($bad.exit) $($bad.err)"

# 4. Chat roots use the same fixture-only default under test-state.
. (Join-Path $orchDir 'OrchStore.ps1')
. (Join-Path $orchDir 'OrchChats.ps1')
$chatRoot = Get-OrchChatTestRoot $badState 'ORCH_TEST_CHATS_PROJECTS_ROOT' (Join-Path $badHome '.claude\projects')
Check 'an unset test-state chat root is empty, never the live projects tree' ([string]::IsNullOrWhiteSpace([string]$chatRoot)) "root=$chatRoot"

# 5. Compare output roots stay under the named test-state root, never the lab-wide folder.
. (Join-Path $orchDir 'OrchDispatchCompareOutput.ps1')
$compareRoot = $null
$compareError = ''
try { $compareRoot = Get-OrchDispatchCompareOutputRoot -Root $badState } catch { $compareError = $_.Exception.Message }
Check 'a test-state compare root resolves under that root' (
    [string]$compareRoot -eq (Join-Path $badState 'compare')) "root=$compareRoot $compareError"

# 6. A test process refuses a root outside test-state instead of falling back to the lab folder.
$oldCompare = $env:ORCH_TEST_COMPARE
$env:ORCH_TEST_COMPARE = '1'
try {
    $outsideRefused = $false
    $outsideCode = -1
    $outsideMessage = ''
    try { $null = Get-OrchDispatchCompareOutputRoot -Root (Join-Path $LabRoot 'scripts') }
    catch { $outsideRefused = $true; $outsideCode = [int]$_.Exception.Data['OrchExit']; $outsideMessage = $_.Exception.Message }
    Check 'a test process refuses a compare root outside test-state' (
        $outsideRefused -and $outsideCode -eq 3) "threw=$outsideRefused exit=$outsideCode $outsideMessage"

    # 7. An explicit -OutDir is refused outside test-state and kept in full inside it.
    $outsideDirRefused = $false
    $outsideDirCode = -1
    $outsideDirMessage = ''
    try { $null = Get-OrchDispatchCompareOutputRoot -Root $badState -OutDir (Join-Path $LabRoot 'scripts\compare-out') }
    catch { $outsideDirRefused = $true; $outsideDirCode = [int]$_.Exception.Data['OrchExit']; $outsideDirMessage = $_.Exception.Message }
    Check 'a test process refuses an -OutDir outside test-state' (
        $outsideDirRefused -and $outsideDirCode -eq 3) "threw=$outsideDirRefused exit=$outsideDirCode $outsideDirMessage"

    $allowedDir = Join-Path $root 'compare-out'
    $allowedPath = $null
    $allowedMessage = ''
    try { $allowedPath = Get-OrchDispatchCompareOutputRoot -Root $badState -OutDir $allowedDir } catch { $allowedMessage = $_.Exception.Message }
    Check 'a test-state -OutDir is returned as the full path' (
        -not [string]::IsNullOrWhiteSpace([string]$allowedPath) -and
        [string]$allowedPath -eq [IO.Path]::GetFullPath($allowedDir)) "out=$allowedPath $allowedMessage"
} finally {
    if ($null -eq $oldCompare) { Remove-Item Env:\ORCH_TEST_COMPARE -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_COMPARE = $oldCompare }
}

Write-Host ''
Write-Host ("isolation: {0} passed, {1} failed, {2} must-detects" -f $script:passes, $script:failures, $script:mustDetects)
if ($script:failures -gt 0) { exit 1 }
exit 0
