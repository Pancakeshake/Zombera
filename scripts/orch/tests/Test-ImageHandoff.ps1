# Test-ImageHandoff.ps1 - original-human image lineage through GrandPlan reply/action
# to the actual WorkerRouting handoff and an explicit fake final provider executor.
# Windows PowerShell 5.1 only. All state and bytes stay under this lab's test-state.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path $repo ('test-state\image-handoff-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$captureDir = Join-Path $root 'captures'
$null = New-Item -ItemType Directory -Path $captureDir -Force
$script:passes = 0; $script:failures = 0
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadGrandPlan.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatUploads.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendNonces.ps1')
. (Join-Path $PSScriptRoot 'ImageHandoffFixture.ps1')
Assert-FixtureSeams
$png = [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=')
$script:uploadCounter = 0
$fakeCodex = Join-Path $root 'fake-codex-image.ps1'
$fakeDeepSeek = Join-Path $root 'fake-deepseek-image.ps1'
Write-Text $fakeCodex @'
[CmdletBinding()]
param([string]$TaskFile,[string]$LabRoot,[string]$WorkDir,[int]$TimeoutSec,[switch]$ResultJson,[string]$Model,[string]$ReasoningEffort,[string]$ProfileId,[string]$Role,[string]$Address,[string[]]$Image = @(),[string]$SessionId,[string]$Tier = 'mechanical')
$record = [ordered]@{ provider='codex'; address=$Address; role=$Role; model=$Model; effort=$ReasoningEffort; image=@($Image); task=[IO.File]::ReadAllText($TaskFile) }
[IO.File]::WriteAllText((Join-Path $env:FAKE_IMAGE_CAPTURE_ROOT ('codex-' + [guid]::NewGuid().ToString('N') + '.json')), (ConvertTo-Json -InputObject $record -Compress -Depth 8))
'@
Write-Text $fakeDeepSeek @'
[CmdletBinding()]
param([string]$TaskFile,[string]$LabRoot,[string]$WorkDir,[string]$Address,[int]$TimeoutSec,[switch]$ResultJson,[string]$SessionId)
$record = [ordered]@{ provider='deepseek'; address=$Address; image=@(); task=[IO.File]::ReadAllText($TaskFile) }
[IO.File]::WriteAllText((Join-Path $env:FAKE_IMAGE_CAPTURE_ROOT ('deepseek-' + [guid]::NewGuid().ToString('N') + '.json')), (ConvertTo-Json -InputObject $record -Compress -Depth 8))
'@
$env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $fakeCodex
$env:ORCH_TEST_THREAD_LAUNCHER = $fakeDeepSeek
$env:FAKE_IMAGE_CAPTURE_ROOT = $captureDir

# 1. Real staging, human row/nonce, real reply/actions/ledger, real WorkerRouting, fake Codex.
Set-WorkerConfig $true @('local','luna','deepseek')
$img1 = New-Upload; $img2 = New-Upload
$human = New-Human 'human-image-positive' @($img1,$img2) 'Please inspect these two uploaded images.'
$resolved = @(Resolve-OrchChatUploadIds -Root $root -Ids @($img1,$img2))
$actions = New-Actions 'worker-image-one' 'Inspect both user images and report what is visible.' ''
$replyText = New-ReplyText $actions
$run = 'image-positive'
$script:allowStart = $true
$reply = Invoke-OrchThreadGrandPlanReply -Root $root -Text $replyText -RunDir $run -MessageId $human.id -Provider 'deepseek'
$captures = @(Wait-Captures 'worker-image-one' 1)
$capture = if ($captures.Count -gt 0) { $captures[0].Record } else { $null }
$pendingFile = @(Get-OrchThreadPendingFiles -Root $root -Name 'worker-image-one')[0]
$pending = if ($pendingFile) { Read-OrchThreadPending $pendingFile } else { $null }
$workerRow = @(Read-OrchThreadMessages -Root $root -Name 'worker-image-one' | Where-Object { [string]$_.from -ceq 'grandplan' }) | Select-Object -First 1
$taskText = if ($capture) { [string]$capture.task } else { '' }
$ledgerPositive = Get-Ledger $run $actions
$humanAfter = @(Read-OrchThreadMessages -Root $root -Name 'grandplan' | Where-Object { [string]$_.id -ceq $human.id }) | Select-Object -First 1
$replyRow = @(Read-OrchThreadMessages -Root $root -Name 'grandplan' | Where-Object { [string]$_.sourceId -ceq ('run:' + $run) }) | Select-Object -First 1
Check 'fake Codex bridge receives exactly the original human image paths in order' `
    ($null -ne $capture -and @($capture.image).Count -eq 2 -and [string]$capture.image[0] -eq [string]$resolved[0].path -and [string]$capture.image[1] -eq [string]$resolved[1].path) `
    "capture=$(if($capture){ConvertTo-Json $capture -Compress}else{'missing'})"
Check 'worker pending/brief/media/HasImages agree with the two original uploads' `
    ($null -ne $pending -and @($pending.attachmentIds).Count -eq 2 -and [string]$pending.attachmentIds[0] -eq $img1 -and [string]$pending.attachmentIds[1] -eq $img2 -and
     @($workerRow.media).Count -eq 2 -and [string]$workerRow.media[0].id -eq $img1 -and [string]$workerRow.media[1].id -eq $img2 -and
     [string]$pending.routingReason -match 'image request' -and [string]$workerRow.routingReason -match 'image request' -and
     $taskText.Contains([string]$resolved[0].path) -and $taskText.Contains([string]$resolved[1].path) -and $taskText.Contains('## User-provided image attachments')) `
    "pending=$(if($pending){ConvertTo-Json $pending -Compress -Depth 5}else{'missing'})"
Check 'ledger freezes ordered original ids and trusted parent before reply-side effects' `
    ([int]$ledgerPositive.Ledger.version -eq 2 -and [string]$ledgerPositive.Ledger.input.parentMessageId -eq $human.id -and
     [string]$ledgerPositive.Ledger.input.parentClientSendId -eq $human.client -and @($ledgerPositive.Ledger.input.imageIds).Count -eq 2 -and
     [string]$ledgerPositive.Ledger.input.imageIds[0] -eq $img1 -and [string]$ledgerPositive.Ledger.input.imageIds[1] -eq $img2)
Check 'fake reply SourceId is not the human owner and the human row text/nonce stay original' `
    ($null -ne $replyRow -and [string]$replyRow.sourceId -eq ('run:' + $run) -and [string]$replyRow.sourceId -ne $human.id -and
     [string]$humanAfter.text -ceq $human.text -and [string]$humanAfter.clientSendId -eq $human.client -and $null -eq $humanAfter.PSObject.Properties['userSeq'])

# 2. Text-only behavior remains the ordinary non-image path.
Set-WorkerConfig $true @('deepseek')
$textHuman = New-HumanRaw -Id 'human-text-only' -Media @() -Text 'Implement a text-only change.'
$textActions = New-Actions 'worker-text-only' 'Implement the text-only change without images.' ''
$textReply = New-ReplyText $textActions
$textRun = 'text-only'
$script:allowStart = $true
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text $textReply -RunDir $textRun -MessageId $textHuman.id -Provider 'deepseek'
$textCaptures = @(Wait-Captures 'worker-text-only' 1)
$textCapture = if ($textCaptures.Count -gt 0) { $textCaptures[0].Record } else { $null }
$textPending = Read-OrchThreadPending (@(Get-OrchThreadPendingFiles -Root $root -Name 'worker-text-only')[0])
$textLedger = Get-Ledger $textRun $textActions
Check 'text-only action keeps zero attachments and the existing non-image route' `
    ($null -ne $textCapture -and @($textCapture.image).Count -eq 0 -and [string]$textCapture.provider -eq 'deepseek' -and
     @($textPending.attachmentIds).Count -eq 0 -and @($textLedger.Ledger.input.imageIds).Count -eq 0)

# 3. Negative original-media and model-supplied selection cases: zero provider starts.
$negatives = @(
    [pscustomobject]@{ Name='unknown-id'; Media=@([pscustomobject]@{id=('b'*64);kind='image';mime='image/png';source='user-upload'}); Extra=$null },
    [pscustomobject]@{ Name='traversal-id'; Media=@([pscustomobject]@{id='..\..\windows\system32\cmd.exe';kind='image';mime='image/png';source='user-upload'}); Extra=$null },
    [pscustomobject]@{ Name='provider-media'; Media=@([pscustomobject]@{id=$img1;kind='image';mime='image/png';source='codex'}); Extra=$null }
)
foreach ($case in $negatives) {
    $neg = New-HumanRaw -Id ('human-neg-' + $case.Name) -Media $case.Media -Text ('negative ' + $case.Name)
    $negActions = New-Actions ('neg-' + $case.Name) 'Must not start.'
    $negRun = 'neg-' + $case.Name
    $beforeStarts = $script:startAttempts; $beforeCaptures = @(Get-Captures).Count
    $script:allowStart = $false
    $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $negActions) -RunDir $negRun -MessageId $neg.id -Provider 'deepseek'
    Start-Sleep -Milliseconds 150
    $negLedger = Get-Ledger $negRun $negActions
    Check ('negative ' + $case.Name + ' refuses visibly with no provider start') `
        ($script:startAttempts -eq $beforeStarts -and @(Get-Captures).Count -eq $beforeCaptures -and
         [string]$negLedger.Ledger.actions[0].state -eq 'completed' -and [string]$negLedger.Ledger.actions[0].result.Status -eq 'refused')
}
$foreign = New-HumanRaw -Id 'human-neg-model-fields' -Media @() -Text 'Model fields must not add images.'
$foreignActions = New-Actions 'neg-model-fields' 'Must not start.' '' ([ordered]@{ attachmentIds=@($img1); replyTo=$human.id; path='C:\Windows\win.ini' })
$foreignRun = 'neg-model-fields'
$beforeStarts = $script:startAttempts; $beforeCaptures = @(Get-Captures).Count
$script:allowStart = $false
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $foreignActions) -RunDir $foreignRun -MessageId $foreign.id -Provider 'deepseek'
Start-Sleep -Milliseconds 150
$foreignLedger = Get-Ledger $foreignRun $foreignActions
Check 'foreign registered id, arbitrary replyTo and path are refused with no provider start' `
    ($script:startAttempts -eq $beforeStarts -and @(Get-Captures).Count -eq $beforeCaptures -and
     [string]$foreignLedger.Ledger.actions[0].result.Status -eq 'refused' -and [string]$foreignLedger.Ledger.actions[0].result.Reason -match 'model-supplied')

$blobCases = @(
    [pscustomobject]@{ Name='missing-blob'; Kind='missing' },
    [pscustomobject]@{ Name='corrupt-blob'; Kind='corrupt' },
    [pscustomobject]@{ Name='oversized-blob'; Kind='oversize' },
    [pscustomobject]@{ Name='type-mismatch'; Kind='mime' },
    [pscustomobject]@{ Name='reparse-blob'; Kind='reparse' }
)
foreach ($case in $blobCases) {
    $id = New-Upload
    $neg = New-Human ('human-blob-' + $case.Name) @($id) ('negative ' + $case.Name)
    $meta = Get-OrchChatMediaMeta -Root $root -Id $id
    $blob = Get-OrchChatMediaBlobPath -Root $root -Id $id -Ext ([string]$meta.ext)
    $metaPath = Get-OrchChatMediaMetaPath -Root $root -Id $id
    switch ($case.Kind) {
        'missing' { [IO.File]::Move($blob, $blob + '.missing') }
        'corrupt' { [IO.File]::WriteAllBytes($blob, [byte[]]@(1,2,3,4)) }
        'oversize' { [IO.File]::WriteAllBytes($blob, (New-Object byte[] (4 * 1024 * 1024 + 1))) }
        'mime' { $bad = ConvertFrom-Json ([IO.File]::ReadAllText($metaPath)); $bad.mime='image/jpeg'; Write-Json $metaPath $bad }
        'reparse' { $env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH = $blob }
    }
    $negActions = New-Actions ('blob-' + $case.Name) 'Must not start.'
    $negRun = 'blob-' + $case.Name
    $beforeStarts = $script:startAttempts; $beforeCaptures = @(Get-Captures).Count
    $script:allowStart = $false
    $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $negActions) -RunDir $negRun -MessageId $neg.id -Provider 'deepseek'
    Start-Sleep -Milliseconds 150
    $negLedger = Get-Ledger $negRun $negActions
    if ($case.Kind -eq 'reparse') { Remove-Item Env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH -ErrorAction SilentlyContinue }
    Check ('negative ' + $case.Name + ' refuses visibly with no provider start') `
        ($script:startAttempts -eq $beforeStarts -and @(Get-Captures).Count -eq $beforeCaptures -and
         [string]$negLedger.Ledger.actions[0].result.Status -eq 'refused')
}

