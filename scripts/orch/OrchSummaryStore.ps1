# OrchSummaryStore.ps1 - the only writer for artifacts\orch\summaries. Windows PowerShell 5.1 only.
# Every summary, cursor and watch heartbeat lives under that one folder.

if (-not (Test-Path function:Get-OrchUtc)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

function Get-OrchSummaryRoot {
    param([string] $Root)
    return [IO.Path]::GetFullPath((Join-Path $Root 'artifacts\orch\summaries'))
}

function ConvertTo-OrchSummarySlug {
    param([string] $Name)
    $text = ([string]$Name).ToLowerInvariant()
    $text = [regex]::Replace($text, '[^a-z0-9]+', '-').Trim('-')
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'chat' }
    if ($text.Length -gt 60) { $text = $text.Substring(0, 60).TrimEnd('-') }
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'chat' }
    return $text
}

function Get-OrchChatSummaryPath {
    param([string] $Root, [string] $Name)
    return (Join-Path (Get-OrchSummaryRoot $Root) ((ConvertTo-OrchSummarySlug $Name) + '.json'))
}

function Test-OrchSummaryUnderRoot {
    param([string] $Root, [string] $Path)
    try {
        $base = (Get-OrchSummaryRoot $Root).TrimEnd('\') + '\'
        $full = [IO.Path]::GetFullPath($Path)
        return $full.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)
    } catch { return $false }
}

function Write-OrchSummaryJson {
    param([string] $Root, [string] $Path, $Object)
    if (-not (Test-OrchSummaryUnderRoot $Root $Path)) { throw "summary: refusing to write outside the summaries folder: $Path" }
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $text = (ConvertTo-Json -InputObject $Object -Depth 20) + "`n"
    Write-OrchTextAtomic -Path $Path -Text $text
}

function Read-OrchChatSummaryRecord {
    param([string] $Root, [string] $Name)
    $path = Get-OrchChatSummaryPath $Root $Name
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
    catch { return $null }
}

function Save-OrchChatSummaryRecord {
    param([string] $Root, [string] $Name, $Record)
    Write-OrchSummaryJson -Root $Root -Path (Get-OrchChatSummaryPath $Root $Name) -Object $Record
}

function Get-OrchChatSummaryMap {
    param([string] $Root)
    $map = @{}
    $dir = Get-OrchSummaryRoot $Root
    if (-not [IO.Directory]::Exists($dir)) { return $map }
    foreach ($file in @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue)) {
        if ($file.Name -in @('watch.json', 'cursors.json')) { continue }
        $record = $null
        try { $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)) -ErrorAction Stop }
        catch { continue }
        if ($null -eq $record) { continue }
        $name = [string]$record.name
        if ([string]::IsNullOrWhiteSpace($name)) { $name = [IO.Path]::GetFileNameWithoutExtension($file.Name) }
        $map[$name] = $record
    }
    return $map
}

function Get-OrchChatSummaryPageMap {
    param([string] $Root)
    $map = @{}
    $all = Get-OrchChatSummaryMap $Root
    foreach ($name in @($all.Keys)) {
        $r = $all[$name]
        $grounded = [bool]$r.grounded
        $map[[string]$name] = [ordered]@{
            name = [string]$r.name; status = [string]$r.status; grounded = $grounded
            summary = $(if ($grounded) { [string]$r.summary } else { '' })
            rejected = @($r.rejected); facts = @($r.facts); sources = @($r.sources)
            model = [string]$r.model; ms = [long]$r.ms; at = [string]$r.at
        }
    }
    return $map
}

function Read-OrchSummaryWatch {
    param([string] $Root)
    $path = Join-Path (Get-OrchSummaryRoot $Root) 'watch.json'
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]@{ pass = 0; chatsDone = 0; rejected = 0; lastError = ''; at = '' } }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
    catch { return [pscustomobject]@{ pass = 0; chatsDone = 0; rejected = 0; lastError = ''; at = '' } }
}

function Write-OrchSummaryWatch {
    param([string] $Root, [int] $Pass, [int] $ChatsDone, [int] $Rejected, [string] $LastError, [string] $At = '')
    if ([string]::IsNullOrWhiteSpace($At)) { $At = Get-OrchUtc }
    $record = [ordered]@{
        pass = $Pass; chatsDone = $ChatsDone; rejected = $Rejected; lastError = $LastError; at = $At
    }
    $path = Join-Path (Get-OrchSummaryRoot $Root) 'watch.json'
    Write-OrchSummaryJson -Root $Root -Path $path -Object $record
    return [pscustomobject]$record
}

function ConvertTo-OrchSummaryStatusWord {
    param([string] $Word)
    switch (([string]$Word).Trim().ToLowerInvariant()) {
        'pass' { return 'done' }
        'passed' { return 'done' }
        'done' { return 'done' }
        'merged' { return 'done' }
        'landed' { return 'done' }
        'fail' { return 'failed' }
        'failed' { return 'failed' }
        'blocked' { return 'blocked' }
        'running' { return 'running' }
        'waiting' { return 'waiting-on-user' }
        'waiting-on-user' { return 'waiting-on-user' }
    }
    return ''
}

function Get-OrchSummaryConfig {
    param([string] $Root)
    $config = [pscustomobject]@{ keepAlive = '30m'; model = '' }
    $path = Join-Path $Root 'usage\summary-config.json'
    if (-not [IO.File]::Exists($path)) { return $config }
    try {
        $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -ne $raw.PSObject.Properties['keepAlive'] -and -not [string]::IsNullOrWhiteSpace([string]$raw.keepAlive)) { $config.keepAlive = [string]$raw.keepAlive }
        elseif ($null -ne $raw.PSObject.Properties['keep_alive'] -and -not [string]::IsNullOrWhiteSpace([string]$raw.keep_alive)) { $config.keepAlive = [string]$raw.keep_alive }
        if ($null -ne $raw.PSObject.Properties['model'] -and -not [string]::IsNullOrWhiteSpace([string]$raw.model)) { $config.model = [string]$raw.model }
    } catch { }
    return $config
}
