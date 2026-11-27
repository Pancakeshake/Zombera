# OrchCodexChat.ps1 - additive Codex rows for the existing orch chat page.
# Reads session_index + rollout tails through a bounded cache; no process, no app-server,
# no model call. Windows PowerShell 5.1 only. A missing Codex source returns zero rows;
# a genuine reader error is returned separately so Claude/DeepSeek rows still render.

if (-not (Test-Path function:Get-OrchCodexRoot)) { . (Join-Path $PSScriptRoot 'OrchCodexIndex.ps1') }
if (-not (Test-Path function:Read-OrchCodexRollout)) { . (Join-Path $PSScriptRoot 'OrchCodexRollout.ps1') }
if (-not (Test-Path function:Get-OrchCodexAddress)) { . (Join-Path $PSScriptRoot 'OrchCodexIdentity.ps1') }
if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

$script:OrchCodexCacheVersion = 3

function Read-OrchCodexCache {
    param([string] $Path)
    $cache = @{ version = $script:OrchCodexCacheVersion; sessions = @{}; indexKey = '' }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $cache }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $obj) { return $cache }
        $version = 0
        if ($null -ne $obj.PSObject.Properties['version']) { [int]::TryParse([string]$obj.version, [ref]$version) | Out-Null }
        # A cache written by the earlier parser could contain hidden/off-project text.
        # Version mismatch discards it and forces a bounded rebuild.
        if ($version -ne [int]$script:OrchCodexCacheVersion) { return $cache }
        if ($null -ne $obj.PSObject.Properties['sessions'] -and $null -ne $obj.sessions) {
            foreach ($p in @($obj.sessions.PSObject.Properties)) { $cache.sessions[[string]$p.Name.ToLowerInvariant()] = $p.Value }
        }
        if ($null -ne $obj.PSObject.Properties['indexKey']) { $cache.indexKey = [string]$obj.indexKey }
    } catch { }
    return $cache
}

function Save-OrchCodexCache {
    param([string] $Path, $Cache)
    if ([string]::IsNullOrWhiteSpace($Path)) { return }
    try {
        $dir = [IO.Path]::GetDirectoryName($Path)
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $json = ConvertTo-Json -InputObject $Cache -Depth 12 -Compress
        Write-OrchTextAtomic -Path $Path -Text ($json + "`n")
    } catch { }
}

function Get-OrchCodexSlug {
    param([string] $Text)
    if (Test-Path function:ConvertTo-OrchChatSlug) { return (ConvertTo-OrchChatSlug $Text) }
    $slug = ([string]$Text).ToLowerInvariant()
    $slug = [regex]::Replace($slug, '[^a-z0-9]+', '-').Trim('-')
    if ($slug.Length -gt 40) { $slug = $slug.Substring(0, 40).TrimEnd('-') }
    if ([string]::IsNullOrWhiteSpace($slug)) { $slug = 'codex-chat' }
    return $slug
}

function Get-OrchCodexLatestStamp {
    param([string[]] $Values)
    $best = [DateTime]::MinValue
    foreach ($v in @($Values)) {
        $parsed = ConvertTo-OrchCodexStamp ([string]$v)
        if ($parsed -ne [DateTime]::MinValue -and $parsed -gt $best) { $best = $parsed }
    }
    return (Format-OrchCodexStamp $best)
}

