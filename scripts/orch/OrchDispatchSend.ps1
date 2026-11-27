# OrchDispatchSend.ps1 - Send-OrchDispatch: validate, gate, message or launch exactly once.
# Windows PowerShell 5.1 only. No kill, stop or archive anywhere.

if (-not (Test-Path function:Resolve-OrchDispatchDecision)) { . (Join-Path $PSScriptRoot 'OrchDispatchDecide.ps1') }
if (-not (Test-Path function:New-OrchDispatchRecord)) { . (Join-Path $PSScriptRoot 'OrchDispatchRecord.ps1') }
if (-not (Test-Path function:Throw-Orch)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Test-OrchUserSay)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }
if (-not (Test-Path function:Add-OrchThreadMessage)) { . (Join-Path $PSScriptRoot 'OrchThreads.ps1') }
if (-not (Test-Path function:Invoke-OrchThreadDeepSeek)) { $p = Join-Path $PSScriptRoot 'OrchThreadsTurns.ps1'; if (Test-Path -LiteralPath $p) { . $p } }
if (-not (Test-Path function:Find-OrchThreadNewRunDir)) { $p = Join-Path $PSScriptRoot 'OrchThreadsCollect.ps1'; if (Test-Path -LiteralPath $p) { . $p } }
if (-not (Test-Path function:Send-OrchChatMail)) { $p = Join-Path $PSScriptRoot 'OrchChatMail.ps1'; if (Test-Path -LiteralPath $p) { . $p } }
if (-not (Test-Path function:Get-OrchDispatchConfig)) { $p = Join-Path $PSScriptRoot 'OrchDispatchProfile.ps1'; if (Test-Path -LiteralPath $p) { . $p } }
if (-not (Test-Path function:Find-OrchDispatchTarget)) { $p = Join-Path $PSScriptRoot 'OrchDispatchMatch.ps1'; if (Test-Path -LiteralPath $p) { . $p } }
if (-not (Test-Path function:Get-OrchCodexChatLookup)) { $p = Join-Path $PSScriptRoot 'OrchCodexMail.ps1'; if (Test-Path -LiteralPath $p) { . $p } }

