# OrchUsageBlenderRows.ps1 - running Blender process rows, kept out of the page builder.
# Windows PowerShell 5.1 only. Read-only process data.

function Get-OrchUsageBlenderRows {
    param($Available, $Cli, [string] $Root = '')
    if (-not [string]::IsNullOrWhiteSpace($Root) -and (Test-Path function:Get-OrchUsageOverride) -and (Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_HIDE_BLENDER') -eq '1') { return @() }
    $rows = @()
    # Deterministic offline tests: a user's real Blender must not become a fixture row.
    if ($env:ORCH_TEST_USAGE_HIDE_BLENDER -eq '1') { return @() }
    foreach ($b in @(Get-OrchUsageProcessRows 'Blender')) {
        $start = ConvertTo-OrchUsageEpochMs ([string]$b.start)
        $elapsed = $null
        if ($null -ne $start) { $elapsed = [math]::Round(([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - [long]$start) / 1000.0, 0) }
        $icons = @()
        if ($null -ne $Cli) { $icons = @(Get-OrchRowIcons '' 'blender' $false $Available) }
        $rows += New-OrchUsageProcessRow 'Blender' ('blender · pid ' + [string]$b.id) 'process · blender' ([string]$b.id) 'blender' 'Running' $true $start $elapsed '' 'blender' '' '' '' '' '' $icons
    }
    return @($rows)
}
