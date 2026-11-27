# OrchManagerPacket.ps1 - the <12 KB packet a manager session wakes up with.
# Windows PowerShell 5.1 only. The fixed rules are always included; other sections are trimmed.

if (-not (Test-Path function:Get-OrchManagerHandoffRoot)) {
    . (Join-Path $PSScriptRoot 'OrchManagerPacketChats.ps1')
}

$script:OrchPacketMaxBytes = 12288

function Get-OrchPacketBytes {
    param([string] $Text)
    return ([Text.Encoding]::UTF8.GetByteCount([string]$Text))
}

function Get-OrchPacketPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'manager') 'last-tick.json')
}

function Read-OrchPacketCursor {
    param([string] $Root)
    $path = Get-OrchPacketPath $Root
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]@{ lastSeq = 0; lastUtc = '' } }
    try {
        $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
        return [pscustomobject]@{ lastSeq = [int]$raw.lastSeq; lastUtc = [string]$raw.lastUtc }
    } catch { return [pscustomobject]@{ lastSeq = 0; lastUtc = '' } }
}

function Write-OrchPacketCursor {
    param([string] $Root, [int] $LastSeq)
    $dir = Join-Path $Root 'manager'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $record = [ordered]@{ lastSeq = $LastSeq; lastUtc = (Get-OrchUtc) }
    Write-OrchTextAtomic -Path (Get-OrchPacketPath $Root) -Text ((ConvertTo-Json -InputObject $record -Compress) + "`n")
}

function Format-OrchPacketValue {
    param($Value, [int] $Max = 160)
    $text = [string]$Value
    $text = $text -replace "`r?`n", ' '
    if ($text.Length -gt $Max) { $text = $text.Substring(0, $Max) + '...' }
    return $text
}

function Get-OrchPacketEventLines {
    param([string] $Root, [int] $SinceSeq, [int] $Max = 90)
    $store = Read-OrchStore $Root
    $events = @($store.Events | Where-Object { [int]$_.seq -gt $SinceSeq })
    if ($events.Count -eq 0) { return @('(no new events)') }
    $omitted = 0
    $kept = $events
    if ($events.Count -gt $Max) {
        $omitted = $events.Count - $Max
        $kept = @($events | Select-Object -Last $Max)
    }
    $lines = @()
    $i = 0
    while ($i -lt $kept.Count) {
        $first = $kept[$i]
        $last = $first
        $run = 1
        $key = [string]$first.actor + "`n" + [string]$first.cmd
        while (($i + $run) -lt $kept.Count) {
            $next = $kept[$i + $run]
            if (([string]$next.actor + "`n" + [string]$next.cmd) -cne $key) { break }
            $last = $next
            $run++
        }
        $extra = ''
        foreach ($name in @('id', 'kind', 'area', 'result', 'status', 'to', 'from')) {
            if (Test-OrchProp $last $name) {
                $value = Format-OrchPacketValue $last.$name 80
                if (-not [string]::IsNullOrWhiteSpace($value)) { $extra += " $name=$value" }
            }
        }
        foreach ($name in @('reason', 'text', 'question')) {
            if (Test-OrchProp $last $name) {
                $value = Format-OrchPacketValue $last.$name 180
                if (-not [string]::IsNullOrWhiteSpace($value)) { $extra += " $name=$value" }
            }
        }
        if ($run -gt 1) {
            $lines += "- seq=$($first.seq)..$($last.seq) utc=$($last.utc) actor=$($last.actor) cmd=$($last.cmd) count=$run$extra"
        } else {
            $lines += "- seq=$($last.seq) utc=$($last.utc) actor=$($last.actor) cmd=$($last.cmd)$extra"
        }
        $i += $run
    }
    if ($omitted -gt 0) { $lines = @("- ($omitted older events omitted; newest kept)") + $lines }
    return @($lines)
}

function Get-OrchPacketFleetLines {
    param([string] $Root)
    $state = Read-OrchFleetState $Root
    $jobs = @(Get-OrchFleetJobs $state)
    $queued = @($jobs | Where-Object { [string]$_.state -eq 'queued' })
    $running = @($jobs | Where-Object { [string]$_.state -eq 'running' })
    $lines = @("queued=$($queued.Count) running=$($running.Count) total=$($jobs.Count)")
    foreach ($j in @($queued | Select-Object -First 20)) {
        $lines += "- queued $($j.id) area=$($j.area) priority=$($j.priority) needs=$(@($j.needs) -join ',')"
    }
    foreach ($j in @($running | Select-Object -First 20)) {
        $lines += "- running $($j.id) area=$($j.area) pid=$($j.pid)"
    }
    if ($queued.Count -gt 20 -or $running.Count -gt 20) { $lines += '- (more jobs omitted)' }
    return @($lines)
}