# 4. Image Auto selection and checked-pool/manual refusal behavior.
Set-WorkerConfig $true @('deepseek')
$poolImage = New-Upload
$poolHuman = New-Human 'human-image-incapable-pool' @($poolImage)
$poolActions = New-Actions 'pool-incapable' 'Inspect the image.' ''
$poolRun = 'pool-incapable'
$beforeStarts = $script:startAttempts
$script:allowStart = $true
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $poolActions) -RunDir $poolRun -MessageId $poolHuman.id -Provider 'deepseek'
Start-Sleep -Milliseconds 150
$poolLedger = Get-Ledger $poolRun $poolActions
Check 'Auto with an image refuses a text-only checked pool without expanding it or dropping images' `
    ($script:startAttempts -eq $beforeStarts -and [string]$poolLedger.Ledger.actions[0].result.Status -eq 'refused' -and
     [string]$poolLedger.Ledger.actions[0].result.Reason -match 'image request')
Set-WorkerConfig $false @('luna')
$manualHuman = New-Human 'human-image-manual' @((New-Upload))
$manualActions = New-Actions 'manual-excluded' 'Inspect the image.' 'deepseek'
$manualRun = 'manual-excluded'
$beforeStarts = $script:startAttempts
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $manualActions) -RunDir $manualRun -MessageId $manualHuman.id -Provider 'deepseek'
Start-Sleep -Milliseconds 150
$manualLedger = Get-Ledger $manualRun $manualActions
Check 'manual worker outside the checked pool is refused with no provider start' `
    ($script:startAttempts -eq $beforeStarts -and [string]$manualLedger.Ledger.actions[0].result.Status -eq 'refused')
