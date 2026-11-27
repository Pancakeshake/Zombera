if (-not (Test-Path function:Get-OrchJobsRootPath) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchManager.ps1 - the router tick: packet, resumed session, parsed whitelist, shadow.
# Windows PowerShell 5.1 only. This file never trusts model text as a command.

if (-not (Test-Path function:Invoke-OrchRouterFleetTick)) { . (Join-Path $PSScriptRoot 'OrchRouterFleet.ps1') }
if (-not (Test-Path function:Stop-OrchProcessTree)) { . (Join-Path $PSScriptRoot 'OrchProcessTree.ps1') }

function Add-OrchManagerEvent {
    param([string] $Root, [string] $Command, [hashtable] $Fields, [string] $Actor = 'orchestrator')
    $work = {
        param($state, $events)
        $draft = [ordered]@{ cmd = $Command }
        foreach ($k in $Fields.Keys) { $draft[$k] = $Fields[$k] }
        return $draft
    }.GetNewClosure()
    return (Invoke-OrchMutation -Root $Root -Actor $Actor -Build $work)
}

function Stop-OrchManagerProcessTree {
    param([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue)
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}

function Invoke-OrchManagerSession {
    param([string] $Root, [string] $Address, [string] $TaskFile, [string] $DshEntry = '')
    $session = Get-OrchMailSession $Root $Address
    if ($null -eq $session -or [string]::IsNullOrWhiteSpace([string]$session.sessionId)) {
        return [pscustomobject]@{ ok = $false; error = "no $Address session.json"; record = $null; exit = -1 }
    }
    $lab = [string]$session.labRoot
    # Never fall back to -Live: an unguarded manager writes into the state root (inside the
    # protected A:\Zombera repo) and resumes the dsh session from the wrong workspace.
    if ([string]::IsNullOrWhiteSpace($lab)) {
        return [pscustomobject]@{ ok = $false; error = "no labRoot in $Address session.json; run orch manager seed"; record = $null; exit = -1 }
    }
    if (-not [IO.Directory]::Exists($lab)) {
        return [pscustomobject]@{ ok = $false; error = "session labRoot does not exist: $lab"; record = $null; exit = -1 }
    }
    $bridge = Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\Invoke-DeepSeek.ps1'
    $args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge, '-TaskFile', $TaskFile,
        '-SessionId', [string]$session.sessionId, '-Address', $Address, '-StateRoot', $Root,
        '-ResultJson', '-MaxFinalChars', '20000', '-LabRoot', $lab)
    if (-not [string]::IsNullOrWhiteSpace([string]$session.workDir)) { $args += @('-WorkDir', [string]$session.workDir) }
    if ([string]::IsNullOrWhiteSpace($DshEntry)) { $DshEntry = $env:ORCH_MANAGER_DSH_ENTRY }
    if ([string]::IsNullOrWhiteSpace($DshEntry)) { $DshEntry = $env:ORCH_MAIL_DSH_ENTRY }
    if (-not [string]::IsNullOrWhiteSpace($DshEntry)) { $args += @('-DshEntry', $DshEntry) }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = ($args | ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
    $psi.WorkingDirectory = $Root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(1800000)
    if (-not $exited) {
        Stop-OrchManagerProcessTree $p.Id -StartedAfter $startedAfter
        try { $null = $p.WaitForExit(5000) } catch { }
    }
    $out = ''; $err = ''
    try { if ($outTask.Wait(5000)) { $out = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $err = $errTask.Result } } catch { }
    $record = $null
    $line = @($out -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1)
    if ($line.Count -gt 0) { try { $record = ConvertFrom-Json -InputObject $line[0] -ErrorAction Stop } catch { } }
    $exit = -1
    if ($p.HasExited) { $exit = [int]$p.ExitCode }
    $errorText = ''
    if (-not $exited) { $errorText = 'manager session timed out' }
    elseif ($exit -ne 0) { $errorText = "manager bridge exit $exit" }
    elseif ($null -eq $record) { $errorText = 'manager bridge returned no JSON record' }
    return [pscustomobject]@{ ok = [string]::IsNullOrWhiteSpace($errorText); error = $errorText; record = $record; exit = $exit; stderr = $err }
}

function Get-OrchManagerJsonBlock {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return [pscustomobject]@{ ok = $false; actions = @(); error = 'empty reply' } }
    $candidate = ''
    $fence = [regex]::Match($Text, '(?is)```(?:json)?\s*(.+?)\s*```')
    if ($fence.Success) { $candidate = $fence.Groups[1].Value.Trim() }
    else {
        $openBrace = $Text.IndexOf('{')
        $openBracket = $Text.IndexOf('[')
        $start = -1
        if ($openBrace -ge 0 -and ($openBracket -lt 0 -or $openBrace -lt $openBracket)) { $start = $openBrace }
        elseif ($openBracket -ge 0) { $start = $openBracket }
        if ($start -ge 0) {
            $closeBrace = $Text.LastIndexOf('}')
            $closeBracket = $Text.LastIndexOf(']')
            $end = [Math]::Max($closeBrace, $closeBracket)
            if ($end -gt $start) { $candidate = $Text.Substring($start, $end - $start + 1) }
        }
    }
    if ([string]::IsNullOrWhiteSpace($candidate)) { return [pscustomobject]@{ ok = $false; actions = @(); error = 'no JSON block' } }
    $parsed = $null
    try { $parsed = ConvertFrom-Json -InputObject $candidate -ErrorAction Stop }
    catch { return [pscustomobject]@{ ok = $false; actions = @(); error = 'malformed JSON: ' + $_.Exception.Message } }
    if ($parsed -is [array]) { return [pscustomobject]@{ ok = $true; actions = @($parsed); error = '' } }
    if ($null -eq $parsed) { return [pscustomobject]@{ ok = $false; actions = @(); error = 'empty JSON' } }
    if (-not (Test-OrchProp $parsed 'actions')) { return [pscustomobject]@{ ok = $false; actions = @(); error = 'JSON has no actions array' } }
    $actions = @($parsed.actions)
    if ($actions.Count -eq 0 -and $null -eq $parsed.actions) { return [pscustomobject]@{ ok = $true; actions = @(); error = '' } }
    return [pscustomobject]@{ ok = $true; actions = @($actions); error = '' }
}

function Write-OrchManagerShadow {
    param([string] $Root, $Results)
    $dir = Join-Path $Root 'shadow'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $stamp = (Get-OrchUtc).Replace(':', '-').Replace('.', '-')
    $path = Join-Path $dir ($stamp + '.json')
    $record = [ordered]@{ utc = (Get-OrchUtc); mode = 'shadow'; actions = @($Results) }
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $record -Depth 10) + "`n")
    return $path
}

