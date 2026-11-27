# OrchCodexIndex.ps1 - bounded read-only discovery of Codex desktop threads.
# Sources: <codex-home>\session_index.jsonl and <codex-home>\sessions\**\rollout-*.jsonl.
# The index has no cwd/archived flag; the rollout's session_meta proves the repository.
# Windows PowerShell 5.1 only. No writes, no app-server, no config/auth read.

if (-not (Test-Path function:Get-OrchChatFullPath)) {
    function Get-OrchChatFullPath {
        param([string] $Path)
        if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
        try { return [IO.Path]::GetFullPath($Path) } catch { return $Path }
    }
}
if (-not (Test-Path function:Test-OrchUnderTestState)) {
    function Test-OrchUnderTestState {
        param([string] $Root)
        if ([string]::IsNullOrWhiteSpace($Root)) { return $false }
        try { $full = [IO.Path]::GetFullPath($Root) } catch { return $false }
        return [bool]($full -match '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*\\test-state(\\|$)')
    }
}

$script:OrchCodexIndexMaxBytes = [long]1048576
$script:OrchCodexIndexMaxLines = 20000
$script:OrchCodexSessionMaxDirs = 5000
$script:OrchCodexRolloutPathCache = @{}

function Get-OrchCodexDefaultRoot {
    if (-not [string]::IsNullOrWhiteSpace($env:CODEX_HOME)) { return (Get-OrchChatFullPath $env:CODEX_HOME) }
    if (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) { return (Get-OrchChatFullPath (Join-Path $env:USERPROFILE '.codex')) }
    return ''
}

function Get-OrchCodexRoot {
    param([string] $StateRoot)
    if (Test-OrchUnderTestState $StateRoot) {
        # A test-state page is fixture-only. No override means no Codex rows, never the
        # real user session root.
        if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_CODEX_ROOT)) {
            return (Get-OrchChatFullPath $env:ORCH_TEST_CODEX_ROOT)
        }
        return ''
    }
    return (Get-OrchCodexDefaultRoot)
}

function Get-OrchCodexIndexPath {
    param([string] $CodexRoot)
    if ([string]::IsNullOrWhiteSpace($CodexRoot)) { return '' }
    return (Join-Path $CodexRoot 'session_index.jsonl')
}

