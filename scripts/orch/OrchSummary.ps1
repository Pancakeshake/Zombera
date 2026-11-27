# OrchSummary.ps1 - facts plus new transcript lines go to the local model; the reply is checked.
# Windows PowerShell 5.1 only. No fallback: a summary is local or it is not written.

if (-not (Test-Path function:Get-OrchChatFacts)) { . (Join-Path $PSScriptRoot 'OrchSummaryFacts.ps1') }
if (-not (Test-Path function:Get-OrchSummaryGrounding)) { . (Join-Path $PSScriptRoot 'OrchSummaryCheck.ps1') }
if (-not (Test-Path function:Read-OrchInferenceRouteTable)) { . (Join-Path $PSScriptRoot 'OrchRouter.ps1') }
if (-not (Test-Path function:Invoke-OrchOllamaRequest)) { . (Join-Path $PSScriptRoot 'OrchOllama.ps1') }

function Read-OrchSummaryRouteTable {
    param([string] $Root)
    $path = Get-OrchInferenceRoutesPath $Root
    if ([IO.File]::Exists($path)) { return (Read-OrchInferenceRouteTable $Root) }
    return (ConvertTo-OrchInferenceRouteTable (Get-OrchInferenceRouteDefaults) '')
}

function Get-OrchChatSummaryNewLines {
    param([string] $Root, $Row, $Cursor)
    $cache = Get-OrchChatSummaryTranscript -Root $Root -Row $Row
    $messages = @($cache.messages)
    $lastId = ''
    $start = $messages.Count
    $cursorId = ''
    $cursorStamp = ''
    if ($null -ne $Cursor) {
        if ($null -ne $Cursor.PSObject.Properties['lastMessageId']) { $cursorId = [string]$Cursor.lastMessageId }
        if ($null -ne $Cursor.PSObject.Properties['lastTimestamp']) { $cursorStamp = [string]$Cursor.lastTimestamp }
    }
    if (-not [string]::IsNullOrWhiteSpace($cursorId)) {
        for ($i = 0; $i -lt $messages.Count; $i++) {
            if ([string]$messages[$i].id -ceq $cursorId) { $start = $i + 1; break }
        }
        if ($start -eq $messages.Count) { $start = $messages.Count }
    } elseif (-not [string]::IsNullOrWhiteSpace($cursorStamp)) {
        $start = 0
        for ($i = 0; $i -lt $messages.Count; $i++) {
            if ([string]$messages[$i].timestamp -gt $cursorStamp) { $start = $i; break }
        }
    } else {
        $start = [Math]::Max(0, $messages.Count - 12)
    }
    $lines = @()
    $stamp = $cursorStamp
    if ($start -lt $messages.Count) {
        for ($i = $start; $i -lt $messages.Count; $i++) {
            $m = $messages[$i]
            $body = Get-OrchSummaryFactText ([string]$m.text) 500
            if ([string]::IsNullOrWhiteSpace($body)) { continue }
            $lines += ('[' + [string]$m.id + '] ' + $body)
            if (-not [string]::IsNullOrWhiteSpace([string]$m.timestamp)) { $stamp = [string]$m.timestamp }
        }
    }
    if ($messages.Count -gt 0) { $lastId = [string]$messages[$messages.Count - 1].id }
    return [pscustomobject]@{
        Lines = @($lines); Text = (@($lines) -join "`n"); LastMessageId = $lastId; LastTimestamp = $stamp
        Changed = (@($lines).Count -gt 0)
    }
}

function Get-OrchChatFactHash {
    param($Facts)
    $text = (@($Facts) | ForEach-Object { [string]$_.kind + '|' + [string]$_.text + '|' + [string]$_.status + '|' + [string]$_.source }) -join "`n"
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text)) } finally { $sha.Dispose() }
    return ((([BitConverter]::ToString($bytes)) -replace '-', '').ToLowerInvariant())
}

function Get-OrchSummarySources {
    param($Facts)
    $sources = @()
    $seen = @{}
    foreach ($f in @($Facts)) {
        $s = [string]$f.source
        if ([string]::IsNullOrWhiteSpace($s) -or $seen.ContainsKey($s)) { continue }
        $seen[$s] = $true
        $sources += $s
    }
    return @($sources)
}