$script:available['luna'] = $false
$unavailableHuman = New-Human 'human-image-unavailable' @((New-Upload))
$unavailableActions = New-Actions 'manual-unavailable' 'Inspect the image.' 'luna'
$unavailableRun = 'manual-unavailable'
$beforeStarts = $script:startAttempts
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $unavailableActions) -RunDir $unavailableRun -MessageId $unavailableHuman.id -Provider 'deepseek'
Start-Sleep -Milliseconds 150
$unavailableLedger = Get-Ledger $unavailableRun $unavailableActions
$script:available['luna'] = $true
Check 'manual unavailable image worker is refused with no provider start' `
    ($script:startAttempts -eq $beforeStarts -and [string]$unavailableLedger.Ledger.actions[0].result.Status -eq 'refused')

# 4b. A known image request whose nonce is missing or mismatched must refuse visibly;
#     text-only preserves its legitimate path.
Set-WorkerConfig $true @('local','luna','deepseek')
$nonceCases = @(
    [pscustomobject]@{ Name='missing'; Skip=$true; NonceId='' },
    [pscustomobject]@{ Name='mismatched'; Skip=$false; NonceId='nonce-other-human-message' }
)
foreach ($case in $nonceCases) {
    $img = New-Upload
    $h = New-Human ('human-image-nonce-' + $case.Name) @($img) ('nonce ' + $case.Name) -SkipNonce:$case.Skip -NonceMessageId $case.NonceId
    $acts = New-Actions ('worker-nonce-' + $case.Name) 'Must not start.'
    $r = 'nonce-' + $case.Name
    $beforeStarts = $script:startAttempts; $beforeCaptures = @(Get-Captures).Count
    $script:allowStart = $false
    $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $acts) -RunDir $r -MessageId $h.id -Provider 'deepseek'
    Start-Sleep -Milliseconds 150
    $l = Get-Ledger $r $acts
    Check ('known image request with ' + $case.Name + ' nonce refuses visibly with 0 starts') `
        ($script:startAttempts -eq $beforeStarts -and @(Get-Captures).Count -eq $beforeCaptures -and
         [string]$l.Ledger.input.error -match 'ownership could not be verified' -and
         [string]$l.Ledger.actions[0].result.Status -eq 'refused')
}
$textNoNonce = New-HumanRaw -Id 'human-text-no-nonce' -Media @() -Text 'Text-only with no nonce.' -SkipNonce
$textNoNonceActions = New-Actions 'worker-text-no-nonce' 'Text-only request.' ''
$textNoNonceRun = 'text-no-nonce'
$script:allowStart = $true
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $textNoNonceActions) -RunDir $textNoNonceRun -MessageId $textNoNonce.id -Provider 'deepseek'
$textNoNonceCaptures = @(Wait-Captures 'worker-text-no-nonce' 1)
$textNoNonceLedger = Get-Ledger $textNoNonceRun $textNoNonceActions
Check 'text-only with missing nonce keeps the legitimate text-only path' `
    ($textNoNonceCaptures.Count -eq 1 -and @($textNoNonceCaptures[0].Record.image).Count -eq 0 -and
     @($textNoNonceLedger.Ledger.input.imageIds).Count -eq 0 -and
     [string]$textNoNonceLedger.Ledger.actions[0].state -eq 'completed')

# 4c. Oversized/wrong-type frozen context is refused before any action side effect.
$boundsActions = New-Actions 'worker-bounds' 'Must not start.' ''
$boundsContext = New-OrchThreadActionInputContext -ParentMessageId 'bounds-human' -ParentClientSendId 'bounds-client'
$null = Read-OrchThreadActionLedger -Root $root -SourceId 'gp:bounds-image' -Actions $boundsActions -InputContext $boundsContext
$boundsPath = Get-OrchThreadActionLedgerPath $root 'gp:bounds-image'
$sameContextAccepted = $false
try { $null = Read-OrchThreadActionLedger -Root $root -SourceId 'gp:bounds-image' -Actions $boundsActions -InputContext $boundsContext; $sameContextAccepted = $true } catch { }
$boundsLedger = ConvertFrom-Json ([IO.File]::ReadAllText($boundsPath, [Text.Encoding]::UTF8))
$beforeStarts = $script:startAttempts; $beforeCaptures = @(Get-Captures).Count
$boundsLedger.input.error = ('x' * 1000)
Write-Json $boundsPath $boundsLedger
$oversizeRejected = $false
try { $null = Invoke-OrchThreadActions -Root $root -Actions $boundsActions -SourceId 'gp:bounds-image' } catch { $oversizeRejected = $true }
$boundsLedger.input.error = @('wrong-type')
Write-Json $boundsPath $boundsLedger
$typeRejected = $false
try { $null = Invoke-OrchThreadActions -Root $root -Actions $boundsActions -SourceId 'gp:bounds-image' } catch { $typeRejected = $true }
$helperRejected = $false
try { $null = New-OrchThreadActionInputContext -ParentMessageId 'p' -ParentClientSendId 'c' -Failure ('x' * 1000) } catch { $helperRejected = $true }
Check 'same context accepts, oversized/wrong-type context is refused before a side effect' `
    ($sameContextAccepted -and $oversizeRejected -and $typeRejected -and $helperRejected -and
     $script:startAttempts -eq $beforeStarts -and @(Get-Captures).Count -eq $beforeCaptures)

