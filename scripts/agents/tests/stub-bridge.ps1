# Stands in for Invoke-DeepSeek.ps1 in Test-DeepSeekBridge.ps1, to test the batch runner's host check.
# STUB_BRIDGE_MODE: 'stuck' never reaches dsh; 'stuck-once' does so on its first launch only; 'open-input' names $input as the old bridge did.
param([string]$TaskFile, [string]$WorkDir, [switch]$ResultJson, [int]$TimeoutSec, [int]$MaxFinalChars,
      [int]$StartCapSec, [int]$StartRetries, [string]$StartMarker, [switch]$Live)

$mode = $env:STUB_BRIDGE_MODE
# What the batch passed down, including the arguments this stub has no parameter for.
if ($env:STUB_BRIDGE_ARGS) { [System.IO.File]::WriteAllText($env:STUB_BRIDGE_ARGS, ($args -join ' ')) }
$attempt = [int]([regex]::Match($StartMarker, 'start-(\d+)\.log').Groups[1].Value)

function Write-Record {
    [System.IO.File]::AppendAllText($StartMarker, "dsh-launched node=0`r`n")
    [Console]::Out.WriteLine('{"ok":true,"exitCode":0,"timedOut":false,"startHung":false,"elapsedSec":1,"sessionId":"stub","toolCalls":0,"filesWritten":[],"final":"stub ran","errors":[],"runDir":null}')
    exit 0
}

if ($mode -eq 'stuck' -or ($mode -eq 'stuck-once' -and $attempt -eq 1)) {
    # Hangs before launching dsh, with a child that has to go with it.
    $child = Start-Process -FilePath node -ArgumentList '-e', '"setInterval(() => {}, 1000)"' -PassThru -WindowStyle Hidden
    Set-Content (Join-Path $WorkDir "stub-child-$attempt.pid") $child.Id
    Start-Sleep -Seconds 3600
}
if ($mode -eq 'open-input' -and $false) { $input = '' }
Write-Record