function Invoke-OrchManagerTick {
    param([string] $Root, [string] $RulesPath, [string] $DshEntry = '', [string] $HandoffRoot = '')
    $mode = Read-OrchModeFile $Root
    if ($mode.mode -eq 'claude') {
        return (New-OrchOutput 'mode=claude tick=noop' ([ordered]@{ mode = 'claude'; tick = 'noop'; actions = 0 }))
    }
    $budget = Test-OrchManagerTickBudget $Root
    if (-not $budget.ok) {
        $null = Add-OrchManagerEvent $Root 'manager.refused' @{ reason = $budget.reason; kind = 'tick' }
        $null = Add-OrchManagerBudgetDecision $Root 'ticks' $budget.reason
        return (New-OrchOutput "refused: $($budget.reason)" ([ordered]@{ mode = $mode.mode; refused = $budget.reason; actions = 0 }))
    }
    $packet = New-OrchManagerPacket $Root $RulesPath $HandoffRoot
    $packetPath = Save-OrchManagerPacket $Root $packet.Text
    $null = Add-OrchManagerEvent $Root 'manager.tick' @{ mode = $mode.mode; packetBytes = [int]$packet.Bytes; packet = $packetPath }
    if ($packet.Bytes -ge $script:OrchPacketMaxBytes) {
        $reason = "packet is $($packet.Bytes) bytes, not under 12288"
        $null = Add-OrchManagerEvent $Root 'manager.refused' @{ reason = $reason; kind = 'packet' }
        return (New-OrchOutput "refused: $reason" ([ordered]@{ mode = $mode.mode; refused = $reason; actions = 0 }))
    }
    $run = Invoke-OrchManagerSession $Root 'orchestrator' $packetPath $DshEntry
    if (-not $run.ok) {
        $null = Add-OrchManagerEvent $Root 'manager.refused' @{ reason = $run.error; kind = 'session' }
        Write-OrchPacketCursor $Root ([int](Read-OrchStore $Root).Events[-1].seq)
        return (New-OrchOutput "refused: $($run.error)" ([ordered]@{ mode = $mode.mode; refused = $run.error; actions = 0 }))
    }
    $final = ''
    if ($null -ne $run.record -and (Test-OrchProp $run.record 'final')) { $final = [string]$run.record.final }
    $parsed = Get-OrchManagerJsonBlock $final
    if (-not $parsed.ok) {
        $null = Add-OrchManagerEvent $Root 'manager.refused' @{ reason = $parsed.error; kind = 'json' }
        Write-OrchPacketCursor $Root ([int](Read-OrchStore $Root).Events[-1].seq)
        return (New-OrchOutput "refused: $($parsed.error)" ([ordered]@{ mode = $mode.mode; refused = $parsed.error; actions = 0 }))
    }
    $results = @()
    $executed = 0
    $refused = 0
    $index = 0
    foreach ($action in @($parsed.actions)) {
        $index++
        if ($index -gt 5) {
            $r = New-OrchManagerActionResult ([string]$action.action) 'refused' 'at most 5 actions per tick'
        } elseif ($mode.mode -eq 'shadow') {
            $r = Invoke-OrchManagerAction -Root $Root -Action $action -Shadow -HandoffRoot $HandoffRoot
        } else {
            $r = Invoke-OrchManagerAction -Root $Root -Action $action -HandoffRoot $HandoffRoot
        }
        $results += [ordered]@{ index = $index; kind = $r.Kind; status = $r.Status; reason = $r.Reason; detail = $r.Detail }
        if ($r.Status -eq 'refused') {
            $refused++
            $null = Add-OrchManagerEvent $Root 'manager.refused' @{ reason = $r.Reason; kind = $r.Kind; index = $index }
        } elseif ($r.Status -eq 'executed') {
            $executed++
            $null = Add-OrchManagerEvent $Root 'manager.action' @{ kind = $r.Kind; status = 'executed'; detail = $r.Detail; index = $index }
        }
    }
    $shadowPath = ''
    if ($mode.mode -eq 'shadow') {
        $shadowPath = Write-OrchManagerShadow $Root $results
        $null = Add-OrchManagerEvent $Root 'manager.shadow' @{ file = $shadowPath; actions = @($results).Count }
    }
    Write-OrchPacketCursor $Root ([int](Read-OrchStore $Root).Events[-1].seq)
    $lines = @("mode=$($mode.mode) actions=$($results.Count) executed=$executed refused=$refused")
    if (-not [string]::IsNullOrWhiteSpace($shadowPath)) { $lines += "shadow=$shadowPath" }
    foreach ($r in @($results)) { $lines += "  $($r.index) $($r.kind) $($r.status) $($r.reason)" }
    return (New-OrchOutput $lines ([ordered]@{
        mode = $mode.mode; actions = @($results); executed = $executed; refused = $refused
        shadow = $shadowPath; packet = $packetPath; packetBytes = [int]$packet.Bytes
    }))
}

