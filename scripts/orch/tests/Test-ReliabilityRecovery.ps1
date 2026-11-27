# Test-ReliabilityRecovery.ps1 - durable intent, fault boundaries, honest recovery and
# PID-reuse-safe collection. All providers are fake lab fixtures. Windows PowerShell 5.1.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $repo 'test-state') ('reliability-recovery-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root -Force
$fixtures = Join-Path $PSScriptRoot 'fixtures'
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-Json([string] $Path, $Value) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, ((ConvertTo-Json -InputObject $Value -Depth 8 -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop) } catch { return $null }
}
function Quote-Arg([string] $Value) { if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }; return '"' + $Value + '"' }
function Invoke-FixtureProcess {
    param([string] $Script, [string[]] $Arguments, [int] $TimeoutSec = 60, [hashtable] $Environment = @{})
    $saved = @{}
    foreach ($key in @($Environment.Keys)) {
        $saved[$key] = [Environment]::GetEnvironmentVariable([string]$key, 'Process')
        [Environment]::SetEnvironmentVariable([string]$key, [string]$Environment[$key], 'Process')
    }
    try {
        $line = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $Script) + @($Arguments) | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = Join-Path $PSHOME 'powershell.exe'
        $psi.Arguments = $line
        $psi.WorkingDirectory = $root
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $p = New-Object System.Diagnostics.Process
        $p.StartInfo = $psi
        $null = $p.Start()
        $creationTimeUtc = $p.StartTime.ToUniversalTime()
        $outTask = $p.StandardOutput.ReadToEndAsync()
        $errTask = $p.StandardError.ReadToEndAsync()
        $exited = $p.WaitForExit($TimeoutSec * 1000)
        if (-not $exited) { Stop-OrchTestTree -RootId $p.Id -StartedAfter $creationTimeUtc }
        $outText = ''; $errText = ''
        try { if ($outTask.Wait(5000)) { $outText = $outTask.Result } } catch { }
        try { if ($errTask.Wait(5000)) { $errText = $errTask.Result } } catch { }
        $code = -999
        if ($p.HasExited) { $code = [int]$p.ExitCode }
        return [pscustomobject]@{ exit=$code; out=$outText; err=$errText }
    } finally {
        foreach ($key in @($Environment.Keys)) {
            [Environment]::SetEnvironmentVariable([string]$key, $saved[$key], 'Process')
        }
    }
}
. (Join-Path $repo 'scripts\orch\OrchStore.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchDispatchJournal.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendNonces.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendRecovery.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadsCollect.ps1')
. (Join-Path $fixtures 'ReliabilityCommon.ps1')

$providerGuard = Get-Command Assert-OrchTestProviderExecutor -ErrorAction SilentlyContinue
$fakeProviderPath = Join-Path $fixtures 'ReliabilityFakeProvider.ps1'
$fakeProviderText = [IO.File]::ReadAllText($fakeProviderPath)
Check 'provider guard is imported and reliability child is a counter-only fake' `
    ($null -ne $providerGuard -and $fakeProviderText.Contains('never calls a model or a network service') -and
     $fakeProviderText -notmatch '(?i)Invoke-(?:Codex|DeepSeek)|Invoke-WebRequest|HttpWebRequest|claude\.exe|ollama') ''
$dispatchSource = [IO.File]::ReadAllText((Join-Path $repo 'scripts\orch\OrchDispatchJournal.ps1'))
Check 'dispatch claims use the cross-session Global mutex namespace' ($dispatchSource.Contains('Global\OrchDispatchJob_')) ''
$nonceSource = [IO.File]::ReadAllText((Join-Path $repo 'scripts\orch\OrchChatSendNonces.ps1'))
Check 'chat-send mutex and execute lease use the Global namespace' `
    ($nonceSource.Contains('Global\OrchChatSend_') -and $nonceSource.Contains('Global\OrchChatSendExec_')) ''

