# CodexEvents.ps1 - translate Codex JSONL into the bridge's run state and guard actions.
# Two shapes are accepted: `codex exec --json` (thread/turn/item events) and the desktop
# rollout records (session_meta/event_msg/response_item). No file or process access here.
# Windows PowerShell 5.1 only.

function Get-CodexValue {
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

function ConvertTo-CodexPath {
    param($Value)
    $text = [string]$Value
    if ([string]::IsNullOrWhiteSpace($text)) { return '' }
    if ($text.StartsWith('file:///', [StringComparison]::OrdinalIgnoreCase)) {
        $text = [Uri]::UnescapeDataString($text.Substring(8))
        $text = $text -replace '/', '\'
        if ($text -match '^([A-Za-z]):') { $text = $text.Substring(0, 1).ToUpperInvariant() + $text.Substring(1) }
        elseif ($text.StartsWith('\')) { $text = $text.TrimStart('\') }
    }
    return $text
}

function New-CodexRunState {
    return [ordered]@{
        sessionId = ''; cwd = ''; model = ''; final = ''; lastAgent = ''
        toolCalls = 0; turns = 0; completedTurns = 0; eventCount = 0; malformed = 0
        errors = New-Object System.Collections.Generic.List[string]
        files = New-Object System.Collections.Generic.List[string]
        seenItems = @{}
        turnUsage = [ordered]@{ input = [long]0; output = [long]0; cached = [long]0; reasoning = [long]0; total = [long]0 }
        cumulativeUsage = $null
        sawTurn = $false; turnFailed = $false; terminalTurns = 0
        currentTurnOpen = $false; lastTurnClosed = $true
    }
}

function Add-CodexUsageNumbers {
    param($Target, $Usage)
    if ($null -eq $Usage) { return }
    $inputTokens = Get-CodexValue $Usage 'input_tokens' 0
    $output = Get-CodexValue $Usage 'output_tokens' 0
    $cached = Get-CodexValue $Usage 'cached_input_tokens' 0
    $reasoning = Get-CodexValue $Usage 'reasoning_output_tokens' 0
    $total = Get-CodexValue $Usage 'total_tokens' $null
    if (-not $inputTokens -and -not $output -and -not $cached -and -not $reasoning) {
        # OpenAI-style nested detail objects.
        $details = Get-CodexValue $Usage 'input_tokens_details' $null
        if ($null -ne $details) { $cached = Get-CodexValue $details 'cached_tokens' $cached }
    }
    $Target.input = [long]$inputTokens
    $Target.output = [long]$output
    $Target.cached = [long]$cached
    $Target.reasoning = [long]$reasoning
    if ($null -eq $total) { $total = [long]$inputTokens + [long]$output }
    $Target.total = [long]$total
}

function Add-CodexCumulativeUsage {
    param($State, $Usage)
    if ($null -eq $Usage) { return }
    $u = [ordered]@{ input = [long]0; output = [long]0; cached = [long]0; reasoning = [long]0; total = [long]0 }
    Add-CodexUsageNumbers $u $Usage
    $State.cumulativeUsage = $u
}

function Add-CodexTurnUsage {
    param($State, $Usage)
    if ($null -eq $Usage) { return }
    $u = [ordered]@{ input = [long]0; output = [long]0; cached = [long]0; reasoning = [long]0; total = [long]0 }
    Add-CodexUsageNumbers $u $Usage
    foreach ($k in @('input', 'output', 'cached', 'reasoning', 'total')) { $State.turnUsage[$k] = [long]$State.turnUsage[$k] + [long]$u[$k] }
}

function Get-CodexEventUsage {
    param($State)
    if ($null -ne $State.cumulativeUsage) { return $State.cumulativeUsage }
    return $State.turnUsage
}

# Text out of a response_item message or an item_completed message item. Only text blocks.
function Get-CodexMessageText {
    param($Content)
    if ($null -eq $Content) { return '' }
    if ($Content -is [string]) { return [string]$Content }
    $text = ''
    foreach ($part in @($Content)) {
        if ($null -eq $part) { continue }
        $partType = ([string](Get-CodexValue $part 'type' '')).ToLowerInvariant()
        if ($partType -notin @('text', 'output_text', 'input_text')) { continue }
        $value = [string](Get-CodexValue $part 'text' '')
        if (-not [string]::IsNullOrWhiteSpace($value)) { $text += $value }
    }
    return $text
}

function Get-CodexItemCommand {
    param($Item)
    $command = Get-CodexValue $Item 'command' $null
    if ($null -eq $command) { $command = Get-CodexValue $Item 'cmd' $null }
    if ($null -eq $command) { return '' }
    if ($command -is [System.Collections.IEnumerable] -and -not ($command -is [string])) {
        return ((@($command) | ForEach-Object { [string]$_ }) -join ' ')
    }
    return [string]$command
}

function Get-CodexItemPaths {
    param($Item)
    $paths = @()
    foreach ($change in @(Get-CodexValue $Item 'changes' @())) {
        if ($null -eq $change) { continue }
        $path = [string](Get-CodexValue $change 'path' '')
        if ([string]::IsNullOrWhiteSpace($path)) { $path = [string](Get-CodexValue $change 'file' '') }
        if (-not [string]::IsNullOrWhiteSpace($path)) { $paths += $path }
    }
    $direct = [string](Get-CodexValue $Item 'file_path' '')
    if ([string]::IsNullOrWhiteSpace($direct)) { $direct = [string](Get-CodexValue $Item 'path' '') }
    if (-not [string]::IsNullOrWhiteSpace($direct)) { $paths += $direct }
    # apply_patch text in an argument is the only file list some events carry.
    $arguments = Get-CodexValue $Item 'arguments' $null
    if ($null -ne $arguments) {
        $argText = [string]$arguments
        foreach ($m in [regex]::Matches($argText, '\*\*\* (?:Add|Update|Delete) File:\s*([^\r\n]+)')) { $paths += $m.Groups[1].Value.Trim() }
    }
    return @($paths | Where-Object { $_ } | Select-Object -Unique)
}

function Add-CodexFile {
    param($State, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return }
    $clean = ConvertTo-CodexPath $Path
    if (-not [string]::IsNullOrWhiteSpace($clean) -and -not $State.files.Contains($clean)) { $State.files.Add($clean) }
}

function Test-CodexVisibleFinalMessage {
    param($Payload)
    if ($null -eq $Payload) { return $true }
    $channel = ([string](Get-CodexValue $Payload 'channel' '')).ToLowerInvariant()
    $recipient = ([string](Get-CodexValue $Payload 'recipient' '')).ToLowerInvariant()
    $phase = ([string](Get-CodexValue $Payload 'phase' '')).ToLowerInvariant()
    if ($recipient -and $recipient -notin @('all', 'user')) { return $false }
    if ($channel -in @('analysis', 'reasoning', 'tool', 'tool_call', 'hidden')) { return $false }
    if ($phase -in @('analysis', 'reasoning', 'commentary')) { return $false }
    return $true
}

function Get-CodexMcpGuardCommand {
    param([string] $Server, [string] $Tool, [string] $Arguments)
    $s = ([string]$Server).Trim()
    $t = ([string]$Tool).Trim()
    $qualified = [regex]::Match($t, '^mcp__(.+?)__(.+)$', [Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if ($qualified.Success) {
        if ([string]::IsNullOrWhiteSpace($s)) { $s = $qualified.Groups[1].Value }
        $t = $qualified.Groups[2].Value
    }
    $sKey = ($s -replace '^mcp__', '').ToLowerInvariant()
    $tKey = $t.ToLowerInvariant()
    $unity = ($sKey -match '^(unity|unity[-_]?mcp|unitymcp|ai_game_developer|ivanmurzak)(\b|$)')
    $blender = ($sKey -match '^(blender|blender[-_]?mcp|blendermcp)(\b|$)')
    $prefix = ''
    if ($unity) { $prefix = 'unity command mcp ' }
    elseif ($blender) { $prefix = 'blender --background mcp ' }
    if (-not $unity -and -not $blender) { return (('{0} {1} {2}' -f $s, $t, $Arguments).Trim()) }
    if ([string]::IsNullOrWhiteSpace($s)) { $s = 'unknown' }
    return (($prefix + $s + '.' + $t + ' ' + $Arguments).Trim())
}

function New-CodexEventInfo {
    param([string] $Kind = 'other', [string] $Command = '', [string] $Cwd = '', [string] $Shell = 'pwsh',
        [string] $CallId = '', [string[]] $Paths = @(), [string] $Text = '', [string] $Model = '',
        [bool] $IsFinal = $false, [bool] $Protocol = $false)
    return [pscustomobject]@{
        Kind = $Kind; Command = $Command; Cwd = $Cwd; Shell = $Shell; CallId = $CallId
        Paths = @($Paths); Text = $Text; Model = $Model; IsFinal = $IsFinal; Protocol = $Protocol
    }
}

function Add-CodexItemEvent {
    param($State, $Item, [string] $Phase)
    if ($null -eq $Item) { return (New-CodexEventInfo) }
    $type = ([string](Get-CodexValue $Item 'type' '')).ToLowerInvariant()
    $compact = $type -replace '[_-]', ''
    $id = [string](Get-CodexValue $Item 'id' '')
    if ([string]::IsNullOrWhiteSpace($id)) { $id = [string](Get-CodexValue $Item 'process_id' '') }
    if ([string]::IsNullOrWhiteSpace($id)) { $id = 'item-' + [string]$State.eventCount }
    $isNew = -not $State.seenItems.ContainsKey($id)
    if ($isNew) { $State.seenItems[$id] = $true }

    if ($compact -in @('commandexecution', 'command', 'exec', 'shellcommand', 'localshellcall')) {
        if ($isNew) { $State.toolCalls++ }
        $command = Get-CodexItemCommand $Item
        $cwd = ConvertTo-CodexPath (Get-CodexValue $Item 'cwd' '')
        $shell = 'pwsh'
        if ($command -match '(?i)(^|[\\/\s"])bash(\.exe)?("|\s|$)' -or [string](Get-CodexValue $Item 'shell' '') -eq 'bash') { $shell = 'bash' }
        $kind = $(if ($Phase -eq 'started') { 'command_start' } elseif ($Phase -eq 'completed') { 'command_end' } else { 'command' })
        return (New-CodexEventInfo -Kind $kind -Command $command -Cwd $cwd -Shell $shell -CallId $id)
    }
    if ($compact -in @('filechange', 'patchapply', 'applypatch', 'filewrite')) {
        if ($isNew) { $State.toolCalls++ }
        $paths = @(Get-CodexItemPaths $Item)
        foreach ($p in @($paths)) { Add-CodexFile $State $p }
        return (New-CodexEventInfo -Kind 'file_change' -Paths $paths -CallId $id)
    }
    if ($compact -in @('mcptoolcall', 'websearch', 'toolcall', 'customtoolcall', 'functioncall')) {
        if ($isNew) { $State.toolCalls++ }
        $paths = @(Get-CodexItemPaths $Item)
        foreach ($p in @($paths)) { Add-CodexFile $State $p }
        $server = [string](Get-CodexValue $Item 'server' (Get-CodexValue $Item 'server_name' ''))
        $tool = [string](Get-CodexValue $Item 'tool' (Get-CodexValue $Item 'name' (Get-CodexValue $Item 'tool_name' '')))
        $arguments = [string](Get-CodexValue $Item 'arguments' (Get-CodexValue $Item 'input' ''))
        return (New-CodexEventInfo -Kind 'tool' -Paths $paths -CallId $id -Command (Get-CodexMcpGuardCommand $server $tool $arguments) -Protocol $true)
    }
    if ($compact -in @('agentmessage', 'assistantmessage')) {
        $text = Get-CodexMessageText (Get-CodexValue $Item 'content' (Get-CodexValue $Item 'text' ''))
        $isFinal = Test-CodexVisibleFinalMessage $Item
        if ($isFinal -and -not [string]::IsNullOrWhiteSpace($text)) { $State.final = $text; $State.lastAgent = $text }
        return (New-CodexEventInfo -Kind 'message' -Text $text -IsFinal $isFinal)
    }
    if ($type -eq 'error') {
        $message = [string](Get-CodexValue $Item 'message' '')
        if (-not [string]::IsNullOrWhiteSpace($message)) { $State.errors.Add($message) }
        return (New-CodexEventInfo -Kind 'error' -Text $message)
    }
    return (New-CodexEventInfo)
}

# Parse one stdout line and fold it into $State. Returns a small event descriptor for the
# guard/slot adapters. A malformed line is counted, never treated as a final answer.
function Add-CodexEventLine {
    param($State, [string] $Line)
    $text = ([string]$Line).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return (New-CodexEventInfo -Kind 'blank') }
    if (-not $text.StartsWith('{')) { $State.malformed++; return (New-CodexEventInfo -Kind 'malformed') }
    try { $event = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $State.malformed++; return (New-CodexEventInfo -Kind 'malformed') }
    if ($null -eq $event) { $State.malformed++; return (New-CodexEventInfo -Kind 'malformed') }
    $State.eventCount++
    $type = ([string](Get-CodexValue $event 'type' '')).ToLowerInvariant()

    if ($type -eq 'session_meta') {
        $payload = Get-CodexValue $event 'payload' $null
        $sid = [string](Get-CodexValue $payload 'id' (Get-CodexValue $payload 'session_id' ''))
        if (-not [string]::IsNullOrWhiteSpace($sid)) { $State.sessionId = $sid }
        $cwd = ConvertTo-CodexPath (Get-CodexValue $payload 'cwd' '')
        if (-not [string]::IsNullOrWhiteSpace($cwd)) { $State.cwd = $cwd }
        return (New-CodexEventInfo -Kind 'session')
    }
    if ($type -in @('thread.started', 'session_configured', 'session')) {
        $sid = [string](Get-CodexValue $event 'thread_id' (Get-CodexValue $event 'session_id' (Get-CodexValue $event 'sessionId' (Get-CodexValue $event 'id' ''))))
        if ([string]::IsNullOrWhiteSpace($sid)) {
            $payload = Get-CodexValue $event 'payload' $null
            $sid = [string](Get-CodexValue $payload 'id' (Get-CodexValue $payload 'session_id' ''))
        }
        if (-not [string]::IsNullOrWhiteSpace($sid)) { $State.sessionId = $sid }
        return (New-CodexEventInfo -Kind 'session')
    }
    if ($type -eq 'turn_context') {
        $payload = Get-CodexValue $event 'payload' $null
        $model = [string](Get-CodexValue $payload 'model' '')
        if (-not [string]::IsNullOrWhiteSpace($model)) { $State.model = $model }
        return (New-CodexEventInfo -Kind 'other' -Model $model -Protocol $true)
    }
    if ($type -in @('turn.started', 'turn_started')) {
        $State.sawTurn = $true; $State.currentTurnOpen = $true; $State.lastTurnClosed = $false
        $State.final = ''
        return (New-CodexEventInfo -Kind 'turn_start' -Protocol $true)
    }
    if ($type -in @('turn.completed', 'turn_completed')) {
        Add-CodexTurnUsage $State (Get-CodexValue $event 'usage' $null)
        $State.terminalTurns++
        $State.currentTurnOpen = $false; $State.lastTurnClosed = $true
        return (New-CodexEventInfo -Kind 'turn_end' -Protocol $true)
    }
    if ($type -in @('turn.failed', 'turn_failed')) {
        $err = Get-CodexValue $event 'error' $null
        $message = [string](Get-CodexValue $err 'message' '')
        if ([string]::IsNullOrWhiteSpace($message)) { $message = [string](Get-CodexValue $event 'message' 'turn failed') }
        $State.errors.Add($message)
        $State.turnFailed = $true; $State.currentTurnOpen = $false; $State.lastTurnClosed = $true
        return (New-CodexEventInfo -Kind 'error' -Text $message -Protocol $true)
    }
    if ($type -eq 'error') {
        $message = [string](Get-CodexValue $event 'message' (Get-CodexValue $event 'error' 'error'))
        $State.errors.Add($message)
        $State.turnFailed = $true; $State.currentTurnOpen = $false; $State.lastTurnClosed = $true
        return (New-CodexEventInfo -Kind 'error' -Text $message -Protocol $true)
    }
    if ($type -in @('item.started', 'item.updated', 'item.completed')) {
        $payload = Get-CodexValue $event 'payload' $null
        $item = Get-CodexValue $payload 'item' (Get-CodexValue $event 'item' $null)
        $phase = 'started'
        if ($type -eq 'item.completed') { $phase = 'completed' }
        elseif ($type -eq 'item.updated') { $phase = 'updated' }
        $info = Add-CodexItemEvent $State $item $phase
        if ($info.IsFinal -and -not [string]::IsNullOrWhiteSpace($info.Text) -and $info.Kind -eq 'message') { $State.final = $info.Text }
        return $info
    }
    if ($type -eq 'event_msg') {
        $payload = Get-CodexValue $event 'payload' $null
        $ptype = ([string](Get-CodexValue $payload 'type' '')).ToLowerInvariant()
        if ($ptype -eq 'task_started') {
            $State.turns++; $State.sawTurn = $true; $State.currentTurnOpen = $true
            $State.lastTurnClosed = $false; $State.final = ''
            return (New-CodexEventInfo -Kind 'turn_start' -Protocol $true)
        }
        if ($ptype -eq 'task_complete') {
            $State.completedTurns++
            $State.terminalTurns++
            $State.currentTurnOpen = $false; $State.lastTurnClosed = $true
            $last = [string](Get-CodexValue $payload 'last_agent_message' '')
            if (-not [string]::IsNullOrWhiteSpace($last)) { $State.lastAgent = $last; if ([string]::IsNullOrWhiteSpace($State.final)) { $State.final = $last } }
            return (New-CodexEventInfo -Kind 'turn_end' -Protocol $true)
        }
        if ($ptype -eq 'turn_aborted') {
            $State.turnFailed = $true; $State.currentTurnOpen = $false; $State.lastTurnClosed = $true
            return (New-CodexEventInfo -Kind 'turn_end' -Protocol $true)
        }
        if ($ptype -eq 'token_count') {
            $info = Get-CodexValue $payload 'info' $null
            $total = Get-CodexValue $info 'total_token_usage' $null
            Add-CodexCumulativeUsage $State $total
            return (New-CodexEventInfo -Kind 'usage')
        }
        if ($ptype -eq 'item_completed') {
            $item = Get-CodexValue $payload 'item' $null
            $info = Add-CodexItemEvent $State $item 'completed'
            if ($info.IsFinal -and -not [string]::IsNullOrWhiteSpace($info.Text) -and $info.Kind -eq 'message') { $State.final = $info.Text }
            return $info
        }
        if ($ptype -eq 'agent_message') {
            $msg = [string](Get-CodexValue $payload 'message' '')
            if ([string]::IsNullOrWhiteSpace($msg)) { $msg = Get-CodexMessageText (Get-CodexValue $payload 'content' '') }
            $isFinal = Test-CodexVisibleFinalMessage $payload
            if ($isFinal -and -not [string]::IsNullOrWhiteSpace($msg)) { $State.final = $msg; $State.lastAgent = $msg }
            return (New-CodexEventInfo -Kind 'message' -Text $msg -IsFinal $isFinal)
        }
        if ($ptype -eq 'thread_settings_applied') {
            $settings = Get-CodexValue $payload 'thread_settings' $null
            $model = [string](Get-CodexValue $settings 'model' '')
            if (-not [string]::IsNullOrWhiteSpace($model)) { $State.model = $model }
            return (New-CodexEventInfo -Kind 'other' -Model $model)
        }
        if ($ptype -eq 'error') {
            $message = [string](Get-CodexValue $payload 'message' 'error')
            $State.errors.Add($message)
            return (New-CodexEventInfo -Kind 'error' -Text $message)
        }
        return (New-CodexEventInfo)
    }
    if ($type -eq 'response_item') {
        $payload = Get-CodexValue $event 'payload' $null
        $ptype = ([string](Get-CodexValue $payload 'type' '')).ToLowerInvariant()
        if ($ptype -eq 'message') {
            $role = ([string](Get-CodexValue $payload 'role' '')).ToLowerInvariant()
            if ($role -eq 'assistant') {
                $msg = Get-CodexMessageText (Get-CodexValue $payload 'content' '')
                $isFinal = Test-CodexVisibleFinalMessage $payload
                if ($isFinal -and -not [string]::IsNullOrWhiteSpace($msg)) { $State.final = $msg; $State.lastAgent = $msg }
                return (New-CodexEventInfo -Kind 'message' -Text $msg -IsFinal $isFinal)
            }
            return (New-CodexEventInfo)
        }
        if ($ptype -in @('custom_tool_call', 'function_call', 'tool_call')) {
            $state.toolCalls++
            $name = [string](Get-CodexValue $payload 'name' '')
            $paths = @()
            if ($name -match '(?i)patch|write|edit') { $paths = @(Get-CodexItemPaths $payload) }
            foreach ($p in @($paths)) { Add-CodexFile $State $p }
            $toolArgs = [string](Get-CodexValue $payload 'arguments' (Get-CodexValue $payload 'input' ''))
            $server = [string](Get-CodexValue $payload 'server' (Get-CodexValue $payload 'server_name' ''))
            $tool = [string](Get-CodexValue $payload 'tool' (Get-CodexValue $payload 'tool_name' $name))
            return (New-CodexEventInfo -Kind 'tool' -Paths $paths -Command (Get-CodexMcpGuardCommand $server $tool $toolArgs) -Protocol $true)
        }
        return (New-CodexEventInfo)
    }
    if ($type -eq 'token_usage_record') {
        $payload = Get-CodexValue $event 'payload' $null
        $usage = Get-CodexValue $payload 'thread_token_usage' (Get-CodexValue $payload 'turn_token_usage' $null)
        if ($null -eq $usage) { $usage = Get-CodexValue $payload 'usage' $null }
        Add-CodexCumulativeUsage $State $usage
        return (New-CodexEventInfo -Kind 'usage')
    }
    if ($type -eq 'tool_call') {
        $state.toolCalls++
        $tool = ([string](Get-CodexValue $event 'tool' '')).ToLowerInvariant()
        $toolInput = Get-CodexValue $event 'input' $null
        if ($tool -eq 'write' -or $tool -eq 'edit') {
            $path = [string](Get-CodexValue $toolInput 'file_path' '')
            Add-CodexFile $State $path
            return (New-CodexEventInfo -Kind 'file_change' -Paths @($path))
        }
        $command = [string](Get-CodexValue $toolInput 'command' '')
        return (New-CodexEventInfo -Kind 'command_start' -Command $command -CallId ([string](Get-CodexValue $event 'callId' '')))
    }
    if ($type -eq 'final' -or $type -eq 'text') {
        # Deliberately not accepted: these names belong to the DeepSeek bridge, not
        # either documented Codex schema. A text-bearing unknown is not an answer.
        return (New-CodexEventInfo)
    }
    return (New-CodexEventInfo)
}

# Apply one parsed event to the live guard and slot guard. The guard helpers are shared
# with the DeepSeek bridge; this is the only Codex-specific adapter.
function Invoke-CodexGuardEvent {
    param($Guard, $Slot, $Info)
    if ($null -eq $Info) { return }
    if (($Info.Kind -eq 'command_start' -or $Info.Kind -eq 'tool') -and -not [string]::IsNullOrWhiteSpace($Info.Command)) {
        if ($Slot) { Test-SlotCommand $Slot $Info.Command $Info.Shell }
    }
    if ($Info.Kind -eq 'command_start') {
        if ($Guard -and -not [string]::IsNullOrWhiteSpace($Info.Command)) {
            $toolCall = [pscustomobject]@{
                tool = $Info.Shell; callId = $Info.CallId
                input = [pscustomobject]@{ command = $Info.Command; workdir = $Info.Cwd }
            }
            Add-GuardShell $Guard $toolCall
        }
        return
    }
    if ($Info.Kind -eq 'command_end') {
        if ($Guard -and -not [string]::IsNullOrWhiteSpace($Info.CallId)) { Close-GuardShell $Guard $Info.CallId }
        return
    }
    if ($Info.Kind -eq 'file_change' -and $Guard) {
        foreach ($path in @($Info.Paths)) {
            if ([string]::IsNullOrWhiteSpace($path)) { continue }
            $toolCall = [pscustomobject]@{ tool = 'edit'; input = [pscustomobject]@{ file_path = $path } }
            Test-GuardFileTool $Guard $toolCall
        }
    }
}
