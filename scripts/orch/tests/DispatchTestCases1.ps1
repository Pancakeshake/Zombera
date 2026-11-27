# DispatchTestCases1.ps1 - T18 must-detects 1-7, each on a broken copy first.
# Windows PowerShell 5.1 only.

$taskFile = 'Fix weapons bug in Assets/01_Game/Power/PowerGrid.cs'
$powerProfile = Find-DispatchProfile 'power-grid'
$meleeProfile = Find-DispatchProfile 'melee-weapons'
$idleProfile = Find-DispatchProfile 'deep-idle'
$bigProfile = Find-DispatchProfile 'deep-big'

Write-Host '1. file overlap beats word overlap'
$broken = Invoke-DispatchBroken 'OrchDispatchCode.ps1' @(
    @{ Old = '$points = 6'; New = '$points = 0' },
    @{ Old = '$points = 4'; New = '$points = 0' },
    @{ Old = '$out.score += 2'; New = '$out.score += 0' }
) { (New-DispatchMatch -Task $taskFile -NoRanker).target }
$real = (New-DispatchMatch -Task $taskFile -NoRanker).target
MustDetect 'broken scoring ignores the shared file and picks the word-overlap chat' ([string]$broken -eq 'melee-weapons') "broken=$broken"
Check 'the shared file outweighs the word overlap' ([string]$real -eq 'power-grid') "real=$real"

Write-Host '2. a ranker pick with zero code overlap is dropped'
Set-DispatchFakeOllama 'zeppelin-noise' 'The task is about the airship and zeppelin context.'
$broken = Invoke-DispatchBroken 'OrchDispatchMatch.ps1' @(
    @{ Old = 'if ([double]$picked.score -le 0) { $dropped = ''zero code overlap'' }'; New = 'if ($false) { $dropped = ''zero code overlap'' }' }
) { $m = New-DispatchMatch -Task $taskFile; [pscustomobject]@{ target = [string]$m.target; dropped = [string]$m.droppedReason } }
Reset-DispatchModules
Set-DispatchFakeOllama 'zeppelin-noise' 'The task is about the airship and zeppelin context.'
$real = New-DispatchMatch -Task $taskFile
MustDetect 'broken code keeps the zero-overlap ranker pick' ([string]$broken.target -eq 'zeppelin-noise') "broken=$($broken.target)"
Check 'zero code overlap drops the pick and falls back to code order' ([string]$real.target -eq 'power-grid' -and [string]$real.droppedReason -eq 'zero code overlap') "real=$($real.target) dropped=$($real.droppedReason) pick=$($real.rankerPick) ranker=$($real.ranker) err=$($real.rankerError)"

Write-Host '3. an ungrounded reason is replaced by the code facts'
$badReason = 'Use seq 999999 and Z:\missing\Nope.cs for this.'
$broken = Invoke-DispatchBroken 'OrchDispatchCode.ps1' @(
    @{ Old = 'try { return [bool](Get-OrchSummaryGrounding -Summary $Reason -Facts @($list.ToArray()) -Input $Task -Names $names).ok }'; New = 'try { return $true }' }
) { Set-DispatchFakeOllama 'power-grid' $badReason; $m = New-DispatchMatch -Task $taskFile; [pscustomobject]@{ reason = [string]$m.reason; grounded = [bool]$m.grounded } }
Reset-DispatchModules
Set-DispatchFakeOllama 'power-grid' $badReason
$real = New-DispatchMatch -Task $taskFile
MustDetect 'broken grounding keeps the invented number and path' ($broken.reason -match '999999' -and $broken.reason -match 'Nope\.cs') "broken=$($broken.reason)"
Check 'the ungrounded reason is replaced by the code facts' ($real.reason -notmatch '999999' -and $real.reason -notmatch 'Nope\.cs' -and [bool]$real.grounded -eq $false) "real=$($real.reason) grounded=$($real.grounded)"

