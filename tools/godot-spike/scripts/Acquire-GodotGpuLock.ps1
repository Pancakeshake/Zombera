param(
    [Parameter(Mandatory = $true)][string]$Owner,
    [Parameter(Mandatory = $true)][scriptblock]$Action,
    [int]$TimeoutSeconds = 180,
    [int]$StaleLockSeconds = 150,
    [string]$LockPath = "A:\Zombera\artifacts\godot-factory\.gpu.lock"
)

$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $LockPath
if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }

$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$acquired = $false
$token = "$Owner|PID=$PID|UTC=$((Get-Date).ToUniversalTime().ToString('o'))"

while (-not $acquired) {
    if (Test-Path $LockPath) {
        $age = ((Get-Date) - (Get-Item $LockPath).LastWriteTime).TotalSeconds
        if ($age -gt $StaleLockSeconds) {
            Remove-Item -Force -ErrorAction SilentlyContinue $LockPath
        }
    }

    try {
        $fs = [System.IO.File]::Open($LockPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        $bytes = [System.Text.Encoding]::UTF8.GetBytes($token + "`n")
        $fs.Write($bytes, 0, $bytes.Length)
        $fs.Dispose()
        $acquired = $true
    }
    catch [System.IO.IOException] {
        if ((Get-Date) -ge $deadline) {
            $holder = Get-Content $LockPath -ErrorAction SilentlyContinue | Select-Object -First 1
            throw "Timed out waiting for Godot GPU lock ($LockPath). Current holder: $holder"
        }
        Start-Sleep -Milliseconds 500
    }
}

try {
    & $Action
}
finally {
    if (Test-Path $LockPath) {
        $cur = Get-Content $LockPath -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cur -eq $token) {
            Remove-Item -Force -ErrorAction SilentlyContinue $LockPath
        }
    }
}
