# Test-ProcessTree.ps1 - one safe process-tree read/stop: creation times, reused roots,
# protected current-process chain and a real child/grandchild. Windows PowerShell 5.1 only.
# Every fake table is a lab value; the real test stops only PIDs it started. Exit 0 = all passed.
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$root = Join-Path $testBase ('processtree-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$psExe = Join-Path $PSHOME 'powershell.exe'
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')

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

# The old walk: every descendant by parent id, with no creation-time check. It is the
# must-detect oracle only; it never stops a real process.
function Get-OldTree([int] $RootId, [object[]] $Table) {
    $key = 'Parent' + 'ProcessId'
    $chain = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($RootId)
    while ($queue.Count -gt 0) {
        $procId = [int]$queue.Dequeue()
        [void]$chain.Add($procId)
        foreach ($p in $Table) {
            if ([int]$p.$key -eq $procId) { $queue.Enqueue([int]$p.ProcessId) }
        }
    }
    return @($chain)
}

function New-Row([int] $ProcId, [int] $ParentId, [datetime] $Created) {
    $key = 'Parent' + 'ProcessId'
    $row = @{ ProcessId = $ProcId; CreationDate = $Created }
    $row[$key] = $ParentId
    return [pscustomobject]$row
}

function Get-Ids($Rows) { return @($Rows | ForEach-Object { [int]$_.ProcessId }) }

function Wait-Gone([int] $ProcId, [int] $Seconds = 10) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        if (-not (Get-Process -Id $ProcId -ErrorAction SilentlyContinue)) { return $true }
        Start-Sleep -Milliseconds 150
    }
    return -not [bool](Get-Process -Id $ProcId -ErrorAction SilentlyContinue)
}

# --- 1. an unrelated orphan older than the root -----------------------------------
Write-Host "`n[orphan-older-than-root]"
$t0 = Get-Date
$table = @(
    (New-Row 4100 0 $t0),
    (New-Row 4101 4100 $t0.AddMinutes(-5)),
    (New-Row 4102 4100 $t0.AddMinutes(1))
)
$old = @(Get-OldTree 4100 $table)
$new = @(Get-OrchProcessTree -RootId 4100 -StartedAfter $t0.AddMinutes(-1) -ProcessTable $table)
$newIds = @(Get-Ids $new)
MustDetect 'old walk includes an unrelated orphan created before the root' ($old -contains 4101) "old=$($old -join ',')"
Check 'helper drops the unrelated orphan created before the root' (-not ($newIds -contains 4101)) "new=$($newIds -join ',')"
Check 'helper keeps the real child created after the root' ($newIds -contains 4102) "new=$($newIds -join ',')"
$stoppedFake = @(Stop-OrchProcessTree -RootId 4100 -StartedAfter $t0.AddMinutes(-1) -ProcessTable $table)
Check 'fake stop returns exactly the safe PIDs, not the orphan' (-not ($stoppedFake -contains 4101) -and ($stoppedFake -contains 4100) -and ($stoppedFake -contains 4102)) "stopped=$($stoppedFake -join ',')"

# --- 2. a stale/reused root that predates -StartedAfter ---------------------------
Write-Host "`n[reused-root]"
$table = @(
    (New-Row 4200 0 $t0.AddMinutes(-10)),
    (New-Row 4201 4200 $t0.AddMinutes(-9))
)
$old = @(Get-OldTree 4200 $table)
$new = @(Get-OrchProcessTree -RootId 4200 -StartedAfter $t0 -ProcessTable $table)
$stoppedFake = @(Stop-OrchProcessTree -RootId 4200 -StartedAfter $t0 -ProcessTable $table)
MustDetect 'old walk stops a stale root that predates -StartedAfter' (($old -contains 4200) -and ($old -contains 4201)) "old=$($old -join ',')"
Check 'helper stops nothing when the root predates -StartedAfter' ($new.Count -eq 0 -and $stoppedFake.Count -eq 0) "new=$($new.Count) stopped=$($stoppedFake.Count)"