Write-Host '4. an idle DeepSeek chat under the limit resumes in its own lab'
$task = 'Fix navmesh pathing in Assets/01_Game/Nav/NavMeshBuilder.cs'
Set-DispatchFakeOllama 'deep-idle' 'The chat owns the navmesh pathing work.'
Set-DispatchFakeLauncher
$launchBefore = @(Get-DispatchLaunches).Count
$r = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
$launch = @(Get-DispatchLaunches)[$launchBefore]
Check 'resume-deepseek was decided' ($r.decision -eq 'resume-deepseek' -and $r.status -eq 'launched') "decision=$($r.decision) status=$($r.status)"
Check 'the launch uses the chat''s own session id' ([string]$launch.sessionId -eq 'local_ds_idle') "session=$($launch.sessionId)"
Check 'the launch uses the chat''s own lab' ([string]$launch.lab -eq [string]$idleProfile.lab) "lab=$($launch.lab) profile=$($idleProfile.lab)"
$resumeOld = @'
$sessionId = [string](Get-OrchDispatchProp $targetObj 'sessionId' '')
'@.Trim()
$resumeNew = @'
$sessionId = ''
'@.Trim()
$broken = Invoke-DispatchBroken 'OrchDispatchSend.ps1' @(
    @{ Old = $resumeOld; New = $resumeNew }
) {
    Set-DispatchFakeOllama 'deep-idle' 'The chat owns the navmesh pathing work.'
    Set-DispatchFakeLauncher
    $b = @(Get-DispatchLaunches).Count
    $null = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
    [string](@(Get-DispatchLaunches)[$b].sessionId)
}
MustDetect 'broken resume drops the chat session id' ($broken -ne 'local_ds_idle') "broken session=$broken"

Write-Host '5. over the size limit becomes fresh-seeded with the handoff first'
$task = 'Stop the save system rewriting slots in Assets/01_Game/Save/SaveSlots.cs'
Set-DispatchFakeOllama 'deep-big' 'The chat owns the save system.'
Set-DispatchFakeLauncher
$r = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
$rec = Read-OrchDispatchRecord -Root $script:DispatchState -Id $r.id
$briefText = ''
if ($null -ne $rec -and [IO.File]::Exists([string]$rec.taskFile)) { $briefText = [IO.File]::ReadAllText([string]$rec.taskFile) }
Check 'the over-limit chat is fresh-seeded' ($r.decision -eq 'fresh-seeded') "decision=$($r.decision)"
Check 'fresh-seeded starts no session' ([string]::IsNullOrWhiteSpace([string]$rec.sessionId)) "session=$($rec.sessionId)"
Check 'the handoff is the first thing in the brief' ($briefText.TrimStart().StartsWith('# Big Save System') -and $briefText.Contains('# Dispatch task')) "top=$($briefText.TrimStart().Substring(0,[Math]::Min(40,$briefText.TrimStart().Length))) task=$($rec.taskFile)"
$broken = Invoke-DispatchBroken 'OrchDispatchDecide.ps1' @(
    @{ Old = '$sizeOk = ($sessionBytes -le $maxBytes)'; New = '$sizeOk = $true' }
) {
    Set-DispatchFakeOllama 'deep-big' 'The chat owns the save system.'
    Set-DispatchFakeLauncher
    $x = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
    $xr = Read-OrchDispatchRecord -Root $script:DispatchState -Id $x.id
    [pscustomobject]@{ decision = [string]$x.decision; session = [string]$xr.sessionId }
}
MustDetect 'broken size check resumes the over-limit chat' ($broken.decision -eq 'resume-deepseek') "decision=$($broken.decision) session=$($broken.session)"

