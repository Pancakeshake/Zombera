<#
.SYNOPSIS
    Close every open Blender window and open one blend, so a build review always ends with a single
    window showing the latest result.

.DESCRIPTION
    Headless builds launch `blender --background` many times per run. Those must NOT be touched: they are
    short-lived and have no MainWindowTitle. Only GUI instances (a non-empty MainWindowTitle) are closed,
    gracefully first so an unsaved scene raises its own prompt, then forced after a timeout.

    A window with unsaved changes will prompt; `-Force` skips the graceful attempt.

.EXAMPLE
    powershell -File scripts\Open-Build.ps1 -Path clothes-fit\build181\steps\04-fit\fitted.blend
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Path,
    [string]$Outfit = 'Swat',
    [switch]$NoSave,
    [int]$GraceSeconds = 8,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$blender = 'C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'

if (-not (Test-Path $Path)) {
    throw "blend not found: $Path"
}
$resolved = (Resolve-Path $Path).Path

$gui = @(Get-Process blender -ErrorAction SilentlyContinue |
         Where-Object { $_.MainWindowTitle -ne '' })

Write-Output ("closing {0} Blender window(s)" -f $gui.Count)
foreach ($process in $gui) {
    Write-Output ("  close {0}  {1}" -f $process.Id, $process.MainWindowTitle)
    if (-not $Force) {
        [void]$process.CloseMainWindow()
    }
}

if ($gui.Count -gt 0 -and -not $Force) {
    $deadline = (Get-Date).AddSeconds($GraceSeconds)
    while ((Get-Date) -lt $deadline) {
        $alive = @($gui | Where-Object { -not $_.HasExited })
        if ($alive.Count -eq 0) { break }
        Start-Sleep -Milliseconds 400
    }
}

# Anything still standing (or everything, when -Force) is terminated. Headless processes are never in
# $gui, so a build running in the background is unaffected.
$leftovers = @(Get-Process blender -ErrorAction SilentlyContinue |
               Where-Object { $_.MainWindowTitle -ne '' })
foreach ($process in $leftovers) {
    Write-Output ("  kill  {0}  {1}" -f $process.Id, $process.MainWindowTitle)
    Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
}
if ($leftovers.Count -gt 0) { Start-Sleep -Seconds 2 }

Write-Output "opening $resolved  (outfit: $Outfit)"
$setup = Join-Path $PSScriptRoot 'blender\show_outfit_on_open.py'
if (-not (Test-Path $setup)) {
    throw "view setup script missing: $setup"
}
# The setup runs AFTER the blend loads, so it can switch layer visibility and frame the viewport. Without it
# the window opens on whatever layers the last build step left behind.
$saveArg = if ($NoSave) { '' } else { ' save' }
$argumentList = '"{0}" --python "{1}" -- {2}{3}' -f $resolved, $setup, $Outfit, $saveArg
Start-Process -FilePath $blender -ArgumentList $argumentList

Start-Sleep -Seconds 12
$open = @(Get-Process blender -ErrorAction SilentlyContinue |
          Where-Object { $_.MainWindowTitle -ne '' })
Write-Output ("windows open now: {0}" -f $open.Count)
foreach ($process in $open) {
    Write-Output ("  {0}  {1}" -f $process.Id, $process.MainWindowTitle)
}
if ($open.Count -ne 1) {
    throw ("expected exactly one Blender window, found {0}" -f $open.Count)
}