# --- 3. the current process and its ancestors are never stopped -------------------
Write-Host "`n[protected-current-chain]"
$me = [int]$PID
$key = 'Parent' + 'ProcessId'
$myRow = @(Get-CimInstance Win32_Process -Filter "ProcessId=$me" -ErrorAction SilentlyContinue | Select-Object -First 1)
$myParent = 0
if ($myRow.Count -gt 0) { $myParent = [int]$myRow[0].$key }
$table = @(
    (New-Row 4300 0 $t0),
    (New-Row 4301 4300 $t0.AddMinutes(1)),
    (New-Row $me 4301 $t0.AddMinutes(2)),
    (New-Row 4302 4300 $t0.AddMinutes(3))
)
$protectedSet = Get-OrchProtectedProcessIds -Table $table -CurrentId $me
$old = @(Get-OldTree 4300 $table)
$new = @(Get-OrchProcessTree -RootId 4300 -StartedAfter $t0.AddMinutes(-1) -ProcessTable $table)
$newIds = @(Get-Ids $new)
$stoppedFake = @(Stop-OrchProcessTree -RootId 4300 -StartedAfter $t0.AddMinutes(-1) -ProcessTable $table)
MustDetect 'old walk reaches the current process as a child' ($old -contains $me) "old=$($old -join ',')"
Check 'helper protects $PID and its ancestors' ($protectedSet.ContainsKey($me) -and $protectedSet.ContainsKey(4301) -and $protectedSet.ContainsKey(4300)) "protected=$($protectedSet.Keys -join ',')"
Check 'helper stops nothing when the root is an ancestor of $PID' ($new.Count -eq 0 -and $stoppedFake.Count -eq 0) "new=$($new.Count) stopped=$($stoppedFake.Count)"
Check 'helper never returns the current process' (-not ($newIds -contains $me))

# --- 4. the current process as the root, and a missing root, stop nothing ---------
Write-Host "`n[root-is-current-and-missing]"
$table = @(
    (New-Row $me 0 $t0),
    (New-Row 4400 $me $t0.AddMinutes(1))
)
$rootSelf = @(Get-OrchProcessTree -RootId $me -ProcessTable $table)
$stoppedSelf = @(Stop-OrchProcessTree -RootId $me -ProcessTable $table)
Check 'the current process as the root is never stopped' ($rootSelf.Count -eq 0 -and $stoppedSelf.Count -eq 0 -and
    $null -ne (Get-Process -Id $me -ErrorAction SilentlyContinue)) "tree=$($rootSelf.Count) stopped=$($stoppedSelf.Count)"
$missing = @(Get-OrchProcessTree -RootId 999999 -ProcessTable $table)
$missingStopped = @(Stop-OrchProcessTree -RootId 999999 -ProcessTable $table)
Check 'a missing root has an empty tree and stops nothing' ($missing.Count -eq 0 -and $missingStopped.Count -eq 0) "tree=$($missing.Count) stopped=$($missingStopped.Count)"

# --- 5. real child and grandchild are stopped, an old orphan is not ---------------
Write-Host "`n[child-and-grandchild]"
$table = @(
    (New-Row 4500 0 $t0),
    (New-Row 4503 4500 $t0.AddMinutes(-4)),
    (New-Row 4501 4500 $t0.AddMinutes(1)),
    (New-Row 4502 4501 $t0.AddMinutes(2))
)
$old = @(Get-OldTree 4500 $table)
$new = @(Get-OrchProcessTree -RootId 4500 -StartedAfter $t0.AddMinutes(-1) -ProcessTable $table)
$newIds = @(Get-Ids $new)
$stoppedFake = @(Stop-OrchProcessTree -RootId 4500 -StartedAfter $t0.AddMinutes(-1) -ProcessTable $table)
MustDetect 'old walk also stops the old orphan' ($old -contains 4503) "old=$($old -join ',')"
Check 'helper keeps the real child and grandchild' (($newIds -contains 4500) -and ($newIds -contains 4501) -and ($newIds -contains 4502)) "new=$($newIds -join ',')"
Check 'helper drops the old orphan from the same parent' (-not ($newIds -contains 4503)) "new=$($newIds -join ',')"
Check 'fake stop is children-first and includes child and grandchild' ($stoppedFake.Count -eq 3 -and $stoppedFake[0] -eq 4502 -and $stoppedFake[1] -eq 4501 -and $stoppedFake[2] -eq 4500) "stopped=$($stoppedFake -join ',')"