# --- durable claim, same-id replay, conflict and completion -----------------
$claimCounter = Join-Path $root 'claim-counter.txt'
$claimJob = [guid]::NewGuid().ToString()
$claimPending = [ordered]@{ messageId=$claimJob; name='claim'; text='claim text'; taskFile=(Join-Path $root 'claim-task.md'); lab=$root; pid=0; state='prepared' }
$claimIntent = [ordered]@{ kind='thread-worker'; name='claim'; messageId=$claimJob; textHash=(Get-OrchDispatchTextHash 'claim text') }
$claimLaunch = { $null = Add-ReliabilityCounter -Path $claimCounter; return [pscustomobject]@{ ok=$true; pid=0; startedUtc=(New-OrchThreadUtc) } }.GetNewClosure()
$first = Invoke-OrchThreadClaimedDispatch -Root $root -JobId $claimJob -Kind 'thread-worker' -Name 'claim' -MessageId $claimJob `
    -Provider 'deepseek' -Intent $claimIntent -Launch $claimLaunch -Pending $claimPending -Completion 'async'
$replay = Invoke-OrchThreadClaimedDispatch -Root $root -JobId $claimJob -Kind 'thread-worker' -Name 'claim' -MessageId $claimJob `
    -Provider 'deepseek' -Intent $claimIntent -Launch $claimLaunch -Pending $claimPending -Completion 'async'
$conflict = $false; $conflictStatus = 0
try {
    $other = [ordered]@{ kind='thread-worker'; name='claim'; messageId=$claimJob; textHash=(Get-OrchDispatchTextHash 'different intent') }
    $null = Invoke-OrchThreadClaimedDispatch -Root $root -JobId $claimJob -Kind 'thread-worker' -Name 'claim' -MessageId $claimJob `
        -Provider 'deepseek' -Intent $other -Launch $claimLaunch -Pending $claimPending -Completion 'async'
} catch { $conflict = $true; $conflictStatus = [int]$_.Exception.Data['OrchHttpStatus'] }
$claimState = Get-OrchDispatchJobStatus -Root $root -JobId $claimJob
Check 'the first dispatch claim is durable, one callable launch and state running' `
    ($first.Allowed -and $first.State -eq 'running' -and $claimState.state -eq 'running' -and (Get-ReliabilityCounter $claimCounter) -eq 1) `
    "allowed=$($first.Allowed) state=$($first.State) journal=$($claimState.state) count=$(Get-ReliabilityCounter $claimCounter)"
Check 'a same-id replay never invokes the provider and keeps the stable job identity' `
    (-not $replay.Allowed -and $replay.Replay -and $replay.State -eq 'running' -and (Get-ReliabilityCounter $claimCounter) -eq 1) ''
Check 'the same job id with different intent is a tagged 409 conflict, not a silent reuse' `
    ($conflict -and $conflictStatus -eq 409 -and (Get-ReliabilityCounter $claimCounter) -eq 1) "status=$conflictStatus"
$null = Set-OrchDispatchOutcome -Root $root -JobId $claimJob -State 'completed' -Reason 'fixture terminal'
$afterTerminal = Invoke-OrchThreadClaimedDispatch -Root $root -JobId $claimJob -Kind 'thread-worker' -Name 'claim' -MessageId $claimJob `
    -Provider 'deepseek' -Intent $claimIntent -Launch $claimLaunch -Pending $claimPending -Completion 'async'
Check 'a terminal job replays its state without a second launch' `
    (-not $afterTerminal.Allowed -and $afterTerminal.State -eq 'completed' -and (Get-ReliabilityCounter $claimCounter) -eq 1) ''
$distinctJob = [guid]::NewGuid().ToString()
$distinctCounter = Join-Path $root 'distinct-counter.txt'
$distinctPending = [ordered]@{ messageId=$distinctJob; name='claim'; text='distinct'; taskFile=(Join-Path $root 'distinct-task.md'); lab=$root; pid=0; state='prepared' }
$distinctIntent = [ordered]@{ kind='thread-worker'; name='claim'; messageId=$distinctJob; textHash=(Get-OrchDispatchTextHash 'distinct') }
$distinctLaunch = { $null = Add-ReliabilityCounter -Path $distinctCounter; return [pscustomobject]@{ ok=$true; pid=0 } }.GetNewClosure()
$distinct = Invoke-OrchThreadClaimedDispatch -Root $root -JobId $distinctJob -Kind 'thread-worker' -Name 'claim' -MessageId $distinctJob `
    -Provider 'deepseek' -Intent $distinctIntent -Launch $distinctLaunch -Pending $distinctPending -Completion 'async'
Check 'a new stable job id is a distinct intent and dispatches once' `
    ($distinct.Allowed -and (Get-ReliabilityCounter $distinctCounter) -eq 1) ''

# --- deterministic fault boundaries ----------------------------------------
$workerController = Join-Path $fixtures 'ReliabilityWorkerController.ps1'
$faultCases = @(
    @{ Point='before-intent'; Counter=1; Journal='running'; ReplayStatus='sent' },
    @{ Point='after-intent'; Counter=1; Journal='running'; ReplayStatus='sent' },
    @{ Point='after-claim'; Counter=0; Journal='unknown'; ReplayStatus='unknown' },
    @{ Point='after-provider'; Counter=1; Journal='unknown'; ReplayStatus='unknown' },
    @{ Point='after-pending'; Counter=1; Journal='running'; ReplayStatus='sent' }
)
foreach ($case in $faultCases) {
    $job = [guid]::NewGuid().ToString()
    $counter = Join-Path $root ('counter-' + $case.Point + '.txt')
    $thread = 'fault-' + $case.Point
    $firstResult = Join-Path $root ('first-' + $case.Point + '.json')
    $replayResult = Join-Path $root ('replay-' + $case.Point + '.json')
    $text = 'fault boundary ' + $case.Point
    $firstRun = Invoke-FixtureProcess -Script $workerController -Arguments @('-StateRoot',$root,'-JobId',$job,'-Text',$text,'-CounterPath',$counter,'-ResultPath',$firstResult,'-ThreadName',$thread,'-FaultPoint',$case.Point)
    $replayRun = Invoke-FixtureProcess -Script $workerController -Arguments @('-StateRoot',$root,'-JobId',$job,'-Text',$text,'-CounterPath',$counter,'-ResultPath',$replayResult,'-ThreadName',$thread,'-FaultPoint','')
    $journal = Get-OrchDispatchJobStatus -Root $root -JobId $job
    $replayInfo = Read-Json $replayResult
    $count = Get-ReliabilityCounter $counter
    Check ('controller termination at ' + $case.Point + ' exits 97 and leaves durable evidence') `
        ($firstRun.exit -eq 97 -and $journal.exists) "exit=$($firstRun.exit) journal=$($journal.state)"
    Check ('fresh daemon at ' + $case.Point + ' never blind-launches and ends ' + $case.Journal) `
        ($replayRun.exit -eq 0 -and $count -eq $case.Counter -and $journal.state -eq $case.Journal -and
         [string]$replayInfo.status -eq $case.ReplayStatus) `
        "exit=$($replayRun.exit) count=$count journal=$($journal.state) status=$([string]$replayInfo.status)"
}

