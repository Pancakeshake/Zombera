# Test-ChatRouting.ps1 - focused fake-only checks for the root Auto -> existing dispatch
# connection, the GrandPlan fallback and the no-user.say-for-agent rule.
# Windows PowerShell 5.1 only. Every write is under the lab test-state.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state = Join-Path (Join-Path $labRoot 'test-state') ('chat-routing-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $state -Force
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
$script:pass = 0; $script:fail = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:pass++; Write-Host ('  ok    ' + $Name) }
    else { $script:fail++; Write-Host ('  FAIL  ' + $Name + ' ' + $Detail) }
}
function Get-SayCount {
    $path = Join-Path $state 'events.jsonl'
    if (-not (Test-Path -LiteralPath $path)) { return 0 }
    $n = 0
    foreach ($line in @([IO.File]::ReadLines($path, [Text.Encoding]::UTF8))) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $e = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
        if ([string]$e.cmd -eq 'user.say') { $n++ }
    }
    return $n
}
function Get-ThreadText([string] $Name) {
    return ((@(Read-OrchThreadMessages -Root $state -Name $Name) | ForEach-Object { [string]$_.text }) -join "`n")
}
$script:preflightDecision = 'resume-deepseek'; $script:preflightTarget = 'melee-weapons'; $script:preflightScore = 5.0; $script:preflightRunner = 'power-grid'
$script:dispatchCalls = 0; $script:preflightCalls = 0; $script:gpCalls = 0
$script:actualMode = ''; $script:lastDecision = ''; $script:lastRequire = $false; $script:lastExpect = ''
function Send-OrchDispatch {
    param([string] $Root = '', [string] $Task = '', [string[]] $Files = @(), [int] $UserSeq = 0,
        [string] $Actor = '', [string] $Target = '', [string] $Decision = '', [switch] $Preflight,
        [switch] $RequireSafeExisting, [string] $ExpectTarget = '')
    if ($Preflight) {
        $script:preflightCalls++
        return [ordered]@{ ok = $true; preflight = $true; target = $script:preflightTarget
            runnerUp = $script:preflightRunner; decision = $script:preflightDecision; score = $script:preflightScore
            queue = $false; reason = 'fixture'; decisionReason = 'fixture decision' }
    }
    $script:dispatchCalls++
    $script:lastDecision = $Decision
    $script:lastRequire = [bool]$RequireSafeExisting
    $script:lastExpect = $ExpectTarget
    if ($UserSeq -lt 1) { throw 'dispatch fixture received no user.say seq' }
    if ($script:actualMode -eq 'refuse') {
        return [pscustomobject]@{ ok = $false; id = ''; target = $Target; decision = 'fresh-seeded'
            status = 'needs-target'; note = 'revalidation refused: decision is now fresh-seeded; no worker, mail or fresh run was started'; route = 'auto' }
    }
    return [pscustomobject]@{ ok = $true; id = 'dispatch-fixture'; target = $Target; decision = 'resume-deepseek'
        status = 'queued'; note = 'queued at fixture target'; route = 'auto' }
}
function Start-OrchThreadGrandPlanTurn {
    param([string] $Root, [string] $Name, [string] $Text, [string] $MessageId, [string] $Route = 'auto')
    $script:gpCalls++
    return [pscustomobject]@{ ok = $true; id = $MessageId; status = 'sent'; note = 'configured GrandPlan brain'; route = $Route }
}

Write-Host 'root Auto: safe contextual target'
$safe = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'Fix navmesh pathing in Assets/01_Game/Nav/NavMeshBuilder.cs' -Route auto -Actor 'user-dashboard'
Check 'a safe match goes through dispatch, not the GrandPlan turn' ($safe.status -eq 'queued' -and $script:dispatchCalls -eq 1 -and $script:gpCalls -eq 0) "status=$($safe.status) dispatch=$($script:dispatchCalls) gp=$($script:gpCalls)"
Check 'the root records exactly one user.say for the human words' ((Get-SayCount) -eq 1) "say=$(Get-SayCount)"
Check 'the root passes no stale forced decision and requires current-target revalidation' ($script:lastDecision -eq '' -and $script:lastRequire -and $script:lastExpect -eq 'melee-weapons') "decision=$($script:lastDecision) require=$($script:lastRequire) expect=$($script:lastExpect)"
Check 'the root shows the destination and honest queued status' ((Get-ThreadText 'grandplan').Contains('routed to melee-weapons') -and (Get-ThreadText 'grandplan').Contains('queued')) 'missing inline status'