# The one public reader. It never throws for a missing/malformed source; only a genuine
# index open failure is returned as $result.error, which the page shows beside the rows.
function Get-OrchCodexChatRows {
    param(
        [string] $StateRoot = '',
        [string] $RepoPrefix = '',
        [switch] $IncludeArchived,
        [switch] $NoWriteCache
    )
    $script:OrchCodexStats = [pscustomobject]@{
        TranscriptBytesRead = [long]0; TranscriptHeadBytesRead = [long]0; IndexBytesRead = [long]0
        CacheHits = 0; CacheMisses = 0; Rows = 0; SkippedNoRollout = 0; ReaderErrors = 0
        MediaStaged = 0; MediaRejected = 0
    }
    $result = [ordered]@{ rows = @(); error = ''; archivedKnown = $false; stats = $script:OrchCodexStats }
    if ([string]::IsNullOrWhiteSpace($StateRoot)) { $StateRoot = Get-OrchDefaultRoot }
    try { $StateRoot = [IO.Path]::GetFullPath($StateRoot) } catch { }
    $codexRoot = Get-OrchCodexRoot $StateRoot
    if ([string]::IsNullOrWhiteSpace($codexRoot)) { return [pscustomobject]$result }
    $index = Read-OrchCodexIndex $codexRoot
    $script:OrchCodexStats.IndexBytesRead = [long]$index.bytes
    if (-not $index.ok) {
        $result.error = [string]$index.error
        return [pscustomobject]$result
    }
    $cachePath = Join-Path (Join-Path $StateRoot 'usage') 'codex-chats-cache.json'
    $cache = Read-OrchCodexCache $cachePath
    $cache.sessions = $cache.sessions
    $rows = @()
    $readerErrors = @()
    foreach ($indexRow in @($index.rows)) {
        $id = [string]$indexRow.id
        if ([string]::IsNullOrWhiteSpace($id)) { continue }
        $rollout = Find-OrchCodexRollout $codexRoot $id
        if ([string]::IsNullOrWhiteSpace($rollout)) {
            $script:OrchCodexStats.SkippedNoRollout++
            continue
        }
        $key = $id.ToLowerInvariant()
        $stored = $null
        if ($cache.sessions.ContainsKey($key)) {
            $candidate = $cache.sessions[$key]
            if ([string](Get-OrchCodexValue $candidate 'path' '') -eq $rollout) { $stored = $candidate }
        }
        try { $read = Read-OrchCodexRollout -Path $rollout -Stored $stored -RepoPrefix $RepoPrefix -MediaRoot $StateRoot }
        catch {
            $script:OrchCodexStats.ReaderErrors++
            $readerErrors += ($id + ': ' + $_.Exception.Message)
            continue
        }
        if (-not $read.ok -or $null -eq $read.record) {
            $script:OrchCodexStats.ReaderErrors++
            $readerErrors += ($id + ': rollout unreadable')
            continue
        }
        if ($read.cacheHit) { $script:OrchCodexStats.CacheHits++ } else { $script:OrchCodexStats.CacheMisses++ }
        $record = $read.record
        $cwd = [string]$record.cwd
        if (-not (Test-OrchCodexUnderRepo $cwd $RepoPrefix)) {
            # Keep only path/cursor/cwd metadata for an unrelated repository so a cache
            # hit cannot retain its transcript text, while still avoiding a reread.
            $sanitized = New-OrchCodexRolloutRecord $rollout
            foreach ($field in @('size', 'offset', 'mtimeTicks', 'cwd', 'lineCount', 'malformed')) { $sanitized[$field] = $record[$field] }
            $cache.sessions[$key] = $sanitized
            continue        }
        # Only repository-owned transcript content enters the persistent cache.
        $cache.sessions[$key] = $record
        $title = [string]$indexRow.title
        if ([string]::IsNullOrWhiteSpace($title)) {
            $title = Get-OrchCodexBriefLine ([string]$record.firstUser) 120
            if ([string]::IsNullOrWhiteSpace($title)) { $title = 'Codex ' + $id.Substring(0, [Math]::Min(8, $id.Length)) }
        }
        $messages = @()
        foreach ($m in @($record.messages)) {
            $messages += [ordered]@{
                id = [string](Get-OrchCodexValue $m 'id' ''); from = [string](Get-OrchCodexValue $m 'from' '')
                text = [string](Get-OrchCodexValue $m 'text' ''); utc = [string](Get-OrchCodexValue $m 'utc' '')
                channel = [string](Get-OrchCodexValue $m 'channel' '')
                recipient = [string](Get-OrchCodexValue $m 'recipient' '')
                final = [bool](Get-OrchCodexValue $m 'final' $false)
                media = @(Get-OrchCodexValue $m 'media' @())
            }
        }
        $lastUtc = Get-OrchCodexLatestStamp @([string]$indexRow.updatedAt, [string]$record.lastUtc)
        $row = [ordered]@{
            name = (Get-OrchCodexSlug $title)
            sessionId = $id; cliSessionId = ''; title = $title; branch = ''; worktree = ''
            cwd = $cwd; lastActivityUtc = $lastUtc
            state = $(if ([string]$record.state -eq 'working') { 'working' } else { 'idle' })
            turns = [int]$record.turns; status = [string]$record.status; needsAction = ''
            spawnedFrom = ''; spawnedFromId = ''; spawnedFromTitle = ''
            transcriptPath = ''; carrier = 'codex'; driver = 'codex'; kind = 'codex'
            firstUser = [string]$record.firstUser; lastTurnReport = ''
            model = [string]$record.model; isArchived = $false; archivedKnown = $false
            address = (Get-OrchCodexAddress $id)
            tokens = [long]$record.tokens; tokensKnown = [bool]$record.tokensKnown
            tokenInput = [long]$record.tokenInput; tokenOutput = [long]$record.tokenOutput
            tokenCached = [long]$record.tokenCached; tokenReasoning = [long]$record.tokenReasoning
            messages = @($messages); readOnly = $false
        }
        $rows += [pscustomobject]$row
    }
    $result.rows = @($rows | Sort-Object @{ Expression = { [string]$_.lastActivityUtc }; Descending = $true }, @{ Expression = { [string]$_.title } })
    if (@($readerErrors).Count -gt 0) { $result.error = ('some Codex rollouts unreadable: ' + (@($readerErrors | Select-Object -First 3) -join '; ')) }
    $script:OrchCodexStats.Rows = @($result.rows).Count
    if (-not $NoWriteCache) { Save-OrchCodexCache $cachePath $cache }
    return [pscustomobject]$result
}

