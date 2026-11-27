# OrchServeSnapshot.ps1 - last completed chat/thread snapshot for GET /api/state.
# The HTTP loop never rebuilds chat state. A single refresh worker writes this file
# atomically; a cached read is reused until its file identity changes.
# Windows PowerShell 5.1 only.

$script:OrchServeSnapshotCache = @{ Path = ''; Length = [long]-1; Ticks = [long]-1; State = $null }

function Set-OrchServeStateField {
    param($State, [string] $Name, $Value)
    if ($null -eq $State) { return }
    if ($null -ne $State.PSObject.Properties[$Name]) { $State.$Name = $Value }
    else { $State | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force }
}

function Enter-OrchServeActionLock {
    param([string] $Root, [int] $TimeoutMs = 30000)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes(([string]$Root).ToLowerInvariant())
        $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').Substring(0, 24)
    } finally { $sha.Dispose() }
    $mutex = New-Object Threading.Mutex($false, ('Local\OrchServeAction-' + $hash))
    $ok = $false
    try { $ok = $mutex.WaitOne($TimeoutMs) } catch [Threading.AbandonedMutexException] { $ok = $true }
    if (-not $ok) { $mutex.Dispose(); Throw-Orch 4 'serve action busy: refresh collector is running' }
    return $mutex
}

function Exit-OrchServeActionLock {
    param($Mutex)
    if ($null -eq $Mutex) { return }
    try { $Mutex.ReleaseMutex() } catch { }
    try { $Mutex.Dispose() } catch { }
}

function Get-OrchServeSnapshotPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'usage') 'serve-state.json')
}

function Get-OrchServeEmptySnapshot {
    param([string] $Root, [string] $Why)
    $chat = [ordered]@{
        generatedUtc = ''; serverMode = $true; mode = ''; root = $Root
        chatsError = ('last completed chat snapshot unavailable: ' + [string]$Why)
        codexError = ''; sidebar = @(); board = @(); info = [ordered]@{}
        orch = [ordered]@{}; summaries = [ordered]@{}; topics = $null
        deepSeekOmitted = 0; threads = [ordered]@{}
    }
    return [ordered]@{
        generatedUtc = ''; store = ''; holds = @(); paused = $false; pausedNames = @()
        inboxNew = 0; inbox = @(); chat = $chat; threads = [ordered]@{}
        snapshotAvailable = $false; snapshotAgeSeconds = $null; snapshotStale = $true
        snapshotError = [string]$Why
    }
}

function Read-OrchServeStateSnapshot {
    param([string] $Root)
    $path = Get-OrchServeSnapshotPath $Root
    if (-not [IO.File]::Exists($path)) { return (Get-OrchServeEmptySnapshot $Root 'no snapshot yet') }
    $info = $null
    try { $info = [IO.FileInfo]$path } catch { return (Get-OrchServeEmptySnapshot $Root 'snapshot identity unavailable') }
    $length = [long]$info.Length
    $ticks = [long]$info.LastWriteTimeUtc.Ticks
    $cache = $script:OrchServeSnapshotCache
    if ($null -ne $cache.State -and [string]$cache.Path -eq $path -and [long]$cache.Length -eq $length -and [long]$cache.Ticks -eq $ticks) {
        $state = $cache.State
    } else {
        $state = $null
        try {
            $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
            try {
                $reader = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
                try { $state = ConvertFrom-Json -InputObject $reader.ReadToEnd() -ErrorAction Stop } finally { $reader.Dispose() }
            } finally { $fs.Dispose() }
        } catch { return (Get-OrchServeEmptySnapshot $Root ('snapshot unreadable: ' + $_.Exception.Message)) }
        if ($null -eq $state -or $null -eq $state.chat) { return (Get-OrchServeEmptySnapshot $Root 'snapshot has no chat') }
        $script:OrchServeSnapshotCache = @{ Path = $path; Length = $length; Ticks = $ticks; State = $state }
    }
    if ($null -eq $state.chat.PSObject.Properties['serverMode'] -or -not [bool]$state.chat.serverMode) {
        $state.chat | Add-Member -NotePropertyName serverMode -NotePropertyValue $true -Force
    }
    if ($null -eq $state.PSObject.Properties['threads']) {
        $state | Add-Member -NotePropertyName threads -NotePropertyValue ([ordered]@{}) -Force
    }
    # ConvertFrom-Json turns ISO stamps into DateTime; put the snapshot's two contract
    # stamps back into UTC text so age/generatedUtc survive the round trip.
    if ($state.generatedUtc -is [DateTime]) {
        $state.generatedUtc = ([DateTime]$state.generatedUtc).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    }
    if ($null -ne $state.chat.PSObject.Properties['generatedUtc'] -and $state.chat.generatedUtc -is [DateTime]) {
        $state.chat.generatedUtc = ([DateTime]$state.chat.generatedUtc).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    }
    if ($null -eq $state.threads) {
        $threads = [ordered]@{}
        foreach ($row in @($state.chat.sidebar)) {
            $name = [string]$row.name
            if ([string]::IsNullOrWhiteSpace($name)) { continue }
            $threads[$name] = [ordered]@{
                name = $name; lastFrom = [string]$row.lastFrom; utc = [string]$row.lastUtc
                lastUtc = [string]$row.lastUtc; text = [string]$row.lastText
                pending = [bool]$row.pending
            }
        }
        $state.threads = $threads
    }
    $age = $null
    $generated = [string]$state.generatedUtc
    if (-not [string]::IsNullOrWhiteSpace($generated)) {
        try { $age = [math]::Round(([DateTime]::UtcNow - ([DateTime]$generated).ToUniversalTime()).TotalSeconds, 1) } catch { $age = $null }
        if ($null -ne $age -and $age -lt 0) { $age = 0 }
    }
    Set-OrchServeStateField $state 'snapshotAvailable' $true
    Set-OrchServeStateField $state 'snapshotAgeSeconds' $age
    Set-OrchServeStateField $state 'snapshotStale' ($null -eq $age -or $age -gt 120)
    Set-OrchServeStateField $state 'snapshotError' ''
    return $state
}

function Write-OrchServeStateSnapshot {
    param([string] $Root, $State)
    if ($null -eq $State -or $null -eq $State.chat) { throw 'serve snapshot: no chat state to write' }
    if ($null -eq $State.chat.PSObject.Properties['serverMode']) {
        $State.chat | Add-Member -NotePropertyName serverMode -NotePropertyValue $true -Force
    } else { $State.chat.serverMode = $true }
    $path = Get-OrchServeSnapshotPath $Root
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    Write-OrchTextAtomic -Path $path -Text (ConvertTo-Json -InputObject $State -Depth 18 -Compress)
    $script:OrchServeSnapshotCache = @{ Path = ''; Length = [long]-1; Ticks = [long]-1; State = $null }
    return $path
}