# --- lost acknowledgement and receipt boundary ------------------------------
$chatController = Join-Path $fixtures 'ReliabilityChatSendController.ps1'
$providerScript = Join-Path $fixtures 'ReliabilityFakeProvider.ps1'
$chatCounter = Join-Path $root 'chat-counter.txt'
$chatBarrier = Join-Path $root 'chat-barrier'
$null = New-Item -ItemType Directory -Path $chatBarrier -Force
[IO.File]::WriteAllText((Join-Path $chatBarrier 'b.ready'), 'fixture', (New-Object Text.UTF8Encoding($false)))
$chatId = [guid]::NewGuid().ToString()
$chatText = 'lost acknowledgement fixture'
$chatFirst = Join-Path $root 'chat-first.json'
$chatReplay = Join-Path $root 'chat-replay.json'
$null = Invoke-FixtureProcess -Script $chatController -Arguments @('-StateRoot',$root,'-ClientSendId',$chatId,'-Text',$chatText,'-Name','chatboundary','-BarrierDir',$chatBarrier,'-CounterPath',$chatCounter,'-ProviderScript',$providerScript,'-ResultPath',$chatFirst,'-Role','a','-FaultPoint','after-receipt')
$chatRecord = Read-OrchChatSendNonce -Root $root -ClientSendId $chatId
$chatReplayRun = Invoke-FixtureProcess -Script $chatController -Arguments @('-StateRoot',$root,'-ClientSendId',$chatId,'-Text',$chatText,'-Name','chatboundary','-BarrierDir',$chatBarrier,'-CounterPath',$chatCounter,'-ProviderScript',$providerScript,'-ResultPath',$chatReplay,'-Role','replay','-FaultPoint','')
$chatReplayInfo = Read-Json $chatReplay
$chatRows = @(Read-OrchThreadMessages -Root $root -Name 'chatboundary')
Check 'after-receipt termination leaves one completed nonce receipt and one user row' `
    ($null -ne $chatRecord -and $null -ne $chatRecord.receipt -and $chatRecord.receipt.status -eq 'sent' -and
     @($chatRows | Where-Object { [string]$_.from -eq 'user' }).Count -eq 1 -and (Get-ReliabilityCounter $chatCounter) -eq 1) `
    "record=$($null -ne $chatRecord) count=$(Get-ReliabilityCounter $chatCounter)"
