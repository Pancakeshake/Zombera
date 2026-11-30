# Start-OrchHub.ps1 - Launches Zombera Grand Orchestrator Hub cleanly in the user's interactive
# Windows desktop session using Microsoft-signed dotnet.exe (avoiding AV blocks on unsigned apphosts).
param(
    [switch] $TrayOnly,
    [switch] $Headless,
    [int] $Port = 0
)
$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$dll = Join-Path $PSScriptRoot 'dist\ZomberaOrchHub.dll'
$exe = Join-Path $PSScriptRoot 'dist\ZomberaOrchHub.exe'
$vbs = Join-Path $PSScriptRoot 'Launch-OrchHub.vbs'
$dotnet = 'C:\Program Files\dotnet\dotnet.exe'
$effectivePort = if ($Port -gt 0) { $Port } else { 8790 }
if (-not (Test-Path -LiteralPath $dll)) {
    throw "ZomberaOrchHub.dll not found at $dll. Run Build-OrchHub.ps1 first."
}

# Stop only the ZomberaOrchHub instance owning THIS worktree's dist\ DLL or THIS target port,
# so sibling worktree hubs on separate ports (e.g. :8790 Roads, :8791 Combat, :8792 VFX) never kill each other.
$dllEsc = [regex]::Escape($dll)
$exeEsc = [regex]::Escape($exe)
$portMatch = {
    param([string]$cmd)
    if (-not $cmd) { return $false }
    if ($cmd -match $dllEsc -or $cmd -match $exeEsc) { return $true }
    if ($effectivePort -eq 8790) {
        return ($cmd -notmatch '--port\s+(?!8790\b)\d+')
    }
    return ($cmd -match "--port\s+$effectivePort\b")
}

$runningExe = @(Get-CimInstance Win32_Process -Filter "Name='ZomberaOrchHub.exe'" -ErrorAction SilentlyContinue |
    Where-Object { & $portMatch $_.CommandLine })
foreach ($p in $runningExe) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }

$runningHub = @(Get-CimInstance Win32_Process -Filter "Name='dotnet.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -match 'ZomberaOrchHub\.dll' -and (& $portMatch $_.CommandLine) })
foreach ($p in $runningHub) { Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }

if ($effectivePort -eq 8790) {
    $legacy = @(Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match 'orch\.ps1["'']?\s+serve|OrchActionWorker\.ps1' })
    foreach ($lp in $legacy) { Stop-Process -Id $lp.ProcessId -Force -ErrorAction SilentlyContinue }
}
Start-Sleep -Milliseconds 500

$argParts = @()
if ($TrayOnly) { $argParts += '--tray' }
if ($Headless) { $argParts += '--headless' }
if ($Port -gt 0) { $argParts += "--port $Port" }

if ($Headless) {
    $cmdLine = "`"$dotnet`" `"$dll`" " + ($argParts -join ' ')
    $res = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = $cmdLine; CurrentDirectory = $repoRoot }
    if ($res.ReturnValue -ne 0) { throw "Failed to launch headless hub ($($res.ReturnValue))" }
    Write-Host "Launched headless ZomberaOrchHub on port $effectivePort from $repoRoot (PID=$($res.ProcessId))"
    exit 0
}

# Launch interactively via Task Scheduler (/IT) running wscript.exe Launch-OrchHub.vbs so WinForms
# System Tray & WebView2 GPU window attach cleanly to the user's live WinSta0\Default desktop.
$tn = "ZomberaOrchHub_LaunchNow_$effectivePort"
$wscript = Join-Path $env:SystemRoot 'System32\wscript.exe'
$trArgs = "`"$vbs`"" + $(if ($argParts.Count -gt 0) { ' ' + ($argParts -join ' ') } else { '' })
$prevEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
& schtasks /Delete /TN $tn /F 2>$null | Out-Null
& schtasks /Create /TN $tn /TR "`"$wscript`" $trArgs" /SC ONCE /ST 23:59 /IT /F 2>&1 | Out-Null
if ($LASTEXITCODE -eq 0) {
    & schtasks /Run /TN $tn 2>&1 | Out-Null
    Start-Sleep -Milliseconds 1200
    & schtasks /Delete /TN $tn /F 2>$null | Out-Null
    $ErrorActionPreference = $prevEap
    Write-Host "Launched interactive Zombera Grand Orchestrator Hub on port $effectivePort from $repoRoot."
    exit 0
}
$ErrorActionPreference = $prevEap
Start-Process -FilePath $wscript -ArgumentList $trArgs -WorkingDirectory $repoRoot
Write-Host "Launched Zombera Grand Orchestrator Hub on port $effectivePort from $repoRoot."
