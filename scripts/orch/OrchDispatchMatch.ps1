# OrchDispatchMatch.ps1 - dispatch rankers, the Flash call and target selection. Windows PowerShell 5.1 only.
# Reads state and returns objects only: no record, thread, mailbox or launch call lives here.

if (-not (Test-Path function:Get-OrchDispatchCodeScore)) {
    $s = Join-Path $PSScriptRoot 'OrchDispatchCode.ps1'
    if ([IO.File]::Exists($s)) { . $s }
}
if (-not (Test-Path function:Throw-Orch)) { $s = Join-Path $PSScriptRoot 'OrchStore.ps1'; if ([IO.File]::Exists($s)) { . $s } }
if (-not (Test-Path function:Get-OrchDispatchProfiles)) { $s = Join-Path $PSScriptRoot 'OrchDispatchProfile.ps1'; if ([IO.File]::Exists($s)) { . $s } }
if (-not (Test-Path function:Invoke-OrchOllamaChat)) { $s = Join-Path $PSScriptRoot 'OrchOllama.ps1'; if ([IO.File]::Exists($s)) { . $s } }

function Get-OrchDispatchPromptList {
    param($Value, [int] $Max, [int] $MaxChars = 220)
    $items = @()
    foreach ($item in @($Value)) { $text = ([string]$item).Trim(); if ($text -eq '') { continue }; $items += $text; if ($items.Count -ge $Max) { break } }
    $joined = ($items -join ', ')
    if ($joined.Length -gt $MaxChars) { $joined = $joined.Substring(0, $MaxChars) + '...' }
    return $joined
}

function Get-OrchDispatchRankerPrompt {
    param([string] $Task, $Profiles)
    $taskText = ([string]$Task).Trim()
    if ($taskText.Length -gt 4000) { $taskText = $taskText.Substring(0, 4000) }
    $lines = @('Task:', $taskText, '', 'Chats (pick exactly one by name):')
    $index = 0
    foreach ($profile in @($Profiles)) {
        $index++
        $lines += ('{0}. name={1}; systems={2}; files={3}; labs={4}; state={5}' -f $index,
            [string](Get-OrchDispatchCodeValue $profile 'name' ''),
            (Get-OrchDispatchPromptList (Get-OrchDispatchCodeValue $profile 'systems' @()) 8 180),
            (Get-OrchDispatchPromptList (Get-OrchDispatchCodeValue $profile 'files' @()) 10 260),
            (Get-OrchDispatchPromptList (Get-OrchDispatchCodeValue $profile 'labs' @()) 3 140),
            [string](Get-OrchDispatchCodeValue $profile 'state' ''))
    }
    $lines += ''
    $lines += 'Reply with one JSON object only: {"pick":"<exact chat name>","reason":"<one short factual line using only words from the task or the chat fields>"}'
    return ($lines -join "`n")
}

function Read-OrchDispatchRouterModelId {
    param([string] $Root)
    if (Test-Path function:Read-OrchDispatchRouterModel) {
        try { return [string](Read-OrchDispatchRouterModel -Root $Root) } catch { }
    }
    $path = Join-Path (Join-Path $Root 'usage') 'inference-routes.json'
    if (-not [IO.File]::Exists($path)) { return '' }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { return '' }
    return [string](Get-OrchDispatchCodeValue (Get-OrchDispatchCodeValue $raw 'deepseek' $null) 'model' '')
}

function Get-OrchDispatchQwenModel {
    param([string] $Root)
    $default = 'qwen2.5-coder:7b'
    $path = Join-Path (Join-Path $Root 'usage') 'inference-routes.json'
    if (-not [IO.File]::Exists($path)) { return $default }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { return $default }
    $localModel = [string](Get-OrchDispatchCodeValue (Get-OrchDispatchCodeValue $raw 'local' $null) 'model' '')
    $routeModel = [string](Get-OrchDispatchCodeValue (Get-OrchDispatchCodeValue (Get-OrchDispatchCodeValue $raw 'routes' $null) 'chat-classify' $null) 'model' '')
    if (-not [string]::IsNullOrWhiteSpace($routeModel)) { return $routeModel }
    if (-not [string]::IsNullOrWhiteSpace($localModel)) { return $localModel }
    return $default
}

function Get-OrchDispatchRankerTimeout {
    param($Config)
    try { $value = [int](Get-OrchDispatchCodeValue $Config 'rankerTimeoutSec' 30); if ($value -gt 0) { return $value } } catch { }
    return 30
}

