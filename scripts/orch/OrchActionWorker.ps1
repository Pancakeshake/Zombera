# OrchActionWorker.ps1 - Warm persistent NDJSON action bridge for ZomberaOrchHub.exe.
# Reads one JSON request line per command on stdin, executes allowlisted orch actions or
# legacy read helpers using the existing store locks & safety checks, and emits one JSON
# response line on stdout. Windows PowerShell 5.1 only.
param(
    [string] $StateRoot = ''
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$orchDir = $PSScriptRoot
$null = . (Join-Path $orchDir 'orch.ps1') *>&1
if (-not (Test-Path function:Invoke-OrchServeAction)) { . (Join-Path $orchDir 'OrchServeActions.ps1') }
if (-not (Test-Path function:Get-OrchServeProgressPayload)) { . (Join-Path $orchDir 'OrchChatProgress.ps1') }
if (-not (Test-Path function:Invoke-OrchPromptCleanRequest)) { . (Join-Path $orchDir 'OrchPromptRefinement.ps1') }
if (-not (Test-Path function:Get-OrchChatJobsData)) { . (Join-Path $orchDir 'OrchChatResults.ps1') }
if (-not (Test-Path function:Get-OrchServeDecisionsHtml)) { . (Join-Path $orchDir 'OrchServeDecisions.ps1') }

if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Resolve-OrchRoot ''
}

$allowedActions = @(
    'pause', 'resume', 'dispatch', 'dispatch-suggest', 'dispatch-send', 'retry', 'refresh',
    'queue-cancel', 'queue-clear-old',
    'decide-answer', 'chat-send', 'chat-handoff', 'chat-pause', 'chat-resume',
    'chat-ask-answer', 'chat-ask-close', 'control-run-city-layout', 'control-queue-world',
    'control-send-seed-digest', 'control-run-sim', 'control-send-digest'
)

function Write-WorkerLine {
    param($Obj)
    $json = ConvertTo-Json -InputObject $Obj -Depth 12 -Compress
    [Console]::Out.WriteLine($json)
    [Console]::Out.Flush()
}

function Get-OrchErrorInfo {
    param($Err)
    $code = 1; $httpStatus = 0; $errorCode = ''; $clientSendId = ''
    $ex = $Err.Exception
    while ($null -ne $ex) {
        if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit'] }
        if ($ex.Data.Contains('OrchHttpStatus')) { $httpStatus = [int]$ex.Data['OrchHttpStatus'] }
        if ($ex.Data.Contains('OrchErrorCode')) { $errorCode = [string]$ex.Data['OrchErrorCode'] }
        if ($ex.Data.Contains('ClientSendId')) { $clientSendId = [string]$ex.Data['ClientSendId'] }
        $ex = $ex.InnerException
    }
    $status = if ($httpStatus -gt 0) { $httpStatus } elseif ($code -in @(2, 3)) { 400 } else { 500 }
    $msg = [string]$Err.Exception.Message
    if ($msg.Length -gt 240) { $msg = $msg.Substring(0, 240) }
    return [ordered]@{ status = $status; error = $msg; code = $errorCode; clientSendId = $clientSendId }
}

function Invoke-WorkerRequest {
    param($Req, [string] $Root)
    $kind = [string]$Req.kind
    $body = $Req.body
    if ($kind -eq 'ping') {
        return [ordered]@{ status = 200; body = [ordered]@{ ok = $true; pong = $true; pid = $PID } }
    }
    if ($kind -eq 'action') {
        $action = [string]$Req.action
        if ($action -notin $allowedActions) {
            return [ordered]@{ status = 400; body = [ordered]@{ ok = $false; error = "unknown action '$action'" } }
        }
        $lock = $null
        try {
            try { $lock = Enter-OrchServeActionLock -Root $Root -TimeoutMs 1500 }
            catch { return [ordered]@{ status = 409; body = [ordered]@{ ok = $false; error = 'action busy: refresh collector is running'; retry = $true } } }
            $reply = Invoke-OrchServeAction -Action $action -Body $body -Root $Root
            return [ordered]@{ status = 200; body = $reply }
        } finally {
            if ($null -ne $lock) { Exit-OrchServeActionLock $lock }
        }
    }
    if ($kind -eq 'query') {
        $q = [string]$Req.query
        if ($q -eq 'progress') {
            $last = if ($body -and $body.last) { [int]$body.last } else { 40 }
            $payload = Get-OrchServeProgressPayload -Root $Root -Name ([string]$body.name) -Last $last
            return [ordered]@{ status = 200; body = $payload }
        }
        if ($q -eq 'chat-jobs') {
            $last = if ($body -and $body.last) { [int]$body.last } else { 20 }
            $payload = Get-OrchChatJobsData -Root $Root -Name ([string]$body.name) -Last $last
            return [ordered]@{ status = 200; body = $payload }
        }
        if ($q -eq 'chat-search') {
            $last = if ($body -and $body.last) { [int]$body.last } else { 40 }
            $payload = Search-OrchChatData -Root $Root -Name ([string]$body.name) -Query ([string]$body.q) -Last $last
            return [ordered]@{ status = 200; body = $payload }
        }
        if ($q -eq 'prompt-clean-get') {
            $st = Get-OrchPromptCleanPublicStatus -Root $Root -Id ([string]$body.id)
            $code = if ($st.ok) { 200 } else { 404 }
            return [ordered]@{ status = $code; body = $st }
        }
        if ($q -eq 'decisions-html') {
            $html = Get-OrchServeDecisionsHtml -Root $Root -Token ([string]$body.token) -Port ([int]$body.port)
            return [ordered]@{ status = 200; body = [ordered]@{ ok = $true; html = $html } }
        }
        if ($q -eq 'thread') {
            $qs = New-Object System.Collections.Specialized.NameValueCollection
            $qs['name'] = [string]$body.name
            if ($body -and $body.last) { $qs['last'] = [string]$body.last }
            $payload = Get-OrchServeThreadPayload -Root $Root -Query $qs
            return [ordered]@{ status = 200; body = $payload }
        }
        return [ordered]@{ status = 400; body = [ordered]@{ ok = $false; error = "unknown query '$q'" } }
    }
    return [ordered]@{ status = 400; body = [ordered]@{ ok = $false; error = "unknown request kind '$kind'" } }
}

Write-WorkerLine ([ordered]@{ ready = $true; pid = $PID; root = $StateRoot })

while ($true) {
    $line = [Console]::In.ReadLine()
    if ($null -eq $line) { break }
    if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $reqId = ''
    try {
        $req = ConvertFrom-Json -InputObject $line -ErrorAction Stop
        $reqId = [string]$req.id
        $res = Invoke-WorkerRequest -Req $req -Root $StateRoot
        Write-WorkerLine ([ordered]@{ id = $reqId; ok = ($res.status -ge 200 -and $res.status -lt 300); status = [int]$res.status; body = $res.body })
    } catch {
        $info = Get-OrchErrorInfo $_
        $errBody = [ordered]@{ ok = $false; error = $info.error }
        if (-not [string]::IsNullOrWhiteSpace($info.code)) { $errBody.code = $info.code }
        if (-not [string]::IsNullOrWhiteSpace($info.clientSendId)) { $errBody.clientSendId = $info.clientSendId }
        Write-WorkerLine ([ordered]@{ id = $reqId; ok = $false; status = [int]$info.status; body = $errBody })
    }
}
