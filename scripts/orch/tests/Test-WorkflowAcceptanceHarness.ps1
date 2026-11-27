[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot 'WorkflowAcceptance.Guards.ps1')
. (Join-Path $PSScriptRoot 'WorkflowAcceptance.helpers.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRoot = Join-Path (Join-Path $labRoot 'test-state') ('workflow-harness-selfcheck-' + [guid]::NewGuid().ToString('N'))
$null = Assert-WorkflowAcceptanceRoots -SourceRoot $labRoot -CaseRoot $stateRoot
$null = New-Item -ItemType Directory -Path $stateRoot -Force
$script:WfAllowedExe = @('C:\Program Files\nodejs\node.exe')
$failures = New-Object System.Collections.Generic.List[string]
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') { if (-not $Ok) { $failures.Add($Name + $(if($Detail){': '+$Detail})) } }
function Test-LaunchHandleOrder([string] $Source, [string] $FunctionName) {
    $start = $Source.IndexOf("function $FunctionName", [StringComparison]::Ordinal)
    if ($start -lt 0) { return $false }
    $next = $Source.IndexOf("`nfunction ", $start + 1, [StringComparison]::Ordinal)
    if ($next -lt 0) { $next = $Source.Length }
    $body = $Source.Substring($start, $next - $start)
    $sample = $body.IndexOf('Wait-WfObservedProcessCreatedUtc $p', [StringComparison]::Ordinal)
    $match = [regex]::Match($body, '\$p\.Start\(\)\s*;\s*\$originalHandle\s*=\s*\$p\.Handle(?=;|\r?\n)')
    return ($match.Success -and $sample -gt $match.Index)
}
$helperSource = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'WorkflowAcceptance.helpers.ps1'))
Check 'CLI launch reads the original process handle before PID/CIM identity sampling' (Test-LaunchHandleOrder $helperSource 'Start-WfCliProcess')
Check 'server launch reads the original process handle before PID/CIM identity sampling' (Test-LaunchHandleOrder $helperSource 'Start-WfServer')
$pidInterposed = $helperSource.Replace('$p.Start(); $originalHandle = $p.Handle;', '$p.Start(); $interveningPid = $p.Id; $originalHandle = $p.Handle;')
$handleOmitted = $helperSource.Replace('$originalHandle = $p.Handle;', '')
Check 'handle order guard rejects a PID read inserted before handle acquisition' (-not (Test-LaunchHandleOrder $pidInterposed 'Start-WfCliProcess') -and -not (Test-LaunchHandleOrder $pidInterposed 'Start-WfServer'))
Check 'handle order guard rejects omitted handle acquisition' (-not (Test-LaunchHandleOrder $handleOmitted 'Start-WfCliProcess') -and -not (Test-LaunchHandleOrder $handleOmitted 'Start-WfServer'))

$case = New-WfCase 'node' 'Node failure propagation'
Add-WfNodeChecks $case ([pscustomobject]@{ exit=1; error='synthetic exception'; checks=@([pscustomobject]@{ name='partial'; ok=$true; detail='' }) })
Check 'Node nonzero exit plus error cannot pass' (@($case.checks | Where-Object { $_.name -eq 'Node client exited successfully without a runtime error' -and -not $_.ok }).Count -eq 1)
$emptyCase = New-WfCase 'node-empty' 'Missing node result'
Add-WfNodeChecks $emptyCase ([pscustomobject]@{ exit=0; error=''; checks=@() })
Check 'empty checks still require successful process and no error' (@($emptyCase.checks | Where-Object { -not $_.ok }).Count -eq 0 -and @($emptyCase.checks | Where-Object { $_.name -eq 'Node client exited successfully without a runtime error' }).Count -eq 1)

$stamp = [datetime]::SpecifyKind([datetime]'2026-11-08T01:02:03Z', [DateTimeKind]::Utc)
Check 'same PID with exact creation timestamp is owned' (Test-WfProcessCreationIdentity 91 $stamp 91 $stamp)
Check 'reused PID with a different creation timestamp is refused' (-not (Test-WfProcessCreationIdentity 91 $stamp 91 $stamp.AddSeconds(1)))
Check 'same timestamp with a different PID is refused' (-not (Test-WfProcessCreationIdentity 91 $stamp 92 $stamp))
$disposed = New-Object Diagnostics.Process; $disposed.Dispose()
Check 'disposed/exited process handle is never treated as owned' (-not (Test-WfHeldProcessIdentity $disposed $stamp))

$origin = 'http://127.0.0.1:50123'
Check 'owned API target is accepted' ((Assert-WorkflowAcceptanceHttpTarget $origin '/api/state').AbsoluteUri -eq ($origin + '/api/state'))
foreach ($target in @('//example.invalid/x', 'https://example.invalid/', 'http://127.0.0.1:50124/', 'file:///tmp/x', 'data:text/plain,x', 'javascript:alert(1)')) {
    $refused = $false; try { $null = Assert-WorkflowAcceptanceHttpTarget $origin $target } catch { $refused = $true }
    Check ("unsafe HTTP target refused: " + $target) $refused
}

