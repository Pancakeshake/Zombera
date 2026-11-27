if (-not (Test-Path function:Get-OrchLiveRepoRoot) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchChats.ps1 - read one row per Claude chat from the desktop session metadata,
# with an incremental, cache-backed transcript tail. No AI call and no network.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Write-OrchTextAtomic)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Save-OrchChatRowsCache)) { . (Join-Path $PSScriptRoot 'OrchChatStore.ps1') }
if (-not (Test-Path function:Remove-OrchHarnessWrapper)) { . (Join-Path $PSScriptRoot 'OrchChatsText.ps1') }
if (-not (Test-Path function:Get-OrchCodexChatRows)) { . (Join-Path $PSScriptRoot 'OrchCodexChat.ps1') }
if (-not (Test-Path function:Get-OrchChatStatusFileRows)) { . (Join-Path $PSScriptRoot 'OrchChatStatusRows.ps1') }
$script:OrchChatCodexError = ''

$chatDefaults = Get-OrchChatDefaultRoots
$script:OrchChatDefaultSessionsRoot = $chatDefaults.Sessions
$script:OrchChatDefaultProjectsRoot = $chatDefaults.Projects
$script:OrchChatDefaultNotesRoot = $chatDefaults.Notes
$script:OrchChatDefaultBridgeRoot = $chatDefaults.Bridge
$script:OrchChatStats = [pscustomobject]@{
    TranscriptBytesRead = [long]0; TranscriptHeadBytesRead = [long]0
    SessionFilesRead = 0; CacheHits = 0; CacheMisses = 0; Rows = 0
}

function Get-OrchChatFullPath {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    try { return [IO.Path]::GetFullPath($Path) } catch { return $Path }
}

function Get-OrchChatTestRoot {
    param([string] $StateRoot, [string] $Name, [string] $Fallback)
    if (Test-OrchUnderTestState $StateRoot) {
        $value = [Environment]::GetEnvironmentVariable($Name)
        if (-not [string]::IsNullOrWhiteSpace($value)) { return (Get-OrchChatFullPath $value) }
        # Fixture-only under test-state: a suite that forgets the chats root must never
        # fall back to the live Claude sessions/projects tree.
        return ''
    }
    return $Fallback
}

function ConvertTo-OrchChatUtc {
    param($EpochMs)
    $n = [long]0
    if ($null -eq $EpochMs -or -not [long]::TryParse([string]$EpochMs, [ref]$n) -or $n -le 0) { return '' }
    try { return [DateTimeOffset]::FromUnixTimeMilliseconds($n).UtcDateTime.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture) }
    catch { return '' }
}

function ConvertTo-OrchChatSlug {
    param([string] $Title)
    $text = ([string]$Title).ToLowerInvariant()
    $text = [regex]::Replace($text, '[^a-z0-9]+', '-').Trim('-')
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'chat' }
    if ($text.Length -gt 40) { $text = $text.Substring(0, 40).TrimEnd('-') }
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'chat' }
    return $text
}

function Get-OrchChatUniqueName {
    param([string] $Base, $Used)
    $name = $Base
    $n = 1
    while ($Used.ContainsKey($name)) {
        $n++
        $suffix = '-' + [string]$n
        $keep = 40 - $suffix.Length
        $stem = $Base
        if ($stem.Length -gt $keep) { $stem = $stem.Substring(0, $keep).TrimEnd('-') }
        $name = $stem + $suffix
    }
    $Used[$name] = $true
    return $name
}

