# Test-ChatTopicRoute.ps1 - offline topic+provider routing: Claude/Codex tooling targets,
# no matching provider, Other, low confidence, archived exclusion and one-forward idempotency.
# Windows PowerShell 5.1 only. Every write is under the lab test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-topic-route-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testBase, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside test-state: $full" }
    return $full
}
$root = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Detected, [string] $Detail = '') { Check ('must-detect: ' + $What) $Detected $Detail }
function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $root $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

foreach ($f in @('OrchStore.ps1', 'OrchChatTopics.ps1', 'OrchChatTopicRoute.ps1', 'OrchThreads.ps1')) {
    . (Join-Path $labRoot ('scripts\orch\' + $f))
}

$script:Rows = @()
$script:Dispatches = 0
$script:SayCount = 0
$script:GpCalls = 0
$script:ProfileProvider = 'claude'
$script:LastDispatch = $null
function Get-OrchChatRows {
    param([string] $SessionsRoot = '', [string] $ProjectsRoot = '', [string] $RepoPrefix = '', [string] $StateRoot = '',
        [switch] $IncludeArchived, [string] $HandoffRoot = '', [switch] $NoWriteCache)
    return @($script:Rows)
}
function Send-OrchDispatch {
    param([string] $Root = '', [string] $Task = '', [string[]] $Files = @(), [int] $UserSeq = 0,
        [string] $Actor = '', [string] $Target = '', [string] $Decision = '', [switch] $Preflight,
        [switch] $RequireSafeExisting, [string] $ExpectTarget = '')
    if ($Preflight) {
        return [ordered]@{ ok = $true; preflight = $true; target = $Target; decision = $Decision; score = 0.0 }
    }
    $script:Dispatches++
    $script:LastDispatch = [pscustomobject]@{
        Task = $Task; UserSeq = $UserSeq; Actor = $Actor; Target = $Target; Decision = $Decision
        Require = [bool]$RequireSafeExisting; Expect = $ExpectTarget
    }
    return [pscustomobject]@{
        ok = $true; id = ('dispatch-' + [string]$script:Dispatches); target = $Target; decision = $Decision
        status = 'sent'; note = 'fixture mailbox delivery'; launched = $false; pid = 0; runDir = ''
        mailId = 'mail-fixture'; messageId = 'message-fixture'
    }
}
function Invoke-UserSay {
    param($Parsed, [string] $Root, [string] $Actor)
    $script:SayCount++
    return [pscustomobject]@{ Data = [pscustomobject]@{ seq = $script:SayCount } }
}
function Resolve-OrchEffectiveProfile {
    param([string] $Root, [string] $RequestedProfile, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $profile = [pscustomobject]@{
        id = [string]$RequestedProfile; label = 'Fixture'; provider = [string]$script:ProfileProvider
        model = 'fixture-model'; effort = 'high'; available = $true; imageSupport = $true
    }
    return [pscustomobject]@{
        ok = $true; requestedProfile = [string]$RequestedProfile; effectiveProfile = [string]$RequestedProfile
        reason = 'fixture profile'; profile = $profile
    }
}
function Get-OrchOrchestratorCatalog {
    param([string] $Root, [DateTime] $NowUtc = [DateTime]::UtcNow)
    return [pscustomobject]@{ profiles = @(); selectedProfile = 'fixture'; workerAuto = $false; workers = @() }
}
function Set-OrchOrchestratorSelection {
    param([string] $Root, [string] $ProfileId = '', [object] $WorkerAuto = $null,
        [string[]] $Workers = $null, [object] $LowUsageThresholdPercent = $null)
    return $null
}
function Start-OrchThreadGrandPlanTurn {
    param([string] $Root, [string] $Name, [string] $Text, [string] $MessageId, [string] $Route = 'auto',
        [string] $RequestedProfile = '', [string] $ProfileId = '', [string] $RoutingReason = '',
        $Attachments = @(), [bool] $WorkerAuto = $false, [string[]] $Workers = @(), [string] $PromptDraft = '')
    $script:GpCalls++
    return [pscustomobject]@{ ok = $true; id = $MessageId; status = 'sent'; note = 'fixture grand turn'; route = $Route }
}
function New-Row([string] $Name, [string] $Title, [string] $Carrier, [string] $Activity = '2026-11-08T00:00:00.000Z',
    [bool] $Archived = $false, [bool] $ReadOnly = $false, [string] $Parent = '') {
    return [pscustomobject]@{
        name = $Name; title = $Title; carrier = $Carrier; state = 'idle'; lastActivityUtc = $Activity
        isArchived = $Archived; readOnly = $ReadOnly; parent = $Parent
    }
}
function Set-TopicAssignments([string] $CaseRoot, $Map) {
    $assign = [ordered]@{}
    foreach ($key in @($Map.Keys)) {
        $assign[[string]$key] = [ordered]@{ topic = [string]$Map[$key]; by = 'rule'; at = ''; titleHash = '' }
    }
    $store = [ordered]@{ version = 1; topics = @(); assign = $assign; related = [ordered]@{} }
    Write-OrchChatTopicsStore -Root $CaseRoot -Store $store
}
function Get-NoteCount([string] $CaseRoot, [string] $MessageId) {
    return @(Read-OrchThreadMessages -Root $CaseRoot -Name 'grandplan' | Where-Object { [string]$_.sourceId -eq ('topic-route:' + $MessageId) }).Count
}

$toolingText = 'Please fix the orchestrator tooling dispatch bug'

Write-Host 'claude+tooling and codex+tooling select the matching provider chat'
$case = New-Case 'tooling'
$script:Rows = @(
    (New-Row 'claude-tooling' 'Orchestration tooling Claude' 'claude' '2026-11-08T01:00:00.000Z'),
    (New-Row 'codex-tooling' 'Orchestration tooling Codex' 'codex' '2026-11-08T02:00:00.000Z')
)
Set-TopicAssignments $case ([ordered]@{ 'claude-tooling' = 'Orchestration & tooling'; 'codex-tooling' = 'Orchestration & tooling' })
$claude = Resolve-OrchTopicTarget -Root $case -Text $toolingText -Provider 'claude'
Check 'claude+tooling resolves the Claude orchestration/tooling chat' `
    ([string]$claude.topic -eq 'Orchestration & tooling' -and [string]$claude.provider -eq 'claude' -and [string]$claude.targetChat -eq 'claude-tooling') `
    ("topic=$($claude.topic) provider=$($claude.provider) target=$($claude.targetChat)")
$codex = Resolve-OrchTopicTarget -Root $case -Text $toolingText -Provider 'codex'
Check 'codex+tooling resolves the Codex orchestration/tooling chat' `
    ([string]$codex.topic -eq 'Orchestration & tooling' -and [string]$codex.provider -eq 'codex' -and [string]$codex.targetChat -eq 'codex-tooling') `
    ("topic=$($codex.topic) provider=$($codex.provider) target=$($codex.targetChat)")

Write-Host 'no provider match stays with the grand orchestrator'
$case = New-Case 'no-provider'
$script:Rows = @((New-Row 'claude-tooling' 'Orchestration tooling Claude' 'claude'))
Set-TopicAssignments $case ([ordered]@{ 'claude-tooling' = 'Orchestration & tooling' })
$noMatch = Resolve-OrchTopicTarget -Root $case -Text $toolingText -Provider 'codex'
Check 'codex+tooling with only a Claude chat returns no target' `
    ([string]$noMatch.targetChat -eq '' -and [string]$noMatch.reason -match 'no existing codex') `
    ("target=$($noMatch.targetChat) reason=$($noMatch.reason)")

Write-Host 'Other and low confidence stay with the grand orchestrator'
$case = New-Case 'other'
$script:Rows = @((New-Row 'claude-tooling' 'Orchestration tooling Claude' 'claude'))
Set-TopicAssignments $case ([ordered]@{ 'claude-tooling' = 'Orchestration & tooling' })
$other = Resolve-OrchTopicTarget -Root $case -Text 'hello there, how are you today?' -Provider 'claude'
Check 'an Other topic returns no target and says why' `
    ([string]$other.topic -eq 'Other' -and [string]$other.targetChat -eq '' -and [string]$other.reason -match 'Other') `
    ("topic=$($other.topic) target=$($other.targetChat) reason=$($other.reason)")
$ambiguous = Resolve-OrchTopicTarget -Root $case -Text 'Fix the animation hand pose and the inventory item stack' -Provider 'claude'
Check 'an ambiguous text is low confidence and returns no target' `
    ([double]$ambiguous.confidence -lt 0.75 -and [string]$ambiguous.targetChat -eq '') `
    ("confidence=$($ambiguous.confidence) target=$($ambiguous.targetChat) topic=$($ambiguous.topic)")

Write-Host 'archived chats are excluded and activity picks the newest live chat'
$case = New-Case 'archived'
$script:Rows = @(
    (New-Row 'claude-live' 'Orchestration tooling live' 'claude' '2026-11-08T01:00:00.000Z'),
    (New-Row 'claude-archived' 'Orchestration tooling archived' 'claude' '2026-11-08T03:00:00.000Z' $true)
)
Set-TopicAssignments $case ([ordered]@{ 'claude-live' = 'Orchestration & tooling'; 'claude-archived' = 'Orchestration & tooling' })
$live = Resolve-OrchTopicTarget -Root $case -Text $toolingText -Provider 'claude'
Check 'the archived, more recent chat is skipped in favour of the live chat' `
    ([string]$live.targetChat -eq 'claude-live') ("target=$($live.targetChat)")
$case = New-Case 'archived-only'
$script:Rows = @((New-Row 'claude-archived' 'Orchestration tooling archived' 'claude' '2026-11-08T03:00:00.000Z' $true))
Set-TopicAssignments $case ([ordered]@{ 'claude-archived' = 'Orchestration & tooling' })
$archivedOnly = Resolve-OrchTopicTarget -Root $case -Text $toolingText -Provider 'claude'
Check 'an archived-only topic returns no target' ([string]$archivedOnly.targetChat -eq '') ("target=$($archivedOnly.targetChat)")

Write-Host 'the same user message id is forwarded at most once'
$case = New-Case 'double-forward'
$script:Rows = @((New-Row 'claude-tooling' 'Orchestration tooling Claude' 'claude' '2026-11-08T01:00:00.000Z'))
Set-TopicAssignments $case ([ordered]@{ 'claude-tooling' = 'Orchestration & tooling' })
$script:Dispatches = 0; $script:SayCount = 0; $script:LastDispatch = $null
$first = Invoke-OrchTopicRouteForward -Root $case -Name 'grandplan' -Text $toolingText -MessageId 'msg-double-1' -Actor 'user-dashboard' -Provider 'claude'
$second = Invoke-OrchTopicRouteForward -Root $case -Name 'grandplan' -Text $toolingText -MessageId 'msg-double-1' -Actor 'user-dashboard' -Provider 'claude'
Check 'the first topic route dispatches once with a Claude mailbox decision' `
    ([string]$first.status -eq 'sent' -and $script:Dispatches -eq 1 -and [string]$script:LastDispatch.Target -eq 'claude-tooling' -and [string]$script:LastDispatch.Decision -eq 'message-claude') `
    ("status=$($first.status) dispatches=$($script:Dispatches) target=$($script:LastDispatch.Target) decision=$($script:LastDispatch.Decision)")
Check 'the repeated message id is a duplicate and never dispatches again' `
    ([string]$second.status -eq 'duplicate' -and $script:Dispatches -eq 1 -and $script:SayCount -eq 1) `
    ("status=$($second.status) dispatches=$($script:Dispatches) says=$($script:SayCount)")
Check 'the grand chat keeps one routing line for the message' `
    ((Get-NoteCount $case 'msg-double-1') -eq 1 -and
     ((@(Read-OrchThreadMessages -Root $case -Name 'grandplan' | ForEach-Object { [string]$_.text }) -join "`n").Contains('routed to claude-tooling (topic Orchestration & tooling, claude)'))) `
    ("notes=$(Get-NoteCount $case 'msg-double-1')")
MustDetect 'the duplicate guard is real: a second dispatch would raise the count' ($script:Dispatches -eq 1) ("dispatches=$($script:Dispatches)")

Write-Host 'explicit profile send uses the route and stays idempotent'
$case = New-Case 'explicit-send'
$script:Rows = @(
    (New-Row 'claude-tooling' 'Orchestration tooling Claude' 'claude' '2026-11-08T01:00:00.000Z'),
    (New-Row 'codex-tooling' 'Orchestration tooling Codex' 'codex' '2026-11-08T02:00:00.000Z')
)
Set-TopicAssignments $case ([ordered]@{ 'claude-tooling' = 'Orchestration & tooling'; 'codex-tooling' = 'Orchestration & tooling' })
$script:Dispatches = 0; $script:SayCount = 0; $script:GpCalls = 0; $script:ProfileProvider = 'claude'; $script:LastDispatch = $null
$sent = Send-OrchThreadMessage -Root $case -Name 'grandplan' -Text $toolingText -Route 'auto' -Actor 'user-dashboard' `
    -ProfileId 'claude-fixture' -ServerMessageId 'msg-send-1'
Check 'an explicit Claude profile forwards instead of starting the GrandPlan turn' `
    ([string]$sent.status -eq 'sent' -and $script:Dispatches -eq 1 -and $script:GpCalls -eq 0 -and [string]$script:LastDispatch.Target -eq 'claude-tooling') `
    ("status=$($sent.status) dispatches=$($script:Dispatches) gp=$($script:GpCalls) target=$($script:LastDispatch.Target)")
$repeated = Send-OrchThreadMessage -Root $case -Name 'grandplan' -Text $toolingText -Route 'auto' -Actor 'user-dashboard' `
    -ProfileId 'claude-fixture' -ServerMessageId 'msg-send-1'
Check 'the repeated explicit-profile send does not forward twice' `
    ([string]$repeated.status -eq 'duplicate' -and $script:Dispatches -eq 1 -and $script:GpCalls -eq 0) `
    ("status=$($repeated.status) dispatches=$($script:Dispatches) gp=$($script:GpCalls)")

$script:Dispatches = 0; $script:GpCalls = 0; $script:ProfileProvider = 'codex'; $script:LastDispatch = $null
$codexSent = Send-OrchThreadMessage -Root $case -Name 'grandplan' -Text $toolingText -Route 'auto' -Actor 'user-dashboard' `
    -ProfileId 'gpt61-fixture' -ServerMessageId 'msg-send-codex-1'
Check 'an explicit Codex profile forwards with the Codex mailbox decision' `
    ([string]$codexSent.status -eq 'sent' -and $script:Dispatches -eq 1 -and [string]$script:LastDispatch.Target -eq 'codex-tooling' -and [string]$script:LastDispatch.Decision -eq 'message-codex') `
    ("status=$($codexSent.status) dispatches=$($script:Dispatches) target=$($script:LastDispatch.Target) decision=$($script:LastDispatch.Decision)")

Write-Host 'a text without a provider chat stays on the existing GrandPlan path'
$case = New-Case 'stay-send'
$script:Rows = @((New-Row 'claude-tooling' 'Orchestration tooling Claude' 'claude'))
Set-TopicAssignments $case ([ordered]@{ 'claude-tooling' = 'Orchestration & tooling' })
$script:Dispatches = 0; $script:GpCalls = 0; $script:ProfileProvider = 'claude'
$stayed = Send-OrchThreadMessage -Root $case -Name 'grandplan' -Text 'hello there, how are you today?' -Route 'auto' -Actor 'user-dashboard' `
    -ProfileId 'claude-fixture' -ServerMessageId 'msg-stay-1'
Check 'an Other-topic explicit send starts the GrandPlan turn and sends nothing' `
    ([string]$stayed.status -eq 'sent' -and $script:GpCalls -eq 1 -and $script:Dispatches -eq 0 -and
     -not [string]::IsNullOrWhiteSpace([string]$stayed.topicRoutingReason)) `
    ("status=$($stayed.status) gp=$($script:GpCalls) dispatches=$($script:Dispatches) reason=$($stayed.topicRoutingReason)")

Write-Host ''
Write-Host ('chat topic route: ' + $script:passes + ' passed, ' + $script:failures + ' failed')
if ($script:failures -gt 0) { exit 1 }
exit 0