function Invoke-OrchDispatchQwenRanker {
    param([string] $Task, $Profiles, $Config, [string] $Root)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $model = Get-OrchDispatchQwenModel $Root
    $messages = @(
        [ordered]@{ role = 'system'; content = 'You are a dispatcher. Pick the one chat whose recorded context best matches the task. Do not use tools. Reply with JSON only.' },
        [ordered]@{ role = 'user'; content = (Get-OrchDispatchRankerPrompt -Task $Task -Profiles $Profiles) }
    )
    $tokens = 0L
    # The one loopback literal stays in OrchOllama.ps1; ask that file for the default.
    $baseUrl = ''
    if (Test-Path function:Get-OrchOllamaDefaultBaseUrl) {
        try { $baseUrl = [string](Get-OrchOllamaDefaultBaseUrl) } catch { $baseUrl = '' }
    }
    try {
        if ([string]::IsNullOrWhiteSpace($baseUrl)) {
            $chat = Invoke-OrchOllamaChat -Model $model -Messages $messages -Format 'json' -TimeoutSec (Get-OrchDispatchRankerTimeout $Config) -Root $Root
        } else {
            $chat = Invoke-OrchOllamaChat -Model $model -Messages $messages -Format 'json' -TimeoutSec (Get-OrchDispatchRankerTimeout $Config) -Root $Root -BaseUrl $baseUrl
        }
    }
    catch { $watch.Stop(); return [pscustomobject]@{ ok = $false; pick = ''; reason = ''; error = 'qwen: ' + $_.Exception.Message; tokens = 0L; timeMs = [int]$watch.ElapsedMilliseconds; model = $model } }
    if ($null -ne $chat) {
        if ($null -ne (Get-OrchDispatchCodeValue $chat 'tokens' $null)) { try { $tokens = [long]$chat.tokens } catch { } }
        elseif ($null -ne (Get-OrchDispatchCodeValue $chat 'timings' $null)) {
            try { $tokens += [long](Get-OrchDispatchCodeValue $chat.timings 'promptEvalCount' 0) + [long](Get-OrchDispatchCodeValue $chat.timings 'evalCount' 0) } catch { }
        }
    }
    $watch.Stop()
    $result = [ordered]@{ ok = $false; pick = ''; reason = ''; error = ''; tokens = $tokens; timeMs = [int]$watch.ElapsedMilliseconds; model = $model }
    if ($null -eq $chat -or -not [bool](Get-OrchDispatchCodeValue $chat 'ok' $false)) {
        $result.error = 'qwen: request failed'
        if ($null -ne $chat) { $result.error = ('qwen: ' + [string](Get-OrchDispatchCodeValue $chat 'error' 'request failed')).Trim() }
        return [pscustomobject]$result
    }
    $parsed = ConvertFrom-OrchDispatchRankerJson -Text ([string](Get-OrchDispatchCodeValue $chat 'reply' ''))
    $result.ok = [bool]$parsed.ok; $result.pick = [string]$parsed.pick; $result.reason = [string]$parsed.reason
    if (-not $parsed.ok) { $result.error = 'qwen: ' + [string]$parsed.error }
    return [pscustomobject]$result
}

function Invoke-OrchDispatchFlashRanker {
    param([string] $Task, $Profiles, $Config, [string] $Root)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $model = Read-OrchDispatchRouterModelId $Root
    $result = [ordered]@{ ok = $false; pick = ''; reason = ''; error = ''; tokens = 0L; timeMs = 0; model = $model }
    if ([string]::IsNullOrWhiteSpace($model)) {
        $watch.Stop(); $result.timeMs = [int]$watch.ElapsedMilliseconds
        $result.error = 'flash: no configured model id (usage\inference-routes.json deepseek.model is empty)'
        return [pscustomobject]$result
    }
    $messages = @(
        [ordered]@{ role = 'system'; content = 'You are a dispatcher. Pick the one chat whose recorded context best matches the task. Do not use tools. Reply with JSON only.' },
        [ordered]@{ role = 'user'; content = (Get-OrchDispatchRankerPrompt -Task $Task -Profiles $Profiles) }
    )
    try { $response = Invoke-OrchDispatchFlashRequest -Model $model -Messages $messages -TimeoutSec (Get-OrchDispatchRankerTimeout $Config) }
    catch { $watch.Stop(); $result.error = 'flash: ' + $_.Exception.Message; $result.timeMs = [int]$watch.ElapsedMilliseconds; return [pscustomobject]$result }
    $watch.Stop()
    $result.timeMs = [int]$watch.ElapsedMilliseconds
    if ($null -eq $response -or -not [bool](Get-OrchDispatchCodeValue $response 'ok' $false)) {
        $message = 'request failed'
        if ($null -ne $response) { $message = [string](Get-OrchDispatchCodeValue $response 'error' 'request failed') }
        $result.error = ('flash: ' + $message).Trim()
        $result.tokens = [long](Get-OrchDispatchCodeValue $response 'tokens' 0)
        return [pscustomobject]$result
    }
    $result.tokens = [long](Get-OrchDispatchCodeValue $response 'tokens' 0)
    $parsed = ConvertFrom-OrchDispatchRankerJson -Text ([string](Get-OrchDispatchCodeValue $response 'text' ''))
    $result.ok = [bool]$parsed.ok; $result.pick = [string]$parsed.pick; $result.reason = [string]$parsed.reason
    if (-not $parsed.ok) { $result.error = 'flash: ' + [string]$parsed.error }
    return [pscustomobject]$result
}