function Get-OrchChatWords {
    param([string] $Text)
    $stop = @('a', 'an', 'the', 'and', 'or', 'of', 'to', 'in', 'for', 'on', 'with', 'at', 'by', 'from', 'as', 'is', 'are', 'was', 'were', 'be', 'been', 'it', 'this', 'that', 'these', 'those', 'my', 'our', 'your', 'their', 'its', 'we', 'i', 'you', 'he', 'she', 'they', 'but', 'not', 'no', 'do', 'does', 'did', 'can', 'could', 'should', 'would', 'will', 'just', 'into', 'over', 'under', 'about', 'after', 'before', 'per', 'via', 'chat', 'session')
    $set = @{}
    foreach ($m in [regex]::Matches(([string]$Text).ToLowerInvariant(), '[a-z0-9]+')) {
        $w = [string]$m.Value
        if ($w.Length -lt 2 -or $stop -contains $w) { continue }
        $set[$w] = $true
    }
    return @($set.Keys)
}

function Get-OrchChatSessionFiles {
    param([string] $Root)
    $out = New-Object 'System.Collections.Generic.List[string]'
    if (-not [IO.Directory]::Exists($Root)) { return @() }
    $stack = New-Object 'System.Collections.Generic.Stack[string]'
    $stack.Push((Get-OrchChatFullPath $Root))
    while ($stack.Count -gt 0) {
        $dir = $stack.Pop()
        try {
            foreach ($sub in [IO.Directory]::GetDirectories($dir)) {
                $leaf = [IO.Path]::GetFileName($sub)
                if ($leaf.StartsWith('deleted_', [StringComparison]::OrdinalIgnoreCase)) { continue }
                $attr = [IO.File]::GetAttributes($sub)
                if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
                $stack.Push($sub)
            }
            foreach ($file in [IO.Directory]::GetFiles($dir, 'local_*.json')) { $out.Add($file) }
        } catch { }
    }
    return @($out.ToArray())
}

function Find-OrchChatTranscript {
    param([string] $ProjectsRoot, [string] $CliSessionId, [string] $WorktreeName)
    if ([string]::IsNullOrWhiteSpace($ProjectsRoot) -or [string]::IsNullOrWhiteSpace($CliSessionId)) { return '' }
    if (-not [IO.Directory]::Exists($ProjectsRoot)) { return '' }
    $candidates = @()
    try {
        foreach ($dir in [IO.Directory]::GetDirectories($ProjectsRoot, 'A--Zombera*')) {
            $path = Join-Path $dir ($CliSessionId + '.jsonl')
            if ([IO.File]::Exists($path)) {
                $candidates += [pscustomobject]@{ Path = $path; Dir = [IO.Path]::GetFileName($dir); Written = ([IO.FileInfo]$path).LastWriteTimeUtc }
            }
        }
    } catch { }
    if ($candidates.Count -eq 0) { return '' }
    if (-not [string]::IsNullOrWhiteSpace($WorktreeName)) {
        foreach ($c in $candidates) {
            if ($c.Dir.IndexOf($WorktreeName, [StringComparison]::OrdinalIgnoreCase) -ge 0) { return $c.Path }
        }
    }
    return (@($candidates | Sort-Object Written -Descending)[0]).Path
}

