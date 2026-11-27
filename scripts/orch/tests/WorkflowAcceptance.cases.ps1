# WorkflowAcceptance.cases.ps1 - the connected acceptance cases. Dot-sourced by the suite.
# Each case records observable production stages, join keys and honest blocked stages.

function Test-WfResultSuccess {
    param($Record)
    if ($null -eq $Record) { return $false }
    $ok = $null -ne $Record.PSObject.Properties['ok'] -and [bool]$Record.ok
    $exit = 0; $hasExit = ($null -ne $Record.PSObject.Properties['exitCode'] -and [int]::TryParse([string]$Record.exitCode, [ref]$exit))
    return ($ok -and ((-not $hasExit) -or $exit -eq 0))
}
function Get-WfThreadEvents {
    param($Ctx, [string] $Name, [string] $Cmd)
    $path = Join-Path $Ctx.StateRoot 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $out = @()
    foreach ($line in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        try { $event = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
        if ([string]$event.cmd -ne $Cmd) { continue }
        if ($Cmd -eq 'user.chat' -and [string]$event.name -ne $Name) { continue }
        $out += $event
    }
    return @($out)
}
function Add-WfReviewBlocked {
    param($Ctx, $Case, $Job, [string] $RunDir)
    $command = 'orch review verify -Job ' + [string]$Job.id
    $review = Invoke-WfOrch -Ctx $Ctx -Arguments @('review', 'verify', '-Job', [string]$Job.id) -TimeoutMs 60000
    $text = ([string]$review.Out + "`n" + [string]$review.Err).Trim()
    $found = ($review.Exit -ne 0 -and $text -match '(?i)unknown job')
    $null = Add-WfCheck $Case 'existing review verify cannot resolve the same chat job id (gap reproduced)' $found ("exit=" + $review.Exit + " text=" + $text.Substring(0, [Math]::Min(220, $text.Length)))
    $Case.blocked += [pscustomobject]@{
        stage = 'review'; status = 'blocked'; jobId = [string]$Job.id; runDir = $RunDir; command = $command
        evidence = $text.Substring(0, [Math]::Min(400, $text.Length))
        defect = 'Chat result jobs are derived from thread messages (OrchChatJobs.ps1 New-OrchChatResultJob) and are not registered in fleet/state.json. orch review verify resolves only Find-OrchFleetJob (OrchReviewer.ps1 409-418) and reviewer ticks scan only Get-OrchFleetJobs (OrchReviewer.ps1 387-407). No production area/labRoot/taskFile/filesChanged/ownership record exists for this same chat run, so a connected review transition cannot be verified without a runtime change. No fleet fixture was seeded.'
    }
    $pending = Join-Path $Ctx.StateRoot 'commit-pending'
    $pendingCount = 0
    if ([IO.Directory]::Exists($pending)) { $pendingCount = @(Get-ChildItem -LiteralPath $pending -Filter '*.json' -File).Count }
    $null = Add-WfCheck $Case 'no review pass or commit-pending record was manufactured for the chat result' ($pendingCount -eq 0 -and -not [IO.File]::Exists((Join-Path $Ctx.StateRoot 'manager-review.json'))) "pending=$pendingCount"
    return $review
}
function Invoke-WfNegativeControls {
    param($Ctx, $Case, $UserMessages, $ResultMessages, $Captures, [string] $RunDir, [string] $ClientSendId)
    $positiveUser = Test-WfSingleUserEvent $UserMessages $ClientSendId
    $mutated = @(); foreach ($m in @($UserMessages)) { $mutated += (ConvertFrom-Json -InputObject (ConvertTo-Json -InputObject $m -Depth 8)) }
    foreach ($m in $mutated) { if ([string]$m.from -eq 'user' -and [string]$m.clientSendId -eq $ClientSendId) { $m.clientSendId = '' } }
    $broken = Test-WfSingleUserEvent $mutated $ClientSendId
    $null = Add-WfCheck $Case 'control: a broken clientSendId correlation fails the single-user-event check' ($positiveUser -and -not $broken) "positive=$positiveUser broken=$broken"
    $positiveResult = Test-WfSingleResult $ResultMessages
    $duplicated = @($ResultMessages) + @($ResultMessages | Where-Object { [string]$_.sourceId -match '^(run:|run-failed:)' })
    $null = Add-WfCheck $Case 'control: a duplicate worker receipt fails the single-result check' ($positiveResult -and -not (Test-WfSingleResult $duplicated)) "positive=$positiveResult duplicate=$([bool](Test-WfSingleResult $duplicated))"
    $positiveLaunch = Test-WfSingleLaunch $Captures 'worker' $Ctx.Nonces.happy
    $dupCapture = @($Captures) + @($Captures | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $Ctx.Nonces.happy })
    $null = Add-WfCheck $Case 'control: a duplicate worker launch fails the single-launch check' ($positiveLaunch -and -not (Test-WfSingleLaunch $dupCapture 'worker' $Ctx.Nonces.happy)) "positive=$positiveLaunch"
    $negative = Invoke-WfNode -Ctx $Ctx -Mode 'negative' -Scenario @{ clientSendId = [guid]::NewGuid().ToString() }
    Add-WfNodeChecks $Case $negative
    $boundary = Invoke-WfNode -Ctx $Ctx -Mode 'boundary' -Scenario @{ clientSendId = [guid]::NewGuid().ToString() }
    Add-WfNodeChecks $Case $boundary
    $record = $null
    if (-not [string]::IsNullOrWhiteSpace($RunDir)) { $record = Read-WfJson (Join-Path $RunDir 'run.json') }
    $bad = $null
    if ($null -ne $record) { $bad = ConvertFrom-Json -InputObject (ConvertTo-Json -InputObject $record -Depth 8); $bad.ok = $false; $bad.exitCode = 1 }
    $null = Add-WfCheck $Case 'control: a rejected terminal record fails the success predicate' ((Test-WfResultSuccess $record) -and -not (Test-WfResultSuccess $bad)) "recordOk=$(Test-WfResultSuccess $record) mutatedOk=$(Test-WfResultSuccess $bad)"
}
function Invoke-WfHappyCase {
    param($Ctx)
    $case = New-WfCase 'happy' 'Send renders before ack; route, worker, progress, result and review stage'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nonce = [string]$Ctx.Nonces.happy; $thread = [string]$Ctx.Threads.happy; $sendId = [guid]::NewGuid().ToString()
    $text = 'Workflow acceptance HAPPY WF-' + $nonce + ': keep these exact words,  double  spaces and punctuation!'
    $send = Invoke-WfNode -Ctx $Ctx -Mode 'send' -Scenario @{ text = $text; clientSendId = $sendId; profileId = 'gpt62-astra-high'; workerAuto = $false; workers = @('luna'); holdAckMs = 1200 }
    Add-WfNodeChecks $case $send
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx 'grandplan' | Where-Object { [string]$_.clientSendId -eq $sendId }).Count -ge 1 } 60000
    $messages = @(Get-WfThreadMessages $Ctx 'grandplan')
    $user = @($messages | Where-Object { [string]$_.from -eq 'user' -and [string]$_.clientSendId -eq $sendId })
    $null = Add-WfCheck $case 'exactly one user row is recorded for the client nonce' ($user.Count -eq 1) "count=$($user.Count)"
    $null = Add-WfCheck $case 'the recorded user row keeps the exact original words' ($user.Count -eq 1 -and [string]$user[0].text -ceq $text) $(if ($user.Count -eq 1) { [string]$user[0].text } else { '' })
    $chatEvents = @(Get-WfThreadEvents $Ctx 'grandplan' 'user.chat' | Where-Object { [string]$_.text -ceq $text })
    $null = Add-WfCheck $case 'exactly one user.chat event records the same words' ($chatEvents.Count -eq 1) "count=$($chatEvents.Count)"
    $receipt = @($send.data.receipts)[0]
    $null = Add-WfCheck $case 'server receipt id equals the persisted user row id' ($null -ne $receipt -and $user.Count -eq 1 -and [string]$receipt.id -eq [string]$user[0].id) "receipt=$(if($receipt){$receipt.id}) row=$(if($user.Count){$user[0].id})"
    $orch = @(Wait-WfCapture $Ctx 'orchestrator' $nonce 120000)
    $null = Add-WfCheck $case 'exactly one real coordinator child launched' (Test-WfSingleLaunch @($orch) 'orchestrator' $nonce) "count=$($orch.Count)"
    if ($orch.Count -gt 0) {
        $taskText = ''; if (Test-Path -LiteralPath ([string]$orch[0].taskFile)) { $taskText = [IO.File]::ReadAllText([string]$orch[0].taskFile) }
        $null = Add-WfCheck $case 'coordinator launch carries the requested profile/model/effort' ([string]$orch[0].profileId -eq 'gpt62-astra-high' -and [string]$orch[0].model -eq 'gpt-6.2-astra' -and [string]$orch[0].effort -eq 'high') "profile=$($orch[0].profileId) model=$($orch[0].model) effort=$($orch[0].effort)"
        $null = Add-WfCheck $case 'coordinator task contains the exact original words' ($taskText.Contains($text)) 'task file was read'
    }
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $nonce }).Count -ge 1 } 180000
    $worker = @(Wait-WfCapture $Ctx 'worker' $nonce 30000)
    $null = Add-WfCheck $case 'exactly one real worker child launched for the delegated task' (Test-WfSingleLaunch @($worker) 'worker' $nonce) "count=$($worker.Count)"
    if ($worker.Count -gt 0) {
        $null = Add-WfCheck $case 'worker launch is role=worker, workerId=luna, provider model gpt-6.2-astra' ([string]$worker[0].role -eq 'worker' -and [string]$worker[0].address -eq $thread -and [string]$worker[0].model -eq 'gpt-6.2-astra') "role=$($worker[0].role) address=$($worker[0].address) model=$($worker[0].model)"
        $null = Add-WfCheck $case 'worker launch is the first attempt, not an automatic replay' ([int]$worker[0].attempt -eq 1) "attempt=$($worker[0].attempt)"
    }
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^run:' }).Count -ge 1 } 180000
    $join = Get-WfCaseJoins -Ctx $Ctx -Nonce $nonce -WorkerThread $thread -ClientSendId $sendId
    $null = Add-WfCheck $case 'production collector stores exactly one terminal worker result' (Test-WfSingleResult $join.workerMessages) "results=$($join.results.Count)"
    $null = Add-WfCheck $case 'worker task row keeps the user-message and client-send lineage' ($join.pending.Count -eq 1 -and $user.Count -eq 1 -and [string]$join.pending[0].parentMessageId -eq [string]$user[0].id -and [string]$join.pending[0].parentClientSendId -eq $sendId -and [string]$join.pending[0].workerId -eq 'luna') ($join.pending | ConvertTo-Json -Depth 4 -Compress)
    $runDir = ''; if ($join.results.Count -gt 0) { $runDir = [string]$join.results[0].runDir }
    $null = Add-WfCheck $case 'exactly one reviewable artifact set (final.txt + run.json) exists for the same run' ((Test-WfReviewableArtifact $runDir) -and [string]$join.results[0].sourceId -eq ('run:' + $runDir)) "run=$runDir"
    $null = Add-WfCheck $case 'exactly one result job is exposed by the production result API' ($join.jobs.Count -eq 1 -and [string]$join.jobs[0].state -eq 'finished') ($join.jobs | ConvertTo-Json -Depth 4 -Compress)
    $progress = Get-WfProgress $Ctx 'grandplan'
    $orchLeaf = if ($orch.Count -gt 0) { [IO.Path]::GetFileName([string]$orch[0].runDir) } else { '' }
    $publicUpdates = @()
    if ($null -ne $progress) { $publicUpdates = @($progress.updates | Where-Object { [string]$_.sourceId -like ('progress:codex:' + $orchLeaf + ':*') }) }
    $null = Add-WfCheck $case 'a public progress update is derived from the coordinator bridge events' ($publicUpdates.Count -ge 1 -and @($publicUpdates | Where-Object { [string]$_.text -like '*acceptance progress: delegating*' }).Count -ge 1) "updates=$($publicUpdates.Count) leaf=$orchLeaf"
    $null = Add-WfCheck $case 'public progress is marked derived and cannot authorize' (@($publicUpdates | Where-Object { [bool]$_.derived -eq $true -and [bool]$_.canAuthorize -eq $false }).Count -eq $publicUpdates.Count -and $publicUpdates.Count -ge 1)
    $null = Invoke-WfRefresh -Ctx $Ctx -TimeoutMs 120000
    $observe = Invoke-WfNode -Ctx $Ctx -Mode 'observe' -Scenario @{ clientSendId = $sendId; thread = 'grandplan'; workerThread = $thread; expectProgressText = ('acceptance progress: delegating to worker WF-' + $nonce); expectResultState = 'finished' }
    Add-WfNodeChecks $case $observe
    if ($join.jobs.Count -gt 0) { $null = Add-WfReviewBlocked -Ctx $Ctx -Case $case -Job $join.jobs[0] -RunDir $runDir }
    Invoke-WfNegativeControls -Ctx $Ctx -Case $case -UserMessages $join.grand -ResultMessages $join.workerMessages -Captures $join.captures -RunDir $runDir -ClientSendId $sendId
    $case.joins = [ordered]@{ nonce=$nonce; clientSendId=$sendId; userMessageId=$(if($user.Count){$user[0].id}); coordinatorRun=$(if($orch.Count){$orch[0].runDir}); workerMessageId=$(if($join.pending.Count){$join.pending[0].id}); workerRun=$runDir; jobId=$(if($join.jobs.Count){$join.jobs[0].id}) }
    return (Complete-WfCase $case ([int]$watch.ElapsedMilliseconds))
}
function Invoke-WfImageCase {
    param($Ctx)
    $case = New-WfCase 'image' 'Paste/attach preview, real upload bytes, media retrieval, message and launch association'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nonce = [string]$Ctx.Nonces.image; $thread = [string]$Ctx.Threads.image; $sendId = [guid]::NewGuid().ToString()
    $pngBase64 = 'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII='
    $png = [Convert]::FromBase64String($pngBase64)
    $text = 'Workflow acceptance IMAGE WF-' + $nonce + ': review the attached image.'
    $send = Invoke-WfNode -Ctx $Ctx -Mode 'send' -Scenario @{ text=$text; clientSendId=$sendId; profileId='gpt62-astra-high'; workerAuto=$false; workers=@('luna'); image=@{ name='acceptance.png'; mime='image/png'; base64=$pngBase64 }; uploadFailFirst=$true }
    Add-WfNodeChecks $case $send
    $image = $send.data.image
    $null = Add-WfCheck $case 'upload failure preserves the local preview and attachment error' ($null -ne $image -and [int]$image.failedPreview -eq 1 -and [string]$image.failedText -match 'upload|failed') ($image | ConvertTo-Json -Depth 4 -Compress)
    $null = Add-WfCheck $case 'retry uploads the same bytes to the real endpoint' ($null -ne $image -and [bool]$image.retried -and $null -ne $image.media) 'retry result'
    $uploads = @($send.data.uploads)
    $null = Add-WfCheck $case 'the first upload is a transport failure, the retry is a real 200 with the exact base64' ($uploads.Count -ge 2 -and [string]$uploads[0].syntheticFailure -eq 'upload-network' -and [int]$uploads[1].status -eq 200 -and [bool]$uploads[1].dataMatches) "uploads=$($uploads.Count)"
    $media = $image.media
    $mediaId = ''; if ($null -ne $media) { $mediaId = [string]$media.id }
    $null = Add-WfCheck $case 'upload response is a safe 64-hex image id with no server path' ($mediaId -match '^[a-f0-9]{64}$' -and [string]$media.kind -eq 'image' -and [string]$media.mime -eq 'image/png' -and [string]$media.source -eq 'user-upload' -and $null -eq $media.path) ($media | ConvertTo-Json -Depth 4 -Compress)
    $download = Get-WfHttpBytes -Port $Ctx.Server.Port -Path ('/media/' + $mediaId)
    $pngHash = (New-Object Security.Cryptography.SHA256Managed).ComputeHash($png)
    $downloadHash = (New-Object Security.Cryptography.SHA256Managed).ComputeHash([byte[]]$download.Bytes)
    $hashHex = ([BitConverter]::ToString($downloadHash)).Replace('-', '').ToLowerInvariant()
    $pngHex = ([BitConverter]::ToString($pngHash)).Replace('-', '').ToLowerInvariant()
    $null = Add-WfCheck $case 'GET /media returns the exact uploaded bytes and content type' ([int]$download.Status -eq 200 -and [string]$download.ContentType -eq 'image/png' -and $download.Bytes.Length -eq $png.Length -and $hashHex -eq $pngHex) "status=$($download.Status) bytes=$($download.Bytes.Length) type=$($download.ContentType)"
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx 'grandplan' | Where-Object { [string]$_.clientSendId -eq $sendId }).Count -ge 1 } 60000
    $user = @(Get-WfThreadMessages $Ctx 'grandplan' | Where-Object { [string]$_.from -eq 'user' -and [string]$_.clientSendId -eq $sendId })
    $userMedia = @(); if ($user.Count -eq 1) { $userMedia = @($user[0].media) }
    $null = Add-WfCheck $case 'the user message stores only public upload metadata for that id' ($userMedia.Count -eq 1 -and [string]$userMedia[0].id -eq $mediaId -and [string]$userMedia[0].source -eq 'user-upload' -and $null -eq $userMedia[0].path) ($userMedia | ConvertTo-Json -Depth 4 -Compress)
    $orch = @(Wait-WfCapture $Ctx 'orchestrator' $nonce 120000)
    $null = Add-WfCheck $case 'the coordinator fake child receives the staged image path and exact bytes' ($orch.Count -eq 1 -and @($orch[0].images).Count -eq 1 -and [string]@($orch[0].images)[0].sha256 -eq $pngHex) $(if($orch.Count){($orch[0].images | ConvertTo-Json -Depth 4 -Compress)})
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^run:' }).Count -ge 1 } 180000
    $worker = @(Wait-WfCapture $Ctx 'worker' $nonce 30000)
    $null = Add-WfCheck $case 'the delegated worker child is launched once for the image request' (Test-WfSingleLaunch @($worker) 'worker' $nonce) "count=$($worker.Count)"
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^run:' }).Count -ge 1 } 180000
    $imageJoin = Get-WfCaseJoins -Ctx $Ctx -Nonce $nonce -WorkerThread $thread -ClientSendId $sendId
    $null = Add-WfCheck $case 'the image request completes to one finished worker result job' ($imageJoin.jobs.Count -eq 1 -and [string]$imageJoin.jobs[0].state -eq 'finished' -and (Test-WfSingleResult $imageJoin.workerMessages)) "jobs=$($imageJoin.jobs.Count) results=$($imageJoin.results.Count)"
    if ($worker.Count -gt 0 -and @($worker[0].images).Count -eq 0) {
        $case.blocked += [pscustomobject]@{ stage='image-to-worker'; status='blocked'; evidence='coordinator image=' + $pngHex + '; worker launch images=0; thread-send action carries only name/text/worker'
            defect='The image reaches the coordinator provider (OrchThreadGrandPlanProfiles.ps1 Get-OrchGrandPlanAttachmentPaths -> Invoke-OrchThreadCodex -Attachments), but Invoke-OrchThreadActions.ps1 thread-send calls Start-OrchThreadWorkerTurn without -Attachments and the action schema has no attachment field. Image-to-dispatched-worker is therefore not a production path today; no attachments were injected.' }
        $null = Add-WfCheck $case 'image-to-dispatched-worker is not connected (blocked stage recorded)' $true 'blocked'
    } else {
        $null = Add-WfCheck $case 'image reaches the dispatched worker child' (@($worker[0].images).Count -eq 1) $(if($worker.Count){($worker[0].images | ConvertTo-Json -Depth 4 -Compress)})
    }
    $case.joins = [ordered]@{ nonce=$nonce; clientSendId=$sendId; mediaId=$mediaId; coordinatorRun=$(if($orch.Count){$orch[0].runDir}); workerRun=$(if($worker.Count){$worker[0].runDir}) }
    return (Complete-WfCase $case ([int]$watch.ElapsedMilliseconds))
}
function Invoke-WfReconnectCase {
    param($Ctx)
    $case = New-WfCase 'reconnect' 'Reload while the captured worker is live, then verify its terminal result'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nonce = [string]$Ctx.Nonces.reconnect; $thread = [string]$Ctx.Threads.reconnect; $sendId = [guid]::NewGuid().ToString()
    $text = 'Workflow acceptance RECONNECT WF-' + $nonce + ': a slow worker survives a client reload.'
    $send = Invoke-WfNode -Ctx $Ctx -Mode 'send' -Scenario @{ text=$text; clientSendId=$sendId; profileId='gpt62-astra-high'; workerAuto=$false; workers=@('luna'); holdAckMs=0 }
    Add-WfNodeChecks $case $send
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $nonce }).Count -ge 1 } 180000
    $activeWorker = @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $nonce } | Select-Object -First 1)[0]
    $releasePath = Join-Path $Ctx.StateRoot 'reconnect.release'
    try {
        $null = Add-WfCheck $case 'captured fake worker PID and creation identity are live immediately before reload' (Test-WfCaptureProcessLive $activeWorker) "pid=$($activeWorker.pid) creationUtc=$($activeWorker.creationUtc)"
        $running = Invoke-WfNode -Ctx $Ctx -Mode 'observe' -Scenario @{ clientSendId=$sendId; thread='grandplan'; expectProgressText=('acceptance progress: worker started WF-' + $nonce) }
        Add-WfNodeChecks $case $running
        $null = Add-WfCheck $case 'the same captured fake worker PID and creation identity remain live immediately after reload' (Test-WfCaptureProcessLive $activeWorker) "pid=$($activeWorker.pid) creationUtc=$($activeWorker.creationUtc)"
    } finally { Save-WfText $releasePath 'release after verified reload' }
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^run:' }).Count -ge 1 } 240000
    $null = Invoke-WfRefresh -Ctx $Ctx -TimeoutMs 120000
    $after = Invoke-WfNode -Ctx $Ctx -Mode 'observe' -Scenario @{ clientSendId=$sendId; thread=$thread; workerThread=$thread; expectResultState='finished'; lateReads=2 }
    Add-WfNodeChecks $case $after
    $join = Get-WfCaseJoins -Ctx $Ctx -Nonce $nonce -WorkerThread $thread -ClientSendId $sendId
    $null = Add-WfCheck $case 'reload does not duplicate the recorded user message' ($join.user.Count -eq 1) "users=$($join.user.Count)"
    $null = Add-WfCheck $case 'reload does not duplicate the worker job or result' ($join.jobs.Count -eq 1 -and (Test-WfSingleResult $join.workerMessages)) "jobs=$($join.jobs.Count) results=$($join.results.Count)"
    $null = Add-WfCheck $case 'reload does not launch a second worker child' (Test-WfSingleLaunch $join.captures 'worker' $nonce) "workers=$($join.worker.Count)"
    $case.joins = [ordered]@{ nonce=$nonce; clientSendId=$sendId; userMessageId=$(if($join.user.Count){$join.user[0].id}); workerRun=$(if($join.results.Count){$join.results[0].runDir}); jobId=$(if($join.jobs.Count){$join.jobs[0].id}) }
    return (Complete-WfCase $case ([int]$watch.ElapsedMilliseconds))
}
function Invoke-WfDuplicateCase {
    param($Ctx)
    $case = New-WfCase 'duplicate' 'Lost acknowledgement, same-payload retry, changed-payload conflict'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nonce = [string]$Ctx.Nonces.duplicate; $thread = [string]$Ctx.Threads.duplicate; $sendId = [guid]::NewGuid().ToString()
    $text = 'Workflow acceptance DUPLICATE WF-' + $nonce + ': one send, one job, one result.'
    $send = Invoke-WfNode -Ctx $Ctx -Mode 'duplicate' -Scenario @{ text=$text; clientSendId=$sendId; profileId='gpt62-astra-high'; workerAuto=$false; workers=@('luna'); holdAckMs=0; loseFirstAck=$true; resendAfterLostAck=$true; conflictText='changed payload under the same UUID' }
    Add-WfNodeChecks $case $send
    $acts = @($send.data.sent)
    $null = Add-WfCheck $case 'the client retried the same UUID and payload exactly once' ($acts.Count -eq 2 -and [string]$acts[0].body.clientSendId -eq $sendId -and [string]$acts[1].body.clientSendId -eq $sendId -and [string]$acts[0].body.text -ceq $text -and [string]$acts[1].body.text -ceq $text) "actions=$($acts.Count)"
    $null = Add-WfCheck $case 'both accepted requests return the same server receipt id' (@($send.data.receipts).Count -eq 2 -and [string]@($send.data.receipts)[0].id -eq [string]@($send.data.receipts)[1].id) (@($send.data.receipts).Count)
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $nonce }).Count -ge 1 } 180000
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^run:' }).Count -ge 1 } 180000
    $join = Get-WfCaseJoins -Ctx $Ctx -Nonce $nonce -WorkerThread $thread -ClientSendId $sendId
    $null = Add-WfCheck $case 'the ambiguous acknowledgement produced exactly one user event' (Test-WfSingleUserEvent $join.grand $sendId) "users=$($join.user.Count)"
    $null = Add-WfCheck $case 'the retry did not launch a second coordinator or worker' ((Test-WfSingleLaunch $join.captures 'orchestrator' $nonce) -and (Test-WfSingleLaunch $join.captures 'worker' $nonce)) "orch=$($join.orch.Count) worker=$($join.worker.Count)"
    $null = Add-WfCheck $case 'the retry produced exactly one result job and artifact' ($join.jobs.Count -eq 1 -and (Test-WfSingleResult $join.workerMessages)) "jobs=$($join.jobs.Count) results=$($join.results.Count)"
    $case.joins = [ordered]@{ nonce=$nonce; clientSendId=$sendId; userMessageId=$(if($join.user.Count){$join.user[0].id}); workerRun=$(if($join.results.Count){$join.results[0].runDir}); jobId=$(if($join.jobs.Count){$join.jobs[0].id}) }
    return (Complete-WfCase $case ([int]$watch.ElapsedMilliseconds))
}
function Invoke-WfFailureCase {
    param($Ctx)
    $case = New-WfCase 'failure' 'A nonzero fake worker produces a failed result; proven retry; unsafe retry refused'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nonce = [string]$Ctx.Nonces.failure; $thread = [string]$Ctx.Threads.failure; $sendId = [guid]::NewGuid().ToString()
    $text = 'Workflow acceptance FAILURE WF-' + $nonce + ': a failed worker must never look successful.'
    $send = Invoke-WfNode -Ctx $Ctx -Mode 'send' -Scenario @{ text=$text; clientSendId=$sendId; profileId='gpt62-astra-high'; workerAuto=$false; workers=@('luna'); holdAckMs=0 }
    Add-WfNodeChecks $case $send
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^run-failed:' }).Count -ge 1 } 240000
    $join = Get-WfCaseJoins -Ctx $Ctx -Nonce $nonce -WorkerThread $thread -ClientSendId $sendId
    $null = Add-WfCheck $case 'the failed run is recorded as a terminal failure, not a worker success' ($join.results.Count -eq 1 -and [string]$join.results[0].sourceId -match '^run-failed:') ($join.results | ConvertTo-Json -Depth 3 -Compress)
    $null = Add-WfCheck $case 'the result API exposes exactly one failed job' ($join.jobs.Count -eq 1 -and [string]$join.jobs[0].state -eq 'failed') ($join.jobs | ConvertTo-Json -Depth 4 -Compress)
    $null = Add-WfCheck $case 'the failed leaf is eligible for a proven retry' ($join.jobs.Count -eq 1 -and [bool]$join.jobs[0].retryEligible -eq $true) "eligible=$($join.jobs[0].retryEligible) reason=$($join.jobs[0].unavailableReason)"
    $null = Invoke-WfRefresh -Ctx $Ctx -TimeoutMs 120000
    $failedObserve = Invoke-WfNode -Ctx $Ctx -Mode 'observe' -Scenario @{ clientSendId=$sendId; thread=$thread; workerThread=$thread; expectResultState='failed'; threadReadFailure=$true; lateReads=1 }
    Add-WfNodeChecks $case $failedObserve
    $beforeRetry = @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $nonce }).Count
    $attemptId = [guid]::NewGuid().ToString()
    $retryBody = [ordered]@{ action='retry'; kind='chat-job'; name=$thread; messageId=[string]$join.jobs[0].messageId; clientSendId=$attemptId }
    $retry = Invoke-WfHttp -Port $Ctx.Server.Port -Method 'POST' -Path '/api/action' -Body (ConvertTo-Json -InputObject $retryBody -Compress) -Headers @{ 'X-Orch-Token'=$Ctx.Token } -TimeoutMs 60000
    $retryJson = $null; try { $retryJson = ConvertFrom-Json -InputObject $retry.Body } catch { }
    $null = Add-WfCheck $case 'the production retry endpoint queues the verified failed leaf once' ([int]$retry.Status -eq 200 -and $null -ne $retryJson -and [bool]$retryJson.ok -and [string]$retryJson.status -eq 'queued') "status=$($retry.Status) body=$($retry.Body)"
    $retryOk = ([int]$retry.Status -eq 200 -and $null -ne $retryJson -and [bool]$retryJson.ok)
    if (-not $retryOk) {
        $case.blocked += [pscustomobject]@{
            stage = 'retry-dispatch'; status = 'failed'; jobId = [string]$join.jobs[0].id; runDir = $(if($join.results.Count){[string]$join.results[0].runDir})
            command = '/api/action retry kind=chat-job name=' + $thread
            evidence = [string]$retry.Body
            defect = 'Observed: the connected retry request returned HTTP ' + [string]$retry.Status + ' and body: ' + [string]$retry.Body + '. The missing Enter-OrchChatJobRetryMutex command is consistent with a lazy-import/function scope issue, but that cause is inferred and not proven by this test. The UI/server retry seam is therefore reported as failing; no production edit was made.'
        }
        $null = Add-WfCheck $case 'unsafe/unknown retry refusal gates are reachable from the server' $false "blocked by the same retry-dispatch defect: $([string]$retry.Body)"
    } else {
        $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^(run:|run-failed:)' }).Count -ge 2 } 240000
        $afterRetry = Get-WfCaseJoins -Ctx $Ctx -Nonce $nonce -WorkerThread $thread -ClientSendId $sendId
        $retryRow = @($afterRetry.workerMessages | Where-Object { [string]$_.retryOf -eq [string]$join.jobs[0].messageId -and [string]$_.role -eq 'worker' })
        $null = Add-WfCheck $case 'the retry launches a second real worker child and records one retry attempt row' ($afterRetry.worker.Count -eq ($beforeRetry + 1) -and $retryRow.Count -eq 1) "workers=$($afterRetry.worker.Count) rows=$($retryRow.Count)"
        $null = Add-WfCheck $case 'the retry row keeps retryOf and the caller attempt nonce' ($retryRow.Count -eq 1 -and [string]$retryRow[0].retryClientSendId -eq $attemptId) $(if($retryRow.Count){[string]$retryRow[0].retryClientSendId})
        $null = Add-WfCheck $case 'the retry produces a second finished job while the original stays failed' ($afterRetry.jobs.Count -eq 2 -and @($afterRetry.jobs | Where-Object { [string]$_.state -eq 'failed' }).Count -eq 1 -and @($afterRetry.jobs | Where-Object { [string]$_.state -eq 'finished' }).Count -eq 1) ($afterRetry.jobs | ConvertTo-Json -Depth 4 -Compress)
        $null = Invoke-WfRefresh -Ctx $Ctx -TimeoutMs 120000
        $retryObserve = Invoke-WfNode -Ctx $Ctx -Mode 'observe' -Scenario @{ clientSendId=$sendId; thread=$thread; workerThread=$thread; expectJobs=2; expectResultState='finished'; lateReads=1 }
        Add-WfNodeChecks $case $retryObserve
        $beforeRefusals = @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $nonce }).Count
        $grand = @(Get-WfThreadMessages $Ctx 'grandplan' | Where-Object { [string]$_.clientSendId -eq $sendId })
        $bad1 = Invoke-WfHttp -Port $Ctx.Server.Port -Method 'POST' -Path '/api/action' -Body (ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name='grandplan'; messageId=[string]$grand[0].id; clientSendId=[guid]::NewGuid().ToString() }) -Compress) -Headers @{ 'X-Orch-Token'=$Ctx.Token } -TimeoutMs 60000
        $bad2 = Invoke-WfHttp -Port $Ctx.Server.Port -Method 'POST' -Path '/api/action' -Body (ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$thread; messageId=[guid]::NewGuid().ToString(); clientSendId=[guid]::NewGuid().ToString() }) -Compress) -Headers @{ 'X-Orch-Token'=$Ctx.Token } -TimeoutMs 60000
        $j1 = $null; $j2 = $null; try { $j1 = ConvertFrom-Json -InputObject $bad1.Body } catch { }; try { $j2 = ConvertFrom-Json -InputObject $bad2.Body } catch { }
        $null = Add-WfCheck $case 'unsafe or unknown leaves are refused without a launch' ($null -ne $j1 -and -not [bool]$j1.ok -and [string]$j1.status -eq 'refused' -and $null -ne $j2 -and -not [bool]$j2.ok -and @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $nonce }).Count -eq $beforeRefusals) "one=$($bad1.Body) two=$($bad2.Body)"
        $case.joins = [ordered]@{ nonce=$nonce; clientSendId=$sendId; failedJobId=$(if($join.jobs.Count){$join.jobs[0].id}); failedRun=$(if($join.results.Count){$join.results[0].runDir}); retryAttemptId=$attemptId; retryRun=$(if($afterRetry.results.Count -gt 1){$afterRetry.results[1].runDir}) }
        return (Complete-WfCase $case ([int]$watch.ElapsedMilliseconds))
    }
    $case.joins = [ordered]@{ nonce=$nonce; clientSendId=$sendId; failedJobId=$(if($join.jobs.Count){$join.jobs[0].id}); failedRun=$(if($join.results.Count){$join.results[0].runDir}); retryAttemptId=$attemptId; retryError=$([string]$retry.Body) }
    return (Complete-WfCase $case ([int]$watch.ElapsedMilliseconds))
}
function Invoke-WfLateCase {
    param($Ctx)
    $case = New-WfCase 'late' 'Late, repeated and timed-out reads keep the terminal UI stable'
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $nonce = [string]$Ctx.Nonces.late; $thread = [string]$Ctx.Threads.late; $sendId = [guid]::NewGuid().ToString()
    $text = 'Workflow acceptance LATE WF-' + $nonce + ': late reads must not regress.'
    $send = Invoke-WfNode -Ctx $Ctx -Mode 'send' -Scenario @{ text=$text; clientSendId=$sendId; profileId='gpt62-astra-high'; workerAuto=$false; workers=@('luna'); holdAckMs=0 }
    Add-WfNodeChecks $case $send
    $null = Wait-WfRefreshUntil $Ctx { @(Get-WfThreadMessages $Ctx $thread | Where-Object { [string]$_.sourceId -match '^run:' }).Count -ge 1 } 240000
    $join = Get-WfCaseJoins -Ctx $Ctx -Nonce $nonce -WorkerThread $thread -ClientSendId $sendId
    $null = Add-WfCheck $case 'the terminal job is finished before the late-read phase' ($join.jobs.Count -eq 1 -and [string]$join.jobs[0].state -eq 'finished') ($join.jobs | ConvertTo-Json -Depth 3 -Compress)
    $null = Invoke-WfRefresh -Ctx $Ctx -TimeoutMs 120000
    $obs = Invoke-WfNode -Ctx $Ctx -Mode 'observe' -Scenario @{ clientSendId=$sendId; thread=$thread; workerThread=$thread; expectResultState='finished'; lateReads=3; progressTimeout=$true }
    Add-WfNodeChecks $case $obs
    $case.joins = [ordered]@{ nonce=$nonce; clientSendId=$sendId; userMessageId=$(if($join.user.Count){$join.user[0].id}); workerRun=$(if($join.results.Count){$join.results[0].runDir}); jobId=$(if($join.jobs.Count){$join.jobs[0].id}) }
    return (Complete-WfCase $case ([int]$watch.ElapsedMilliseconds))
}

