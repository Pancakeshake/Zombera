# OrchChatJobRetry.ps1 - read-only failed leaf eligibility and idempotent retry dispatch.
# Retry always rebuilds the task from the original server row and current worker policy.

if (-not (Test-Path function:Read-OrchThreadMessagesTail)) {
    . (Join-Path $PSScriptRoot 'OrchThreads.ps1')
}
if (-not (Test-Path function:Test-OrchThreadRunDirOwned)) {
    . (Join-Path $PSScriptRoot 'OrchThreadsCollect.ps1')
}

function Test-OrchChatRetrySafePath {
    param([string] $Root, [string] $Path)
    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
    try {
        $rootFull = [IO.Path]::GetFullPath($Root)
        $volumeRoot = [IO.Path]::GetPathRoot($rootFull)
        if (-not [string]::IsNullOrWhiteSpace($volumeRoot) -and
            $rootFull.TrimEnd('\').Equals($volumeRoot.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) { $rootFull = $volumeRoot }
        else { $rootFull = $rootFull.TrimEnd('\') }
        $full = [IO.Path]::GetFullPath($Path)
    } catch { return $false }
    # Refuse a repository root whose parent chain traverses a junction/symlink.
    $ancestor = $rootFull
    while ($true) {
        try { if (([IO.File]::GetAttributes($ancestor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } }
        catch { return $false }
        $parent = [IO.Directory]::GetParent($ancestor)
        if ($null -eq $parent) { break }
        $next = $parent.FullName
        if ($next.Equals($ancestor, [StringComparison]::OrdinalIgnoreCase)) { break }
        $ancestor = $next
    }
    if (-not ($full.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase))) { return $false }
    $cursor = $rootFull
    try { if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } } catch { return $false }
    if ($full.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase)) { return $true }
    foreach ($part in @($full.Substring($rootFull.Length).TrimStart('\').Split('\'))) {
        if ([string]::IsNullOrWhiteSpace($part)) { continue }
        $cursor = Join-Path $cursor $part
        if (-not [IO.File]::Exists($cursor) -and -not [IO.Directory]::Exists($cursor)) { return $false }
        try { if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } } catch { return $false }
    }
    return $true
}

function Get-OrchChatRetryRows {
    param([string] $Root, [string] $Name)
    try { return @(Read-OrchThreadMessagesTail -Root $Root -Name $Name -Last 2000 -MaxBytes 1048576) }
    catch { return @() }
}

function Get-OrchChatRetryAttemptRows {
    param([string] $Root, [string] $Name, [string] $MessageId)
    $found = [pscustomobject]@{ user=$null; failure=$null; retryId='' }
    foreach ($row in @(Get-OrchChatRetryRows $Root $Name)) {
        if ([string]$row.id -ceq $MessageId -and [string]$row.role -ceq 'worker' -and [string]$row.from -ceq 'grandplan') { $found.user=$row }
        if ([string]$row.sourceId -ceq ('run-failed:' + $MessageId) -and [string]$row.from -ceq 'system') { $found.failure=$row }
        if ([string]$row.retryOf -ceq $MessageId -and [string]$row.role -ceq 'worker') { $found.retryId=[string]$row.id }
    }
    return $found
}

function Test-OrchChatRetryParentLineage {
    param([string] $Root, $User)
    if ([string]::IsNullOrWhiteSpace([string]$User.parentMessageId) -or [string]::IsNullOrWhiteSpace([string]$User.parentClientSendId)) {
        return 'job has no trusted original-send lineage'
    }
    if (-not (Test-Path function:Read-OrchChatSendNonce)) { . (Join-Path $PSScriptRoot 'OrchChatSendNonces.ps1') }
    try { $nonce=Read-OrchChatSendNonce -Root $Root -ClientSendId ([string]$User.parentClientSendId) } catch { $nonce=$null }
    if ($null -eq $nonce -or [string]$nonce.name -cne 'grandplan' -or [string]$nonce.messageId -cne [string]$User.parentMessageId) {
        return 'original-send nonce does not match the server lineage'
    }
    foreach ($row in @(Get-OrchChatRetryRows $Root 'grandplan')) {
        if ([string]$row.id -ceq [string]$User.parentMessageId -and [string]$row.from -ceq 'user' -and
            [string]$row.clientSendId -ceq [string]$User.parentClientSendId) { return '' }
    }
    return 'original user row is not verifiable in the chat store'
}

function Get-OrchChatRetryAllowedLabRoot {
    param([string] $Root)
    if ((Test-Path function:Test-OrchUnderTestState) -and (Test-OrchUnderTestState $Root)) {
        return (Join-Path $Root 'threads-labs')
    }
    return 'A:\ZomberaTemp'
}

function Test-OrchChatRetryEvidencePaths {
    param([string] $Root, [string] $Name, [string] $MessageId, $Evidence)
    $lab=[string]$Evidence.lab; $runDir=[string]$Evidence.runDir
    $taskFile=[string]$Evidence.taskFile; $stdoutPath=[string]$Evidence.stdoutPath
    if ([string]::IsNullOrWhiteSpace($lab) -or [string]::IsNullOrWhiteSpace($runDir) -or [string]::IsNullOrWhiteSpace($taskFile)) { return $false }
    $threadDir=Get-OrchThreadDir $Root $Name
    if (-not (Test-OrchChatRetrySafePath -Root (Get-OrchChatRetryAllowedLabRoot $Root) -Path $lab)) { return $false }
    if (-not (Test-OrchChatRetrySafePath -Root $lab -Path $runDir) -or -not (Test-OrchThreadRunDirOwned $runDir $lab)) { return $false }
    if (-not (Test-OrchChatRetrySafePath -Root $threadDir -Path $taskFile)) { return $false }
    if (-not (Test-OrchChatRetrySafePath -Root $threadDir -Path $stdoutPath)) { return $false }
    if ([IO.Path]::GetFileName($stdoutPath) -cne ('.run-' + $MessageId + '.out.txt')) { return $false }
    $pendingFiles = @([IO.Directory]::GetFiles($threadDir, '.pending-*.json'))
    return ($pendingFiles.Count -eq 0)
}

function Read-OrchChatRetryRunRecord {
    param([string] $RunDir)
    $path=Join-Path $RunDir 'run.json'
    if (-not (Test-OrchChatRetrySafePath -Root $RunDir -Path $path)) { return $null }
    $fs=$null; $reader=$null
    try {
        $fs=[IO.File]::Open($path,[IO.FileMode]::Open,[IO.FileAccess]::Read,([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($fs.Length -gt 65536) { return $null }
        $reader=New-Object IO.StreamReader($fs,[Text.Encoding]::UTF8,$true)
        return (ConvertFrom-Json -InputObject $reader.ReadToEnd() -ErrorAction Stop)
    } catch { return $null } finally {
        if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $fs) { $fs.Dispose() }
    }
}

function Test-OrchChatRetryTerminalRun {
    param($Record, $Evidence)
    if ($null -eq $Evidence) { return $false }
    $record = $Record
    if ([string]$Evidence.evidenceSource -ceq 'validated-bridge-stdout') {
        $record = [pscustomobject]@{
            provider=[string]$Evidence.provider; runDir=[string]$Evidence.runDir
            okValid=[bool]$Evidence.okValid; ok=[bool]$Evidence.ok
            hasExitCode=[bool]$Evidence.hasExitCode; exitCode=$Evidence.exitCode
            timedOut=[bool]$Evidence.timedOut; startHung=[bool]$Evidence.startHung; emptyRun=[bool]$Evidence.emptyRun
        }
    }
    if ($null -eq $record -or $null -eq $record.PSObject.Properties['runDir']) { return $false }
    try {
        if ([string]$Record.provider -cne [string]$Evidence.provider -or
            -not [IO.Path]::GetFullPath([string]$Record.runDir).Equals([IO.Path]::GetFullPath([string]$Evidence.runDir),[StringComparison]::OrdinalIgnoreCase)) { return $false }
    } catch { return $false }
    $exit=0; $hasExit=$false; $okValid=$false; $ok=$false
    if ($null -ne $record.PSObject.Properties['hasExitCode']) { $hasExit=[bool]$record.hasExitCode }
    elseif ($null -ne $record.PSObject.Properties['exitCode']) { $hasExit=[int]::TryParse([string]$record.exitCode,[ref]$exit) }
    if ($hasExit -and $null -ne $record.PSObject.Properties['exitCode']) { $exit=[int]$record.exitCode }
    if ($null -ne $record.PSObject.Properties['okValid']) { $okValid=[bool]$record.okValid }
    elseif ($null -ne $record.PSObject.Properties['ok']) { $okValid=($record.ok -is [bool]) }
    if ($okValid) { $ok=[bool]$record.ok }
    $failed=($okValid -and -not $ok) -or ($hasExit -and $exit -ne 0) -or [bool]$record.timedOut -or [bool]$record.startHung -or [bool]$record.emptyRun
    return ($failed -and -not [bool]$Evidence.processAlive)
}

function Resolve-OrchChatRetryImages {
    param([string] $Root, $User)
    $ids=@($User.media | ForEach-Object { [string]$_.id } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($ids.Count -eq 0) { return [pscustomobject]@{ ok=$true; attachments=@() } }
    if (-not (Test-Path function:Resolve-OrchChatUploadIds)) { . (Join-Path $PSScriptRoot 'OrchChatUploads.ps1') }
    try { return [pscustomobject]@{ ok=$true; attachments=@(Resolve-OrchChatUploadIds -Root $Root -Ids $ids) } }
    catch { return [pscustomobject]@{ ok=$false; attachments=@() } }
}

function Get-OrchChatRetryEligibility {
    param([string] $Root, [string] $Name, [string] $MessageId)
    $job=[ordered]@{ name=$Name; messageId=$MessageId; parentMessageId=''; parentClientSendId=''; workerId=''; status=''; currentAttemptId='' }
    $result=[ordered]@{ eligible=$false; reason='job is not a verified failed worker leaf'; job=$job }
    $parsed=[guid]::Empty
    if ($Name -notmatch '^[a-z0-9][a-z0-9-]{0,39}$' -or $Name -eq 'grandplan' -or
        -not [guid]::TryParseExact($MessageId,'D',[ref]$parsed) -or $parsed -eq [guid]::Empty) {
        $result.reason='only a named worker chat job can be retried'; return [pscustomobject]$result
    }
    $found=Get-OrchChatRetryAttemptRows -Root $Root -Name $Name -MessageId $MessageId
    if ($found.retryId) { $job.currentAttemptId=$found.retryId; $job.status='already-retried'; $result.reason='this failed job already has a retry attempt'; return [pscustomobject]$result }
    if ($null -eq $found.user) { $result.reason='original worker job is missing or not a worker leaf'; return [pscustomobject]$result }
    $user=$found.user; $e=$null
    $job.parentMessageId=[string]$user.parentMessageId; $job.parentClientSendId=[string]$user.parentClientSendId
    $job.workerId=[string]$user.workerId; $job.status=[string]$user.status
    $lineageError=Test-OrchChatRetryParentLineage -Root $Root -User $user
    if ($lineageError) { $result.reason=$lineageError; return [pscustomobject]$result }
    if ($null -ne $found.failure) { $e=$found.failure.retryEvidence }
    if ($null -eq $e) { $result.reason='failure lacks verified terminal run evidence'; return [pscustomobject]$result }
    if ([string]$e.messageId -cne $MessageId -or [string]$e.name -cne $Name -or
        [string]$e.provider -notin @('codex','deepseek','antigravity') -or [string]$e.workerId -cne [string]$user.workerId) {
        $result.reason='failed run is not linked to this worker attempt'; return [pscustomobject]$result
    }
    if (-not (Test-OrchChatRetryEvidencePaths -Root $Root -Name $Name -MessageId $MessageId -Evidence $e)) {
        $result.reason='failed run or task is missing, active, outside its owner, or unsafe'; return [pscustomobject]$result
    }
    $run = $null
    if ([string]$e.evidenceSource -cne 'validated-bridge-stdout') {
        $run=Read-OrchChatRetryRunRecord -RunDir ([string]$e.runDir)
    }
    if (-not (Test-OrchChatRetryTerminalRun -Record $run -Evidence $e)) { $result.reason='run is not an explicit verified terminal failure'; return [pscustomobject]$result }
    $images=Resolve-OrchChatRetryImages -Root $Root -User $user
    if (-not $images.ok) { $result.reason='original worker images are no longer valid'; return [pscustomobject]$result }
    $result.eligible=$true; $result.reason='verified failed worker leaf'; $job.text=[string]$user.text
    $job.retryOf=$MessageId; $job.provider=[string]$e.provider; $job.lab=[string]$e.lab
    $job.attachments=@($images.attachments)
    return [pscustomobject]$result
}

function Get-OrchChatRetryPayloadHash {
    param([string] $Name, [string] $MessageId)
    $json = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$Name; messageId=$MessageId }) -Compress
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($json)))).Replace('-','').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Enter-OrchChatJobRetryMutex {
    param([string] $Name, [string] $MessageId)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $key = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Name.ToLowerInvariant() + ':' + $MessageId)))).Replace('-','').Substring(0,32) }
    finally { $sha.Dispose() }
    # Global\ so separate Windows sessions cannot create distinct retry-job ids for one
    # failed leaf. The key is the existing name:messageId identity; there is no Local fallback.
    $mutex = New-Object Threading.Mutex($false, ('Global\OrchChatJobRetry-' + $key))
    try {
        try { $locked = $mutex.WaitOne([TimeSpan]::FromSeconds(15)) } catch [Threading.AbandonedMutexException] { $locked = $true }
        if (-not $locked) { throw 'retry: another retry request is checking this job' }
        return $mutex
    } catch { $mutex.Dispose(); throw }
}