Check 'a fresh daemon replaying after-receipt returns the same receipt and never executes again' `
    ($chatReplayRun.exit -eq 0 -and $null -ne $chatReplayInfo -and
     [string]$chatReplayInfo.receipt.id -eq [string]$chatRecord.serverMessageId -and
     [string]$chatReplayInfo.receipt.clientSendId -eq $chatId -and
     [string]$chatReplayInfo.receipt.status -eq 'sent' -and (Get-ReliabilityCounter $chatCounter) -eq 1) `
    "exit=$($chatReplayRun.exit) receipt=$([string]$chatReplayInfo.receipt.status) id=$([string]$chatReplayInfo.receipt.id) expected=$([string]$chatRecord.serverMessageId) count=$(Get-ReliabilityCounter $chatCounter)"

$pendingId = [guid]::NewGuid().ToString()
$pendingText = 'after pending fixture'
$pendingFirst = Join-Path $root 'pending-first.json'
$pendingReplay = Join-Path $root 'pending-replay.json'
$pendingBarrier = Join-Path $root 'pending-barrier'
$null = New-Item -ItemType Directory -Path $pendingBarrier -Force
[IO.File]::WriteAllText((Join-Path $pendingBarrier 'b.ready'), 'fixture', (New-Object Text.UTF8Encoding($false)))
$null = Invoke-FixtureProcess -Script $chatController -Arguments @('-StateRoot',$root,'-ClientSendId',$pendingId,'-Text',$pendingText,'-Name','chatpending','-BarrierDir',$pendingBarrier,'-CounterPath',$chatCounter,'-ProviderScript',$providerScript,'-ResultPath',$pendingFirst,'-Role','a','-FaultPoint','after-pending')
$pendingRecord = Read-OrchChatSendNonce -Root $root -ClientSendId $pendingId
$pendingReplayRun = Invoke-FixtureProcess -Script $chatController -Arguments @('-StateRoot',$root,'-ClientSendId',$pendingId,'-Text',$pendingText,'-Name','chatpending','-BarrierDir',$pendingBarrier,'-CounterPath',$chatCounter,'-ProviderScript',$providerScript,'-ResultPath',$pendingReplay,'-Role','replay','-FaultPoint','')
$pendingReplayInfo = Read-Json $pendingReplay
$pendingRows = @(Read-OrchThreadMessages -Root $root -Name 'chatpending')
Check 'after-pending termination leaves a checking nonce but a real server row and provider run' `
    ($null -ne $pendingRecord -and $null -eq $pendingRecord.receipt -and
     @($pendingRows | Where-Object { [string]$_.from -eq 'user' }).Count -eq 1 -and (Get-ReliabilityCounter $chatCounter) -eq 2) ''
Check 'a fresh daemon reconciles after-pending to accepted without re-running the provider' `
    ($pendingReplayRun.exit -eq 0 -and $null -ne $pendingReplayInfo -and [string]$pendingReplayInfo.receipt.status -in @('accepted','running','unknown') -and
     (Get-ReliabilityCounter $chatCounter) -eq 2) `
    "exit=$($pendingReplayRun.exit) status=$([string]$pendingReplayInfo.receipt.status) count=$(Get-ReliabilityCounter $chatCounter)"

# --- fresh daemon, live worker, PID reuse and late completion ----------------
$collector = Join-Path $fixtures 'ReliabilityCollectorController.ps1'
$daemonRoot = Join-Path $root 'daemon'
$null = New-Item -ItemType Directory -Path $daemonRoot -Force
$daemonThread = 'daemon-thread'
$daemonJob = [guid]::NewGuid().ToString()
$daemonLab = Join-Path $daemonRoot 'threads-labs\daemon-thread'
$null = New-Item -ItemType Directory -Path $daemonLab -Force
$daemonTask = Join-Path (Get-OrchThreadDir $daemonRoot $daemonThread) 'turn-1.md'
$null = New-Item -ItemType Directory -Path (Get-OrchThreadDir $daemonRoot $daemonThread) -Force
[IO.File]::WriteAllText($daemonTask, 'daemon task')
$daemonOut = Join-Path (Get-OrchThreadDir $daemonRoot $daemonThread) ('.run-' + $daemonJob + '.out.txt')
[IO.File]::WriteAllText($daemonOut, "`n")
$creation = '2026-01-01T00:00:00.000000Z'
$daemonPending = [ordered]@{ messageId=$daemonJob; name=$daemonThread; text='daemon text'; taskFile=$daemonTask; lab=$daemonLab
    pid=4242; stdoutPath=$daemonOut; stderrPath=''; startedUtc=(New-OrchThreadUtc); route='deepseek'; provider='deepseek'; state='prepared' }