function Get-OrchPacketFinishedLines {
    param([string] $Root)
    $jobs = @(Get-OrchFleetJobs (Read-OrchFleetState $Root) | Where-Object { [string]$_.state -eq 'finished' })
    $sorted = @($jobs | Sort-Object { [string]$_.finishedUtc } -Descending | Select-Object -First 10)
    $lines = @()
    foreach ($j in $sorted) {
        $lines += "- $($j.id) area=$($j.area) result=$($j.result) ownershipFail=$([bool]$j.ownershipFail) run=$($j.runDir)"
    }
    if ($lines.Count -eq 0) { $lines = @('(none)') }
    return @($lines)
}

function Get-OrchPacketMailLines {
    param([string] $Root)
    $lines = @()
    if (-not [IO.Directory]::Exists((Join-Path $Root 'mail'))) { return @('(none)') }
    $items = @(Get-OrchMailFolderItems $Root 'orchestrator' 'inbox')
    foreach ($item in @($items | Select-Object -Last 10)) {
        $m = $item.Message
        $lines += "- [$($m.id)] from=$($m.from) utc=$($m.utc) $(Format-OrchPacketValue $m.text 220)"
    }
    if ($lines.Count -eq 0) { $lines = @('(none)') }
    return @($lines)
}

function Get-OrchPacketDecisionLines {
    param([string] $Root)
    $state = ConvertTo-OrchState -Events (Read-OrchStore $Root).Events -Health 'ok'
    $open = @($state.decisions | Where-Object { [string]$_.state -eq 'open' })
    $lines = @()
    foreach ($d in @($open | Select-Object -First 20)) {
        $opts = ''
        if (Test-OrchProp $d 'options') { $opts = @($d.options) -join ' | ' }
        $line = "- $($d.id): $(Format-OrchPacketValue $d.question 220)"
        if (-not [string]::IsNullOrWhiteSpace($opts)) { $line += " options=[$opts]" }
        $lines += $line
    }
    if ($lines.Count -eq 0) { $lines = @('(none)') }
    return @($lines)
}

function Get-OrchPacketBudgetLines {
    param([string] $Root)
    $usage = Get-OrchManagerBudgetUsage $Root
    return @(
        "managerTicksThisHour=$($usage.ticksThisHour)/$($usage.budget.maxManagerTicksPerHour)",
        "workerStartsThisHour=$($usage.startsThisHour)/$($usage.budget.maxWorkerStartsPerHour)",
        "resumesPerAreaPerDay=$($usage.budget.maxResumesPerAreaPerDay)"
    )
}

# Append one section, truncating it so the whole packet stays below the byte cap.
# -DropOldest keeps the newest lines (used for the events section) and counts what it dropped.
function Add-OrchPacketSection {
    param($Parts, [string] $Title, [string[]] $Lines, [ref] $Bytes, [int] $MaxBytes = 0, [switch] $DropOldest)
    if ($Bytes.Value -ge $script:OrchPacketMaxBytes) { return }
    $body = @($Lines)
    $omitted = 0
    if ($DropOldest -and $body.Count -gt 0 -and $body[0] -match '^- \((\d+) older events omitted') {
        $omitted = [int]$Matches[1]
        if ($body.Count -gt 1) { $body = @($body[1..($body.Count - 1)]) } else { $body = @() }
    }
    $room = $script:OrchPacketMaxBytes - [int]$Bytes.Value - 4
    if ($MaxBytes -gt 0 -and $room -gt $MaxBytes) { $room = $MaxBytes }
    if ($room -lt 80) { return }
    $dropped = 0
    if ($DropOldest) {
        while ($body.Count -gt 1) {
            $text = "## $Title`r`n" + (@($body) -join "`r`n")
            if ((Get-OrchPacketBytes $text) -le $room) { break }
            # Drop the OLDEST line; the newest stay in the packet.
            $body = @($body[1..($body.Count - 1)])
            $dropped++
        }
        $marker = @()
        if ($omitted -gt 0 -and $dropped -gt 0) {
            $marker = @("- ($omitted older events omitted, $dropped older event lines dropped; newest kept)")
        } elseif ($omitted -gt 0) {
            $marker = @("- ($omitted older events omitted; newest kept)")
        } elseif ($dropped -gt 0) {
            $marker = @("- ($dropped older event lines dropped; newest kept)")
        }
        $text = "## $Title`r`n" + ((@($marker) + @($body)) -join "`r`n")
        if ((Get-OrchPacketBytes $text) -gt $room -and $body.Count -gt 0) {
            $prefix = "## $Title`r`n" + (($marker -join "`r`n") + "`r`n")
            $budget = [Math]::Max(0, $room - (Get-OrchPacketBytes $prefix) - 4)
            $one = [string]$body[0]
            if ($one.Length -gt $budget) { $one = $one.Substring(0, [Math]::Max(0, $budget)) + '...' }
            $text = $prefix + $one
        }
    } else {
        $text = "## $Title`r`n" + (($body -join "`r`n"))
        while ((Get-OrchPacketBytes $text) -gt $room -and $body.Count -gt 1) {
            $body = @($body[0..($body.Count - 2)])
            $text = "## $Title`r`n" + (($body -join "`r`n")) + "`r`n- (truncated)"
        }
        if ((Get-OrchPacketBytes $text) -gt $room) {
            $text = $text.Substring(0, [Math]::Min($text.Length, [Math]::Max(0, $room - 20))) + "`r`n- (truncated)"
        }
    }
    $Parts.Add($text)
    $Bytes.Value = [int]$Bytes.Value + (Get-OrchPacketBytes ($text + "`r`n`r`n"))
}

