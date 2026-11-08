# OrchThreadsCollect.ps1 - collect finished bridge runs exactly once.
# Windows PowerShell 5.1 only. Never blocks a request on a live run.

if (-not (Get-Command Test-OrchChatRecordedProcess -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchChatOps.ps1') }
if (-not (Get-Command Get-OrchThreadMissingOutcome -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchThreadRecovery.ps1') }
if (-not (Get-Command Get-OrchDispatchJobStatus -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchDispatchJournal.ps1') }

function Get-OrchThreadRunRecord {
    param([string] $StdoutPath)
    if ([string]::IsNullOrWhiteSpace($StdoutPath) -or -not [IO.File]::Exists($StdoutPath)) { return $null }
    $fs = $null; $reader = $null; $lines = @()
    try {
        $fs = [IO.File]::Open($StdoutPath, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $reader = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8, $true)
        while ($true) {
            $line = $reader.ReadLine()
            if ($null -eq $line) { break }
            if ($line.Trim().StartsWith('{')) { $lines += $line }
        }
    } catch { return $null } finally {
        if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $fs) { $fs.Dispose() }
    }
    if ($lines.Count -eq 0) { return $null }
    try { return (ConvertFrom-Json -InputObject $lines[$lines.Count - 1] -ErrorAction Stop) } catch { return $null }
}

function Get-OrchThreadReplyFromText {
    param([string] $Text)
    $t = [string]$Text
    if ([string]::IsNullOrWhiteSpace($t)) { return '' }
    $m = [regex]::Match($t, '(?ims)^\s*REPLY:\s*(.+)$')
    if ($m.Success) { $t = $m.Groups[1].Value.Trim() }
    # A trailing actions block is not part of the visible reply.
    $starts = @([regex]::Matches($t, '\{\s*"actions"\s*:'))
    if ($starts.Count -gt 0) { $t = $t.Substring(0, $starts[$starts.Count - 1].Index).Trim() }
    if ($t.Length -gt $script:OrchThreadReplyMax) { $t = $t.Substring(0, $script:OrchThreadReplyMax) }
    return $t
}

function Find-OrchThreadNewRunDir {
    param([string] $Lab, [string] $StartedUtc)
    if ([string]::IsNullOrWhiteSpace($Lab)) { return '' }
    $root = Join-Path $Lab 'artifacts\agent-bridge'
    if (-not [IO.Directory]::Exists($root)) { return '' }
    $start = [DateTime]::MinValue
    try {
        if (-not [string]::IsNullOrWhiteSpace($StartedUtc)) {
            $start = [DateTime]::Parse($StartedUtc, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime().AddSeconds(-120)
        }
    } catch { $start = [DateTime]::MinValue }
    $best = ''
    $bestTime = [DateTime]::MinValue
    foreach ($d in @([IO.Directory]::GetDirectories($root))) {
        try { $when = ([IO.DirectoryInfo]$d).LastWriteTimeUtc } catch { continue }
        if ($start -ne [DateTime]::MinValue -and $when -lt $start) { continue }
        if ($when -gt $bestTime) { $bestTime = $when; $best = $d }
    }
    return $best
}

function Test-OrchThreadRunDirOwned {
    param([string] $RunDir, [string] $Lab)
    if ([string]::IsNullOrWhiteSpace($RunDir) -or [string]::IsNullOrWhiteSpace($Lab)) { return $false }
    try {
        $run = [IO.Path]::GetFullPath($RunDir).TrimEnd('\')
        $labPath = [IO.Path]::GetFullPath($Lab).TrimEnd('\')
        return ($run.Equals($labPath, [StringComparison]::OrdinalIgnoreCase) -or
            $run.StartsWith($labPath + '\', [StringComparison]::OrdinalIgnoreCase))
    } catch { return $false }
}

function Test-OrchThreadRetrySafePath {
    param([string] $Root, [string] $Path)
    try {
        $rootFull=[IO.Path]::GetFullPath($Root).TrimEnd('\'); $full=[IO.Path]::GetFullPath($Path)
        if (-not $full.StartsWith($rootFull+'\',[StringComparison]::OrdinalIgnoreCase)) { return $false }
        $cursor=$rootFull
        foreach($part in @($full.Substring($rootFull.Length).TrimStart('\').Split('\'))){
            if ([string]::IsNullOrWhiteSpace($part)) { continue }
            $cursor=Join-Path $cursor $part
            if (-not [IO.File]::Exists($cursor) -and -not [IO.Directory]::Exists($cursor)) { return $false }
            if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
        }
        return $true
    } catch { return $false }
}

function New-OrchThreadRetryFailureEvidence {
    param([string] $Root, $Pending, [string] $RunDir, [string] $Provider, $Record)
    if ([string]$Pending.role -cne 'worker' -or [string]$Provider -notin @('codex','deepseek') -or
        [string]$Pending.workerId -notin @('local','luna','sol','deepseek') -or
        [string]::IsNullOrWhiteSpace([string]$Pending.parentMessageId) -or
        [string]::IsNullOrWhiteSpace([string]$Pending.parentClientSendId)) { return $null }
    $lab = [string]$Pending.lab; $taskFile = [string]$Pending.taskFile
    $threadDir = Get-OrchThreadDir $Root ([string]$Pending.name)
    $stdoutPath = [string]$Pending.stdoutPath
    $allowedLabRoot = 'A:\ZomberaTemp'
    if (Get-Command Test-OrchUnderTestState -ErrorAction SilentlyContinue) {
        if (Test-OrchUnderTestState $Root) { $allowedLabRoot = Join-Path $Root 'threads-labs' }
    }
    if (-not (Test-OrchThreadRunDirOwned $RunDir $lab) -or
        -not (Test-OrchThreadRetrySafePath -Root $allowedLabRoot -Path $lab) -or
        -not (Test-OrchThreadRetrySafePath -Root $lab -Path $RunDir) -or
        -not (Test-OrchThreadRetrySafePath -Root $threadDir -Path $taskFile) -or
        -not (Test-OrchThreadRetrySafePath -Root $threadDir -Path $stdoutPath) -or
        [IO.Path]::GetFileName($stdoutPath) -cne ('.run-' + [string]$Pending.messageId + '.out.txt')) { return $null }
    $recordedRunDir = [string]$Pending.runDir
    if (-not [string]::IsNullOrWhiteSpace($recordedRunDir) -and
        -not [IO.Path]::GetFullPath($recordedRunDir).Equals([IO.Path]::GetFullPath($RunDir),[StringComparison]::OrdinalIgnoreCase)) { return $null }
    if ($null -eq $Record) { return $null }
    $run = $Record
    $matches = $false
    try {
        $recordProvider = $run.PSObject.Properties['provider']
        $providerMatches = ($null -eq $recordProvider -and $Provider -eq 'deepseek') -or
            ($null -ne $recordProvider -and [string]$recordProvider.Value -ceq $Provider)
        $matches = ($null -ne $run -and $providerMatches -and
            [IO.Path]::GetFullPath([string]$run.runDir).Equals([IO.Path]::GetFullPath($RunDir),[StringComparison]::OrdinalIgnoreCase))
    }
    catch { $matches = $false }
    if (-not $matches) { return $null }
    $exit = 0; $hasExit = ($null -ne $run.PSObject.Properties['exitCode'] -and [int]::TryParse([string]$run.exitCode,[ref]$exit))
    $okProp = $run.PSObject.Properties['ok']
    $okValid = ($null -ne $okProp -and $okProp.Value -is [bool])
    $failed = ($okValid -and -not [bool]$run.ok) -or ($hasExit -and $exit -ne 0) -or
        [bool]$run.timedOut -or [bool]$run.startHung -or [bool]$run.emptyRun
    if (-not $failed) { return $null }
    return [ordered]@{
        name=[string]$Pending.name; messageId=[string]$Pending.messageId; provider=$Provider
        workerId=[string]$Pending.workerId; lab=[IO.Path]::GetFullPath($lab)
        runDir=[IO.Path]::GetFullPath($RunDir); taskFile=[IO.Path]::GetFullPath($taskFile)
        stdoutPath=[IO.Path]::GetFullPath($stdoutPath)
        parentMessageId=[string]$Pending.parentMessageId; parentClientSendId=[string]$Pending.parentClientSendId
        processAlive=$false; terminal='failed'; evidenceSource='validated-bridge-stdout'
        hasExitCode=$hasExit; exitCode=$exit; okValid=$okValid; ok=([bool]$run.ok)
        timedOut=([bool]$run.timedOut); startHung=([bool]$run.startHung); emptyRun=([bool]$run.emptyRun)
    }
}

# A bridge record is success only with an explicit successful exit and no failure flags.
# A partial/failed/timeout/guard result never becomes an assistant reply or an action run.
function Test-OrchThreadBridgeResult {
    param($Record, [string] $Provider)
    if ($null -eq $Record) { return [pscustomobject]@{ ok = $false; reason = 'no bridge result record' } }
    $get = {
        param($Name)
        if ($null -ne $Record.PSObject.Properties[$Name]) { return $Record.$Name }
        return $null
    }
    if ($null -ne (& $get 'ok') -and -not [bool](& $get 'ok')) { return [pscustomobject]@{ ok = $false; reason = 'bridge reported ok=false' } }
    if ($Provider -eq 'codex') {
        # Codex must assert success explicitly: missing ok/exitCode is not success.
        if ($null -eq (& $get 'ok') -or -not [bool](& $get 'ok')) { return [pscustomobject]@{ ok = $false; reason = 'codex result has no ok=true' } }
        $codexExit = 0
        if ($null -eq (& $get 'exitCode') -or -not [int]::TryParse([string](& $get 'exitCode'), [ref]$codexExit) -or $codexExit -ne 0) {
            return [pscustomobject]@{ ok = $false; reason = 'codex result has no valid exitCode=0' }
        }
    }
    if ($null -ne (& $get 'exitCode')) {
        $exit = 0
        if (-not [int]::TryParse([string](& $get 'exitCode'), [ref]$exit) -or $exit -ne 0) {
            return [pscustomobject]@{ ok = $false; reason = ('bridge exit=' + [string](& $get 'exitCode')) }
        }
    }
    foreach ($flag in @('timedOut', 'startHung', 'emptyRun')) {
        if ([bool](& $get $flag)) { return [pscustomobject]@{ ok = $false; reason = ('bridge ' + $flag) } }
    }
    foreach ($guardName in @('slotGuard', 'liveGuard')) {
        $guard = & $get $guardName
        if ($null -ne $guard -and $null -ne $guard.PSObject.Properties['tripped'] -and [bool]$guard.tripped) {
            return [pscustomobject]@{ ok = $false; reason = ($guardName + ' tripped') }
        }
    }
    $errors = @(& $get 'errors')
    foreach ($err in $errors) {
        $text = [string]$err
        if ($text -match '(?i)dead start|timed out|turn still open|failed turn|live guard|slot rules|empty run') {
            return [pscustomobject]@{ ok = $false; reason = $text }
        }
    }
    return [pscustomobject]@{ ok = $true; reason = '' }
}

function Get-OrchThreadRunFinal {
    param($Pending, $Record, [string] $RunDir)
    $lab = [string]$Pending.lab
    $max = 20000
    if (-not [string]::IsNullOrWhiteSpace($RunDir) -and (Test-OrchThreadRunDirOwned $RunDir $lab)) {
        $finalPath = Join-Path $RunDir 'final.txt'
        if ([IO.File]::Exists($finalPath)) {
            try {
                $text = [IO.File]::ReadAllText($finalPath, [Text.Encoding]::UTF8)
                if ($text.Length -gt $max) { $text = $text.Substring(0, $max) }
                if (-not [string]::IsNullOrWhiteSpace($text)) { return [pscustomobject]@{ text = $text; source = 'final.txt' } }
            } catch { }
        }
    }
    if ($null -ne $Record -and $null -ne $Record.PSObject.Properties['final']) {
        $text = [string]$Record.final
        if ($text.Length -gt $max) { $text = $text.Substring(0, $max) }
        if (-not [string]::IsNullOrWhiteSpace($text)) { return [pscustomobject]@{ text = $text; source = 'record' } }
    }
    if ($null -ne $Pending.PSObject.Properties['final']) {
        $text = [string]$Pending.final
        if ($text.Length -gt $max) { $text = $text.Substring(0, $max) }
        if (-not [string]::IsNullOrWhiteSpace($text)) { return [pscustomobject]@{ text = $text; source = 'pending' } }
    }
    return [pscustomobject]@{ text = ''; source = '' }
}

# Collect every finished provider turn once. Never blocks on a live run.
function Collect-OrchThreadRuns {
    param([string] $Root, [string] $Name = '')
    $summary = [ordered]@{ collected = 0; pending = 0; failed = 0; unknown = 0; interrupted = 0; notStarted = 0; threads = @() }
    $processTableLoaded = $false
    $processTable = @()
    $processTableBound = $false
    foreach ($file in @(Get-OrchThreadPendingFiles -Root $Root -Name $Name)) {
        $leaf = [IO.Path]::GetFileName($file)
        $idFromFile = ''
        if ($leaf -match '^\.pending-(.+)\.json$') { $idFromFile = [string]$Matches[1] }
        $threadFromFile = [IO.Path]::GetFileName([IO.Path]::GetDirectoryName($file))
        if (-not (Test-OrchThreadPendingFileSafe -Root $Root -Path $file)) {
            # Never write an outcome row through the unsafe path itself; that could follow
            # the same link. The record is left untouched and no launch is inferred.
            $safeThreadDir = Test-OrchDispatchSafePath $Root ([IO.Path]::GetDirectoryName($file))
            if ($safeThreadDir) {
                Add-OrchThreadOutcomeRow -Root $Root -Name $threadFromFile -State 'unknown' -MessageId $idFromFile `
                    -Reason 'the pending record path is unsafe; it was left untouched and will not be replayed'
            }
            $summary.unknown++
            continue
        }
        $pending = Read-OrchThreadPending $file
        if ($null -eq $pending) {
            # Malformed/truncated evidence stays in place. Deleting it would erase the only
            # proof that a launch may have happened; no new dispatch is allowed from it.
            Add-OrchThreadOutcomeRow -Root $Root -Name $threadFromFile -State 'unknown' -MessageId $idFromFile `
                -Reason 'the pending record is unreadable; no new launch will run'
            $summary.unknown++
            continue
        }
        $thread = [string]$pending.name
        if ([string]::IsNullOrWhiteSpace($thread)) { $thread = $threadFromFile }
        $procId = 0
        if ($null -ne $pending.PSObject.Properties['pid']) { $null = [int]::TryParse([string]$pending.pid, [ref]$procId) }
        $lower = ''
        if ($null -ne $pending.PSObject.Properties['startedLowerBoundUtc']) { $lower = [string]$pending.startedLowerBoundUtc }
        $marker = ''
        if ($null -ne $pending.PSObject.Properties['processMarker']) { $marker = [string]$pending.processMarker }
        $creation = ''
        if ($null -ne $pending.PSObject.Properties['processCreationUtc']) { $creation = [string]$pending.processCreationUtc }
        $startTicks = ''
        if ($null -ne $pending.PSObject.Properties['processStartTicks']) { $startTicks = [string]$pending.processStartTicks }
        $expectedPath = ''
        if ($null -ne $pending.PSObject.Properties['processExpectedPath']) { $expectedPath = [string]$pending.processExpectedPath }
        $verified = $false
        if ($procId -gt 0 -and (Get-Command Test-OrchChatRecordedProcess -ErrorAction SilentlyContinue)) {
            if (-not $processTableLoaded) {
                $processTable = @(Get-OrchChatOpsProcessTable -Root $Root)
                $processTableBound = $true
                if (-not (Test-OrchUnderTestState $Root)) { $processTableBound = ($processTable.Count -gt 0) }
                $processTableLoaded = $true
            }
            try {
                $identity = Test-OrchChatRecordedProcess -ProcId $procId -StartedLowerUtc $lower -ProcessCreationUtc $creation `
                    -ProcessStartTicks $startTicks -ExpectedPath $expectedPath -Marker $marker -ProcessTable $processTable -TableBound $processTableBound
                $verified = [bool]$identity.verified
            } catch { $verified = $false }
        }
        $record = Get-OrchThreadRunRecord ([string]$pending.stdoutPath)
        $runDir = ''
        if ($null -ne $record -and $null -ne $record.PSObject.Properties['runDir']) { $runDir = [string]$record.runDir }
        $pendingRunDir = ''
        if ($null -ne $pending.PSObject.Properties['runDir']) { $pendingRunDir = [string]$pending.runDir }
        if ([string]::IsNullOrWhiteSpace($runDir) -and -not [string]::IsNullOrWhiteSpace($pendingRunDir)) { $runDir = $pendingRunDir }
        # Do not infer the newest run folder while the launcher is verified alive: it may
        # still be the previous turn and its final would be collected twice.
        if ($null -eq $record -and $verified -and [string]::IsNullOrWhiteSpace($pendingRunDir)) {
            $summary.pending++
            continue
        }
        $provider = ''
        if ($null -ne $record -and $null -ne $record.PSObject.Properties['provider']) { $provider = ([string]$record.provider).ToLowerInvariant() }
        if ([string]::IsNullOrWhiteSpace($provider) -and $null -ne $pending.PSObject.Properties['provider']) { $provider = ([string]$pending.provider).ToLowerInvariant() }
        if ([string]::IsNullOrWhiteSpace($provider) -and $null -ne $pending.PSObject.Properties['route']) { $provider = ([string]$pending.route).ToLowerInvariant() }
        if ($provider -notin @('deepseek', 'claude', 'codex')) { $provider = 'deepseek' }
        # Terminal evidence only: native run.json or a completed summary with exit 0.
        # A nonempty final.txt alone is never fabricated into success.
        if ($null -eq $record -and -not [string]::IsNullOrWhiteSpace($runDir)) {
            $runJson = Join-Path $runDir 'run.json'
            if ([IO.File]::Exists($runJson)) {
                try { $record = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($runJson, [Text.Encoding]::UTF8)) -ErrorAction Stop } catch { $record = $null }
            }
            if ($null -eq $record -and $provider -ne 'codex') {
                $summaryPath = Join-Path $runDir 'summary.txt'
                if ([IO.File]::Exists($summaryPath)) {
                    try {
                        $summaryText = [IO.File]::ReadAllText($summaryPath, [Text.Encoding]::UTF8)
                        $exitMatch = [regex]::Match($summaryText, '(?im)^\s*exit:\s*(-?\d+)')
                        if ($exitMatch.Success) {
                            $exitCode = [int]$exitMatch.Groups[1].Value
                            $record = [pscustomobject]@{
                                ok = ($exitCode -eq 0); exitCode = $exitCode; provider = $provider
                                runDir = $runDir; terminal = 'summary'
                            }
                        }
                    } catch { }
                }
            }
        }
        $sessionId = ''
        $role = 'orchestrator'
        $profileId = ''
        $requestedProfile = ''
        $effectiveProfile = ''
        $routingReason = ''
        $workerId = ''
        $model = ''
        $effort = ''
        if ($null -ne $record) {
            if ($null -ne $record.PSObject.Properties['sessionId']) { $sessionId = [string]$record.sessionId }
            if ([string]::IsNullOrWhiteSpace($sessionId) -and $null -ne $record.PSObject.Properties['threadId']) { $sessionId = [string]$record.threadId }
            if ($null -ne $record.PSObject.Properties['model']) { $model = [string]$record.model }
            if ($null -ne $record.PSObject.Properties['effort']) { $effort = [string]$record.effort }
        }
        foreach ($field in @('role','profileId','requestedProfile','effectiveProfile','routingReason','workerId','model','effort')) {
            if ($null -ne $pending.PSObject.Properties[$field]) {
                switch ($field) {
                    'role' { $role = [string]$pending.role }
                    'profileId' { $profileId = [string]$pending.profileId }
                    'requestedProfile' { $requestedProfile = [string]$pending.requestedProfile }
                    'effectiveProfile' { $effectiveProfile = [string]$pending.effectiveProfile }
                    'routingReason' { $routingReason = [string]$pending.routingReason }
                    'workerId' { $workerId = [string]$pending.workerId }
                    'model' { if ([string]::IsNullOrWhiteSpace($model)) { $model = [string]$pending.model } }
                    'effort' { if ([string]::IsNullOrWhiteSpace($effort)) { $effort = [string]$pending.effort } }
                }
            }
        }
        $usage = $null
        if ($null -ne $record) {
            if ($null -ne $record.PSObject.Properties['usage']) { $usage = $record.usage }
        }
        $jobId = [string]$pending.messageId
        if ($null -eq $record) {
            if ($verified) { $summary.pending++; continue }
            $outcome = Get-OrchThreadMissingOutcome -Root $Root -Pending $pending
            Add-OrchThreadOutcomeRow -Root $Root -Name $thread -State ([string]$outcome.state) -MessageId $jobId -Reason ([string]$outcome.reason)
            Set-OrchThreadDispatchOutcome -Root $Root -MessageId $jobId -State ([string]$outcome.state) -Reason ([string]$outcome.reason)
            if ([bool]$outcome.removePending) { Remove-OrchThreadPending $file }
            switch ([string]$outcome.state) {
                'not-started' { $summary.notStarted++ }
                'interrupted' { $summary.interrupted++ }
                default { $summary.unknown++ }
            }
            continue
        }
        $validation = Test-OrchThreadBridgeResult $record $provider
        if (-not $validation.ok) {
            if ($verified) { $summary.pending++; continue }
            if (Test-OrchThreadTerminalFailureProof $record) {
                $failedEvidence = New-OrchThreadRetryFailureEvidence -Root $Root -Pending $pending -RunDir $runDir -Provider $provider -Record $record
                $failureExtra = @{}
                if ($null -ne $failedEvidence) { $failureExtra.retryEvidence = $failedEvidence }
                $null = Add-OrchThreadSystem -Root $Root -Name $thread -Text ('failed: ' + [string]$validation.reason) `
                    -SourceId ('run-failed:' + $jobId) -Extra $failureExtra
                Set-OrchThreadDispatchOutcome -Root $Root -MessageId $jobId -State 'failed' -Reason ([string]$validation.reason)
                Remove-OrchThreadPending $file
                $summary.failed++
            } else {
                $outcome = Get-OrchThreadMissingOutcome -Root $Root -Pending $pending
                Add-OrchThreadOutcomeRow -Root $Root -Name $thread -State ([string]$outcome.state) -MessageId $jobId -Reason ([string]$outcome.reason)
                Set-OrchThreadDispatchOutcome -Root $Root -MessageId $jobId -State ([string]$outcome.state) -Reason ([string]$outcome.reason)
                if ([bool]$outcome.removePending) { Remove-OrchThreadPending $file }
                switch ([string]$outcome.state) {
                    'not-started' { $summary.notStarted++ }
                    'interrupted' { $summary.interrupted++ }
                    default { $summary.unknown++ }
                }
            }
            continue
        }
        $finalInfo = Get-OrchThreadRunFinal $pending $record $runDir
        $final = [string]$finalInfo.text
        if ([string]::IsNullOrWhiteSpace($final)) {
            if ($verified) { $summary.pending++; continue }
            $why = 'run ended without a reply'
            if ([string]::IsNullOrWhiteSpace($runDir)) { $why = 'run ended without a run dir or reply' }
            Add-OrchThreadOutcomeRow -Root $Root -Name $thread -State 'interrupted' -MessageId $jobId -Reason $why
            Set-OrchThreadDispatchOutcome -Root $Root -MessageId $jobId -State 'interrupted' -Reason $why
            Remove-OrchThreadPending $file
            $summary.interrupted++
            continue
        }
        $key = $runDir
        if ([string]::IsNullOrWhiteSpace($key)) { $key = [string]$pending.messageId }
        $reply = Get-OrchThreadReplyFromText $final
        $replyMedia = @()
        if (Get-Command Add-OrchChatMediaLinks -ErrorAction SilentlyContinue) {
            $mediaBase = [string]$pending.lab
            if (-not [string]::IsNullOrWhiteSpace($runDir) -and (Test-OrchThreadRunDirOwned $runDir ([string]$pending.lab))) { $mediaBase = $runDir }
            try {
                $replyMedia = @(Add-OrchChatMediaLinks -Root $Root -Text $final -Role 'assistant' -BaseDir $mediaBase -Source $provider -MaxCount 4)
            } catch { $replyMedia = @() }
        }
        if ($thread -eq 'grandplan' -and (Get-Command Invoke-OrchThreadGrandPlanReply -ErrorAction SilentlyContinue)) {
            $gp = Invoke-OrchThreadGrandPlanReply -Root $Root -Text $final -RunDir $runDir -MessageId ([string]$pending.messageId) `
                -Provider $provider -SessionId $sessionId -Usage $usage -Model $model -Media $replyMedia `
                -ProfileId $profileId -RequestedProfile $requestedProfile -EffectiveProfile $effectiveProfile -Effort $effort -RoutingReason $routingReason -Role $role
            if ([bool]$gp.Added) { $summary.collected++ }
        } else {
            $extra = @{}
            if ($null -ne $usage) { $extra['usage'] = $usage }
            if (-not [string]::IsNullOrWhiteSpace($model)) { $extra['model'] = $model }
            if (@($replyMedia).Count -gt 0) { $extra['media'] = @($replyMedia) }
            $extra['role'] = $role; $extra['provider'] = $provider
            if ($profileId) { $extra['profileId'] = $profileId }
            if ($requestedProfile) { $extra['requestedProfile'] = $requestedProfile }
            if ($effectiveProfile) { $extra['effectiveProfile'] = $effectiveProfile }
            if ($routingReason) { $extra['routingReason'] = $routingReason }
            if ($workerId) { $extra['workerId'] = $workerId }
            if ($model) { $extra['model'] = $model }
            if ($effort) { $extra['effort'] = $effort }
            $from = $provider
            if ($role -eq 'worker') { $from = 'worker' }
            $added = Add-OrchThreadMessage -Root $Root -Name $thread -From $from -Route $provider -Text $reply `
                -RunDir $runDir -SessionId $sessionId -Status 'done' -SourceId ('run:' + $key) -Extra $extra
            if ([bool]$added.Added) { $summary.collected++ }
        }
        Set-OrchThreadDispatchOutcome -Root $Root -MessageId $jobId -State 'completed' -Reason 'terminal result collected'
        Remove-OrchThreadPending $file
    }
    return $summary
}

# Aliases for callers that name the same pass differently.
function Collect-OrchThreadFinishedRuns {
    param([string] $Root, [string] $Name = '')
    return (Collect-OrchThreadRuns -Root $Root -Name $Name)
}

function Update-OrchThreadRuns {
    param([string] $Root, [string] $Name = '')
    return (Collect-OrchThreadRuns -Root $Root -Name $Name)
}