# The requested repository, with a directory boundary: A:\ZomberaOther and A:\Zombera2
# are not inside A:\Zombera even though they share its text prefix.
function Test-OrchCodexUnderRepo {
    param([string] $Path, [string] $RepoPrefix)
    if ([string]::IsNullOrWhiteSpace($Path) -or [string]::IsNullOrWhiteSpace($RepoPrefix)) { return $false }
    try { $p = [IO.Path]::GetFullPath($Path).TrimEnd('\') } catch { $p = ([string]$Path).TrimEnd('\') }
    $root = ([string]$RepoPrefix).TrimEnd('\')
    return ($p.Equals($root, [StringComparison]::OrdinalIgnoreCase) -or
        $p.StartsWith($root + '\', [StringComparison]::OrdinalIgnoreCase))
}

function Read-OrchCodexIndexBytes {
    param([System.IO.FileStream] $Stream, [long] $Start, [long] $Count)
    if ($Count -le 0) { return '' }
    $bytes = New-Object byte[] ([int]$Count)
    $read = 0
    $null = $Stream.Seek($Start, [IO.SeekOrigin]::Begin)
    while ($read -lt $Count) {
        $n = $Stream.Read($bytes, $read, [int]($Count - $read))
        if ($n -le 0) { break }
        $read += $n
    }
    return (New-Object Text.UTF8Encoding($false)).GetString($bytes, 0, $read)
}

function Add-OrchCodexIndexText {
    param($Result, [string] $Text, $ById, [int] $MaxLines = -1)
    if ($MaxLines -lt 1) { $MaxLines = [int]$script:OrchCodexIndexMaxLines }
    $seen = 0
    foreach ($line in @($Text -split "`n")) {
        if ($seen -ge $MaxLines) { break }
        $seen++
        $trimmed = ([string]$line).Trim()
        if ([string]::IsNullOrWhiteSpace($trimmed)) { continue }
        $row = $null
        try { $row = ConvertFrom-Json -InputObject $trimmed -ErrorAction Stop } catch { $Result.malformed++; continue }
        if ($null -eq $row) { $Result.malformed++; continue }
        $id = [string]$row.id
        if ([string]::IsNullOrWhiteSpace($id)) { $Result.malformed++; continue }
        $name = [string]$row.thread_name
        $rawUpdated = $row.updated_at
        if ($rawUpdated -is [DateTime]) {
            $updated = ([DateTime]$rawUpdated).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        } else {
            $updated = [string]$rawUpdated
        }
        $ById[$id.ToLowerInvariant()] = [pscustomobject]@{ id = $id; title = $name; updatedAt = $updated }
    }
}

function Read-OrchCodexIndex {
    param([string] $CodexRoot)
    $result = [ordered]@{ ok = $true; rows = @(); error = ''; bytes = [long]0; malformed = 0 }
    $path = Get-OrchCodexIndexPath $CodexRoot
    if ([string]::IsNullOrWhiteSpace($path) -or -not [IO.File]::Exists($path)) { return [pscustomobject]$result }
    try {
        $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
        $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
        try {
            $length = [long]$fs.Length
            $byId = [ordered]@{}
            $cap = [long]$script:OrchCodexIndexMaxBytes
            $headTake = [Math]::Min($cap, $length)
            $headText = Read-OrchCodexIndexBytes $fs 0 $headTake
            $result.bytes = [long](New-Object Text.UTF8Encoding($false)).GetByteCount($headText)
            Add-OrchCodexIndexText $result $headText $byId
            if ($length -gt $headTake) {
                $tailStart = $length - $cap
                $tailText = Read-OrchCodexIndexBytes $fs $tailStart $cap
                $result.bytes += [long](New-Object Text.UTF8Encoding($false)).GetByteCount($tailText)
                $firstNewline = $tailText.IndexOf([char]10)
                if ($firstNewline -ge 0) { $tailText = $tailText.Substring($firstNewline + 1) }
                Add-OrchCodexIndexText $result $tailText $byId 20000
            }
            $result.rows = @($byId.Values)
        } finally { $fs.Dispose() }
        return [pscustomobject]$result
    } catch {
        $result.ok = $false
        $result.error = $_.Exception.Message
        return [pscustomobject]$result
    }
}

# A bounded walk of <codex-home>\sessions. Reparse points are never followed, so a
# junction cannot carry discovery outside the Codex tree.
function Find-OrchCodexRollout {
    param([string] $CodexRoot, [string] $SessionId)
    if ([string]::IsNullOrWhiteSpace($CodexRoot) -or [string]::IsNullOrWhiteSpace($SessionId)) { return '' }
    $key = $CodexRoot.ToLowerInvariant() + '|' + $SessionId.ToLowerInvariant()
    if ($script:OrchCodexRolloutPathCache.ContainsKey($key)) {
        $cachedPath = [string]$script:OrchCodexRolloutPathCache[$key]
        if (-not [string]::IsNullOrWhiteSpace($cachedPath) -and [IO.File]::Exists($cachedPath)) { return $cachedPath }
        $script:OrchCodexRolloutPathCache.Remove($key)
    }
    $sessions = Join-Path $CodexRoot 'sessions'
    if (-not [IO.Directory]::Exists($sessions)) { return '' }
    try {
        if (([IO.File]::GetAttributes($sessions) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return '' }
    } catch { return '' }
    $id = $SessionId.ToLowerInvariant()
    $idPattern = [regex]::Escape($id) + '\.jsonl$'
    $hits = @()
    $stack = New-Object 'System.Collections.Generic.Stack[string]'
    $stack.Push((Get-OrchChatFullPath $sessions))
    $dirs = 0
    while ($stack.Count -gt 0 -and $dirs -lt $script:OrchCodexSessionMaxDirs) {
        $dir = $stack.Pop()
        $dirs++
        try {
            foreach ($sub in [IO.Directory]::GetDirectories($dir)) {
                $attr = [IO.File]::GetAttributes($sub)
                if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
                $stack.Push($sub)
            }
            foreach ($file in [IO.Directory]::GetFiles($dir, 'rollout-*.jsonl')) {
                if ([IO.Path]::GetFileName($file) -notmatch $idPattern) { continue }
                try { if (([IO.File]::GetAttributes($file) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue } } catch { continue }
                $hits += $file
            }
        } catch { }
    }
    $found = ''
    if ($hits.Count -gt 0) {
        $found = @($hits | Sort-Object { ([IO.FileInfo]$_).LastWriteTimeUtc } -Descending)[0]
    }
    $script:OrchCodexRolloutPathCache[$key] = $found
    if ([string]::IsNullOrWhiteSpace($found)) { $script:OrchCodexRolloutPathCache.Remove($key) }
    return $found
}