$daemonIntent = [ordered]@{ kind='thread-worker'; name=$daemonThread; messageId=$daemonJob; textHash=(Get-OrchDispatchTextHash 'daemon text') }
$daemonLaunch = { return [pscustomobject]@{ ok=$true; pid=4242; processCreationUtc=$creation; processExpectedPath=$daemonTask
    processMarker='fake.ps1'; startedLowerBoundUtc='2026-01-01T00:00:00.000Z' } }.GetNewClosure()
$null = Invoke-OrchThreadClaimedDispatch -Root $daemonRoot -JobId $daemonJob -Kind 'thread-worker' -Name $daemonThread -MessageId $daemonJob `
    -Provider 'deepseek' -Intent $daemonIntent -Launch $daemonLaunch -Pending $daemonPending -Completion 'async'
$liveTable = Join-Path $root 'live-table.json'
Write-Json $liveTable @([ordered]@{ ProcessId=4242; Name='powershell.exe'; CommandLine=('powershell.exe -File fake.ps1 -TaskFile "' + $daemonTask + '"'); CreationDate=$creation })
$liveResult = Join-Path $root 'live-result.json'
$null = Invoke-FixtureProcess -Script $collector -Arguments @('-StateRoot',$daemonRoot,'-ResultPath',$liveResult,'-Name',$daemonThread) -Environment @{ ORCH_TEST_CHAT_OPS_PROCESS_TABLE=$liveTable }
$live = Read-Json $liveResult
Check 'a fresh daemon keeps a matching live worker alive across restart' `
    ($null -ne $live -and [int]$live.pending -eq 1 -and [int]$live.interrupted -eq 0 -and [int]$live.unknown -eq 0) `
    ($live | ConvertTo-Json -Compress)

$reusedTable = Join-Path $root 'reused-table.json'
Write-Json $reusedTable @([ordered]@{ ProcessId=4242; Name='powershell.exe'; CommandLine=('powershell.exe -File fake.ps1 -TaskFile "' + $daemonTask + '"'); CreationDate='2026-01-02T00:00:00.000000Z' })
$reusedResult = Join-Path $root 'reused-result.json'
$null = Invoke-FixtureProcess -Script $collector -Arguments @('-StateRoot',$daemonRoot,'-ResultPath',$reusedResult,'-Name',$daemonThread) -Environment @{ ORCH_TEST_CHAT_OPS_PROCESS_TABLE=$reusedTable }
$reused = Read-Json $reusedResult
$reusedJournal = Get-OrchDispatchJobStatus -Root $daemonRoot -JobId $daemonJob
$daemonRows = @(Read-OrchThreadMessages -Root $daemonRoot -Name $daemonThread)
Check 'a reused PID with the wrong creation identity stops the running indicator' `
    ($null -ne $reused -and [int]$reused.interrupted -eq 1 -and [int]$reused.pending -eq 0 -and $reusedJournal.state -eq 'interrupted' -and
     @($daemonRows | Where-Object { [string]$_.sourceId -eq ('run-interrupted:' + $daemonJob) }).Count -eq 1) `
    ($reused | ConvertTo-Json -Compress)

$record = [ordered]@{ provider='deepseek'; ok=$true; exitCode=0; runDir=$daemonLab; final='REPLY: recovered after downtime' }
[IO.File]::WriteAllText($daemonOut, ((ConvertTo-Json -InputObject $record -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
$lateResult = Join-Path $root 'late-result.json'
$null = Invoke-FixtureProcess -Script $collector -Arguments @('-StateRoot',$daemonRoot,'-ResultPath',$lateResult,'-Name',$daemonThread) -Environment @{ ORCH_TEST_CHAT_OPS_PROCESS_TABLE=$reusedTable }
$late = Read-Json $lateResult
$lateAgainResult = Join-Path $root 'late-again-result.json'
$null = Invoke-FixtureProcess -Script $collector -Arguments @('-StateRoot',$daemonRoot,'-ResultPath',$lateAgainResult,'-Name',$daemonThread) -Environment @{ ORCH_TEST_CHAT_OPS_PROCESS_TABLE=$reusedTable }
$lateAgain = Read-Json $lateAgainResult
$lateJournal = Get-OrchDispatchJobStatus -Root $daemonRoot -JobId $daemonJob
$lateRows = @(Read-OrchThreadMessages -Root $daemonRoot -Name $daemonThread)
$pendingPath = Join-Path (Get-OrchThreadDir $daemonRoot $daemonThread) ('.pending-' + $daemonJob + '.json')
Check 'late completion during downtime converges to exactly one reply and one final journal state' `
    ($null -ne $late -and [int]$late.collected -eq 1 -and $null -ne $lateAgain -and [int]$lateAgain.collected -eq 0 -and
     $lateJournal.state -eq 'completed' -and -not [IO.File]::Exists($pendingPath) -and
     @($lateRows | Where-Object { [string]$_.sourceId -like 'run:*' }).Count -eq 1) `
    "late=$([int]$late.collected) again=$([int]$lateAgain.collected) journal=$($lateJournal.state)"

# --- fail-closed records ----------------------------------------------------
$badJournalRoot = Join-Path $root 'bad-journal'
$null = New-Item -ItemType Directory -Path $badJournalRoot -Force
$badJob = [guid]::NewGuid().ToString()
$badPath = Get-OrchDispatchJobPath $badJournalRoot $badJob -Create
$prepared = New-OrchDispatchEvent $badJob 'prepared' 'thread-worker' 'bad' 'hash' '' $badJob 'deepseek' 1
$null = Write-OrchDispatchJournalEvent -Root $badJournalRoot -JobId $badJob -Record $prepared
[IO.File]::AppendAllText($badPath, '{"version":1', (New-Object Text.UTF8Encoding($false)))
$badCounter = Join-Path $root 'bad-journal-counter.txt'
$badPending = [ordered]@{ messageId=$badJob; name='bad'; text='bad'; taskFile=(Join-Path $root 'bad-task.md'); lab=$root; pid=0; state='prepared' }
$badIntent = [ordered]@{ kind='thread-worker'; name='bad'; messageId=$badJob; textHash='hash' }
$badLaunch = { $null = Add-ReliabilityCounter -Path $badCounter; return [pscustomobject]@{ ok=$true; pid=0 } }.GetNewClosure()
$badOutcome = Invoke-OrchThreadClaimedDispatch -Root $badJournalRoot -JobId $badJob -Kind 'thread-worker' -Name 'bad' -MessageId $badJob `
    -Provider 'deepseek' -Intent $badIntent -Launch $badLaunch -Pending $badPending -Completion 'async'
