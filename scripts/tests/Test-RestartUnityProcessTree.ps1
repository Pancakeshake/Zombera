<#
.SYNOPSIS
    Tests RestartUnityProcessTree.ps1 without Unity. Starts only processes it owns.

.DESCRIPTION
    Hand-built snapshots cover the tree walk, PID reuse and cycles. The real case starts a
    powershell.exe parent with a sleeping child, plus a decoy outside that chain; the parent is
    stopped by the test, then the child must stop and the decoy must survive. Cleanup is in
    `finally`. Exit 0 means all passed; a WMI-denied shell prints SKIP for the real case.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File scripts/tests/Test-RestartUnityProcessTree.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptsDir = Split-Path -Parent $PSScriptRoot
$treeScript = Join-Path $scriptsDir 'RestartUnityProcessTree.ps1'
$restartScript = Join-Path $scriptsDir 'Restart-Unity.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'

. $treeScript

$labRoot = Split-Path -Parent $scriptsDir
$root = Join-Path $labRoot ('test-state\restart-unity-tree-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0
$script:failures = 0
$script:pids = [System.Collections.Generic.List[int]]::new()

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Test-Alive([int] $Id) { return [bool](Get-Process -Id $Id -ErrorAction SilentlyContinue) }

function New-Row([int] $ProcessId, [int] $ParentProcessId, [string] $Name, [datetime] $CreationUtc) {
    return [pscustomobject]@{
        ProcessId = $ProcessId; ParentProcessId = $ParentProcessId
        Name = $Name; CreationUtc = $CreationUtc
    }
}

function Start-SleepProcess {
    $p = Start-Process -FilePath $psExe -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 120' `
        -PassThru -WindowStyle Hidden
    $script:pids.Add($p.Id)
    return $p
}

function Wait-Dead([int] $Id, [int] $Seconds = 10) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Test-Alive $Id) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
    return -not (Test-Alive $Id)
}

