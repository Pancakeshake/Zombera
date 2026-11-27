# OrchChatView.ps1 - the page's chat rows and the one visible error path.
# A chat read error is never turned into "0 chats": it is logged once to watch.log and
# the page renders "chats unavailable: <message>".
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchChatRows)) { . (Join-Path $PSScriptRoot 'OrchChats.ps1') }

$script:OrchChatViewLoggedErrors = @{}

function Add-OrchChatViewLog {
    param([string] $Root, [string] $Message)
    $key = [string]$Message
    if ($script:OrchChatViewLoggedErrors.ContainsKey($key)) { return }
    $script:OrchChatViewLoggedErrors[$key] = $true
    if (Test-Path function:Add-OrchUsageLog) {
        Add-OrchUsageLog $Root ('chats unavailable: ' + $Message)
    }
}

function Get-OrchUsageChatViewResult {
    param([string] $Root)
    $result = [ordered]@{ rows = @(); error = ''; codexError = '' }
    # A test-state page is fixture-only unless the suite explicitly points it at chats.
    if ((Test-OrchUnderTestState $Root) -and [string]::IsNullOrWhiteSpace($env:ORCH_TEST_CHATS_SESSIONS_ROOT)) {
        return [pscustomobject]$result
    }
    try {
        $rows = @(Get-OrchChatRows -StateRoot $Root -IncludeArchived)
    } catch {
        $message = $_.Exception.Message
        if ([string]::IsNullOrWhiteSpace($message)) { $message = 'chat rows could not be read' }
        $result.error = $message
        Add-OrchChatViewLog $Root $message
        return [pscustomobject]$result
    }
    $view = @()
    foreach ($r in @($rows)) {
        $age = 'n/a'
        if (-not [string]::IsNullOrWhiteSpace([string]$r.lastActivityUtc)) {
            try {
                $when = [DateTime]::Parse([string]$r.lastActivityUtc, [Globalization.CultureInfo]::InvariantCulture,
                    [Globalization.DateTimeStyles]::RoundtripKind)
                $age = Format-OrchUsageAge ([Math]::Max(0, ([DateTime]::UtcNow - $when.ToUniversalTime()).TotalSeconds))
            } catch { }
        }
        $view += [ordered]@{
            name = [string]$r.name; title = [string]$r.title; branch = [string]$r.branch
            cwd = [string]$r.cwd; worktree = [string]$r.worktree; state = [string]$r.state; carrier = [string]$r.carrier
            status = [string]$r.status; needsAction = [string]$r.needsAction
            lastActivityUtc = [string]$r.lastActivityUtc; lastActivityAge = $age
            turns = [int]$r.turns; spawnedFrom = [string]$r.spawnedFrom; sessionId = [string]$r.sessionId
            cliSessionId = [string]$r.cliSessionId; spawnedFromId = [string]$r.spawnedFromId
            spawnedFromTitle = [string]$r.spawnedFromTitle; model = [string]$r.model
            isArchived = [bool]$r.isArchived; address = [string]$r.address
            kind = [string]$r.kind; archivedKnown = [bool]$r.archivedKnown
            tokens = [long]$r.tokens; tokensKnown = [bool]$r.tokensKnown
            tokenInput = [long]$r.tokenInput; tokenOutput = [long]$r.tokenOutput
            tokenCached = [long]$r.tokenCached; tokenReasoning = [long]$r.tokenReasoning
            messages = @($r.messages)
        }
    }
    $result.codexError = [string]$script:OrchChatCodexError
    $result.rows = @($view)
    return [pscustomobject]$result
}

# Back-compat wrapper: callers that only need rows still get them, but never a silent 0.
function Get-OrchUsageChatView {
    param([string] $Root)
    $read = Get-OrchUsageChatViewResult -Root $Root
    return @($read.rows)
}
