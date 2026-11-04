# OrchMode.ps1 - claude|deepseek|shadow mode, the user-word gate and the Claude handback.
# Windows PowerShell 5.1 only. A mode file is data; only PowerShell changes it.

$script:OrchModes = @('claude', 'deepseek', 'shadow')

function Get-OrchModePath {
    param([string] $Root)
    return (Join-Path $Root 'orchestrator.json')
}

function Read-OrchModeFile {
    param([string] $Root)
    $path = Get-OrchModePath $Root
    if (-not [IO.File]::Exists($path)) {
        return [pscustomobject]@{ mode = 'claude'; since = ''; by = ''; present = $false }
    }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop }
    catch { Throw-Orch 5 "mode: orchestrator.json is invalid: $($_.Exception.Message)" }
    $mode = [string]$raw.mode
    if ($mode -notin $script:OrchModes) { Throw-Orch 5 "mode: invalid mode '$mode'" }
    return [pscustomobject]@{
        mode = $mode; since = [string]$raw.since; by = [string]$raw.by; present = $true
    }
}

function Get-OrchMode {
    param([string] $Root)
    return (Read-OrchModeFile $Root).mode
}

function Write-OrchModeFile {
    param([string] $Root, [string] $Mode, [string] $By, [string] $Since)
    $record = [ordered]@{ mode = $Mode; since = $Since; by = $By }
    Write-OrchTextAtomic -Path (Get-OrchModePath $Root) -Text ((ConvertTo-Json -InputObject $record -Depth 4) + "`n")
    return $record
}

