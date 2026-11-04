# OrchLock.ps1 - the writer lock for orch, split out of OrchStore.ps1 to keep each file short.
# Dot-sourced by OrchStore.ps1, so every caller still gets these functions.

function Test-OrchPidAlive {
    param([int] $ProcessId)
    if ($ProcessId -le 0) { return $false }
    return [bool](Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)
}

function Read-OrchLockInfo {
    param([string] $Path)
    $text = Read-OrchLockText $Path
    if ($null -eq $text) { return $null }
    try { return (ConvertFrom-Json -InputObject $text -ErrorAction Stop) }
    catch { return $null }
}

function Read-OrchLockText {
    param([string] $Path)
    try {
        # Readers must not block a legitimate delete of the lock file.
        $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
        $fs = New-Object IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
        try {
            $len = [int]$fs.Length
            $bytes = New-Object byte[] $len
            if ($len -gt 0) { $null = $fs.Read($bytes, 0, $len) }
            return [Text.Encoding]::UTF8.GetString($bytes)
        }
        finally { $fs.Dispose() }
    } catch { return $null }
}

# Retry at most 5 s at 50 ms. A dead-PID lock is taken over and reported to the caller.
function Enter-OrchLock {
    param([string] $Root)
    if (-not [IO.Directory]::Exists($Root)) { $null = [IO.Directory]::CreateDirectory($Root) }
    $path = Join-Path $Root '.lock'
    $deadline = (Get-Date).AddSeconds(5)
    $takeoverPid = 0
    while ($true) {
        try {
            $fs = New-Object IO.FileStream($path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try {
                $info = [ordered]@{ pid = $PID; utc = (Get-OrchUtc); host = [Environment]::MachineName }
                $enc = New-Object System.Text.UTF8Encoding($false)
                $bytes = $enc.GetBytes((ConvertTo-Json -InputObject $info -Compress))
                $fs.Write($bytes, 0, $bytes.Length)
                $fs.Flush($true)
            }
            finally { $fs.Dispose() }
            return [pscustomobject]@{ Path = $path; TakeoverPid = $takeoverPid; Pid = $PID }
        } catch [System.IO.IOException] {
            $text = Read-OrchLockText $path
            $info = $null
            if ($null -ne $text) {
                try { $info = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { }
            }
            if ($null -ne $info -and (Test-OrchProp $info 'pid')) {
                $lockPid = 0
                $parsed = [int]::TryParse([string]$info.pid, [ref]$lockPid)
                if ($parsed -and -not (Test-OrchPidAlive $lockPid)) {
                    # Re-read before delete: another waiter may have already removed this stale file.
                    $again = Read-OrchLockText $path
                    if ($null -ne $again -and $again -ceq $text) {
                        $existed = [IO.File]::Exists($path)
                        try { [IO.File]::Delete($path) } catch { }
                        if ($existed -and -not [IO.File]::Exists($path)) {
                            # Stale only when the PID is gone and we removed that exact file.
                            if ($takeoverPid -eq 0) { $takeoverPid = $lockPid }
                            continue
                        }
                    }
                    if ((Get-Date) -ge $deadline) {
                        Throw-Orch 4 "lock busy: pid $lockPid since $([string]$info.utc)"
                    }
                    Start-Sleep -Milliseconds 50
                    continue
                }
            }
            if ((Get-Date) -ge $deadline) {
                $msg = 'lock busy'
                if ($null -ne $info -and (Test-OrchProp $info 'pid')) {
                    $since = ''; if (Test-OrchProp $info 'utc') { $since = [string]$info.utc }
                    $msg = "lock busy: pid $($info.pid) since $since"
                }
                Throw-Orch 4 $msg
            }
            Start-Sleep -Milliseconds 50
        }
    }
}

function Exit-OrchLock {
    param($Lock)
    if ($null -eq $Lock) { return }
    for ($try = 0; $try -lt 10; $try++) {
        $text = Read-OrchLockText $Lock.Path
        if ($null -eq $text) { return }
        $info = $null
        try { $info = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { }
        if ($null -ne $info -and (Test-OrchProp $info 'pid') -and [int]$info.pid -eq $PID) {
            # A concurrent reader can briefly block Delete; retry rather than leave our own lock behind.
            try { [IO.File]::Delete($Lock.Path) } catch { }
            if (-not [IO.File]::Exists($Lock.Path)) { return }
        } else {
            return
        }
        Start-Sleep -Milliseconds 20
    }
}
