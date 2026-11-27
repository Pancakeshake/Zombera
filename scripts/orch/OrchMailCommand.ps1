# OrchMailCommand.ps1 - `orch msg` and the shared resume-delivery logic.
# Windows PowerShell 5.1 only. A resume starts only through Invoke-DeepSeek.ps1.

. (Join-Path $PSScriptRoot 'OrchMailbox.ps1')
. (Join-Path $PSScriptRoot 'OrchManagerBudget.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageLive.ps1')
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\BridgeProcess.ps1')

# Modules owned by other units. Guarded so this file still loads while they land, and a
# loading sentinel breaks the dot-source cycle when one of them loads this file too.
if ($null -eq $script:OrchMailCommandLoading) {
    $script:OrchMailCommandLoading = $true
    try {
        $threadsPath = Join-Path $PSScriptRoot 'OrchMailThreads.ps1'
        if ((Test-Path -LiteralPath $threadsPath) -and
            -not (Test-Path function:Test-OrchMailThreadId)) { . $threadsPath }
        $agentsPath = Join-Path $PSScriptRoot 'OrchAgents.ps1'
        if ((Test-Path -LiteralPath $agentsPath) -and
            -not (Test-Path function:Test-OrchAgentActor)) { . $agentsPath }
    } finally { $script:OrchMailCommandLoading = $false }
}

if (-not (Test-Path function:New-OrchOutput)) {
    function New-OrchOutput { param($Text, $Data) return [pscustomobject]@{ Text = $Text; Data = $Data } }
}

# Thin adapters over the OrchAgents contract. They fall back only when the module is not
# present at all; a roster or stop-flag error is not swallowed.
function Test-OrchMailCommandAgentActor {
    param([string] $Root, [string] $Actor)
    if ([string]::IsNullOrWhiteSpace($Actor)) { return $false }
    if (-not (Test-Path function:Test-OrchAgentActor)) { return $false }
    return [bool](Test-OrchAgentActor -Root $Root -Actor $Actor)
}

function Get-OrchMailCommandAgentKind {
    param([string] $Root, [string] $Address)
    if ([string]::IsNullOrWhiteSpace($Address)) { return '' }
    if (-not (Test-Path function:Get-OrchAgentEntry)) { return '' }
    $entry = Get-OrchAgentEntry -Root $Root -Address $Address
    if ($null -eq $entry) { return '' }
    return [string]$entry.kind
}

function Get-OrchMailCommandStopInfo {
    param([string] $Root)
    if (-not (Test-Path function:Get-OrchAgentStopInfo)) { return $null }
    return (Get-OrchAgentStopInfo -Root $Root)
}

function Get-OrchMailCommandResumeCap {
    param([string] $Root)
    if (-not (Test-Path function:Get-OrchAgentResumeLimit)) { return 5 }
    $limit = Get-OrchAgentResumeLimit -Root $Root
    if ($null -eq $limit) { return 5 }
    return [int]$limit
}

function Get-OrchMailAddressForRun {
    param([string] $RunDir)
    $path = Join-Path $RunDir 'address.txt'
    if (-not [IO.File]::Exists($path)) { return '' }
    try {
        $address = ([IO.File]::ReadAllText($path)).Trim()
        if (Test-OrchMailAddress $address -AllowOrchestrator) { return $address }
    } catch { }
    return ''
}