# 4d. The synchronous profile caller (real anchor gpprofile:<MessageId>) passes the
#     original human lineage/context into the same action engine.
Set-WorkerConfig $true @('luna')
$profileImage = New-Upload
$profileHuman = New-Human 'human-profile-image' @($profileImage) 'Synchronous profile image request.'
$profileResolved = @(Resolve-OrchChatUploadIds -Root $root -Ids @($profileImage))
$profileActions = New-Actions 'worker-profile' 'Inspect the profile image.' ''
$script:profileClaudePaths = @()
$actualCatalog = (Get-Command Get-OrchOrchestratorCatalog).ScriptBlock
$actualClaude = (Get-Command Send-OrchThreadToClaude).ScriptBlock
function Get-OrchOrchestratorCatalog {
    param([string] $Root, [DateTime] $NowUtc = [DateTime]::UtcNow)
    return [pscustomobject]@{ selectedProfile='claude-test'; workers=@('luna'); usageRouting=[pscustomobject]@{ lowUsageThresholdPercent=15 }
        profiles=@([pscustomobject]@{ id='claude-test'; provider='claude'; model='claude-test'; effort='high'; available=$true; imageSupport=$true; reason='fixture' }) }
}
function Send-OrchThreadToClaude {
    param($Root,$Name,$Text,$MessageId,$Rows,$ForceSessionId,[switch]$AllowMissingRow,$ExtraContext,$Model,$Effort,$ProfileId,$Role,$Attachments)
    $script:profileClaudePaths = @($Attachments)
    return [pscustomobject]@{ ok=$true; status='sent'; reply=(New-ReplyText $profileActions); message=[pscustomobject]@{ sessionId='fake-claude-session' } }
}
$script:allowStart = $true
$profileResult = Start-OrchThreadGrandPlanProfileTurn -Root $root -Name 'grandplan' -Text 'Synchronous profile image request.' `
    -MessageId $profileHuman.id -RequestedProfile 'claude-test' -ProfileId 'claude-test' -RoutingReason 'fixture' `
    -WorkerAuto $true -Workers @('luna') -Attachments $profileResolved
