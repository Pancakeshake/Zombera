# OrchStoreWrite.ps1 - durable atomic writes split out of OrchStore.ps1 (line budget).
# Falls back to mutex-guarded direct write in directories with Deny-Delete ACLs
# (such as artifacts\orch) so atomic writes never leak orphaned .tmp/.bak files.
# Windows PowerShell 5.1 only.

$script:OrchDenyDeleteDirs = @{}

function Test-OrchDirBlocksDelete {
    param([string] $Dir)
    if ([string]::IsNullOrWhiteSpace($Dir)) { return $false }
    $key = $Dir.TrimEnd('\').ToLowerInvariant()
    if ($script:OrchDenyDeleteDirs.ContainsKey($key)) { return [bool]$script:OrchDenyDeleteDirs[$key] }
    $blocked = $false
    try {
        $acl = [IO.Directory]::GetAccessControl($Dir)
        foreach ($rule in $acl.GetAccessRules($true, $true, [Security.Principal.SecurityIdentifier])) {
            if ($rule.AccessControlType -eq [Security.AccessControl.AccessControlType]::Deny) {
                $r = [int]$rule.FileSystemRights
                if (($r -band [int][Security.AccessControl.FileSystemRights]::Delete) -ne 0 -or
                    ($r -band [int][Security.AccessControl.FileSystemRights]::DeleteSubdirectoriesAndFiles) -ne 0) {
                    $blocked = $true; break
                }
            }
        }
    } catch { $blocked = $false }
    $script:OrchDenyDeleteDirs[$key] = $blocked
    return $blocked
}

function Write-OrchBytesDirectLocked {
    param([string] $Path, [byte[]] $Bytes)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $hash = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Path.ToLowerInvariant())))).Replace('-', '').Substring(0, 24)
    } finally { $sha.Dispose() }
    $mtx = New-Object System.Threading.Mutex($false, ('Local\ZomberaOrchWrite_' + $hash))
    $held = $false
    try {
        try { $held = $mtx.WaitOne(5000) } catch [System.Threading.AbandonedMutexException] { $held = $true }
        $fs = New-Object IO.FileStream($Path, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::Read)
        try {
            if ($null -ne $Bytes -and $Bytes.Length -gt 0) { $fs.Write($Bytes, 0, $Bytes.Length) }
            $fs.Flush($true)
        } finally { $fs.Dispose() }
    } finally {
        if ($held) { try { $mtx.ReleaseMutex() } catch { } }
        $mtx.Dispose()
    }
}

# tmp + Flush(true) + Replace (or Move when the target does not exist yet).
function Write-OrchBytesAtomic {
    param([string] $Path, [byte[]] $Bytes)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [string]::IsNullOrWhiteSpace($dir) -and -not [IO.Directory]::Exists($dir)) {
        $null = [IO.Directory]::CreateDirectory($dir)
    }
    if ([IO.File]::Exists($Path) -and (Test-OrchDirBlocksDelete $dir)) {
        Write-OrchBytesDirectLocked -Path $Path -Bytes $Bytes
        return
    }
    # One unique temp per write, so two writers can never share a temp path.
    $tmp = "$Path.tmp-" + [guid]::NewGuid().ToString('N')
    $fs = New-Object IO.FileStream($tmp, [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        if ($null -ne $Bytes -and $Bytes.Length -gt 0) { $fs.Write($Bytes, 0, $Bytes.Length) }
        $fs.Flush($true)
    } finally { $fs.Dispose() }
    if ([IO.File]::Exists($Path)) {
        $bak = "$Path.bak"
        try { if ([IO.File]::Exists($bak)) { [IO.File]::Delete($bak) } } catch { }
        try {
            [IO.File]::Replace($tmp, $Path, $bak)
            try { if ([IO.File]::Exists($bak)) { [IO.File]::Delete($bak) } } catch { }
        } catch [System.UnauthorizedAccessException] {
            if (-not [string]::IsNullOrWhiteSpace($dir)) { $script:OrchDenyDeleteDirs[$dir.TrimEnd('\').ToLowerInvariant()] = $true }
            Write-OrchBytesDirectLocked -Path $Path -Bytes $Bytes
            try { [IO.File]::Delete($tmp) } catch { }
        }
    } else {
        [IO.File]::Move($tmp, $Path)
    }
}

function Write-OrchTextAtomic {
    param([string] $Path, [string] $Text)
    $enc = New-Object System.Text.UTF8Encoding($false)
    Write-OrchBytesAtomic -Path $Path -Bytes $enc.GetBytes($Text)
}
