# OrchServeActions.ps1 - the fixed dashboard action table. No shell and no free-form command.
# Each action uses the existing orch functions (store lock, events, holds, dispatch inbox)
# and appends its event with actor=user-dashboard.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Send-OrchChatMail)) { . (Join-Path $PSScriptRoot 'OrchChatMail.ps1') }
if (-not (Test-Path function:Resolve-OrchChatUploadIds)) { . (Join-Path $PSScriptRoot 'OrchChatUploads.ps1') }
if (-not (Test-Path function:Resolve-OrchPromptDraft)) { . (Join-Path $PSScriptRoot 'OrchPromptRefinement.ps1') }
if (-not (Test-Path function:Invoke-OrchChatSendIdempotent)) { . (Join-Path $PSScriptRoot 'OrchChatSendNonces.ps1') }
if (-not (Test-Path function:Invoke-OrchServeChatSend)) { . (Join-Path $PSScriptRoot 'OrchServeChatSendIdempotency.ps1') }

function Get-OrchServeChatSendOptions {
    param($Body, [string] $Root)
    $profileId = ''
    if ($null -ne $Body.PSObject.Properties['profileId']) { $profileId = [string]$Body.profileId }
    $profiles = @('gpt62-astra-medium', 'deepseek-flash', 'claude55-opus-high', 'gpt62-astra-high', 'antigravity-neon-xhigh', 'antigravity-hydrogen-high', 'antigravity-flash-medium')
    if (-not [string]::IsNullOrWhiteSpace($profileId) -and $profileId -cnotin $profiles) {
        Throw-Orch 3 'chat-send: unsupported orchestrator profile'
    }
    $workerAuto = $false
    if ($null -ne $Body.PSObject.Properties['workerAuto']) {
        if ($Body.workerAuto -isnot [bool]) { Throw-Orch 3 'chat-send: workerAuto must be a boolean' }
        $workerAuto = [bool]$Body.workerAuto
    }
    $workers = @()
    if ($null -ne $Body.PSObject.Properties['workers']) {
        $rawWorkers = $Body.workers
        if ($rawWorkers -isnot [System.Array]) { Throw-Orch 3 'chat-send: workers must be an array' }
        foreach ($worker in @($rawWorkers)) {
            $value = ([string]$worker).ToLowerInvariant()
            if ($value -notin @('local', 'luna', 'sol', 'deepseek', 'antigravity')) { Throw-Orch 3 'chat-send: unsupported worker choice' }
            if ($workers -notcontains $value) { $workers += $value }
        }
        if ($workers.Count -gt 5) { Throw-Orch 3 'chat-send: at most five workers may be selected' }
    }
    $ids = @()
    if ($null -ne $Body.PSObject.Properties['attachmentIds']) {
        if ($Body.attachmentIds -isnot [System.Array]) { Throw-Orch 3 'chat-send: attachmentIds must be an array' }
        $ids = @($Body.attachmentIds | ForEach-Object { [string]$_ })
    }
    $attachments = @(Resolve-OrchChatUploadIds -Root $Root -Ids $ids)
    $totalBytes = [long]0
    foreach ($item in $attachments) { $totalBytes += [long]$item.bytes }
    if ($attachments.Count -gt 4 -or $totalBytes -gt 16MB) { Throw-Orch 3 'chat-send: attachment limit exceeded' }
    return [pscustomobject]@{ ProfileId = $profileId; WorkerAuto = $workerAuto; Workers = @($workers); Attachments = @($attachments) }
}

function Get-OrchServeChatReceiptValue {
    param($Receipt, [string] $Name)
    if ($null -eq $Receipt) { return '' }
    if ($Receipt -is [System.Collections.IDictionary]) {
        if (-not $Receipt.Contains($Name) -or $null -eq $Receipt[$Name]) { return '' }
        return [string]$Receipt[$Name]
    }
    $property = $Receipt.PSObject.Properties[$Name]
    if ($null -eq $property -or $null -eq $property.Value) { return '' }
    return [string]$property.Value
}

function New-OrchServeParsed {
    param([string[]] $Positionals = @(), [hashtable] $Options = @{})
    return [pscustomobject]@{ Positionals = @($Positionals); Options = $Options }
}