# Parse a UTC event stamp. RoundtripKind keeps the trailing Z honest.
function ConvertTo-OrchModeUtc {
    param([string] $Text)
    try {
        return [DateTime]::Parse([string]$Text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

# The one gate: a recorded user.say in the last ten minutes whose words contain "deepseek".
function Find-OrchModeUserWords {
    param([object[]] $Events, [int] $Minutes = 10)
    $newest = $null
    $cutoff = [DateTime]::UtcNow.AddMinutes(-1 * $Minutes)
    foreach ($e in @($Events)) {
        if ([string]$e.cmd -cne 'user.say') { continue }
        if ([string]$e.words -notmatch '(?i)deepseek') { continue }
        $when = ConvertTo-OrchModeUtc ([string]$e.utc)
        if ($when -eq [DateTime]::MinValue -or $when -lt $cutoff) { continue }
        if ($null -eq $newest -or [int]$e.seq -gt [int]$newest.seq) { $newest = $e }
    }
    return $newest
}

function Add-OrchModeEvent {
    param([string] $Root, [string] $Actor, [hashtable] $Fields)
    $work = {
        param($state, $events)
        $draft = [ordered]@{ cmd = 'mode.switch' }
        foreach ($k in $Fields.Keys) { $draft[$k] = $Fields[$k] }
        return $draft
    }.GetNewClosure()
    return (Invoke-OrchMutation -Root $Root -Actor $Actor -Build $work)
}

function Write-OrchHandback {
    param([string] $Root, [string] $PreviousMode, [string] $PreviousSince, [string] $By)
    $now = Get-OrchUtc
    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    $since = ConvertTo-OrchModeUtc $PreviousSince
    $lines = @(
        "# Orchestrator handback $now",
        "swap: $PreviousMode -> claude since=$PreviousSince by=$By",
        "store=$($store.Health)",
        '',
        '## Manager actions since the swap'
    )
    $actions = @()
    foreach ($e in @($store.Events)) {
        if ([string]$e.cmd -notin @('manager.action', 'manager.refused', 'manager.shadow')) { continue }
        if ($since -ne [DateTime]::MinValue -and (ConvertTo-OrchModeUtc ([string]$e.utc)) -lt $since) { continue }
        $actions += $e
    }
    if ($actions.Count -eq 0) { $lines += '(none)' }
    foreach ($e in @($actions | Select-Object -Last 120)) {
        $kind = ''
        if (Test-OrchProp $e 'kind') { $kind = [string]$e.kind }
        $status = ''
        if (Test-OrchProp $e 'status') { $status = [string]$e.status }
        $reason = ''
        if (Test-OrchProp $e 'reason') { $reason = [string]$e.reason }
        $text = "seq=$($e.seq) utc=$($e.utc) $($e.cmd) kind=$kind status=$status"
        if (-not [string]::IsNullOrWhiteSpace($reason)) { $text += " reason=$reason" }
        if ($text.Length -gt 240) { $text = $text.Substring(0, 240) + '...' }
        $lines += "- $text"
    }
    if ($actions.Count -gt 120) { $lines += "- ($($actions.Count - 120) older actions omitted)" }
    $lines += ''
    $lines += '## Commit pending'
    $pending = @()
    $dir = Join-Path $Root 'commit-pending'
    if ([IO.Directory]::Exists($dir)) {
        foreach ($f in @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue | Sort-Object Name)) {
            $verdict = ''
            $count = 0
            try {
                $rec = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($f.FullName)) -ErrorAction Stop
                if (Test-OrchProp $rec 'verdict') { $verdict = [string]$rec.verdict }
                if (Test-OrchProp $rec 'paths') { $count = @($rec.paths).Count }
            } catch { }
            $pending += "$([IO.Path]::GetFileName($f.FullName)) verdict=$verdict paths=$count"
        }
    }
    if ($pending.Count -eq 0) { $lines += '(none)' } else { foreach ($p in @($pending | Select-Object -Last 40)) { $lines += "- $p" } }
    $lines += ''
    $lines += '## Open decisions'
    $open = @($state.decisions | Where-Object { [string]$_.state -eq 'open' })
    if ($open.Count -eq 0) { $lines += '(none)' }
    foreach ($d in @($open | Select-Object -First 40)) { $lines += "- $($d.id): $($d.question)" }
    $lines += ''
    $lines += '## Fleet'
    try {
        $summary = Get-OrchFleetSummary $Root
        $lines += "queued=$($summary.queued) running=$($summary.running) booking=$($summary.booking) refused=$($summary.refused)"
        if (-not [string]::IsNullOrWhiteSpace([string]$summary.latestReason)) {
            $lines += "- latest refusal: $($summary.latestReason)"
        }
    } catch { $lines += "fleet state unreadable: $($_.Exception.Message)" }
    $lines += ''
    $lines += '## Handback'
    $lines += 'Claude reviews the commit-pending list and the open decisions. DeepSeek mode made no commits.'
    if ($lines.Count -gt 199) {
        $lines = @($lines[0..195]) + @('', '- (truncated to 200 lines)')
    }
    $name = 'handback-' + $now.Replace(':', '-').Replace('.', '-') + '.md'
    $path = Join-Path $Root $name
    Write-OrchTextAtomic -Path $path -Text (($lines -join "`r`n") + "`r`n")
    return $path
}

function Invoke-OrchModeCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root, [string] $Actor)
    $parsed = ConvertTo-OrchArgs $Tokens
    if ([string]::IsNullOrWhiteSpace($Verb)) {
        $current = Read-OrchModeFile $Root
        return (New-OrchOutput "mode=$($current.mode) since=$($current.since) by=$($current.by)" ([ordered]@{
            mode = $current.mode; since = $current.since; by = $current.by
        }))
    }
    $mode = ([string]$Verb).ToLowerInvariant()
    if ($mode -notin $script:OrchModes) { Throw-Orch 3 'usage: mode must be claude|deepseek|shadow' }
    # A switch is a CLI action unless the caller says otherwise; only a passed -Actor user is the user.
    if ([string]::IsNullOrWhiteSpace($Actor)) { $Actor = 'cli' }
    $before = Read-OrchModeFile $Root
    $store = Read-OrchStore $Root
    if ($store.Health -ne 'ok') { Throw-Orch 5 "store=$($store.Health): mode switch refused" }
    $userSeq = 0
    if ($mode -eq 'deepseek') {
        $say = Find-OrchModeUserWords $store.Events 10
        if ($null -eq $say) {
            Throw-Orch 2 'refused: deepseek mode needs a user.say containing "deepseek" from the last 10 minutes'
        }
        $userSeq = [int]$say.seq
    }
    $since = Get-OrchUtc
    $record = Write-OrchModeFile $Root $mode $Actor $since
    $fields = @{ mode = $mode; previous = $before.mode; by = $Actor }
    if ($userSeq -gt 0) { $fields['userSeq'] = $userSeq }
    $null = Add-OrchModeEvent $Root $Actor $fields
    $text = "mode=$mode since=$since by=$Actor"
    $handback = ''
    if ($mode -eq 'claude') {
        try { $handback = Write-OrchHandback $Root $before.mode $before.since $Actor }
        catch { $handback = "handback failed: $($_.Exception.Message)" }
        $text += " handback=$handback"
    }
    return (New-OrchOutput $text ([ordered]@{
        mode = $record.mode; since = $record.since; by = $record.by; handback = $handback
    }))
}
