# OrchCodexRollout.ps1 - bounded, cache-friendly reader for one Codex desktop rollout.
# FileShare.ReadWrite is mandatory: the desktop app writes while the page reads. Only
# complete lines are parsed, malformed lines are skipped, and system/developer/tool text
# is never turned into a human message. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Save-OrchChatMediaBytes)) { . (Join-Path $PSScriptRoot 'OrchChatMedia.ps1') }
if (-not (Test-Path function:Get-OrchCodexMessageMedia)) { . (Join-Path $PSScriptRoot 'OrchCodexMedia.ps1') }
if (-not (Test-Path function:Get-OrchCodexValue)) {
    function Get-OrchCodexValue {
        param($Object, [string] $Name, $Default = $null)
        if ($null -eq $Object) { return $Default }
        if ($Object -is [System.Collections.IDictionary]) {
            if ($Object.Contains($Name)) { return $Object[$Name] }
            return $Default
        }
        $p = $Object.PSObject.Properties[$Name]
        if ($null -eq $p) { return $Default }
        return $p.Value
    }
}

$script:OrchCodexHeadBytes = [long]524288
$script:OrchCodexTailBytes = [long]524288
$script:OrchCodexMaxMessages = 12
$script:OrchCodexMaxMessageChars = 4000
$script:OrchCodexStats = [pscustomobject]@{
    TranscriptBytesRead = [long]0; TranscriptHeadBytesRead = [long]0; IndexBytesRead = [long]0
    CacheHits = 0; CacheMisses = 0; Rows = 0; SkippedNoRollout = 0; ReaderErrors = 0
    MediaStaged = 0; MediaRejected = 0
}
# Set for the duration of a Read-OrchCodexRollout call. Media is only extracted after the
# rollout proves it belongs to the requested repository, so off-project bytes are never
# copied or cached. Empty root means media extraction is off.
$script:OrchCodexMediaRoot = ''
$script:OrchCodexMediaProject = ''
$script:OrchCodexMediaAllowed = $false

function ConvertTo-OrchCodexIsoText {
    param($Value)
    if ($Value -is [DateTime]) {
        return ([DateTime]$Value).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
    }
    return [string]$Value
}