$profileCaptures = @(Wait-Captures 'worker-profile' 1)
$profileCapture = if ($profileCaptures.Count -gt 0) { $profileCaptures[0].Record } else { $null }
$profileLedger = Read-OrchThreadActionLedger -Root $root -SourceId ('gpprofile:' + $profileHuman.id) -Actions $profileActions
Set-Item Function:\Get-OrchOrchestratorCatalog -Value $actualCatalog
Set-Item Function:\Send-OrchThreadToClaude -Value $actualClaude
Check 'synchronous profile caller passes the original human image context to the worker' `
    ($profileResult.status -eq 'sent' -and @($script:profileClaudePaths).Count -eq 1 -and
     [string]$script:profileClaudePaths[0] -eq [string]$profileResolved[0].path -and
     $null -ne $profileCapture -and @($profileCapture.image).Count -eq 1 -and
     [string]$profileCapture.image[0] -eq [string]$profileResolved[0].path -and
     [int]$profileLedger.Ledger.version -eq 2 -and [string]$profileLedger.Ledger.input.parentMessageId -eq $profileHuman.id -and
     @($profileLedger.Ledger.input.imageIds).Count -eq 1 -and [string]$profileLedger.Ledger.input.imageIds[0] -eq $profileImage)

# 4e. A claimed original owner absent from the bounded lookup, a non-user owner and
#     an explicit no-parent text-only request are kept distinct.
Set-WorkerConfig $true @('local','luna','deepseek')
$absentImage = New-Upload
$absentHuman = New-Human 'human-absent-owner' @($absentImage) 'Absent owner image request.'
$absentRows = @(Read-OrchThreadMessages -Root $root -Name 'grandplan' | Where-Object { [string]$_.id -ne $absentHuman.id })
$absentJson = @($absentRows | ForEach-Object { ConvertTo-Json -InputObject $_ -Compress -Depth 12 })
[IO.File]::WriteAllText((Get-OrchThreadPath $root 'grandplan'), (($absentJson -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
$absentActions = New-Actions 'worker-absent-owner' 'Must not start.'
$beforeStarts = $script:startAttempts; $beforeCaptures = @(Get-Captures).Count
$script:allowStart = $false
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $absentActions) -RunDir 'absent-owner' -MessageId $absentHuman.id -Provider 'deepseek'
Start-Sleep -Milliseconds 150
$absentLedger = Get-Ledger 'absent-owner' $absentActions
Check 'a claimed image owner absent from the bounded lookup refuses with 0 starts' `
    ($script:startAttempts -eq $beforeStarts -and @(Get-Captures).Count -eq $beforeCaptures -and
     [string]$absentLedger.Ledger.input.error -match 'absent from the bounded lineage lookup' -and
     [string]$absentLedger.Ledger.actions[0].result.Status -eq 'refused')