function Invoke-OrchServeClick {
    param([string] $Words, [string] $Action, [string] $Root)
    # SAFETY 3: record the user's own button press. The words are a fixed label from
    # this script, never a string supplied by the request.
    $parsed = New-OrchServeParsed @() @{ words = $Words; action = $Action }
    return (Invoke-UserClick $parsed $Root 'user-dashboard')
}

function Invoke-OrchServePause {
    param([string] $Root)
    $actor = 'user-dashboard'
    $click = Invoke-OrchServeClick 'Pause all' 'pause' $Root
    $state = (Get-OrchReadState $Root).State
    $set = @()
    $already = @()
    foreach ($name in @('bridge-launch', 'blender', 'commits')) {
        if (Test-OrchHoldSet $state $name) { $already += $name; continue }
        try {
            $parsed = New-OrchServeParsed @($name) @{ reason = 'paused from dashboard' }
            $null = Invoke-HoldSet $parsed $Root $actor
            $set += $name
        } catch {
            if ($_.Exception.Message -match 'already set') { $already += $name }
            else { throw }
        }
    }
    $after = (Get-OrchReadState $Root).State
    return [ordered]@{
        ok = $true; action = 'pause'; actor = $actor
        set = @($set); already = @($already); clickSeq = [int]$click.Data.seq
        holds = @($after.holds); note = 'stops new runs; running ones finish'
    }
}

function Invoke-OrchServeResume {
    param([string] $Root)
    $actor = 'user-dashboard'
    $click = Invoke-OrchServeClick 'Resume' 'resume' $Root
    $state = (Get-OrchReadState $Root).State
    $cleared = @()
    $kept = @()
    foreach ($h in @($state.holds)) {
        $name = [string]$h.name
        if ([string]$h.actor -ceq $actor) {
            try {
                # The hold this dashboard set is lifted by the user.click recorded above.
                $parsed = New-OrchServeParsed @($name) @{ userseq = [string]$click.Data.seq }
                $null = Invoke-HoldClear $parsed $Root $actor
                $cleared += $name
            } catch {
                if ($_.Exception.Message -notmatch 'not set') { throw }
            }
        } else {
            $kept += [ordered]@{ name = $name; actor = [string]$h.actor; reason = [string]$h.reason }
        }
    }
    $keptText = (@($kept | ForEach-Object { "$($_.name) (set by $($_.actor))" }) -join ', ')
    $after = (Get-OrchReadState $Root).State
    return [ordered]@{
        ok = $true; action = 'resume'; actor = $actor; clickSeq = [int]$click.Data.seq
        cleared = @($cleared); kept = @($kept); keptText = $keptText; holds = @($after.holds)
    }
}

function Invoke-OrchServeDispatch {
    param($Body, [string] $Root)
    $agent = ([string]$Body.agent).ToLowerInvariant()
    $text = [string]$Body.text
    # SAFETY 3: text is stored as data. It is never passed to a shell or launcher.
    if ($agent -notin @('deepseek', 'claude')) { Throw-Orch 3 'dispatch: agent must be deepseek|claude' }
    if ([string]::IsNullOrWhiteSpace($text)) { Throw-Orch 3 'dispatch: text is required' }
    if ($text.Length -gt 4000) { Throw-Orch 3 'dispatch: text is limited to 4000 characters' }
    $written = Write-OrchDispatchRequest -Root $Root -Agent $agent -Text $text -Actor 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'dispatch'; id = $written.Id; agent = $agent
        queued = $true; message = 'queued for GrandPlan'; file = $written.Path
    }
}