Check 'a truncated dispatch journal fails closed and never launches' `
    (-not $badOutcome.Allowed -and $badOutcome.State -eq 'invalid' -and (Get-ReliabilityCounter $badCounter) -eq 0) `
    "state=$($badOutcome.State) count=$(Get-ReliabilityCounter $badCounter)"

$badPendingRoot = Join-Path $root 'bad-pending'
$null = New-Item -ItemType Directory -Path $badPendingRoot -Force
$badPendingThread = 'bad-pending-thread'
$badPendingJob = [guid]::NewGuid().ToString()
$badPendingDir = Get-OrchThreadDir $badPendingRoot $badPendingThread
$null = New-Item -ItemType Directory -Path $badPendingDir -Force
$badPendingFile = Join-Path $badPendingDir ('.pending-' + $badPendingJob + '.json')
[IO.File]::WriteAllText($badPendingFile, '{bad', (New-Object Text.UTF8Encoding($false)))
$badCollectResult = Join-Path $root 'bad-collect-result.json'
$null = Invoke-FixtureProcess -Script $collector -Arguments @('-StateRoot',$badPendingRoot,'-ResultPath',$badCollectResult,'-Name',$badPendingThread)
$badCollect = Read-Json $badCollectResult
$badRows = @(Read-OrchThreadMessages -Root $badPendingRoot -Name $badPendingThread)
Check 'a malformed pending record is left in place and classified unknown, never deleted or replayed' `
    ($null -ne $badCollect -and [int]$badCollect.unknown -eq 1 -and [IO.File]::Exists($badPendingFile) -and
     @($badRows | Where-Object { [string]$_.sourceId -eq ('run-unknown:' + $badPendingJob) }).Count -eq 1) `
    ($badCollect | ConvertTo-Json -Compress)