function Start-OrchMailBridge {
    param([string] $Root, [string] $Address, $Session, [string] $TaskFile, [string] $DshEntry)
    if (-not (Test-Path function:Assert-OrchTestProviderExecutor)) {
        . (Join-Path $PSScriptRoot 'OrchTestProviderGuard.ps1')
    }
    # Test-state-only tripwire: a lost fake must fail before spawning a bridge or provider.
    if ((Test-Path function:Test-OrchUnderTestState) -and (Test-OrchUnderTestState $Root)) {
        $trip = [string]$env:ORCH_TEST_MAIL_BRIDGE_TRIPWIRE
        if (-not [string]::IsNullOrWhiteSpace($trip)) {
            try { [IO.File]::WriteAllText($trip, "real Start-OrchMailBridge was called`r`n", (New-Object Text.UTF8Encoding($false))) } catch { }
            throw 'test tripwire: real Start-OrchMailBridge was called'
        }
    }
    # Existing policy: a blank executor may come from ORCH_MAIL_DSH_ENTRY only in a
    # test-state store. Production blank stays blank and the real store is allowed.
    if ([string]::IsNullOrWhiteSpace($DshEntry) -and
        (Test-Path function:Test-OrchUnderTestState) -and
        (Test-OrchUnderTestState $Root)) {
        $DshEntry = [string]$env:ORCH_MAIL_DSH_ENTRY
    }
    $bridge = Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\Invoke-DeepSeek.ps1'
    $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge, '-TaskFile', $TaskFile,
        '-Address', $Address, '-StateRoot', $Root, '-ResultJson', '-MaxFinalChars', '600')
    $freshSession = [bool]$Session.fresh -or [string]::IsNullOrWhiteSpace([string]$Session.sessionId)
    if (-not $freshSession) { $hostArgs += @('-SessionId', [string]$Session.sessionId) }
    if (-not [string]::IsNullOrWhiteSpace([string]$Session.labRoot)) { $hostArgs += @('-LabRoot', [string]$Session.labRoot) }
    else { $hostArgs += '-Live' }
    if (-not [string]::IsNullOrWhiteSpace([string]$Session.workDir)) { $hostArgs += @('-WorkDir', [string]$Session.workDir) }
    if (-not [string]::IsNullOrWhiteSpace($DshEntry)) { $hostArgs += @('-DshEntry', $DshEntry) }
    $mailTimeout = 900
    if ($env:ORCH_MAIL_TIMEOUT_SEC -match '^\d+$' -and [int]$env:ORCH_MAIL_TIMEOUT_SEC -gt 0) {
        $mailTimeout = [int]$env:ORCH_MAIL_TIMEOUT_SEC
    }
    $hostArgs += @('-TimeoutSec', [string]$mailTimeout)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = ($hostArgs | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
    $psi.WorkingDirectory = $Root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    try {
        $null = Assert-OrchTestProviderExecutor -Root $Root -Provider 'deepseek' -ExecutorPath $DshEntry
        $null = $p.Start()
    } catch {
        try { $p.Dispose() } catch { }
        throw
    }
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $lock = Enter-OrchLock $Root
    try { Set-OrchMailActive $Root $Address $p.Id -Process $p }
    finally { Exit-OrchLock $lock }
    $null = $p.WaitForExit()
    $out = ''; $err = ''
    try { if ($outTask.Wait(60000)) { $out = $outTask.Result } } catch { }
    try { if ($errTask.Wait(60000)) { $err = $errTask.Result } } catch { }
    $lock = Enter-OrchLock $Root
    try { Clear-OrchMailActive $Root $Address $p.Id }
    finally { Exit-OrchLock $lock }
    $record = $null
    $line = @($out -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1)
    if ($line.Count -gt 0) { try { $record = ConvertFrom-Json $line[0] } catch { } }
    return [pscustomobject]@{
        ExitCode = $(if ($p.HasExited) { $p.ExitCode } else { -1 })
        Stdout = $out; Stderr = $err; Record = $record
        RunDir = $(if ($null -ne $record -and $null -ne $record.PSObject.Properties['runDir']) { [string]$record.runDir } else { '' })
    }
}

function Add-OrchMailResumeLimit {
    param([string] $Root, [string] $Address, [int] $Count)
    $line = (Get-OrchMailUtc) + ' resume-limit address=' + $Address + ' consecutive=' + $Count + "`r`n"
    try {
        $dir = Get-OrchMailAddressRoot $Root $Address
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $lock = Enter-OrchLock $Root
        try { [IO.File]::AppendAllText((Join-Path $dir 'resume-limit.log'), $line, (New-Object Text.UTF8Encoding($false))) }
        finally { Exit-OrchLock $lock }
    } catch { }
    Add-OrchMailEvent $Root 'mail.failed' ([ordered]@{ id = 'resume-limit'; to = $Address; reason = 'resume-limit'; count = $Count })
}