function Read-OrchChatSessionFile {
    param([string] $Path, [string] $ProjectsRoot)
    $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop
    $summary = $null
    if ($null -ne $obj.PSObject.Properties['postTurnSummary']) { $summary = $obj.postTurnSummary }
    $statusDetail = ''
    $needsAction = ''
    if ($null -ne $summary) {
        if ($null -ne $summary.PSObject.Properties['status_detail']) { $statusDetail = [string]$summary.status_detail }
        if ($null -ne $summary.PSObject.Properties['needs_action']) { $needsAction = [string]$summary.needs_action }
    }
    $spawnTitle = ''
    $spawnId = ''
    if ($null -ne $obj.PSObject.Properties['spawnedFrom'] -and $null -ne $obj.spawnedFrom) {
        if ($null -ne $obj.spawnedFrom.PSObject.Properties['title']) { $spawnTitle = [string]$obj.spawnedFrom.title }
        if ($null -ne $obj.spawnedFrom.PSObject.Properties['sessionId']) { $spawnId = [string]$obj.spawnedFrom.sessionId }
    }
    $cliId = ''
    if ($null -ne $obj.PSObject.Properties['cliSessionId']) { $cliId = [string]$obj.cliSessionId }
    $worktree = ''
    if ($null -ne $obj.PSObject.Properties['worktreeName']) { $worktree = [string]$obj.worktreeName }
    $report = ''
    if ($null -ne $obj.PSObject.Properties['lastTurnReport']) { $report = [string]$obj.lastTurnReport }
    $interrupted = $false
    if ($null -ne $obj.PSObject.Properties['interruptedAwaitingPerson']) { $interrupted = -not [string]::IsNullOrWhiteSpace([string]$obj.interruptedAwaitingPerson) }
    return [ordered]@{
        sessionId = [string]$obj.sessionId; cliSessionId = $cliId
        title = [string]$obj.title; branch = [string]$obj.branch; cwd = [string]$obj.cwd
        originCwd = [string]$obj.originCwd; worktreeName = $worktree
        isArchived = [bool]$obj.isArchived; createdAt = $obj.createdAt; lastActivityAt = $obj.lastActivityAt
        lastTurnEdgeAt = $obj.lastTurnEdgeAt; latestUserFrameAt = $obj.latestUserFrameAt
        completedTurns = $obj.completedTurns; model = [string]$obj.model
        statusDetail = $statusDetail; needsAction = $needsAction; lastTurnReport = $report
        interruptedAwaitingPerson = $interrupted
        spawnedFromTitle = $spawnTitle; spawnedFromId = $spawnId
        transcriptPath = (Find-OrchChatTranscript $ProjectsRoot $cliId $worktree)
    }
}

function Copy-OrchChatCacheMap {
    param($Node)
    $map = @{}
    if ($null -eq $Node) { return $map }
    foreach ($p in @($Node.PSObject.Properties)) { $map[$p.Name] = $p.Value }
    return $map
}

function Read-OrchChatCache {
    param([string] $Path)
    $cache = @{ version = 1; sessions = @{}; transcripts = @{}; lastTranscriptBytesRead = [long]0 }
    if (-not [IO.File]::Exists($Path)) { return $cache }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -ne $obj.PSObject.Properties['sessions']) { $cache.sessions = Copy-OrchChatCacheMap $obj.sessions }
        if ($null -ne $obj.PSObject.Properties['transcripts']) { $cache.transcripts = Copy-OrchChatCacheMap $obj.transcripts }
    } catch { }
    return $cache
}

function Read-OrchChatBytes {
    param([string] $Path, [long] $Start, [long] $Count)
    $result = [pscustomobject]@{ Text = ''; Bytes = [long]0 }
    if ($Count -le 0 -or -not [IO.File]::Exists($Path)) { return $result }
    $bytes = New-Object byte[] ([int]$Count)
    $read = 0
    $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $null = $fs.Seek($Start, [IO.SeekOrigin]::Begin)
        while ($read -lt $Count) {
            $n = $fs.Read($bytes, $read, [int]($Count - $read))
            if ($n -le 0) { break }
            $read += $n
        }
    } finally { $fs.Dispose() }
    $result.Bytes = $read
    $result.Text = (New-Object Text.UTF8Encoding($false)).GetString($bytes, 0, $read)
    return $result
}

function Add-OrchChatAssistantText {
    param($Record, [string] $Id, [string] $Text, [string] $Stamp)
    if ([string]::IsNullOrWhiteSpace($Text)) { return }
    $found = $null
    foreach ($m in @($Record.messages)) { if ([string]$m.id -ceq $Id) { $found = $m; break } }
    if ($null -eq $found) {
        $found = [ordered]@{ id = $Id; text = $Text; timestamp = $Stamp }
        $Record.messages = @($Record.messages) + @($found)
    } else {
        $old = [string]$found.text
        if ($old.EndsWith("`n") -or $Text.StartsWith("`n")) { $found.text = $old + $Text }
        else { $found.text = $old + "`n" + $Text }
        if (-not [string]::IsNullOrWhiteSpace($Stamp)) { $found.timestamp = $Stamp }
    }
}