$wrongImage = New-Upload
$wrongResolved = @(Resolve-OrchChatUploadIds -Root $root -Ids @($wrongImage))
$wrongPublic = @(Get-OrchThreadAttachmentPublicMetadata $wrongResolved)
$null = Add-OrchThreadMessage -Root $root -Name 'grandplan' -From 'deepseek' -Route 'deepseek' -Text 'provider reply' `
    -SourceId 'run:provider-origin-other' -Id 'wrong-owner-row' -Extra @{ media=@($wrongPublic) }
$wrongActions = New-Actions 'worker-wrong-owner' 'Must not start.'
$beforeStarts = $script:startAttempts; $beforeCaptures = @(Get-Captures).Count
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $wrongActions) -RunDir 'wrong-owner' -MessageId 'wrong-owner-row' -Provider 'deepseek'
Start-Sleep -Milliseconds 150
$wrongLedger = Get-Ledger 'wrong-owner' $wrongActions
Check 'a non-user/provider row cannot substitute images or become a verified parent' `
    ($script:startAttempts -eq $beforeStarts -and @(Get-Captures).Count -eq $beforeCaptures -and
     [string]$wrongLedger.Ledger.input.error -match 'row is not a user message' -and
     [string]$wrongLedger.Ledger.actions[0].result.Status -eq 'refused')
Set-WorkerConfig $true @('luna')
$noParentActions = New-Actions 'worker-explicit-no-parent' 'Text-only explicit no-parent request.' ''
$script:allowStart = $true
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $noParentActions) -RunDir 'explicit-no-parent' -MessageId '' -Provider 'deepseek'
$noParentCaptures = @(Wait-Captures 'worker-explicit-no-parent' 1)
$noParentLedger = Get-Ledger 'explicit-no-parent' $noParentActions
Check 'explicit no-parent text-only remains a working text-only request' `
    ($noParentCaptures.Count -eq 1 -and @($noParentCaptures[0].Record.image).Count -eq 0 -and
     @($noParentLedger.Ledger.input.imageIds).Count -eq 0 -and
     [string]$noParentLedger.Ledger.actions[0].state -eq 'completed')

# 5. Completed result persisted, visible line interrupted, current selection/resolver
#    poisoned: replay repairs once with zero resolver calls and zero worker starts.
Set-WorkerConfig $true @('local','luna','deepseek')
$repairHuman = New-Human 'human-repair' @((New-Upload),(New-Upload)) 'Repair this completed image job.'
$repairActions = New-Actions 'worker-repair' 'Inspect the original images.' ''
$repairRun = 'repair-image'
$script:interruptSource = 'gp:' + $repairRun + ':action:1'; $script:interrupted = $false
$script:allowStart = $true
try { $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $repairActions) -RunDir $repairRun -MessageId $repairHuman.id -Provider 'deepseek' }
catch { if ($_.Exception.Message -ne 'INJECTED_VISIBLE_LINE_INTERRUPTION') { throw } }
$null = Wait-Captures 'worker-repair' 1
$repairLedgerBefore = Get-Ledger $repairRun $repairActions
$repairWorkerId = [string]$repairLedgerBefore.Ledger.actions[0].workerMessageId
$repairInputBefore = ConvertTo-Json -InputObject $repairLedgerBefore.Ledger.input -Compress -Depth 6
$repairOther = New-Upload
Set-HumanMedia $repairHuman.id @($repairOther)
$repairCapturesBefore = @(Get-Captures).Count; $repairStartsBefore = $script:startAttempts
$script:interruptSource = ''; $script:allowStart = $false
$script:resolverMode = 'throw'; $script:resolverCalls.Clear()
$repairReplay = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $repairActions) -RunDir $repairRun -MessageId $repairHuman.id -Provider 'deepseek'
$repairLedgerAfter = Get-Ledger $repairRun $repairActions
$repairReasons = @($repairLedgerAfter.Ledger.actions | ForEach-Object { [string]$_.result.Reason }) -join ' '
Check 'completed result + WHY repaired once with zero resolver calls and zero extra starts' `
    ([int]$repairReplay.repairedLines -eq 1 -and $script:resolverCalls.Count -eq 0 -and
     @(Get-Captures).Count -eq $repairCapturesBefore -and $script:startAttempts -eq $repairStartsBefore -and
     [string]$repairLedgerAfter.Ledger.actions[0].state -eq 'completed' -and $repairReasons -match 'posted to' -and
     $repairReasons -match 'why:' -and [string]$repairLedgerAfter.Ledger.actions[0].workerMessageId -eq $repairWorkerId -and
     (ConvertTo-Json -InputObject $repairLedgerAfter.Ledger.input -Compress -Depth 6) -eq $repairInputBefore)
