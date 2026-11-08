# OrchChatPost.ps1 - post approved images with a caption into a thread as a sub-chat.
# Windows PowerShell 5.1 only. The page renders media[].caption under each image.
# shortcut: `orch chat post` is this command, so a thread literally named "post" is unreachable that way.

if (-not (Test-Path function:Save-OrchChatMediaPath)) { . (Join-Path $PSScriptRoot 'OrchChatMedia.ps1') }
if (-not (Test-Path function:Add-OrchThreadMessage)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:ConvertTo-OrchThreadOptions)) { . (Join-Path $PSScriptRoot 'OrchThreadCommands.ps1') }

function Get-OrchChatPostImageList {
    param([hashtable] $Options)
    $list = @()
    if (-not $Options.ContainsKey('image')) { return @($list) }
    foreach ($raw in ([string]$Options['image'] -split ',')) {
        $path = ([string]$raw).Trim()
        if (-not [string]::IsNullOrWhiteSpace($path)) { $list += $path }
    }
    return @($list)
}

function Get-OrchChatPostImages {
    param([hashtable] $Options)
    $images = @(Get-OrchChatPostImageList $Options)
    if ($images.Count -eq 0) { Throw-Orch 3 'chat post: -Image is required' }
    if ($images.Count -gt $script:OrchChatMediaMaxPerMessage) {
        Throw-Orch 3 ('chat post: at most ' + $script:OrchChatMediaMaxPerMessage + ' images')
    }
    return @($images)
}

function Get-OrchChatPostCaption {
    param([hashtable] $Options)
    $caption = ''
    if ($Options.ContainsKey('caption')) { $caption = ([string]$Options['caption']).Trim() }
    if ([string]::IsNullOrWhiteSpace($caption)) { Throw-Orch 3 'chat post: -Caption is required' }
    if ($caption.Length -gt $script:OrchChatMediaCaptionMax) {
        Throw-Orch 3 ('chat post: -Caption is limited to ' + $script:OrchChatMediaCaptionMax + ' characters')
    }
    if ($caption -match '[\x00-\x1f\x7f]') {
        Throw-Orch 3 'chat post: -Caption must not contain control characters'
    }
    return $caption
}

function Get-OrchChatPostFrom {
    param([hashtable] $Options)
    if (-not $Options.ContainsKey('from')) { return '' }
    $from = ([string]$Options['from']).Trim()
    if ([string]::IsNullOrWhiteSpace($from)) { return '' }
    if ($from.Length -gt 80 -or $from -notmatch '^[A-Za-z0-9 ._-]+$') {
        Throw-Orch 3 'chat post: -From must be 1..80 characters of [A-Za-z0-9 ._-]'
    }
    return $from
}

# Every image is checked before the message is appended; a refused image names only
# its leaf, never an unapproved full path.
function Save-OrchChatPostMedia {
    param([string] $Root, [string[]] $Images, [string] $Caption)
    $items = @()
    $refused = $false
    $firstName = ''
    foreach ($path in @($Images)) {
        $name = ''
        try { $name = [IO.Path]::GetFileName([string]$path) } catch { $name = '' }
        if ([string]::IsNullOrWhiteSpace($name)) { $name = '(unnamed)' }
        $item = Save-OrchChatMediaPath -Root $Root -Path $path -Alt $name -Caption $Caption `
            -Source 'post' -SourceKind 'assistant-artifact'
        if ($null -eq $item -or [bool]$item.placeholder) {
            if (-not $refused) { $firstName = $name }
            $refused = $true
            continue
        }
        $items += ,$item
    }
    if ($refused) { Throw-Orch 3 ('chat post: image refused: ' + $firstName) }
    return @($items)
}

function Get-OrchChatPostGenMs {
    param([hashtable] $Options)
    if (-not $Options.ContainsKey('genms')) { return $null }
    $value = [string]$Options['genms']
    if ($value -notmatch '^[0-9]{1,9}$') {
        Throw-Orch 3 'chat post: -GenMs must be a non-negative integer (milliseconds)'
    }
    return [int]$value
}

function Get-OrchChatPostSourceId {
    param([string] $Thread, [string[]] $MediaIds, [string] $Caption, $GenMs = $null)
    $material = $Thread + "`n" + ($MediaIds -join ',') + "`n" + $Caption
    if ($null -ne $GenMs) { $material += "`n" + ([string]$GenMs) }
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($material)) }
    finally { $sha.Dispose() }
    return ('post:' + ([BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant())
}

function Invoke-OrchChatPostCommand {
    param([string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchThreadOptions $Tokens
    $opts = $parsed.Options
    if ($opts.ContainsKey('help')) {
        return (New-OrchOutput 'usage: orch chat post -Thread <name> -Image <path>[,<path>...] -Caption <text> [-From <chat name>] [-GenMs <ms>]' ([ordered]@{ help = $true }))
    }
    $thread = 'grandplan'
    if ($opts.ContainsKey('thread') -and -not [string]::IsNullOrWhiteSpace([string]$opts['thread'])) {
        $thread = ([string]$opts['thread']).Trim()
    }
    Assert-OrchThreadName $thread | Out-Null
    $images = @(Get-OrchChatPostImages $opts)
    $caption = Get-OrchChatPostCaption $opts
    $genMs = Get-OrchChatPostGenMs $opts
    $from = Get-OrchChatPostFrom $opts
    $items = @(Save-OrchChatPostMedia -Root $Root -Images $images -Caption $caption)
    $ids = @()
    foreach ($item in @($items)) { $ids += [string]$item.id }
    $sourceId = Get-OrchChatPostSourceId -Thread $thread -MediaIds $ids -Caption $caption -GenMs $genMs
    $text = 'Posted image'
    if (-not [string]::IsNullOrWhiteSpace($from)) { $text = 'Posted by ' + $from }
    $extra = @{ media = @($items); role = 'subchat'; poster = $from }
    if ($null -ne $genMs) { $extra['genMs'] = [int]$genMs }
    $result = Add-OrchThreadMessage -Root $Root -Name $thread -From 'claude' -Route 'post' `
        -Status 'done' -SourceId $sourceId -Text $text -Extra $extra
    $id = [string]$result.Message.id
    $state = 'posted'
    if (-not [bool]$result.Added) { $state = 'already-posted' }
    $line = $thread + ' ' + $state + ' id=' + $id + ' images=' + $items.Count
    $data = [ordered]@{ thread = $thread; id = $id; added = [bool]$result.Added; media = $items.Count }
    if ($null -ne $genMs) { $data['genMs'] = [int]$genMs }
    return (New-OrchOutput $line $data)
}