function Get-OrchManagerFinishedMarker {
    param([string] $Root)
    $events = @(Read-OrchStore $Root).Events
    $finished = @($events | Where-Object { [string]$_.cmd -eq 'fleet.finished' })
    $seq = 0
    if ($finished.Count -gt 0) { $seq = [int]$finished[$finished.Count - 1].seq }
    $editor = $env:ORCH_TEST_EDITOR_JOB
    if ([string]::IsNullOrWhiteSpace($editor)) { $editor = (Join-Path (Get-OrchJobsRootPath) 'last-job.txt') }
    $editorTime = [DateTime]::MinValue
    try { if ([IO.File]::Exists($editor)) { $editorTime = [IO.File]::GetLastWriteTimeUtc($editor) } } catch { }
    return [pscustomobject]@{ seq = $seq; editorTime = $editorTime }
}

# One bridge turn on a fixed seed brief. It records the router's session.json, so a user
# can start the router with `orch manager seed` instead of hand-writing mail\orchestrator.
function Invoke-OrchManagerSeed {
    param([string] $Root, [string] $LabRoot, [string] $DshEntry = '')
    $rules = Join-Path $PSScriptRoot 'ORCHESTRATOR-RULES.md'
    if (-not [IO.File]::Exists($rules)) { Throw-Orch 3 "rules file missing: $rules" }
    # Never under A:\Zombera\artifacts (the default state root lives inside a protected root).
    if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = Get-OrchManagerSeedRoot }
    $LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
    if (-not [IO.Directory]::Exists($LabRoot)) { $null = [IO.Directory]::CreateDirectory($LabRoot) }
    $managerDir = Join-Path $Root 'manager'
    if (-not [IO.Directory]::Exists($managerDir)) { $null = [IO.Directory]::CreateDirectory($managerDir) }
    $briefPath = Join-Path $managerDir 'seed-brief.md'
    $brief = @(
        '# Router seed turn',
        '',
        "Read the router rules at $rules and follow them.",
        'Answer with exactly one JSON block and nothing else:',
        '',
        '```json',
        '{"actions":[]}',
        '```',
        '',
        'Propose no action in this turn; it only creates the router session.'
    ) -join "`r`n"
    Write-OrchTextAtomic -Path $briefPath -Text ($brief + "`r`n")
    $bridge = Join-Path (Split-Path $PSScriptRoot -Parent) 'agents\Invoke-DeepSeek.ps1'
    if (-not [IO.File]::Exists($bridge)) { Throw-Orch 3 "bridge missing: $bridge" }
    if ([string]::IsNullOrWhiteSpace($DshEntry)) { $DshEntry = $env:ORCH_MANAGER_DSH_ENTRY }
    if ([string]::IsNullOrWhiteSpace($DshEntry)) { $DshEntry = $env:ORCH_MAIL_DSH_ENTRY }
    $args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $bridge, '-TaskFile', $briefPath,
        '-Address', 'orchestrator', '-StateRoot', $Root, '-LabRoot', $LabRoot, '-ResultJson', '-MaxFinalChars', '20000')
    if (-not [string]::IsNullOrWhiteSpace($DshEntry)) { $args += @('-DshEntry', $DshEntry) }
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = ($args | ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
    $psi.WorkingDirectory = $Root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(600000)
    if (-not $exited) { Stop-OrchManagerProcessTree $p.Id -StartedAfter $startedAfter; try { $null = $p.WaitForExit(5000) } catch { } }
    $out = ''; $err = ''
    try { if ($outTask.Wait(5000)) { $out = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $err = $errTask.Result } } catch { }
    $record = $null
    $line = @($out -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1)
    if ($line.Count -gt 0) { try { $record = ConvertFrom-Json -InputObject $line[0] -ErrorAction Stop } catch { } }
    $exit = -1
    if ($p.HasExited) { $exit = [int]$p.ExitCode }
    if (-not $exited) { Throw-Orch 1 'manager seed: bridge timed out' }
    if ($exit -ne 0) { Throw-Orch 1 "manager seed: bridge exit $exit $($err.Trim())" }
    if ($null -eq $record -or -not [bool]$record.ok) { Throw-Orch 1 'manager seed: bridge returned no successful JSON record' }
    $session = Get-OrchMailSession $Root 'orchestrator'
    if ($null -eq $session -or [string]::IsNullOrWhiteSpace([string]$session.sessionId)) {
        Throw-Orch 1 'manager seed: no orchestrator session.json was written'
    }
    $text = "seed=ok session=$($session.sessionId) lab=$LabRoot brief=$briefPath"
    return (New-OrchOutput $text ([ordered]@{
        ok = $true; session = [string]$session.sessionId; labRoot = $LabRoot; brief = $briefPath
    }))
}