Write-Host '6. a running target queues and never starts a second run'
$task = 'Fix inventory storage containers in Assets/01_Game/Inventory/InventoryStore.cs'
Set-DispatchFakeOllama 'deep-run' 'The chat owns inventory storage.'
Set-DispatchFakeLauncher
$launchBefore = @(Get-DispatchLaunches).Count
$r = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
$launchAfter = @(Get-DispatchLaunches).Count
Check 'the running target queued' ($r.status -eq 'queued' -and -not [bool]$r.launched) "status=$($r.status) launched=$($r.launched)"
Check 'no second run was launched' ($launchAfter -eq $launchBefore) "before=$launchBefore after=$launchAfter"
$broken = Invoke-DispatchBroken 'OrchDispatchSend.ps1' @(
    @{ Old = 'if ($queue -and $decisionValue -notin @(''message-claude'', ''message-codex'')) {'; New = 'if ($false) {' }
) {
    Set-DispatchFakeOllama 'deep-run' 'The chat owns inventory storage.'
    Set-DispatchFakeLauncher
    $b = @(Get-DispatchLaunches).Count
    $x = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
    [pscustomobject]@{ status = [string]$x.status; launches = (@(Get-DispatchLaunches).Count - $b) }
}
MustDetect 'broken queue launches beside the running target' ([int]$broken.launches -gt 0) "launches=$($broken.launches) status=$($broken.status)"