# Resolve a retry name against the known run folders, never by joining request text.
function Resolve-OrchServeRetryRun {
    param([string] $Run, [string] $Root)
    if ([string]::IsNullOrWhiteSpace($Run)) { Throw-Orch 3 'retry: run is required' }
    # A run folder name is timestamp-pid only. Reject any path shape, including ..\
    if ($Run -notmatch '^\d{8}-\d{6}-\d+$') { Throw-Orch 3 'retry: run must be a run folder name' }
    $folder = $null
    foreach ($candidate in @(Get-OrchUsageRunFolders $Root)) {
        if ([IO.Path]::GetFileName([string]$candidate) -ceq $Run) { $folder = [string]$candidate; break }
    }
    if ($null -eq $folder) { Throw-Orch 3 "retry: run '$Run' is not a known run" }
    $meta = Get-OrchUsageRunMeta $folder
    if ($meta.HasSummary -and $null -eq $meta.Exit) { Throw-Orch 2 "retry: run '$Run' has no exit code" }
    if ($meta.HasSummary -and [int]$meta.Exit -eq 0) { Throw-Orch 2 "retry: run '$Run' completed" }
    if (-not $meta.HasSummary -and (Test-OrchUsageLiveMarker $meta.Pid 'Invoke-DeepSeek')) {
        Throw-Orch 2 "retry: run '$Run' is still running"
    }
    $now = Get-Date
    $when = $meta.Start
    if ($when -eq [DateTime]::MinValue) {
        try { $when = ([IO.DirectoryInfo]$folder).LastWriteTime } catch { $when = $now }
    }
    if (-not $meta.HasSummary -and $when -lt $now.AddHours(-24)) {
        Throw-Orch 2 "retry: run '$Run' is not listed as stopped"
    }
    if ($meta.HasSummary -and $when -lt $now.AddHours(-12)) {
        Throw-Orch 2 "retry: run '$Run' is not listed as failed"
    }
    return [pscustomobject]@{ Folder = $folder; Meta = $meta }
}

function Invoke-OrchServeRetry {
    param($Body, [string] $Root)
    $run = [string]$Body.run
    $resolved = Resolve-OrchServeRetryRun $run $Root
    $text = Read-OrchUsageFirstLine (Join-Path $resolved.Folder 'task.txt') 4000
    if ([string]::IsNullOrWhiteSpace($text)) { $text = 'retry of ' + $run }
    $written = Write-OrchDispatchRequest -Root $Root -Agent 'deepseek' -Text $text -RetryOf $run -Actor 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'retry'; id = $written.Id; run = $run; agent = 'deepseek'
        queued = $true; message = 'queued for GrandPlan'; text = $text; file = $written.Path
    }
}

function Invoke-OrchServeDecideAnswer {
    param($Body, [string] $Root)
    $id = [string]$Body.id
    if ([string]::IsNullOrWhiteSpace($id)) { Throw-Orch 3 'decisions: id is required' }
    if (-not (Test-OrchProp $Body 'words')) { Throw-Orch 3 'decisions: typed words are required; a button alone cannot answer' }
    $words = [string]$Body.words
    if ([string]::IsNullOrWhiteSpace($words)) { Throw-Orch 3 'decisions: typed words are required; a button alone cannot answer' }
    if ($words.Length -gt 4000) { Throw-Orch 3 'decisions: words are limited to 4000 characters' }
    $say = Invoke-UserSay (New-OrchServeParsed @() @{ words = $words; chat = 'dashboard-decisions' }) $Root 'user-dashboard'
    $userSeq = [int]$say.Data.seq
    $answer = Invoke-DecideAnswer (New-OrchServeParsed @($id) @{ userseq = [string]$userSeq }) $Root 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'decide-answer'; id = $id; userSeq = $userSeq
        words = $words; text = [string]$answer.Text
    }
}

function Start-OrchServeSingleRefreshProcess {
    param([string] $Root)
    $worker = $script:OrchServeRefreshWorker
    if ($null -ne $worker -and $null -ne $worker.Process) {
        try { if (-not $worker.Process.HasExited) { return $false } } catch { }
        try { $worker.Process.Dispose() } catch { }
        $script:OrchServeRefreshWorker = $null
    }
    $exe = Join-Path $PSHOME 'powershell.exe'
    $orch = Join-Path $PSScriptRoot 'orch.ps1'
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $orch + '" serve -RefreshOnly true -StateRoot "' + $Root + '"'
    $psi.WorkingDirectory = $PSScriptRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    foreach ($key in [Environment]::GetEnvironmentVariables().Keys) {
        $psi.EnvironmentVariables[[string]$key] = [string][Environment]::GetEnvironmentVariable([string]$key)
    }
    $psTemp = 'A:\ZomberaTemp\ps-temp'
    if (Test-Path $psTemp) { $psi.EnvironmentVariables['TEMP'] = $psTemp; $psi.EnvironmentVariables['TMP'] = $psTemp }
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try {
        $null = $proc.Start()
        $script:OrchServeRefreshWorker = @{ Process = $proc; StartedAt = (Get-Date) }
        return $true
    } catch {
        try { $proc.Dispose() } catch { }
        return $false
    }
}

