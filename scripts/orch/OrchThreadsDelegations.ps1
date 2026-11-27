if (-not (Test-Path function:Get-OrchBridgeRootPath) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchThreadsDelegations.ps1 - who handed what to whom, posted into the grandplan thread.
# Windows PowerShell 5.1 only. Reads files/events; never starts a run.

if (-not (Test-Path function:Add-OrchThreadSystem)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Get-OrchChatAttributedRunOwners)) { . (Join-Path $PSScriptRoot 'OrchChatAttribution.ps1') }

function Get-OrchThreadBridgeRoot {
    param([string] $Root)
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_BRIDGE_ROOT)) { return (Get-OrchBridgeRootPath $Root) }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_THREAD_BRIDGE_ROOT) -and (Test-OrchUnderTestState $Root)) {
        return $env:ORCH_TEST_THREAD_BRIDGE_ROOT
    }
    if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_CHATS_BRIDGE_ROOT) -and (Test-OrchUnderTestState $Root)) {
        return $env:ORCH_TEST_CHATS_BRIDGE_ROOT
    }
    return (Get-OrchBridgeRootPath $Root)
}

function Get-OrchThreadBridgeRuns {
    param([string] $Root)
    $bridge = Get-OrchThreadBridgeRoot $Root
    $runs = @()
    foreach ($base in @($bridge, (Join-Path $bridge 'runs'))) {
        if (-not [IO.Directory]::Exists($base)) { continue }
        foreach ($d in @([IO.Directory]::GetDirectories($base))) {
            $name = [IO.Path]::GetFileName($d)
            if ($name -notmatch '^\d{8}-\d{6}-\d+$') { continue }
            $task = ''
            $summary = ''
            $address = ''
            foreach ($pair in @(@('task.txt', 'task'), @('summary.txt', 'summary'), @('address.txt', 'address'))) {
                $path = Join-Path $d $pair[0]
                if (-not [IO.File]::Exists($path)) { continue }
                try { $text = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) } catch { $text = '' }
                if ($pair[1] -eq 'task') { $task = $text }
                elseif ($pair[1] -eq 'summary') { $summary = $text }
                else { $address = $text.Trim() }
            }
            $when = [DateTime]::MinValue
            if ($name -match '^(\d{8})-(\d{6})-') {
                try {
                    $when = [DateTime]::ParseExact(($Matches[1] + $Matches[2]), 'yyyyMMddHHmmss',
                        [Globalization.CultureInfo]::InvariantCulture).ToUniversalTime()
                } catch { $when = [DateTime]::MinValue }
            }
            if ($when -eq [DateTime]::MinValue) {
                try { $when = ([IO.DirectoryInfo]$d).LastWriteTimeUtc } catch { $when = [DateTime]::UtcNow }
            }
            $taskFile = ''
            $m = [regex]::Match(($task + "`n" + $summary), '(?i)([A-Z]:\\[^\s`"''<>|]+\.md)')
            if ($m.Success) { $taskFile = $m.Groups[1].Value }
            $provider = 'deepseek'
            $providerPath = Join-Path $d 'provider.txt'
            if ([IO.File]::Exists($providerPath)) {
                try { $provider = ([IO.File]::ReadAllText($providerPath, [Text.Encoding]::UTF8)).Trim().ToLowerInvariant() } catch { $provider = 'deepseek' }
            }
            if ($provider -notin @('deepseek', 'codex')) {
                $runJson = Join-Path $d 'run.json'
                if ([IO.File]::Exists($runJson)) {
                    try { $provider = ([string]((ConvertFrom-Json ([IO.File]::ReadAllText($runJson, [Text.Encoding]::UTF8))).provider)).Trim().ToLowerInvariant() } catch { }
                }
            }
            if ($provider -notin @('deepseek', 'codex')) { $provider = 'deepseek' }
            $runs += [pscustomobject]@{
                Name = $name; Path = $d; Start = $when; Task = $task; Summary = $summary
                TaskFile = $taskFile; Address = $address; Provider = $provider
            }
        }
    }
    return @($runs | Sort-Object Start)
}

function Get-OrchThreadTaskSnippet {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    foreach ($line in @($Text -split "`r?`n")) {
        $t = $line.Trim()
        if ([string]::IsNullOrWhiteSpace($t)) { continue }
        $t = $t -replace '^#+\s*', ''
        return (Get-OrchThreadSnippet $t 200)
    }
    return ''
}

