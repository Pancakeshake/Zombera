# OrchChatUploads.ps1 - bounded user image uploads and opaque-id resolution.
# Request data is never treated as a path; only registered media IDs resolve to files.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Save-OrchChatMediaBytes)) { . (Join-Path $PSScriptRoot 'OrchChatMedia.ps1') }

$script:OrchChatUploadMaxRequestBytes = 6 * 1024 * 1024
$script:OrchChatUploadMaxImages = 4
$script:OrchChatUploadMimeExtensions = @{
    'image/png' = 'png'; 'image/jpeg' = 'jpg'; 'image/webp' = 'webp'; 'image/gif' = 'gif'
}

function Read-OrchChatUploadRequestBody {
    param($Context)
    $request = $Context.Request
    if ([string]$request.ContentType -notmatch '(?i)^application/json(?:\s*;|$)') {
        throw [System.IO.InvalidDataException]::new('upload content type must be application/json')
    }
    $length = [long]$request.ContentLength64
    if ($length -gt $script:OrchChatUploadMaxRequestBytes) {
        throw [System.IO.InvalidDataException]::new('upload request is too large')
    }
    $stream = $request.InputStream
    $buffer = New-Object byte[] 16384
    $memory = New-Object IO.MemoryStream
    try {
        while ($true) {
            $remaining = [int]($script:OrchChatUploadMaxRequestBytes + 1 - $memory.Length)
            if ($remaining -le 0) { throw [System.IO.InvalidDataException]::new('upload request is too large') }
            $read = $stream.Read($buffer, 0, [Math]::Min($buffer.Length, $remaining))
            if ($read -le 0) { break }
            $memory.Write($buffer, 0, $read)
        }
        if ($memory.Length -gt $script:OrchChatUploadMaxRequestBytes) {
            throw [System.IO.InvalidDataException]::new('upload request is too large')
        }
        if ($length -ge 0 -and $memory.Length -ne $length) {
            throw [System.IO.InvalidDataException]::new('upload request length mismatch')
        }
        $encoding = New-Object Text.UTF8Encoding($false, $true)
        $json = $encoding.GetString($memory.ToArray())
    } finally { $memory.Dispose() }
    try { return (ConvertFrom-Json -InputObject $json -ErrorAction Stop) }
    catch { throw [System.IO.InvalidDataException]::new('upload JSON is invalid') }
}

