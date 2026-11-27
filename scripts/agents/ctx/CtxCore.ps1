# CtxCore.ps1 - storage, containment, redaction and stream-scan helpers for ctx.
# Windows PowerShell 5.1. Dot-sourced by Invoke-Ctx.ps1, CtxView.ps1 and tests.
# No full-file read API is used: records are streamed line by line.

# Fixed display budgets (no config framework). The outer dsh tool cap is 8192 bytes;
# these leave room for the retrieval footer and line/encoding overhead.
$script:CtxDisplayBudgetBytes = 7000
$script:CtxLineBudgetBytes = 1200
$script:CtxRawBudgetBytes = 4096
$script:CtxShowBudgetBytes = 7000
$script:CtxShowLineBytes = 2000

function New-CtxUtf8 {
    return New-Object System.Text.UTF8Encoding($false)
}

function Get-CtxDisplayBudget {
    return $script:CtxDisplayBudgetBytes
}

# Return the longest prefix whose UTF-8 encoding fits MaxBytes without splitting a
# Unicode scalar (a surrogate pair is one scalar).
function Get-CtxUtf8Prefix {
    param([string] $Text, [int] $MaxBytes)
    if ([string]::IsNullOrEmpty($Text) -or $MaxBytes -le 0) { return '' }
    if ([Text.Encoding]::UTF8.GetByteCount($Text) -le $MaxBytes) { return $Text }
    $sb = New-Object System.Text.StringBuilder
    $bytes = 0
    $i = 0
    while ($i -lt $Text.Length) {
        $ch = $Text[$i]
        $len = 1
        $scalar = [string]$ch
        if ([char]::IsHighSurrogate($ch) -and ($i + 1) -lt $Text.Length -and [char]::IsLowSurrogate($Text[$i + 1])) {
            $scalar = [string]$ch + [string]$Text[$i + 1]
            $len = 2
        }
        $b = [Text.Encoding]::UTF8.GetByteCount($scalar)
        if ($bytes + $b -gt $MaxBytes) { break }
        [void]$sb.Append($scalar)
        $bytes += $b
        $i += $len
    }
    return $sb.ToString()
}

function Get-CtxClippedLine {
    param([string] $Line, [int] $MaxBytes = $script:CtxLineBudgetBytes)
    if ($null -eq $Line) { return '' }
    $Line = Get-CtxSafeText -Text $Line -KeepPemMarkers
    if ($Line -match ' \[line clipped; \d+ bytes total; full text in retained record\]$') { return $Line }
    $full = [Text.Encoding]::UTF8.GetByteCount($Line)
    if ($full -le $MaxBytes) { return $Line }
    $marker = ' ... [line clipped; ' + $full + ' bytes total; full text in retained record]'
    $budget = [Math]::Max(0, $MaxBytes - [Text.Encoding]::UTF8.GetByteCount($marker))
    return (Get-CtxUtf8Prefix -Text $Line -MaxBytes $budget) + $marker
}

# Bound the full displayed summary (header, signals, body, stderr, footer). The first
# lines are retained first and the two footer lines (retrieval hint and retention
# boundary) are always retained. Omitted lines are counted explicitly.
function Limit-CtxViewLines {
    param([string[]] $Lines, [int] $Budget = $script:CtxDisplayBudgetBytes)
    if ($null -eq $Lines -or $Lines.Count -eq 0) {
        return [pscustomobject]@{ Text = ''; Lines = @(); Omitted = 0 }
    }
    $footerCount = 2
    if ($Lines.Count -lt $footerCount) { $footerCount = $Lines.Count }
    $footer = @()
    if ($footerCount -gt 0) { $footer = @($Lines[($Lines.Count - $footerCount)..($Lines.Count - 1)]) }
    $bodyCount = $Lines.Count - $footerCount
    $footerBytes = [Text.Encoding]::UTF8.GetByteCount(($footer -join "`r`n")) + 2
    $reserveNote = 300
    $bodyBudget = $Budget - $footerBytes - $reserveNote
    if ($bodyBudget -lt 200) { $bodyBudget = 200 }
    $kept = New-Object System.Collections.Generic.List[string]
    $used = 0
    $omitted = 0
    for ($i = 0; $i -lt $bodyCount; $i++) {
        $line = Get-CtxClippedLine -Line $Lines[$i] -MaxBytes $script:CtxLineBudgetBytes
        $b = [Text.Encoding]::UTF8.GetByteCount($line) + 2
        if ($used + $b -le $bodyBudget) {
            [void]$kept.Add($line)
            $used += $b
        }
        else { $omitted++ }
    }
    $out = New-Object System.Collections.Generic.List[string]
    foreach ($line in $kept) { [void]$out.Add($line) }
    if ($omitted -gt 0) {
        [void]$out.Add("... $omitted display line(s) omitted; use the retrieval hint below")
    }
    foreach ($line in $footer) { [void]$out.Add((Get-CtxClippedLine -Line $line -MaxBytes $script:CtxLineBudgetBytes)) }
    $text = ($out -join "`r`n")
    return [pscustomobject]@{ Text = $text; Lines = $out.ToArray(); Omitted = $omitted }
}