function Get-OrchThreadTranscriptPaths {
    param([string] $Root, $Rows)
    $paths = @()
    foreach ($row in @($Rows)) {
        if ($null -eq $row -or $null -eq $row.PSObject.Properties['transcriptPath']) { continue }
        $p = [string]$row.transcriptPath
        if (-not [string]::IsNullOrWhiteSpace($p) -and [IO.File]::Exists($p) -and $paths -notcontains $p) { $paths += $p }
    }
    $extraRoots = @()
    if (Test-OrchUnderTestState $Root) {
        if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_THREAD_TRANSCRIPTS_ROOT)) { $extraRoots += $env:ORCH_TEST_THREAD_TRANSCRIPTS_ROOT }
        if (-not [string]::IsNullOrWhiteSpace($env:ORCH_TEST_CHATS_PROJECTS_ROOT)) { $extraRoots += $env:ORCH_TEST_CHATS_PROJECTS_ROOT }
    }
    foreach ($dir in @($extraRoots)) {
        if (-not [IO.Directory]::Exists($dir)) { continue }
        foreach ($f in @([IO.Directory]::GetFiles($dir, '*.jsonl', [IO.SearchOption]::AllDirectories))) {
            if ($paths -notcontains $f) { $paths += $f }
        }
    }
    return @($paths)
}

function Get-OrchThreadTranscriptMessageId {
    param($Obj)
    foreach ($name in @('uuid', 'id')) {
        if ($null -ne $Obj.PSObject.Properties[$name] -and -not [string]::IsNullOrWhiteSpace([string]$Obj.$name)) {
            return [string]$Obj.$name
        }
    }
    if ($null -ne $Obj.PSObject.Properties['message']) {
        $msg = $Obj.message
        if ($null -ne $msg -and $null -ne $msg.PSObject.Properties['id']) { return [string]$msg.id }
    }
    return ''
}

function Get-OrchThreadTranscriptToolTexts {
    param($Obj)
    $texts = @()
    if ($null -eq $Obj) { return @() }
    $blocks = @()
    if ($null -ne $Obj.PSObject.Properties['message'] -and $null -ne $Obj.message) {
        if ($null -ne $Obj.message.PSObject.Properties['content']) { $blocks = @($Obj.message.content) }
    }
    if ($blocks.Count -eq 0 -and $null -ne $Obj.PSObject.Properties['content']) { $blocks = @($Obj.content) }
    foreach ($part in @($blocks)) {
        if ($null -eq $part) { continue }
        if ([string]$part.type -ne 'tool_use') { continue }
        $json = ''
        if ($null -ne $part.PSObject.Properties['input']) {
            try { $json = ConvertTo-Json -InputObject $part.input -Compress -Depth 10 } catch { $json = [string]$part.input }
        } elseif ($null -ne $part.PSObject.Properties['text']) { $json = [string]$part.text }
        if (-not [string]::IsNullOrWhiteSpace($json)) { $texts += $json }
    }
    return @($texts)
}