function Set-OrchMailDeliveredRun {
    param([string] $Root, [string] $Address, [object[]] $Paths, [string] $RunDir)
    $lock = Enter-OrchLock $Root
    try {
        foreach ($path in @($Paths)) {
            if (-not [IO.File]::Exists($path)) { continue }
            $read = Read-OrchMailMessageFile $path
            if (-not $read.Ok) { continue }
            $m = ConvertTo-OrchMailOrdered $read.Message
            $m.status = 'delivered'
            if ([string]::IsNullOrWhiteSpace([string]$m.deliveredUtc)) { $m.deliveredUtc = (Get-OrchMailUtc) }
            if (-not [string]::IsNullOrWhiteSpace($RunDir)) { $m.runDir = $RunDir }
            Write-OrchMailMessageFile $path $m
        }
    } finally { Exit-OrchLock $lock }
}

function Resume-OrchMailAddress {
    param([string] $Root, [string] $Address, [string] $DshEntry = '', [string] $IgnoreRunDir = '')
    # Test seam: Claude returns here, before the session read, lock, active/session writes and
    # Start-OrchMailBridge, so a test can prove the DeepSeek launcher is never called.
    if ((Get-OrchMailCommandAgentKind $Root $Address) -eq 'claude') { return 'claude queued' }
    if ((Get-OrchMailConsumerProvider $Root $Address) -eq 'codex') { return 'codex queued' }
    $stopInfo = Get-OrchMailCommandStopInfo $Root
    if ($null -ne $stopInfo -and [bool]$stopInfo.Stopped) { return 'stopped' }
    $session = Get-OrchMailSession $Root $Address
    $freshSession = $null -ne $session -and ([bool]$session.fresh -or [string]::IsNullOrWhiteSpace([string]$session.sessionId))
    if ($null -eq $session -or (-not $freshSession -and [string]::IsNullOrWhiteSpace([string]$session.sessionId))) { return 'no session' }
    $limit = 0
    $resumeCap = Get-OrchMailCommandResumeCap $Root
    $lock = Enter-OrchLock $Root
    try {
        # Re-check under the Root lock: a replacement can arrive after the caller's outer
        # snapshot, and two delivery callers must not both claim. Live/uncertain never move
        # mail, write the placeholder, or start a provider.
        $claim = Get-OrchMailRunStatus $Root $Address $IgnoreRunDir
        if ($claim.State -eq 'live') { return 'live' }
        if ($claim.State -eq 'uncertain') { return 'uncertain' }
        Repair-OrchMailInbox $Root $Address
        $items = @(Get-OrchMailFolderItems $Root $Address 'inbox')
        if ($items.Count -eq 0) { return 'empty' }
        $budget = Test-OrchManagerResumeBudget $Root $Address
        if (-not $budget.ok) {
            $question = "Manager budget refused: $($budget.reason). Raise the limit, or accept the pause?"
            $null = Add-OrchManagerDecisionLocked $Root 'budget-resumes' $question 'manager-budget'
            return 'resume-budget'
        }
        $state = Get-OrchMailResumeState $Root $Address
        if ([int]$state.consecutive -ge $resumeCap) {
            $limit = [int]$state.consecutive + 1
        } else {
            $paths = @()
            foreach ($item in $items) { $paths += (Move-OrchMailMessage $Root $item 'delivered') }
            Set-OrchMailResumeState $Root $Address ([int]$state.consecutive + 1)
            Set-OrchMailActive $Root $Address $PID -Resuming
            $text = Get-OrchMailResumeText $Address $items
            if ($freshSession -and -not [string]::IsNullOrWhiteSpace([string]$session.taskFile) -and [IO.File]::Exists([string]$session.taskFile)) {
                try {
                    $brief = [IO.File]::ReadAllText([string]$session.taskFile, [Text.Encoding]::UTF8)
                    $text = $brief.TrimEnd() + "`r`n`r`n# New messages`r`n" + $text
                } catch { }
            }
            $targetDir = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'delivered'
            $taskFile = Join-Path $targetDir (([string]$items[0].Message.id) + '.task.md')
            [IO.File]::WriteAllText($taskFile, $text, (New-Object Text.UTF8Encoding($false)))
        }
    } finally { Exit-OrchLock $lock }
    if ($limit -gt 0) {
        Add-OrchMailResumeLimit $Root $Address $limit
        return 'resume-limit'
    }

    $run = Start-OrchMailBridge $Root $Address $session $taskFile $DshEntry
    if ($run.RunDir -and [int]$run.ExitCode -eq 0) {
        Set-OrchMailDeliveredRun $Root $Address $paths $run.RunDir
        foreach ($path in @($paths)) {
            $read = Read-OrchMailMessageFile $path
            if ($read.Ok) {
                Add-OrchMailEvent $Root 'mail.delivered' ([ordered]@{ id = [string]$read.Message.id; to = $Address; runDir = $run.RunDir })
            }
        }
        return 'delivered'
    }
    foreach ($path in @($paths)) {
        if (-not [IO.File]::Exists($path)) { continue }
        $read = Read-OrchMailMessageFile $path
        if (-not $read.Ok) { continue }
        $item = [pscustomobject]@{ Message = $read.Message; Path = $path; Address = $Address; Folder = 'delivered' }
        $null = Move-OrchMailMessage $Root $item 'failed' "resume launch failed (exit $($run.ExitCode))"
        Add-OrchMailEvent $Root 'mail.failed' ([ordered]@{ id = [string]$read.Message.id; to = $Address; reason = 'resume launch failed' })
    }
    return "resume failed (exit $($run.ExitCode))"
}

