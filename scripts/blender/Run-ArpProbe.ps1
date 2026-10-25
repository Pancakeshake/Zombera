# Probe an ARP-rigged .blend for bind health. Read-only - writes only the report JSON.
#   powershell -File scripts\blender\Run-ArpProbe.ps1 -Blend <file.blend> [-Mesh Nurse] [-Rig rig] [-Camera <dir>]
param(
    [Parameter(Mandatory = $true)][string]$Blend,
    [string]$Mesh = 'Nurse',
    [string]$Rig = 'rig',
    [string]$Camera = '',
    [string]$Report = ''
)

# NOT "Stop". Blender writes deprecation warnings to stderr on a healthy run, and under
# $ErrorActionPreference = "Stop" PowerShell turns a native command's stderr into a terminating error - the
# same measured abort run_retopo_pipeline.ps1:55-60 records. The call below merges stderr into the filter, so
# a warning would kill this probe before the report check. Failures are detected explicitly instead, by the
# exit code, by the report existing and by the probe's own `ok` field.
$ErrorActionPreference = "Continue"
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
# A report left by a previous run must not answer for this one: the checks below read whichever file is at
# $Report, and the path is stable (it defaults to the blend's own name).
if (Test-Path -LiteralPath $Report) { Remove-Item -LiteralPath $Report -Force }
# `--python-exit-code 1` is half of the gate - the probe catches its own exceptions and writes a `fatal`
# report, so this only covers a script-level failure (arg parsing, import). The other half is `$code`.
& $blender --background --factory-startup --python-exit-code 1 --python $probe -- @scriptArgs 2>&1 |
    Where-Object { $_ -match '^\[probe\]|Error|Traceback|line \d+' }
$code = $LASTEXITCODE
if ($code -ne 0) { Write-Host "Blender exited with code $code" -ForegroundColor Red }

Write-Host ""
if (-not (Test-Path $Report)) {
    throw "no report written at $Report - the probe did not finish (Blender exit $code; log tail above)"
}

$json = Get-Content $Report -Raw | ConvertFrom-Json
Write-Host "PROBE_OK = $($json.ok)"
if ($json.checks) {
    $json.checks.PSObject.Properties | ForEach-Object {
        Write-Host ("  {0,-30} {1}" -f $_.Name, $(if ($_.Value) { 'PASS' } else { 'FAIL' }))
    }
}
# The probe's own verdict, acted on. It was printed and then ignored, so a probe that reported FAIL - or
# wrote `fatal` and no `ok` at all - still exited 0 and read as a clean result.
if ($code -ne 0 -or -not $json.ok) {
    if ($json.fatal) { Write-Host "FATAL: $($json.fatal)" -ForegroundColor Red }
    Write-Host "PROBE VERDICT: FAILED - see $Report" -ForegroundColor Red
    exit 1
}
