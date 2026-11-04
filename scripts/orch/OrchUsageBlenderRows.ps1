# OrchUsageBlenderRows.ps1 - running Blender process rows, kept out of the page builder.
# Windows PowerShell 5.1 only. Read-only process data.

function Get-OrchUsageBlenderRows {
    param($Available, $Cli)
    $rows = @()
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