function New-OrchSummaryPrompt {
    param($Facts, $Lines, [int] $MaxChars)
    $system = 'You are a local summariser for the orch grand chat page. Use only the record facts and recent transcript lines below. Write at most 2 plain sentences. Do not add numbers, names, paths, file names, ids or status words that are not in the input. If you mention a status it must match the record status exactly. Do not mention the model, tools or uncertainty.'
    $factLines = @()
    foreach ($f in @($Facts)) {
        $status = ''
        if (-not [string]::IsNullOrWhiteSpace([string]$f.status)) { $status = ' status=' + [string]$f.status }
        $factLines += ('- ' + [string]$f.kind + ': ' + [string]$f.text + $status + ' source=' + [string]$f.source)
    }
    $head = "RECORD FACTS:`n" + (@($factLines) -join "`n")
    $tail = "`nRECENT TRANSCRIPT LINES:`n"
    $budget = [Math]::Max(200, $MaxChars - $system.Length - $head.Length - $tail.Length - 40)
    $lineText = ''
    foreach ($line in @($Lines)) {
        if ($budget -le 0) { break }
        $take = [Math]::Min($budget, ([string]$line).Length + 1)
        $lineText += ([string]$line).Substring(0, [Math]::Min(([string]$line).Length, [Math]::Max(0, $take - 1))) + "`n"
        $budget -= $take
    }
    if (@($Lines).Count -gt 0 -and $budget -le 0) { $lineText += "(older lines omitted)`n" }
    $user = ($head + $tail + $lineText).TrimEnd()
    $maxUser = [Math]::Max(200, $MaxChars - $system.Length)
    if ($user.Length -gt $maxUser) {
        $user = $user.Substring(0, [Math]::Max(0, $maxUser - 20)) + "`n(trimmed to maxPromptChars)"
    }
    return [pscustomobject]@{ System = $system; User = $user; Text = ($system + "`n" + $user) }
}

function Invoke-OrchChatSummaryModel {
    param([string] $Root, [string] $Model, [string] $KeepAlive, [string] $System, [string] $User, [int] $TimeoutSec = 300)
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $body = [ordered]@{
        model = $Model
        messages = @(
            [ordered]@{ role = 'system'; content = $System },
            [ordered]@{ role = 'user'; content = $User }
        )
        stream = $false
        keep_alive = $KeepAlive
    }
    $response = Invoke-OrchOllamaRequest -Method POST -Path '/api/chat' -Body $body -TimeoutSec $TimeoutSec -Root $Root
    $watch.Stop()
    $ms = [long]$watch.ElapsedMilliseconds
    if (-not $response.ok) {
        return [pscustomobject]@{ ok = $false; reply = ''; error = [string]$response.error; ms = $ms; model = $Model }
    }
    $reply = ''
    if ($null -ne $response.json -and $null -ne $response.json.PSObject.Properties['message'] -and
        $null -ne $response.json.message.PSObject.Properties['content']) { $reply = [string]$response.json.message.content }
    elseif ($null -ne $response.json -and $null -ne $response.json.PSObject.Properties['response']) { $reply = [string]$response.json.response }
    $reply = ([string]$reply).Trim()
    if ([string]::IsNullOrWhiteSpace($reply)) {
        return [pscustomobject]@{ ok = $false; reply = ''; error = 'summary: empty reply'; ms = $ms; model = $Model }
    }
    return [pscustomobject]@{ ok = $true; reply = $reply; error = ''; ms = $ms; model = $Model }
}

