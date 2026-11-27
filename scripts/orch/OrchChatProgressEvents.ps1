# OrchChatProgressEvents.ps1 - bounded bridge-event tail reader and the two provider schemas.
# Read-only. Never reads or emits reasoning/thinking, tool input, tool result, stdout or stderr.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:ConvertTo-OrchProgressPublicText)) {
    . (Join-Path $PSScriptRoot 'OrchChatProgressPaths.ps1')
}

$script:OrchProgressEventCache = @{}
$script:OrchProgressEventMaxBytes = 262144
$script:OrchProgressEventMaxLines = 240
$script:OrchProgressEventMaxAttempts = 480

function Get-OrchProgressSafeKey {
    param([string] $Value, [string] $Fallback)
    $v = [string]$Value
    if ($v -match '^[A-Za-z0-9_.:-]{1,80}$') { return $v }
    return $Fallback
}

function Get-OrchProgressToolLabel {
    param([string] $Tool)
    $name = ([string]$Tool).Trim().ToLowerInvariant()
    if ($name -notmatch '^[a-z0-9_.-]{1,32}$') { return [pscustomobject]@{ Name = 'tool'; Category = 'tool' } }
    $category = 'tool'
    switch ($name) {
        'pwsh' { $category = 'shell' }
        'powershell' { $category = 'shell' }
        'bash' { $category = 'shell' }
        'shell' { $category = 'shell' }
        'run_command' { $category = 'shell' }
        'read' { $category = 'read' }
        'read_file' { $category = 'read' }
        'view_file' { $category = 'read' }
        'list_dir' { $category = 'read' }
        'grep_search' { $category = 'read' }
        'find_by_name' { $category = 'read' }
        'write' { $category = 'write' }
        'write_file' { $category = 'write' }
        'edit' { $category = 'edit' }
        'edit_file' { $category = 'edit' }
        'search_web' { $category = 'search' }
        'job_output' { $category = 'job' }
        'job_list' { $category = 'job' }
        'job_kill' { $category = 'job' }
    }
    return [pscustomobject]@{ Name = $name; Category = $category }
}

# Public only when the schema positively says so. An absent recipient/channel is the
# observed provider default; an explicit private/analysis/tool value is never shown.
function Test-OrchProgressPublicFields {
    param($Object)
    if ($null -eq $Object) { return $false }
    $recipient = ([string](Get-OrchProgressProp $Object 'recipient' '')).Trim().ToLowerInvariant()
    if (-not [string]::IsNullOrWhiteSpace($recipient) -and $recipient -notin @('user', 'all', 'public')) { return $false }
    $channel = ([string](Get-OrchProgressProp $Object 'channel' '')).Trim().ToLowerInvariant()
    if (-not [string]::IsNullOrWhiteSpace($channel) -and $channel -notin @('public', 'commentary', 'final')) { return $false }
    $phase = ([string](Get-OrchProgressProp $Object 'phase' '')).Trim().ToLowerInvariant()
    if (-not [string]::IsNullOrWhiteSpace($phase) -and $phase -notin @('public', 'commentary', 'final')) { return $false }
    return $true
}

function New-OrchProgressUpdate {
    param([string] $Provider, [string] $RunId, [string] $Thread, [string] $Title,
        [string] $Key, [string] $Utc, [string] $Status, [string] $Text)
    $body = ConvertTo-OrchProgressPublicText $Text
    if ([string]::IsNullOrWhiteSpace($body)) { return $null }
    $sid = 'progress:' + $Provider + ':' + $RunId + ':' + $Key
    $safeTitle = ConvertTo-OrchProgressPublicText $Title $script:OrchProgressTitleMax
    return [pscustomobject][ordered]@{
        id = $sid; sourceId = $sid; utc = $Utc; from = 'system'
        provider = $Provider; sourceChat = $Thread; sourceTitle = $safeTitle
        kind = 'progress'; status = $Status; text = $body
        derived = $true; canAuthorize = $false; runId = $RunId
    }
}

