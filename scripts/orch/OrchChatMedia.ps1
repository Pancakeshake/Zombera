# OrchChatMedia.ps1 - bounded, content-addressed chat images.
# Reader -> metadata cache -> message/feed/API -> HTML. Bytes are staged once under the
# state root and served by opaque content hash; no request path is ever used as a file path.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStoreWrite.ps1') }
if (-not (Test-Path function:Get-OrchLiveRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }

$script:OrchChatMediaMaxBytes = [long](4 * 1024 * 1024)
$script:OrchChatMediaMaxEncoded = [long](8 * 1024 * 1024)
$script:OrchChatMediaMaxPerMessage = 4
$script:OrchChatMediaAltMax = 200
$script:OrchChatMediaCaptionMax = 300
$script:OrchChatMediaMime = [ordered]@{
    'image/png' = 'png'; 'image/jpeg' = 'jpg'; 'image/webp' = 'webp'; 'image/gif' = 'gif'
}
$script:OrchChatMediaExtMime = @{ png = 'image/png'; jpg = 'image/jpeg'; webp = 'image/webp'; gif = 'image/gif' }

function Get-OrchChatMediaIdPattern { return '^[a-f0-9]{64}$' }

function Test-OrchChatMediaId {
    param([string] $Id)
    return (-not [string]::IsNullOrWhiteSpace($Id) -and $Id -cmatch (Get-OrchChatMediaIdPattern))
}

function Get-OrchChatMediaRoot {
    param([string] $Root)
    return (Join-Path $Root 'media\chat')
}

function Get-OrchChatMediaBlobDir {
    param([string] $Root)
    return (Join-Path (Get-OrchChatMediaRoot $Root) 'blobs')
}

function Get-OrchChatMediaMetaDir {
    param([string] $Root)
    return (Join-Path (Get-OrchChatMediaRoot $Root) 'meta')
}

function Get-OrchChatMediaBlobPath {
    param([string] $Root, [string] $Id, [string] $Ext)
    return (Join-Path (Get-OrchChatMediaBlobDir $Root) ($Id + '.' + $Ext))
}

function Get-OrchChatMediaMetaPath {
    param([string] $Root, [string] $Id)
    return (Join-Path (Get-OrchChatMediaMetaDir $Root) ($Id + '.json'))
}

function ConvertTo-OrchChatMediaText {
    param([string] $Text, [int] $Max)
    $t = [regex]::Replace([string]$Text, '[\x00-\x1f\x7f]', ' ')
    $t = ([regex]::Replace($t, '\s+', ' ')).Trim()
    if ($t.Length -gt $Max) { $t = $t.Substring(0, $Max).TrimEnd() }
    return $t
}

# Reads the signature, never the claimed extension: SVG/HTML/script is not an image here.
function Get-OrchChatMediaMagic {
    param([byte[]] $Bytes)
    if ($null -eq $Bytes -or $Bytes.Length -lt 12) { return $null }
    if ($Bytes[0] -eq 0x89 -and $Bytes[1] -eq 0x50 -and $Bytes[2] -eq 0x4E -and $Bytes[3] -eq 0x47 -and
        $Bytes[4] -eq 0x0D -and $Bytes[5] -eq 0x0A -and $Bytes[6] -eq 0x1A -and $Bytes[7] -eq 0x0A) {
        return [pscustomobject]@{ Mime = 'image/png'; Ext = 'png' }
    }
    if ($Bytes[0] -eq 0xFF -and $Bytes[1] -eq 0xD8 -and $Bytes[2] -eq 0xFF) {
        return [pscustomobject]@{ Mime = 'image/jpeg'; Ext = 'jpg' }
    }
    $head = [Text.Encoding]::ASCII.GetString($Bytes, 0, [Math]::Min(12, $Bytes.Length))
    if ($head.StartsWith('GIF87a') -or $head.StartsWith('GIF89a')) {
        return [pscustomobject]@{ Mime = 'image/gif'; Ext = 'gif' }
    }
    if ($head.StartsWith('RIFF') -and $Bytes.Length -ge 16 -and
        [Text.Encoding]::ASCII.GetString($Bytes, 8, 4) -eq 'WEBP') {
        return [pscustomobject]@{ Mime = 'image/webp'; Ext = 'webp' }
    }
    return $null
}

function Test-OrchChatMediaUnderRoot {
    param([string] $Path, [string] $Root)
    if ([string]::IsNullOrWhiteSpace($Path) -or [string]::IsNullOrWhiteSpace($Root)) { return $false }
    try {
        $full = [IO.Path]::GetFullPath($Path)
        $base = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
        if ($full.Equals($base, [StringComparison]::OrdinalIgnoreCase)) { return $true }
        return $full.StartsWith($base + '\', [StringComparison]::OrdinalIgnoreCase)
    } catch { return $false }
}

# A file is inside an approved root only when neither it nor any ancestor up to that root
# is a reparse point. This rejects a junction/symlink escape without trusting the string.
function Test-OrchChatMediaRealPath {
    param([string] $Path, [string] $Root)
    if (-not (Test-OrchChatMediaUnderRoot $Path $Root)) { return $false }
    try {
        $full = [IO.Path]::GetFullPath($Path)
        # The leaf itself must not be a reparse point. The earlier version only checked
        # ancestors, so an approved-root .png symlink could still be followed by ReadAllBytes.
        $forced = $env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH
        if (-not [string]::IsNullOrWhiteSpace($forced) -and (Test-OrchUnderTestState $forced)) {
            try { if ([IO.Path]::GetFullPath($forced).Equals($full, [StringComparison]::OrdinalIgnoreCase)) { return $false } } catch { }
        }
        $leafAttr = [IO.File]::GetAttributes($full)
        if (($leafAttr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
        $base = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
        $dir = [IO.Path]::GetDirectoryName($full)
        $guard = 0
        while ($dir -and $guard -lt 64) {
            if (-not [string]::IsNullOrWhiteSpace($forced) -and (Test-OrchUnderTestState $forced)) {
                try { if ([IO.Path]::GetFullPath($forced).Equals($dir, [StringComparison]::OrdinalIgnoreCase)) { return $false } } catch { }
            }
            $attr = [IO.File]::GetAttributes($dir)
            if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
            if ($dir.Equals($base, [StringComparison]::OrdinalIgnoreCase)) { return $true }
            if (-not $dir.StartsWith($base + '\', [StringComparison]::OrdinalIgnoreCase)) { return $false }
            $dir = [IO.Path]::GetDirectoryName($dir)
            $guard++
        }
        return $false
    } catch { return $false }
}

# Staging must not follow a redirected media directory. Existing ancestors up to the
# trusted state root are checked before any create/write.
function Test-OrchChatMediaSafeDirectory {
    param([string] $Path, [string] $Root)
    if (-not (Test-OrchChatMediaUnderRoot $Path $Root)) { return $false }
    try {
        $base = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
        $dir = [IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
        $guard = 0
        while ($dir -and $guard -lt 64) {
            $forced = $env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH
            if (-not [string]::IsNullOrWhiteSpace($forced) -and (Test-OrchUnderTestState $forced)) {
                try { if ([IO.Path]::GetFullPath($forced).Equals($dir, [StringComparison]::OrdinalIgnoreCase)) { return $false } } catch { }
            }
            if ([IO.Directory]::Exists($dir)) {
                $attr = [IO.File]::GetAttributes($dir)
                if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
            }
            if ($dir.Equals($base, [StringComparison]::OrdinalIgnoreCase)) { return $true }
            if (-not $dir.StartsWith($base + '\', [StringComparison]::OrdinalIgnoreCase)) { return $false }
            $dir = [IO.Path]::GetDirectoryName($dir)
            $guard++
        }
        return $false
    } catch { return $false }
}

# Approved project/lab artifact roots, plus the caller's explicit user-attachment flag.
function Test-OrchChatMediaApprovedPath {
    param([string] $Path, [string] $Root, [string] $BaseDir = '', [switch] $UserAttachment)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $null }
    $candidate = [string]$Path
    if ($candidate.StartsWith('file:', [StringComparison]::OrdinalIgnoreCase)) { return $null }
    if ($candidate -match '^(?i)(https?|data|ftp|javascript):') { return $null }
    try {
        if (-not [IO.Path]::IsPathRooted($candidate)) {
            if ([string]::IsNullOrWhiteSpace($BaseDir)) { return $null }
            $candidate = Join-Path $BaseDir $candidate
        }
        $full = [IO.Path]::GetFullPath($candidate)
    } catch { return $null }
    $name = [IO.Path]::GetFileName($full)
    if ($name -match '(?i)^(auth|secret|secrets|credential|credentials|token|tokens|config|\.env|id_rsa|cookies|login data)') { return $null }
    $ext = [IO.Path]::GetExtension($full).TrimStart('.').ToLowerInvariant()
    if ($ext -notin @('png', 'jpg', 'jpeg', 'webp', 'gif')) { return $null }
    # A path inside the trusted state root must be proven against that root before any
    # derived media/chat root is considered; a junction at <StateRoot>\media cannot pass.
    if (Test-OrchChatMediaUnderRoot $full $Root) {
        if (-not (Test-OrchChatMediaRealPath $full $Root)) { return $null }
    }
    $roots = @()
    $roots += (Get-OrchChatMediaRoot $Root)
    $roots += $Root
    $repo = if (Test-Path function:Get-OrchLiveRepoRoot) { Get-OrchLiveRepoRoot } else { 'A:\Zombera' }
    if (-not [string]::IsNullOrWhiteSpace($repo)) { $roots += (Join-Path $repo 'artifacts') }
    foreach ($r in @($roots | Select-Object -Unique)) {
        if (Test-OrchChatMediaRealPath $full $r) { return $full }
    }
    # A lab artifact root is exactly A:\ZomberaTemp\<lab>\artifacts, not all of Temp.
    if ($full -match '(?i)^A:\\ZomberaTemp\\[^\\]+\\artifacts(\\|$)') {
        $labRoot = [regex]::Match($full, '(?i)^(A:\\ZomberaTemp\\[^\\]+\\artifacts)').Groups[1].Value
        if (Test-OrchChatMediaRealPath $full $labRoot) { return $full }
    }
    if ($UserAttachment -and (Test-OrchChatMediaUnderRoot $full 'A:\ZomberaTemp')) {
        # Exact user attachment outside an artifact root is still bounded to the machine's
        # lab root; the content must pass the image signature check below.
        if (Test-OrchChatMediaRealPath $full 'A:\ZomberaTemp') { return $full }
    }
    return $null
}

function New-OrchChatMediaPlaceholder {
    param([string] $Reason, [string] $Alt = '', [long] $Bytes = 0, [string] $Mime = '')
    return [ordered]@{
        id = ''; kind = 'image'; placeholder = $true; reason = [string]$Reason
        mime = [string]$Mime; bytes = [long]$Bytes; alt = (ConvertTo-OrchChatMediaText $Alt $script:OrchChatMediaAltMax)
        caption = ''; source = ''
    }
}

function Save-OrchChatMediaBytes {
    param([string] $Root, [byte[]] $Bytes, [string] $Alt = '', [string] $Caption = '',
        [string] $Source = 'codex', [string] $SourceKind = 'attachment')
    if ($null -eq $Bytes -or $Bytes.Length -eq 0) { return (New-OrchChatMediaPlaceholder 'empty' $Alt 0 '') }
    if ($Bytes.Length -gt $script:OrchChatMediaMaxBytes) {
        return (New-OrchChatMediaPlaceholder 'oversize' $Alt $Bytes.Length '')
    }
    $magic = Get-OrchChatMediaMagic $Bytes
    if ($null -eq $magic) { return (New-OrchChatMediaPlaceholder 'unsupported' $Alt $Bytes.Length '') }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = ([BitConverter]::ToString($sha.ComputeHash($Bytes))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
    try {
        $blobDir = Get-OrchChatMediaBlobDir $Root
        $metaDir = Get-OrchChatMediaMetaDir $Root
        foreach ($dirToCheck in @((Get-OrchChatMediaRoot $Root), $blobDir, $metaDir)) {
            if (-not (Test-OrchChatMediaSafeDirectory $dirToCheck $Root)) {
                return (New-OrchChatMediaPlaceholder 'stage-blocked' $Alt $Bytes.Length $magic.Mime)
            }
        }
        if (-not [IO.Directory]::Exists($blobDir)) { $null = [IO.Directory]::CreateDirectory($blobDir) }
        if (-not [IO.Directory]::Exists($metaDir)) { $null = [IO.Directory]::CreateDirectory($metaDir) }
        $blob = Get-OrchChatMediaBlobPath $Root $hash $magic.Ext
        if (-not [IO.File]::Exists($blob)) { [IO.File]::WriteAllBytes($blob, $Bytes) }
        $meta = [ordered]@{
            id = $hash; mime = $magic.Mime; ext = $magic.Ext; bytes = [long]$Bytes.Length
            alt = (ConvertTo-OrchChatMediaText $Alt $script:OrchChatMediaAltMax)
            caption = (ConvertTo-OrchChatMediaText $Caption $script:OrchChatMediaCaptionMax)
            source = (ConvertTo-OrchChatMediaText $Source 40)
            sourceKind = (ConvertTo-OrchChatMediaText $SourceKind 40)
            stagedUtc = (Get-OrchUtc)
        }
        Write-OrchTextAtomic -Path (Get-OrchChatMediaMetaPath $Root $hash) -Text ((ConvertTo-Json -InputObject $meta -Compress -Depth 6) + "`n")
        return [ordered]@{
            id = $hash; kind = 'image'; placeholder = $false; reason = ''
            mime = $magic.Mime; bytes = [long]$Bytes.Length; alt = $meta.alt; caption = $meta.caption
            source = $meta.source; sourceKind = $meta.sourceKind
        }
    } catch {
        return (New-OrchChatMediaPlaceholder 'stage-failed' $Alt $Bytes.Length $magic.Mime)
    }
}

function Save-OrchChatMediaPath {
    param([string] $Root, [string] $Path, [string] $BaseDir = '', [string] $Alt = '',
        [string] $Caption = '', [string] $Source = 'codex', [string] $SourceKind = 'attachment',
        [switch] $UserAttachment)
    $full = Test-OrchChatMediaApprovedPath -Path $Path -Root $Root -BaseDir $BaseDir -UserAttachment:$UserAttachment
    if ([string]::IsNullOrWhiteSpace($full)) { return $null }
    try {
        $info = [IO.FileInfo]$full
        if (-not $info.Exists) { return $null }
        if ([long]$info.Length -gt $script:OrchChatMediaMaxBytes) {
            return (New-OrchChatMediaPlaceholder 'oversize' $Alt $info.Length '')
        }
        $bytes = [IO.File]::ReadAllBytes($full)
    } catch { return $null }
    return (Save-OrchChatMediaBytes -Root $Root -Bytes $bytes -Alt $Alt -Caption $Caption -Source $Source -SourceKind $SourceKind)
}

function Save-OrchChatMediaDataUrl {
    param([string] $Root, [string] $Url, [string] $Alt = '', [string] $Caption = '',
        [string] $Source = 'codex', [string] $SourceKind = 'attachment')
    if ([string]::IsNullOrWhiteSpace($Url)) { return $null }
    $m = [regex]::Match([string]$Url, '^(?i)data:(image/(?:png|jpeg|webp|gif));base64,([A-Za-z0-9+/=\s]+)$')
    if (-not $m.Success) {
        if ([string]$Url -match '^(?i)data:image/svg') { return (New-OrchChatMediaPlaceholder 'unsupported' $Alt 0 'image/svg+xml') }
        return $null
    }
    $encoded = $m.Groups[2].Value
    if ($encoded.Length -gt $script:OrchChatMediaMaxEncoded) {
        return (New-OrchChatMediaPlaceholder 'oversize' $Alt 0 $m.Groups[1].Value)
    }
    try { $bytes = [Convert]::FromBase64String(($encoded -replace '\s', '')) } catch { return $null }
    return (Save-OrchChatMediaBytes -Root $Root -Bytes $bytes -Alt $Alt -Caption $Caption -Source $Source -SourceKind $SourceKind)
}

# Structured Codex content parts. Only local paths/data URLs; no network fetch, no SVG.
function Add-OrchChatMediaPart {
    param([string] $Root, $Part, [string] $Role, [string] $BaseDir = '', [string] $Source = 'codex')
    if ($null -eq $Part) { return $null }
    $type = ([string](Get-OrchCodexValue $Part 'type' '')).ToLowerInvariant()
    if ($type -notin @('input_image', 'output_image', 'image', 'local_image', 'image_url')) { return $null }
    $alt = [string](Get-OrchCodexValue $Part 'alt' '')
    if ([string]::IsNullOrWhiteSpace($alt)) { $alt = [string](Get-OrchCodexValue $Part 'caption' '') }
    $caption = [string](Get-OrchCodexValue $Part 'caption' '')
    $url = [string](Get-OrchCodexValue $Part 'image_url' '')
    if ([string]::IsNullOrWhiteSpace($url)) { $url = [string](Get-OrchCodexValue $Part 'url' '') }
    if (-not [string]::IsNullOrWhiteSpace($url)) {
        $user = ($Role -eq 'user')
        $kind = $(if ($user) { 'user-attachment' } else { 'assistant-artifact' })
        if ($url -match '^(?i)data:') { return (Save-OrchChatMediaDataUrl $Root $url $alt $caption $Source $kind) }
        $item = Save-OrchChatMediaPath -Root $Root -Path $url -BaseDir $BaseDir -Alt $alt -Caption $caption -Source $Source -SourceKind $kind -UserAttachment:$user
        if ($null -eq $item) { return (New-OrchChatMediaPlaceholder 'not-approved-or-missing' $alt 0 '') }
        return $item
    }
    $path = [string](Get-OrchCodexValue $Part 'path' '')
    if ([string]::IsNullOrWhiteSpace($path)) { $path = [string](Get-OrchCodexValue $Part 'image_path' '') }
    if ([string]::IsNullOrWhiteSpace($path)) { $path = [string](Get-OrchCodexValue $Part 'local_path' '') }
    if ([string]::IsNullOrWhiteSpace($path)) { return $null }
    $isUser = ($Role -eq 'user')
    $item = Save-OrchChatMediaPath -Root $Root -Path $path -BaseDir $BaseDir -Alt $alt -Caption $caption `
        -Source $Source -SourceKind $(if ($isUser) { 'user-attachment' } else { 'assistant-artifact' }) -UserAttachment:$isUser
    if ($null -eq $item) { return (New-OrchChatMediaPlaceholder 'not-approved-or-missing' $alt 0 '') }
    return $item
}

# Final visible assistant markdown image links, bounded to approved artifact roots. Only
# absolute or cwd-relative local image paths; external URLs are ignored, never fetched.
function Add-OrchChatMediaLinks {
    param([string] $Root, [string] $Text, [string] $Role, [string] $BaseDir = '', [string] $Source = 'codex', [int] $MaxCount = 4)
    $out = @()
    if ([string]::IsNullOrWhiteSpace($Text) -or $MaxCount -le 0) { return @() }
    foreach ($m in [regex]::Matches([string]$Text, '!\[([^\]]{0,200})\]\(([^)\s]{1,500})\)')) {
        if (@($out).Count -ge $MaxCount) { break }
        $alt = $m.Groups[1].Value
        $path = $m.Groups[2].Value
        if ($path -match '^(?i)(https?|data|ftp|javascript):') { continue }
        $isUser = ($Role -eq 'user')
        $item = Save-OrchChatMediaPath -Root $Root -Path $path -BaseDir $BaseDir -Alt $alt -Caption $alt `
            -Source $Source -SourceKind $(if ($isUser) { 'user-attachment' } else { 'assistant-artifact' }) -UserAttachment:$isUser
        if ($null -ne $item) { $out += ,$item }
    }
    return @($out)
}

function Get-OrchChatMediaMeta {
    param([string] $Root, [string] $Id)
    if (-not (Test-OrchChatMediaId $Id)) { return $null }
    $path = Get-OrchChatMediaMetaPath $Root $Id
    if (-not [IO.File]::Exists($path)) { return $null }
    try {
        if ((([IO.File]::GetAttributes($path)) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $null }
        if (-not (Test-OrchChatMediaRealPath $path (Get-OrchChatMediaMetaDir $Root))) { return $null }
        if (-not (Test-OrchChatMediaRealPath $path $Root)) { return $null }
        return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop)
    } catch { return $null }
}

# The only read used by the HTTP image route. The URL id selects a metadata row whose blob
# name is recomputed; it never supplies a path.
function Read-OrchChatMediaBlob {
    param([string] $Root, [string] $Id)
    $result = [pscustomobject]@{ ok = $false; code = 404; error = 'not found'; bytes = $null; mime = ''; length = [long]0 }
    if (-not (Test-OrchChatMediaId $Id)) { return $result }
    $meta = Get-OrchChatMediaMeta $Root $Id
    if ($null -eq $meta) { return $result }
    $mime = [string](Get-OrchCodexValue $meta 'mime' '')
    $ext = [string](Get-OrchCodexValue $meta 'ext' '')
    if (-not $script:OrchChatMediaMime.Contains($mime)) { $result.code = 415; $result.error = 'unsupported media'; return $result }
    if ($ext -notin @('png', 'jpg', 'webp', 'gif')) { $result.code = 415; $result.error = 'unsupported media'; return $result }
    $blob = Get-OrchChatMediaBlobPath $Root $Id $ext
    if (-not (Test-OrchChatMediaRealPath $blob (Get-OrchChatMediaBlobDir $Root))) { $result.code = 404; return $result }
    if (-not (Test-OrchChatMediaRealPath $blob $Root)) { $result.code = 404; return $result }
    try { $info = [IO.FileInfo]$blob } catch { return $result }
    if (-not $info.Exists) { return $result }
    if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { $result.code = 404; return $result }
    $size = [long](Get-OrchCodexValue $meta 'bytes' 0)
    if ($info.Length -ne $size -or $size -le 0 -or $size -gt $script:OrchChatMediaMaxBytes) {
        $result.code = 415; $result.error = 'media size mismatch'; return $result
    }
    try { $bytes = [IO.File]::ReadAllBytes($blob) } catch { $result.code = 500; $result.error = 'media unreadable'; return $result }
    $magic = Get-OrchChatMediaMagic $bytes
    if ($null -eq $magic -or $magic.Mime -ne $mime) {
        $result.code = 415; $result.error = 'media signature mismatch'; return $result
    }
    $result.ok = $true; $result.code = 200; $result.error = ''; $result.bytes = $bytes
    $result.mime = $mime; $result.length = [long]$bytes.Length
    return $result
}
