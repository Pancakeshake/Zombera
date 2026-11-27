# OrchSummaryCommands.ps1 - `orch summary run|show|watch|trial`. Windows PowerShell 5.1 only.

if (-not (Test-Path function:New-OrchChatSummary)) { . (Join-Path $PSScriptRoot 'OrchSummary.ps1') }
if (-not (Test-Path function:Invoke-OrchSummaryWatchCommand)) { . (Join-Path $PSScriptRoot 'OrchSummaryWatch.ps1') }
if (-not (Test-Path function:Invoke-OrchSummaryTrial)) { . (Join-Path $PSScriptRoot 'OrchSummaryTrial.ps1') }

function Format-OrchSummaryRecordText {
    param($Record)
    if ($null -eq $Record) { return 'summary: (none)' }
    $name = [string]$Record.name
    $status = [string]$Record.status
    $grounded = [bool]$Record.grounded
    $lines = @(('summary ' + $name + ' status=' + $status + ' grounded=' + $(if ($grounded) { 'yes' } else { 'no' })))
    if ($grounded) { $lines += ('  ' + [string]$Record.summary) }
    else {
        $rejected = @($Record.rejected)
        if ($rejected.Count -gt 0) { $lines += ('  rejected: ' + ($rejected -join ', ')) }
        $lines += ('  raw facts: ' + @($Record.facts).Count)
    }
    $lines += ('  model=' + [string]$Record.model + ' ms=' + [string]$Record.ms + ' at=' + [string]$Record.at)
    return $lines
}

function Invoke-OrchSummaryRunCommand {
    param($Parsed, [string] $Root)
    $name = Require-OrchValue (Get-OrchOpt $Parsed 'name') '-Name'
    $result = New-OrchChatSummary -Name $name -Root $Root -Force
    if (-not $result.ok) { Throw-Orch 2 ([string]$result.error) }
    $text = Format-OrchSummaryRecordText $result.record
    if ($result.skipped) { $text = @('summary: no new lines or records') + $text }
    return (New-OrchOutput $text $result.record)
}

function Invoke-OrchSummaryShowCommand {
    param($Parsed, [string] $Root)
    $name = Get-OrchOpt $Parsed 'name'
    if (-not [string]::IsNullOrWhiteSpace($name)) {
        $record = Read-OrchChatSummaryRecord $Root $name
        if ($null -eq $record) { Throw-Orch 2 "summary: no record for '$name'" }
        return (New-OrchOutput (Format-OrchSummaryRecordText $record) $record)
    }
    $map = Get-OrchChatSummaryMap $Root
    $lines = @()
    foreach ($key in @($map.Keys | Sort-Object)) {
        $r = $map[$key]
        $state = $(if ([bool]$r.grounded) { 'grounded' } else { 'raw-facts' })
        $lines += ([string]$r.name + ' | ' + [string]$r.status + ' | ' + $state + ' | ' + [string]$r.at)
    }
    if ($lines.Count -eq 0) { $lines = @('summary: no records') }
    return (New-OrchOutput $lines $map)
}

function Invoke-OrchSummaryTrialCommand {
    param($Parsed, [string] $Root)
    $fixtures = Require-OrchValue (Get-OrchOpt $Parsed 'fixtures') '-Fixtures'
    $trial = Invoke-OrchSummaryTrial -Fixtures $fixtures -Root $Root
    if (-not $trial.ok) { Throw-Orch 2 ([string]$trial.error) }
    $lines = @()
    foreach ($r in @($trial.results)) {
        $state = $(if ($r.grounded) { 'grounded' } else { 'rejected' })
        $mismatch = $(if ($r.statusMismatch) { ' STATUS-MISMATCH' } else { '' })
        $rejected = ''
        if (@($r.rejected).Count -gt 0) { $rejected = ' rejected=' + (@($r.rejected) -join ',') }
        $lines += ([string]$r.fixture + ' | ' + $state + ' | status=' + [string]$r.status + ' truth=' + [string]$r.truthStatus + $mismatch + $rejected)
    }
    $t = $trial.totals
    $lines += ('totals: fixtures=' + [string]$t.fixtures + ' grounded=' + [string]$t.grounded + '/' + [string]$t.fixtures +
        ' (' + [string]$t.groundedPct + '%) wrongStatus=' + [string]$t.wrongStatus + ' caughtByCheck=' + [string]$t.caughtByCheck)
    return (New-OrchOutput $lines $trial)
}

function Invoke-OrchSummaryCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'run' { return (Invoke-OrchSummaryRunCommand $parsed $Root) }
        'show' { return (Invoke-OrchSummaryShowCommand $parsed $Root) }
        'watch' { return (Invoke-OrchSummaryWatchCommand $parsed $Root) }
        'trial' { return (Invoke-OrchSummaryTrialCommand $parsed $Root) }
        default { Throw-Orch 3 "usage: unknown summary verb '$Verb'" }
    }
}