$script:resolverMode = 'normal'

# 6. A later pending action starts from the frozen original IDs after the human row's
#    current media selection changes.
Set-WorkerConfig $true @('local','luna','deepseek')
$pendingImages = @((New-Upload),(New-Upload))
$pendingResolved = @(Resolve-OrchChatUploadIds -Root $root -Ids @($pendingImages))
$pendingHuman = New-Human 'human-pending-image' $pendingImages 'Run the first image job, then the second.'
$pendingActions = @(
    [pscustomobject]@{ action='thread-send'; name='worker-pending-one'; text='Inspect the original images first.' },
    [pscustomobject]@{ action='thread-send'; name='worker-pending-two'; text='Inspect the original images second.' })
$pendingRun = 'pending-image'
$script:interruptSource = 'gp:' + $pendingRun + ':action:1'; $script:interrupted = $false
$script:allowStart = $true
try { $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $pendingActions) -RunDir $pendingRun -MessageId $pendingHuman.id -Provider 'deepseek' }
catch { if ($_.Exception.Message -ne 'INJECTED_VISIBLE_LINE_INTERRUPTION') { throw } }
$null = Wait-Captures 'worker-pending-one' 1
$pendingLedgerBefore = Get-Ledger $pendingRun $pendingActions
$pendingSecondId = [string]$pendingLedgerBefore.Ledger.actions[1].workerMessageId
$pendingOther = New-Upload
Set-HumanMedia $pendingHuman.id @($pendingOther)
$script:interruptSource = ''; $script:resolverMode = 'normal'; $script:resolverCalls.Clear(); $script:allowStart = $true
$pendingReplay = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $pendingActions) -RunDir $pendingRun -MessageId $pendingHuman.id -Provider 'deepseek'
$pendingCaptures = @(Wait-Captures 'worker-pending-two' 1)
$pendingCapture = if ($pendingCaptures.Count -gt 0) { $pendingCaptures[0].Record } else { $null }
$pendingLedgerAfter = Get-Ledger $pendingRun $pendingActions
$lastResolverIds = if ($script:resolverCalls.Count -gt 0) { @($script:resolverCalls[$script:resolverCalls.Count - 1]) } else { @() }
Check 'pending later action uses frozen original ids, not the changed human selection' `
    ([string]$pendingLedgerBefore.Ledger.actions[0].state -eq 'completed' -and [string]$pendingLedgerBefore.Ledger.actions[1].state -eq 'pending' -and
     [int]$pendingReplay.repairedLines -eq 1 -and $null -ne $pendingCapture -and @($pendingCapture.image).Count -eq 2 -and
     [string]$pendingCapture.image[0] -eq [string]$pendingResolved[0].path -and [string]$pendingCapture.image[1] -eq [string]$pendingResolved[1].path -and
     @($lastResolverIds).Count -eq 2 -and [string]$lastResolverIds[0] -eq [string]$pendingImages[0] -and [string]$lastResolverIds[1] -eq [string]$pendingImages[1] -and
     [string]$pendingLedgerAfter.Ledger.actions[1].state -eq 'completed' -and
     [string]$pendingLedgerAfter.Ledger.actions[1].workerMessageId -eq $pendingSecondId)

# 7. Crash after ledger preparation before reply append, then after reply append before
#    the action engine: the frozen original context survives and is not re-gathered.
Set-WorkerConfig $true @('local','luna','deepseek')
$crashImages = @((New-Upload),(New-Upload))
$crashResolved = @(Resolve-OrchChatUploadIds -Root $root -Ids @($crashImages))
$crashHuman = New-Human 'human-crash-image' $crashImages 'Crash-window image request.'
$crashActions = New-Actions 'worker-crash' 'Inspect the original images after the crash.' ''
$crashRun = 'crash-image'
$script:interruptReplySource = 'run:' + $crashRun
$script:allowStart = $true
try { $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $crashActions) -RunDir $crashRun -MessageId $crashHuman.id -Provider 'deepseek' }
catch { if ($_.Exception.Message -ne 'INJECTED_BEFORE_REPLY') { throw } }
$crashLedgerPre = Get-Ledger $crashRun $crashActions
$crashReplyAbsent = @(Read-OrchThreadMessages -Root $root -Name 'grandplan' | Where-Object { [string]$_.sourceId -ceq ('run:' + $crashRun) }).Count -eq 0
$script:throwActionsOnce = $true
try { $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $crashActions) -RunDir $crashRun -MessageId $crashHuman.id -Provider 'deepseek' }
catch { if ($_.Exception.Message -ne 'INJECTED_BEFORE_ACTIONS') { throw } }
$crashLedgerMid = Get-Ledger $crashRun $crashActions
$crashReplyPresent = @(Read-OrchThreadMessages -Root $root -Name 'grandplan' | Where-Object { [string]$_.sourceId -ceq ('run:' + $crashRun) }).Count -eq 1
$crashOther = New-Upload
Set-HumanMedia $crashHuman.id @($crashOther)
$script:resolverMode = 'normal'; $script:resolverCalls.Clear(); $script:allowStart = $true
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $crashActions) -RunDir $crashRun -MessageId $crashHuman.id -Provider 'deepseek'
$crashCaptures = @(Wait-Captures 'worker-crash' 1)
$crashCapture = if ($crashCaptures.Count -gt 0) { $crashCaptures[0].Record } else { $null }
$crashLedgerAfter = Get-Ledger $crashRun $crashActions
$crashLastResolverIds = if ($script:resolverCalls.Count -gt 0) { @($script:resolverCalls[$script:resolverCalls.Count - 1]) } else { @() }
Check 'both crash windows retain and reuse the pre-reply frozen original image context' `
    ($crashReplyAbsent -and $crashReplyPresent -and [string]$crashLedgerPre.Ledger.actions[0].state -eq 'pending' -and
     [string]$crashLedgerMid.Ledger.actions[0].state -eq 'pending' -and
     [string]$crashLedgerAfter.Ledger.input.parentMessageId -eq $crashHuman.id -and
     @($crashLedgerAfter.Ledger.input.imageIds).Count -eq 2 -and
     @($crashLastResolverIds).Count -eq 2 -and [string]$crashLastResolverIds[0] -eq [string]$crashImages[0] -and
     $null -ne $crashCapture -and @($crashCapture.image).Count -eq 2 -and
     [string]$crashCapture.image[0] -eq [string]$crashResolved[0].path -and [string]$crashCapture.image[1] -eq [string]$crashResolved[1].path)