Write-Host '7. a Claude target gets exactly one mailbox message'
$task = 'Change the power grid voltage in Assets/01_Game/Power/PowerGrid.cs'
Set-DispatchFakeOllama 'power-grid' 'The chat owns the power grid.'
$mailDir = Join-Path $script:DispatchState 'mail\power-grid\inbox'
$before = @(Get-ChildItem -LiteralPath $mailDir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
$r = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
$after = @(Get-ChildItem -LiteralPath $mailDir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
Check 'the Claude target is messaged once' ($r.decision -eq 'message-claude' -and ($after - $before) -eq 1) "decision=$($r.decision) delta=$($after - $before)"
$broken = Invoke-DispatchBroken 'OrchDispatchSend.ps1' @(
    @{ Old = '$mail = Send-OrchChatMail -Root $Root -Name $targetName -Text $Task'; New = '$mail = Send-OrchChatMail -Root $Root -Name $targetName -Text $Task; $null = Send-OrchChatMail -Root $Root -Name $targetName -Text $Task' }
) {
    Set-DispatchFakeOllama 'power-grid' 'The chat owns the power grid.'
    $b = @(Get-ChildItem -LiteralPath $mailDir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
    $null = Send-OrchDispatch -Root $script:DispatchState -Task $task -UserSeq 1 -Actor 'tester'
    (@(Get-ChildItem -LiteralPath $mailDir -File -Filter '*.json' -ErrorAction SilentlyContinue).Count - $b)
}
MustDetect 'broken code sends two mailbox messages' ([int]$broken -eq 2) "delta=$broken"

Write-Host '8. a Codex target queues its mailbox and never resumes dsh'
$codexState = Join-Path $script:DispatchCaseRoot 'codex-state'
$codexHandoff = Join-Path $codexState 'handoff'
$null = New-Item -ItemType Directory -Path $codexHandoff -Force
$null = New-Item -ItemType Directory -Path (Join-Path $codexState 'usage') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $codexState 'dispatch-labs\codex-chat') -Force
Copy-Item -Path (Join-Path $script:DispatchState 'events.jsonl') -Destination (Join-Path $codexState 'events.jsonl') -Force
Copy-Item -Path (Join-Path $script:DispatchState 'usage\dispatch.json') -Destination (Join-Path $codexState 'usage\dispatch.json') -Force
$savedHandoff = $script:DispatchHandoff
$script:DispatchHandoff = $codexHandoff
try {
    Add-DispatchHandoff 'codex-chat' 'Codex Chat Layout' 'codex' 'idle' `
        'Fix the chat layout and pin the Grand Orchestrator root.' `
        'scripts/orch/OrchUsagePageChatHtml.ps1' '' 0 (Join-Path $codexState 'dispatch-labs\codex-chat') '2026-11-05T06:00:00Z'
} finally { $script:DispatchHandoff = $savedHandoff }
function Get-OrchCodexChatLookup {
    param([string] $Root, [string] $Name)
    return [pscustomobject]@{ Row = [pscustomobject]@{ address = 'codex-orch' }; Error = '' }
}
$task = 'Fix the Codex chat layout in scripts/orch/OrchUsagePageChatHtml.ps1'
$codexMail = Join-Path $codexState 'mail\codex-orch\inbox'
$codexBefore = @(Get-ChildItem -LiteralPath $codexMail -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
Set-DispatchFakeLauncher
$launchBefore = @(Get-DispatchLaunches).Count
$r = Send-OrchDispatch -Root $codexState -Task $task -UserSeq 1 -Actor 'tester' -Target 'codex-chat'
$codexAfter = @(Get-ChildItem -LiteralPath $codexMail -File -Filter '*.json' -ErrorAction SilentlyContinue).Count
Check 'a Codex target is decided as message-codex and queues' ($r.decision -eq 'message-codex' -and $r.status -eq 'queued' -and -not [bool]$r.launched) "decision=$($r.decision) status=$($r.status)"
Check 'a Codex target writes exactly one queued mailbox message' (($codexAfter - $codexBefore) -eq 1) "before=$codexBefore after=$codexAfter"
Check 'a Codex target starts no dsh launcher' ((@(Get-DispatchLaunches).Count -eq $launchBefore)) "launches=$((@(Get-DispatchLaunches).Count - $launchBefore))"

Write-Host '8b. eligibility change after preflight refuses without launch or mail'
$revalState = Join-Path $script:DispatchCaseRoot 'reval-state'
$revalHandoff = Join-Path $revalState 'handoff'
$null = New-Item -ItemType Directory -Path $revalHandoff -Force
$null = New-Item -ItemType Directory -Path (Join-Path $revalState 'usage') -Force
Copy-Item -Path (Join-Path $script:DispatchState 'handoff\*.md') -Destination $revalHandoff -Force
Copy-Item -Path (Join-Path $script:DispatchState 'events.jsonl') -Destination (Join-Path $revalState 'events.jsonl') -Force
Copy-Item -Path (Join-Path $script:DispatchState 'usage\dispatch.json') -Destination (Join-Path $revalState 'usage\dispatch.json') -Force
$revalTask = 'Fix navmesh pathing so the player can walk on the ground in the streamed world.'
Set-DispatchFakeOllama 'deep-idle' 'The chat owns navmesh pathing.'
$pre = Send-OrchDispatch -Root $revalState -Task $revalTask -Actor 'tester' -Preflight
Check 'preflight selected the currently eligible deep-idle target' ($pre.decision -eq 'resume-deepseek' -and $pre.target -eq 'deep-idle') "decision=$($pre.decision) target=$($pre.target)"
$deepFile = Join-Path $revalHandoff 'deep-idle.md'
$deepText = [IO.File]::ReadAllText($deepFile)
[IO.File]::WriteAllText($deepFile, $deepText.Replace('- sessionBytes: 1000', '- sessionBytes: 5000000'), (New-Object Text.UTF8Encoding($false)))
Set-DispatchFakeLauncher
$launchBefore = @(Get-DispatchLaunches).Count
$r = Send-OrchDispatch -Root $revalState -Task $revalTask -UserSeq 1 -Actor 'tester' -Target 'deep-idle' -RequireSafeExisting -ExpectTarget 'deep-idle'
Check 'a target that becomes oversized is refused as needs-target' ($r.status -eq 'needs-target' -and [bool]$r.revalidated -and $r.decision -eq 'fresh-seeded') "status=$($r.status) decision=$($r.decision) revalidated=$($r.revalidated)"
Check 'revalidation starts no worker' ((@(Get-DispatchLaunches).Count -eq $launchBefore)) "launches=$((@(Get-DispatchLaunches).Count - $launchBefore))"
Check 'revalidation sends no Codex/Claude mail' (@(Get-ChildItem -LiteralPath (Join-Path $revalState 'mail') -Recurse -File -Filter '*.json' -ErrorAction SilentlyContinue).Count -eq 0) 'unexpected mail'

Set-DispatchFakeLauncher