function New-OrchManagerPacket {
    param([string] $Root, [string] $RulesPath, [string] $HandoffRoot = '')
    $mode = Read-OrchModeFile $Root
    $cursor = Read-OrchPacketCursor $Root
    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    $dispatch = @()
    try { $dispatch = @(Get-OrchDispatchInbox $Root) } catch { }
    $status = Get-OrchStatusText -State $state -Events $store.Events -Health $store.Health -Dispatch $dispatch
    $rules = '(rules file missing: ' + $RulesPath + ')'
    if ([IO.File]::Exists($RulesPath)) { $rules = [IO.File]::ReadAllText($RulesPath, [Text.Encoding]::UTF8) }
    $parts = New-Object 'System.Collections.Generic.List[string]'
    $bytes = 0
    $header = @(
        '# DeepSeek manager packet',
        "mode: $($mode.mode); since: $($mode.since)",
        "events since seq: $($cursor.lastSeq); now: $(Get-OrchUtc)",
        'Return one JSON block of whitelisted actions only. Maximum five actions.',
        'The fixed rules follow verbatim; they are not optional.'
    ) -join "`r`n"
    $parts.Add($header + "`r`n`r`n## Rules`r`n" + $rules)
    $bytes = Get-OrchPacketBytes ($parts[0] + "`r`n`r`n")
    Add-OrchPacketSection $parts 'orch status' @($status -split "`r?`n") ([ref]$bytes) 1200
    Add-OrchPacketSection $parts 'Chats' (Get-OrchPacketChatLines -Root $Root -HandoffRoot $HandoffRoot) ([ref]$bytes) $script:OrchChatsSectionMaxBytes
    Add-OrchPacketSection $parts 'Events since last tick' (Get-OrchPacketEventLines $Root $cursor.lastSeq) ([ref]$bytes) 2400 -DropOldest
    Add-OrchPacketSection $parts 'Fleet queue and running' (Get-OrchPacketFleetLines $Root) ([ref]$bytes) 800
    Add-OrchPacketSection $parts 'Finished run records' (Get-OrchPacketFinishedLines $Root) ([ref]$bytes) 700
    Add-OrchPacketSection $parts 'Mail to orchestrator' (Get-OrchPacketMailLines $Root) ([ref]$bytes) 700
    Add-OrchPacketSection $parts 'Open decisions' (Get-OrchPacketDecisionLines $Root) ([ref]$bytes) 800
    Add-OrchPacketSection $parts 'Budget' (Get-OrchPacketBudgetLines $Root) ([ref]$bytes) 300
    $text = ($parts -join "`r`n`r`n") + "`r`n"
    # Last-resort guard: never hand a >12 KB packet to a manager.
    if ((Get-OrchPacketBytes $text) -ge $script:OrchPacketMaxBytes) {
        $limit = $script:OrchPacketMaxBytes - 64
        while ($limit -gt 0 -and (Get-OrchPacketBytes ($text.Substring(0, $limit))) -ge $script:OrchPacketMaxBytes) { $limit -= 64 }
        $text = $text.Substring(0, [Math]::Max(0, $limit)) + "`r`n- (packet truncated)`r`n"
    }
    return [pscustomobject]@{
        Text = $text; Bytes = (Get-OrchPacketBytes $text); Cursor = $cursor; Mode = $mode.mode
    }
}

function Save-OrchManagerPacket {
    param([string] $Root, [string] $Text)
    $dir = Join-Path (Join-Path $Root 'manager') 'packets'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $stamp = (Get-OrchUtc).Replace(':', '-').Replace('.', '-')
    $path = Join-Path $dir ($stamp + '.md')
    Write-OrchTextAtomic -Path $path -Text $Text
    return $path
}
