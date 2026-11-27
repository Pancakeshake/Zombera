# OrchChatResultPaths.ps1 - safe read-only path, record and public-text helpers for
# result cards and search. No writes, launches, network or model calls.
# Windows PowerShell 5.1 only.
#
# A caller-supplied HTTP query never reaches this file as a filesystem path. Run and lab
# paths come only from stored thread records or the configured bridge root, and every
# read is canonical plus reparse checked on the root and each existing descendant.

if (-not (Test-Path function:Test-OrchUnderTestState)) {
    . (Join-Path $PSScriptRoot 'OrchStore.ps1')
}
if (-not (Test-Path function:Get-OrchBridgeRootPath)) {
    . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1')
}

$script:OrchChatResultRunPattern = '^\d{8}-\d{6}-\d+$'
$script:OrchChatResultIdPattern = '^[A-Za-z0-9][A-Za-z0-9._:-]{0,159}$'
$script:OrchChatResultThreadPattern = '^[a-z0-9][a-z0-9-]{0,39}$'
$script:OrchChatResultMaxMessageText = 4000
$script:OrchChatResultMaxRecordBytes = 65536
$script:OrchChatResultMaxSummaryBytes = 65536
$script:OrchChatResultMaxMessageFileBytes = 1048576
$script:OrchChatResultMaxOutFiles = 24
$script:OrchChatResultMaxOutFileScan = 25
$script:OrchChatResultMaxThreadScan = 320
$script:OrchChatResultMaxLabFileScan = 160
$script:OrchChatResultThreadDirsLimited = $false
$script:OrchChatResultOutFilesLimited = $false
$script:OrchChatResultLabsLimited = $false
$script:OrchChatResultMaxFileItems = 60

function Get-OrchChatResultProp {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $p = $Object.PSObject.Properties[$Name]
    if ($null -eq $p) { return $Default }
    return $p.Value
}

function Test-OrchChatResultReparse {
    param([string] $Path)
    try {
        $attrs = [IO.File]::GetAttributes($Path)
        return (($attrs -band [IO.FileAttributes]::ReparsePoint) -ne 0)
    } catch { return $true }
}

