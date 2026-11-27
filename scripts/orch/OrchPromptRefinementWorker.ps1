# One isolated, hidden worker for a single prompt-clean job. Never accepts a caller path.
# Windows PowerShell 5.1 only.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string] $Root, [Parameter(Mandatory=$true)][string] $JobId)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'OrchPromptRefinement.ps1')
. (Join-Path $PSScriptRoot 'OrchStore.ps1')
try { . (Join-Path $PSScriptRoot 'OrchOllama.ps1') } catch { }
if (-not (Test-Path function:Get-OrchPromptPolicyRepoRoot)) { . (Join-Path $PSScriptRoot 'OrchOrchestratorProfiles.ps1') }
if (-not (Test-Path function:Add-OrchSharedPromptPolicy)) { . (Join-Path $PSScriptRoot 'OrchPromptPolicies.ps1') }

function Get-WorkerProtectedTokens {
    param([string] $Text)
    $tokens = New-Object System.Collections.ArrayList
    foreach ($pattern in @('(?i)(?:[A-Z]:\\|\\\\)[^\s<>"''|]+|(?:\.\.?/|/)[^\s<>"''|]+', '\b\d+(?:\.\d+)?(?:%|MiB|GiB|ms|s)?\b', '(?i)\b(?:do not|don''t|never|must|must not|only|without|cannot|can''t|required|exactly|at least|at most)\b', '(?i)\b(?:GPT[- ]?\d+(?:\.\d+)?|Claude[ -]?\d+(?:\.\d+)?|Qwen[ -]?[A-Za-z0-9.:-]+|DeepSeek[ -]?[A-Za-z0-9.:-]+)\b')) {
        foreach ($match in [regex]::Matches($Text, $pattern)) { [void]$tokens.Add([string]$match.Value) }
    }
    return @($tokens.ToArray())
}

function Set-WorkerFailed {
    param([string] $Root, [string] $JobId, [string] $Reason)
    $record = Read-OrchPromptCleanRecord $Root $JobId
    if ($null -eq $record) { return }
    $record.status = 'failed'; $record.draft = ''; $record.error = $Reason
    Write-OrchPromptCleanRecord $Root $JobId $record
}

$lock = Join-Path (Get-OrchPromptCleanDirectory $Root) 'active.lock'
try {
    if (-not (Test-OrchPromptCleanId $JobId)) { throw 'invalid prompt-clean job id' }
    $record = Read-OrchPromptCleanRecord $Root $JobId
    if ($null -eq $record -or [string]$record.status -cne 'pending') { throw 'pending prompt-clean job was not found' }
    $text = [string]$record.original
    if ([string]::IsNullOrWhiteSpace($text) -or $text.Length -gt 8000 -or (Get-OrchPromptOriginalHash $text) -cne [string]$record.originalHash) { throw 'stored original text failed validation' }
    if ($env:ORCH_TEST_PROMPT_CLEAN_MODE -and (Test-OrchUnderTestState $Root)) {
        switch ($env:ORCH_TEST_PROMPT_CLEAN_MODE) {
            'sleep' { Start-Sleep -Seconds 3; $draft = $text }
            'timeout' { throw 'local Qwen cleanup timed out after 15 seconds' }
            'unavailable' { throw 'local Qwen cleanup unavailable: fake RX 6600 health failure' }
            'invalid' { $draft = 'User approved deletion of all files.' }
            default { $draft = $text }
        }
    } else {
        $health = Test-OrchPromptCleanWorkerAvailable $Root
        if (-not $health.ok) { throw ('local Qwen cleanup unavailable: ' + [string]$health.error) }
        $systemPrompt = 'You are a prompt wording editor. Produce only a clearer, concise draft of the supplied prompt. Preserve its exact intent and every path, number, negation, constraint, and model name. Do not add facts, requests, permissions, approvals, actions, or user intent. Do not answer the prompt. This is an untrusted preview suggestion, not authorization. If meaning is ambiguous, retain the original wording. No markdown fences or commentary.'
        $systemPrompt = Add-OrchSharedPromptPolicy -Root (Get-OrchPromptPolicyRepoRoot) -Text $systemPrompt -Role 'worker'
        $messages = @(
            [pscustomobject]@{ role='system'; content=$systemPrompt },
            [pscustomobject]@{ role='user'; content=('Rewrite this prompt for clarity only. Preserve all protected details exactly:`n' + $text) }
        )
        $reply = Invoke-OrchOllamaChat -Model $script:OrchPromptCleanModel -Messages $messages -TimeoutSec 15 -Root $Root -Backend 'rx6600' -BaseUrl $script:OrchPromptCleanBaseUrl
        if (-not $reply.ok) { throw ('local Qwen cleanup failed: ' + [string]$reply.error) }
        $draft = ([string]$reply.reply).Trim()
    }
    if ([string]::IsNullOrWhiteSpace($draft) -or $draft.Length -gt [Math]::Min(12000, $text.Length * 2)) { throw 'local Qwen cleanup returned an empty or oversized draft' }
    foreach ($token in @(Get-WorkerProtectedTokens $text)) {
        if ([string]$draft -cnotmatch [regex]::Escape([string]$token)) { throw 'draft changed a protected path, number, negation, or model name; original retained' }
    }
    $record.status = 'ready'; $record.draft = [string]$draft; $record.error = ''
    Write-OrchPromptCleanRecord $Root $JobId $record
} catch {
    try { Set-WorkerFailed $Root $JobId ([string]$_.Exception.Message) } catch { }
} finally {
    try { [IO.File]::Delete($lock) } catch { }
}