$reparseRoot = Join-Path $root 'reparse-root'
$null = New-Item -ItemType Directory -Path (Join-Path $reparseRoot 'usage') -Force
$reparseTarget = Join-Path $reparseRoot 'usage\dispatch-target'
$null = New-Item -ItemType Directory -Path $reparseTarget -Force
$reparseLink = Join-Path $reparseRoot 'usage\dispatch-jobs'
$null = cmd.exe /c ('mklink /J "' + $reparseLink + '" "' + $reparseTarget + '"') 2>&1
$reparseCounter = Join-Path $root 'reparse-counter.txt'
$reparseJob = [guid]::NewGuid().ToString()
$reparsePending = [ordered]@{ messageId=$reparseJob; name='reparse'; text='reparse'; taskFile=(Join-Path $root 'reparse-task.md'); lab=$root; pid=0; state='prepared' }
$reparseIntent = [ordered]@{ kind='thread-worker'; name='reparse'; messageId=$reparseJob; textHash='reparse' }
$reparseError = $false; $reparseStatus = 0
try {
    $reparseLaunch = { $null = Add-ReliabilityCounter -Path $reparseCounter; return [pscustomobject]@{ ok=$true; pid=0 } }.GetNewClosure()
    $null = Invoke-OrchThreadClaimedDispatch -Root $reparseRoot -JobId $reparseJob -Kind 'thread-worker' -Name 'reparse' -MessageId $reparseJob `
        -Provider 'deepseek' -Intent $reparseIntent -Launch $reparseLaunch -Pending $reparsePending -Completion 'async'
} catch { $reparseError = $true; $reparseStatus = [int]$_.Exception.Data['OrchHttpStatus'] }
$reparseTargetSurvived = [IO.Directory]::Exists($reparseTarget)
try { [IO.Directory]::Delete($reparseLink) } catch { }
Check 'a reparse-point journal directory fails closed and never launches' `
    ($reparseError -and $reparseTargetSurvived -and (Get-ReliabilityCounter $reparseCounter) -eq 0) "status=$reparseStatus"

$safeRoot = Join-Path $root 'pending-safe-root'
$safeTarget = Join-Path $root 'pending-safe-target'
$null = New-Item -ItemType Directory -Path $safeRoot, $safeTarget -Force
$threadsLink = Join-Path $safeRoot 'threads'
$null = cmd.exe /c ('mklink /J "' + $threadsLink + '" "' + $safeTarget + '"') 2>&1
$pendingThroughLink = Join-Path $threadsLink 'thread\.pending-junction.json'
$junctionRejected = -not (Test-OrchThreadPendingFileSafe -Root $safeRoot -Path $pendingThroughLink)
try { [IO.Directory]::Delete($threadsLink) } catch { }
Check 'pending path guard rejects a reparse point at the threads root itself' $junctionRejected ''

$queryRoot = Join-Path $root 'collector-query-count'
$oldProcessTable = (Get-Command Get-OrchChatOpsProcessTable -ErrorAction Stop).ScriptBlock
$query = @{ Count = 0; Original = $oldProcessTable }
$tableMock = {
    param([string] $Root)
    $query.Count++
    return @(& $query.Original -Root $Root)
}.GetNewClosure()
Set-Item -Path Function:\Get-OrchChatOpsProcessTable -Value $tableMock
try {
    foreach ($name in @('counter-one', 'counter-two')) {
        $threadDir = Get-OrchThreadDir $queryRoot $name
        $null = New-Item -ItemType Directory -Path $threadDir -Force
        $messageId = [guid]::NewGuid().ToString()
        Write-Json (Join-Path $threadDir ('.pending-' + $messageId + '.json')) ([ordered]@{
            messageId=$messageId; name=$name; pid=2147483000; state='running'; provider='deepseek'
            startedLowerBoundUtc=''; processCreationUtc=''; processStartTicks=''; processExpectedPath=''; processMarker=''
            stdoutPath=(Join-Path $threadDir '.missing.out.txt'); runDir=''
        })
    }
    $null = Collect-OrchThreadRuns -Root $queryRoot
} finally { Set-Item -Path Function:\Get-OrchChatOpsProcessTable -Value $oldProcessTable }
Check 'one process-table query is reused for two pending provider records' ($query.Count -eq 1) "queries=$($query.Count)"

# --- malformed nonce --------------------------------------------------------
$badNonceRoot = Join-Path $root 'bad-nonce'
$null = New-Item -ItemType Directory -Path $badNonceRoot -Force
$badNonceId = [guid]::NewGuid().ToString()
$badNoncePath = Get-OrchChatSendNoncePath $badNonceRoot $badNonceId -Create
[IO.File]::WriteAllText($badNoncePath, '{bad', (New-Object Text.UTF8Encoding($false)))
$badNonceCounter = Join-Path $root 'bad-nonce-counter.txt'
$badNonceExecute = { $null = Add-ReliabilityCounter -Path $badNonceCounter; return [ordered]@{ ok=$true; id='should-not-run'; status='sent' } }.GetNewClosure()
$badNonceReceipt = Invoke-OrchChatSendIdempotent -Root $badNonceRoot -ClientSendId $badNonceId -PayloadHash ('a' * 64) -Name 'grandplan' -Execute $badNonceExecute
Check 'an unreadable nonce reservation fails closed with no Execute and no fabricated success' `
    ((Get-ReliabilityCounter $badNonceCounter) -eq 0 -and [string]$badNonceReceipt.status -in @('unknown','checking') -and
     [string]$badNonceReceipt.note -notmatch '(?i)stdout|stderr|A:\\') `
    ($badNonceReceipt | ConvertTo-Json -Compress)

# --- gate/hold is rechecked before safe recovery ----------------------------
$holdJob = [guid]::NewGuid().ToString()
$holdCounter = Join-Path $root 'hold-counter.txt'
$holdThread = 'gate-thread'
$holdFlag = Join-Path $root 'hold.flag'
$holdFirst = Join-Path $root 'hold-first.json'
$null = Invoke-FixtureProcess -Script $workerController -Arguments @('-StateRoot',$root,'-JobId',$holdJob,'-Text','gate text','-CounterPath',$holdCounter,'-ResultPath',$holdFirst,'-ThreadName',$holdThread,'-FaultPoint','after-intent')
[IO.File]::WriteAllText($holdFlag, 'held', (New-Object Text.UTF8Encoding($false)))
$heldResult = Join-Path $root 'held-result.json'
$heldRun = Invoke-FixtureProcess -Script $workerController -Arguments @('-StateRoot',$root,'-JobId',$holdJob,'-Text','gate text','-CounterPath',$holdCounter,'-ResultPath',$heldResult,'-ThreadName',$holdThread,'-FaultPoint','','-HoldFlag',$holdFlag)
$heldInfo = Read-Json $heldResult
$heldJournal = Get-OrchDispatchJobStatus -Root $root -JobId $holdJob
$heldCount = Get-ReliabilityCounter $holdCounter
Remove-Item -LiteralPath $holdFlag -Force
$resumedResult = Join-Path $root 'resumed-result.json'
$resumedRun = Invoke-FixtureProcess -Script $workerController -Arguments @('-StateRoot',$root,'-JobId',$holdJob,'-Text','gate text','-CounterPath',$holdCounter,'-ResultPath',$resumedResult,'-ThreadName',$holdThread,'-FaultPoint','')
$resumedInfo = Read-Json $resumedResult
$resumedJournal = Get-OrchDispatchJobStatus -Root $root -JobId $holdJob
$heldOk = ($heldRun.exit -eq 0) -and ([string]$heldInfo.status -eq 'held') -and ($heldCount -eq 0) -and ($heldJournal.state -eq 'prepared')
Check 'a bridge-launch hold is rechecked before a prepared job can resume' $heldOk `
    "exit=$($heldRun.exit) status=$([string]$heldInfo.status) counter=$heldCount journal=$($heldJournal.state)"
Check 'after the hold clears, the provably never-dispatched prepared job resumes exactly once' `
    ($resumedRun.exit -eq 0 -and [string]$resumedInfo.status -eq 'sent' -and (Get-ReliabilityCounter $holdCounter) -eq 1 -and $resumedJournal.state -eq 'running') `
    "exit=$($resumedRun.exit) status=$([string]$resumedInfo.status) count=$(Get-ReliabilityCounter $holdCounter)"

Write-Host "reliability recovery: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
