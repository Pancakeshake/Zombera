# OrchServeGzip.ps1 - gzip compression and strong ETag/304 helpers for OrchServeHttp.ps1.
# Windows PowerShell 5.1 only. Keeps OrchServeHttp.ps1 strictly under 500 lines.

function Get-OrchServeFileEtag {
    param([string] $Path, [string] $Salt = '')
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return '' }
    try {
        $fi = New-Object IO.FileInfo($Path)
        $raw = $fi.LastWriteTimeUtc.Ticks.ToString([Globalization.CultureInfo]::InvariantCulture) + ':' +
            $fi.Length.ToString([Globalization.CultureInfo]::InvariantCulture)
        if (-not [string]::IsNullOrWhiteSpace($Salt)) { $raw += ':' + $Salt }
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            $hash = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($raw)))).Replace('-', '').ToLowerInvariant().Substring(0, 16)
            return ('"' + $hash + '"')
        } finally { $sha.Dispose() }
    } catch { return '' }
}

function Test-OrchServeNotModified {
    param($Context, [string] $ETag)
    if ([string]::IsNullOrWhiteSpace($ETag)) { return $false }
    $inm = [string]$Context.Request.Headers['If-None-Match']
    if ([string]::IsNullOrWhiteSpace($inm)) { return $false }
    foreach ($part in ($inm -split ',')) {
        $t = $part.Trim()
        if ($t -ceq $ETag -or $t -ceq ('W/' + $ETag)) {
            $res = $Context.Response
            $res.StatusCode = 304
            $res.Headers['ETag'] = $ETag
            $res.Headers['Cache-Control'] = 'no-cache'
            $res.ContentLength64 = 0
            return $true
        }
    }
    return $false
}

function ConvertTo-OrchServeGzipBytes {
    param([byte[]] $Bytes)
    $ms = New-Object IO.MemoryStream
    try {
        $gz = New-Object IO.Compression.GZipStream($ms, [IO.Compression.CompressionLevel]::Fastest, $true)
        try { $gz.Write($Bytes, 0, $Bytes.Length) } finally { $gz.Dispose() }
        return $ms.ToArray()
    } finally { $ms.Dispose() }
}

function Write-OrchServeCompressedBytes {
    param($Context, [int] $Code, [byte[]] $Bytes, [string] $ContentType, [string] $ETag = '')
    $res = $Context.Response
    $res.StatusCode = $Code
    $res.ContentType = $ContentType
    if (-not [string]::IsNullOrWhiteSpace($ETag)) {
        $res.Headers['ETag'] = $ETag
        $res.Headers['Cache-Control'] = 'no-cache'
    } else {
        $res.Headers['Cache-Control'] = 'no-store'
    }
    $payload = $Bytes
    $accept = [string]$Context.Request.Headers['Accept-Encoding']
    if ($null -ne $Bytes -and $Bytes.Length -ge 1024 -and $accept -match '\bgzip\b') {
        try {
            $gz = ConvertTo-OrchServeGzipBytes $Bytes
            if ($gz.Length -gt 0 -and $gz.Length -lt $Bytes.Length) {
                $payload = $gz
                $res.Headers['Content-Encoding'] = 'gzip'
                $res.Headers['Vary'] = 'Accept-Encoding'
            }
        } catch { $payload = $Bytes }
    }
    $res.ContentLength64 = $payload.Length
    if ($payload.Length -gt 0) { $res.OutputStream.Write($payload, 0, $payload.Length) }
}
