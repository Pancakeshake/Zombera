# AgyEvents.ps1 - translate Antigravity CLI (`agy --output-format stream-json`) NDJSON
# into the bridge's run state and live/slot guard actions. No file or process access here.
# Windows PowerShell 5.1 only.

function Get-AgyValue {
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

function ConvertTo-AgyPath {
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

function New-AgyRunState {
    return [ordered]@{
        sessionId = ''; cwd = ''; model = ''; final = ''; lastAgent = ''
        responseBuffer = ''; activeResponseStep = -1
        toolCalls = 0; turns = 0; completedTurns = 0; eventCount = 0; malformed = 0
        errors = New-Object System.Collections.Generic.List[string]
        files = New-Object System.Collections.Generic.List[string]
        seenSteps = @{}
        turnUsage = [ordered]@{ input = [long]0; output = [long]0; cached = [long]0; reasoning = [long]0; total = [long]0 }
        cumulativeUsage = $null
        sawTurn = $false; turnFailed = $false; terminalTurns = 0
        currentTurnOpen = $false; lastTurnClosed = $true
    }
}

function ConvertTo-AgyUsageRecord {
    param($Usage)
    $u = [ordered]@{ input = [long]0; output = [long]0; cached = [long]0; reasoning = [long]0; total = [long]0 }
    if ($null -eq $Usage) { return $u }
    $inputTokens = Get-AgyValue $Usage 'input_tokens' 0
    $output = Get-AgyValue $Usage 'output_tokens' 0
    $cached = Get-AgyValue $Usage 'cache_read_tokens' (Get-AgyValue $Usage 'cached_input_tokens' 0)
    $reasoning = Get-AgyValue $Usage 'thinking_tokens' (Get-AgyValue $Usage 'reasoning_output_tokens' 0)
    $total = Get-AgyValue $Usage 'total_tokens' $null
    $u.input = [long]$inputTokens
    $u.output = [long]$output
    $u.cached = [long]$cached
    $u.reasoning = [long]$reasoning
    if ($null -eq $total) { $total = [long]$inputTokens + [long]$output }
    $u.total = [long]$total
    return $u
}

function Add-AgyCumulativeUsage {
    param($State, $Usage)
    if ($null -eq $Usage) { return }
    $State.cumulativeUsage = ConvertTo-AgyUsageRecord $Usage
}

function Add-AgyStepUsage {
    param($State, $Usage)
    if ($null -eq $Usage) { return }
    $u = ConvertTo-AgyUsageRecord $Usage
    foreach ($k in @('input', 'output', 'cached', 'reasoning', 'total')) {
        $State.turnUsage[$k] = [long]$State.turnUsage[$k] + [long]$u[$k]
    }
}

function Get-AgyEventUsage {
    param($State)
    if ($null -ne $State.cumulativeUsage) { return $State.cumulativeUsage }
    return $State.turnUsage
}

function Add-AgyFile {
    param($State, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return }
    $clean = ConvertTo-AgyPath $Path
    if (-not [string]::IsNullOrWhiteSpace($clean) -and -not $State.files.Contains($clean)) { $State.files.Add($clean) }
}

function Get-AgyToolPaths {
    param($Params)
    $paths = @()
    if ($null -eq $Params) { return @() }
    foreach ($key in @('Path', 'path', 'TargetFile', 'target_file', 'file_path', 'AbsolutePath', 'NotebookPath')) {
        $val = [string](Get-AgyValue $Params $key '')
        if (-not [string]::IsNullOrWhiteSpace($val)) { $paths += $val }
    }
    return @($paths | Where-Object { $_ } | Select-Object -Unique)
}

function Get-AgyMcpGuardCommand {
    param([string] $Server, [string] $Tool, [string] $Arguments)
    $s = ([string]$Server).Trim()
    $t = ([string]$Tool).Trim()
    $qualified = [regex]::Match($t, '^mcp__(.+?)__(.+)$', [Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if ($qualified.Success) {
        if ([string]::IsNullOrWhiteSpace($s)) { $s = $qualified.Groups[1].Value }
        $t = $qualified.Groups[2].Value
    }
    $sKey = ($s -replace '^mcp__', '').ToLowerInvariant()
    $unity = ($sKey -match '^(unity|unity[-_]?mcp|unitymcp|ai_game_developer|ivanmurzak)(\b|$)')
    $blender = ($sKey -match '^(blender|blender[-_]?mcp|blendermcp)(\b|$)')
    $prefix = ''
    if ($unity) { $prefix = 'unity command mcp ' }
    elseif ($blender) { $prefix = 'blender --background mcp ' }
    if (-not $unity -and -not $blender) { return (('{0} {1} {2}' -f $s, $t, $Arguments).Trim()) }
    if ([string]::IsNullOrWhiteSpace($s)) { $s = 'unknown' }
    return (($prefix + $s + '.' + $t + ' ' + $Arguments).Trim())
}

function New-AgyEventInfo {
    param([string] $Kind = 'other', [string] $Command = '', [string] $Cwd = '', [string] $Shell = 'pwsh',
        [string] $CallId = '', [string[]] $Paths = @(), [string] $Text = '', [string] $Model = '',
        [bool] $IsFinal = $false, [bool] $Protocol = $false)
    return [pscustomobject]@{
        Kind = $Kind; Command = $Command; Cwd = $Cwd; Shell = $Shell; CallId = $CallId
        Paths = @($Paths); Text = $Text; Model = $Model; IsFinal = $IsFinal; Protocol = $Protocol
    }
}

function Add-AgyToolStep {
    param($State, $Update)
    $stepIndex = [string](Get-AgyValue $Update 'step_index' $State.eventCount)
    $callId = 'step-' + $stepIndex
    $stepState = ([string](Get-AgyValue $Update 'state' '')).ToUpperInvariant()
    $toolInfo = Get-AgyValue $Update 'tool_info' $null
    $toolName = [string](Get-AgyValue $Update 'tool_name' (Get-AgyValue $toolInfo 'name' ''))
    $toolKey = $toolName.Trim().ToLowerInvariant()
    $params = Get-AgyValue $toolInfo 'parameters' $null
    $isNew = -not $State.seenSteps.ContainsKey($callId)
    if ($isNew) { $State.seenSteps[$callId] = $true; $State.toolCalls++ }

    if ($toolKey -in @('run_command', 'shell', 'bash', 'powershell', 'pwsh')) {
        $command = [string](Get-AgyValue $params 'CommandLine' (Get-AgyValue $params 'command' ''))
        $cwd = ConvertTo-AgyPath (Get-AgyValue $params 'Cwd' (Get-AgyValue $params 'workdir' ''))
        $shell = 'pwsh'
        if ($command -match '(?i)(^|[\\/\s"])bash(\.exe)?("|\s|$)') { $shell = 'bash' }
        $kind = $(if ($stepState -eq 'DONE') { 'command_end' } else { 'command_start' })
        return (New-AgyEventInfo -Kind $kind -Command $command -Cwd $cwd -Shell $shell -CallId $callId -Protocol $true)
    }
    if ($toolKey -in @('write_file', 'write_to_file', 'edit_file', 'replace_file_content',
            'multi_replace_file_content', 'sed_file', 'notebook_edit')) {
        $paths = @(Get-AgyToolPaths $params)
        foreach ($p in @($paths)) { Add-AgyFile $State $p }
        return (New-AgyEventInfo -Kind 'file_change' -Paths $paths -CallId $callId -Protocol $true)
    }
    if ($toolKey -eq 'call_mcp_tool' -or $toolKey -like 'mcp__*') {
        $server = [string](Get-AgyValue $params 'ServerName' (Get-AgyValue $params 'server' ''))
        $mcpTool = [string](Get-AgyValue $params 'ToolName' (Get-AgyValue $params 'tool' $toolName))
        $argObj = Get-AgyValue $params 'Arguments' (Get-AgyValue $params 'arguments' '')
        $argText = if ($argObj -is [string]) { $argObj } else { try { ConvertTo-Json -InputObject $argObj -Compress -Depth 4 } catch { [string]$argObj } }
        return (New-AgyEventInfo -Kind 'tool' -CallId $callId -Command (Get-AgyMcpGuardCommand $server $mcpTool $argText) -Protocol $true)
    }
    return (New-AgyEventInfo -Kind 'tool' -CallId $callId -Protocol $true)
}

# Parse one stdout NDJSON line and fold it into $State. Malformed lines are counted and
# never treated as a final answer.
function Add-AgyEventLine {
    param($State, [string] $Line)
    $text = ([string]$Line).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { return (New-AgyEventInfo -Kind 'blank') }
    if (-not $text.StartsWith('{')) { $State.malformed++; return (New-AgyEventInfo -Kind 'malformed') }
    try { $ev = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $State.malformed++; return (New-AgyEventInfo -Kind 'malformed') }
    if ($null -eq $ev) { $State.malformed++; return (New-AgyEventInfo -Kind 'malformed') }
    $State.eventCount++
    $eventType = ([string](Get-AgyValue $ev 'event' '')).ToLowerInvariant()
    $topSid = [string](Get-AgyValue $ev 'conversation_id' '')
    if (-not [string]::IsNullOrWhiteSpace($topSid)) { $State.sessionId = $topSid }

    if ($eventType -eq 'init') {
        $init = Get-AgyValue $ev 'init' $null
        $model = [string](Get-AgyValue $init 'model' '')
        if (-not [string]::IsNullOrWhiteSpace($model)) { $State.model = $model }
        $cwd = ConvertTo-AgyPath (Get-AgyValue $init 'cwd' '')
        if (-not [string]::IsNullOrWhiteSpace($cwd)) { $State.cwd = $cwd }
        $State.sawTurn = $true; $State.currentTurnOpen = $true; $State.lastTurnClosed = $false
        return (New-AgyEventInfo -Kind 'session' -Model $model -Cwd $cwd -Protocol $true)
    }
    if ($eventType -eq 'step_update') {
        $update = Get-AgyValue $ev 'step_update' $null
        if ($null -eq $update) { return (New-AgyEventInfo -Kind 'other' -Protocol $true) }
        $uSid = [string](Get-AgyValue $update 'conversation_id' '')
        if (-not [string]::IsNullOrWhiteSpace($uSid)) { $State.sessionId = $uSid }
        $stepType = ([string](Get-AgyValue $update 'step_type' '')).ToLowerInvariant()
        $stepState = ([string](Get-AgyValue $update 'state' '')).ToUpperInvariant()
        if ($stepType -eq 'user_input') {
            $State.turns++; $State.sawTurn = $true; $State.currentTurnOpen = $true; $State.lastTurnClosed = $false
            return (New-AgyEventInfo -Kind 'turn_start' -Protocol $true)
        }
        if ($stepType -eq 'tool') {
            return (Add-AgyToolStep $State $update)
        }
        if ($stepType -eq 'agent_response') {
            $stepIdx = -1
            $null = [int]::TryParse([string](Get-AgyValue $update 'step_index' -1), [ref]$stepIdx)
            if ($stepIdx -ne $State.activeResponseStep) {
                $State.activeResponseStep = $stepIdx
                $State.responseBuffer = ''
            }
            $delta = [string](Get-AgyValue $update 'text_delta' '')
            if (-not [string]::IsNullOrEmpty($delta)) { $State.responseBuffer += $delta }
            if ($stepState -eq 'DONE') {
                Add-AgyStepUsage $State (Get-AgyValue $update 'usage' $null)
                $assembled = ([string]$State.responseBuffer).Trim()
                if (-not [string]::IsNullOrWhiteSpace($assembled)) { $State.lastAgent = $assembled }
            }
            return (New-AgyEventInfo -Kind 'message' -Text $delta -IsFinal ($stepState -eq 'DONE') -Protocol $true)
        }
        return (New-AgyEventInfo -Kind 'other' -Protocol $true)
    }
    if ($eventType -eq 'result') {
        $res = Get-AgyValue $ev 'result' $null
        if ($null -eq $res) { return (New-AgyEventInfo -Kind 'other' -Protocol $true) }
        $rSid = [string](Get-AgyValue $res 'conversation_id' '')
        if (-not [string]::IsNullOrWhiteSpace($rSid)) { $State.sessionId = $rSid }
        Add-AgyCumulativeUsage $State (Get-AgyValue $res 'usage' $null)
        $status = ([string](Get-AgyValue $res 'status' '')).ToUpperInvariant()
        $response = [string](Get-AgyValue $res 'response' '')
        $errMsg = [string](Get-AgyValue $res 'error' '')
        $State.terminalTurns++
        $State.currentTurnOpen = $false; $State.lastTurnClosed = $true
        if ($status -eq 'SUCCESS') {
            $State.completedTurns++
            if (-not [string]::IsNullOrWhiteSpace($response)) {
                $State.final = $response.Trim()
                $State.lastAgent = $State.final
            }
            return (New-AgyEventInfo -Kind 'turn_end' -Text $State.final -IsFinal $true -Protocol $true)
        }
        $State.turnFailed = $true
        $msg = if (-not [string]::IsNullOrWhiteSpace($errMsg)) { $errMsg } else { 'antigravity reported status=' + $status }
        $State.errors.Add($msg)
        return (New-AgyEventInfo -Kind 'error' -Text $msg -Protocol $true)
    }
    if ($eventType -eq 'error') {
        $msg = [string](Get-AgyValue $ev 'error' (Get-AgyValue $ev 'message' 'antigravity error'))
        $State.errors.Add($msg)
        $State.turnFailed = $true; $State.currentTurnOpen = $false; $State.lastTurnClosed = $true
        return (New-AgyEventInfo -Kind 'error' -Text $msg -Protocol $true)
    }
    return (New-AgyEventInfo)
}

# Apply one parsed event to the shared live guard and slot guard.
function Invoke-AgyGuardEvent {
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