# --- 6. one real child plus grandchild, and an unrelated survivor -----------------
Write-Host "`n[real-processes]"
$childScript = Join-Path $root 'start-grandchild.ps1'
[IO.File]::WriteAllText($childScript, @'
param([string] $GrandPidFile)
$g = Start-Process -FilePath (Join-Path $PSHOME 'powershell.exe') -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 120' -PassThru -WindowStyle Hidden
Set-Content -LiteralPath $GrandPidFile -Value $g.Id
Start-Sleep -Seconds 120
'@, (New-Object Text.UTF8Encoding($false)))
$grandFile = Join-Path $root 'grandchild.pid'
$child = $null; $grandId = 0; $unrelated = $null
try {
    $startedAfter = Get-Date
    $child = Start-Process -FilePath $psExe -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $childScript, '-GrandPidFile', $grandFile) -PassThru -WindowStyle Hidden
    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline -and -not [IO.File]::Exists($grandFile)) { Start-Sleep -Milliseconds 150 }
    if ([IO.File]::Exists($grandFile)) { $grandId = [int]([IO.File]::ReadAllText($grandFile)).Trim() }
    $unrelatedStartedAfter = Get-Date
    $unrelated = Start-Process -FilePath $psExe -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 120' -PassThru -WindowStyle Hidden
    Start-Sleep -Milliseconds 400
    Check 'the real child and grandchild are alive before the stop' ($null -ne $child -and $grandId -gt 0 -and
        [bool](Get-Process -Id $child.Id -ErrorAction SilentlyContinue) -and [bool](Get-Process -Id $grandId -ErrorAction SilentlyContinue)) "child=$($child.Id) grand=$grandId"
    Check 'the unrelated process is alive before the stop' ([bool](Get-Process -Id $unrelated.Id -ErrorAction SilentlyContinue)) "unrelated=$($unrelated.Id)"
    $stopped = @(Stop-OrchProcessTree -RootId $child.Id -StartedAfter $startedAfter)
    $childGone = Wait-Gone $child.Id
    $grandGone = Wait-Gone $grandId
    Check 'the real child and grandchild are gone after the stop' ($childGone -and $grandGone -and ($stopped -contains $child.Id) -and ($stopped -contains $grandId)) "stopped=$($stopped -join ',') childGone=$childGone grandGone=$grandGone"
    Check 'the unrelated process is still alive' ([bool](Get-Process -Id $unrelated.Id -ErrorAction SilentlyContinue)) "unrelated=$($unrelated.Id)"
    Stop-Process -Id $unrelated.Id -Force -ErrorAction SilentlyContinue
    Check 'the unrelated process is gone after its own PID stop' (Wait-Gone $unrelated.Id) "unrelated=$($unrelated.Id)"
}
finally {
    # Only PIDs this test started, one at a time.
    if ($null -ne $unrelated) { Stop-Process -Id $unrelated.Id -Force -ErrorAction SilentlyContinue }
    if ($grandId -gt 0) { Stop-Process -Id $grandId -Force -ErrorAction SilentlyContinue }
    if ($null -ne $child) { Stop-Process -Id $child.Id -Force -ErrorAction SilentlyContinue }
}

Write-Host "`nprocesstree: $script:passes passed, $script:failures failed, $script:mustDetects must-detects"
if ($script:failures -gt 0) { exit 1 }
exit 0
