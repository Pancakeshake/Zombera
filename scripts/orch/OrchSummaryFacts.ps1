# OrchSummaryFacts.ps1 - collect facts from existing records. Never invent a status.
# Windows PowerShell 5.1 only. Read-only: no chat, transcript, event or fleet file is changed.

if (-not (Test-Path function:Get-OrchChatRows)) { . (Join-Path $PSScriptRoot 'OrchChats.ps1') }
if (-not (Test-Path function:Get-OrchChatBridgeRuns)) { . (Join-Path $PSScriptRoot 'OrchHandoff.ps1') }
if (-not (Test-Path function:Read-OrchStore)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:Get-OrchSummaryRoot)) { . (Join-Path $PSScriptRoot 'OrchSummaryStore.ps1') }

function Get-OrchSummaryFactText {
    param($Value, [int] $Max = 300)
    $text = ([string]$Value) -replace "`r?`n", ' '
    $text = $text.Trim()
    if ($text.Length -gt $Max) { $text = $text.Substring(0, $Max).TrimEnd() + '...' }
    return $text
}

function Add-OrchSummaryFact {
    param($Facts, [string] $Kind, [string] $Text, [string] $Status, [string] $Source)
    $clean = Get-OrchSummaryFactText $Text
    if ([string]::IsNullOrWhiteSpace($clean)) { return }
    $Facts.Add([pscustomobject][ordered]@{
        kind = $Kind; text = $clean; status = $Status; source = $Source
    })
}

function Get-OrchSummaryRunStatus {
    param([string] $Result)
    $text = [string]$Result
    if ($text -match '(?i)\b(fail|failed|error|exception)\b') { return 'failed' }
    if ($text -match '(?i)\bexit\s+[1-9][0-9]*\b') { return 'failed' }
    if ($text -match '(?i)\bexit\s+0\b') { return 'done' }
    if ($text -match '(?i)\b(pass|passed|done|merged|landed)\b') { return 'done' }
    return ''
}

function Get-OrchSummaryBookingStatus {
    param([string] $State)
    switch (([string]$State).ToLowerInvariant()) {
        'holding' { return 'running' }
        'waiting' { return 'waiting-on-user' }
        'booked' { return 'waiting-on-user' }
        'released-pass' { return 'done' }
        'released-fail' { return 'failed' }
        'cancelled' { return 'done' }
    }
    return ''
}

function Get-OrchSummaryFleetStatus {
    param($Job)
    $state = ([string]$Job.state).ToLowerInvariant()
    if ($state -eq 'running' -or $state -eq 'started') { return 'running' }
    if ($state -eq 'queued' -or $state -eq 'booking') { return 'waiting-on-user' }
    if ($state -eq 'failed') { return 'failed' }
    if ($state -eq 'finished') {
        $s = Get-OrchSummaryRunStatus ([string]$Job.result)
        if ($s) { return $s }
        return 'done'
    }
    return ''
}

function Get-OrchSummaryOverallStatus {
    param($Facts)
    foreach ($f in @($Facts)) {
        if ([string]$f.kind -eq 'status' -and -not [string]::IsNullOrWhiteSpace([string]$f.status)) { return [string]$f.status }
    }
    return ''
}

function Get-OrchChatSummaryTranscript {
    param([string] $Root, $Row)
    $cached = Get-OrchChatTranscriptCacheRecord -StateRoot $Root -Path ([string]$Row.transcriptPath)
    if (@($cached.messages).Count -gt 0 -or -not [string]::IsNullOrWhiteSpace([string]$cached.firstUser)) {
        return [pscustomobject]@{ firstUser = [string]$cached.firstUser; messages = @($cached.messages) }
    }
    $path = [string]$Row.transcriptPath
    if ([string]::IsNullOrWhiteSpace($path) -or -not [IO.File]::Exists($path)) {
        return [pscustomobject]@{ firstUser = ''; messages = @() }
    }
    try {
        $record = Read-OrchChatTranscriptRecord -Path $path -Cache @{ sessions = @{}; transcripts = @{} }
        return [pscustomobject]@{ firstUser = [string]$record.firstUser; messages = @($record.messages) }
    } catch {
        return [pscustomobject]@{ firstUser = ''; messages = @() }
    }
}

