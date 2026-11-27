<#
.SYNOPSIS
    Unity diagnostics bridge: collect play-test + editor diagnostics into one bounded packet, hand it
    to DeepSeek, and return a compact answer. Thin wrapper over scripts\agents\unity_diag.py.

.EXAMPLE
    powershell -NoProfile -File scripts\agents\Invoke-UnityDiag.ps1 collect --run latest
.EXAMPLE
    powershell -NoProfile -File scripts\agents\Invoke-UnityDiag.ps1 analyze --run 20261017-173919-run
.EXAMPLE
    powershell -NoProfile -File scripts\agents\Invoke-UnityDiag.ps1 compare runA1,runA2 runB1,runB2

    See docs\unity-diag-bridge.md. Exit codes: 0 ok, 1 analysis failed, 2 bad input, 3 live step failed.
#>
$python = Get-Command python -ErrorAction SilentlyContinue
if (-not $python) {
    [Console]::Error.WriteLine('unity-diag: python not found on PATH')
    exit 2
}
& $python.Source (Join-Path $PSScriptRoot 'unity_diag.py') @args
exit $LASTEXITCODE