try {
    # --- pure: a hand-built tree with a PID-reuse row and an unrelated row ---
    $t0 = [datetime]::UtcNow
    $snapshot = @(
        New-Row 100 0 'root' $t0
        New-Row 200 100 'child-a' $t0.AddSeconds(1)
        New-Row 201 100 'child-b' $t0.AddSeconds(2)
        New-Row 300 200 'grandchild' $t0.AddSeconds(3)
        New-Row 400 100 'reused' $t0.AddSeconds(-5)
        New-Row 500 999 'unrelated' $t0.AddSeconds(1)
    )
    $desc = @(Get-ProcessDescendants -RootId 100 -RootCreationUtc $t0 -Snapshot $snapshot)
    Check 'pure: descendants exactly 200, 201, 300' (($desc.ProcessId -join ',') -eq '200,201,300') ($desc.ProcessId -join ',')
    Check 'pure: depths 1, 1, 2' (($desc.Depth -join ',') -eq '1,1,2') ($desc.Depth -join ',')
    Check 'pure: root is not a descendant' (-not ($desc.ProcessId -contains 100))
    Check 'pure: child created before root is excluded' (-not ($desc.ProcessId -contains 400))

    # --- pure: a reachable cycle and a self-parent row must not loop ---
    $cycle = @(
        New-Row 100 300 'root' $t0
        New-Row 200 100 'a' $t0.AddSeconds(1)
        New-Row 300 200 'b' $t0.AddSeconds(2)
        New-Row 400 400 'self' $t0.AddSeconds(1)
    )
    $cycleDesc = @(Get-ProcessDescendants -RootId 100 -RootCreationUtc $t0 -Snapshot $cycle)
    Check 'cycle: terminates with only 200, 300' (($cycleDesc.ProcessId -join ',') -eq '200,300') ($cycleDesc.ProcessId -join ',')
    $selfDesc = @(Get-ProcessDescendants -RootId 400 -RootCreationUtc $t0.AddSeconds(1) -Snapshot $cycle)
    Check 'self-parent: is not its own descendant' ($selfDesc.Count -eq 0)

    # --- pure: a kept child is neither returned nor walked ---
    $keepSnapshot = @(
        New-Row 100 0 'root' $t0
        New-Row 200 100 'Unity.ILPP.Runner.exe' $t0.AddSeconds(1)
        New-Row 210 100 'gamedev-mcp-server.exe' $t0.AddSeconds(2)
        New-Row 310 210 'conhost.exe' $t0.AddSeconds(3)
    )
    $keptDesc = @(Get-ProcessDescendants -RootId 100 -RootCreationUtc $t0 -Snapshot $keepSnapshot -KeepName 'gamedev-mcp-server.exe')
    Check 'keep: kept child and its children are excluded' (($keptDesc.ProcessId -join ',') -eq '200') ($keptDesc.ProcessId -join ',')
    $allDesc = @(Get-ProcessDescendants -RootId 100 -RootCreationUtc $t0 -Snapshot $keepSnapshot)
    Check 'keep: without KeepName the whole tree is returned' (($allDesc.ProcessId -join ',') -eq '200,210,310') ($allDesc.ProcessId -join ',')

    # --- real: parent -> child, with a decoy outside the chain ---
    $childPidFile = Join-Path $root 'child.pid'
    $parentScript = Join-Path $root 'parent.ps1'
    @"
`$c = Start-Process -FilePath '$psExe' -ArgumentList '-NoProfile','-Command','Start-Sleep -Seconds 120' -PassThru -WindowStyle Hidden
Set-Content -LiteralPath '$childPidFile' `$c.Id
Wait-Process -Id `$c.Id
"@ | Set-Content -LiteralPath $parentScript -Encoding ASCII
    $parent = Start-Process -FilePath $psExe -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $parentScript `
        -PassThru -WindowStyle Hidden
    $script:pids.Add($parent.Id)
    $decoy = Start-SleepProcess

    $deadline = (Get-Date).AddSeconds(15)
    while (-not (Test-Path -LiteralPath $childPidFile) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 100 }
    $childId = 0
    if (Test-Path -LiteralPath $childPidFile) {
        $childId = [int]((Get-Content -LiteralPath $childPidFile -Raw).Trim())
        $script:pids.Add($childId)
    }
    Check 'real: parent started its child' ($childId -gt 0 -and (Test-Alive $childId)) "child pid $childId"

    $snapshot = Get-ProcessSnapshot
    if ($null -eq $snapshot) {
        Write-Host '  SKIP  real: descendants (Get-ProcessSnapshot returned null; WMI denied)'
    } else {
        $rootRow = @($snapshot | Where-Object { $_.ProcessId -eq $parent.Id }) | Select-Object -First 1
        Check 'real: parent is in the snapshot' ($null -ne $rootRow)
        if ($rootRow) {
            $desc = @(Get-ProcessDescendants -RootId $parent.Id -RootCreationUtc $rootRow.CreationUtc -Snapshot $snapshot)
            Check 'real: child is in the parent tree' ([bool](@($desc | Where-Object { $_.ProcessId -eq $childId }).Count))
            Check 'real: decoy is outside the parent tree' (-not ($desc.ProcessId -contains $decoy.Id))

            Stop-Process -Id $parent.Id -Force -ErrorAction SilentlyContinue
            Check 'real: test stopped the parent' (Wait-Dead $parent.Id)
            $rows = @(Stop-ProcessDescendants -Descendants $desc)
            $childRow = @($rows | Where-Object { $_.ProcessId -eq $childId }) | Select-Object -First 1
            Check 'real: child row is stopped' ($null -ne $childRow -and $childRow.Result -eq 'stopped') $(if ($childRow) { $childRow.Result })
            Check 'real: child is gone' (Wait-Dead $childId 5)
            Check 'real: decoy survived' (Test-Alive $decoy.Id)
        }
    }

    # --- changed: a live PID the test owns, but a wrong creation time ---
    $changed = Start-SleepProcess
    $wrongRow = [pscustomobject]@{
        ProcessId = $changed.Id; ParentProcessId = 0; Name = 'powershell.exe'
        CreationUtc = [datetime]::UtcNow.AddHours(-1); Depth = 1
    }
    $changedRows = @(Stop-ProcessDescendants -Descendants @($wrongRow))
    Check 'changed: result is changed' ($changedRows.Count -eq 1 -and $changedRows[0].Result -eq 'changed') $(if ($changedRows.Count) { $changedRows[0].Result })
    Check 'changed: process still alive' (Test-Alive $changed.Id)

    # --- Restart-Unity.ps1 parses and no longer stops ILPP by name ---
    $tokens = $null
    $parseErrors = $null
    $null = [System.Management.Automation.Language.Parser]::ParseFile($restartScript, [ref]$tokens, [ref]$parseErrors)
    Check 'restart: parses without errors' (@($parseErrors).Count -eq 0) (($parseErrors | ForEach-Object { $_.Message }) -join '; ')
    $restartText = Get-Content -LiteralPath $restartScript -Raw
    $byName = [regex]::IsMatch($restartText, 'foreach\s*\(\s*\$name\s+in\s+@\([^)]*Unity\.ILPP\.Runner')
    Check 'restart: no ILPP runner in a by-name list' (-not $byName)
    $keepVar = [regex]::IsMatch($restartText, '\$keepDescendants\s*=\s*@\([^)]*gamedev-mcp-server\.exe')
    Check 'restart: keep list names the MCP bridge' $keepVar
} finally {
    foreach ($processId in $script:pids) {
        Stop-Process -Id $processId -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ''
Write-Host "passed: $script:passes, failed: $script:failures"
if ($script:failures -gt 0) { exit 1 }
exit 0