function Get-OrchProgressEventUtc {
    param($Event, [string] $Provider, [string] $StartedUtc)
    if ($Provider -eq 'deepseek') {
        $own = ConvertTo-OrchProgressUtc ([string](Get-OrchProgressProp $Event 'utc' ''))
        if ($null -ne $own) { return (Format-OrchProgressUtc $own) }
    }
    # Codex events carry no per-event time. The stamped run start is stable and honest;
    # activity ages use the event file's last-write time, never an invented new clock.
    if (-not [string]::IsNullOrWhiteSpace($StartedUtc)) { return $StartedUtc }
    return (Format-OrchProgressUtc ([DateTime]::UtcNow))
}

function ConvertTo-OrchProgressDeepSeekUpdates {
    param($Events, [string] $RunId, [string] $Thread, [string] $Title, [string] $StartedUtc)
    $updates = @()
    $orders = @()
    $finals = @{}
    $toolByCall = @{}
    foreach ($e in @($Events)) {
        if ($null -eq $e) { continue }
        $type = [string](Get-OrchProgressProp $e 'type' '')
        if ($type -eq 'final') {
            if (-not (Test-OrchProgressPublicFields $e)) { continue }
            $pub = ConvertTo-OrchProgressPublicText ([string](Get-OrchProgressProp $e 'text' ''))
            if (-not [string]::IsNullOrWhiteSpace($pub)) { $finals[$pub] = $true }
        } elseif ($type -eq 'tool_call') {
            $callId = [string](Get-OrchProgressProp $e 'callId' '')
            if (-not [string]::IsNullOrWhiteSpace($callId)) {
                $tool = Get-OrchProgressToolLabel ([string](Get-OrchProgressProp $e 'tool' ''))
                $toolByCall[$callId] = $tool
            }
        }
    }
    $seenFinal = @{}
    for ($i = 0; $i -lt @($Events).Count; $i++) {
        $e = @($Events)[$i]
        if ($null -eq $e) { continue }
        $type = [string](Get-OrchProgressProp $e 'type' '')
        $utc = Get-OrchProgressEventUtc $e 'deepseek' $StartedUtc
        if ($type -eq 'tool_call') {
            $callId = [string](Get-OrchProgressProp $e 'callId' '')
            $tool = Get-OrchProgressToolLabel ([string](Get-OrchProgressProp $e 'tool' ''))
            $key = 'call:' + (Get-OrchProgressSafeKey $callId ('line' + [string]$i)) + ':start'
            $text = 'Tool started: ' + $tool.Name + ' (' + $tool.Category + ')'
            $u = New-OrchProgressUpdate 'deepseek' $RunId $Thread $Title $key $utc 'started' $text
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        if ($type -eq 'tool_result') {
            $callId = [string](Get-OrchProgressProp $e 'callId' '')
            $tool = $null
            if (-not [string]::IsNullOrWhiteSpace($callId) -and $toolByCall.ContainsKey($callId)) { $tool = $toolByCall[$callId] }
            if ($null -eq $tool) { $tool = [pscustomobject]@{ Name = 'tool'; Category = 'tool' } }
            $key = 'call:' + (Get-OrchProgressSafeKey $callId ('line' + [string]$i)) + ':end'
            $text = 'Tool returned: ' + $tool.Name + ' (' + $tool.Category + ')'
            $u = New-OrchProgressUpdate 'deepseek' $RunId $Thread $Title $key $utc 'completed' $text
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        if ($type -eq 'text') {
            if (-not (Test-OrchProgressPublicFields $e)) { continue }
            $pub = ConvertTo-OrchProgressPublicText ([string](Get-OrchProgressProp $e 'text' ''))
            if ([string]::IsNullOrWhiteSpace($pub) -or $finals.ContainsKey($pub)) { continue }
            $key = 'text:' + [string]$i
            $u = New-OrchProgressUpdate 'deepseek' $RunId $Thread $Title $key $utc 'commentary' $pub
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        if ($type -eq 'final') {
            if (-not (Test-OrchProgressPublicFields $e)) { continue }
            $pub = ConvertTo-OrchProgressPublicText ([string](Get-OrchProgressProp $e 'text' ''))
            if ([string]::IsNullOrWhiteSpace($pub) -or $seenFinal.ContainsKey($pub)) { continue }
            $seenFinal[$pub] = $true
            $key = 'final:' + [string]$i
            $u = New-OrchProgressUpdate 'deepseek' $RunId $Thread $Title $key $utc 'final' $pub
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        # thinking/status/session and every unknown type are deliberately ignored.
    }
    return (Sort-OrchProgressUpdates $updates $orders)
}

function ConvertTo-OrchProgressCodexUpdates {
    param($Events, [string] $RunId, [string] $Thread, [string] $Title, [string] $StartedUtc)
    $updates = @()
    $orders = @()
    for ($i = 0; $i -lt @($Events).Count; $i++) {
        $e = @($Events)[$i]
        if ($null -eq $e) { continue }
        $type = [string](Get-OrchProgressProp $e 'type' '')
        $utc = Get-OrchProgressEventUtc $e 'codex' $StartedUtc
        if ($type -eq 'turn.completed') {
            $key = 'turn:' + [string]$i + ':finished'
            $u = New-OrchProgressUpdate 'codex' $RunId $Thread $Title $key $utc 'turn-finished' `
                'Codex turn finished; the thread collector validates the final result.'
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        if ($type -ne 'item.started' -and $type -ne 'item.completed') { continue }
        $item = Get-OrchProgressProp $e 'item' $null
        if ($null -eq $item) { continue }
        $itemType = [string](Get-OrchProgressProp $item 'type' '')
        $itemId = Get-OrchProgressSafeKey ([string](Get-OrchProgressProp $item 'id' '')) ('line' + [string]$i)
        if ($itemType -eq 'agent_message') {
            if ($type -ne 'item.completed') { continue }
            if (-not (Test-OrchProgressPublicFields $item)) { continue }
            $pub = ConvertTo-OrchProgressPublicText ([string](Get-OrchProgressProp $item 'text' ''))
            if ([string]::IsNullOrWhiteSpace($pub)) { continue }
            $key = 'item:' + $itemId + ':message'
            $u = New-OrchProgressUpdate 'codex' $RunId $Thread $Title $key $utc 'commentary' $pub
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        $label = ''
        $category = ''
        switch ($itemType) {
            'command_execution' { $label = 'command execution'; $category = 'shell' }
            'file_change' { $label = 'file change'; $category = 'write' }
            'mcp_tool_call' { $label = 'mcp tool'; $category = 'tool' }
            'web_search' { $label = 'web search'; $category = 'search' }
        }
        if ([string]::IsNullOrWhiteSpace($label)) { continue }
        if ($type -eq 'item.started') {
            $key = 'item:' + $itemId + ':tool:started'
            $u = New-OrchProgressUpdate 'codex' $RunId $Thread $Title $key $utc 'started' `
                ('Tool started: ' + $label + ' (' + $category + ')')
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        $status = 'completed'
        $suffix = ''
        $exitRaw = Get-OrchProgressProp $item 'exit_code' $null
        if ($null -ne $exitRaw) {
            $exit = 0
            if ([int]::TryParse([string]$exitRaw, [ref]$exit)) {
                $suffix = ' exit ' + [string]$exit
                if ($exit -ne 0) { $status = 'failed' }
            }
        }
        $key = 'item:' + $itemId + ':tool:completed'
        $u = New-OrchProgressUpdate 'codex' $RunId $Thread $Title $key $utc $status `
            ('Tool finished: ' + $label + ' (' + $category + ')' + $suffix)
        if ($null -ne $u) { $updates += $u; $orders += $i }
    }
    return (Sort-OrchProgressUpdates $updates $orders)
}

function ConvertTo-OrchProgressAgyUpdates {
    param($Events, [string] $RunId, [string] $Thread, [string] $Title, [string] $StartedUtc)
    $updates = @()
    $orders = @()
    for ($i = 0; $i -lt @($Events).Count; $i++) {
        $e = @($Events)[$i]
        if ($null -eq $e) { continue }
        $evName = [string](Get-OrchProgressProp $e 'event' '')
        $utc = Get-OrchProgressEventUtc $e 'antigravity' $StartedUtc
        if ($evName -eq 'result') {
            $res = Get-OrchProgressProp $e 'result' $null
            $resStatus = ([string](Get-OrchProgressProp $res 'status' '')).ToUpperInvariant()
            $status = if ($resStatus -eq 'ERROR' -or $resStatus -eq 'FAILED') { 'failed' } else { 'turn-finished' }
            $msg = if ($status -eq 'failed') { 'Antigravity turn reported an error; the thread collector validates the final result.' } else { 'Antigravity turn finished; the thread collector validates the final result.' }
            $key = 'turn:' + [string]$i + ':finished'
            $u = New-OrchProgressUpdate 'antigravity' $RunId $Thread $Title $key $utc $status $msg
            if ($null -ne $u) { $updates += $u; $orders += $i }
            continue
        }
        if ($evName -ne 'step_update') { continue }
        $su = Get-OrchProgressProp $e 'step_update' $null
        if ($null -eq $su) { continue }
        $stepType = ([string](Get-OrchProgressProp $su 'step_type' '')).ToLowerInvariant()
        $stepState = ([string](Get-OrchProgressProp $su 'state' '')).ToUpperInvariant()
        $stepIdx = Get-OrchProgressSafeKey ([string](Get-OrchProgressProp $su 'step_index' '')) ('line' + [string]$i)
        if ($stepType -eq 'tool') {
            $tool = Get-OrchProgressToolLabel ([string](Get-OrchProgressProp $su 'tool_name' ''))
            if ($stepState -eq 'ACTIVE') {
                $key = 'step:' + $stepIdx + ':tool:started'
                $u = New-OrchProgressUpdate 'antigravity' $RunId $Thread $Title $key $utc 'started' `
                    ('Tool started: ' + $tool.Name + ' (' + $tool.Category + ')')
                if ($null -ne $u) { $updates += $u; $orders += $i }
            } elseif ($stepState -eq 'DONE') {
                $key = 'step:' + $stepIdx + ':tool:completed'
                $u = New-OrchProgressUpdate 'antigravity' $RunId $Thread $Title $key $utc 'completed' `
                    ('Tool finished: ' + $tool.Name + ' (' + $tool.Category + ')')
                if ($null -ne $u) { $updates += $u; $orders += $i }
            }
            continue
        }
        if ($stepType -eq 'agent_response' -and $stepState -eq 'DONE') {
            if (-not (Test-OrchProgressPublicFields $su)) { continue }
            $pub = ConvertTo-OrchProgressPublicText ([string](Get-OrchProgressProp $su 'text_delta' ''))
            if ([string]::IsNullOrWhiteSpace($pub)) { continue }
            $key = 'step:' + $stepIdx + ':message'
            $u = New-OrchProgressUpdate 'antigravity' $RunId $Thread $Title $key $utc 'commentary' $pub
            if ($null -ne $u) { $updates += $u; $orders += $i }
        }
    }
    return (Sort-OrchProgressUpdates $updates $orders)
}

function Sort-OrchProgressUpdates {
    param($Updates, $Orders)
    $rows = @()
    for ($i = 0; $i -lt @($Updates).Count; $i++) {
        $rows += [pscustomobject]@{ Update = $Updates[$i]; Order = [int]$Orders[$i] }
    }
    $sorted = @($rows | Sort-Object -Property @{ Expression = { [string]$_.Update.utc } }, @{ Expression = { [int]$_.Order } })
    return @($sorted | ForEach-Object { $_.Update })
}

function Read-OrchProgressEventFile {
    param([string] $RunDir, [string] $Provider, [string] $RunId, [string] $Thread, [string] $Title,
        [string] $StartedUtc, [int] $MaxBytes = 0, [int] $MaxLines = 0)
    if ($MaxBytes -le 0) { $MaxBytes = $script:OrchProgressEventMaxBytes }
    if ($MaxLines -le 0) { $MaxLines = $script:OrchProgressEventMaxLines }
    $empty = [pscustomobject]@{
        Updates = @(); Stats = [pscustomobject]@{ BytesRead = [long]0; LinesAttempted = 0; LinesParsed = 0; FileLength = [long]0 }
        FileLastWriteUtc = ''; Error = ''
    }
    if ([string]::IsNullOrWhiteSpace($RunDir) -or -not [IO.Directory]::Exists($RunDir)) { return $empty }
    $path = Join-Path $RunDir 'events.ndjson'
    if (-not (Test-OrchProgressSafePath -Root $RunDir -Path $path)) { return $empty }
    $fs = $null
    try {
        $before = [IO.FileInfo]$path
        $lengthBefore = [long]$before.Length
        $createdBefore = [long]$before.CreationTimeUtc.Ticks
        $writeBefore = [long]$before.LastWriteTimeUtc.Ticks
        if ($lengthBefore -le 0) { return $empty }
        $cacheKey = ([IO.Path]::GetFullPath($path).ToLowerInvariant() + '|' + [string]$lengthBefore + '|' +
            [string]$createdBefore + '|' + [string]$writeBefore + '|' + [string]$MaxBytes + '|' +
            [string]$MaxLines + '|' + $Provider + '|' + $RunId + '|' + $Thread + '|' + $Title)
        $hit = $script:OrchProgressEventCache[$cacheKey]
        if ($null -ne $hit) { return $hit }
        $fs = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $length = [long]$fs.Length
        if ($length -le 0) { return $empty }
        $take = [Math]::Min([long]$MaxBytes, $length)
        $start = $length - $take
        $null = $fs.Seek($start, [IO.SeekOrigin]::Begin)
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
        $text = (New-Object Text.UTF8Encoding($false, $false)).GetString($bytes, 0, $read)
        if ($start -eq 0) { $text = $text.TrimStart([char]0xFEFF) }
        if ($start -gt 0) {
            $nl = $text.IndexOf([char]10)
            if ($nl -lt 0) { return $empty }
            $text = $text.Substring($nl + 1)
        }
        # A final line without a newline is still being written. It is skipped now and
        # parsed on the poll that first sees its newline; no partial JSON is ever accepted.
        $complete = $text.EndsWith("`n")
        $parts = @($text -split "`n")
        if (-not $complete) {
            if ($parts.Count -le 1) { $parts = @() }
            else { $parts = @($parts[0..($parts.Count - 2)]) }
        }
        $events = @()
        $attempts = 0
        for ($i = $parts.Count - 1; $i -ge 0; $i--) {
            $line = ([string]$parts[$i]).Trim()
            if ([string]::IsNullOrWhiteSpace($line)) { continue }
            if ($attempts -ge $script:OrchProgressEventMaxAttempts) { break }
            $attempts++
            try {
                $obj = ConvertFrom-Json -InputObject $line -ErrorAction Stop
                if ($null -ne $obj) { $events = @($obj) + $events }
            } catch { }
            if ($events.Count -ge $MaxLines) { break }
        }
        $updates = @()
        if ($Provider -eq 'deepseek') {
            $updates = @(ConvertTo-OrchProgressDeepSeekUpdates -Events $events -RunId $RunId -Thread $Thread -Title $Title -StartedUtc $StartedUtc)
        } elseif ($Provider -eq 'codex') {
            $updates = @(ConvertTo-OrchProgressCodexUpdates -Events $events -RunId $RunId -Thread $Thread -Title $Title -StartedUtc $StartedUtc)
        } elseif ($Provider -eq 'antigravity') {
            $updates = @(ConvertTo-OrchProgressAgyUpdates -Events $events -RunId $RunId -Thread $Thread -Title $Title -StartedUtc $StartedUtc)
        }
        $after = [IO.FileInfo]$path
        $stable = ($after.Length -eq $lengthBefore -and [long]$after.CreationTimeUtc.Ticks -eq $createdBefore -and
            [long]$after.LastWriteTimeUtc.Ticks -eq $writeBefore)
        $result = [pscustomobject]@{
            Updates = @($updates)
            Stats = [pscustomobject]@{
                BytesRead = [long]$read; LinesAttempted = $attempts; LinesParsed = $events.Count; FileLength = [long]$length
            }
            FileLastWriteUtc = (Format-OrchProgressUtc $before.LastWriteTimeUtc)
            Error = ''
        }
        if ($stable) {
            if ($script:OrchProgressEventCache.Count -gt 64) { $script:OrchProgressEventCache = @{} }
            $script:OrchProgressEventCache[$cacheKey] = $result
        }
        return $result
    } catch {
        return [pscustomobject]@{
            Updates = @(); Stats = [pscustomobject]@{ BytesRead = [long]0; LinesAttempted = 0; LinesParsed = 0; FileLength = [long]0 }
            FileLastWriteUtc = ''; Error = 'events unavailable'
        }
    } finally { if ($null -ne $fs) { $fs.Dispose() } }
}