function New-OrchChatSummary {
    param([string] $Name, [string] $Root = '', [int] $TimeoutSec = 300, [switch] $Force, [switch] $NoWriteCache)
    if ([string]::IsNullOrWhiteSpace($Root)) { $Root = Get-OrchDefaultRoot }
    if ($NoWriteCache) { $rows = @(Get-OrchChatRows -StateRoot $Root -NoWriteCache) }
    else { $rows = @(Get-OrchChatRows -StateRoot $Root) }
    $row = Get-OrchChatRowByName $rows $Name
    if ($null -eq $row) {
        return [pscustomobject]@{ ok = $false; skipped = $false; grounded = $false; rejected = @(); error = "summary: no chat named '$Name'"; record = $null }
    }
    $chatName = [string]$row.name
    $facts = @(Get-OrchChatFacts -Name $chatName -Root $Root -Rows $rows -NoWriteCache:$NoWriteCache)
    if (@($facts).Count -eq 0) {
        return [pscustomobject]@{ ok = $false; skipped = $false; grounded = $false; rejected = @(); error = "summary: no facts for '$chatName'"; record = $null }
    }
    $record = Read-OrchChatSummaryRecord $Root $chatName
    $cursor = $null
    if ($null -ne $record -and $null -ne $record.PSObject.Properties['cursor']) { $cursor = $record.cursor }
    $new = Get-OrchChatSummaryNewLines -Root $Root -Row $row -Cursor $cursor
    $factHash = Get-OrchChatFactHash $facts
    $oldHash = ''
    if ($null -ne $record -and $null -ne $record.PSObject.Properties['factHash']) { $oldHash = [string]$record.factHash }
    $changed = ($new.Changed -or $null -eq $record -or $oldHash -ne $factHash)
    if (-not $changed -and -not $Force) {
        return [pscustomobject]@{
            ok = $true; skipped = $true; grounded = [bool]$record.grounded; rejected = @($record.rejected)
            error = ''; record = $record; model = [string]$record.model; ms = 0
        }
    }
    $table = Read-OrchSummaryRouteTable $Root
    $prompt = New-OrchSummaryPrompt -Facts $facts -Lines $new.Lines -MaxChars ([int]$table.maxPromptChars)
    $route = Resolve-OrchInferenceRoute -TaskType 'chat-summary' -PromptChars $prompt.Text.Length -Root $Root -Table $table
    if ([string]$route.provider -ne 'ollama') {
        return [pscustomobject]@{
            ok = $false; skipped = $false; grounded = $false; rejected = @(); noFallback = $true
            error = ('summary: local route unavailable: ' + [string]$route.reason); record = $record
        }
    }
    $model = [string]$route.model
    if ([string]::IsNullOrWhiteSpace($model)) { $model = [string]$table.local.model }
    $config = Get-OrchSummaryConfig $Root
    if (-not [string]::IsNullOrWhiteSpace([string]$config.model)) { $model = [string]$config.model }
    $keepAlive = [string]$config.keepAlive
    if ([string]::IsNullOrWhiteSpace($keepAlive)) { $keepAlive = '30m' }
    $overall = Get-OrchSummaryOverallStatus $facts
    $statusSource = ''
    foreach ($f in @($facts)) { if ([string]$f.kind -eq 'status') { $statusSource = [string]$f.source; break } }
    $names = @()
    $seenNames = @{}
    foreach ($r in @($rows)) {
        foreach ($n in @([string]$r.name, [string]$r.title)) {
            if ([string]::IsNullOrWhiteSpace($n) -or $seenNames.ContainsKey($n)) { continue }
            $seenNames[$n] = $true
            $names += $n
        }
    }
    $result = Invoke-OrchChatSummaryModel -Root $Root -Model $model -KeepAlive $keepAlive -System $prompt.System -User $prompt.User -TimeoutSec $TimeoutSec
    $sources = @(Get-OrchSummarySources $facts)
    if (-not $result.ok) {
        $failed = [ordered]@{
            ok = $false; name = $chatName; summary = ''; grounded = $false; rejected = @()
            facts = @($facts); sources = @($sources); model = $model; ms = [long]$result.ms; at = (Get-OrchUtc)
            status = $overall; statusSource = $statusSource; cursor = $cursor; factHash = $oldHash; error = [string]$result.error
        }
        Save-OrchChatSummaryRecord -Root $Root -Name $chatName -Record $failed
        return [pscustomobject]@{ ok = $false; skipped = $false; grounded = $false; rejected = @(); error = [string]$result.error; record = $failed; model = $model; ms = [long]$result.ms }
    }
    $check = Get-OrchSummaryGrounding -Summary $result.reply -Facts $facts -Input $new.Text -Names $names
    $cursorOut = [ordered]@{ lastMessageId = [string]$new.LastMessageId; lastTimestamp = [string]$new.LastTimestamp }
    $recordOut = [ordered]@{
        ok = [bool]$check.ok; name = $chatName; summary = [string]$result.reply; grounded = [bool]$check.ok
        rejected = @($check.rejected); facts = @($facts); sources = @($sources)
        model = $model; ms = [long]$result.ms; at = (Get-OrchUtc)
        status = $overall; statusSource = $statusSource; cursor = $cursorOut; factHash = $factHash
    }
    Save-OrchChatSummaryRecord -Root $Root -Name $chatName -Record $recordOut
    return [pscustomobject]@{
        ok = $true; skipped = $false; grounded = [bool]$check.ok; rejected = @($check.rejected)
        error = ''; record = $recordOut; model = $model; ms = [long]$result.ms
    }
}