function Exit-OrchChatJobRetryMutex {
    param($Mutex)
    if ($null -eq $Mutex) { return }
    try { $Mutex.ReleaseMutex() } catch { }
    $Mutex.Dispose()
}

function Invoke-OrchChatJobRetry {
    param([string] $Root, $Body)
    $name = [string]$Body.name; $messageId = [string]$Body.messageId; $attemptId = [string]$Body.clientSendId
    if (-not (Test-Path function:ConvertTo-OrchChatSendNonceId)) { . (Join-Path $PSScriptRoot 'OrchChatSendNonces.ps1') }
    if (-not (Test-Path function:Start-OrchThreadWorkerTurn)) { . (Join-Path $PSScriptRoot 'OrchWorkerRouting.ps1') }
    if (-not (Test-Path function:Get-OrchMode)) { . (Join-Path $PSScriptRoot 'OrchMode.ps1') }
    if (-not (Test-Path function:Get-OrchReadState)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
    $attemptId = ConvertTo-OrchChatSendNonceId $attemptId
    if ([string]$Body.kind -cne 'chat-job' -or [string]$Body.action -cne 'retry') { Throw-Orch 3 'retry: unsupported retry request' }
    $hash = Get-OrchChatRetryPayloadHash $name $messageId
    $execute = {
        param($serverMessageId, $clientSendId, $payloadHash)
        $mutex = Enter-OrchChatJobRetryMutex -Name $name -MessageId $messageId
        try {
        $eligibility = Get-OrchChatRetryEligibility -Root $Root -Name $name -MessageId $messageId
        if (-not [bool]$eligibility.eligible) {
            return [ordered]@{ ok=$false; action='retry'; kind='chat-job'; clientSendId=$clientSendId; id=$serverMessageId; retryOf=$messageId; status='refused'; reason=[string]$eligibility.reason }
        }
        $mode = Get-OrchMode $Root
        if ($mode -in @('claude','shadow')) {
            return [ordered]@{ ok=$false; action='retry'; kind='chat-job'; clientSendId=$clientSendId; id=$serverMessageId; retryOf=$messageId; status='refused'; reason=('mode blocks retries: ' + $mode) }
        }
        $state = (Get-OrchReadState $Root).State
        if (Test-OrchHoldSet $state 'bridge-launch') {
            return [ordered]@{ ok=$false; action='retry'; kind='chat-job'; clientSendId=$clientSendId; id=$serverMessageId; retryOf=$messageId; status='refused'; reason='bridge-launch hold is active' }
        }
        $cfg = Read-OrchProfileConfig $Root
        $rows = @(Get-OrchChatRetryRows $Root $name)
        foreach ($row in $rows) {
            if ([string]$row.retryOf -ceq $messageId) { return [ordered]@{ ok=$false; action='retry'; kind='chat-job'; clientSendId=$clientSendId; id=$serverMessageId; retryOf=$messageId; status='refused'; reason='job already has a retry attempt' } }
        }
        $sent = Start-OrchThreadWorkerTurn -Root $Root -Name $name -Text ([string]$eligibility.job.text) -MessageId $serverMessageId `
            -WorkerId ([string]$eligibility.job.workerId) -WorkerAuto ([bool]$cfg.workerAuto) -Workers @($cfg.workers) `
            -Attachments @($eligibility.job.attachments) -RequestedProfile ([string]$eligibility.job.workerId) `
            -RoutingReason 'Retry of verified failed worker job' -ParentMessageId ([string]$eligibility.job.parentMessageId) `
            -ParentClientSendId ([string]$eligibility.job.parentClientSendId) -RetryOf $messageId -RetryClientSendId $clientSendId
        $status = [string]$sent.status
        if ($status -eq 'sent') { $status = 'queued' }
        return [ordered]@{ ok=[bool]$sent.ok; action='retry'; kind='chat-job'; clientSendId=$clientSendId; id=$serverMessageId; retryOf=$messageId; status=$status; reason=[string]$sent.note }
        } finally { Exit-OrchChatJobRetryMutex $mutex }
    }
    # Synchronous callback: keep the defining scope instead of GetNewClosure(). A closure
    # captures variables but not function-local helpers that ServeActions dot-sourced into
    # its function scope, so a cold HTTP retry failed before reaching the eligibility gate.
    return (Invoke-OrchChatSendIdempotent -Root $Root -ClientSendId $attemptId -PayloadHash $hash -Name $name -Execute $execute)
}