function Join-CtxTokens {
    param([string[]] $Tokens)
    $parts = @()
    foreach ($t in @($Tokens)) {
        if ($t -match '[\s"]') { $parts += ('"' + ($t -replace '"', '\"') + '"') }
        else { $parts += $t }
    }
    return ($parts -join ' ')
}

function New-CtxId {
    param([string] $Store)
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
    for ($i = 0; $i -lt 32; $i++) {
        $id = $stamp + '-' + [guid]::NewGuid().ToString('N').Substring(0, 6)
        $free = $true
        foreach ($suffix in @('.out.txt', '.err.txt', '.meta.json')) {
            if ([IO.File]::Exists((Join-Path $Store ($id + $suffix)))) { $free = $false; break }
        }
        if ($free) { return $id }
    }
    throw 'ctx: could not allocate an id'
}

function Test-CtxSafeId {
    param([string] $Id)
    return ($Id -match '^[0-9]{8}-[0-9]{6}-[0-9a-f]{6}$')
}

function Test-CtxReparsePoint {
    param([string] $Path)
    try {
        $attrs = [IO.File]::GetAttributes($Path)
        return [bool]($attrs -band [IO.FileAttributes]::ReparsePoint)
    }
    catch { return $false }
}

# Reject a reparse point on the path or any existing ancestor. This is the containment
# gate for run/show/list: a junction or symlink anywhere in the store chain is refused.
function Assert-CtxNoReparse {
    param([string] $Path)
    $full = [IO.Path]::GetFullPath($Path)
    $cur = $full
    while ($true) {
        if ([IO.File]::Exists($cur) -or [IO.Directory]::Exists($cur)) {
            if (Test-CtxReparsePoint $cur) {
                throw "ctx: refusing reparse point (junction/symlink) in path: $cur"
            }
        }
        $parent = [IO.Path]::GetDirectoryName($cur)
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $cur) { break }
        $cur = $parent
    }
}

function Get-CtxStore {
    param([string] $Cwd)
    $full = [IO.Path]::GetFullPath($Cwd)
    if (-not [IO.Directory]::Exists($full)) { throw "ctx: cwd does not exist: $full" }
    Assert-CtxNoReparse $full
    return (Join-Path $full '.ctx')
}

function Assert-CtxStore {
    param([string] $Cwd, [switch] $Create)
    $store = Get-CtxStore $Cwd
    if ([IO.Directory]::Exists($store)) {
        if (Test-CtxReparsePoint $store) { throw "ctx: refusing reparse store: $store" }
    }
    elseif ([IO.File]::Exists($store)) {
        throw "ctx: store path is a file: $store"
    }
    elseif ($Create) {
        $null = New-Item -ItemType Directory -Path $store -ErrorAction Stop
        if (Test-CtxReparsePoint $store) { throw "ctx: refusing reparse store: $store" }
    }
    else {
        throw "ctx: no ctx store in $($Cwd)"
    }
    Assert-CtxNoReparse $store
    return $store
}