function Invoke-OrchDispatchRanker {
    param([string] $Name, [string] $Task, $Profiles, $Config, [string] $Root)
    $ranker = ([string]$Name).Trim().ToLowerInvariant()
    $watch = [Diagnostics.Stopwatch]::StartNew()
    if ($ranker -ne 'qwen' -and $ranker -ne 'flash') { return [pscustomobject]@{ ok = $false; pick = ''; reason = ''; timeMs = 0; tokens = 0L; error = "dispatch: unknown ranker '$ranker'"; ranker = $ranker } }
    try {
        if ($ranker -eq 'qwen') { $reply = Invoke-OrchDispatchQwenRanker -Task $Task -Profiles $Profiles -Config $Config -Root $Root }
        else { $reply = Invoke-OrchDispatchFlashRanker -Task $Task -Profiles $Profiles -Config $Config -Root $Root }
    } catch { $watch.Stop(); return [pscustomobject]@{ ok = $false; pick = ''; reason = ''; timeMs = [int]$watch.ElapsedMilliseconds; tokens = 0L; error = $_.Exception.Message; ranker = $ranker } }
    $watch.Stop()
    if ($null -eq $reply) { return [pscustomobject]@{ ok = $false; pick = ''; reason = ''; timeMs = [int]$watch.ElapsedMilliseconds; tokens = 0L; error = 'dispatch: ranker returned nothing'; ranker = $ranker } }
    $timeMs = [int](Get-OrchDispatchCodeValue $reply 'timeMs' 0)
    if ($timeMs -le 0) { $timeMs = [int]$watch.ElapsedMilliseconds }
    return [pscustomobject]@{
        ok = [bool](Get-OrchDispatchCodeValue $reply 'ok' $false); pick = [string](Get-OrchDispatchCodeValue $reply 'pick' '')
        reason = [string](Get-OrchDispatchCodeValue $reply 'reason' ''); timeMs = $timeMs
        tokens = [long](Get-OrchDispatchCodeValue $reply 'tokens' 0); error = [string](Get-OrchDispatchCodeValue $reply 'error' ''); ranker = $ranker
    }
}

