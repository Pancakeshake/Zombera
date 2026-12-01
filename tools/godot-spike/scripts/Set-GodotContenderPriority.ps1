<#
.SYNOPSIS
  Safe non-destructive CPU contention helper for Godot Marathon QA captures.
  Deprioritizes background blender processes to BelowNormal (or restores to Normal
  with -Restore). Never kills any process and never touches stremio-shell.
#>
[CmdletBinding()]
param(
    [switch]$Restore
)

$ErrorActionPreference = 'Stop'
$targetPriority = if ($Restore) { [System.Diagnostics.ProcessPriorityClass]::Normal } else { [System.Diagnostics.ProcessPriorityClass]::BelowNormal }
$adjusted = New-Object System.Collections.ArrayList

$procs = Get-Process -Name 'blender' -ErrorAction SilentlyContinue
foreach ($p in @($procs)) {
    if ($null -eq $p) { continue }
    if ($p.ProcessName -ieq 'stremio-shell') { continue }
    try {
        if (-not $p.HasExited -and $p.PriorityClass -ne $targetPriority) {
            $p.PriorityClass = $targetPriority
            [void]$adjusted.Add([int]$p.Id)
        }
    } catch {
        # Ignore transient exit or access-denied on protected processes.
    }
}

$result = [ordered]@{
    ok            = $true
    priority      = [string]$targetPriority
    adjustedCount = $adjusted.Count
    pids          = @($adjusted.ToArray())
}
$result | ConvertTo-Json -Compress
