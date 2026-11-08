# BridgeBudget.ps1 - a prompt-size budget for one DeepSeek bridge run.
# Dot-sourced by Invoke-DeepSeek.ps1. The live mailbox store stays in scripts\orch.
#
# The budget is the prompt of ONE call, because every call re-sends the whole context:
#     inputTokens + cacheReadTokens + cacheWriteTokens
# from the run's status/step_end usage event. A run stops when a call's prompt reaches the
# budget, which is the first point where a split into a fresh run can save the rest.
#
# The reader keeps a byte offset and parses only bytes appended since the last poll, the way
# the existing events readers do. A partial trailing line is left unconsumed (the offset stops
# at the last newline) so it is read whole on the next poll.
#
# Soft step at 80%: skipped, on purpose. This bridge cannot send a message into a running dsh
# session. BridgeMailbox.ps1 only queues an address, and its delivery (Invoke-OrchMailDeliver,
# scripts\orch\OrchMailCommand.ps1) runs at run end and launches a NEW dsh with --session-id;
# while the run is live with non-urgent mail it does nothing. `dsh --json` has no live input
# channel. So there is no channel to send one message through, and none was built.
#
# Exit code 7 is the budget stop. 4 is already the guard's, 5 empty, 6 held.

function New-PromptBudget {
    param([int] $MaxPromptTokens)
    $enabled = ($MaxPromptTokens -gt 0)
    return [pscustomobject]@{
        limit              = $MaxPromptTokens
        enabled            = $enabled
        offset             = [long]0
        lastReadBytes      = 0
        calls              = 0
        peak               = 0
        lastPrompt         = 0
        lastAssistant      = ''
        stopped            = $false
        promptTokensAtStop = 0
        stepAtStop         = 0
    }
}

# Reads only bytes appended since the last call. Updates calls, peak and (if enabled) the stop.
function Read-PromptBudgetEvents {
    param($Budget, [string] $EventsPath)
    if ($null -eq $Budget) { return }
    $Budget.lastReadBytes = 0
    if (-not (Test-Path -LiteralPath $EventsPath -PathType Leaf)) { return }
    $fs = $null
    $bytes = $null
    $read = 0
    try {
        $fs = [IO.File]::Open($EventsPath, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        if ($fs.Length -le $Budget.offset) { return }
        [void]$fs.Seek($Budget.offset, [IO.SeekOrigin]::Begin)
        $want = [int][math]::Min(($fs.Length - $Budget.offset), 16777216)
        $bytes = New-Object byte[] $want
        $read = $fs.Read($bytes, 0, $want)
    }
    finally {
        if ($fs) { $fs.Dispose() }
    }
    if ($read -le 0) { return }
    $lastNewline = -1
    for ($i = $read - 1; $i -ge 0; $i--) {
        if ($bytes[$i] -eq 10) { $lastNewline = $i; break }
    }
    if ($lastNewline -lt 0) { return }
    $text = [Text.Encoding]::UTF8.GetString($bytes, 0, $lastNewline)
    $Budget.offset += ($lastNewline + 1)
    $Budget.lastReadBytes = $lastNewline + 1
    foreach ($line in ($text -split "`n")) {
        if ($line.IndexOf('"type":"text"', [StringComparison]::Ordinal) -ge 0) {
            $textEvent = $null
            try { $textEvent = $line | ConvertFrom-Json } catch { }
            if ($null -ne $textEvent -and $textEvent.type -eq 'text') { $Budget.lastAssistant = "$($textEvent.text)" }
            continue
        }
        if ($line.IndexOf('"usage"', [StringComparison]::Ordinal) -lt 0) { continue }
        if ($line.IndexOf('"step_end"', [StringComparison]::Ordinal) -lt 0) { continue }
        $event = $null
        try { $event = $line | ConvertFrom-Json } catch { continue }
        if ($event.type -ne 'status' -or $event.phase -ne 'step_end' -or $null -eq $event.usage) { continue }
        Add-PromptBudgetCall $Budget $event
        # Everything after the tripping call was already spent; stop here so the report's
        # "last assistant text" is the one the run had when the budget was reached.
        if ($Budget.stopped) { break }
    }
}

function Add-PromptBudgetCall {
    param($Budget, $Event)
    $usage = $Event.usage
    $prompt = [long]$usage.inputTokens + [long]$usage.cacheReadTokens + [long]$usage.cacheWriteTokens
    $Budget.calls++
    $Budget.lastPrompt = $prompt
    if ($prompt -gt $Budget.peak) { $Budget.peak = $prompt }
    if (-not $Budget.enabled) { return }
    if ($Budget.stopped -or $prompt -lt $Budget.limit) { return }
    $Budget.stopped = $true
    $Budget.promptTokensAtStop = $prompt
    $Budget.stepAtStop = $(if ($null -ne $Event.step) { [int]$Event.step } else { $Budget.calls })
}

function Write-BridgeBudgetStop {
    param($Budget, [string] $RunDir, $LabChanges, [string] $SessionId, [string[]] $Files)
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# Budget stop')
    $lines.Add('')
    $lines.Add("- maxPromptTokens: $($Budget.limit)")
    $lines.Add("- promptTokensAtStop: $($Budget.promptTokensAtStop)")
    $lines.Add("- step: $($Budget.stepAtStop)")
    $lines.Add("- call: $($Budget.calls)")
    $lines.Add("- sessionId: $SessionId")
    $lines.Add('')
    $lines.Add('## Files written so far')
    if ($null -ne $LabChanges) {
        $lines.Add("- labChanges: ok=$($LabChanges.ok) count=$($LabChanges.count) diff=$($LabChanges.diff)")
        foreach ($change in @($LabChanges.changes)) { if ($change) { $lines.Add("- $change") } }
        if ($LabChanges.error) { $lines.Add("- labChanges error: $($LabChanges.error)") }
    }
    else {
        $lines.Add('- no -LabBaseline, so no exact diff; files a write/edit tool named:')
        foreach ($file in @($Files | Select-Object -Unique)) { if ($file) { $lines.Add("- $file") } }
    }
    $lines.Add('')
    $lines.Add('## Last assistant text')
    $lines.Add('')
    $lines.Add($(if ("$($Budget.lastAssistant)".Trim()) { "$($Budget.lastAssistant)".TrimEnd() } else { '(none)' }))
    $lines.Add('')
    $lines.Add('split the rest into a new run; resuming this session keeps the large context')
    [IO.File]::WriteAllLines((Join-Path $RunDir 'budget-stop.md'), $lines, (New-Object Text.UTF8Encoding($false)))
}