function Invoke-OrchServeRefresh {
    param([string] $Root)
    $now = Get-Date
    if ($script:OrchServeLastRefresh -is [DateTime] -and
        $script:OrchServeLastRefresh -ne [DateTime]::MinValue -and
        ($now - $script:OrchServeLastRefresh).TotalSeconds -lt 5) {
        return [ordered]@{ ok = $true; action = 'refresh'; result = 'throttled' }
    }
    $started = if (Test-Path function:Start-OrchServeRefreshWorker) {
        Start-OrchServeRefreshWorker $Root
    } else {
        Start-OrchServeSingleRefreshProcess $Root
    }
    if ($started) {
        $script:OrchServeLastRefresh = Get-Date
        return [ordered]@{ ok = $true; action = 'refresh'; result = 'queued' }
    }
    $worker = $script:OrchServeRefreshWorker
    if ($null -ne $worker -and $null -ne $worker.Process) {
        try { if (-not $worker.Process.HasExited) { return [ordered]@{ ok = $true; action = 'refresh'; result = 'already-running' } } } catch { }
    }
    return [ordered]@{ ok = $false; action = 'refresh'; result = 'failed'; message = 'refresh worker could not be started' }
}

function Test-OrchServeCodexChatTarget {
    param([string] $Root, [string] $Name)
    if ($Name -eq 'grandplan') { return $false }
    if (-not (Test-Path function:Get-OrchCodexChatLookup)) { return $false }
    $lookup = Get-OrchCodexChatLookup -Root $Root -Name $Name
    if (-not [string]::IsNullOrWhiteSpace([string]$lookup.Error)) {
        Throw-Orch 3 ('chat action: Codex identity unavailable; refusing a generic control: ' + [string]$lookup.Error)
    }
    return ($null -ne $lookup.Row)
}