function ConvertFrom-OrchDispatchRankerJson {
    param([string] $Text)
    $fail = { param([string] $Message) [pscustomobject]@{ ok = $false; pick = ''; reason = ''; error = $Message } }
    if ([string]::IsNullOrWhiteSpace($Text)) { return (& $fail 'empty reply') }
    $value = ([string]$Text).Trim()
    if ($value.StartsWith('```')) {
        $firstLine = $value.IndexOf("`n")
        if ($firstLine -ge 0) { $value = $value.Substring($firstLine + 1) }
        $lastFence = $value.LastIndexOf('```')
        if ($lastFence -ge 0) { $value = $value.Substring(0, $lastFence) }
        $value = $value.Trim()
    }
    $start = $value.IndexOf('{')
    if ($start -lt 0) { return (& $fail 'no JSON object') }
    $depth = 0; $inString = $false; $escaped = $false; $end = -1
    for ($i = $start; $i -lt $value.Length; $i++) {
        $char = $value[$i]
        if ($inString) {
            if ($escaped) { $escaped = $false }
            elseif ($char -eq '\') { $escaped = $true }
            elseif ($char -eq '"') { $inString = $false }
            continue
        }
        if ($char -eq '"') { $inString = $true }
        elseif ($char -eq '{') { $depth++ }
        elseif ($char -eq '}') { $depth--; if ($depth -eq 0) { $end = $i; break } }
    }
    if ($end -lt 0) { return (& $fail 'unterminated JSON object') }
    try { $object = ConvertFrom-Json -InputObject $value.Substring($start, $end - $start + 1) -ErrorAction Stop }
    catch { return (& $fail ('invalid JSON: ' + $_.Exception.Message)) }
    if ($null -eq $object -or $null -eq $object.PSObject.Properties['pick'] -or $null -eq $object.PSObject.Properties['reason']) { return (& $fail 'JSON object needs pick and reason') }
    if ($object.pick -isnot [string]) { return (& $fail 'pick is not a string') }
    if ($object.reason -isnot [string]) { return (& $fail 'reason is not a string') }
    $pick = ([string]$object.pick).Trim()
    $reason = [regex]::Replace(([string]$object.reason).Trim(), '[\r\n]+', ' ')
    if ($pick -eq '') { return (& $fail 'pick is empty') }
    if ($reason -eq '') { return (& $fail 'reason is empty') }
    return [pscustomobject]@{ ok = $true; pick = $pick; reason = $reason; error = '' }
}

function Invoke-OrchDispatchFlashRequest {
    param([string] $Model, $Messages, [int] $TimeoutSec = 30)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $result = [ordered]@{ ok = $false; text = ''; error = ''; tokens = 0L; timeMs = 0; model = [string]$Model }
    $key = [string]$env:DEEPSEEK_API_KEY
    if ([string]::IsNullOrWhiteSpace([string]$Model)) { $result.error = 'flash: no configured model id' }
    elseif ([string]::IsNullOrWhiteSpace($key)) { $result.error = 'flash: DEEPSEEK_API_KEY is not set' }
    if ($result.error -ne '') { $watch.Stop(); $result.timeMs = [int]$watch.ElapsedMilliseconds; return [pscustomobject]$result }
    if ($TimeoutSec -lt 1) { $TimeoutSec = 1 }
    $request = $null
    try {
        try {
            $protocol = [Net.ServicePointManager]::SecurityProtocol
            [Net.ServicePointManager]::SecurityProtocol = $protocol -bor [Net.SecurityProtocolType]::Tls12
        } catch { }
        $body = [ordered]@{
            model = [string]$Model; messages = @($Messages); stream = $false; max_tokens = 200
            response_format = [ordered]@{ type = 'json_object' }
        }
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes((ConvertTo-Json -InputObject $body -Depth 10 -Compress))
        $request = [Net.HttpWebRequest]::Create('https://api.deepseek.com/chat/completions')
        $request.Method = 'POST'; $request.Accept = 'application/json'; $request.ContentType = 'application/json'
        $request.Headers.Add('Authorization', 'Bearer ' + $key)
        $request.Timeout = [Math]::Max(1000, $TimeoutSec * 1000)
        $request.ReadWriteTimeout = [Math]::Max(1000, $TimeoutSec * 1000)
        $request.KeepAlive = $false
        $request.ContentLength = $bytes.Length
        $stream = $request.GetRequestStream()
        try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
        $response = $request.GetResponse()
        try {
            $reader = New-Object IO.StreamReader($response.GetResponseStream())
            try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $status = [int]$response.StatusCode
        } finally { $response.Dispose() }
        $result.text = [string]$text
        $result.ok = ($status -ge 200 -and $status -lt 300)
        if ($result.ok) {
            $json = ConvertFrom-Json -InputObject $text -ErrorAction Stop
            $choice = @($json.choices)[0]
            $content = ''
            if ($null -ne $choice) { $content = [string](Get-OrchDispatchCodeValue (Get-OrchDispatchCodeValue $choice 'message' $null) 'content' '') }
            if ([string]::IsNullOrWhiteSpace($content)) { $result.ok = $false; $result.error = 'flash: response has no message content' }
            else { $result.text = $content }
            $usage = Get-OrchDispatchCodeValue $json 'usage' $null
            if ($null -ne $usage) { try { $result.tokens = [long](Get-OrchDispatchCodeValue $usage 'total_tokens' 0) } catch { $result.tokens = 0L } }
        } else {
            $result.error = 'flash: HTTP ' + $status
            if (-not [string]::IsNullOrWhiteSpace($text)) { $result.error += ' :: ' + $text.Trim() }
        }
    } catch [Net.WebException] {
        $message = $_.Exception.Message; $status = 0; $text = ''
        if ($null -ne $_.Exception.Response) {
            try { $status = [int]$_.Exception.Response.StatusCode } catch { }
            try {
                $reader = New-Object IO.StreamReader($_.Exception.Response.GetResponseStream())
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            } catch { }
        }
        $result.ok = $false
        if ($status -gt 0) { $result.error = 'flash: HTTP ' + $status + ' ' + $message } else { $result.error = 'flash: ' + $message }
        if (-not [string]::IsNullOrWhiteSpace($text)) { $result.error += ' :: ' + $text.Trim() }
    } catch {
        $result.ok = $false; $result.error = 'flash: ' + $_.Exception.Message
    } finally {
        if ($null -ne $request) { try { $request.Abort() } catch { } }
        $watch.Stop(); $result.timeMs = [int]$watch.ElapsedMilliseconds
    }
    if ($result.error.Length -gt 600) { $result.error = $result.error.Substring(0, 600) }
    return [pscustomobject]$result
}

function Find-OrchDispatchTarget {
    param(
        [string] $Task, $Files = @(), [string] $Root = '', [string] $HandoffRoot = '',
        $Config = $null, $Profiles = $null, [switch] $NoRanker
    )
    if ($null -eq $Config) { $Config = Get-OrchDispatchConfig -Root $Root }
    if ($null -eq $Profiles) {
        if ($HandoffRoot -ne '') { $Profiles = @(Get-OrchDispatchProfiles -Root $Root -HandoffRoot $HandoffRoot) }
        else { $Profiles = @(Get-OrchDispatchProfiles -Root $Root) }
    }
    $rankerName = ([string](Get-OrchDispatchCodeValue $Config 'ranker' 'qwen')).Trim().ToLowerInvariant()
    if ($rankerName -ne 'qwen' -and $rankerName -ne 'flash') { $rankerName = 'qwen' }
    $max = 5
    try { $parsedMax = [int](Get-OrchDispatchCodeValue $Config 'maxProfiles' 5); if ($parsedMax -ge 1) { $max = $parsedMax } } catch { }
    if ($max -gt 5) { $max = 5 }
    if (-not $NoRanker -and $rankerName -eq 'flash' -and [string]::IsNullOrWhiteSpace((Read-OrchDispatchRouterModelId $Root))) {
        Throw-Orch 2 "dispatch: ranker 'flash' is refused: no configured model id (usage\inference-routes.json deepseek.model is empty)"
    }
    $rows = @()
    foreach ($profile in @($Profiles)) {
        $name = ([string](Get-OrchDispatchCodeValue $profile 'name' '')).Trim()
        if ($name -eq '') { continue }
        $code = Get-OrchDispatchCodeScore -Task $Task -Files $Files -Profile $profile
        $when = [datetime]::MinValue
        $rawActivity = Get-OrchDispatchCodeValue $profile 'lastActivityUtc' ''
        if ($rawActivity -is [datetime]) { $when = [datetime]$rawActivity }
        elseif (-not [string]::IsNullOrWhiteSpace([string]$rawActivity)) {
            try { $when = [datetime]::Parse([string]$rawActivity, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } catch { }
        }
        $rows += [pscustomobject]@{
            name = $name; score = [double]$code.score
            reason = (Get-OrchDispatchCodeReason -Task $Task -Profile $profile -Facts $code.facts)
            facts = @($code.facts); profile = $profile; when = $when
        }
    }
    $rows = @($rows | Sort-Object -Property @{ Expression = { [double]$_.score }; Descending = $true },
        @{ Expression = { $_.when }; Descending = $true }, @{ Expression = { $_.name }; Descending = $false })
    $top = @($rows | Select-Object -First $max)
    $candidates = @()
    $codeTop5 = @()
    foreach ($row in $top) {
        $candidates += [pscustomobject]@{ name = [string]$row.name; score = [double]$row.score; reason = [string]$row.reason; decision = '' }
        $codeTop5 += [pscustomobject]@{
            name = [string]$row.name; score = [double]$row.score; reason = [string]$row.reason
            systems = @(Get-OrchDispatchCodeValue $row.profile 'systems' @())
            files = @(Get-OrchDispatchCodeValue $row.profile 'files' @())
            folders = @(Get-OrchDispatchCodeValue $row.profile 'folders' @())
            labs = @(Get-OrchDispatchCodeValue $row.profile 'labs' @())
            state = [string](Get-OrchDispatchCodeValue $row.profile 'state' '')
        }
    }
    if ($top.Count -eq 0) {
        return [pscustomobject]@{
            target = ''; score = 0.0; reason = ''; runnerUp = ''; runnerUpScore = 0.0; decision = ''
            codeTop5 = @(); ranker = 'code'; rankerPick = ''; rankerReason = ''; rankerError = ''
            grounded = $false; droppedReason = ''; queue = $false; seedHandoff = ''; candidates = @()
        }
    }
    $target = [string]$top[0].name; $score = [double]$top[0].score; $reason = [string]$top[0].reason
    $runnerUp = ''; $runnerUpScore = 0.0
    if ($top.Count -gt 1) { $runnerUp = [string]$top[1].name; $runnerUpScore = [double]$top[1].score }
    $grounded = Test-OrchDispatchReasonGrounded -Reason $reason -Profile $top[0].profile -Task $Task -Facts $top[0].facts
    $ranker = 'code'; $rankerPick = ''; $rankerReason = ''; $rankerError = ''; $dropped = ''
    if (-not $NoRanker) {
        $call = $null; $errors = @()
        $rankProfiles = @($top | ForEach-Object { $_.profile })
        try { $primary = Invoke-OrchDispatchRanker -Name $rankerName -Task $Task -Profiles $rankProfiles -Config $Config -Root $Root }
        catch { $primary = [pscustomobject]@{ ok = $false; pick = ''; reason = ''; error = $_.Exception.Message; ranker = $rankerName } }
        if ($null -ne $primary -and [bool](Get-OrchDispatchCodeValue $primary 'ok' $false)) { $call = $primary }
        else {
            if ($null -ne $primary) { $errors += (([string](Get-OrchDispatchCodeValue $primary 'ranker' $rankerName) + ': ' + [string](Get-OrchDispatchCodeValue $primary 'error' 'failed')).Trim()) }
            $other = 'flash'; if ($rankerName -eq 'flash') { $other = 'qwen' }
            try { $fallback = Invoke-OrchDispatchRanker -Name $other -Task $Task -Profiles $rankProfiles -Config $Config -Root $Root }
            catch { $fallback = [pscustomobject]@{ ok = $false; pick = ''; reason = ''; error = $_.Exception.Message; ranker = $other } }
            if ($null -ne $fallback -and [bool](Get-OrchDispatchCodeValue $fallback 'ok' $false)) { $call = $fallback }
            elseif ($null -ne $fallback) { $errors += (([string](Get-OrchDispatchCodeValue $fallback 'ranker' $other) + ': ' + [string](Get-OrchDispatchCodeValue $fallback 'error' 'failed')).Trim()) }
        }
        $rankerError = ($errors -join '; ')
        if ($null -ne $call) {
            $pick = ([string](Get-OrchDispatchCodeValue $call 'pick' '')).Trim()
            $callReason = [regex]::Replace(([string](Get-OrchDispatchCodeValue $call 'reason' '')).Trim(), '[\r\n]+', ' ')
            $callRanker = ([string](Get-OrchDispatchCodeValue $call 'ranker' $rankerName)).Trim().ToLowerInvariant()
            $picked = $null
            foreach ($row in $top) { if ([string]$row.name -ieq $pick) { $picked = $row; break } }
            if ($pick -eq '' -or $null -eq $picked) {
                $rankerPick = $pick
                $rankerError = (($rankerError + '; ranker pick is not one of the top ' + $top.Count).Trim([char[]]@(';', ' ')))
            } else {
                $rankerPick = [string]$picked.name; $rankerReason = $callReason
                if ([double]$picked.score -le 0) { $dropped = 'zero code overlap' }
                else {
                    $grounded = Test-OrchDispatchReasonGrounded -Reason $callReason -Profile $picked.profile -Task $Task -Facts $picked.facts
                    $target = [string]$picked.name; $score = [double]$picked.score; $ranker = $callRanker
                    if ($grounded -and $callReason -ne '') { $reason = $callReason }
                    else { $grounded = $false; $reason = [string]$picked.reason }
                }
            }
        }
    }
    return [pscustomobject]@{
        target = $target; score = [double]$score; reason = [string]$reason
        runnerUp = $runnerUp; runnerUpScore = [double]$runnerUpScore; decision = ''
        codeTop5 = @($codeTop5); ranker = $ranker; rankerPick = $rankerPick
        rankerReason = $rankerReason; rankerError = [string]$rankerError; grounded = [bool]$grounded
        droppedReason = $dropped; queue = $false; seedHandoff = ''; candidates = @($candidates)
    }
}