function Read-OrchChatTranscriptRecord {
    param([string] $Path, $Cache)
    $record = [ordered]@{
        path = $Path; size = [long]0; offset = [long]0; mtimeTicks = [long]0
        firstUser = ''; messages = @()
    }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $record }
    $info = [IO.FileInfo]$Path
    $length = [long]$info.Length
    $mtime = [long]$info.LastWriteTimeUtc.Ticks
    if ($Cache.transcripts.ContainsKey($Path)) {
        $stored = $Cache.transcripts[$Path]
        if ($null -ne $stored -and [long]$stored.size -le $length) {
            $record = [ordered]@{
                path = $Path; size = [long]$stored.size; offset = [long]$stored.offset; mtimeTicks = [long]$stored.mtimeTicks
                firstUser = [string]$stored.firstUser; messages = @($stored.messages)
            }
        }
    }
    if ($length -eq [long]$record.size -and $mtime -eq [long]$record.mtimeTicks) { return $record }
    $record.mtimeTicks = $mtime
    if ($length -lt [long]$record.size) {
        $record = [ordered]@{ path = $Path; size = [long]0; offset = [long]0; mtimeTicks = $mtime; firstUser = ''; messages = @() }
    }
    if ([long]$record.offset -eq 0 -and [long]$record.size -eq 0) {
        # First read: a bounded head for the brief, then the tail for recent assistant text.
        # A small file is read once, as a tail, so no message is parsed twice.
        $tailTake = [Math]::Min([long]4194304, $length)
        $tailStart = $length - $tailTake
        if ($tailStart -gt 0) {
            $headTake = [Math]::Min([long]1048576, $tailStart)
            if ($headTake -gt 0) {
                $head = Read-OrchChatBytes $Path 0 $headTake
                $script:OrchChatStats.TranscriptHeadBytesRead += [long]$head.Bytes
                foreach ($line in @($head.Text -split "`n")) { Add-OrchChatTranscriptLine $record ([string]$line) -FirstUserOnly }
            }
            $tail = Read-OrchChatBytes $Path $tailStart $tailTake
            $script:OrchChatStats.TranscriptBytesRead += [long]$tail.Bytes
            $tailText = $tail.Text
            $firstNewline = $tailText.IndexOf([char]10)
            if ($firstNewline -ge 0) { $tailText = $tailText.Substring($firstNewline + 1) }
            foreach ($line in @($tailText -split "`n")) { Add-OrchChatTranscriptLine $record ([string]$line) }
        } else {
            # Whole file fits in the tail window.
            $tail = Read-OrchChatBytes $Path 0 $tailTake
            $script:OrchChatStats.TranscriptBytesRead += [long]$tail.Bytes
            foreach ($line in @($tail.Text -split "`n")) { Add-OrchChatTranscriptLine $record ([string]$line) }
        }
        $record.offset = [long]$length
        $record.size = [long]$length
    } elseif ($length -gt [long]$record.offset) {
        $take = $length - [long]$record.offset
        $chunk = Read-OrchChatBytes $Path ([long]$record.offset) $take
        $script:OrchChatStats.TranscriptBytesRead += [long]$chunk.Bytes
        $text = $chunk.Text
        $lastLf = $text.LastIndexOf([char]10)
        if ($lastLf -ge 0) {
            $complete = $text.Substring(0, $lastLf + 1)
            foreach ($line in @($complete -split "`n")) { Add-OrchChatTranscriptLine $record ([string]$line) }
            $record.offset = [long]$record.offset + [long](New-Object Text.UTF8Encoding($false)).GetByteCount($complete)
            $record.size = [long]$length
        } else {
            $record.size = [long]$length
        }
    } else {
        $record.size = [long]$length
    }
    if (@($record.messages).Count -gt 60) { $record.messages = @($record.messages | Select-Object -Last 60) }
    return $record
}