$six = @('happy','image','reconnect','duplicate','failure','late' | ForEach-Object { [pscustomobject]@{ id=$_; status='passed' } })
Check 'six completed scenarios can PASS' ((Get-WfOverallStatus $true $true '' $six) -eq 'PASS')
Check 'not-run scenario cannot PASS' ((Get-WfOverallStatus $true $true '' @($six | Where-Object id -ne 'late')) -eq 'FAIL')
$blockedCases = @($six | Where-Object { $_.id -ne 'late' }); $blockedCases += [pscustomobject]@{id='late';status='blocked'}
Check 'blocked scenario takes precedence over incomplete scenario set' ((Get-WfOverallStatus $true $true '' $blockedCases) -eq 'BLOCKED')

$node = 'C:\Program Files\nodejs\node.exe'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
if (-not (Test-Path -LiteralPath $node -PathType Leaf)) { throw 'harness selfcheck: pinned node.exe is unavailable' }
$script:WfAllowedExe = @($node,$psExe)
$nodeTest = Join-Path $PSScriptRoot 'WorkflowAcceptance.boundary.test.js'
$nodeRun = Start-WfCliProcess -Exe $node -Arguments @($nodeTest) -WorkDir (Split-Path $PSScriptRoot -Parent | Split-Path -Parent | Split-Path -Parent) -TimeoutMs 15000
Check 'Node fetch boundary selfcheck succeeds' ($nodeRun.Exit -eq 0 -and $nodeRun.Out -match 'PASS request boundary')
$scenarioPath = Join-Path $stateRoot 'boundary-scenario.json'; $resultPath = Join-Path $stateRoot 'boundary-result.json'
Save-WfJson $scenarioPath ([ordered]@{ mode='boundary'; baseUrl='http://127.0.0.1:50123'; token='synthetic-only'; clientPath=(Join-Path $PSScriptRoot 'WorkflowAcceptance.client.js') })
$clientPath = Join-Path $PSScriptRoot 'WorkflowAcceptance.client.js'
$clientRun = Start-WfCliProcess -Exe $node -Arguments @($clientPath,$scenarioPath,$resultPath) -WorkDir (Split-Path $PSScriptRoot -Parent | Split-Path -Parent | Split-Path -Parent) -TimeoutMs 15000
$clientResult = Read-WfJson $resultPath
$clientCase = New-WfCase 'actual-client-boundary' 'Actual client boundary scenario'
if ($null -ne $clientResult) { $clientResult | Add-Member -NotePropertyName exit -NotePropertyValue ([int]$clientRun.Exit) -Force; $clientResult | Add-Member -NotePropertyName error -NotePropertyValue ([string]$clientResult.error) -Force; Add-WfNodeChecks $clientCase $clientResult }
Check 'actual client boundary mode exits cleanly and proves zero network calls' ($clientRun.Exit -eq 0 -and $null -ne $clientResult -and @($clientResult.checks | Where-Object { -not $_.ok }).Count -eq 0 -and [int]$clientResult.data.networkCalls -eq 0)

$childLab = Join-Path $stateRoot 'separate-thread-workdir'; $captureDir = Join-Path $stateRoot 'captures'
$null = New-Item -ItemType Directory -Path $childLab,$captureDir -Force
$nonce = 'abc123def456'; $taskPath = Join-Path $stateRoot 'worker-task.md'
Save-WfText $taskPath "## User message`nA private harness worker WF-$nonce"
Save-WfJson (Join-Path $stateRoot 'wf-plan.json') ([ordered]@{ $nonce=[ordered]@{ holdForReload=$false; fail=$false } })
$fake = Join-Path $PSScriptRoot 'WorkflowAcceptance.fake-worker.ps1'
$fakeEnv = @{ ORCH_REPO_ROOT=$labRoot; WF_STATE_ROOT=$stateRoot; WF_CAPTURE_DIR=$captureDir }
$workerRun = Start-WfCliProcess -Exe $psExe -Arguments @('-NoProfile','-ExecutionPolicy','Bypass','-File',$fake,'-TaskFile',$taskPath,'-LabRoot',$childLab,'-WorkDir',$childLab,'-Role','worker','-Address','fixture-worker') -WorkDir $childLab -Env $fakeEnv -TimeoutMs 20000
$workerCapturePath = Get-ChildItem -LiteralPath $captureDir -Filter 'capture-*.json' -File | Select-Object -First 1
$workerCapture = if ($workerCapturePath) { Read-WfJson $workerCapturePath.FullName } else { $null }
$workerDir = if ($workerCapture) { [string]$workerCapture.runDir } else { '' }
Check 'actual fake worker resolves helpers from source root, not its per-thread LabRoot' ($workerRun.Exit -eq 0 -and $workerRun.Out -match '"ok":true' -and $null -ne $workerCapture -and [string]$workerCapture.lab -eq $childLab -and [string]$workerCapture.creationUtc -match 'Z$')
$workerArtifacts = ($null -ne $workerCapture -and (Test-Path -LiteralPath (Join-Path $workerDir 'events.ndjson')) -and (Test-Path -LiteralPath (Join-Path $workerDir 'final.txt')) -and (Test-Path -LiteralPath (Join-Path $workerDir 'run.json')))
Check 'actual fake worker emits capture, public progress, final and run metadata' $workerArtifacts