function Invoke-OrchManagerCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    $handoff = Get-OrchOpt $parsed 'handoffroot'
    switch ([string]$Verb) {
        'seed' {
            return (Invoke-OrchManagerSeed $Root (Get-OrchOpt $parsed 'labroot') (Get-OrchOpt $parsed 'dshentry'))
        }
        'tick' {
            $rules = Join-Path $PSScriptRoot 'ORCHESTRATOR-RULES.md'
            return (Invoke-OrchManagerTick $Root $rules (Get-OrchOpt $parsed 'dshentry') $handoff)
        }
        'packet' {
            $rules = Join-Path $PSScriptRoot 'ORCHESTRATOR-RULES.md'
            $packet = New-OrchManagerPacket $Root $rules $handoff
            $path = Save-OrchManagerPacket $Root $packet.Text
            return (New-OrchOutput "packet=$path bytes=$($packet.Bytes)" ([ordered]@{ path = $path; bytes = [int]$packet.Bytes }))
        }
        default { Throw-Orch 3 "usage: unknown manager verb '$Verb'" }
    }
}

function Invoke-OrchManagerLoop {
    param([string] $Root, [string] $RulesPath, [int] $IntervalSec = 600, [switch] $Once, [string] $DshEntry = '', [string] $HandoffRoot = '')
    if ($IntervalSec -lt 1) { $IntervalSec = 1 }
    $first = $true
    while ($true) {
        $tick = Invoke-OrchManagerTick $Root $RulesPath $DshEntry $HandoffRoot
        if ($tick.Text) { foreach ($line in @($tick.Text)) { Write-Output ([string]$line) } }
        $mode = ''
        if ($null -ne $tick -and $null -ne $tick.Data -and $null -ne $tick.Data.PSObject.Properties['mode']) { $mode = [string]$tick.Data.mode }
        if ($mode -ne 'claude') {
            $fleetTick = Invoke-OrchRouterFleetTick $Root
            if ($fleetTick.Text) { foreach ($line in @($fleetTick.Text)) { Write-Output ([string]$line) } }
        }
        if ($Once) { return }
        $marker = Get-OrchManagerFinishedMarker $Root
        $deadline = [DateTime]::UtcNow.AddSeconds($IntervalSec)
        while ([DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Seconds 1
            $nowMarker = Get-OrchManagerFinishedMarker $Root
            if ($nowMarker.seq -gt $marker.seq) { break }
            if ($nowMarker.editorTime -gt $marker.editorTime) { break }
        }
        $first = $false
    }
}