function Invoke-OrchMailDeliver {
    param([string] $Root, [string] $To = '', [string] $IgnoreRunDir = '', [string] $DshEntry = '', [string] $Actor = '')
    if (-not [string]::IsNullOrWhiteSpace($To)) { Assert-OrchMailAddress $To -AllowOrchestrator | Out-Null }
    $addresses = if ([string]::IsNullOrWhiteSpace($To)) { @(Get-OrchMailAddresses $Root) } else { @($To) }
    $lines = @()
    foreach ($address in @($addresses)) {
        $lock = Enter-OrchLock $Root
        try {
            Repair-OrchMailInbox $Root $address
            $counts = Get-OrchMailCounts $Root $address
        } finally { Exit-OrchLock $lock }
        if ($counts.pending -eq 0) { continue }
        if ($address -ceq 'orchestrator') {
            $lines += "orchestrator: never auto-delivered, pending=$($counts.pending)"
            continue
        }
        if ((Get-OrchMailCommandAgentKind $Root $address) -eq 'claude') {
            $lines += "${address}: claude queued, not woken pending=$($counts.pending)"
            continue
        }
        if ((Get-OrchMailConsumerProvider $Root $address) -eq 'codex') {
            $lines += "${address}: codex queued, not woken pending=$($counts.pending)"
            continue
        }
        $stopInfo = Get-OrchMailCommandStopInfo $Root
        if ($null -ne $stopInfo -and [bool]$stopInfo.Stopped) {
            $lines += "${address}: stopped ($($stopInfo.Reason))"
            continue
        }
        $session = Get-OrchMailSession $Root $address
        $freshSession = $null -ne $session -and ([bool]$session.fresh -or [string]::IsNullOrWhiteSpace([string]$session.sessionId))
        if ($null -eq $session -or (-not $freshSession -and [string]::IsNullOrWhiteSpace([string]$session.sessionId))) {
            $lines += "${address}: no session, pending=$($counts.pending)"
            continue
        }
        $status = Get-OrchMailRunStatus $Root $address $IgnoreRunDir
        if ($status.State -eq 'uncertain') {
            # A live PID with no provable identity is neither "live" nor safe to stop; an
            # automatic resume here would duplicate a worker we cannot identify.
            $lines += "${address}: uncertain recorded identity, pending=$($counts.pending); not resumed"
            continue
        }
        if ($status.State -eq 'live' -and $counts.urgent -eq 0) {
            $lines += "${address}: live, pending=$($counts.pending)"
            continue
        }
        if ($status.State -eq 'live') {
            $procId = [int]$status.Pid
            $stopped = @(Stop-OrchMailLiveRun $Root $address $session $procId $status.Record ([string]$status.Identity))
            if ($stopped.Count -eq 0) {
                $lines += "${address}: urgent-stop skipped (no verified tree stop), pending=$($counts.pending); not resumed"
                continue
            }
            $lines += "${address}: urgent-stop pid=$procId stopped=$($stopped.Count)"
        } elseif ($status.State -in @('dead', 'reused') -and $status.Source -eq 'active') {
            # The recorded worker is gone or its PID belongs to someone else now. Clear
            # only that exact snapshot so normal dispatch can resume without a stop.
            Clear-OrchMailActive $Root $address -ExpectedRecord $status.Record
        }
        $result = Resume-OrchMailAddress $Root $address $DshEntry $IgnoreRunDir
        $lines += "${address}: $result"
    }
    if ($lines.Count -eq 0) { $lines += 'mail: nothing to deliver' }
    return (New-OrchOutput ($lines -join "`r`n") ([ordered]@{ lines = @($lines) }))
}