function Get-OrchChatFacts {
    param([string] $Name, [string] $Root = '', $Rows = $null, [switch] $NoWriteCache)
    if ([string]::IsNullOrWhiteSpace($Root)) { $Root = Get-OrchDefaultRoot }
    if ($null -eq $Rows) {
        if ($NoWriteCache) { $Rows = @(Get-OrchChatRows -StateRoot $Root -NoWriteCache) }
        else { $Rows = @(Get-OrchChatRows -StateRoot $Root) }
    }
    $row = Get-OrchChatRowByName $Rows $Name
    if ($null -eq $row) { return @() }
    $facts = New-Object 'System.Collections.Generic.List[object]'
    $chatName = [string]$row.name
    $title = [string]$row.title
    if ([string]::IsNullOrWhiteSpace($title)) { $title = $chatName }
    Add-OrchSummaryFact $facts 'chat' ('chat name: ' + $chatName + ' (title: ' + $title + ')') '' ('chat:' + $chatName)

    $bridgeRoot = Get-OrchChatTestRoot $Root 'ORCH_TEST_CHATS_BRIDGE_ROOT' $script:OrchChatDefaultBridgeRoot
    $notesRoot = Get-OrchChatTestRoot $Root 'ORCH_TEST_CHATS_NOTES_ROOT' $script:OrchChatDefaultNotesRoot
    $cache = Get-OrchChatSummaryTranscript -Root $Root -Row $row
    $messages = @($cache.messages)
    $notesText = ''
    try {
        $notes = @(Get-OrchChatNotes $notesRoot)
        $noteMap = Get-OrchChatNoteMap $Rows $notes $null
        $key = $chatName.ToLowerInvariant()
        if ($noteMap.ByChat.ContainsKey($key)) { $notesText = [string]$noteMap.ByChat[$key].Note.Text }
    } catch { }
    $runs = @()
    try { $runs = @(Get-OrchChatBridgeRuns $bridgeRoot) } catch { $runs = @() }
    $attributed = @()
    try { $attributed = @(Get-OrchChatAttributedRuns $runs $notesText $messages 5) } catch { $attributed = @() }
    foreach ($run in @($attributed)) {
        $s = Get-OrchSummaryRunStatus ([string]$run.Result)
        Add-OrchSummaryFact $facts 'run' ('bridge run ' + [string]$run.Name + ': ' + [string]$run.Result) $s ('run:' + [string]$run.Name)
    }

    $orch = $null
    try { $orch = Get-OrchChatOrchMatches $Root $row } catch { $orch = $null }
    if ($null -ne $orch) {
        foreach ($b in @($orch.Queue)) {
            $s = Get-OrchSummaryBookingStatus ([string]$b.state)
            $line = 'booking ' + [string]$b.id + ': ' + [string]$b.state + ' owner=' + [string]$b.owner + ' kind=' + [string]$b.kind
            Add-OrchSummaryFact $facts 'booking' $line $s ('booking:' + [string]$b.id)
        }
        foreach ($d in @($orch.Decisions)) {
            Add-OrchSummaryFact $facts 'decision' ('open decision ' + [string]$d.id + ': ' + [string]$d.question) 'waiting-on-user' ('decision:' + [string]$d.id)
        }
    }

    $store = Read-OrchStore $Root
    $state = ConvertTo-OrchState -Events $store.Events -Health $store.Health
    foreach ($h in @($state.holds)) {
        Add-OrchSummaryFact $facts 'hold' ('hold ' + [string]$h.name + ': ' + [string]$h.reason) 'blocked' ('hold:' + [string]$h.name)
    }

    $fleetHit = @()
    $fleetPath = Join-Path $Root 'fleet\state.json'
    if ([IO.File]::Exists($fleetPath)) {
        try {
            $fs = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($fleetPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
            foreach ($job in @($fs.jobs)) {
                $area = [string]$job.area
                if ([string]::IsNullOrWhiteSpace($area)) { continue }
                if ($area -ieq $chatName -or $area -ieq $title -or $title.IndexOf($area, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
                    $chatName.IndexOf($area, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $fleetHit += $job }
            }
        } catch { }
    }
    foreach ($job in @($fleetHit)) {
        $s = Get-OrchSummaryFleetStatus $job
        Add-OrchSummaryFact $facts 'fleet' ('fleet job ' + [string]$job.id + ' in ' + [string]$job.area + ': ' + [string]$job.state + ' result=' + [string]$job.result) $s ('fleet:' + [string]$job.id)
    }

    foreach ($q in @(Get-OrchChatQuestionLines $messages 5)) {
        Add-OrchSummaryFact $facts 'question' ('open question: ' + [string]$q) '' ('transcript:' + [string]$row.transcriptPath + '#question')
    }

    $first = [string]$cache.firstUser
    if (-not [string]::IsNullOrWhiteSpace($first)) {
        Add-OrchSummaryFact $facts 'transcript' ('user goal: ' + $first) '' ('transcript:' + [string]$row.transcriptPath + '#first')
    }
    $recent = @($messages | Select-Object -Last 3)
    for ($i = 0; $i -lt $recent.Count; $i++) {
        $m = $recent[$i]
        Add-OrchSummaryFact $facts 'transcript' ('transcript ' + [string]$m.id + ': ' + [string]$m.text) '' ('transcript:' + [string]$row.transcriptPath + '#' + [string]$m.id)
    }

    $overall = ''
    $overallSource = 'chat:' + $chatName
    if ([string]$row.state -eq 'working') { $overall = 'running' }
    elseif ([string]$row.state -eq 'waiting' -or -not [string]::IsNullOrWhiteSpace([string]$row.needsAction)) { $overall = 'waiting-on-user' }
    if ([string]::IsNullOrWhiteSpace($overall) -and @($attributed).Count -gt 0) {
        $newest = @($attributed)[0]
        $s = Get-OrchSummaryRunStatus ([string]$newest.Result)
        if (-not [string]::IsNullOrWhiteSpace($s)) { $overall = $s; $overallSource = 'run:' + [string]$newest.Name }
    }
    if ([string]::IsNullOrWhiteSpace($overall) -and $null -ne $orch -and @($orch.Decisions).Count -gt 0) {
        $overall = 'waiting-on-user'; $overallSource = 'decision:' + [string]@($orch.Decisions)[0].id
    }
    if ([string]::IsNullOrWhiteSpace($overall) -and $null -ne $orch -and @($orch.Queue).Count -gt 0) {
        $b = @($orch.Queue | Sort-Object @{ Expression = { [int]$_.bookSeq } } -Descending)[0]
        $s = Get-OrchSummaryBookingStatus ([string]$b.state)
        if (-not [string]::IsNullOrWhiteSpace($s)) { $overall = $s; $overallSource = 'booking:' + [string]$b.id }
    }
    if ([string]::IsNullOrWhiteSpace($overall) -and @($fleetHit).Count -gt 0) {
        $job = @($fleetHit | Sort-Object @{ Expression = { [string]$_.id } } -Descending)[0]
        $s = Get-OrchSummaryFleetStatus $job
        if (-not [string]::IsNullOrWhiteSpace($s)) { $overall = $s; $overallSource = 'fleet:' + [string]$job.id }
    }
    if ([string]::IsNullOrWhiteSpace($overall)) { $overall = 'done' }
    $facts.Insert(0, [pscustomobject][ordered]@{
        kind = 'status'; text = ('record status: ' + $overall); status = $overall; source = $overallSource
    })
    return @($facts.ToArray())
}