$holdNonce = 'fedcba987654'; $holdState = Join-Path $stateRoot 'held-child-state'; $holdCapture = Join-Path $holdState 'captures'
$holdLab = Join-Path $stateRoot 'held-child-workdir'; $holdTask = Join-Path $stateRoot 'held-worker-task.md'
$null = New-Item -ItemType Directory -Path $holdState,$holdCapture,$holdLab -Force
Save-WfText $holdTask "## User message`nA private held child WF-$holdNonce"
Save-WfJson (Join-Path $holdState 'wf-plan.json') ([ordered]@{ $holdNonce=[ordered]@{ holdForReload=$true; fail=$false } })
$holdEnv = @{ ORCH_REPO_ROOT=$labRoot; WF_STATE_ROOT=$holdState; WF_CAPTURE_DIR=$holdCapture }
$launcher = Join-Path $PSScriptRoot 'WorkflowAcceptance.launch-child.ps1'
$parentRun = Start-WfCliProcess -Exe $psExe -Arguments @('-NoProfile','-ExecutionPolicy','Bypass','-File',$launcher,'-PowerShellExe',$psExe,'-FakeWorker',$fake,'-TaskFile',$holdTask,'-LabRoot',$holdLab,'-WorkDir',$holdLab) -WorkDir $holdLab -Env $holdEnv -TimeoutMs 15000 -CaptureOutput $false
$holdCapturePath = $null; $holdCaptureRow = $null
$deadline = (Get-Date).AddSeconds(8)
while ((Get-Date) -lt $deadline -and $null -eq $holdCaptureRow) {
    $holdCapturePath = Get-ChildItem -LiteralPath $holdCapture -Filter 'capture-*.json' -File | Select-Object -First 1
    if ($holdCapturePath) { $holdCaptureRow = Read-WfJson $holdCapturePath.FullName } else { Start-Sleep -Milliseconds 50 }
}
$heldLive = Test-WfCaptureProcessLive $holdCaptureRow
Check 'parent CLI exits while its fake worker child remains held and live' ($parentRun.Exit -eq 0 -and $null -ne $holdCaptureRow -and $heldLive) "exit=$($parentRun.Exit) capture=$($null -ne $holdCaptureRow) live=$heldLive captured=$($holdCaptureRow.creationUtc) observed=$(if($holdCaptureRow){Get-WfObservedProcessCreatedUtc ([int]$holdCaptureRow.pid)})"
Save-WfText (Join-Path $holdState 'reconnect.release') 'release fixture child'
$releaseDeadline = (Get-Date).AddSeconds(10)
while ((Get-Date) -lt $releaseDeadline -and (Test-WfCaptureProcessLive $holdCaptureRow)) { Start-Sleep -Milliseconds 50 }
$heldArtifacts = if ($holdCaptureRow) { [string]$holdCaptureRow.runDir } else { '' }
Check 'released fixture child exits and emits terminal files without PID-based stopping' (-not (Test-WfCaptureProcessLive $holdCaptureRow) -and (Test-Path -LiteralPath (Join-Path $heldArtifacts 'final.txt')) -and (Test-Path -LiteralPath (Join-Path $heldArtifacts 'run.json')))

Save-WfJson (Join-Path $stateRoot 'wf-plan.json') ([ordered]@{ $nonce=[ordered]@{ holdForReload=$true; fail=$false } })
$orchRun = Start-WfCliProcess -Exe $psExe -Arguments @('-NoProfile','-ExecutionPolicy','Bypass','-File',$fake,'-TaskFile',$taskPath,'-LabRoot',$childLab,'-WorkDir',$childLab,'-Role','orchestrator','-Address','fixture-orchestrator') -WorkDir $childLab -Env $fakeEnv -TimeoutMs 20000
Check 'reconnect release wait never blocks the orchestrator role' ($orchRun.Exit -eq 0 -and $orchRun.Out -match '"ok":true')

if ($failures.Count) { [Console]::Error.WriteLine(($failures -join "`n")); exit 1 }
[Console]::WriteLine('Workflow acceptance harness selfchecks passed: Node propagation, process identity, status precedence, HTTP boundary.')