function Add-OrchChatTranscriptLine {
    param($Record, [string] $Line, [switch] $FirstUserOnly)
    $text = ([string]$Line).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return }
    try { $obj = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { return }
    $type = [string]$obj.type
    $stamp = ''
    if ($null -ne $obj.PSObject.Properties['timestamp']) { $stamp = [string]$obj.timestamp }
    if ($type -eq 'user' -and [string]::IsNullOrWhiteSpace([string]$Record.firstUser)) {
        $content = $null
        if ($null -ne $obj.message) { $content = $obj.message.content }
        $body = ''
        if ($content -is [string]) { $body = $content }
        elseif ($null -ne $content) {
            foreach ($part in @($content)) {
                if ($null -ne $part -and [string]$part.type -eq 'text') { $body += [string]$part.text + "`n" }
            }
        }
        $body = Remove-OrchHarnessWrapper $body
        if (-not [string]::IsNullOrWhiteSpace($body)) { $Record.firstUser = $body.Trim() }
        return
    }
    if ($FirstUserOnly) { return }
    if ($type -ne 'assistant' -or $null -eq $obj.message) { return }
    $id = ''
    if ($null -ne $obj.message.PSObject.Properties['id']) { $id = [string]$obj.message.id }
    if ([string]::IsNullOrWhiteSpace($id)) { $id = 'line-' + [string]$obj.GetHashCode() }
    $content = $obj.message.content
    $body = ''
    if ($content -is [string]) { $body = $content }
    elseif ($null -ne $content) {
        foreach ($part in @($content)) {
            if ($null -ne $part -and [string]$part.type -eq 'text') { $body += [string]$part.text }
        }
    }
    Add-OrchChatAssistantText $Record $id $body $stamp
}