# 8. Changed payload or parent lineage for the same durable ledger key cannot rebind.
$beforeRejectStarts = $script:startAttempts; $beforeRejectCaptures = @(Get-Captures).Count
$changedPayload = New-Actions 'worker-crash' 'Changed action payload for the same key.' ''
$payloadRejected = $false
try { $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $changedPayload) -RunDir $crashRun -MessageId $crashHuman.id -Provider 'deepseek' }
catch { $payloadRejected = $true }
$contextRejected = $false
try { $null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $crashActions) -RunDir $crashRun -MessageId $textHuman.id -Provider 'deepseek' }
catch { $contextRejected = $true }
Check 'changed payload or parent context for the same durable key is refused without a start' `
    ($payloadRejected -and $contextRejected -and $script:startAttempts -eq $beforeRejectStarts -and @(Get-Captures).Count -eq $beforeRejectCaptures)

# 9. A pre-existing text-only v1 ledger never gains late images from a now-image human row.
Set-WorkerConfig $true @('luna')
$legacyImage = New-Upload
$legacyHuman = New-Human 'human-legacy-v1' @($legacyImage) 'Legacy text-only request.'
$legacyActions = New-Actions 'worker-legacy' 'Legacy text-only worker request.' ''
$legacyRun = 'legacy-image'
$null = Read-OrchThreadActionLedger -Root $root -SourceId ('gp:' + $legacyRun) -Actions $legacyActions
$script:resolverCalls.Clear()
$script:allowStart = $true
$null = Invoke-OrchThreadGrandPlanReply -Root $root -Text (New-ReplyText $legacyActions) -RunDir $legacyRun -MessageId $legacyHuman.id -Provider 'deepseek'
$legacyCaptures = @(Wait-Captures 'worker-legacy' 1)
$legacyCapture = if ($legacyCaptures.Count -gt 0) { $legacyCaptures[0].Record } else { $null }
$legacyLedger = Get-Ledger $legacyRun $legacyActions
Check 'text-only v1 ledger stays text-only and never gains late images' `
    ([int]$legacyLedger.Ledger.version -eq 1 -and $null -eq $legacyLedger.Ledger.PSObject.Properties['input'] -and
     $null -ne $legacyCapture -and @($legacyCapture.image).Count -eq 0 -and $script:resolverCalls.Count -eq 0 -and
     [string]$legacyLedger.Ledger.actions[0].state -eq 'completed')

$captureCount = @(Get-Captures).Count
Write-Host "image handoff: passes=$($script:passes) failures=$($script:failures) starts=$($script:startAttempts) http=$($script:httpAttempts) captures=$captureCount Evidence: $root"
if ($script:startAttempts -ne 0 -or $script:httpAttempts -ne 0 -or $captureCount -ne 10) {
    Write-Host "  FAIL  lower tripwires or fake executor count changed starts=$($script:startAttempts) http=$($script:httpAttempts) captures=$captureCount"
    $script:failures++
}
if ($script:failures -gt 0) { exit 1 }
