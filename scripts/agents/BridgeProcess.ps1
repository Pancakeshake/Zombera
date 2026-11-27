<#
.SYNOPSIS
    Process control shared by Invoke-DeepSeek.ps1 and Invoke-DeepSeekBatch.ps1. Dot-sourced; the caller defines Write-Trace.

.DESCRIPTION
    Each dsh goes in a Windows Job Object. Everything it starts lands in the same job, including a
    process whose parent has already exited, which a parent-id walk cannot find. Closing the job,
    or the bridge dying, ends them all. Nothing here suspends a process: a suspended
    driver deadlocks its Blender on a full pipe, so pausing stays with each driver's PAUSE flag.

    Not held by the job: anything started outside it on the run's behalf (a scheduled task, WMI's
    Win32_Process.Create, a service), and children of a dsh that the OS refused to assign.
#>

if (-not ('ZomberaBridge.ProcessJob' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'BridgeNative.cs') }

function Quote-Arg([string] $Value) {
    if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }
    return $Value
}

# Every line the bridge writes carries a UTC stamp. It is injected, not re-serialized,
# so every other field in the dsh event keeps its exact shape.
function Add-DeepSeekEventUtc([string] $Line) {
    $t = ([string]$Line).TrimEnd()
    if (-not $t.StartsWith('{')) { return $Line }
    if ($t.IndexOf('"utc"', [StringComparison]::Ordinal) -ge 0) { return $Line }
    $stamp = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    return '{' + '"utc":"' + $stamp + '",' + $t.Substring(1)
}

# Stops a process and everything it started, children first, by PID only: the
# user may have their own node, dsh web or blender running. Delegates to the one
# helper, which also rejects a reused root and never touches this process's chain.
function Stop-ProcessChain([int] $RootPid, [datetime] $StartedAfter = [datetime]::MinValue) {
    if (-not (Get-Command Stop-OrchProcessTree -ErrorAction SilentlyContinue)) {
        . (Join-Path (Split-Path $PSScriptRoot -Parent) 'orch\OrchProcessTree.ps1')
    }
    return @(Stop-OrchProcessTree -RootId $RootPid -StartedAfter $StartedAfter)
}

# A job holding the process, or $null when the OS refused; stopping then falls back to the chain.
function New-RunJob([System.Diagnostics.Process] $Process) {
    try {
        $job = New-Object ZomberaBridge.ProcessJob
        if ($job.Assign($Process.Handle)) { return $job }
        Write-Trace "[job] WARNING PID $($Process.Id) not put in a job (error $($job.LastError)); orphans can escape a stop"
        $job.Dispose()
    }
    catch { Write-Trace "[job] WARNING no job object: $($_.Exception.Message)" }
    return $null
}

# Each process in the job as 'name:pid'. A process that ended between the two calls is left out.
function Get-JobProcesses($Job) {
    if (-not $Job) { return @() }
    $list = @()
    foreach ($id in $Job.ProcessIds()) {
        $name = [ZomberaBridge.ProcessJob]::GetProcessName($id)
        if (-not $name) {
            try { $name = [System.Diagnostics.Process]::GetProcessById($id).ProcessName.ToLowerInvariant() } catch { continue }
        }
        $list += ('{0}:{1}' -f $name, $id)
    }
    return $list
}

# dsh has exited. What it left running is ended, or with $Keep left alone; listed in $Report either way.
function Complete-RunJob($Job, $Report, [bool] $Keep) {
    $left = @(Get-JobProcesses $Job)
    $Report.leftover = $left
    if ($left.Count -eq 0) { return }
    if ($Keep) { $Job.SetKillOnClose($false); Write-Trace "[job] left running, -KeepChildren: $($left -join ', ')"; return }
    $null = $Job.Terminate()
    $Report.leftoverEnded = $true
    Write-Trace "[job] ended what dsh left running: $($left -join ', ')"
}

# Ends the whole job, then any chain the job missed. Returns the PIDs it saw.
function Stop-RunTree($Job, [int] $RootPid, [datetime] $StartedAfter = [datetime]::MinValue) {
    $seen = @(Get-JobProcesses $Job | ForEach-Object { [int]($_ -split ':')[1] })
    if ($Job) { $null = $Job.Terminate() }
    $chain = @(Stop-ProcessChain $RootPid $StartedAfter)
    return @($seen + $chain | Select-Object -Unique)
}