function Invoke-OrchMailSend {
    param($Parsed, [string] $Root, [string] $Actor = '')
    $to = Require-OrchOpt $Parsed 'to'
    Assert-OrchMailAddress $to -AllowOrchestrator | Out-Null
    $words = Get-OrchOpt $Parsed 'words'
    $wordsFile = Get-OrchOpt $Parsed 'wordsfile'
    if (($null -eq $words -and $null -eq $wordsFile) -or ($null -ne $words -and $null -ne $wordsFile)) {
        Throw-Orch 3 'usage: exactly one of -Words or -WordsFile is required'
    }
    if ($null -ne $wordsFile) {
        if (-not [IO.File]::Exists($wordsFile)) { Throw-Orch 3 "mail: words file does not exist: $wordsFile" }
        $words = [IO.File]::ReadAllText($wordsFile, [Text.Encoding]::UTF8)
    }
    $fromOpt = [string](Get-OrchOpt $Parsed 'from')
    $actor = [string]$Actor
    if (Test-OrchMailCommandAgentActor $Root $actor) {
        if (-not [string]::IsNullOrWhiteSpace($fromOpt) -and $fromOpt -cne $actor) {
            Throw-Orch 2 "refused: agent $actor cannot send as $fromOpt"
        }
        $from = $actor
    } elseif (-not [string]::IsNullOrWhiteSpace($fromOpt)) {
        $from = $fromOpt
        if ((Test-OrchMailCommandAgentActor $Root $from) -and
            ([string]::IsNullOrWhiteSpace($actor) -or $actor -cne $from)) {
            $actor = $from
        }
        if (-not [string]::IsNullOrWhiteSpace($actor) -and $actor -cne $from) {
            Throw-Orch 2 "refused: non-agent actor $actor cannot send as $from"
        }
    } else {
        $from = if (-not [string]::IsNullOrWhiteSpace($actor)) { $actor } else { 'user' }
    }
    $urgent = ((Get-OrchOpt $Parsed 'urgent') -eq 'true')
    $replyTo = [string](Get-OrchOpt $Parsed 'replyto')
    $thread = [string](Get-OrchOpt $Parsed 'thread')
    $id = Send-OrchMailMessage -Root $Root -From $from -To $to -Text $words -Urgent $urgent `
        -ReplyTo $replyTo -Thread $thread -Actor $actor
    $data = [ordered]@{ id = $id; to = $to; from = $from; thread = $thread }
    if ([string]::IsNullOrWhiteSpace([string]$data.thread)) { $data.thread = "dm-$from-to-$to" }
    try {
        $path = Join-Path (Join-Path (Get-OrchMailAddressRoot $Root $to) 'inbox') ($id + '.json')
        if ([IO.File]::Exists($path)) {
            $read = Read-OrchMailMessageFile $path
            if ($read.Ok) {
                $m = $read.Message
                if ($null -ne $m.PSObject.Properties['thread'] -and -not [string]::IsNullOrWhiteSpace([string]$m.thread)) {
                    $data.thread = [string]$m.thread
                }
                foreach ($name in 'turn', 'tokens', 'from', 'to') {
                    if ($null -ne $m.PSObject.Properties[$name]) { $data[$name] = $m.$name }
                }
            }
        }
    } catch { }
    return (New-OrchOutput $id $data)
}

function Invoke-OrchMailList {
    param($Parsed, [string] $Root)
    $to = Get-OrchOpt $Parsed 'to'
    if (-not [string]::IsNullOrWhiteSpace($to)) { Assert-OrchMailAddress $to -AllowOrchestrator | Out-Null }
    $addresses = if ([string]::IsNullOrWhiteSpace($to)) { @(Get-OrchMailAddresses $Root) } else { @($to) }
    $lines = @()
    $data = @()
    foreach ($address in @($addresses)) {
        $lock = Enter-OrchLock $Root
        try { $c = Get-OrchMailCounts $Root $address -Repair }
        finally { Exit-OrchLock $lock }
        $latest = @($c.latest)
        $lines += "address=$address pending=$($c.pending) delivered=$($c.delivered) failed=$($c.failed) urgent=$($c.urgent) latest=$($latest -join ',')"
        $data += [pscustomobject]$c
    }
    if ($lines.Count -eq 0) { $lines += '(no mail)' }
    return (New-OrchOutput $lines ([ordered]@{ mail = @($data) }))
}

function Invoke-OrchMailRead {
    param($Parsed, [string] $Root)
    $id = Require-OrchOpt $Parsed 'id'
    $item = Get-OrchMailMessageById $Root $id
    if ($null -eq $item) { Throw-Orch 2 "mail: no message with id $id" }
    $json = ConvertTo-Json -InputObject $item.Message -Compress -Depth 8
    return (New-OrchOutput $json $item.Message)
}

# `orch msg` accepts GNU-style double-dash options: --thread id, --reply-to=id, --urgent.
# ConvertTo-OrchArgs only knows single-dash names, so normalize before parsing it.
function ConvertTo-OrchMailCommandTokens {
    param([string[]] $Tokens)
    if ($null -eq $Tokens) { return @() }
    $out = New-Object 'System.Collections.Generic.List[string]'
    foreach ($token in @($Tokens)) {
        $t = [string]$token
        if ($t -match '^--([A-Za-z][A-Za-z0-9-]*)=(.*)$') {
            $out.Add('-' + ($matches[1].ToLowerInvariant() -replace '-', ''))
            $out.Add([string]$matches[2])
        } elseif ($t -match '^--([A-Za-z][A-Za-z0-9-]*)$') {
            $out.Add('-' + ($matches[1].ToLowerInvariant() -replace '-', ''))
        } else {
            $out.Add($t)
        }
    }
    return @($out.ToArray())
}

function Set-OrchMailCommandPositionalTo {
    param($Parsed)
    if ($null -eq $Parsed -or @($Parsed.Positionals).Count -eq 0) { return }
    $first = [string]@($Parsed.Positionals)[0]
    if ([string]::IsNullOrWhiteSpace($first)) { return }
    if ($Parsed.Options.ContainsKey('to')) {
        if ([string]$Parsed.Options['to'] -cne $first) {
            Throw-Orch 3 "usage: -To $($Parsed.Options['to']) conflicts with positional address $first"
        }
        return
    }
    $Parsed.Options['to'] = $first
}

function Invoke-OrchMailCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor = '')
    $parsed = ConvertTo-OrchArgs (ConvertTo-OrchMailCommandTokens $Tokens)
    if ($Verb -eq 'send') { Set-OrchMailCommandPositionalTo $parsed }
    switch ($Verb) {
        'send' { return (Invoke-OrchMailSend $parsed $Root $Actor) }
        'list' { return (Invoke-OrchMailList $parsed $Root) }
        'read' { return (Invoke-OrchMailRead $parsed $Root) }
        'deliver' { return (Invoke-OrchMailDeliver $Root (Get-OrchOpt $parsed 'to') '' $env:ORCH_MAIL_DSH_ENTRY $Actor) }
        default { Throw-Orch 3 "usage: unknown msg verb '$Verb'" }
    }
}
