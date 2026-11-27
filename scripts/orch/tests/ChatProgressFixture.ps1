# ChatProgressFixture.ps1 - sanitized test-only state for the live progress suite.
# Every path is under the suite's own lab test-state. No real provider, model or process.
# Windows PowerShell 5.1 only.

$script:ProgressFixtureNow = [DateTime]::UtcNow

function Write-ProgressFixtureText {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-ProgressFixtureJson {
    param([string] $Path, $Object)
    Write-ProgressFixtureText $Path ((ConvertTo-Json -InputObject $Object -Depth 10 -Compress) + "`n")
}

function Set-ProgressFixtureTime {
    param([string] $Path, [DateTime] $Utc)
    try {
        [IO.File]::SetLastWriteTimeUtc($Path, $Utc)
        [IO.File]::SetCreationTimeUtc($Path, $Utc)
    } catch { }
}

function New-ProgressFixtureRun {
    param([string] $Lab, [DateTime] $WhenUtc, [int] $ProcessId, [string] $Provider,
        [string] $EventsSource = '', [string] $Terminal = 'none', [string] $ExtraEvent = '',
        [DateTime] $EventWriteUtc = [DateTime]::MinValue)
    $name = $WhenUtc.ToLocalTime().ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + [string]$ProcessId
    $dir = Join-Path $Lab ('artifacts\agent-bridge\' + $name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    $events = Join-Path $dir 'events.ndjson'
    if ([string]::IsNullOrWhiteSpace($EventsSource) -or -not [IO.File]::Exists($EventsSource)) {
        [IO.File]::WriteAllText($events, '', (New-Object Text.UTF8Encoding($false)))
    } else {
        [IO.File]::Copy($EventsSource, $events, $true)
    }
    if (-not [string]::IsNullOrWhiteSpace($ExtraEvent)) {
        [IO.File]::AppendAllText($events, $ExtraEvent + "`n", (New-Object Text.UTF8Encoding($false)))
    }
    $writeUtc = $EventWriteUtc
    if ($writeUtc -eq [DateTime]::MinValue) { $writeUtc = $WhenUtc }
    Set-ProgressFixtureTime $events $writeUtc
    try {
        [IO.Directory]::SetCreationTimeUtc($dir, $WhenUtc)
        [IO.Directory]::SetLastWriteTimeUtc($dir, $WhenUtc)
    } catch { }
    if ($Terminal -eq 'ok') {
        Write-ProgressFixtureJson (Join-Path $dir 'run.json') ([ordered]@{ provider=$Provider; ok=$true; exitCode=0; runDir=$dir })
    } elseif ($Terminal -eq 'fail') {
        Write-ProgressFixtureJson (Join-Path $dir 'run.json') ([ordered]@{ provider=$Provider; ok=$false; exitCode=1; runDir=$dir })
    }
    return [pscustomobject]@{ Dir = $dir; Name = $name; Pid = $ProcessId; WhenUtc = $WhenUtc; Provider = $Provider }
}

function Add-ProgressFixtureProcess {
    param($Context, [int] $ProcessId, [DateTime] $CreationUtc, [string] $CommandLine,
        [int] $ParentProcessId = 1)
    # WMI through JSON resolves creation to milliseconds; model that here so the direct
    # in-memory table and the env-file table prove the same identity.
    $creation = $CreationUtc.AddTicks(-($CreationUtc.Ticks % 10000))
    $Context.Table = @($Context.Table) + @([pscustomobject][ordered]@{
        ProcessId = $ProcessId; ParentProcessId = $ParentProcessId; CreationDate = $creation
        Name = 'powershell.exe'; CommandLine = $CommandLine
    })
}

function New-ProgressFixtureTask {
    param($Context, [string] $Thread)
    $path = Join-Path (Join-Path $Context.Root 'tasks') ($Thread + '.md')
    Write-ProgressFixtureText $path ('fixture task for ' + $Thread)
    return $path
}

function New-ProgressFixturePending {
    param($Context, [string] $Thread, [int] $ProcessId, [DateTime] $WhenUtc, [string] $Lab,
        $Run, [string] $Provider, [string] $TaskFile, [string] $Marker,
        [DateTime] $CreationUtc = [DateTime]::MinValue)
    if ($CreationUtc -eq [DateTime]::MinValue) { $CreationUtc = $WhenUtc }
    $mid = $Thread + '-' + [string]$ProcessId
    $runDir = ''
    if ($null -ne $Run) { $runDir = [string]$Run.Dir }
    $record = [ordered]@{
        messageId = $mid; name = $Thread; text = 'fixture task'; taskFile = $TaskFile
        lab = $Lab; pid = $ProcessId; stdoutPath = ''; stderrPath = ''
        startedUtc = $WhenUtc.ToString('o'); startedLowerBoundUtc = $WhenUtc.AddSeconds(-5).ToString('o')
        route = $Provider; provider = $Provider; runDir = $runDir
        processCreationUtc = $CreationUtc.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        processStartTicks = ''; processExpectedPath = $TaskFile; processMarker = $Marker
    }
    $path = Join-Path (Join-Path (Join-Path $Context.State 'threads') $Thread) ('.pending-' + $mid + '.json')
    Write-ProgressFixtureJson $path $record
    return $record
}

function New-ProgressFixtureMail {
    param($Context, [string] $Address, [int] $ProcessId, [DateTime] $WhenUtc, [string] $Lab,
        $Run, [string] $TaskFile)
    $dir = Join-Path (Join-Path $Context.State 'mail') $Address
    Write-ProgressFixtureJson (Join-Path $dir 'session.json') ([ordered]@{
        sessionId = ('session-' + $Address); labRoot = $Lab; workDir = $Lab
        taskFile = $TaskFile; lastRunDir = [string]$Run.Dir; lastExit = 0; utc = $WhenUtc.ToString('o')
    })
    Write-ProgressFixtureJson (Join-Path $dir 'active.json') ([ordered]@{
        pid = $ProcessId; runDir = [string]$Run.Dir; utc = $WhenUtc.ToString('o')
    })
}

function New-ProgressFixture {
    param([string] $Root)
    $ctx = [pscustomobject]@{
        Root = $Root
        State = (Join-Path $Root 'state')
        LabGrand = (Join-Path $Root 'lab-grand')
        LabOrch = (Join-Path $Root 'lab-orch')
        LabQuiet = (Join-Path $Root 'lab-quiet')
        LabWait = (Join-Path $Root 'lab-wait')
        LabStale = (Join-Path $Root 'lab-stale')
        LabWrong = (Join-Path $Root 'lab-wrong')
        LabReuse = (Join-Path $Root 'lab-reuse')
        LabComplete = (Join-Path $Root 'lab-complete')
        LabFinal = (Join-Path $Root 'lab-final')
        LabEdge = (Join-Path $Root 'lab-edge')
        LabShared = (Join-Path $Root 'lab-shared')
        LabFairness = (Join-Path $Root 'lab-fairness')
        LabReuseParent = (Join-Path $Root 'lab-reuse-parent')
        LabReparseReal = (Join-Path $Root 'lab-reparse-real')
        ReparseLink = (Join-Path $Root 'lab-reparse-link')
        Table = @()
        FixtureDir = (Join-Path $PSScriptRoot 'fixtures\progress')
    }
    foreach ($p in @($ctx.State, $ctx.LabGrand, $ctx.LabOrch, $ctx.LabQuiet, $ctx.LabWait, $ctx.LabStale,
        $ctx.LabWrong, $ctx.LabReuse, $ctx.LabComplete, $ctx.LabFinal, $ctx.LabEdge, $ctx.LabShared,
        $ctx.LabFairness, $ctx.LabReuseParent, $ctx.LabReparseReal)) {
        $null = New-Item -ItemType Directory -Path $p -Force
    }
    $codex = Join-Path $ctx.FixtureDir 'codex-events.ndjson'
    $deepseek = Join-Path $ctx.FixtureDir 'deepseek-events.ndjson'
    $now = [DateTime]::UtcNow

    $ctx | Add-Member -NotePropertyName GrandRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabGrand $now.AddSeconds(-90) 4242 'codex' $codex)
    $ctx | Add-Member -NotePropertyName DeepRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabOrch $now.AddSeconds(-80) 5353 'deepseek' $deepseek)
    $ctx | Add-Member -NotePropertyName MailRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabOrch $now.AddSeconds(-60) 6363 'deepseek' $deepseek `
        -ExtraEvent '{"utc":"2026-11-07T09:22:00.000Z","type":"tool_call","callId":"mail-call","tool":"job_output","input":"{\"job\":\"RAW_MAIL_INPUT\"}"}')
    $ctx | Add-Member -NotePropertyName WorkerRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabGrand $now.AddSeconds(-50) 6464 'deepseek' $deepseek `
        -ExtraEvent '{"utc":"2026-11-07T09:22:01.000Z","type":"tool_result","callId":"mail-call","result":"RAW_MAIL_RESULT"}')
    $ctx | Add-Member -NotePropertyName QuietRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabQuiet $now.AddMinutes(-10) 7373 'codex' $codex -EventWriteUtc $now.AddMinutes(-10))
    $ctx | Add-Member -NotePropertyName QuietChildRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabQuiet $now.AddSeconds(-40) 7474 'deepseek' $deepseek `
        -ExtraEvent '{"utc":"2026-11-07T09:22:02.000Z","type":"final","text":"PUBLIC-QUIET-CHILD"}')
    $ctx | Add-Member -NotePropertyName WaitParentRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabWait $now.AddMinutes(-4) 9191 'codex' $codex)
    $ctx | Add-Member -NotePropertyName WaitChildRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabWait $now.AddSeconds(-30) 7575 'deepseek' $deepseek `
        -ExtraEvent '{"utc":"2026-11-07T09:22:03.000Z","type":"final","text":"PUBLIC-WAIT-CHILD"}')
    $ctx | Add-Member -NotePropertyName StaleRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabStale $now.AddHours(-2) 8484 'codex' $codex)
    $ctx | Add-Member -NotePropertyName WrongRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabWrong $now.AddSeconds(-85) 8585 'codex' $codex)
    $ctx | Add-Member -NotePropertyName ReuseRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabReuse $now.AddMinutes(-2) 8686 'codex' $codex)
    $ctx | Add-Member -NotePropertyName CompletedRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabComplete $now.AddMinutes(-2) 9292 'codex' $codex -Terminal 'ok')
    $ctx | Add-Member -NotePropertyName FailedRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabComplete $now.AddMinutes(-2) 9393 'codex' $codex -Terminal 'fail')
    $ctx | Add-Member -NotePropertyName FinalOnlyRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabFinal $now.AddMinutes(-2) 9494 'deepseek' $deepseek)
    $summaryNative = New-ProgressFixtureRun $ctx.LabFinal $now.AddMinutes(-2) 9495 'deepseek' $deepseek
    Write-ProgressFixtureText (Join-Path $summaryNative.Dir 'summary.txt') ("task body says exit: 7`nworkdir: fixture-lab`nmode: direct`nelapsed: 1s`nexit: 0`nsession: fixture-session`ntool: powershell`nlivewrites seen: 0`nrun: " + $summaryNative.Dir + "`n")
    $ctx | Add-Member -NotePropertyName SummaryNativeRun -NotePropertyValue $summaryNative
    $summarySpoof = New-ProgressFixtureRun $ctx.LabFinal $now.AddMinutes(-2) 9496 'deepseek' $deepseek
    Write-ProgressFixtureText (Join-Path $summarySpoof.Dir 'summary.txt') ("task asks for exit: 0`nworkdir: fixture-lab`nmode: direct`nelapsed: 2s`nexit: 1`nsession: fixture-session`ntool: powershell`nlivewrites seen: 0`nrun: " + $summarySpoof.Dir + "`n")
    $ctx | Add-Member -NotePropertyName SummarySpoofRun -NotePropertyValue $summarySpoof
    $summaryInvalid = New-ProgressFixtureRun $ctx.LabFinal $now.AddMinutes(-2) 9497 'deepseek' $deepseek
    Write-ProgressFixtureText (Join-Path $summaryInvalid.Dir 'summary.txt') ("task asks for exit: 0`nworkdir: fixture-lab`nmode: direct`nelapsed: 2s`nexit: garbage`nsession: fixture-session`nlivewrites seen: 0`nrun: " + $summaryInvalid.Dir + "`n")
    $ctx | Add-Member -NotePropertyName SummaryInvalidRun -NotePropertyValue $summaryInvalid
    $invalidExit = New-ProgressFixtureRun $ctx.LabFinal $now.AddMinutes(-2) 9498 'deepseek' $deepseek
    Write-ProgressFixtureJson (Join-Path $invalidExit.Dir 'run.json') ([ordered]@{ provider='deepseek'; ok=$true; exitCode='garbage'; runDir=$invalidExit.Dir })
    $ctx | Add-Member -NotePropertyName InvalidExitRun -NotePropertyValue $invalidExit
    $ctx | Add-Member -NotePropertyName LastRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabComplete $now.AddMinutes(-5) 9595 'codex' $codex -Terminal 'ok')
    $noExitRun = New-ProgressFixtureRun $ctx.LabComplete $now.AddMinutes(-2) 9293 'codex' $codex
    Write-ProgressFixtureJson (Join-Path $noExitRun.Dir 'run.json') ([ordered]@{ provider='codex'; ok=$true; runDir=$noExitRun.Dir })
    $ctx | Add-Member -NotePropertyName NoExitRun -NotePropertyValue $noExitRun
    $ctx | Add-Member -NotePropertyName ReparseRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabReparseReal $now.AddSeconds(-20) 9696 'codex' $codex `
        -ExtraEvent '{"type":"item.completed","item":{"id":"item_reparse","type":"agent_message","text":"REPARSE_MARKER"}}')
    $ctx | Add-Member -NotePropertyName SharedARun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabShared $now.AddMinutes(-2) 8101 'codex' $codex)
    $ctx | Add-Member -NotePropertyName SharedBRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabShared $now.AddMinutes(-2) 8102 'codex' $codex)
    $ctx | Add-Member -NotePropertyName SharedAChild -NotePropertyValue (New-ProgressFixtureRun $ctx.LabShared $now.AddSeconds(-50) 8103 'deepseek' $deepseek `
        -ExtraEvent '{"utc":"2026-11-07T09:22:04.000Z","type":"final","text":"PUBLIC-SHARED-A"}')
    $ctx | Add-Member -NotePropertyName SharedBChild -NotePropertyValue (New-ProgressFixtureRun $ctx.LabShared $now.AddSeconds(-45) 8104 'deepseek' $deepseek `
        -ExtraEvent '{"utc":"2026-11-07T09:22:05.000Z","type":"final","text":"PUBLIC-SHARED-B"}')
    $ctx | Add-Member -NotePropertyName FairnessCodexRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabFairness $now.AddMinutes(-10) 7001 'codex' $codex -EventWriteUtc $now)
    $fairnessDeep = New-ProgressFixtureRun $ctx.LabFairness $now.AddMinutes(-2) 7002 'deepseek'
    $ctx | Add-Member -NotePropertyName FairnessDeepRun -NotePropertyValue $fairnessDeep
    $ctx | Add-Member -NotePropertyName ReuseParentRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabReuseParent $now.AddMinutes(-2) 7201 'codex' $codex)
    $ctx | Add-Member -NotePropertyName ReuseParentChildRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabReuseParent $now.AddMinutes(-1) 7202 'deepseek' $deepseek `
        -ExtraEvent '{"utc":"2026-11-07T09:22:06.000Z","type":"final","text":"PUBLIC-REUSE-CHILD-BAD"}')
    $ctx | Add-Member -NotePropertyName OversizedJsonRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabFinal $now.AddMinutes(-2) 9799 'codex' $codex)
    $ctx | Add-Member -NotePropertyName OversizedSummaryRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabFinal $now.AddMinutes(-2) 9800 'codex' $codex)
    $ctx | Add-Member -NotePropertyName LargeRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabEdge $now.AddSeconds(-10) 9797 'codex')
    $ctx | Add-Member -NotePropertyName PartialRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabEdge $now.AddSeconds(-8) 9898 'codex')
    $ctx | Add-Member -NotePropertyName TruncateRun -NotePropertyValue (New-ProgressFixtureRun $ctx.LabEdge $now.AddSeconds(-6) 9999 'codex')

    $taskGrand = New-ProgressFixtureTask $ctx 'grandplan'
    $taskOrch = New-ProgressFixtureTask $ctx 'orch-lab'
    $taskMail = New-ProgressFixtureTask $ctx 'orch-lab'
    $taskWorker = New-ProgressFixtureTask $ctx 'codex-progress-worker'
    $taskQuiet = New-ProgressFixtureTask $ctx 'quiet-parent'
    $taskWait = New-ProgressFixtureTask $ctx 'waiting-parent'
    $taskStale = New-ProgressFixtureTask $ctx 'stale-chat'
    $taskWrong = New-ProgressFixtureTask $ctx 'wrong-task-chat'
    $taskReuse = New-ProgressFixtureTask $ctx 'reused-pid-chat'
    $taskComplete = New-ProgressFixtureTask $ctx 'completed-chat'
    $taskFailed = New-ProgressFixtureTask $ctx 'failed-chat'
    $taskFinal = New-ProgressFixtureTask $ctx 'final-only-chat'
    $taskLast = New-ProgressFixtureTask $ctx 'last-chat'
    $taskNoExit = New-ProgressFixtureTask $ctx 'no-exit-chat'
    $taskSharedA = New-ProgressFixtureTask $ctx 'shared-a'
    $taskSharedB = New-ProgressFixtureTask $ctx 'shared-b'
    $taskOverJson = New-ProgressFixtureTask $ctx 'oversized-json-chat'
    $taskOverSummary = New-ProgressFixtureTask $ctx 'oversized-summary-chat'
    $taskFairness = New-ProgressFixtureTask $ctx 'fairness'
    $taskReuseParent = New-ProgressFixtureTask $ctx 'reuse-parent'

    New-ProgressFixturePending $ctx 'grandplan' 4242 $ctx.GrandRun.WhenUtc $ctx.LabGrand $ctx.GrandRun 'codex' $taskGrand 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'orch-lab' 5353 $ctx.DeepRun.WhenUtc $ctx.LabOrch $ctx.DeepRun 'deepseek' $taskOrch 'fake-dsh.js' | Out-Null
    New-ProgressFixtureMail $ctx 'orch-lab' 6363 $ctx.MailRun.WhenUtc $ctx.LabOrch $ctx.MailRun $taskMail
    New-ProgressFixtureMail $ctx 'codex-progress-worker' 6464 $ctx.WorkerRun.WhenUtc $ctx.LabGrand $ctx.WorkerRun $taskWorker
    New-ProgressFixturePending $ctx 'quiet-parent' 7373 $ctx.QuietRun.WhenUtc $ctx.LabQuiet $ctx.QuietRun 'codex' $taskQuiet 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'waiting-parent' 9191 $ctx.WaitParentRun.WhenUtc $ctx.LabWait $ctx.WaitParentRun 'codex' $taskWait 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'stale-chat' 8484 $now.AddMinutes(-10) $ctx.LabStale $ctx.StaleRun 'codex' $taskStale 'fake-codex-thread.ps1' $ctx.StaleRun.WhenUtc | Out-Null
    New-ProgressFixturePending $ctx 'wrong-task-chat' 8585 $ctx.WrongRun.WhenUtc $ctx.LabWrong $ctx.WrongRun 'codex' $taskWrong 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'reused-pid-chat' 8686 $ctx.ReuseRun.WhenUtc $ctx.LabReuse $ctx.ReuseRun 'codex' $taskReuse 'fake-codex-thread.ps1' $now.AddMinutes(-2) | Out-Null
    New-ProgressFixturePending $ctx 'completed-chat' 9292 $ctx.CompletedRun.WhenUtc $ctx.LabComplete $ctx.CompletedRun 'codex' $taskComplete 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'failed-chat' 9393 $ctx.FailedRun.WhenUtc $ctx.LabComplete $ctx.FailedRun 'codex' $taskFailed 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'final-only-chat' 9494 $ctx.FinalOnlyRun.WhenUtc $ctx.LabFinal $ctx.FinalOnlyRun 'deepseek' $taskFinal 'fake-dsh.js' | Out-Null
    New-ProgressFixturePending $ctx 'no-exit-chat' 9293 $ctx.NoExitRun.WhenUtc $ctx.LabComplete $ctx.NoExitRun 'codex' $taskNoExit 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'shared-a' 8101 $ctx.SharedARun.WhenUtc $ctx.LabShared $ctx.SharedARun 'codex' $taskSharedA 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'shared-b' 8102 $ctx.SharedBRun.WhenUtc $ctx.LabShared $ctx.SharedBRun 'codex' $taskSharedB 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'oversized-json-chat' 9799 $ctx.OversizedJsonRun.WhenUtc $ctx.LabFinal $ctx.OversizedJsonRun 'codex' $taskOverJson 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'oversized-summary-chat' 9800 $ctx.OversizedSummaryRun.WhenUtc $ctx.LabFinal $ctx.OversizedSummaryRun 'codex' $taskOverSummary 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixturePending $ctx 'fairness' 7001 $ctx.FairnessCodexRun.WhenUtc $ctx.LabFairness $ctx.FairnessCodexRun 'codex' $taskFairness 'fake-codex-thread.ps1' | Out-Null
    New-ProgressFixtureMail $ctx 'fairness' 7002 $ctx.FairnessDeepRun.WhenUtc $ctx.LabFairness $ctx.FairnessDeepRun $taskFairness
    New-ProgressFixturePending $ctx 'reuse-parent' 7201 $ctx.ReuseParentRun.WhenUtc $ctx.LabReuseParent $ctx.ReuseParentRun 'codex' $taskReuseParent 'fake-codex-thread.ps1' $now.AddSeconds(-59) | Out-Null
    Write-ProgressFixtureText (Join-Path $ctx.FinalOnlyRun.Dir 'final.txt') 'FINAL_ONLY_MARKER'
    Write-ProgressFixtureJson (Join-Path $ctx.State 'threads\last-chat\thread.jsonl') ([ordered]@{
        id = 'last-1'; utc = $ctx.LastRun.WhenUtc.AddSeconds(20).ToString('o'); from = 'system'; route = 'none'
        text = 'fixture last run'; runDir = $ctx.LastRun.Dir; sourceId = 'run:fixture-last'; status = 'done'
    })

    Add-ProgressFixtureProcess $ctx 4242 $ctx.GrandRun.WhenUtc ("powershell -File " + (Join-Path $ctx.Root 'fake-codex-thread.ps1') + ' -TaskFile ' + $taskGrand + ' -LabRoot ' + $ctx.LabGrand)
    Add-ProgressFixtureProcess $ctx 5353 $ctx.DeepRun.WhenUtc ("node fake-dsh.js -TaskFile " + $taskOrch + ' -LabRoot ' + $ctx.LabOrch)
    Add-ProgressFixtureProcess $ctx 6363 $ctx.MailRun.WhenUtc ("node fake-dsh.js -TaskFile " + $taskMail + ' -LabRoot ' + $ctx.LabOrch)
    Add-ProgressFixtureProcess $ctx 6464 $ctx.WorkerRun.WhenUtc ("node fake-dsh.js -TaskFile " + $taskWorker + ' -LabRoot ' + $ctx.LabGrand)
    Add-ProgressFixtureProcess $ctx 7373 $ctx.QuietRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskQuiet + ' -RunDir ' + $ctx.QuietRun.Dir)
    Add-ProgressFixtureProcess $ctx 8484 $ctx.StaleRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskStale + ' -RunDir ' + $ctx.StaleRun.Dir)
    Add-ProgressFixtureProcess $ctx 8585 $ctx.WrongRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + (Join-Path $ctx.Root 'other-task.md') + ' -RunDir ' + $ctx.WrongRun.Dir)
    Add-ProgressFixtureProcess $ctx 8686 $now.AddHours(-2) ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskReuse + ' -RunDir ' + $ctx.ReuseRun.Dir)
    Add-ProgressFixtureProcess $ctx 9292 $ctx.CompletedRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskComplete + ' -RunDir ' + $ctx.CompletedRun.Dir)
    Add-ProgressFixtureProcess $ctx 9393 $ctx.FailedRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskFailed + ' -RunDir ' + $ctx.FailedRun.Dir)
    Add-ProgressFixtureProcess $ctx 9595 $ctx.LastRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskLast + ' -RunDir ' + $ctx.LastRun.Dir)
    Add-ProgressFixtureProcess $ctx 9293 $ctx.NoExitRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskNoExit + ' -RunDir ' + $ctx.NoExitRun.Dir)
    Add-ProgressFixtureProcess $ctx 8101 $ctx.SharedARun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskSharedA + ' -RunDir ' + $ctx.SharedARun.Dir)
    Add-ProgressFixtureProcess $ctx 8102 $ctx.SharedBRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskSharedB + ' -RunDir ' + $ctx.SharedBRun.Dir)
    Add-ProgressFixtureProcess $ctx 8103 $ctx.SharedAChild.WhenUtc ("node fake-dsh.js -TaskFile " + $taskSharedA + ' -LabRoot ' + $ctx.LabShared) 8101
    Add-ProgressFixtureProcess $ctx 8104 $ctx.SharedBChild.WhenUtc ("node fake-dsh.js -TaskFile " + $taskSharedB + ' -LabRoot ' + $ctx.LabShared) 8102
    Add-ProgressFixtureProcess $ctx 7474 $ctx.QuietChildRun.WhenUtc ("node fake-dsh.js -TaskFile " + $taskQuiet + ' -LabRoot ' + $ctx.LabQuiet) 7373
    Add-ProgressFixtureProcess $ctx 7575 $ctx.WaitChildRun.WhenUtc ("node fake-dsh.js -TaskFile " + $taskWait + ' -LabRoot ' + $ctx.LabWait) 9191
    Add-ProgressFixtureProcess $ctx 7001 $ctx.FairnessCodexRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskFairness + ' -LabRoot ' + $ctx.LabFairness)
    Add-ProgressFixtureProcess $ctx 7002 $ctx.FairnessDeepRun.WhenUtc ("node fake-dsh.js -TaskFile " + $taskFairness + ' -LabRoot ' + $ctx.LabFairness)
    Add-ProgressFixtureProcess $ctx 7201 $now.AddSeconds(-59) ("powershell -File fake-codex-thread.ps1 -TaskFile " + $taskReuseParent + ' -LabRoot ' + $ctx.LabReuseParent)
    Add-ProgressFixtureProcess $ctx 7202 $ctx.ReuseParentChildRun.WhenUtc ("node fake-dsh.js -TaskFile " + $taskReuseParent + ' -LabRoot ' + $ctx.LabReuseParent) 7201
    Add-ProgressFixtureProcess $ctx 9696 $ctx.ReparseRun.WhenUtc ("powershell -File fake-codex-thread.ps1 -RunDir " + $ctx.ReparseRun.Dir)

    # Large and partial event files are built here so the suite stays deterministic.
    $largePath = Join-Path $ctx.LargeRun.Dir 'events.ndjson'
    $sw = New-Object IO.StreamWriter($largePath, $false, (New-Object Text.UTF8Encoding($false)))
    try {
        for ($i = 0; $i -lt 20000; $i++) {
            $sw.WriteLine('{"type":"item.completed","item":{"id":"item_' + [string]$i + '","type":"command_execution","command":"LARGE_COMMAND_MARKER","aggregated_output":"LARGE_STDOUT_MARKER","exit_code":0,"status":"completed"}}')
        }
        $sw.WriteLine('{"type":"item.completed","item":{"id":"item_tail","type":"agent_message","text":"LARGE_TAIL_MARKER"}}')
    } finally { $sw.Dispose() }
    Set-ProgressFixtureTime $largePath $now.AddSeconds(-10)

    $partialPath = Join-Path $ctx.PartialRun.Dir 'events.ndjson'
    $first = '{"type":"item.completed","item":{"id":"item_p1","type":"agent_message","text":"PUBLIC-PARTIAL-FIRST"}}' + "`n"
    $second = '{"type":"item.completed","item":{"id":"item_p2","type":"agent_message","text":"PARTIAL_SECOND_MARKER"}}'
    [IO.File]::WriteAllText($partialPath, $first + $second, (New-Object Text.UTF8Encoding($false)))

    # Fairness regression: an older still-active Codex run with a stable run-start
    # timestamp, then a much newer DeepSeek run with far more events.
    $fairPath = Join-Path $ctx.FairnessDeepRun.Dir 'events.ndjson'
    $fair = New-Object Text.StringBuilder
    for ($i = 0; $i -lt 60; $i++) {
        $stamp = $now.AddMinutes(-1).AddSeconds($i).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        $tool = $(if (($i % 2) -eq 0) { 'pwsh' } else { 'read' })
        [void]$fair.AppendLine('{"utc":"' + $stamp + '","type":"tool_call","callId":"fair-' + [string]$i + '","tool":"' + $tool + '","input":"RAW_FAIRNESS_INPUT"}')
    }
    [IO.File]::WriteAllText($fairPath, $fair.ToString(), (New-Object Text.UTF8Encoding($false)))
    Set-ProgressFixtureTime $fairPath $now.AddMinutes(-1)

    $padding = ('x' * 70000)
    Write-ProgressFixtureText (Join-Path $ctx.OversizedJsonRun.Dir 'run.json') ('{"provider":"codex","ok":true,"exitCode":0,"padding":"' + $padding + '"}')
    [IO.File]::WriteAllText((Join-Path $ctx.OversizedSummaryRun.Dir 'summary.txt'), ("exit: 0`n" + $padding), (New-Object Text.UTF8Encoding($false)))
    $tablePath = Join-Path $ctx.Root 'process-table.json'
    Write-ProgressFixtureJson $tablePath @($ctx.Table)
    $env:ORCH_TEST_CHAT_OPS_PROCESS_TABLE = $tablePath
    $ctx | Add-Member -NotePropertyName ProcessTablePath -NotePropertyValue $tablePath
    $ctx | Add-Member -NotePropertyName Now -NotePropertyValue $now

    # Junctions prove reparse refusal without touching the real lab.
    $null = cmd.exe /c ('mklink /J "' + $ctx.ReparseLink + '" "' + $ctx.LabReparseReal + '"') 2>&1
    if ($LASTEXITCODE -ne 0) { throw 'fixture could not create the lab reparse junction' }
    $stateLink = Join-Path $Root 'state-link'
    $null = cmd.exe /c ('mklink /J "' + $stateLink + '" "' + $ctx.State + '"') 2>&1
    if ($LASTEXITCODE -ne 0) { throw 'fixture could not create the state reparse junction' }
    $ctx | Add-Member -NotePropertyName StateLink -NotePropertyValue $stateLink
    $taskReparse = New-ProgressFixtureTask $ctx 'reparse-chat'
    New-ProgressFixturePending $ctx 'reparse-chat' 9696 $ctx.ReparseRun.WhenUtc $ctx.ReparseLink $ctx.ReparseRun 'codex' $taskReparse 'fake-codex-thread.ps1' | Out-Null
    return $ctx
}