# Byte-offset cursor over transcript files, deduped by message id, as the usage reader does.
function Get-OrchThreadRunAttribution {
    param([string] $Root, $Runs, $Rows)
    $dir = Get-OrchThreadsRoot $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $cursorPath = Join-Path $dir 'delegation-cursor.json'
    $cursor = [ordered]@{ version = 1; files = @{}; attributions = @{}; checkedRuns = @{} }
    if ([IO.File]::Exists($cursorPath)) {
        try {
            $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($cursorPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $obj) {
                if ($null -ne $obj.PSObject.Properties['files'] -and $null -ne $obj.files) {
                    foreach ($p in @($obj.files.PSObject.Properties)) {
                        $src = $p.Value
                        $ids = @()
                        if ($null -ne $src.ids) { $ids = @($src.ids | ForEach-Object { [string]$_ }) }
                        $cursor.files[$p.Name] = [ordered]@{
                            offset = [long]$src.offset; ids = @($ids)
                        }
                    }
                }
                if ($null -ne $obj.PSObject.Properties['attributions'] -and $null -ne $obj.attributions) {
                    foreach ($p in @($obj.attributions.PSObject.Properties)) { $cursor.attributions[$p.Name] = [string]$p.Value }
                }
                if ($null -ne $obj.PSObject.Properties['checkedRuns'] -and $null -ne $obj.checkedRuns) {
                    foreach ($p in @($obj.checkedRuns.PSObject.Properties)) { $cursor.checkedRuns[$p.Name] = $true }
                }
            }
        } catch { }
    }
    $needFull = $false
    foreach ($run in @($Runs)) {
        $known = $cursor.attributions.Contains([string]$run.Path) -or $cursor.attributions.Contains([string]$run.Name)
        if (-not $known -and -not $cursor.checkedRuns.Contains([string]$run.Path)) { $needFull = $true; break }
    }
    if ($needFull) {
        foreach ($path in @($cursor.files.Keys)) {
            $cursor.files[$path].offset = [long]0
            $cursor.files[$path].ids = @()
        }
    }
    $newTexts = @()
    $pathOwners = @{}
    $cliOwners = @{}
    foreach ($row in @($Rows)) {
        $rowName = [string]$row.name
        if ([string]::IsNullOrWhiteSpace($rowName)) { continue }
        $tp = [string]$row.transcriptPath
        if (-not [string]::IsNullOrWhiteSpace($tp)) {
            try { $pathOwners[[IO.Path]::GetFullPath($tp)] = $rowName } catch { }
        }
        $cli = [string]$row.cliSessionId
        if (-not [string]::IsNullOrWhiteSpace($cli)) { $cliOwners[$cli.ToLowerInvariant()] = $rowName }
    }
    $paths = @(Get-OrchThreadTranscriptPaths -Root $Root -Rows $Rows)
    foreach ($path in @($paths)) {
        $rec = $null
        if ($cursor.files.Contains($path)) { $rec = $cursor.files[$path] }
        if ($null -eq $rec) { $rec = [ordered]@{ offset = [long]0; ids = @() } }
        $info = $null
        try { $info = [IO.FileInfo]$path } catch { continue }
        if ($info.Length -lt [long]$rec.offset) { $rec.offset = [long]0; $rec.ids = @() }
        if ($info.Length -le [long]$rec.offset) { $cursor.files[$path] = $rec; continue }
        $chunk = ''
        try {
            $share = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
            $fs = New-Object IO.FileStream($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, $share)
            try {
                $null = $fs.Seek([long]$rec.offset, [IO.SeekOrigin]::Begin)
                $len = [int]($fs.Length - [long]$rec.offset)
                $bytes = New-Object byte[] $len
                $read = $fs.Read($bytes, 0, $len)
                $chunk = [Text.Encoding]::UTF8.GetString($bytes, 0, $read)
            } finally { $fs.Dispose() }
        } catch { continue }
        $nl = $chunk.LastIndexOf("`n")
        if ($nl -lt 0) { $cursor.files[$path] = $rec; continue }
        $complete = $chunk.Substring(0, $nl + 1)
        $rec.offset = [long]$rec.offset + [Text.Encoding]::UTF8.GetByteCount($complete)
        $seenIds = @{}
        foreach ($id in @($rec.ids)) { $seenIds[[string]$id] = $true }
        $ids = New-Object System.Collections.ArrayList
        foreach ($id in @($rec.ids)) { [void]$ids.Add([string]$id) }
        foreach ($line in @($complete -split "`r?`n")) {
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            $obj = $null
            try { $obj = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
            if ($null -eq $obj) { continue }
            $mid = Get-OrchThreadTranscriptMessageId $obj
            if (-not [string]::IsNullOrWhiteSpace($mid) -and $seenIds.ContainsKey($mid)) { continue }
            if (-not [string]::IsNullOrWhiteSpace($mid)) {
                $seenIds[$mid] = $true
                [void]$ids.Add($mid)
            }
            foreach ($text in @(Get-OrchThreadTranscriptToolTexts $obj)) {
                $newTexts += [pscustomobject]@{ Text = [string]$text; Path = [string]$path }
            }
        }
        if ($ids.Count -gt 4000) {
            $keep = New-Object System.Collections.ArrayList
            for ($i = $ids.Count - 4000; $i -lt $ids.Count; $i++) { [void]$keep.Add($ids[$i]) }
            $ids = $keep
        }
        $rec.ids = @($ids.ToArray())
        $cursor.files[$path] = $rec
    }
    foreach ($run in @($Runs)) {
        $hit = ''
        # Explicit bridge address is the highest-precedence owner, before transcript text.
        $address = [string]$run.Address
        if (-not [string]::IsNullOrWhiteSpace($address)) {
            foreach ($row in @($Rows)) {
                if ([string]$row.carrier -ne 'codex') { continue }
                if ([string]$row.address -ieq $address) { $hit = [string]$row.name; break }
            }
        }
        if (-not [string]::IsNullOrWhiteSpace($hit)) {
            $cursor.attributions[[string]$run.Path] = $hit
            $cursor.attributions[[string]$run.Name] = $hit
            if (-not [string]::IsNullOrWhiteSpace([string]$run.TaskFile)) { $cursor.attributions[[string]$run.TaskFile] = $hit }
            continue
        }
        foreach ($key in @([string]$run.Path, [string]$run.Name, [string]$run.TaskFile)) {
            if ([string]::IsNullOrWhiteSpace($key)) { continue }
            if ($cursor.attributions.Contains($key)) { $hit = [string]$cursor.attributions[$key]; break }
        }
        if (-not [string]::IsNullOrWhiteSpace($hit)) { continue }
        $candidates = @([string]$run.TaskFile, [string]$run.Name, [string]$run.Path) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        foreach ($item in @($newTexts)) {
            $text = [string]$item.Text
            $probeText = ($text) -replace '\\\\', '\' -replace '/', '\'
            $found = ''
            foreach ($candidate in @($candidates)) {
                $needle = ([string]$candidate) -replace '/', '\'
                if ($probeText.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $found = $candidate; break }
            }
            if ([string]::IsNullOrWhiteSpace($found)) { continue }
            # The transcript that contains the launch tool_use owns the run. Never pick the
            # first row in the list: that was the live "unknown -> DeepSeek" bug.
            $rowName = ''
            try {
                $fullPath = [IO.Path]::GetFullPath([string]$item.Path)
                if ($pathOwners.ContainsKey($fullPath)) { $rowName = [string]$pathOwners[$fullPath] }
            } catch { }
            if ([string]::IsNullOrWhiteSpace($rowName)) {
                $base = [IO.Path]::GetFileNameWithoutExtension([string]$item.Path).ToLowerInvariant()
                if ($cliOwners.ContainsKey($base)) { $rowName = [string]$cliOwners[$base] }
            }
            if ([string]::IsNullOrWhiteSpace($rowName)) { continue }
            $cursor.attributions[[string]$run.Path] = $rowName
            $cursor.attributions[[string]$run.Name] = $rowName
            if (-not [string]::IsNullOrWhiteSpace([string]$run.TaskFile)) { $cursor.attributions[[string]$run.TaskFile] = $rowName }
            $hit = $rowName
            break
        }
        if ([string]::IsNullOrWhiteSpace($hit)) { $cursor.checkedRuns[[string]$run.Path] = $true }
    }
    $payload = [ordered]@{ version = 1; files = $cursor.files; attributions = $cursor.attributions; checkedRuns = $cursor.checkedRuns }
    try { Write-OrchTextAtomic -Path $cursorPath -Text ((ConvertTo-Json -InputObject $payload -Depth 10) + "`n") } catch { }
    return $cursor.attributions
}

function Get-OrchThreadActorKind {
    param([string] $Root, [string] $Actor, $Rows)
    $a = ([string]$Actor).Trim()
    if ([string]::IsNullOrWhiteSpace($a)) { return 'other' }
    $low = $a.ToLowerInvariant()
    if ($low -in @('cli', 'user', 'user-dashboard', 'orch', 'queue', 'mail', 'fleet', 'status', 'preflight', 'system', 'tester')) { return 'other' }
    if ($low -match 'claude') { return 'claude' }
    foreach ($row in @($Rows)) {
        if ([string]$row.name -ieq $a -or [string]$row.title -ieq $a -or [string]$row.sessionId -ieq $a) {
            if ([string]$row.carrier -ieq 'claude') { return 'claude' }
            if ([string]$row.carrier -ieq 'deepseek') { return 'deepseek' }
        }
    }
    if ($low -in @('orchestrator', 'reviewer', 'manager', 'grandplan', 'deepseek')) { return 'deepseek' }
    if ($low -match 'deepseek|manager|router|orchestrator|reviewer|worker') { return 'deepseek' }
    if ($low -notmatch $script:OrchThreadNamePattern) { return 'other' }
    $messages = @(Read-OrchThreadMessages -Root $Root -Name $low)
    if ($messages.Count -gt 0) {
        foreach ($m in @($messages)) { if ([string]$m.from -eq 'deepseek') { return 'deepseek' } }
        foreach ($m in @($messages)) { if ([string]$m.from -eq 'claude') { return 'claude' } }
    }
    return 'other'
}

function Add-OrchThreadDelegationLine {
    param([string] $Root, [string] $From, [string] $To, [string] $Snippet, [string] $SourceId, [string] $Ref, [string] $WhenUtc = '')
    $text = $From + ' -> ' + $To + ': ' + (Get-OrchThreadSnippet $Snippet 200)
    $extra = @{ delegationFrom = $From; delegationTo = $To; delegationText = (Get-OrchThreadSnippet $Snippet 200) }
    if (-not [string]::IsNullOrWhiteSpace($WhenUtc)) { $extra['delegationUtc'] = $WhenUtc }
    return (Add-OrchThreadSystem -Root $Root -Name 'grandplan' -Text $text -SourceId $SourceId -Ref $Ref -Extra $extra)
}

function Add-OrchThreadEventDelegations {
    param([string] $Root, $Events, $Rows, $Seen)
    $count = 0
    $mapped = @{
        'msg-send' = @('to', 'text'); 'mail.sent' = @('to', 'text')
        'fleet-enqueue' = @('area', 'taskFile'); 'fleet.enqueued' = @('area', 'taskFile')
        'thread-send' = @('name', 'text'); 'thread.send' = @('name', 'text')
        'chat-carry' = @('to', 'text'); 'chat.carry' = @('to', 'text')
    }
    foreach ($evt in @($Events)) {
        $cmd = [string]$evt.cmd
        $seq = [int]$evt.seq
        if ($cmd -eq 'user.chat') {
            $name = [string]$evt.name
            if ([string]::IsNullOrWhiteSpace($name)) { continue }
            $actor = [string]$evt.actor
            $kind = Get-OrchThreadActorKind $Root $actor $Rows
            $from = 'You'
            if ($kind -eq 'claude' -and -not [string]::IsNullOrWhiteSpace($actor)) { $from = $actor }
            elseif ($actor -eq 'grandplan') { $from = 'Grand Orchestrator' }
            $sid = 'delegation:event:' + [string]$seq
            if ($Seen.ContainsKey($sid)) { continue }
            $line = Add-OrchThreadDelegationLine -Root $Root -From $from -To $name -Snippet ([string]$evt.text) `
                -SourceId $sid -Ref $name -WhenUtc ([string]$evt.utc)
            if ([bool]$line.Added) { $Seen[$sid] = $true; $count++ }
            continue
        }
        if (-not $mapped.ContainsKey($cmd)) { continue }
        $toField = $mapped[$cmd][0]
        $textField = $mapped[$cmd][1]
        $to = ''
        foreach ($candidate in @($toField, 'to', 'area', 'name', 'chat', 'target')) {
            if ($null -ne $evt.PSObject.Properties[$candidate] -and -not [string]::IsNullOrWhiteSpace([string]$evt.$candidate)) {
                $to = [string]$evt.$candidate; break
            }
        }
        if ([string]::IsNullOrWhiteSpace($to)) { continue }
        $actor = [string]$evt.actor
        if (($cmd -eq 'mail.sent' -or $cmd -eq 'msg-send') -and
            $null -ne $evt.PSObject.Properties['from'] -and -not [string]::IsNullOrWhiteSpace([string]$evt.from)) {
            $actor = [string]$evt.from
        }
        $kind = Get-OrchThreadActorKind $Root $actor $Rows
        if ($kind -ne 'deepseek' -and $kind -ne 'claude') { continue }
        $from = $actor
        if ($actor -eq 'grandplan') { $from = 'Grand Orchestrator' }
        $snippet = ''
        foreach ($candidate in @($textField, 'text', 'taskFile', 'booking', 'note')) {
            if ($null -ne $evt.PSObject.Properties[$candidate] -and -not [string]::IsNullOrWhiteSpace([string]$evt.$candidate)) {
                $snippet = [string]$evt.$candidate; break
            }
        }
        $sid = 'delegation:event:' + [string]$seq
        if ($Seen.ContainsKey($sid)) { continue }
        $line = Add-OrchThreadDelegationLine -Root $Root -From $from -To $to -Snippet $snippet `
            -SourceId $sid -Ref $to -WhenUtc ([string]$evt.utc)
        if ([bool]$line.Added) { $Seen[$sid] = $true; $count++ }
    }
    return $count
}

function Add-OrchThreadDelegations {
    param([string] $Root, $Events, $Rows, $Seen, [switch] $SkipEvents)
    $count = 0
    $runs = @(Get-OrchThreadBridgeRuns $Root)
    $attribution = @{}
    if ($runs.Count -gt 0) {
        $attribution = Get-OrchThreadRunAttribution -Root $Root -Runs $runs -Rows $Rows
        if (Test-Path function:Get-OrchChatAttributedRunOwners) {
            try { $attribution = Get-OrchChatAttributedRunOwners -Root $Root -Runs $runs -Rows $Rows -Existing $attribution } catch { }
        }
    }
    foreach ($run in @($runs)) {
        $sid = 'delegation:run:' + [string]$run.Name
        if ($Seen.ContainsKey($sid)) { continue }
        $from = 'unattributed'
        foreach ($key in @([string]$run.Path, [string]$run.Name, [string]$run.TaskFile)) {
            if (-not [string]::IsNullOrWhiteSpace($key) -and $attribution.ContainsKey($key)) { $from = [string]$attribution[$key]; break }
        }
        $snippet = Get-OrchThreadTaskSnippet ([string]$run.Task)
        if ([string]::IsNullOrWhiteSpace($snippet)) { $snippet = 'started a bridge run' }
        $when = ''
        if ($run.Start -is [DateTime]) { $when = $run.Start.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture) }
        $ref = [string]$run.Address
        $to = $(if ([string]$run.Provider -eq 'codex') { 'Codex' } else { 'DeepSeek' })
        $line = Add-OrchThreadDelegationLine -Root $Root -From $from -To $to -Snippet $snippet `
            -SourceId $sid -Ref $ref -WhenUtc $when
        if ([bool]$line.Added) { $Seen[$sid] = $true; $count++ }
    }
    if (-not $SkipEvents) { $count += Add-OrchThreadEventDelegations -Root $Root -Events $Events -Rows $Rows -Seen $Seen }
    return $count
}

function Get-OrchThreadDelegations {
    param([string] $Root, [int] $Limit = 50)
    if ($null -eq $script:OrchThreadDelegationsCache) { $script:OrchThreadDelegationsCache = @{} }
    $threadPath = Join-Path (Join-Path (Get-OrchThreadsRoot $Root) 'grandplan') 'thread.jsonl'
    $key = '?'
    try {
        $info = New-Object IO.FileInfo($threadPath)
        if ($info.Exists) { $key = [string]$info.Length + '|' + [string]$info.LastWriteTimeUtc.Ticks }
    } catch { }
    $cacheId = [string]$Root + '|' + [string]$Limit
    $hit = $script:OrchThreadDelegationsCache[$cacheId]
    if ($null -ne $hit -and [string]$hit.Key -eq $key) { return @($hit.Rows) }
    $rows = @()
    foreach ($m in @(Read-OrchThreadMessages -Root $Root -Name 'grandplan')) {
        $extra = $null
        if ($null -ne $m.PSObject.Properties['delegationFrom']) {
            $from = [string]$m.delegationFrom
            $to = ''
            if ($null -ne $m.PSObject.Properties['delegationTo']) { $to = [string]$m.delegationTo }
            $text = [string]$m.text
            if ($null -ne $m.PSObject.Properties['delegationText']) { $text = [string]$m.delegationText }
            $utc = [string]$m.utc
            if ($null -ne $m.PSObject.Properties['delegationUtc'] -and -not [string]::IsNullOrWhiteSpace([string]$m.delegationUtc)) { $utc = [string]$m.delegationUtc }
            $rows += [ordered]@{ utc = $utc; from = $from; to = $to; text = $text; ref = [string]$m.ref }
        }
    }
    if ($Limit -gt 0 -and $rows.Count -gt $Limit) { $rows = @($rows[($rows.Count - $Limit)..($rows.Count - 1)]) }
    [array]::Reverse($rows)
    $script:OrchThreadDelegationsCache[$cacheId] = @{ Key = $key; Rows = @($rows) }
    return @($rows)
}
