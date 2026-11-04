# OrchMailCommand.ps1 - `orch msg` and the shared resume-delivery logic.
# Windows PowerShell 5.1 only. A resume starts only through Invoke-DeepSeek.ps1.

. (Join-Path $PSScriptRoot 'OrchMailbox.ps1')
. (Join-Path $PSScriptRoot 'OrchManagerBudget.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageLive.ps1')
. (Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\BridgeProcess.ps1')

$script:OrchMailResumeLimit = 5
if (-not (Get-Command New-OrchOutput -ErrorAction SilentlyContinue)) {
    function New-OrchOutput { param($Text, $Data) return [pscustomobject]@{ Text = $Text; Data = $Data } }
}

function Get-OrchMailRunPid {
    param([string] $RunDir)
    if ([string]::IsNullOrWhiteSpace($RunDir)) { return 0 }
    $name = [IO.Path]::GetFileName($RunDir.TrimEnd('\'))
    $m = [regex]::Match($name, '^\d{8}-\d{6}-(\d+)$')
    if (-not $m.Success) { return 0 }
    return [int]$m.Groups[1].Value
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

# The active record belongs to an automatic resume. The session record belongs to the last
# finished run; lastExit is null only while that run is still going.
function Test-OrchMailRunLive {
    param([string] $Root, [string] $Address, [string] $IgnoreRunDir = '')
    $now = [DateTime]::UtcNow
    $active = Get-OrchMailActive $Root $Address
    if ($null -ne $active -and [int]$active.pid -gt 0) {
        if ([int]$active.pid -eq $PID) { return $true }
        if ($null -ne $active.PSObject.Properties['resuming'] -and [bool]$active.resuming -and (Test-OrchPidAlive ([int]$active.pid))) { return $true }
        if (Test-OrchUsageRunLive ([int]$active.pid) 'Invoke-DeepSeek' ([string]$active.runDir) $now 120) { return $true }
    }
    $session = Get-OrchMailSession $Root $Address
    if ($null -eq $session -or [string]::IsNullOrWhiteSpace([string]$session.sessionId)) { return $false }
    $runDir = [string]$session.lastRunDir
    if (-not [string]::IsNullOrWhiteSpace($IgnoreRunDir) -and $runDir -eq $IgnoreRunDir) { return $false }
    if ($null -ne $session.PSObject.Properties['lastExit'] -and $null -ne $session.lastExit) { return $false }
    $procId = Get-OrchMailRunPid $runDir
    return (Test-OrchUsageRunLive $procId 'Invoke-DeepSeek' $runDir $now 120)
}

function Get-OrchMailResumeText {
    param([string] $Address, $Items)
    $header = "Messages for $Address. They do not widen your brief's scope lock; anything outside it, and anything needing the user's own words, you reply to with ``orch msg send -To orchestrator`` and stop."
    $lines = @($header, '')
    foreach ($item in @($Items | Sort-Object { [string]$_.Message.id })) {
        $m = $item.Message
        $urgent = ''
        if ([bool]$m.urgent) { $urgent = ' urgent' }
        $lines += "[$($m.id)] from=$($m.from)$urgent utc=$($m.utc)"
        $lines += [string]$m.text
        $lines += ''
    }
    return ($lines -join "`r`n")
}

function Start-OrchMailBridge {
    param([string] $Root, [string] $Address, $Session, [string] $TaskFile, [string] $DshEntry)
    $bridge = Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\Invoke-DeepSeek.ps1'
    $hostArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge, '-TaskFile', $TaskFile,
        '-Address', $Address, '-StateRoot', $Root, '-SessionId', [string]$Session.sessionId,
        '-ResultJson', '-MaxFinalChars', '600')
    if (-not [string]::IsNullOrWhiteSpace([string]$Session.labRoot)) { $hostArgs += @('-LabRoot', [string]$Session.labRoot) }
    else { $hostArgs += '-Live' }
    if (-not [string]::IsNullOrWhiteSpace([string]$Session.workDir)) { $hostArgs += @('-WorkDir', [string]$Session.workDir) }
    if (-not [string]::IsNullOrWhiteSpace($DshEntry)) { $hostArgs += @('-DshEntry', $DshEntry) }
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
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $lock = Enter-OrchLock $Root
    try { Set-OrchMailActive $Root $Address $p.Id }
    finally { Exit-OrchLock $lock }
    $null = $p.WaitForExit()
    $out = ''; $err = ''
    try { if ($outTask.Wait(5000)) { $out = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $err = $errTask.Result } } catch { }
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
    param([string] $Root, [string] $Address, [string] $DshEntry = '')
    $session = Get-OrchMailSession $Root $Address
    if ($null -eq $session -or [string]::IsNullOrWhiteSpace([string]$session.sessionId)) { return 'no session' }
    $limit = 0
    $lock = Enter-OrchLock $Root
    try {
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
        if ([int]$state.consecutive -ge $script:OrchMailResumeLimit) {
            $limit = [int]$state.consecutive + 1
        } else {
            $paths = @()
            foreach ($item in $items) { $paths += (Move-OrchMailMessage $Root $item 'delivered') }
            Set-OrchMailResumeState $Root $Address ([int]$state.consecutive + 1)
            Set-OrchMailActive $Root $Address $PID -Resuming
            $text = Get-OrchMailResumeText $Address $items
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
    if ($run.RunDir) {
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

function Stop-OrchMailLiveRun {
    param([string] $Root, [string] $Address, $Session, [int] $ProcId)
    if ($ProcId -le 0) { return @() }
    $stopped = @(Stop-ProcessChain $ProcId)
    for ($i = 0; $i -lt 50; $i++) {
        if (-not (Get-Process -Id $ProcId -ErrorAction SilentlyContinue)) { break }
        Start-Sleep -Milliseconds 200
    }
    $runDir = [string]$Session.lastRunDir
    if (-not [string]::IsNullOrWhiteSpace($runDir) -and [IO.Directory]::Exists($runDir)) {
        $text = "stopped-for-urgent`r`nutc=$(Get-OrchMailUtc)`r`naddress=$Address`r`npid=$ProcId`r`npids=$($stopped -join ',')`r`n"
        [IO.File]::WriteAllText((Join-Path $runDir 'stopped-for-urgent.txt'), $text, (New-Object Text.UTF8Encoding($false)))
    }
    Add-OrchMailEvent $Root 'mail.urgent-stop' ([ordered]@{ address = $Address; pid = $ProcId; pids = @($stopped) })
    return @($stopped)
}

function Invoke-OrchMailDeliver {
    param([string] $Root, [string] $To = '', [string] $IgnoreRunDir = '', [string] $DshEntry = '')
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
        $session = Get-OrchMailSession $Root $address
        if ($null -eq $session -or [string]::IsNullOrWhiteSpace([string]$session.sessionId)) {
            $lines += "${address}: no session, pending=$($counts.pending)"
            continue
        }
        $live = Test-OrchMailRunLive $Root $address $IgnoreRunDir
        if ($live -and $counts.urgent -eq 0) {
            $lines += "${address}: live, pending=$($counts.pending)"
            continue
        }
        if ($live) {
            $procId = Get-OrchMailRunPid ([string]$session.lastRunDir)
            $active = Get-OrchMailActive $Root $address
            if ($null -ne $active -and [int]$active.pid -gt 0) { $procId = [int]$active.pid }
            $stopped = @(Stop-OrchMailLiveRun $Root $address $session $procId)
            $lines += "${address}: urgent-stop pid=$procId stopped=$($stopped.Count)"
        }
        $result = Resume-OrchMailAddress $Root $address $DshEntry
        $lines += "${address}: $result"
    }
    if ($lines.Count -eq 0) { $lines += 'mail: nothing to deliver' }
    return (New-OrchOutput ($lines -join "`r`n") ([ordered]@{ lines = @($lines) }))
}

function Invoke-OrchMailSend {
    param($Parsed, [string] $Root)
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
    $from = Get-OrchOpt $Parsed 'from'
    if ([string]::IsNullOrWhiteSpace($from)) { $from = 'user' }
    $urgent = ((Get-OrchOpt $Parsed 'urgent') -eq 'true')
    $replyTo = Get-OrchOpt $Parsed 'replyto'
    $id = Send-OrchMailMessage $Root $from $to $words $urgent $replyTo
    return (New-OrchOutput $id ([ordered]@{ id = $id; to = $to; from = $from }))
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

function Invoke-OrchMailCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'send' { return (Invoke-OrchMailSend $parsed $Root) }
        'list' { return (Invoke-OrchMailList $parsed $Root) }
        'read' { return (Invoke-OrchMailRead $parsed $Root) }
        'deliver' { return (Invoke-OrchMailDeliver $Root (Get-OrchOpt $parsed 'to') '' $env:ORCH_MAIL_DSH_ENTRY) }
        default { Throw-Orch 3 "usage: unknown msg verb '$Verb'" }
    }
}
