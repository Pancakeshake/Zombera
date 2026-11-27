# OrchRouterFleet.ps1 - one fleet tick after the manager tick, with no failure escaping.
# Windows PowerShell 5.1 only. The fleet tick reads the same holds and gates itself.

function Invoke-OrchRouterFleetTick {
    param([string] $Root)
    # one fleet tick after the managers; a failure is recorded and never fails the manager tick
    try {
        if (-not (Test-Path function:Invoke-OrchFleetTick)) {
            $fleetScript = Join-Path $PSScriptRoot 'OrchFleet.ps1'
            if ([IO.File]::Exists($fleetScript)) { . $fleetScript }
        }
        $result = Invoke-OrchFleetTick $Root
        return [pscustomobject]@{ ok = $true; error = ''; text = [string]$result.Text }
    } catch {
        $message = 'fleet tick failed: ' + $_.Exception.Message
        $recorded = $false
        if (Test-Path function:Add-OrchManagerEvent) {
            try {
                $null = Add-OrchManagerEvent $Root 'manager.refused' @{ reason = $message; kind = 'fleet-tick' }
                $recorded = $true
            } catch { $recorded = $false }
        }
        if (-not $recorded -and (Test-Path function:Add-OrchFleetEventRaw)) {
            try { $null = Add-OrchFleetEventRaw $Root 'fleet.tick-failed' @{ reason = $message } } catch { }
        }
        return [pscustomobject]@{ ok = $false; error = $message; text = $message }
    }
}
