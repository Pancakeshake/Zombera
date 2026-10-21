# Probe an ARP-rigged .blend for bind health. Read-only - writes only the report JSON.
#   powershell -File scripts\blender\Run-ArpProbe.ps1 -Blend <file.blend> [-Mesh Nurse] [-Rig rig] [-Camera <dir>]
param(
    [Parameter(Mandatory = $true)][string]$Blend,
    [string]$Mesh = 'Nurse',
    [string]$Rig = 'rig',
    [string]$Camera = '',
    [string]$Report = ''
)

$ErrorActionPreference = 'Stop'
$blender = 'C:\Program Files\Blender Foundation\Blender 5.1\blender.exe'
if (-not (Test-Path $blender)) { throw "Blender 5.1 not found at $blender" }
if (-not (Test-Path $Blend)) { throw "blend not found: $Blend" }

$probe = Join-Path $PSScriptRoot 'arp-rig-probe.py'
if (-not $Report) { $Report = [System.IO.Path]::ChangeExtension($Blend, '.probe.json') }

# Arguments are passed as a string array so a path with spaces survives intact. Everything after `--`
# reaches the Python script via sys.argv; Blender's own flags must stay BEFORE it.
$scriptArgs = @('--blend', $Blend, '--mesh', $Mesh, '--rig', $Rig, '--report', $Report)
if ($Camera) {
    New-Item -ItemType Directory -Force -Path $Camera | Out-Null
    $scriptArgs += @('--camera', $Camera)
}

Write-Host "probe: $Blend -> $Report"
& $blender --background --factory-startup --python $probe -- @scriptArgs 2>&1 |
    Where-Object { $_ -match '^\[probe\]|Error|Traceback|line \d+' }

Write-Host ""
if (Test-Path $Report) {
    $json = Get-Content $Report -Raw | ConvertFrom-Json
    Write-Host "PROBE_OK = $($json.ok)"
    if ($json.checks) {
        $json.checks.PSObject.Properties | ForEach-Object {
            Write-Host ("  {0,-30} {1}" -f $_.Name, $(if ($_.Value) { 'PASS' } else { 'FAIL' }))
        }
    }
} else {
    Write-Host "no report written - the probe did not finish"
}