Write-Host 'root Auto: ambiguous contextual work asks inline'
$script:preflightDecision = 'fresh'; $script:preflightScore = 1.0
$ask = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'Fix navmesh pathing in Assets/01_Game/Nav/NavMeshBuilder.cs' -Route auto -Actor 'user-dashboard'
Check 'ambiguous contextual work asks and sends nothing' ($ask.status -eq 'needs-target' -and $script:dispatchCalls -eq 1 -and $script:gpCalls -eq 0) "status=$($ask.status) dispatch=$($script:dispatchCalls) gp=$($script:gpCalls)"
Check 'the inline ambiguity answer names the choice and no send' ((Get-ThreadText 'grandplan').Contains('needs-target') -and (Get-ThreadText 'grandplan').Contains('nothing was sent')) 'missing ask'
Check 'ambiguity adds no user.say' ((Get-SayCount) -eq 1) "say=$(Get-SayCount)"

Write-Host 'root Auto: zero-match work asks instead of entering the work brain'
$script:preflightTarget = ''; $script:preflightRunner = ''; $script:preflightScore = 0.0; $script:preflightDecision = 'fresh'
$zero = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'implement a brand new subsystem' -Route auto -Actor 'user-dashboard'
Check 'zero-match work asks inline and sends nothing' ($zero.status -eq 'needs-target' -and $script:dispatchCalls -eq 1 -and $script:gpCalls -eq 0) "status=$($zero.status) dispatch=$($script:dispatchCalls) gp=$($script:gpCalls)"
Check 'zero-match work never records user.say or starts a fresh worker' ((Get-SayCount) -eq 1) "say=$(Get-SayCount)"

Write-Host 'root Auto: eligibility change between preflight and send is refused'
$script:preflightTarget = 'melee-weapons'; $script:preflightRunner = 'power-grid'; $script:preflightScore = 5.0; $script:preflightDecision = 'resume-deepseek'
$script:actualMode = 'refuse'
$reval = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'Fix navmesh pathing in Assets/01_Game/Nav/NavMeshBuilder.cs' -Route auto -Actor 'user-dashboard'
$script:actualMode = ''
Check 'a revalidation refusal returns needs-target, not a fake success' ($reval.status -eq 'needs-target' -and $script:dispatchCalls -eq 2 -and $script:gpCalls -eq 0) "status=$($reval.status) dispatch=$($script:dispatchCalls) gp=$($script:gpCalls)"
Check 'the root shows the revalidation refusal honestly' ((Get-ThreadText 'grandplan').Contains('routing blocked') -and (Get-ThreadText 'grandplan').Contains('revalidation refused')) 'missing blocked status'
Check 'a revalidation refusal starts no worker and records only the human words' ((Get-SayCount) -eq 2) "say=$(Get-SayCount)"

Write-Host 'root Auto: general conversation keeps the configured brain'
$script:preflightTarget = ''; $script:preflightRunner = ''; $script:preflightScore = 0.0
$chat = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'How are the chats doing?' -Route auto -Actor 'user-dashboard'
Check 'a general question falls through to GrandPlan' ($script:gpCalls -eq 1 -and $script:dispatchCalls -eq 2) "gp=$($script:gpCalls) dispatch=$($script:dispatchCalls)"
Check 'general conversation does not create user.say' ((Get-SayCount) -eq 2) "say=$(Get-SayCount)"

Write-Host 'root Auto: control request does not become a work dispatch'
$script:preflightTarget = 'melee-weapons'; $script:preflightRunner = 'power-grid'; $script:preflightScore = 5.0; $script:preflightDecision = 'resume-deepseek'
$ctrl = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'pause the melee chat' -Route auto -Actor 'user-dashboard'
Check 'a control request stays on the existing GrandPlan/control path' ($script:gpCalls -eq 2 -and $script:dispatchCalls -eq 2) "gp=$($script:gpCalls) dispatch=$($script:dispatchCalls)"
Check 'a control request adds no user.say or launch' ((Get-SayCount) -eq 2) "say=$(Get-SayCount)"

Write-Host 'agent/forwarded output never becomes user.say'
$gpBefore = $script:gpCalls
$null = Send-OrchThreadMessage -Root $state -Name 'grandplan' -Text 'Fix navmesh pathing from agent output' -Route auto -Actor 'user-dashboard' -FromGrandPlan
Check 'a forwarded GrandPlan message never dispatches or records user.say' ($script:dispatchCalls -eq 2 -and $script:gpCalls -eq ($gpBefore + 1) -and (Get-SayCount) -eq 2) "dispatch=$($script:dispatchCalls) gp=$($script:gpCalls) say=$(Get-SayCount)"

Write-Host ''
Write-Host ('chat routing: ' + $script:pass + ' passed, ' + $script:fail + ' failed')
if ($script:fail -gt 0) { exit 1 }
exit 0