function Get-OrchChatUploadSafeName {
    param([string] $Name)
    $text = ([string]$Name).Replace('\', '/')
    $base = @($text.Split('/') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Last 1)
    if ($base.Count -eq 0) { return 'image' }
    $safe = [regex]::Replace([string]$base[0], '[^A-Za-z0-9._ -]', '_').Trim(' ', '.')
    if ([string]::IsNullOrWhiteSpace($safe) -or $safe -in @('.', '..')) { $safe = 'image' }
    if ($safe.Length -gt 120) { $safe = $safe.Substring(0, 120) }
    return $safe
}

function Test-OrchChatUploadTargetsSafe {
    param([string] $Root, [string] $Id, [string] $Ext)
    $rootDir = Get-OrchChatMediaRoot $Root
    $blobDir = Get-OrchChatMediaBlobDir $Root
    $metaDir = Get-OrchChatMediaMetaDir $Root
    foreach ($dir in @($rootDir, $blobDir, $metaDir)) {
        if (-not (Test-OrchChatMediaSafeDirectory $dir $Root)) { return $false }
    }
    $targets = @(
        @{ Path = (Get-OrchChatMediaBlobPath $Root $Id $Ext); Parent = $blobDir },
        @{ Path = (Get-OrchChatMediaMetaPath $Root $Id); Parent = $metaDir }
    )
    foreach ($target in $targets) {
        if ([IO.File]::Exists([string]$target.Path) -and
            (-not (Test-OrchChatMediaRealPath ([string]$target.Path) ([string]$target.Parent)) -or
             -not (Test-OrchChatMediaRealPath ([string]$target.Path) $Root))) { return $false }
    }
    return $true
}

function Add-OrchChatUpload {
    param([string] $Root, $Body)
    if ($null -eq $Body -or $null -eq $Body.PSObject.Properties['name'] -or
        $null -eq $Body.PSObject.Properties['mime'] -or $null -eq $Body.PSObject.Properties['data']) {
        throw [System.IO.InvalidDataException]::new('upload requires name, mime and data')
    }
    $mime = ([string]$Body.mime).Trim().ToLowerInvariant()
    if (-not $script:OrchChatUploadMimeExtensions.ContainsKey($mime)) {
        throw [System.IO.InvalidDataException]::new('upload MIME must be PNG, JPEG, WebP or GIF')
    }
    $encoded = [string]$Body.data
    $maxBase64Chars = [int](4 * [Math]::Ceiling($script:OrchChatMediaMaxBytes / 3.0))
    if ([string]::IsNullOrWhiteSpace($encoded) -or $encoded.Length -gt $maxBase64Chars -or
        $encoded -notmatch '^(?:[A-Za-z0-9+/]{4})*(?:[A-Za-z0-9+/]{2}==|[A-Za-z0-9+/]{3}=)?$') {
        throw [System.IO.InvalidDataException]::new('upload data must be bounded base64')
    }
    try { $bytes = [Convert]::FromBase64String($encoded) }
    catch { throw [System.IO.InvalidDataException]::new('upload data is invalid base64') }
    if ($bytes.Length -le 0 -or $bytes.Length -gt $script:OrchChatMediaMaxBytes) {
        throw [System.IO.InvalidDataException]::new('decoded image must be 1 byte to 4 MiB')
    }
    $magic = Get-OrchChatMediaMagic $bytes
    if ($null -eq $magic -or [string]$magic.Mime -cne $mime) {
        throw [System.IO.InvalidDataException]::new('upload MIME does not match image signature')
    }
    $alt = Get-OrchChatUploadSafeName ([string]$Body.name)
    $nameExt = [IO.Path]::GetExtension($alt).TrimStart('.').ToLowerInvariant()
    if ($nameExt -eq 'jpeg') { $nameExt = 'jpg' }
    if (-not [string]::IsNullOrWhiteSpace($nameExt) -and
        ($nameExt -notin @('png', 'jpg', 'webp', 'gif') -or $nameExt -cne [string]$magic.Ext)) {
        throw [System.IO.InvalidDataException]::new('upload filename extension does not match image signature')
    }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $hash = ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
    if (-not (Test-OrchChatUploadTargetsSafe -Root $Root -Id $hash -Ext ([string]$magic.Ext))) {
        throw [System.IO.IOException]::new('image target is not a safe registered media path')
    }
    $media = Save-OrchChatMediaBytes -Root $Root -Bytes $bytes -Alt $alt -Caption '' -Source 'user-upload' -SourceKind 'user-upload'
    if ($media.placeholder -or -not (Test-OrchChatMediaId ([string]$media.id))) {
        throw [System.IO.IOException]::new('image could not be safely staged')
    }
    return [ordered]@{
        ok = $true
        media = [ordered]@{
            id = [string]$media.id; kind = 'image'; mime = [string]$media.mime
            bytes = [long]$media.bytes; alt = [string]$media.alt; caption = ''; source = 'user-upload'
        }
    }
}

function Invoke-OrchChatUploadRequest {
    param($Context, [string] $Root)
    try {
        $body = Read-OrchChatUploadRequestBody $Context
        $result = Add-OrchChatUpload -Root $Root -Body $body
        return [pscustomobject]@{ Code = 200; Body = $result }
    } catch [System.IO.InvalidDataException] {
        $status = 400
        if ($_.Exception.Message -match 'too large') { $status = 413 }
        return [pscustomobject]@{ Code = $status; Body = [ordered]@{ ok = $false; error = $_.Exception.Message } }
    } catch {
        return [pscustomobject]@{ Code = 500; Body = [ordered]@{ ok = $false; error = 'upload failed safely' } }
    }
}

function Resolve-OrchChatUploadIds {
    param([string] $Root, [string[]] $Ids)
    $idsList = @($Ids)
    if ($idsList.Count -gt $script:OrchChatUploadMaxImages) { Throw-Orch 3 'chat-send: at most four images are allowed' }
    $resolved = New-Object 'System.Collections.Generic.List[object]'
    foreach ($id in $idsList) {
        if (-not (Test-OrchChatMediaId ([string]$id))) { Throw-Orch 3 'chat-send: invalid image id' }
        $meta = Get-OrchChatMediaMeta -Root $Root -Id ([string]$id)
        if ($null -eq $meta -or [string]$meta.source -cne 'user-upload' -or [string]$meta.sourceKind -cne 'user-upload') {
            Throw-Orch 3 'chat-send: image is not a registered upload'
        }
        $mime = [string]$meta.mime
        $ext = [string]$meta.ext
        if (-not $script:OrchChatUploadMimeExtensions.ContainsKey($mime) -or $script:OrchChatUploadMimeExtensions[$mime] -cne $ext) {
            Throw-Orch 3 'chat-send: registered image metadata is invalid'
        }
        $blob = Get-OrchChatMediaBlobPath -Root $Root -Id ([string]$id) -Ext $ext
        if (-not (Test-OrchChatMediaRealPath $blob (Get-OrchChatMediaBlobDir $Root)) -or
            -not (Test-OrchChatMediaRealPath $blob $Root)) {
            Throw-Orch 3 'chat-send: image is unavailable'
        }
        $read = Read-OrchChatMediaBlob -Root $Root -Id ([string]$id)
        if (-not $read.ok -or [long]$read.length -ne [long]$meta.bytes) { Throw-Orch 3 'chat-send: image is unavailable' }
        $public = [ordered]@{
            id = [string]$id; kind = 'image'; mime = $mime; bytes = [long]$meta.bytes
            alt = [string]$meta.alt; caption = [string]$meta.caption; source = 'user-upload'
        }
        $resolved.Add([pscustomobject]@{
            id = [string]$id; mime = $mime; bytes = [long]$meta.bytes
            path = $blob; alt = [string]$meta.alt; source = 'user-upload'; public = [pscustomobject]$public
        })
    }
    return @($resolved.ToArray())
}
