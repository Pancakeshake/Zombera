# OrchHandoffStore.ps1 - exact request capture and immutable handoff snapshots.
# Windows PowerShell 5.1 only. Reads a row's transcript and writes only under
# the caller's explicit OutDir; snapshots are never overwritten or deleted.

if (-not (Test-Path function:Remove-OrchHarnessWrapper)) { . (Join-Path $PSScriptRoot 'OrchChatsText.ps1') }
if (-not (Test-Path function:Throw-Orch)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

function Get-OrchHandoffUtf8Bytes {
    param([string] $Text)
    $enc = New-Object System.Text.UTF8Encoding($false)
    return $enc.GetBytes([string]$Text)
}

function Get-OrchHandoffSha256 {
    param([byte[]] $Bytes)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

# A target is safe only when every existing component is a real directory/file,
# never a junction or symlink. This keeps an explicit OutDir from being a redirect.
function Test-OrchHandoffNoReparse {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $full = [IO.Path]::GetFullPath($Path)
        $cursor = $full
        while (-not [string]::IsNullOrWhiteSpace($cursor)) {
            if ([IO.Directory]::Exists($cursor) -or [IO.File]::Exists($cursor)) {
                $attr = [IO.File]::GetAttributes($cursor)
                if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
            }
            $parent = [IO.Path]::GetDirectoryName($cursor)
            if ([string]::IsNullOrWhiteSpace($parent) -or $parent -eq $cursor) { break }
            $cursor = $parent
        }
        return $true
    } catch { return $false }
}

function Test-OrchHandoffRawTraversal {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    foreach ($part in @(([string]$Path) -split '[\\/]')) {
        if ($part -eq '..' -or $part -eq '.') { return $true }
    }
    return $false
}

# OutDir is always explicit. Resolve it once, refuse reparse/traversal, then create it.
function Resolve-OrchHandoffOutDir {
    param([string] $OutDir)
    if ([string]::IsNullOrWhiteSpace($OutDir)) { Throw-Orch 3 'handoff: -OutDir is required' }
    if (Test-OrchHandoffRawTraversal $OutDir) { Throw-Orch 3 'handoff: -OutDir must not contain . or .. path segments' }
    $full = [IO.Path]::GetFullPath($OutDir)
    if (-not (Test-OrchHandoffNoReparse $full)) { Throw-Orch 3 'handoff: refusing an OutDir that traverses a reparse point' }
    if ([IO.File]::Exists($full)) { Throw-Orch 3 ('handoff: OutDir is a file: ' + $full) }
    if (-not [IO.Directory]::Exists($full)) { $null = [IO.Directory]::CreateDirectory($full) }
    if (-not [IO.Directory]::Exists($full) -or -not (Test-OrchHandoffNoReparse $full)) {
        Throw-Orch 3 'handoff: OutDir could not be created safely'
    }
    return $full
}

function Test-OrchHandoffUnderRoot {
    param([string] $Root, [string] $Path)
    try {
        $r = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        $p = [IO.Path]::GetFullPath($Path)
        return ($p.StartsWith($r + '\', [StringComparison]::OrdinalIgnoreCase))
    } catch { return $false }
}

# Read the first user frame that is not only a harness wrapper. The raw frame is
# kept byte-for-byte after JSON decoding: no trimming, wrapper removal, or length cut.
function Read-OrchHandoffTranscriptRequest {
    param([string] $Path)
    $result = [pscustomobject]@{ Ok = $false; Text = ''; Detail = ''; Frame = 0; Skipped = 0; Selection = '' }
    if ([string]::IsNullOrWhiteSpace($Path)) { $result.Detail = 'no transcript path recorded'; return $result }
    try { $full = [IO.Path]::GetFullPath($Path) } catch { $result.Detail = 'transcript path is invalid'; return $result }
    if (-not [IO.File]::Exists($full)) { $result.Detail = 'transcript file is missing'; return $result }
    if (-not [string]::Equals([IO.Path]::GetExtension($full), '.jsonl', [StringComparison]::OrdinalIgnoreCase)) {
        $result.Detail = 'transcript is not a .jsonl file'; return $result
    }
    if ([IO.Path]::GetFileName($full) -ieq 'auth.json') { $result.Detail = 'refused private auth file'; return $result }
    foreach ($part in @($full -split '[\\/]')) {
        if ($part -ieq 'analysis' -or $part -ieq 'private') { $result.Detail = 'refused private analysis path'; return $result }
    }
    if (-not (Test-OrchHandoffNoReparse $full)) { $result.Detail = 'transcript path traverses a reparse point'; return $result }
    $reader = $null
    try {
        $reader = New-Object IO.StreamReader($full, [Text.Encoding]::UTF8, $true)
        $lineCount = 0
        $userFrames = 0
        $skipped = 0
        $firstBody = ''
        while ($null -ne ($line = $reader.ReadLine())) {
            $lineCount++
            if ($lineCount -gt 50000) { $result.Detail = 'transcript read bound reached before the first request'; break }
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            try { $obj = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
            if ([string]$obj.type -ne 'user' -or $null -eq $obj.message) { continue }
            $body = ''
            $content = $obj.message.content
            if ($content -is [string]) { $body = $content }
            elseif ($null -ne $content) {
                $parts = New-Object 'System.Collections.Generic.List[string]'
                foreach ($part in @($content)) {
                    if ($null -ne $part -and [string]$part.type -eq 'text') { $parts.Add([string]$part.text) }
                }
                if ($parts.Count -gt 0) { $body = ($parts.ToArray() -join "`n") }
            }
            if ([string]::IsNullOrWhiteSpace($body)) { continue }
            $userFrames++
            if ($userFrames -eq 1) { $firstBody = [string]$body }
            # Wrapper-only frames are metadata; a wrapper inside a real request is preserved.
            # If every user frame looks wrapper-only, the first raw frame is preserved below
            # instead of silently returning no request.
            if ([string]::IsNullOrWhiteSpace((Remove-OrchHarnessWrapper $body))) { $skipped++; continue }
            $result.Ok = $true; $result.Text = [string]$body
            $result.Frame = $userFrames; $result.Skipped = $skipped
            $result.Selection = 'first non-wrapper user frame'
            $result.Detail = 'selected user frame ' + [string]$userFrames + '; skipped ' + [string]$skipped + ' wrapper-only frame(s)'
            return $result
        }
        if (-not [string]::IsNullOrEmpty($firstBody)) {
            # A user instruction that itself looks like a wrapper must not vanish.
            $result.Ok = $true; $result.Text = [string]$firstBody
            $result.Frame = 1; $result.Skipped = $skipped
            $result.Selection = 'wrapper-looking user frame preserved as-is'
            $result.Detail = 'no non-wrapper user frame; preserved the first raw user frame (skipped ' + [string]$skipped + ' wrapper-only frame(s))'
            return $result
        }
        if ([string]::IsNullOrWhiteSpace($result.Detail)) { $result.Detail = 'no user request frame found' }
    } catch { $result.Detail = 'transcript could not be read' }
    finally { if ($null -ne $reader) { $reader.Dispose() } }
    return $result
}

# The exact text is the received first request as recorded. A row-only fallback is
# upstream-transformed and possibly capped, so it is never labelled complete.
function Get-OrchHandoffOriginalRequest {
    param($Row, [string] $OriginalRequest)
    $provided = $PSBoundParameters.ContainsKey('OriginalRequest') -and $null -ne $OriginalRequest -and $OriginalRequest.Length -gt 0
    $text = ''
    $source = ''
    $capture = 'complete'
    $selection = ''
    $skipped = 0
    $frame = 0
    if ($provided) {
        $text = [string]$OriginalRequest
        $source = 'provided original request text (exact; reference, not new consent)'
        $capture = 'complete (provided exact bytes; no filtering)'
        $selection = 'provided original request text'
    } else {
        $read = Read-OrchHandoffTranscriptRequest ([string]$Row.transcriptPath)
        if ($read.Ok) {
            $text = [string]$read.Text
            $source = 'transcript user message (reference, not new consent)'
            $capture = 'exact selected transcript frame; reference only, not new consent'
            $selection = [string]$read.Selection + ' (frame ' + [string]$read.Frame + '; skipped ' + [string]$read.Skipped + ' wrapper-only frame(s))'
            $skipped = [int]$read.Skipped
            $frame = [int]$read.Frame
        } else {
            $text = [string]$Row.firstUser
            $source = 'row.firstUser as recorded (upstream-transformed; reference, not new consent)'
            if (-not [string]::IsNullOrWhiteSpace([string]$read.Detail)) { $source += '; ' + [string]$read.Detail }
            $selection = 'row.firstUser fallback as recorded (upstream-transformed; ' + $(if ($text.Length -ge 1500) { 'at the 1500-char cap' } else { 'length below cap' }) + ')'
            if ($text.Length -ge 1500) {
                $capture = 'INCOMPLETE SOURCE: upstream row.firstUser is capped at 1500 characters; completeness unverified'
            } else {
                $capture = 'as-recorded; completeness unverified (upstream row.firstUser is transformed and may be capped)'
            }
        }
    }
    if ([string]::IsNullOrEmpty($text)) {
        $text = '(no user message in transcript)'
        $source = 'none recorded'
        $capture = 'INCOMPLETE SOURCE: no received request text was available'
        $selection = 'unknown source'
        $frame = 0; $skipped = 0
    }
    $bytes = Get-OrchHandoffUtf8Bytes $text
    return [pscustomobject]@{
        Text = $text; Source = $source; Capture = $capture; Selection = $selection
        Frame = $frame; Skipped = $skipped
        Bytes = [long]$bytes.Length; Sha256 = (Get-OrchHandoffSha256 $bytes)
    }
}

# Immutable sidecar: hash-named, UTF-8 without BOM, exclusive create, exact read-back.
# Write-OrchTextAtomic remains the atomic writer for the bounded handoff itself.
function Write-OrchHandoffSnapshot {
    param([string] $OutDir, [ValidateSet('request', 'rules')][string] $Kind, [string] $Text)
    $root = Resolve-OrchHandoffOutDir $OutDir
    $snapDir = Join-Path $root 'snapshots'
    if (-not (Test-OrchHandoffNoReparse $snapDir)) { Throw-Orch 4 'handoff: snapshot directory traverses a reparse point' }
    if (-not [IO.Directory]::Exists($snapDir)) { $null = [IO.Directory]::CreateDirectory($snapDir) }
    if (-not [IO.Directory]::Exists($snapDir) -or -not (Test-OrchHandoffNoReparse $snapDir)) {
        Throw-Orch 4 'handoff: snapshot directory could not be created safely'
    }
    $bytes = Get-OrchHandoffUtf8Bytes ([string]$Text)
    $sha = Get-OrchHandoffSha256 $bytes
    $name = ([string]$Kind) + '-' + $sha + '.txt'
    $target = Join-Path $snapDir $name
    if (-not (Test-OrchHandoffUnderRoot $root $target)) { Throw-Orch 4 'handoff: snapshot path escaped OutDir' }
    if (-not (Test-OrchHandoffNoReparse $target)) { Throw-Orch 4 'handoff: snapshot path traverses a reparse point' }
    if ([IO.File]::Exists($target)) {
        $existing = [IO.File]::ReadAllBytes($target)
        if ($existing.Length -ne $bytes.Length -or (Get-OrchHandoffSha256 $existing) -ne $sha) {
            Throw-Orch 4 ('handoff: refusing to replace immutable snapshot with different bytes: ' + $target)
        }
        return [pscustomobject]@{ Path = $target; Sha256 = $sha; Bytes = [long]$bytes.Length; Kind = [string]$Kind; Reused = $true }
    }
    $stream = $null
    try {
        $stream = New-Object IO.FileStream($target, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        if ($bytes.Length -gt 0) { $stream.Write($bytes, 0, $bytes.Length) }
        $stream.Flush($true)
    } catch [IO.IOException] {
        # A concurrent writer may have won CreateNew. It is safe only if bytes match.
        if (-not [IO.File]::Exists($target)) { throw }
        $existing = [IO.File]::ReadAllBytes($target)
        if ($existing.Length -ne $bytes.Length -or (Get-OrchHandoffSha256 $existing) -ne $sha) {
            Throw-Orch 4 ('handoff: refusing to replace immutable snapshot with different bytes: ' + $target)
        }
        return [pscustomobject]@{ Path = $target; Sha256 = $sha; Bytes = [long]$bytes.Length; Kind = [string]$Kind; Reused = $true }
    } finally { if ($null -ne $stream) { $stream.Dispose() } }
    $readBack = [IO.File]::ReadAllBytes($target)
    if ($readBack.Length -ne $bytes.Length -or (Get-OrchHandoffSha256 $readBack) -ne $sha) {
        Throw-Orch 4 ('handoff: snapshot read-back did not match: ' + $target)
    }
    return [pscustomobject]@{ Path = $target; Sha256 = $sha; Bytes = [long]$bytes.Length; Kind = [string]$Kind; Reused = $false }
}