function ConvertTo-OrchCodexStamp {
    param($Value)
    if ($Value -is [DateTime]) { return ([DateTime]$Value).ToUniversalTime() }
    $Text = [string]$Value
    if ([string]::IsNullOrWhiteSpace($Text)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($Text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

function Format-OrchCodexStamp {
    param([DateTime] $Value)
    if ($Value -eq [DateTime]::MinValue) { return '' }
    return $Value.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchCodexBriefLine {
    param([string] $Text, [int] $Max = 200)
    foreach ($line in @(([string]$Text) -split "`r?`n")) {
        $t = $line.Trim()
        if (-not [string]::IsNullOrWhiteSpace($t)) {
            if ($t.Length -gt $Max) { $t = $t.Substring(0, $Max).TrimEnd() }
            return $t
        }
    }
    return ''
}

function Test-OrchCodexHumanUserText {
    param($Payload, [string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $false }
    $meta = Get-OrchCodexValue $Payload 'internal_chat_message_metadata_passthrough' $null
    $items = @(Get-OrchCodexValue $meta 'content_item_metadata' @())
    if ($items.Count -gt 0) {
        foreach ($item in @($items)) {
            $provenance = Get-OrchCodexValue $item 'provenance' $null
            if ([string](Get-OrchCodexValue $provenance 'type' '') -eq 'user') { return $true }
        }
        return $false
    }
    $trim = $Text.TrimStart()
    if ($trim.StartsWith('<environment_context>', [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($trim.StartsWith('<user_instructions>', [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($trim.StartsWith('# AGENTS.md instructions', [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($trim.StartsWith('<INSTRUCTIONS>', [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ($trim.StartsWith('<external_codex', [StringComparison]::OrdinalIgnoreCase)) { return $false }
    return $true
}

function Get-OrchCodexContentText {
    param($Content)
    if ($null -eq $Content) { return '' }
    if ($Content -is [string]) { return [string]$Content }
    $text = ''
    foreach ($part in @($Content)) {
        if ($null -eq $part) { continue }
        $type = ([string](Get-OrchCodexValue $part 'type' '')).ToLowerInvariant()
        if ($type -notin @('text', 'output_text', 'input_text')) { continue }
        $value = [string](Get-OrchCodexValue $part 'text' '')
        if (-not [string]::IsNullOrWhiteSpace($value)) { $text += $value }
    }
    return $text
}

function New-OrchCodexRolloutRecord {
    param([string] $Path)
    return [ordered]@{
        path = $Path; size = [long]0; offset = [long]0; mtimeTicks = [long]0
        cwd = ''; firstUser = ''; model = ''; tokens = [long]0; tokensKnown = $false
        tokenInput = [long]0; tokenOutput = [long]0; tokenCached = [long]0; tokenReasoning = [long]0
        state = 'idle'; status = ''; turns = 0; lastUtc = ''; lastStartUtc = ''; lastEndUtc = ''
        lastMessageUtc = ''; messages = @(); malformed = 0; archivedKnown = $false
        lineCount = 0; mediaBlocked = 0
    }
}

function Copy-OrchCodexStoredRecord {
    param($Stored, [string] $Path)
    $record = New-OrchCodexRolloutRecord $Path
    if ($null -eq $Stored) { return $record }
    foreach ($key in @('size', 'offset', 'mtimeTicks', 'cwd', 'firstUser', 'model', 'tokens', 'tokensKnown',
        'tokenInput', 'tokenOutput', 'tokenCached', 'tokenReasoning', 'state', 'status', 'turns',
        'lastUtc', 'lastStartUtc', 'lastEndUtc', 'lastMessageUtc', 'malformed', 'archivedKnown', 'lineCount', 'mediaBlocked')) {
        $value = Get-OrchCodexValue $Stored $key $null
        if ($null -ne $value) { $record[$key] = $value }
    }
    $messages = @()
    foreach ($m in @(Get-OrchCodexValue $Stored 'messages' @())) {
        if ($null -eq $m) { continue }
        $messages += [ordered]@{
            id = [string](Get-OrchCodexValue $m 'id' ''); from = [string](Get-OrchCodexValue $m 'from' '')
            text = [string](Get-OrchCodexValue $m 'text' ''); utc = [string](Get-OrchCodexValue $m 'utc' '')
            channel = [string](Get-OrchCodexValue $m 'channel' '')
            recipient = [string](Get-OrchCodexValue $m 'recipient' '')
            final = [bool](Get-OrchCodexValue $m 'final' $false)
            media = @(Get-OrchCodexValue $m 'media' @())
        }
    }
    $record.messages = @($messages)
    return $record
}

function Add-OrchCodexMessage {
    param($Record, [string] $Id, [string] $From, [string] $Text, [string] $Utc,
        [string] $Channel = '', [string] $Recipient = '', [bool] $Final = $false, $Media = @())
    if ([string]::IsNullOrWhiteSpace($Text) -and @($Media).Count -eq 0) { return }
    if ($Text.Length -gt $script:OrchCodexMaxMessageChars) { $Text = $Text.Substring(0, $script:OrchCodexMaxMessageChars) + '...' }
    foreach ($m in @($Record.messages)) {
        if (-not [string]::IsNullOrWhiteSpace($Id) -and [string]$m.id -ceq $Id) { return }
    }
    $Record.messages = @($Record.messages) + @([ordered]@{
        id = $Id; from = $From; text = $Text; utc = $Utc
        channel = [string]$Channel; recipient = [string]$Recipient; final = [bool]$Final
        media = @($Media)
    })
    if (@($Record.messages).Count -gt $script:OrchCodexMaxMessages) {
        $Record.messages = @($Record.messages | Select-Object -Last $script:OrchCodexMaxMessages)
    }
    if ($From -eq 'codex') {
        $Record.status = Get-OrchCodexBriefLine $Text
    }
    $stamp = ConvertTo-OrchCodexStamp $Utc
    if ($stamp -ne [DateTime]::MinValue) {
        $current = ConvertTo-OrchCodexStamp ([string]$Record.lastMessageUtc)
        if ($current -eq [DateTime]::MinValue -or $stamp -gt $current) { $Record.lastMessageUtc = Format-OrchCodexStamp $stamp }
    }
}

function Set-OrchCodexTokenTotal {
    param($Record, $Usage)
    if ($null -eq $Usage) { return }
    $input = [long](Get-OrchCodexValue $Usage 'input_tokens' 0)
    $output = [long](Get-OrchCodexValue $Usage 'output_tokens' 0)
    $cached = [long](Get-OrchCodexValue $Usage 'cached_input_tokens' 0)
    $reasoning = [long](Get-OrchCodexValue $Usage 'reasoning_output_tokens' 0)
    $total = Get-OrchCodexValue $Usage 'total_tokens' $null
    if ($null -eq $total) { $total = $input + $output }
    $Record.tokensKnown = $true
    $Record.tokens = [long]$total
    $Record.tokenInput = $input; $Record.tokenOutput = $output
    $Record.tokenCached = $cached; $Record.tokenReasoning = $reasoning
}

function Get-OrchCodexHumanContentText {
    param($Payload)
    $content = Get-OrchCodexValue $Payload 'content' ''
    if ($null -eq $content) { return '' }
    if ($content -is [string]) {
        if (Test-OrchCodexHumanUserText $Payload ([string]$content)) { return [string]$content }
        return ''
    }
    $meta = Get-OrchCodexValue $Payload 'internal_chat_message_metadata_passthrough' $null
    $items = @(Get-OrchCodexValue $meta 'content_item_metadata' @())
    $out = ''
    $index = 0
    foreach ($part in @($content)) {
        if ($null -eq $part) { $index++; continue }
        $type = ([string](Get-OrchCodexValue $part 'type' '')).ToLowerInvariant()
        $value = [string](Get-OrchCodexValue $part 'text' '')
        $accepted = $false
        if ($type -in @('text', 'input_text', 'output_text') -and -not [string]::IsNullOrWhiteSpace($value)) {
            if ($items.Count -gt 0) {
                if ($index -lt $items.Count) {
                    $provenance = Get-OrchCodexValue $items[$index] 'provenance' $null
                    $accepted = ([string](Get-OrchCodexValue $provenance 'type' '') -eq 'user')
                }
            } else {
                $accepted = Test-OrchCodexHumanUserText $Payload $value
            }
        }
        if ($accepted) { $out += $value }
        $index++
    }
    return $out
}

function Test-OrchCodexVisibleAssistant {
    param($Payload)
    if ($null -eq $Payload) { return $true }
    $channel = ([string](Get-OrchCodexValue $Payload 'channel' '')).ToLowerInvariant()
    $recipient = ([string](Get-OrchCodexValue $Payload 'recipient' '')).ToLowerInvariant()
    $phase = ([string](Get-OrchCodexValue $Payload 'phase' '')).ToLowerInvariant()
    if ($recipient -and $recipient -notin @('all', 'user')) { return $false }
    if ($channel -in @('analysis', 'reasoning', 'tool', 'tool_call', 'thinking', 'hidden')) { return $false }
    if ($phase -in @('analysis', 'reasoning')) { return $false }
    return $true
}

function Add-OrchCodexRolloutLine {
    param($Record, [string] $Line)
    $text = ([string]$Line).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return }
    $Record.lineCount = [int]$Record.lineCount + 1
    try { $event = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $Record.malformed++; return }
    if ($null -eq $event) { $Record.malformed++; return }
    $type = ([string](Get-OrchCodexValue $event 'type' '')).ToLowerInvariant()
    $stamp = ConvertTo-OrchCodexIsoText (Get-OrchCodexValue $event 'timestamp' '')
    if ($type -eq 'session_meta') {
        $payload = Get-OrchCodexValue $event 'payload' $null
        $cwd = [string](Get-OrchCodexValue $payload 'cwd' '')
        if (-not [string]::IsNullOrWhiteSpace($cwd)) { $Record.cwd = $cwd }
        return
    }
    if ($type -eq 'turn_context') {
        $payload = Get-OrchCodexValue $event 'payload' $null
        $model = [string](Get-OrchCodexValue $payload 'model' '')
        if (-not [string]::IsNullOrWhiteSpace($model)) { $Record.model = $model }
        if ([string]::IsNullOrWhiteSpace([string]$Record.cwd)) {
            $cwd = [string](Get-OrchCodexValue $payload 'cwd' '')
            if (-not [string]::IsNullOrWhiteSpace($cwd)) { $Record.cwd = $cwd }
        }
        return
    }
    if ($type -eq 'event_msg') {
        $payload = Get-OrchCodexValue $event 'payload' $null
        $ptype = ([string](Get-OrchCodexValue $payload 'type' '')).ToLowerInvariant()
        if ($ptype -eq 'task_started') {
            $Record.lastStartUtc = $stamp
            if ($stamp) { $Record.lastUtc = $stamp }
            return
        }
        if ($ptype -eq 'task_complete') {
            $Record.lastEndUtc = $stamp
            $Record.turns = [int]$Record.turns + 1
            $last = [string](Get-OrchCodexValue $payload 'last_agent_message' '')
            if (-not [string]::IsNullOrWhiteSpace($last)) {
                if ([string]::IsNullOrWhiteSpace([string]$Record.status)) {
                    $Record.status = Get-OrchCodexBriefLine $last
                }
                # Mark the visible assistant update that matches the completed turn. A
                # later analysis/tool item never matches, so it can never be surfaced.
                for ($mi = @($Record.messages).Count - 1; $mi -ge 0; $mi--) {
                    $candidate = $Record.messages[$mi]
                    if ([string]$candidate.from -ne 'codex') { continue }
                    if ([string]$candidate.text -eq $last -or $last.StartsWith([string]$candidate.text)) {
                        $candidate.final = $true
                        break
                    }
                }
            }
            if ($stamp) { $Record.lastUtc = $stamp }
            return
        }
        if ($ptype -eq 'turn_aborted') {
            $Record.lastEndUtc = $stamp
            if ($stamp) { $Record.lastUtc = $stamp }
            return
        }
        if ($ptype -eq 'token_count') {
            $info = Get-OrchCodexValue $payload 'info' $null
            Set-OrchCodexTokenTotal $Record (Get-OrchCodexValue $info 'total_token_usage' $null)
            return
        }
        if ($ptype -eq 'thread_settings_applied') {
            $settings = Get-OrchCodexValue $payload 'thread_settings' $null
            $model = [string](Get-OrchCodexValue $settings 'model' '')
            if (-not [string]::IsNullOrWhiteSpace($model)) { $Record.model = $model }
            return
        }
        return
    }
    if ($type -eq 'token_usage_record') {
        $payload = Get-OrchCodexValue $event 'payload' $null
        $usage = Get-OrchCodexValue $payload 'thread_token_usage' (Get-OrchCodexValue $payload 'turn_token_usage' $null)
        if ($null -eq $usage) { $usage = Get-OrchCodexValue $payload 'usage' $null }
        Set-OrchCodexTokenTotal $Record $usage
        return
    }
    if ($type -ne 'response_item') { return }
    $payload = Get-OrchCodexValue $event 'payload' $null
    $ptype = ([string](Get-OrchCodexValue $payload 'type' '')).ToLowerInvariant()
    if ($ptype -ne 'message') { return }
    $role = ([string](Get-OrchCodexValue $payload 'role' '')).ToLowerInvariant()
    if ($role -notin @('user', 'assistant')) { return }
    $id = [string](Get-OrchCodexValue $payload 'id' '')
    if ([string]::IsNullOrWhiteSpace($id)) { $id = 'line-' + [string]$Record.lineCount }
    if ($role -eq 'user') {
        $body = Get-OrchCodexHumanContentText $payload
        $media = @(Get-OrchCodexMessageMedia $Record $payload 'user' $body)
        if ([string]::IsNullOrWhiteSpace($body) -and $media.Count -eq 0) { return }
        if ([string]::IsNullOrWhiteSpace([string]$Record.firstUser) -and -not [string]::IsNullOrWhiteSpace($body)) {
            $first = $body.Trim()
            if ($first.Length -gt 1500) { $first = $first.Substring(0, 1500) }
            $Record.firstUser = $first
        }
        Add-OrchCodexMessage $Record $id 'user' $body $stamp '' '' $false $media
        return
    }
    if (-not (Test-OrchCodexVisibleAssistant $payload)) { return }
    $body = Get-OrchCodexContentText (Get-OrchCodexValue $payload 'content' '')
    $channel = ([string](Get-OrchCodexValue $payload 'channel' '')).ToLowerInvariant()
    $recipient = ([string](Get-OrchCodexValue $payload 'recipient' '')).ToLowerInvariant()
    $media = @(Get-OrchCodexMessageMedia $Record $payload 'assistant' $body)
    Add-OrchCodexMessage $Record $id 'codex' $body $stamp $channel $recipient $false $media
}

function Complete-OrchCodexFinalFlags {
    param($Record)
    $status = [string]$Record.status
    if ([string]::IsNullOrWhiteSpace($status) -or [int]$Record.turns -le 0) { return }
    foreach ($m in @($Record.messages)) { if ([bool]$m.final) { return } }
    for ($i = @($Record.messages).Count - 1; $i -ge 0; $i--) {
        $m = $Record.messages[$i]
        if ([string]$m.from -ne 'codex') { continue }
        if ([string]$m.text -eq $status -or $status.StartsWith([string]$m.text)) { $m.final = $true }
        return
    }
}

function Read-OrchCodexBytes {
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
    $result.Text = (New-Object Text.UTF8Encoding($false, $false)).GetString($bytes, 0, $read)
    return $result
}

function Update-OrchCodexRecordState {
    param($Record)
    $start = ConvertTo-OrchCodexStamp ([string]$Record.lastStartUtc)
    $end = ConvertTo-OrchCodexStamp ([string]$Record.lastEndUtc)
    $Record.state = $(if ($start -ne [DateTime]::MinValue -and ($end -eq [DateTime]::MinValue -or $start -gt $end)) { 'working' } else { 'idle' })
    $last = ConvertTo-OrchCodexStamp ([string]$Record.lastMessageUtc)
    $lifecycle = $start
    if ($end -gt $lifecycle) { $lifecycle = $end }
    if ($lifecycle -gt $last) { $last = $lifecycle }
    if ($last -ne [DateTime]::MinValue) { $Record.lastUtc = Format-OrchCodexStamp $last }
}

$script:OrchCodexAppendBytes = [long]524288

function Add-OrchCodexCompleteText {
    param($Record, [string] $Text)
    if ([string]::IsNullOrEmpty($Text)) { return [long]0 }
    $lastLf = $Text.LastIndexOf([char]10)
    if ($lastLf -lt 0) { return [long]0 }
    $complete = $Text.Substring(0, $lastLf + 1)
    foreach ($line in @($complete -split "`n")) { Add-OrchCodexRolloutLine $Record ([string]$line) }
    return [long](New-Object Text.UTF8Encoding($false)).GetByteCount($complete)
}

function Read-OrchCodexRollout {
    param([string] $Path, $Stored = $null, [string] $RepoPrefix = '', [string] $MediaRoot = '')
    $result = [pscustomobject]@{ ok = $false; error = ''; cacheHit = $false; bytesRead = [long]0; record = $null }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $result }
    $script:OrchCodexMediaRoot = [string]$MediaRoot
    $script:OrchCodexMediaProject = [string]$RepoPrefix
    $script:OrchCodexMediaAllowed = (-not [string]::IsNullOrWhiteSpace($MediaRoot))
    try {
        return (Read-OrchCodexRolloutCore -Path $Path -Stored $Stored)
    } finally {
        $script:OrchCodexMediaRoot = ''
        $script:OrchCodexMediaProject = ''
        $script:OrchCodexMediaAllowed = $false
    }
}

function Read-OrchCodexRolloutCore {
    param([string] $Path, $Stored = $null)
    $result = [pscustomobject]@{ ok = $false; error = ''; cacheHit = $false; bytesRead = [long]0; record = $null }
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return $result }
    try { $info = [IO.FileInfo]$Path } catch { return $result }
    $length = [long]$info.Length
    $mtime = [long]$info.LastWriteTimeUtc.Ticks
    $record = Copy-OrchCodexStoredRecord $Stored $Path
    if ($null -ne $Stored -and [long]$record.size -eq $length -and [long]$record.mtimeTicks -eq $mtime) {
        $result.ok = $true; $result.cacheHit = $true; $result.record = $record
        return $result
    }
    if ($null -ne $Stored -and $length -gt [long]$record.size -and [long]$record.offset -le $length) {
        $take = [Math]::Min([long]($length - [long]$record.offset), [long]$script:OrchCodexAppendBytes)
        $chunk = Read-OrchCodexBytes $Path ([long]$record.offset) $take
        $script:OrchCodexStats.TranscriptBytesRead += [long]$chunk.Bytes
        $result.bytesRead = [long]$chunk.Bytes
        $used = Add-OrchCodexCompleteText $record $chunk.Text
        if ($used -eq 0 -and [long]$chunk.Bytes -ge [long]$script:OrchCodexAppendBytes) {
            # A single line larger than the append cap cannot be held without an
            # unbounded allocation. Skip to its newline (bounded scan) and report it.
            $record.malformed++
            $scan = [long]$record.offset + [long]$chunk.Bytes
            $scanned = [long]0
            while ($scan -lt $length -and $scanned -lt 16777216) {
                $more = Read-OrchCodexBytes $Path $scan ([Math]::Min([long]65536, $length - $scan))
                if ($more.Bytes -le 0) { break }
                $nl = $more.Text.IndexOf([char]10)
                if ($nl -ge 0) { $scan += [long](New-Object Text.UTF8Encoding($false)).GetByteCount($more.Text.Substring(0, $nl + 1)); break }
                $scan += [long]$more.Bytes
                $scanned += [long]$more.Bytes
            }
            $record.offset = $scan
            $used = 0
        }
        $record.offset = [long]$record.offset + $used
        $record.size = [long]$record.offset
        $record.mtimeTicks = $mtime
        Update-OrchCodexRecordState $record
        Complete-OrchCodexFinalFlags $record
        $result.ok = $true; $result.record = $record
        return $result
    }
    # Full read: one bounded head for the first human goal, one bounded tail for recent
    # lifecycle/model/tokens/messages. A small file is read once.
    $record = New-OrchCodexRolloutRecord $Path
    $record.mtimeTicks = $mtime
    $headTake = [long]$script:OrchCodexHeadBytes
    $tailTake = [long]$script:OrchCodexTailBytes
    $bytes = [long]0
    if ($length -le ($headTake + $tailTake)) {
        $whole = Read-OrchCodexBytes $Path 0 $length
        $bytes += [long]$whole.Bytes
        $record.offset = Add-OrchCodexCompleteText $record $whole.Text
    } else {
        $head = Read-OrchCodexBytes $Path 0 $headTake
        $bytes += [long]$head.Bytes
        $script:OrchCodexStats.TranscriptHeadBytesRead += [long]$head.Bytes
        $null = Add-OrchCodexCompleteText $record $head.Text
        $tailStart = $length - $tailTake
        $tail = Read-OrchCodexBytes $Path $tailStart $tailTake
        $bytes += [long]$tail.Bytes
        $tailText = $tail.Text
        $firstNewline = $tailText.IndexOf([char]10)
        if ($firstNewline -ge 0) {
            $tailBody = $tailText.Substring($firstNewline + 1)
            $used = Add-OrchCodexCompleteText $record $tailBody
            $prefixBytes = [long](New-Object Text.UTF8Encoding($false)).GetByteCount($tail.Text.Substring(0, $firstNewline + 1))
            $record.offset = $tailStart + $prefixBytes + $used
        } else {
            $record.offset = $tailStart
        }
    }
    $script:OrchCodexStats.TranscriptBytesRead += $bytes
    $result.bytesRead = $bytes
    $record.size = [long]$record.offset
    Update-OrchCodexRecordState $record
    Complete-OrchCodexFinalFlags $record
    $result.ok = $true; $result.record = $record
    return $result
}