# Canonical containment plus a reparse check on the root and every existing descendant.
# A missing leaf may be allowed for a deleted file link; a missing ancestor is refused.
function Test-OrchChatResultSafePath {
    param([string] $Root, [string] $Path, [switch] $AllowMissingLeaf, [switch] $AllowMissingTail)
    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        $pathFull = [IO.Path]::GetFullPath($Path)
    } catch { return $false }
    if (-not ($pathFull.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or
        $pathFull.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase))) { return $false }
    if (Test-OrchChatResultReparse $rootFull) { return $false }
    if ($pathFull.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    $rel = $pathFull.Substring($rootFull.Length).TrimStart('\')
    $segments = @($rel.Split('\') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $current = $rootFull
    for ($i = 0; $i -lt $segments.Count; $i++) {
        $current = Join-Path $current $segments[$i]
        $exists = ([IO.File]::Exists($current) -or [IO.Directory]::Exists($current))
        if (-not $exists) {
            if ($AllowMissingTail) { return $true }
            if ($AllowMissingLeaf -and $i -eq ($segments.Count - 1)) { return $true }
            return $false
        }
        if (Test-OrchChatResultReparse $current) { return $false }
    }
    return $true
}

# Labs are trusted only from orch records and live under A:\ZomberaTemp. A test-state root
# may use a fixture lab under that same test root; the URL cannot choose either.
function Test-OrchChatResultLabPath {
    param([string] $Root, [string] $Lab)
    if ([string]::IsNullOrWhiteSpace($Lab)) { return $false }
    try { $labFull = [IO.Path]::GetFullPath($Lab).TrimEnd('\') } catch { return $false }
    if (Test-OrchUnderTestState $Root) {
        # A fixture lab may be a sibling of the fixture state root, but it must still be
        # under this lab's test-state. It can never reach live A:\ZomberaTemp.
        try { $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\') } catch { return $false }
        $m = [regex]::Match($rootFull, '^(?i)(A:\\ZomberaTemp\\orch-lab[^\\]*\\test-state)(\\|$)')
        if (-not $m.Success) { return $false }
        return (Test-OrchChatResultSafePath -Root $m.Groups[1].Value -Path $labFull)
    }
    return (Test-OrchChatResultSafePath -Root 'A:\ZomberaTemp' -Path $labFull)
}

function Get-OrchChatResultBridgeRoot {
    param([string] $Root)
    if (Test-Path function:Get-OrchBridgeRootPath) {
        try { return [string](Get-OrchBridgeRootPath $Root) } catch { }
    }
    if (Test-OrchUnderTestState $Root) { return (Join-Path $Root 'bridge') }
    return (Join-Path (Get-OrchLiveRepoRoot) 'artifacts\agent-bridge')
}

function Test-OrchChatResultRunDir {
    param([string] $Root, $Labs, [string] $RunDir)
    if ([string]::IsNullOrWhiteSpace($RunDir)) { return $false }
    try { $runFull = [IO.Path]::GetFullPath($RunDir).TrimEnd('\') } catch { return $false }
    $leaf = [IO.Path]::GetFileName($runFull)
    if ($leaf -notmatch $script:OrchChatResultRunPattern) { return $false }
    if (-not [IO.Directory]::Exists($runFull)) { return $false }
    if (-not (Test-OrchChatResultSafePath -Root $runFull -Path $runFull)) { return $false }
    foreach ($lab in @($Labs)) {
        if ([string]::IsNullOrWhiteSpace($lab)) { continue }
        if (Test-OrchChatResultLabPath $Root $lab) {
            try { $labFull = [IO.Path]::GetFullPath($lab).TrimEnd('\') } catch { continue }
            if ($runFull.StartsWith($labFull + '\', [StringComparison]::OrdinalIgnoreCase)) {
                # Walk from the lab through agent-bridge to the run dir, so a reparse
                # planted on an ancestor is refused too.
                if (Test-OrchChatResultSafePath -Root $labFull -Path $runFull) { return $true }
            }
        }
    }
    $bridge = Get-OrchChatResultBridgeRoot $Root
    if (-not [string]::IsNullOrWhiteSpace($bridge)) {
        try { $bridgeFull = [IO.Path]::GetFullPath($bridge).TrimEnd('\') } catch { $bridgeFull = '' }
        if ($bridgeFull -and $runFull.StartsWith($bridgeFull + '\', [StringComparison]::OrdinalIgnoreCase)) {
            if (Test-OrchChatResultSafePath -Root $bridgeFull -Path $runFull) { return $true }
        }
    }
    return $false
}

# Public text: one line, controls removed, common secrets redacted, then capped.
function ConvertTo-OrchChatResultPublicText {
    param([string] $Text, [int] $Max = 400)
    $t = [string]$Text
    if ([string]::IsNullOrEmpty($t)) { return '' }
    $t = $t -replace "`r`n|`r|`n", ' '
    $t = $t -replace '[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]', ''
    $t = $t -replace '\s+', ' '
    $t = [regex]::Replace($t, '(?is)-----BEGIN [A-Z0-9 ]{0,40}PRIVATE KEY-----.*?-----END [A-Z0-9 ]{0,40}PRIVATE KEY-----', '[redacted private key]')
    $t = [regex]::Replace($t, '(?i)\bBearer\s+[A-Za-z0-9._~+/\-=]{8,}', 'Bearer [redacted]')
    $t = [regex]::Replace($t, '(?i)\bsk-[A-Za-z0-9_-]{12,}', 'sk-[redacted]')
    $t = [regex]::Replace($t, '(?i)\bghp_[A-Za-z0-9]{16,}', 'ghp_[redacted]')
    $t = [regex]::Replace($t, '(?i)\bgithub_pat_[A-Za-z0-9_]{16,}', 'github_pat_[redacted]')
    $t = [regex]::Replace($t, '(?i)\bxox[baprs]-[A-Za-z0-9-]{8,}', 'xox-[redacted]')
    $t = [regex]::Replace($t, '\bAKIA[0-9A-Z]{16}\b', 'AKIA[redacted]')
    $t = [regex]::Replace($t, '(?i)\b(x-orch-token|authorization|api[_-]?key|access[_-]?token|secret|password|passwd|pwd)\b\s*[:=]\s*["'']?[^\s"'',;]{3,}', '$1=[redacted]')
    $t = $t.Trim()
    if ($t.Length -le $Max) { return $t }
    $cut = [Math]::Max(1, $Max - 3)
    if ([char]::IsHighSurrogate($t[$cut - 1])) { $cut-- }
    if ($cut -lt 1) { return '' }
    return $t.Substring(0, $cut).TrimEnd() + '...'
}

function Get-OrchChatResultSnippet {
    param([string] $Text, [string] $Query, [int] $Max = 180)
    $t = ConvertTo-OrchChatResultPublicText $Text 4000
    if ([string]::IsNullOrWhiteSpace($t)) { return '' }
    if ($Max -lt 20) { $Max = 20 }
    if ([string]::IsNullOrWhiteSpace($Query)) { return (ConvertTo-OrchChatResultPublicText $t $Max) }
    $at = $t.IndexOf($Query, [StringComparison]::OrdinalIgnoreCase)
    if ($at -lt 0) { return (ConvertTo-OrchChatResultPublicText $t $Max) }
    $half = [Math]::Max(20, [int](($Max - $Query.Length) / 2))
    $start = [Math]::Max(0, $at - $half)
    $take = [Math]::Min($t.Length - $start, $Max)
    if ($take -le 0) { return '' }
    $snippet = $t.Substring($start, $take).Trim()
    if ($start -gt 0) { $snippet = '...' + $snippet }
    if (($start + $take) -lt $t.Length) { $snippet = $snippet + '...' }
    return (ConvertTo-OrchChatResultPublicText $snippet ($Max + 8))
}

function Test-OrchChatResultPublicMessage {
    param($Message)
    if ($null -eq $Message) { return $false }
    $id = [string](Get-OrchChatResultProp $Message 'id' '')
    if ($id -notmatch $script:OrchChatResultIdPattern) { return $false }
    foreach ($flag in @('private', 'secret', 'internal', 'raw')) {
        if ([bool](Get-OrchChatResultProp $Message $flag $false)) { return $false }
    }
    $from = [string](Get-OrchChatResultProp $Message 'from' '')
    if ($from -ieq 'tool') { return $false }
    $kind = [string](Get-OrchChatResultProp $Message 'kind' '')
    if ($kind -in @('command', 'raw', 'output', 'diff', 'stdout', 'stderr', 'thinking', 'reasoning', 'analysis')) { return $false }
    if (-not [string]::IsNullOrWhiteSpace([string](Get-OrchChatResultProp $Message 'recipient' ''))) { return $false }
    $channel = [string](Get-OrchChatResultProp $Message 'channel' '')
    if ($channel -match '(?i)thinking|reasoning|analysis|private|internal|tool') { return $false }
    return $true
}

function Test-OrchChatResultJobMessage {
    param($Message)
    if (-not (Test-OrchChatResultPublicMessage $Message)) { return $false }
    $source = [string](Get-OrchChatResultProp $Message 'sourceId' '')
    if ($source -match '^(?i)run:|^(?i)run-failed:|^(?i)launch-failed:') { return $true }
    $runDir = [string](Get-OrchChatResultProp $Message 'runDir' '')
    if ([string]::IsNullOrWhiteSpace($runDir)) { return $false }
    if ([IO.Path]::GetFileName($runDir.TrimEnd('\')) -notmatch $script:OrchChatResultRunPattern) { return $false }
    return ([string](Get-OrchChatResultProp $Message 'from' '') -ine 'user')
}

function Get-OrchChatResultThreadDirs {
    param([string] $Root, [string] $Name, [int] $MaxThreads = 80)
    $base = Join-Path $Root 'threads'
    if (-not [IO.Directory]::Exists($base) -or -not (Test-OrchChatResultSafePath -Root $Root -Path $base)) { return @() }
    if ($Name -ne 'grandplan') {
        $dir = Join-Path $base $Name
        if ([IO.Directory]::Exists($dir) -and (Test-OrchChatResultSafePath -Root $Root -Path $dir)) {
            return @([pscustomobject]@{ Name = $Name; Path = $dir; Ticks = [long]0 })
        }
        return @()
    }
    $candidates = New-Object 'System.Collections.Generic.List[object]'
    $scanned = 0
    try {
      foreach ($entry in ([IO.DirectoryInfo]$base).EnumerateDirectories()) {
        $scanned++
        if ($scanned -gt $script:OrchChatResultMaxThreadScan) { $script:OrchChatResultThreadDirsLimited = $true; break }
        $dir = $entry.FullName
        $leaf = [IO.Path]::GetFileName($dir)
        if ($leaf -notmatch $script:OrchChatResultThreadPattern) { continue }
        if (-not (Test-OrchChatResultSafePath -Root $Root -Path $dir)) { continue }
        $ticks = [long]0
        try { $ticks = ([IO.DirectoryInfo]$dir).LastWriteTimeUtc.Ticks } catch { $ticks = 0 }
        $candidates.Add([pscustomobject]@{ Name = $leaf; Path = $dir; Ticks = $ticks })
      }
    } catch {
        $script:OrchChatResultThreadDirsLimited = $true
    }
    return @($candidates.ToArray() | Sort-Object -Property @{ Expression = { $_.Ticks }; Descending = $true }, @{ Expression = { $_.Name }; Descending = $false } |
        Select-Object -First ([Math]::Max(1, $MaxThreads)))
}

# Bounded tail read. A shared lock, invalid UTF-8, or an oversize file returns an honest
# empty/marked result; it never throws out of the helper.
function Read-OrchChatResultLines {
    param([string] $Root, [string] $Path, [int] $MaxBytes = 1048576)
    $result = [pscustomobject]@{ Lines = @(); Ok = $false; Bytes = [long]0; Oversize = $false; Locked = $false }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $result }
    if (-not (Test-OrchChatResultSafePath -Root $Root -Path $Path)) { return $result }
    $fs = $null; $reader = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $length = [long]$fs.Length
        $take = [Math]::Min([long]$MaxBytes, $length)
        if ($length -gt $MaxBytes) { $result.Oversize = $true }
        $start = $length - $take
        $null = $fs.Seek($start, [IO.SeekOrigin]::Begin)
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
        $reader = New-Object IO.StreamReader((New-Object IO.MemoryStream($bytes, 0, $read)), [Text.Encoding]::UTF8, $true)
        $text = $reader.ReadToEnd()
        if ($start -gt 0) {
            $nl = $text.IndexOf([char]10)
            if ($nl -lt 0) { return $result }
            $text = $text.Substring($nl + 1)
        }
        $result.Bytes = [long]$read
        $result.Lines = @($text -split "`n" | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        $result.Ok = $true
        return $result
    } catch [System.IO.IOException] {
        $result.Locked = $true
        return $result
    } catch {
        return $result
    } finally {
        if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $fs) { $fs.Dispose() }
    }
}

function Read-OrchChatResultJsonLine {
    param([string] $Root, [string] $Path, [int] $MaxBytes = 131072)
    $read = Read-OrchChatResultLines -Root $Root -Path $Path -MaxBytes $MaxBytes
    if (-not $read.Ok) { return $null }
    for ($i = $read.Lines.Count - 1; $i -ge 0; $i--) {
        $line = ([string]$read.Lines[$i]).Trim()
        if (-not $line.StartsWith('{')) { continue }
        try { return (ConvertFrom-Json -InputObject $line -ErrorAction Stop) } catch { }
    }
    return $null
}

function Read-OrchChatResultJsonFile {
    param([string] $Root, [string] $Path, [int] $MaxBytes = 131072)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $null }
    if (-not (Test-OrchChatResultSafePath -Root $Root -Path $Path)) { return $null }
    $fs = $null; $reader = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($fs.Length -gt $MaxBytes) { return $null }
        $reader = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
        $text = $reader.ReadToEnd()
        if ([string]::IsNullOrWhiteSpace($text)) { return $null }
        return (ConvertFrom-Json -InputObject $text -ErrorAction Stop)
    } catch { return $null } finally {
        if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $fs) { $fs.Dispose() }
    }
}

function Read-OrchChatResultMessages {
    param([string] $Root, [string] $Name, [int] $Last, [int] $MaxBytes = 1048576)
    $result = [pscustomobject]@{ Messages = @(); Ok = $false; Oversize = $false; Locked = $false; Invalid = 0; Skipped = 0 }
    if ($Last -le 0) { return $result }
    $path = Join-Path (Join-Path (Join-Path $Root 'threads') $Name) 'thread.jsonl'
    $read = Read-OrchChatResultLines -Root $Root -Path $path -MaxBytes $MaxBytes
    $result.Oversize = [bool]$read.Oversize; $result.Locked = [bool]$read.Locked; $result.Ok = [bool]$read.Ok
    if (-not $read.Ok) { return $result }
    $list = New-Object 'System.Collections.Generic.List[object]'
    foreach ($line in @($read.Lines)) {
        try { $message = ConvertFrom-Json -InputObject ([string]$line) -ErrorAction Stop }
        catch { $result.Invalid++; continue }
        if ($null -eq $message) { $result.Invalid++; continue }
        if (-not (Test-OrchChatResultPublicMessage $message)) { $result.Skipped++; continue }
        $list.Add($message)
    }
    if ($list.Count -gt $Last) {
        $from = $list.Count - $Last
        $result.Messages = @($list[$from..($list.Count - 1)])
    } else {
        $result.Messages = @($list.ToArray())
    }
    return $result
}

function Get-OrchChatResultRunPathLab {
    param([string] $RunDir)
    try {
        $parent = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($RunDir).TrimEnd('\'))
        if ([IO.Path]::GetFileName($parent) -ine 'agent-bridge') { return '' }
        $artifacts = [IO.Path]::GetDirectoryName($parent)
        if ([IO.Path]::GetFileName($artifacts) -ine 'artifacts') { return '' }
        return [IO.Path]::GetDirectoryName($artifacts)
    } catch { return '' }
}

# A changed file becomes a link only as a validated lab-relative public path. No file is
# opened, no diff is read, and an absolute/escaping path is dropped.
function ConvertTo-OrchChatResultFileLink {
    param([string] $Root, [string] $Lab, [string] $Path, [string] $Change)
    if ([string]::IsNullOrWhiteSpace($Lab) -or [string]::IsNullOrWhiteSpace($Path)) { return $null }
    if (-not (Test-OrchChatResultLabPath $Root $Lab)) { return $null }
    $raw = ([string]$Path).Trim()
    if ($raw.Length -gt 240) { return $null }
    $raw = $raw -replace '\\', '/'
    while ($raw.StartsWith('./')) { $raw = $raw.Substring(2) }
    if ($raw.StartsWith('/') -or $raw -match '^[A-Za-z]:' -or $raw.StartsWith('//')) { return $null }
    if ($raw -match ':') { return $null }
    if ($raw -match '[\x00-\x1F\x7F]') { return $null }
    if ($raw -match '(^|/)\.\.?(/|$)') { return $null }
    if ($raw -match '(^|/)\.git(/|$)' -or $raw -match '(^|/)\.ssh(/|$)') { return $null }
    $segments = @($raw.Split('/') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($segments.Count -eq 0) { return $null }
    $rel = ($segments -join '/')
    $full = Join-Path $Lab ($segments -join '\')
    # Changed paths may not exist yet (or were deleted), so a missing tail is allowed;
    # every existing ancestor is still reparse checked.
    if (-not (Test-OrchChatResultSafePath -Root $Lab -Path $full -AllowMissingTail)) { return $null }
    $kind = ([string]$Change).ToLowerInvariant()
    if ($kind -notin @('added', 'modified', 'deleted', 'reported')) { $kind = 'reported' }
    return [ordered]@{ path = $rel; change = $kind }
}

function Get-OrchChatResultTerminal {
    param($Record, [string] $Provider)
    $result = [ordered]@{ state = 'unknown'; reason = '' }
    if ($null -eq $Record) { return $result }
    $okProp = Get-OrchChatResultProp $Record 'ok' $null
    $exitProp = Get-OrchChatResultProp $Record 'exitCode' $null
    $hasOk = $null -ne $okProp
    $hasExit = $null -ne $exitProp
    $ok = $false
    $exit = 0
    $exitParsed = $false
    if ($hasOk) { $ok = [bool]$okProp }
    if ($hasExit) { $exitParsed = [int]::TryParse([string]$exitProp, [ref]$exit) }
    $terminal = [string](Get-OrchChatResultProp $Record 'terminal' '')
    foreach ($flag in @('timedOut', 'startHung', 'emptyRun')) {
        if ([bool](Get-OrchChatResultProp $Record $flag $false)) {
            return [ordered]@{ state = 'failed'; reason = ('bridge ' + $flag) }
        }
    }
    foreach ($guardName in @('slotGuard', 'liveGuard')) {
        $guard = Get-OrchChatResultProp $Record $guardName $null
        if ($null -ne $guard -and [bool](Get-OrchChatResultProp $guard 'tripped' $false)) {
            return [ordered]@{ state = 'failed'; reason = ($guardName + ' tripped') }
        }
    }
    foreach ($err in @(Get-OrchChatResultProp $Record 'errors' @())) {
        $text = [string]$err
        if ($text -match '(?i)dead start|timed out|turn still open|failed turn|live guard|slot rules|empty run') {
            return [ordered]@{ state = 'failed'; reason = $text }
        }
    }
    if ($hasOk -and -not $ok) { return [ordered]@{ state = 'failed'; reason = 'bridge reported ok=false' } }
    if ($hasExit -and -not $exitParsed) { return [ordered]@{ state = 'unknown'; reason = 'bridge exitCode is malformed' } }
    if ($hasExit -and $exit -ne 0) { return [ordered]@{ state = 'failed'; reason = ('bridge exit=' + [string]$exit) } }
    if ($Provider -in @('codex', 'antigravity') -and -not $hasOk) {
        return [ordered]@{ state = 'unknown'; reason = ($Provider + ' record has no ok=true') }
    }
    if ($Provider -in @('codex', 'antigravity') -and -not $hasExit) {
        return [ordered]@{ state = 'unknown'; reason = ($Provider + ' record has no exitCode=0') }
    }
    if ($hasOk -and $ok) {
        if ($hasExit -and $exit -ne 0) { return [ordered]@{ state = 'failed'; reason = ('bridge exit=' + [string]$exit) } }
        return [ordered]@{ state = 'finished'; reason = '' }
    }
    if ($hasExit -and $exit -eq 0 -and $terminal -eq 'summary') {
        return [ordered]@{ state = 'finished'; reason = '' }
    }
    return [ordered]@{ state = 'unknown'; reason = 'no terminal bridge record' }
}

# Parse the recorded summary.txt lines. This is structured bridge evidence, not the raw
# agent output; lab.diff/events.ndjson/final.txt/stderr.txt are never read here.
function Get-OrchChatResultSummaryRecord {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    $record = [ordered]@{ terminal = 'summary'; provider = ''; model = ''; errors = @(); filesWritten = @() }
    $m = [regex]::Match($Text, '(?im)^\s*provider:\s*([a-z0-9_-]{1,24})\s*$')
    if ($m.Success) { $record.provider = $m.Groups[1].Value.ToLowerInvariant() }
    $m = [regex]::Match($Text, '(?im)^\s*model:\s*(.{1,120}?)\s*$')
    if ($m.Success) { $record.model = $m.Groups[1].Value.Trim() }
    $m = [regex]::Match($Text, '(?im)^\s*exit:\s*(-?\d+)\s*$')
    if ($m.Success) {
        $exit = [int]$m.Groups[1].Value
        $record.exitCode = $exit
        $record.ok = ($exit -eq 0)
    }
    $m = [regex]::Match($Text, '(?im)^\s*tokens:\s*input=(\d+)\s+cached=(\d+)\s+output=(\d+)\s+reasoning=(\d+)\s+total=(\d+)')
    if ($m.Success) {
        $record.usage = [ordered]@{
            input = [long]$m.Groups[1].Value; cached = [long]$m.Groups[2].Value
            output = [long]$m.Groups[3].Value; reasoning = [long]$m.Groups[4].Value
            total = [long]$m.Groups[5].Value
        }
    }
    $m = [regex]::Match($Text, '(?im)^\s*files:\s*(.+)$')
    if ($m.Success) {
        $record.filesWritten = @($m.Groups[1].Value -split ',' | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ })
    }
    $m = [regex]::Match($Text, '(?im)^\s*lab changes:\s*(\d+)\s*,')
    if ($m.Success) {
        $record.labChanges = [ordered]@{ ok = $true; count = [int]$m.Groups[1].Value; changes = @(); recordedPaths = $false }
    }
    $record.errors = @([regex]::Matches($Text, '(?im)^\s*error:\s*(.+)$') | ForEach-Object { $_.Groups[1].Value.Trim() })
    return $record
}