function Invoke-OrchServeChatSendCore {
    param($Body, [string] $Root, [string] $ClientSendId = '', [string] $PayloadHash = '',
        [string] $ServerMessageId = '', [string] $PromptDraft = '')
    $name = [string]$Body.name
    Assert-OrchThreadName $name | Out-Null
    $options = Get-OrchServeChatSendOptions -Body $Body -Root $Root
    $text = [string]$Body.text
    if ([string]::IsNullOrWhiteSpace($text) -and $options.Attachments.Count -eq 0) { Throw-Orch 3 'chat-send: text or an image is required' }
    if ($text.Length -gt 8000) { Throw-Orch 3 'chat-send: text is limited to 8000 characters' }
    # The Codex row owns a stable address and refuses unsupported controls before any
    # generic ThreadName/mail path can create a dead address or a Claude-shaped action.
    if (Test-OrchServeCodexChatTarget $Root $name) {
        if ($options.Attachments.Count -gt 0 -or -not [string]::IsNullOrWhiteSpace($options.ProfileId) -or $options.WorkerAuto -or $options.Workers.Count -gt 0) {
            Throw-Orch 3 'chat-send: image and orchestrator options are only available on grandplan'
        }
        $sent = Invoke-OrchChatAction -Action 'chat-send' -Body $Body -Root $Root `
            -ClientSendId $ClientSendId -ClientPayloadHash $PayloadHash -ServerMessageId $ServerMessageId
        return (New-OrchServeChatSendReceipt -Sent $sent -ClientSendId $ClientSendId -ServerMessageId $ServerMessageId)
    }
    $route = [string]$Body.route
    if ([string]::IsNullOrWhiteSpace($route)) { $route = 'auto' }
    $route = $route.ToLowerInvariant()
    if ($route -notin @('auto', 'deepseek', 'claude', 'codex', 'antigravity')) { Throw-Orch 3 'chat-send: route must be auto|deepseek|claude|codex|antigravity' }
    # Grand Orchestrator keeps the existing thread-turn behaviour. Every other chat is
    # addressed through its mailbox, with one user.say by actor=user-dashboard.
    if ($name -ne 'grandplan') {
        if ($options.Attachments.Count -gt 0 -or -not [string]::IsNullOrWhiteSpace($options.ProfileId) -or $options.WorkerAuto -or $options.Workers.Count -gt 0) {
            Throw-Orch 3 'chat-send: image and orchestrator options are only available on grandplan'
        }
        $sent = Send-OrchChatMail -Root $Root -Name $name -Text $text -ClientSendId $ClientSendId `
            -ClientPayloadHash $PayloadHash -ServerMessageId $ServerMessageId
        return (New-OrchServeChatSendReceipt -Sent $sent -ClientSendId $ClientSendId -ServerMessageId $ServerMessageId)
    }
    $sendArgs = @{
        Root = $Root; Name = $name; Text = $text; Route = $route; Actor = 'user-dashboard'
        ProfileId = $options.ProfileId; WorkerAuto = $options.WorkerAuto
        Workers = @($options.Workers); Attachments = @($options.Attachments)
    }
    if (-not [string]::IsNullOrWhiteSpace($ClientSendId)) {
        $sendArgs.ClientSendId = $ClientSendId
        $sendArgs.ClientPayloadHash = $PayloadHash
        $sendArgs.ServerMessageId = $ServerMessageId
    }
    if ($null -ne $Body.PSObject.Properties['promptDraftId'] -and -not [string]::IsNullOrWhiteSpace([string]$Body.promptDraftId)) {
        $sendArgs.PromptDraft = if (-not [string]::IsNullOrWhiteSpace($PromptDraft)) { $PromptDraft } else { Resolve-OrchPromptDraft -Root $Root -Id ([string]$Body.promptDraftId) -OriginalText $text }
    }
    $sent = Send-OrchThreadMessage @sendArgs
    $status = [string]$sent.status
    return [ordered]@{
        ok = [bool]$sent.ok; id = [string]$sent.id
        status = $status; note = [string]$sent.note; route = [string]$sent.route
        target = [string]$sent.target
        requestedProfile = Get-OrchServeChatReceiptValue $sent 'requestedProfile'
        effectiveProfile = Get-OrchServeChatReceiptValue $sent 'effectiveProfile'
        routingReason = Get-OrchServeChatReceiptValue $sent 'routingReason'
    }
}

function Invoke-OrchServeChatHandoff {
    param($Body, [string] $Root)
    $name = [string]$Body.name
    Assert-OrchThreadName $name | Out-Null
    if (Test-OrchServeCodexChatTarget $Root $name) {
        return (Invoke-OrchChatAction -Action 'chat-handoff' -Body $Body -Root $Root)
    }
    return (Request-OrchChatHandoff -Root $Root -Name $name)
}

function Invoke-OrchServeChatPause {
    param($Body, [string] $Root)
    $name = [string]$Body.name
    Assert-OrchThreadName $name | Out-Null
    if (Test-OrchServeCodexChatTarget $Root $name) {
        return (Invoke-OrchChatAction -Action 'chat-pause' -Body $Body -Root $Root)
    }
    return (Set-OrchChatPause -Root $Root -Name $name -Words ([string]$Body.words))
}

function Invoke-OrchServeChatResume {
    param($Body, [string] $Root)
    $name = [string]$Body.name
    Assert-OrchThreadName $name | Out-Null
    if (Test-OrchServeCodexChatTarget $Root $name) {
        return (Invoke-OrchChatAction -Action 'chat-resume' -Body $Body -Root $Root)
    }
    return (Clear-OrchChatPause -Root $Root -Name $name -Words ([string]$Body.words))
}