function Test-CtxContainedFile {
    param([string] $Store, [string] $Path)
    $full = [IO.Path]::GetFullPath($Path)
    $prefix = [IO.Path]::GetFullPath($Store).TrimEnd('\') + '\'
    if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if (-not [IO.File]::Exists($full)) { return $false }
    if (Test-CtxReparsePoint $full) { return $false }
    return $true
}

# Bounded text read for metadata/policy (never a full-file read API). Returns at most
# MaxBytes and never follows a reparse point.
function Read-CtxSmallText {
    param([string] $Path, [int] $MaxBytes = 65536)
    if (-not [IO.File]::Exists($Path)) { return '' }
    if (Test-CtxReparsePoint $Path) { return '' }
    $fs = New-Object System.IO.FileStream($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        $len = [int][Math]::Min([long]$MaxBytes, $fs.Length)
        if ($len -le 0) { return '' }
        $buf = New-Object byte[] $len
        $offset = 0
        while ($offset -lt $len) {
            $n = $fs.Read($buf, $offset, $len - $offset)
            if ($n -le 0) { break }
            $offset += $n
        }
        if ($offset -eq 0) { return '' }
        return (New-CtxUtf8).GetString($buf, 0, $offset)
    }
    finally { $fs.Dispose() }
}

function Write-CtxNewText {
    param([string] $Path, [string] $Text)
    $fs = New-Object System.IO.FileStream($Path, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try {
        $writer = New-Object System.IO.StreamWriter($fs, (New-CtxUtf8))
        try { $writer.Write($Text); $writer.Flush() }
        finally { $writer.Dispose() }
    }
    finally { if ($null -ne $fs) { $fs.Dispose() } }
}

function Get-CtxSha256 {
    param([string] $Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        $hash = $sha.ComputeHash($fs)
        return ([BitConverter]::ToString($hash) -replace '-', '').ToLowerInvariant()
    }
    finally { $fs.Dispose(); $sha.Dispose() }
}

# Bounded pattern scrub for the compact/list/metadata display. It is NOT a general
# secret detector: it only recognises a few well-known credential shapes. Raw records
# on disk are never rewritten by this function.
function Get-CtxSafeText {
    param([string] $Text, [switch] $KeepPemMarkers)
    if ([string]::IsNullOrEmpty($Text)) { return $Text }
    $s = $Text
    if (-not $KeepPemMarkers) {
        $s = [regex]::Replace($s, '(?s)-----BEGIN[^-]{0,40}PRIVATE KEY-----.*?-----END[^-]{0,40}PRIVATE KEY-----', '[REDACTED:private-key]')
        $s = [regex]::Replace($s, '-----BEGIN[^-]{0,40}PRIVATE KEY-----', '[REDACTED:private-key]')
    }
    $s = [regex]::Replace($s, '(?i)\b(Bearer)\s+[A-Za-z0-9\-._~+/]{8,}=*', '$1 [REDACTED]')
    $s = [regex]::Replace($s, '\bAKIA[0-9A-Z]{16}\b', '[REDACTED:aws-key]')
    $s = [regex]::Replace($s, '\bgh[pousr]_[A-Za-z0-9]{20,}\b', '[REDACTED:github-token]')
    $s = [regex]::Replace($s, '\bxox[baprs]-[A-Za-z0-9-]{10,}\b', '[REDACTED:slack-token]')
    $s = [regex]::Replace($s, '\bsk-[A-Za-z0-9]{20,}\b', '[REDACTED:api-key]')
    $s = [regex]::Replace($s, '(?i)\b(api[_-]?key|access[_-]?token|auth[_-]?token|client[_-]?secret|password|passwd)\b(\s*[:=]\s*)(["'']?)([^\s"'',;]{8,})\3', '$1$2$3[REDACTED]$3')
    return $s
}

function Get-CtxDisplayLine {
    param([string] $Line, [ref] $InPem)
    if ($InPem.Value -or $Line -match '-----BEGIN[^-]{0,40}PRIVATE KEY-----') {
        $InPem.Value = ($Line -notmatch '-----END[^-]{0,40}PRIVATE KEY-----')
        return '[REDACTED:private-key]'
    }
    return (Get-CtxSafeText -Text $Line -KeepPemMarkers)
}

function Test-CtxSensitive {
    param([string] $Text)
    if ([string]::IsNullOrEmpty($Text)) { return $false }
    return ((Get-CtxSafeText $Text) -cne $Text)
}

function Test-CtxMatterLine {
    param([string] $Line)
    if ($Line -match '(?i)\bFAIL(?:ED|URE)?\b') { return $true }
    if ($Line -match '(?i)\b(error|exception|fatal|critical|panic)\b') { return $true }
    if ($Line -match '(?i)\bwarnings?\b') { return $true }
    if ($Line -match '(?i)Traceback|error\s+CS\d+') { return $true }
    return $false
}

# One streaming pass over a stored stream. Memory is bounded by Head/Tail/MaxMatter;
# the file itself is never read into a single string.
function Get-CtxScan {
    param([string] $Path, [int] $HeadCount = 15, [int] $TailCount = 15, [int] $MaxMatter = 200)
    $head = New-Object System.Collections.Generic.List[string]
    $tail = New-Object System.Collections.Generic.Queue[string]
    $matter = New-Object System.Collections.Generic.List[object]
    $seen = @{}
    $lines = 0
    $matterOverflow = 0
    $inPem = $false
    if ([IO.File]::Exists($Path)) {
        $reader = New-Object System.IO.StreamReader($Path, (New-CtxUtf8), $false)
        try {
            while ($null -ne ($line = $reader.ReadLine())) {
                $lines++
                $shownLine = Get-CtxDisplayLine -Line $line -InPem ([ref]$inPem)
                $shownLine = Get-CtxClippedLine -Line $shownLine -MaxBytes $script:CtxLineBudgetBytes
                if ($head.Count -lt $HeadCount) { [void]$head.Add($shownLine) }
                [void]$tail.Enqueue($shownLine)
                if ($tail.Count -gt $TailCount) { [void]$tail.Dequeue() }
                if (Test-CtxMatterLine $line) {
                    if ($seen.ContainsKey($line)) {
                        $matter[$seen[$line]].Count = $matter[$seen[$line]].Count + 1
                    }
                    elseif ($matter.Count -lt $MaxMatter) {
                        $seen[$line] = $matter.Count
                        [void]$matter.Add([pscustomobject]@{ Text = $shownLine; Count = 1 })
                    }
                    else { $matterOverflow++ }
                }
            }
        }
        finally { $reader.Dispose() }
    }
    $bytes = 0
    if ([IO.File]::Exists($Path)) { $bytes = (New-Object IO.FileInfo($Path)).Length }
    return [pscustomobject]@{
        Lines = $lines; Bytes = $bytes
        Head = $head.ToArray(); Tail = $tail.ToArray()
        Matter = $matter.ToArray(); MatterOverflow = $matterOverflow
    }
}

function Read-CtxFirstLines {
    param([string] $Path, [int] $Count, [switch] $Display)
    $result = New-Object System.Collections.Generic.List[string]
    if (-not [IO.File]::Exists($Path) -or $Count -le 0) { return $result.ToArray() }
    $reader = New-Object System.IO.StreamReader($Path, (New-CtxUtf8), $false)
    $inPem = $false
    try {
        while ($result.Count -lt $Count -and $null -ne ($line = $reader.ReadLine())) {
            if ($Display) { [void]$result.Add((Get-CtxDisplayLine -Line $line -InPem ([ref]$inPem))) }
            else { [void]$result.Add($line) }
        }
    }
    finally { $reader.Dispose() }
    return $result.ToArray()
}

function Write-CtxRawFile {
    param([string] $Path)
    $out = [Console]::OpenStandardOutput()
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        $buf = New-Object byte[] 65536
        while (($n = $fs.Read($buf, 0, $buf.Length)) -gt 0) {
            $out.Write($buf, 0, $n)
        }
        $out.Flush()
    }
    finally { $fs.Dispose() }
}