function Get-OrchChatRows {
    [CmdletBinding()]
    param(
        [string] $SessionsRoot = '',
        [string] $ProjectsRoot = '',
        [string] $RepoPrefix = (Get-OrchLiveRepoRoot),
        [string] $StateRoot = '',
        [switch] $IncludeArchived,
        [string] $HandoffRoot = '',
        [switch] $NoWriteCache
    )
    $script:OrchChatStats = [pscustomobject]@{
        TranscriptBytesRead = [long]0; TranscriptHeadBytesRead = [long]0
        SessionFilesRead = 0; CacheHits = 0; CacheMisses = 0; Rows = 0
    }
    if ([string]::IsNullOrWhiteSpace($StateRoot)) { $StateRoot = Get-OrchDefaultRoot }
    $StateRoot = Get-OrchChatFullPath $StateRoot
    if ([string]::IsNullOrWhiteSpace($SessionsRoot)) { $SessionsRoot = Get-OrchChatTestRoot $StateRoot 'ORCH_TEST_CHATS_SESSIONS_ROOT' $script:OrchChatDefaultSessionsRoot }
    if ([string]::IsNullOrWhiteSpace($ProjectsRoot)) { $ProjectsRoot = Get-OrchChatTestRoot $StateRoot 'ORCH_TEST_CHATS_PROJECTS_ROOT' $script:OrchChatDefaultProjectsRoot }
    if ([string]::IsNullOrWhiteSpace($HandoffRoot)) { $HandoffRoot = Join-Path $StateRoot 'handoff' }
    $SessionsRoot = Get-OrchChatFullPath $SessionsRoot
    $ProjectsRoot = Get-OrchChatFullPath $ProjectsRoot
    $HandoffRoot = Get-OrchChatFullPath $HandoffRoot
    $cachePath = Join-Path (Join-Path $StateRoot 'usage') 'chats-cache.json'
    $sessionFiles = @(Get-OrchChatSessionFiles $SessionsRoot)
    # With no session file there is nothing to cache or transcript to read, so skip the
    # multi-MB cache round trip; an existing cache is left untouched for when one returns.
    if ($sessionFiles.Count -gt 0) { $cache = Read-OrchChatCache $cachePath }
    else { $cache = @{ version = 1; sessions = @{}; transcripts = @{}; lastTranscriptBytesRead = [long]0 } }
    $rows = @()
    foreach ($file in @($sessionFiles)) {
        $info = $null
        try { $info = [IO.FileInfo]$file } catch { continue }
        $key = [string]$info.Length + '|' + [string]$info.LastWriteTimeUtc.Ticks
        $data = $null
        if ($cache.sessions.ContainsKey($file)) {
            $stored = $cache.sessions[$file]
            if ($null -ne $stored -and [string]$stored.key -eq $key -and $null -ne $stored.data) {
                $data = $stored.data; $script:OrchChatStats.CacheHits++
            }
        }
        if ($null -eq $data) {
            try { $data = Read-OrchChatSessionFile $file $ProjectsRoot }
            catch { continue }
            $script:OrchChatStats.SessionFilesRead++
            $script:OrchChatStats.CacheMisses++
            $cache.sessions[$file] = [ordered]@{ key = $key; data = $data }
        }
        $origin = [string]$data.originCwd
        $okOrigin = $false
        if (-not [string]::IsNullOrWhiteSpace($RepoPrefix)) {
            $prefix = $RepoPrefix.TrimEnd('\')
            $okOrigin = ($origin.Equals($prefix, [StringComparison]::OrdinalIgnoreCase) -or
                $origin.StartsWith($prefix + '\', [StringComparison]::OrdinalIgnoreCase))
        }
        if (-not $okOrigin) { continue }
        if ([bool]$data.isArchived -and -not $IncludeArchived) { continue }
        $transcript = Read-OrchChatTranscriptRecord ([string]$data.transcriptPath) $cache
        if (-not [string]::IsNullOrWhiteSpace([string]$data.transcriptPath)) {
            $cache.transcripts[[string]$data.transcriptPath] = $transcript
        }
        $status = Get-OrchChatStatusLine ([string]$data.statusDetail)
        if ([string]::IsNullOrWhiteSpace($status)) {
            $status = Get-OrchChatStatusLine (([string]$data.lastTurnReport -split "`r?`n")[0])
        }
        if ([string]::IsNullOrWhiteSpace($status) -and @($transcript.messages).Count -gt 0) {
            $last = @($transcript.messages)[@($transcript.messages).Count - 1]
            $status = Get-OrchChatStatusLine (([string]$last.text -split "`r?`n")[0])
        }
        $lastMs = [long]0
        foreach ($candidate in @($data.lastActivityAt, $data.lastTurnEdgeAt, $data.latestUserFrameAt, $data.createdAt)) {
            $n = [long]0
            if ($null -ne $candidate -and [long]::TryParse([string]$candidate, [ref]$n) -and $n -gt $lastMs) { $lastMs = $n }
        }
        $latestUser = [long]0; $turnEdge = [long]0
        $null = [long]::TryParse([string]$data.latestUserFrameAt, [ref]$latestUser)
        $null = [long]::TryParse([string]$data.lastTurnEdgeAt, [ref]$turnEdge)
        $needs = [string]$data.needsAction
        $state = 'idle'
        if ($latestUser -gt $turnEdge) { $state = 'working' }
        elseif (-not [string]::IsNullOrWhiteSpace($needs) -or [bool]$data.interruptedAwaitingPerson) { $state = 'waiting' }
        $spawn = [string]$data.spawnedFromTitle
        if ([string]::IsNullOrWhiteSpace($spawn)) { $spawn = [string]$data.spawnedFromId }
        $firstUser = [string]$transcript.firstUser
        if ($firstUser.Length -gt 1500) { $firstUser = $firstUser.Substring(0, 1500) }
        $rows += [ordered]@{
            sessionId = [string]$data.sessionId; cliSessionId = [string]$data.cliSessionId
            title = [string]$data.title; branch = [string]$data.branch; worktree = [string]$data.worktreeName
            cwd = [string]$data.cwd; lastActivityUtc = (ConvertTo-OrchChatUtc $lastMs)
            state = $state; turns = [int]$data.completedTurns; status = $status
            needsAction = $needs; spawnedFrom = $spawn; transcriptPath = [string]$data.transcriptPath
            carrier = 'claude'; firstUser = $firstUser; lastTurnReport = [string]$data.lastTurnReport
            model = [string]$data.model; spawnedFromId = [string]$data.spawnedFromId
            spawnedFromTitle = [string]$data.spawnedFromTitle
            isArchived = [bool]$data.isArchived
        }
    }
    $used = @{}
    foreach ($row in @($rows | Sort-Object @{ Expression = { [string]$_.title } }, @{ Expression = { [string]$_.sessionId } })) {
        $base = ConvertTo-OrchChatSlug ([string]$row.title)
        $row['name'] = Get-OrchChatUniqueName $base $used
    }
    # Codex is additive: a missing/unreadable Codex source leaves every row above intact.
    $codexMerge = Merge-OrchCodexChatRows -Rows $rows -Used $used -StateRoot $StateRoot -RepoPrefix $RepoPrefix -IncludeArchived:$IncludeArchived -NoWriteCache:$NoWriteCache
    $script:OrchChatCodexError = [string]$codexMerge.error
    $rows = @($codexMerge.rows)
    $deep = @(Get-OrchChatStatusFileRows $HandoffRoot)
    foreach ($d in $deep) {
        $hit = $null
        foreach ($r in @($rows)) {
            if ([string]$r.carrier -eq 'codex') { continue }
            if ([string]$r.name -ieq [string]$d.name -or [string]$r.sessionId -ieq [string]$d.name -or
                (ConvertTo-OrchChatSlug ([string]$r.title)) -ieq (ConvertTo-OrchChatSlug ([string]$d.name))) { $hit = $r; break }
        }
        if ($null -ne $hit) {
            $hit.carrier = 'deepseek'; $hit.status = [string]$d.status
            if (-not [string]::IsNullOrWhiteSpace([string]$d.needsAction)) { $hit.needsAction = [string]$d.needsAction; $hit.state = 'waiting' }
            $hit.statusFile = [string]$d.statusFile
            if ([string]::IsNullOrWhiteSpace([string]$hit.lastActivityUtc)) { $hit.lastActivityUtc = [string]$d.lastActivityUtc }
        } else {
            $d.sessionId = ''; $d.carrier = 'deepseek'
            $d['name'] = Get-OrchChatUniqueName (ConvertTo-OrchChatSlug ([string]$d.name)) $used
            $rows += $d
        }
    }
    $rank = @{ working = 0; waiting = 1; idle = 2 }
    $sorted = @($rows | Sort-Object { $rank[[string]$_.state] }, @{ Expression = { [string]$_.lastActivityUtc }; Descending = $true })
    $script:OrchChatStats.Rows = $sorted.Count
    if (-not $NoWriteCache -and $sessionFiles.Count -gt 0) {
        try { Save-OrchChatRowsCache -Path $cachePath -Cache $cache -BytesRead $script:OrchChatStats.TranscriptBytesRead }
        catch {
            if (Test-Path function:Add-OrchUsageLog) {
                try { Add-OrchUsageLog $StateRoot 'chat cache write failed; freshly read rows retained' } catch { }
            }
        }
    }
    return @($sorted)
}

function Get-OrchChatRowByName {
    param($Rows, [string] $Query)
    if ([string]::IsNullOrWhiteSpace($Query)) { return $null }
    foreach ($r in @($Rows)) {
        if ([string]$r.name -ieq $Query -or [string]$r.sessionId -ieq $Query -or [string]$r.address -ieq $Query -or [string]$r.title -ieq $Query) { return $r }
    }
    return $null
}