function Invoke-OrchServeAction {
    param([string] $Action, $Body, [string] $Root)
    # SAFETY 3: a fixed action list. Nothing here reads a command, path or script from
    # the request; unknown names are rejected before any store call.
    # SAFETY 4: no action starts the editor, kills a process or deletes a file.
    switch ([string]$Action) {
        'pause' { return (Invoke-OrchServePause $Root) }
        'resume' { return (Invoke-OrchServeResume $Root) }
        'dispatch' { return (Invoke-OrchServeDispatch $Body $Root) }
        # T18: the chat-reuse dispatcher. These are separate from the GrandPlan inbox.
        'dispatch-suggest' { return (Invoke-OrchServeDispatchSuggest $Body $Root) }
        'dispatch-send' { return (Invoke-OrchServeDispatchSend $Body $Root) }
        'retry' {
            if ([string]$Body.kind -ceq 'chat-job') {
                if (-not (Test-Path function:Invoke-OrchChatJobRetry)) {
                    . (Join-Path $PSScriptRoot 'OrchChatJobRetry.ps1')
                }
                return (Invoke-OrchChatJobRetry -Root $Root -Body $Body)
            }
            return (Invoke-OrchServeRetry $Body $Root)
        }
        'decide-answer' { return (Invoke-OrchServeDecideAnswer $Body $Root) }
        'chat-ask-answer' {
            if (-not (Test-Path function:Invoke-OrchServeChatAskAnswer)) { . (Join-Path $PSScriptRoot 'OrchServeChatAsk.ps1') }
            return (Invoke-OrchServeChatAskAnswer $Body $Root)
        }
        'chat-ask-close' {
            if (-not (Test-Path function:Invoke-OrchServeChatAskClose)) { . (Join-Path $PSScriptRoot 'OrchServeChatAsk.ps1') }
            return (Invoke-OrchServeChatAskClose $Body $Root)
        }
        'refresh' { return (Invoke-OrchServeRefresh $Root) }
        'queue-cancel' {
            if (-not (Test-Path function:Invoke-OrchServeQueueCancel)) { . (Join-Path $PSScriptRoot 'OrchServeQueueActions.ps1') }
            return (Invoke-OrchServeQueueCancel $Body $Root)
        }
        'queue-clear-old' {
            if (-not (Test-Path function:Invoke-OrchServeQueueClearOld)) { . (Join-Path $PSScriptRoot 'OrchServeQueueActions.ps1') }
            return (Invoke-OrchServeQueueClearOld $Body $Root)
        }
        'chat-send' { return (Invoke-OrchServeChatSend $Body $Root) }
        'chat-handoff' { return (Invoke-OrchServeChatHandoff $Body $Root) }
        'chat-pause' { return (Invoke-OrchServeChatPause $Body $Root) }
        'chat-resume' { return (Invoke-OrchServeChatResume $Body $Root) }
        'control-run-city-layout' {
            if (-not (Test-Path function:Invoke-OrchServeControlCityLayout)) { . (Join-Path $PSScriptRoot 'OrchServeControlActions.ps1') }
            return (Invoke-OrchServeControlCityLayout $Body $Root)
        }
        'control-queue-world' {
            if (-not (Test-Path function:Invoke-OrchServeControlQueueWorld)) { . (Join-Path $PSScriptRoot 'OrchServeControlActions.ps1') }
            return (Invoke-OrchServeControlQueueWorld $Body $Root)
        }
        'control-send-seed-digest' {
            if (-not (Test-Path function:Invoke-OrchServeControlSendDigest)) { . (Join-Path $PSScriptRoot 'OrchServeControlActions.ps1') }
            return (Invoke-OrchServeControlSendDigest $Body $Root)
        }
        'control-run-sim' {
            if (-not (Test-Path function:Invoke-OrchServeControlRunSim)) { . (Join-Path $PSScriptRoot 'OrchControlSims.ps1') }
            return (Invoke-OrchServeControlRunSim $Body $Root)
        }
        'control-send-digest' {
            if (-not (Test-Path function:Invoke-OrchServeControlSendDigestUnified)) { . (Join-Path $PSScriptRoot 'OrchControlDigest.ps1') }
            return (Invoke-OrchServeControlSendDigestUnified $Body $Root)
        }
        default { Throw-Orch 3 "unknown action '$Action'" }
    }
}