function Send-OrchDispatch {
    param([string] $Root = '', [string] $Task = '', [string[]] $Files = @(), [int] $UserSeq = 0, [string] $Actor = '', [string] $Target = '', [string] $Decision = '', [switch] $Preflight, [switch] $RequireSafeExisting, [string] $ExpectTarget = '')
    Require-OrchActor $Actor
    if (Test-Path function:Assert-OrchNotAgentActor) { Assert-OrchNotAgentActor $Root $Actor 'send a dispatch' }
    if ([string]::IsNullOrWhiteSpace($Root)) { Throw-Orch 3 'dispatch: -Root is required' }
    if ([string]::IsNullOrWhiteSpace($Task)) { Throw-Orch 3 'dispatch: -Task is required' }
    if (-not $Preflight -and $UserSeq -lt 1) { Throw-Orch 3 'dispatch: -UserSeq must be the seq of a recorded user.say event' }
    $read = $null
    if (-not $Preflight) {
        $read = Get-OrchReadState $Root
        $events = @()
        if ($null -ne $read.PSObject.Properties['Events']) { $events = @($read.Events) }
        elseif ($null -ne $read.PSObject.Properties['Store'] -and $null -ne $read.Store) { $events = @($read.Store.Events) }
        if (-not (Test-OrchUserSay $events $UserSeq)) { Throw-Orch 3 "dispatch: -UserSeq $UserSeq is not a recorded user.say event" }
    }

    # Settle any earlier dispatched run that has ended: one "Since handoff" block each.
    if (-not $Preflight -and (Test-Path function:Update-OrchDispatchRecords)) {
        try { $null = Update-OrchDispatchRecords -Root $Root } catch { }
    }

    $config = $null
    if (Test-Path function:Get-OrchDispatchConfig) { $config = Get-OrchDispatchConfig -Root $Root }
    $profiles = @()
    if (Test-Path function:Get-OrchDispatchProfiles) { $profiles = @(Get-OrchDispatchProfiles -Root $Root) }
    if (-not (Test-Path function:Find-OrchDispatchTarget)) { Throw-Orch 3 'dispatch: the matcher is not loaded' }
    $findArgs = @{ Task = $Task; Files = @($Files); Root = $Root }
    $findCmd = Get-Command Find-OrchDispatchTarget
    if ($findCmd.Parameters.ContainsKey('Config')) { $findArgs['Config'] = $config }
    if ($findCmd.Parameters.ContainsKey('Profiles')) { $findArgs['Profiles'] = $profiles }
    $match = Find-OrchDispatchTarget @findArgs
    if ($null -eq $match) { $match = [pscustomobject]@{ target = $null; score = 0.0; reason = ''; runnerUp = $null; queue = $false } }

    # Pick another: a named profile wins over the ranker's pick. The page may also send
    # the code score/reason that made it a candidate, when the match carries them.
    if (-not [string]::IsNullOrWhiteSpace($Target)) {
        $chosen = $null
        foreach ($p in @($profiles)) { if ((Get-OrchDispatchName $p) -ieq $Target.Trim()) { $chosen = $p; break } }
        if ($null -ne $chosen) {
            Set-OrchDispatchProp $match 'target' $chosen
            $used = $false
            foreach ($c in @(Get-OrchDispatchProp $match 'candidates' @())) {
                if ((Get-OrchDispatchName $c) -ieq $Target.Trim()) {
                    $cs = Get-OrchDispatchProp $c 'score' $null
                    if ($null -ne $cs) { try { Set-OrchDispatchProp $match 'score' ([double]$cs) } catch { } }
                    $cr = [string](Get-OrchDispatchProp $c 'reason' '')
                    if (-not [string]::IsNullOrWhiteSpace($cr)) { Set-OrchDispatchProp $match 'reason' $cr }
                    $used = $true; break
                }
            }
            if (-not $used) {
                $ps = Get-OrchDispatchProp $chosen 'score' $null
                if ($null -ne $ps) { try { Set-OrchDispatchProp $match 'score' ([double]$ps) } catch { } }
                $pr = [string](Get-OrchDispatchProp $chosen 'reason' '')
                if (-not [string]::IsNullOrWhiteSpace($pr)) { Set-OrchDispatchProp $match 'reason' $pr }
            }
        }
    }

    $mt = Get-OrchDispatchProp $match 'target' $null
    if ($mt -is [string]) { foreach ($p in @($profiles)) { if ((Get-OrchDispatchName $p) -ieq [string]$mt) { Set-OrchDispatchProp $match 'target' $p; break } } }
    $mr = Get-OrchDispatchProp $match 'runnerUp' $null
    if ($mr -is [string]) { foreach ($p in @($profiles)) { if ((Get-OrchDispatchName $p) -ieq [string]$mr) { Set-OrchDispatchProp $match 'runnerUp' $p; break } } }
    $match = Resolve-OrchDispatchDecision -Match $match -Config $config -Root $Root
    if ($null -eq $match) { Throw-Orch 3 'dispatch: the decision could not be resolved' }
    if (-not [string]::IsNullOrWhiteSpace($Decision)) {
        $forced = $Decision.Trim().ToLowerInvariant()
        if ($forced -notin @('resume-deepseek', 'message-claude', 'message-codex', 'fresh-seeded', 'fresh')) { Throw-Orch 3 'dispatch: -Decision must be resume-deepseek|message-claude|message-codex|fresh-seeded|fresh' }
        Set-OrchDispatchProp $match 'decision' $forced
        $oldReason = [string](Get-OrchDispatchProp $match 'decisionReason' '')
        Set-OrchDispatchProp $match 'decisionReason' (($oldReason + '; forced by -Decision').TrimStart(';', ' '))
        if ($forced -eq 'message-claude') { Set-OrchDispatchProp $match 'queue' $false; Set-OrchDispatchProp $match 'seedHandoff' '' }
        elseif ($forced -eq 'message-codex') { Set-OrchDispatchProp $match 'queue' $false; Set-OrchDispatchProp $match 'seedHandoff' '' }
        elseif ($forced -eq 'fresh-seeded') { Set-OrchDispatchProp $match 'seedHandoff' (Get-OrchDispatchHandoffFor (Get-OrchDispatchProp $match 'target' $null) $Root) }
        elseif ($forced -eq 'fresh') { Set-OrchDispatchProp $match 'seedHandoff' (Get-OrchDispatchClosestHandoff $match $Root) }
    }

    $targetObj = Get-OrchDispatchProp $match 'target' $null
    $runner = Get-OrchDispatchProp $match 'runnerUp' $null
    $targetName = Get-OrchDispatchName $targetObj
    if ([string]::IsNullOrWhiteSpace($targetName)) { $targetName = Get-OrchDispatchName $runner }
    $runnerName = Get-OrchDispatchName $runner
    $decisionValue = [string](Get-OrchDispatchProp $match 'decision' '')
    if ([string]::IsNullOrWhiteSpace($decisionValue)) { Throw-Orch 3 'dispatch: no decision' }
    $score = 0.0
    try { $score = [double](Get-OrchDispatchProp $match 'score' 0) } catch { $score = 0.0 }
    $reason = [string](Get-OrchDispatchProp $match 'reason' '')
    $seedHandoff = [string](Get-OrchDispatchProp $match 'seedHandoff' '')
    $decisionReason = [string](Get-OrchDispatchProp $match 'decisionReason' '')
    $queue = ConvertTo-OrchDispatchBool (Get-OrchDispatchProp $match 'queue' $false)
    $targetState = ([string](Get-OrchDispatchProp $targetObj 'state' '')).ToLowerInvariant()
    if ($decisionValue -notin @('message-claude', 'message-codex') -and $targetState -eq 'running') { $queue = $true }
    if ($Preflight) {
        return [ordered]@{ ok = $true; preflight = $true; target = $targetName; runnerUp = $runnerName; decision = $decisionValue; score = $score
            reason = $reason; queue = [bool]$queue; decisionReason = $decisionReason }
    }
    if ($RequireSafeExisting) {
        $currentTarget = [string](Get-OrchDispatchProp $targetObj 'name' '')
        $expectedOk = [string]::IsNullOrWhiteSpace($ExpectTarget) -or $currentTarget -ieq $ExpectTarget
        $safeDecision = $decisionValue -in @('resume-deepseek', 'message-claude', 'message-codex')
        if (-not $safeDecision -or [string]::IsNullOrWhiteSpace($currentTarget) -or -not $expectedOk) {
            $why = if (-not $safeDecision) { 'decision is now ' + $decisionValue } else { 'current target changed to ' + $currentTarget }
            $note = 'revalidation refused: ' + $why + '; no worker, mail or fresh run was started'
            return [ordered]@{ ok = $false; id = ''; target = $currentTarget; decision = $decisionValue; score = $score
                reason = $reason; runnerUp = $runnerName; status = 'needs-target'; launched = $false; pid = 0
                runDir = ''; mailId = ''; messageId = ''; revalidated = $true; note = $note }
        }
    }

    if ($queue -and $decisionValue -notin @('message-claude', 'message-codex')) {
        $id = New-OrchDispatchId $Root
        $rec = New-OrchDispatchRecord -Root $Root -Match $match -Task $Task -UserSeq $UserSeq -Actor $Actor -State 'queued' -Id $id `
            -Launch ([ordered]@{ launched = $false; status = 'queued'; queue = $true }) -Extra ([ordered]@{ decisionReason = $decisionReason; seedHandoff = $seedHandoff; queue = $true })
        return [ordered]@{ ok = $true; id = $id; target = $targetName; decision = $decisionValue; score = $score; reason = $reason; runnerUp = $runnerName
            status = 'queued'; launched = $false; pid = 0; runDir = ''; mailId = ''; messageId = ''; note = 'queued behind the running target; no process started' }
    }

    $bridgeHold = Get-OrchDispatchHoldInfo $read.State 'bridge-launch'
    $chatHold = [pscustomobject]@{ Set = $false; Reason = '' }
    if ($decisionValue -ne 'message-claude' -and -not [string]::IsNullOrWhiteSpace($targetName)) { $chatHold = Get-OrchDispatchHoldInfo $read.State ('chat:' + $targetName.ToLowerInvariant()) }
    if ($bridgeHold.Set -or $chatHold.Set) {
        $holdName = 'bridge-launch'; $holdReason = [string]$bridgeHold.Reason
        if ($chatHold.Set) { $holdName = 'chat:' + $targetName.ToLowerInvariant(); $holdReason = [string]$chatHold.Reason }
        $id = New-OrchDispatchId $Root
        $note = 'held: ' + $holdName + ' (' + $holdReason + ')'
        $rec = New-OrchDispatchRecord -Root $Root -Match $match -Task $Task -UserSeq $UserSeq -Actor $Actor -State 'held' -Id $id `
            -Launch ([ordered]@{ launched = $false; status = 'held'; hold = $holdName; holdReason = $holdReason }) `
            -Extra ([ordered]@{ decisionReason = $decisionReason; seedHandoff = $seedHandoff })
        return [ordered]@{ ok = $false; id = $id; target = $targetName; decision = $decisionValue; score = $score; reason = $reason; runnerUp = $runnerName
            status = 'held'; launched = $false; pid = 0; runDir = ''; mailId = ''; messageId = ''; note = $note }
    }

    if ($decisionValue -eq 'message-codex') {
        if ([string]::IsNullOrWhiteSpace($targetName)) { Throw-Orch 3 'dispatch: message-codex needs a target chat' }
        $lookup = Get-OrchCodexChatLookup -Root $Root -Name $targetName
        if (-not [string]::IsNullOrWhiteSpace([string]$lookup.Error)) { Throw-Orch 3 ('dispatch: Codex lookup failed: ' + [string]$lookup.Error) }
        if ($null -eq $lookup.Row) { Throw-Orch 3 ('dispatch: Codex chat not found: ' + $targetName) }
        $address = [string]$lookup.Row.address
        if ([string]::IsNullOrWhiteSpace($address)) { Throw-Orch 3 'dispatch: Codex chat has no mailbox address' }
        Set-OrchMailConsumerProvider $Root $address 'codex'
        $mailId = [string](Send-OrchMailMessage -Root $Root -From 'user-dashboard' -To $address -Text $Task -Urgent $false)
        $extra = @{ mailId = $mailId; delivery = 'queued'; address = $address; userSeq = [int]$UserSeq }
        $added = Add-OrchThreadMessage -Root $Root -Name $targetName -From 'user' -Route 'none' -Text $Task `
            -Status 'queued' -SourceId ('dispatch-mail:' + $mailId) -Extra $extra
        $messageId = [string]$added.Message.id
        $id = New-OrchDispatchId $Root
        $rec = New-OrchDispatchRecord -Root $Root -Match $match -Task $Task -UserSeq $UserSeq -Actor $Actor -State 'sent' -Id $id `
            -Launch ([ordered]@{ launched = $false; status = 'queued'; mailId = $mailId; messageId = $messageId; address = $address }) `
            -Extra ([ordered]@{ decisionReason = $decisionReason; seedHandoff = $seedHandoff })
        return [ordered]@{ ok = $true; id = $id; target = $targetName; decision = $decisionValue; score = $score; reason = $reason; runnerUp = $runnerName
            status = 'queued'; launched = $false; pid = 0; runDir = ''; mailId = $mailId; messageId = $messageId
            note = ('Codex mailbox queued at ' + $address + '; no consumer/read occurred') }
    }
    if ($decisionValue -eq 'message-claude') {
        if ([string]::IsNullOrWhiteSpace($targetName)) { Throw-Orch 3 'dispatch: message-claude needs a target chat' }
        $mail = Send-OrchChatMail -Root $Root -Name $targetName -Text $Task
        $id = New-OrchDispatchId $Root
        $mailId = [string](Get-OrchDispatchProp $mail 'id' '')
        $messageId = [string](Get-OrchDispatchProp $mail 'messageId' '')
        $rec = New-OrchDispatchRecord -Root $Root -Match $match -Task $Task -UserSeq $UserSeq -Actor $Actor -State 'sent' -Id $id `
            -Launch ([ordered]@{ launched = $false; status = [string](Get-OrchDispatchProp $mail 'status' 'sent'); mailId = $mailId; messageId = $messageId }) `
            -Extra ([ordered]@{ decisionReason = $decisionReason; seedHandoff = $seedHandoff })
        return [ordered]@{ ok = $true; id = $id; target = $targetName; decision = $decisionValue; score = $score; reason = $reason; runnerUp = $runnerName
            status = 'sent'; launched = $false; pid = 0; runDir = ''; mailId = $mailId; messageId = $messageId; note = 'one mailbox message' }
    }
    if ($decisionValue -eq 'resume-deepseek' -and [string]::IsNullOrWhiteSpace([string](Get-OrchDispatchProp $targetObj 'sessionId' ''))) { Throw-Orch 3 'dispatch: resume-deepseek needs the target chat session id' }
    if ([string]::IsNullOrWhiteSpace($targetName)) { Throw-Orch 3 'dispatch: a launch needs a target chat name' }
    if ($targetName -notmatch '^[a-z0-9][a-z0-9-]{0,39}$') { Throw-Orch 3 "dispatch: chat name must be [a-z0-9-]{1,40}: '$targetName'" }
    if ((Test-OrchUnderTestState $Root) -and [string]::IsNullOrWhiteSpace($env:ORCH_TEST_THREAD_LAUNCHER) -and [string]::IsNullOrWhiteSpace($env:ORCH_THREAD_BRIDGE_PATH)) {
        Throw-Orch 3 'dispatch: no DeepSeek launcher seam is set under test-state'
    }
    $slug = $targetName.ToLowerInvariant()
    $sessionId = ''
    if ($decisionValue -eq 'resume-deepseek') { $sessionId = [string](Get-OrchDispatchProp $targetObj 'sessionId' '') }
    if ($decisionValue -eq 'fresh') { $lab = Join-Path (Join-Path $Root 'dispatch-labs') $slug } else { $lab = [string](Get-OrchDispatchProp $targetObj 'lab' '') }
    if ([string]::IsNullOrWhiteSpace($lab)) { $lab = Join-Path (Join-Path $Root 'dispatch-labs') $slug }

    $id = New-OrchDispatchId $Root
    $brief = Write-OrchDispatchBrief -Root $Root -Match $match -Task $Task -Id $id
    $startedUtc = Get-OrchDispatchUtc; $launch = $null; $launchError = ''
    try {
        if ($decisionValue -eq 'resume-deepseek') { $launch = Invoke-OrchThreadDeepSeek -Root $Root -Name $targetName -TaskFile ([string]$brief.path) -Lab $lab -SessionId $sessionId }
        else { $launch = Invoke-OrchThreadDeepSeek -Root $Root -Name $targetName -TaskFile ([string]$brief.path) -Lab $lab }
    } catch { $launchError = $_.Exception.Message }
    if ($null -ne $launch -and $null -ne $launch.PSObject.Properties['ok'] -and -not [bool]$launch.ok) { $launchError = 'launcher refused' }
    if (-not [string]::IsNullOrWhiteSpace($launchError)) {
        $rec = New-OrchDispatchRecord -Root $Root -Match $match -Task $Task -UserSeq $UserSeq -Actor $Actor -State 'failed' -Id $id `
            -Launch ([ordered]@{ launched = $false; status = 'failed'; lab = $lab; taskFile = [string]$brief.path; sessionId = $sessionId; error = $launchError }) `
            -Extra ([ordered]@{ decisionReason = $decisionReason; seedHandoff = $seedHandoff })
        return [ordered]@{ ok = $false; id = $id; target = $targetName; decision = $decisionValue; score = $score; reason = $reason; runnerUp = $runnerName
            status = 'failed'; launched = $false; pid = 0; runDir = ''; mailId = ''; messageId = ''; note = $launchError }
    }
    if ($null -ne $launch -and $null -ne $launch.PSObject.Properties['startedUtc'] -and -not [string]::IsNullOrWhiteSpace([string]$launch.startedUtc)) { $startedUtc = [string]$launch.startedUtc }
    $pidValue = 0
    if ($null -ne $launch -and $null -ne $launch.PSObject.Properties['pid']) { $pidValue = [int]$launch.pid }
    $runDir = ''
    if ($null -ne $launch -and $null -ne $launch.PSObject.Properties['runDir']) { $runDir = [string]$launch.runDir }
    if ([string]::IsNullOrWhiteSpace($runDir) -and (Test-Path function:Find-OrchThreadNewRunDir)) {
        for ($i = 0; $i -lt 20; $i++) {
            $runDir = [string](Find-OrchThreadNewRunDir -Lab $lab -StartedUtc $startedUtc)
            if (-not [string]::IsNullOrWhiteSpace($runDir)) { break }
            Start-Sleep -Milliseconds 100
        }
    }
    $added = Add-OrchThreadMessage -Root $Root -Name $targetName -From 'deepseek' -Route 'deepseek' -Text ('dispatch: ' + $Task) -RunDir $runDir -Status 'running' -SourceId ('dispatch:' + $id)
    $messageId = [string]$added.Message.id
    if ([string]::IsNullOrWhiteSpace($messageId)) { $messageId = [string](Get-OrchDispatchProp $added 'id' '') }
    if ([string]::IsNullOrWhiteSpace($messageId)) { $messageId = [guid]::NewGuid().ToString() }
    $pending = [ordered]@{ messageId = $messageId; name = $targetName; text = ('dispatch: ' + $Task); taskFile = [string]$brief.path
        lab = $lab; pid = $pidValue; stdoutPath = ''; stderrPath = ''; startedUtc = $startedUtc; route = 'deepseek' }
    if (-not [string]::IsNullOrWhiteSpace($runDir)) { $pending['runDir'] = $runDir }
    if ($null -ne $launch) {
        foreach ($name in @('stdoutPath', 'stderrPath')) { if ($null -ne $launch.PSObject.Properties[$name]) { $pending[$name] = [string]$launch.$name } }
        if (-not [string]::IsNullOrWhiteSpace($sessionId)) { $pending['sessionId'] = $sessionId }
    }
    $null = Write-OrchThreadPending -Root $Root -Name $targetName -Record $pending
    if (-not [string]::IsNullOrWhiteSpace($runDir)) { $null = Add-OrchDispatchAttribution -Root $Root -RunPath $runDir -Chat $targetName -RecordId $id }
    $rec = New-OrchDispatchRecord -Root $Root -Match $match -Task $Task -UserSeq $UserSeq -Actor $Actor -State 'launched' -Id $id `
        -Launch ([ordered]@{ launched = $true; status = 'running'; pid = $pidValue; runDir = $runDir; lab = $lab; taskFile = [string]$brief.path; messageId = $messageId; sessionId = $sessionId; startedUtc = $startedUtc }) `
        -Extra ([ordered]@{ decisionReason = $decisionReason; seedHandoff = $seedHandoff })
    return [ordered]@{ ok = $true; id = $id; target = $targetName; decision = $decisionValue; score = $score; reason = $reason; runnerUp = $runnerName
        status = 'launched'; launched = $true; pid = $pidValue; runDir = $runDir; mailId = ''; messageId = $messageId; note = ('brief=' + [string]$brief.path) }
}