# Merge Codex rows into the caller's row list without touching the callers' names. The
# caller passes its $Used map so Codex slugs cannot collide with Claude/DeepSeek rows.
function Merge-OrchCodexChatRows {
    param($Rows, $Used, [string] $StateRoot, [string] $RepoPrefix, [switch] $IncludeArchived, [switch] $NoWriteCache)
    $out = @($Rows)
    $errorText = ''
    try { $read = Get-OrchCodexChatRows -StateRoot $StateRoot -RepoPrefix $RepoPrefix -IncludeArchived:$IncludeArchived -NoWriteCache:$NoWriteCache }
    catch { $read = [pscustomobject]@{ rows = @(); error = $_.Exception.Message } }
    if ($null -ne $read) {
        $errorText = [string]$read.error
        foreach ($codexRow in @($read.rows)) {
            if ($null -eq $codexRow) { continue }
            $base = Get-OrchCodexSlug ([string]$codexRow.title)
            $rowName = $base
            if (Test-Path function:Get-OrchChatUniqueName) { $rowName = Get-OrchChatUniqueName $base $Used }
            if ($codexRow -is [System.Collections.IDictionary]) { $codexRow['name'] = $rowName }
            else { $codexRow | Add-Member -NotePropertyName name -NotePropertyValue $rowName -Force }
            $out += [pscustomobject]$codexRow
        }
    }
    return [pscustomobject]@{ rows = @($out); error = $errorText }
}

# A Codex thread name is the row's stable sidebar name (title slug). The adapter is the
# only authoritative source, so the caller never falls back to a Claude thread of that name.
function Get-OrchCodexThreadMessages {
    param([string] $StateRoot, [string] $Name, [string] $RepoPrefix = '')
    $result = [ordered]@{ found = $false; name = [string]$Name; title = ''; address = ''; messages = @(); error = '' }
    if ([string]::IsNullOrWhiteSpace($Name)) { return [pscustomobject]$result }
    if ([string]::IsNullOrWhiteSpace($RepoPrefix)) {
        $RepoPrefix = $(if (Test-Path function:Get-OrchLiveRepoRoot) { Get-OrchLiveRepoRoot } else { 'A:\Zombera' })
    }
    # Use the merged row mapping so a duplicate title's unique sidebar name (x-2) still
    # resolves to the right session. The raw adapter slug is only a fallback.
    $allRows = $null
    try { $allRows = @(Get-OrchChatRows -StateRoot $StateRoot -RepoPrefix $RepoPrefix -NoWriteCache) } catch { $allRows = $null }
    if ($null -ne $allRows) {
        foreach ($row in @($allRows)) {
            if ([string]$row.carrier -ne 'codex') { continue }
            if ([string]$row.name -ieq $Name -or [string]$row.sessionId -ieq $Name -or [string]$row.address -ieq $Name) {
                $result.found = $true; $result.title = [string]$row.title; $result.address = [string]$row.address
                $result.messages = @($row.messages)
                return [pscustomobject]$result
            }
        }
    }
    $read = Get-OrchCodexChatRows -StateRoot $StateRoot -RepoPrefix $RepoPrefix -NoWriteCache
    if (-not [string]::IsNullOrWhiteSpace([string]$read.error)) { $result.error = [string]$read.error }
    foreach ($row in @($read.rows)) {
        $rowName = [string](Get-OrchCodexValue $row 'name' '')
        if ([string]::IsNullOrWhiteSpace($rowName)) { $rowName = Get-OrchCodexSlug ([string]$row.title) }
        if ($rowName -ieq $Name -or [string]$row.title -ieq $Name -or [string]$row.sessionId -ieq $Name -or [string]$row.address -ieq $Name) {
            $result.found = $true; $result.title = [string]$row.title; $result.address = [string]$row.address
            $result.messages = @($row.messages)
            break
        }
    }
    return [pscustomobject]$result
}
