# OrchUsagePage.ps1 - builds the real data for the ORCH / LAB page and writes it.
# The CSS and JS live in OrchUsagePageStyle.ps1 / OrchUsagePageScript.ps1; the system
# sample lives in OrchUsageResources.ps1. No value on the page is simulated.
. (Join-Path $PSScriptRoot 'OrchUsageBlenderRows.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageMail.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageFleet.ps1')
function Format-OrchUsageNumber {
    param($Value)
    $n = 0.0
    if ($null -eq $Value) { return '0' }
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$n)) { return '0' }
    if ([math]::Abs($n) -ge 1000000000) { return ($n / 1000000000.0).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'B' }
    if ([math]::Abs($n) -ge 1000000) { return ($n / 1000000.0).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'M' }
    if ([math]::Abs($n) -ge 1000) { return ($n / 1000.0).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 'K' }
    return $n.ToString('0', [Globalization.CultureInfo]::InvariantCulture)
}
function Format-OrchUsageMoney {
    param([double] $Value)
    return '$' + $Value.ToString('0.0000', [Globalization.CultureInfo]::InvariantCulture)
}
function Format-OrchUsageSpend {
    param([double] $Value)
    return '$' + $Value.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
}
function Format-OrchUsageClock {
    param($Value)
    $s = [long][math]::Floor([double]$Value)
    if ($s -lt 0) { $s = 0 }
    $h = [long][math]::Floor($s / 3600.0)
    $m = [long][math]::Floor(($s % 3600) / 60.0)
    $sec = [long]($s % 60)
    if ($h -gt 0) { return $h.ToString() + ':' + $m.ToString('00') + ':' + $sec.ToString('00') }
    return $m.ToString('00') + ':' + $sec.ToString('00')
}

function Format-OrchUsageAge {
    param($Value)
    $s = [double]$Value
    if ($s -lt 0) { $s = 0 }
    if ($s -ge 86400) { return ([long][math]::Floor($s / 86400.0)).ToString() + 'd ' + ([long][math]::Floor(($s % 86400) / 3600.0)).ToString() + 'h' }
    if ($s -ge 3600) { return ([long][math]::Floor($s / 3600.0)).ToString() + 'h ' + ([long][math]::Floor(($s % 3600) / 60.0)).ToString() + 'm' }
    if ($s -ge 60) { return ([long][math]::Floor($s / 60.0)).ToString() + 'm' }
    return ([long][math]::Floor($s)).ToString() + 's'
}

function ConvertTo-OrchUsageDate {
    param([string] $Stamp)
    if ([string]::IsNullOrWhiteSpace($Stamp)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)
    } catch { return [DateTime]::MinValue }
}

function ConvertTo-OrchUsageEpochMs {
    param([string] $Stamp)
    $d = ConvertTo-OrchUsageDate $Stamp
    if ($d -eq [DateTime]::MinValue) { return $null }
    try { return [long]([DateTimeOffset]$d.ToUniversalTime()).ToUnixTimeMilliseconds() } catch { return $null }
}

function ConvertTo-OrchUsageIsoUtc {
    param($Value)
    if ($Value -is [DateTime]) {
        $d = [DateTime]$Value
        if ($d.Kind -eq [DateTimeKind]::Unspecified) { $d = [DateTime]::SpecifyKind($d, [DateTimeKind]::Local) }
        return $d.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
    }
    $d = ConvertTo-OrchUsageDate ([string]$Value)
    if ($d -eq [DateTime]::MinValue) { return '' }
    return $d.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchUsageDayOf {
    param([string] $Stamp)
    $d = ConvertTo-OrchUsageDate $Stamp
    if ($d -eq [DateTime]::MinValue) { return '' }
    return $d.ToLocalTime().ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
}

function New-OrchUsageTotalsZero {
    return [ordered]@{ input = [long]0; cacheWrite = [long]0; cacheRead = [long]0; output = [long]0; total = [long]0; messages = [long]0 }
}

function Add-OrchUsageDayTotals {
    param($Sum, $Row)
    foreach ($n in @('input', 'cacheWrite', 'cacheRead', 'output', 'messages')) {
        $Sum[$n] = [long]$Sum[$n] + [long]$Row.$n
    }
    $Sum.total = [long]$Sum.input + [long]$Sum.cacheWrite + [long]$Sum.cacheRead + [long]$Sum.output
}

function Get-OrchUsageProviderWindow {
    param($Days, [string] $Provider, [string] $FromDate)
    $sum = New-OrchUsageTotalsZero
    foreach ($d in @($Days)) {
        if ([string]$d.provider -ne $Provider) { continue }
        if (-not [string]::IsNullOrWhiteSpace($FromDate) -and [string]$d.date -lt $FromDate) { continue }
        Add-OrchUsageDayTotals $sum $d
    }
    $sum.cacheReadShare = 0.0
    if ([long]$sum.total -gt 0) {
        $sum.cacheReadShare = [math]::Round(100.0 * [double]$sum.cacheRead / [double]$sum.total, 1)
    }
    return $sum
}

function Get-OrchUsageTestHealth {
    param([string] $Root)
    $read = Read-OrchResults $Root
    $path = Get-OrchResultsPath $Root
    $result = [ordered]@{
        available = [IO.File]::Exists($path); label = 'runs'; passed = 0; total = 0; failures = 0
        records = @()
    }
    if (-not $result.available) { return $result }
    $since = [DateTime]::UtcNow.AddHours(-24)
    $window = @()
    foreach ($rec in @($read.Records)) {
        $when = ConvertTo-OrchUsageDate ([string]$rec.utc)
        if ($when -ne [DateTime]::MinValue -and $when.ToUniversalTime() -ge $since) { $window += $rec }
    }
    $hasCounts = ($window.Count -gt 0)
    foreach ($rec in $window) {
        if ($null -eq $rec.PSObject.Properties['passed'] -or $null -eq $rec.PSObject.Properties['failed']) { $hasCounts = $false; break }
    }
    $result.label = $(if ($hasCounts) { 'tests' } else { 'runs' })
    foreach ($rec in $window) {
        if ($hasCounts) {
            $p = [int]$rec.passed; $f = [int]$rec.failed; $s = 0
            if ($null -ne $rec.PSObject.Properties['skipped'] -and -not [string]::IsNullOrWhiteSpace([string]$rec.skipped)) { $s = [int]$rec.skipped }
            $result.passed += $p; $result.failures += $f; $result.total += ($p + $f + $s)
        } else {
            $status = [string]$rec.status
            if ($status -eq 'pass') { $result.passed++ }
            if ($status -in @('fail', 'refused')) { $result.failures++ }
            $result.total++
        }
    }
    $sevenDays = [DateTime]::UtcNow.AddDays(-7)
    $rows = @()
    foreach ($rec in @($read.Records)) {
        $when = ConvertTo-OrchUsageDate ([string]$rec.utc)
        if ($when -eq [DateTime]::MinValue -or $when.ToUniversalTime() -lt $sevenDays) { continue }
        $rows += [pscustomobject][ordered]@{
            utc = ConvertTo-OrchUsageIsoUtc $when; local = $when.ToLocalTime().ToString('MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture)
            seq = [int]$rec.seq; runId = [string]$rec.runId; requirement = [string]$rec.requirement
            status = [string]$rec.status; passed = $rec.passed; failed = $rec.failed; skipped = $rec.skipped
            durationMs = $rec.durationMs; agent = [string]$rec.agent; slot = [string]$rec.slot
        }
    }
    $result.records = @($rows | Sort-Object utc -Descending)
    return $result
}

function New-OrchUsageProcessRow {
    param([string] $Title, [string] $Label, [string] $Sub, [string] $Id, [string] $Kind,
        [string] $Status, [bool] $Running, $StartEpochMs, $ElapsedSeconds, [string] $Note,
        [string] $Owner, [string] $Path, [string] $LastEvent, [string] $Summary,
        [string] $Branch = '', [string] $Folder = '', $Icons = @(), [bool] $Over = $false,
        [double] $OverRatio = 0, [bool] $OverRed = $false, $SuggestionSeconds = $null,
        [string] $Tool = '', [string] $Source = '', [string] $MailAddress = '', [int] $MailWaiting = 0, [int] $MailUrgent = 0)
    return [ordered]@{
        title = $Title; label = $Label; sub = $Sub; id = $Id; kind = $Kind
        status = $Status; running = $Running; startEpochMs = $StartEpochMs
        elapsedSeconds = $ElapsedSeconds; note = $Note; owner = $Owner; path = $Path
        lastEvent = $LastEvent; summary = $Summary; branch = $Branch; folder = $Folder
        icons = @($Icons); over = $Over; overRatio = $OverRatio; overRed = $OverRed
        suggestionSeconds = $SuggestionSeconds; tool = $Tool; source = $Source
        mailAddress = $MailAddress; mailWaiting = $MailWaiting; mailUrgent = $MailUrgent
    }
}

function Get-OrchUsageProcessView {
    param($Totals, $Now, [string] $Root, $Cli = $null)
    $running = New-Object System.Collections.Generic.List[object]
    $ended = New-Object System.Collections.Generic.List[object]
    $mailSummary = Get-OrchUsageMail $Root
    $fleetRuns = $(if (Get-Command Get-OrchFleetRunMap -ErrorAction SilentlyContinue) { Get-OrchFleetRunMap $Root } else { @{} })
    $available = @()
    if ($null -ne $Cli) { $available = @($Cli.availableIcons) }
    $editorIcons = @()
    if ($null -ne $Cli) { $editorIcons = @(Get-OrchRowIcons '' 'unity' $false $available) }
    foreach ($c in @($Now.claude)) {
        $status = 'Completed'
        if ([string]$c.status -eq 'working') { $status = 'Running' }
        elseif ([string]$c.status -eq 'waiting') { $status = 'Waiting' }
        $start = ConvertTo-OrchUsageEpochMs ([string]$c.first)
        $elapsed = $null
        if ($null -ne $start) { $elapsed = [math]::Round(([DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - [long]$start) / 1000.0, 0) }
        $hasBlender = $false
        if ($null -ne $Cli) { $hasBlender = Test-OrchUsageCliBlenderSource $Cli 'claude' ([string]$c.id) }
        $icons = @()
        if ($null -ne $Cli) { $icons = @(Get-OrchRowIcons 'claude' '' $hasBlender $available) }
        $row = New-OrchUsageProcessRow ([string]$c.name) '' ([string]$c.id + ' · claude') ([string]$c.id) 'claude' $status ($status -in @('Running', 'Waiting')) $start $elapsed ([string]$c.note) 'Claude chat' ([string]$c.path) (ConvertTo-OrchUsageIsoUtc ([string]$c.last)) '' ([string]$c.branch) ([string]$c.cwd) $icons
        if ($status -in @('Running', 'Waiting')) { $running.Add($row) } else { $ended.Add($row) }
    }
    foreach ($d in @($Now.deepseek)) {
        $title = [string]$d.title
        if ([string]::IsNullOrWhiteSpace($title)) { $title = [string]$d.brief }
        if ([string]::IsNullOrWhiteSpace($title)) { $title = [string]$d.folder }
        $start = ConvertTo-OrchUsageEpochMs ([string]$d.start)
        $note = 'events.ndjson ' + [string]$d.eventsLines + ' lines · last write ' + (Format-OrchUsageAge ([double]$d.lastWriteAgeSeconds)) + ' ago'
        $hasBlender = $false
        if ($null -ne $Cli) { $hasBlender = Test-OrchUsageCliBlenderSource $Cli 'deepseek' ([string]$d.folder) }
        $icons = @()
        if ($null -ne $Cli) { $icons = @(Get-OrchRowIcons 'deepseek' '' $hasBlender $available) }
        $mi = Get-OrchUsageMailForAddress $mailSummary (Get-OrchUsageMailRunAddress ([string]$d.path))
        $row = New-OrchUsageProcessRow $title '' ([string]$d.folder + ' · deepseek (' + [string]$d.kind + ')') ([string]$d.folder) 'deepseek' 'Running' $true $start $d.elapsedSeconds $note 'DeepSeek run' ([string]$d.path) (ConvertTo-OrchUsageIsoUtc ([string]$d.recentTime)) ([string]$d.brief) '' '' $icons -MailAddress $mi.address -MailWaiting $mi.waiting -MailUrgent $mi.urgent
        if ($fleetRuns.ContainsKey([int]$d.pid)) { $fr = $fleetRuns[[int]$d.pid]; $row.area = [string]$fr.area; $row.lab = [string]$fr.lab; $row.ownedGlobs = [int]$fr.ownedGlobs; $row.fleetId = [string]$fr.id }
        $running.Add($row)
    }
    if ($null -ne $Cli) {
        foreach ($c in @($Cli.top50 | Where-Object { $_.running })) {
            $label = 'cli · ' + [string]$c.tool + ' · running ' + [string]$c.durationText
            $running.Add((New-OrchUsageProcessRow ([string]$c.command) $label ('cli · ' + [string]$c.source + ' · ' + [string]$c.sourceLabel) ([string]$c.startUtc) 'cli' 'Running' $true $c.startEpochMs $c.elapsedSeconds ([string]$c.overText) ([string]$c.source) '' ([string]$c.startUtc) ([string]$c.command) '' '' $c.icons $c.over $c.overRatio $c.overRed $c.suggestionSeconds $c.tool $c.source))
        }
    }
    foreach ($row in @(Get-OrchUsageBlenderRows $available $Cli)) { $running.Add($row) }
    foreach ($d in @($Now.stopped.recent)) {
        $title = [string]$d.title
        if ([string]::IsNullOrWhiteSpace($title)) { $title = [string]$d.brief }
        if ([string]::IsNullOrWhiteSpace($title)) { $title = [string]$d.folder }
        $note = 'last write ' + (Format-OrchUsageAge ([double]$d.lastWriteAgeSeconds)) + ' ago'
        $hasBlender = $false
        if ($null -ne $Cli) { $hasBlender = Test-OrchUsageCliBlenderSource $Cli 'deepseek' ([string]$d.folder) }
        $icons = @()
        if ($null -ne $Cli) { $icons = @(Get-OrchRowIcons 'deepseek' '' $hasBlender $available) }
        $ended.Add((New-OrchUsageProcessRow $title '' ([string]$d.folder + ' · deepseek (' + [string]$d.kind + ')') ([string]$d.folder) 'deepseek' 'Stopped / no report' $false $null $null $note 'DeepSeek run' ([string]$d.path) (ConvertTo-OrchUsageIsoUtc ([string]$d.recentTime)) ([string]$d.brief) '' '' $icons))
    }
    $cutoff = (Get-Date).AddHours(-12)
    foreach ($r in @($Totals.runs)) {
        if ($null -eq $r.exit) { continue }
        $started = ConvertTo-OrchUsageDate ([string]$r.start)
        if ($started -eq [DateTime]::MinValue -or $started -lt $cutoff) { continue }
        $title = Get-OrchUsageRunTitle ([string]$r.path)
        if ([string]::IsNullOrWhiteSpace($title)) { $title = [string]$r.brief }
        if ([string]::IsNullOrWhiteSpace($title)) { $title = [string]$r.folder }
        $status = $(if ([int]$r.exit -eq 0) { 'Completed' } else { 'Failed' })
        $note = [string]$r.steps + ' steps · exit ' + [string]$r.exit
        $hasBlender = $false
        if ($null -ne $Cli) { $hasBlender = Test-OrchUsageCliBlenderSource $Cli 'deepseek' ([string]$r.folder) }
        $icons = @()
        if ($null -ne $Cli) { $icons = @(Get-OrchRowIcons 'deepseek' '' $hasBlender $available) }
        $ended.Add((New-OrchUsageProcessRow $title '' ([string]$r.folder + ' · deepseek (' + [string]$r.kind + ')') ([string]$r.folder) 'deepseek' $status $false $null $r.elapsed $note 'DeepSeek run' ([string]$r.path) (ConvertTo-OrchUsageIsoUtc $started) ([string]$r.brief) '' '' $icons))
    }
    $job = $Now.editor.job
    if ($job.available -and -not [string]::IsNullOrWhiteSpace([string]$job.job)) {
        $name = [string]$job.job
        if ($job.running) {
            if ($job.stale) {
                $label = 'current job · ' + $name + ' · running? stale (' + (Format-OrchUsageClock $job.elapsedSeconds) + ', likely a domain reload killed it)'
                $staleNote = 'started ' + (Format-OrchUsageAge $job.elapsedSeconds) + ' ago'
                $running.Add((New-OrchUsageProcessRow 'editor job' $label 'editor · job' $name 'editor' 'Waiting' $true (ConvertTo-OrchUsageEpochMs ([string]$job.startedUtc)) $job.elapsedSeconds $staleNote 'orch' (Get-OrchUsageEditorJobPath $Root) (ConvertTo-OrchUsageIsoUtc ([string]$job.startedUtc)) '' '' '' $editorIcons))
            } else {
                $label = 'current job · ' + $name + ' · running ' + (Format-OrchUsageClock $job.elapsedSeconds)
                $running.Add((New-OrchUsageProcessRow 'editor job' $label 'editor · job' $name 'editor' 'Running' $true (ConvertTo-OrchUsageEpochMs ([string]$job.startedUtc)) $job.elapsedSeconds '' 'orch' '' (ConvertTo-OrchUsageIsoUtc ([string]$job.startedUtc)) '' '' '' $editorIcons))
            }
        } else {
            $okText = $(if ($job.ok -eq $false) { 'failed' } else { 'ok' })
            $finished = ConvertTo-OrchUsageDate ([string]$job.finishedUtc)
            $hhmm = $(if ($finished -eq [DateTime]::MinValue) { 'n/a' } else { $finished.ToLocalTime().ToString('HH:mm', [Globalization.CultureInfo]::InvariantCulture) })
            $age = $(if ($null -ne $job.ageSeconds) { (Format-OrchUsageAge $job.ageSeconds) + ' ago' } else { 'age n/a' })
            $ms = $(if ($null -ne $job.totalMs) { ([string]$job.totalMs) + ' ms' } else { 'ms n/a' })
            $label = 'last job · ' + $name + ' · finished ' + $okText + ' ' + $hhmm + ' (' + $age + ') · ' + $ms
            $status = $(if ($job.ok -eq $false) { 'Failed' } else { 'Completed' })
            $ended.Add((New-OrchUsageProcessRow 'editor job' $label 'editor · job' $name 'editor' $status $false $null $null '' 'orch' '' (ConvertTo-OrchUsageIsoUtc ([string]$job.finishedUtc)) '' '' '' $editorIcons))
        }
    }
    $holder = $Now.editor.holder
    if ($null -ne $holder) {
        $what = [string]$holder.booking
        if ([string]::IsNullOrWhiteSpace($what)) { $what = [string]$holder.owner }
        $label = 'slot · ' + $what + ' · holding ' + (Format-OrchUsageClock $holder.elapsedSeconds)
        $start = $null
        if ($null -ne $holder.elapsedSeconds) { $start = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds() - [long]([double]$holder.elapsedSeconds * 1000) }
        $running.Add((New-OrchUsageProcessRow 'editor slot' $label 'queue · slot' ([string]$holder.id) 'editor' 'Running' $true $start $holder.elapsedSeconds ([string]$holder.owner) 'orch queue' '' (ConvertTo-OrchUsageIsoUtc ([string]$holder.since)) '' '' '' $editorIcons))
    } else {
        $ended.Add((New-OrchUsageProcessRow 'editor slot' 'slot · free' 'queue · slot' '' 'editor' 'Completed' $false $null $null '' 'orch queue' '' '' '' '' '' $editorIcons))
    }
    $endedRows = @($ended | Sort-Object { [string]$_.lastEvent } -Descending)
    if ($endedRows.Count -gt 12) { $endedRows = @($endedRows[0..11]) }
    return @($running.ToArray() + @($endedRows))
}
function Get-OrchUsageActivityHours {
    param($Totals)
    $map = @{}
    foreach ($h in @($Totals.hours)) { $map[[string]$h.hour] = $h }
    $list = @()
    $now = Get-Date
    for ($i = 47; $i -ge 0; $i--) {
        $hour = $now.AddHours(-$i).ToString('yyyy-MM-ddTHH', [Globalization.CultureInfo]::InvariantCulture)
        $c = 0; $d = 0
        if ($map.ContainsKey($hour)) { $c = [int]$map[$hour].claude; $d = [int]$map[$hour].deepseek }
        $list += [ordered]@{ hour = $hour; claude = $c; deepseek = $d }
    }
    return @($list)
}

function Get-OrchUsageViewData {
    param([string] $Root, $Totals, $Now, [string] $Since, [string] $By)
    $names = Read-OrchUsageNames $Root
    $prices = Read-OrchUsagePrices $Root
    $settings = Read-OrchUsageSettings $Root
    $today = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $weekFrom = (Get-Date).Date.AddDays(-6).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $fromDay = $Since
    $days = @()
    foreach ($d in @($Totals.days)) {
        if (-not [string]::IsNullOrWhiteSpace($fromDay) -and [string]$d.date -lt $fromDay) { continue }
        $days += $d
    }
    $sessions = @()
    foreach ($s in @($Totals.sessions)) {
        $lastDay = Get-OrchUsageLocalDay ([string]$s.last)
        if (-not [string]::IsNullOrWhiteSpace($fromDay) -and -not [string]::IsNullOrWhiteSpace($lastDay) -and $lastDay -lt $fromDay) { continue }
        $sessions += [pscustomobject]@{
            id = [string]$s.id; name = (Get-OrchUsageSessionName $s $names); project = [string]$s.project; branch = [string]$s.branch
            last = [string]$s.last; messages = [long]$s.messages; input = [long]$s.input
            cacheWrite = [long]$s.cacheWrite; cacheRead = [long]$s.cacheRead; output = [long]$s.output
            thinking = [long]$s.thinking; total = [long]$s.total; cacheReadShare = [double]$s.cacheReadShare
        }
    }
    $sessions = @($sessions | Sort-Object total -Descending)
    if ($sessions.Count -gt 100) { $sessions = @($sessions[0..99]) }
    $runs = @()
    foreach ($r in @($Totals.runs)) {
        if (-not [string]::IsNullOrWhiteSpace($fromDay) -and [string]$r.start.Substring(0, [Math]::Min(10, [string]$r.start.Length)) -lt $fromDay) { continue }
        $runs += [pscustomobject]@{
            folder = [string]$r.folder; path = [string]$r.path; brief = [string]$r.brief; kind = [string]$r.kind
            start = [string]$r.start; elapsed = $r.elapsed; exit = $r.exit; status = [string]$r.status
            input = [long]$r.input; cacheWrite = [long]$r.cacheWrite; cacheRead = [long]$r.cacheRead
            output = [long]$r.output; total = [long]$r.total; steps = [long]$r.steps
        }
    }
    $runs = @($runs | Sort-Object start -Descending)
    if ($runs.Count -gt 200) { $runs = @($runs[0..199]) }
    $sessionNames = @{}
    foreach ($s in @($sessions)) { $sessionNames[[string]$s.id] = [string]$s.name }
    $runLabels = @{}
    foreach ($r in @($runs)) {
        $label = [string]$r.brief
        if ([string]::IsNullOrWhiteSpace($label)) { $label = [string]$r.folder }
        $runLabels[[string]$r.folder] = $label
    }
    $suggestions = Get-OrchUsageTimeSuggestions -Root $Root
    $cli = Get-OrchUsageCliView -Records $Totals.cli -Running $Totals.cliRunning -Suggestions $suggestions `
        -SessionNames $sessionNames -RunLabels $runLabels -NowUtc ([DateTime]::UtcNow)
    $finished = @($runs | Where-Object { $null -ne $_.exit })
    $passed = @($finished | Where-Object { [int]$_.exit -eq 0 })
    $runSeconds = 0.0
    foreach ($r in $finished) { if ($null -ne $r.elapsed) { $runSeconds += [double]$r.elapsed } }
    $runTokens = [long]0
    foreach ($r in $runs) { $runTokens += [long]$r.total }
    $rate = 0.0
    if ($finished.Count -gt 0) { $rate = [math]::Round(100.0 * $passed.Count / $finished.Count, 1) }
    $runStats = [ordered]@{ count = $runs.Count; finished = $finished.Count; passed = $passed.Count; passRate = $rate; tokens = $runTokens; seconds = [math]::Round($runSeconds, 1) }
    $checks = $Totals.checks
    $checkView = [ordered]@{ available = $false; todayRuns = 0; todayPassRuns = 0; todayFailRuns = 0; totalRecords = 0 }
    if ($null -ne $checks) {
        $checkView.available = [bool]$checks.available; $checkView.todayRuns = [int]$checks.todayRuns
        $checkView.todayPassRuns = [int]$checks.todayPassRuns; $checkView.todayFailRuns = [int]$checks.todayFailRuns
        $checkView.totalRecords = [int]$checks.totalRecords
    }
    $tc = Get-OrchUsageProviderWindow $days 'claude' $today
    $td = Get-OrchUsageProviderWindow $days 'deepseek' $today
    $wc = Get-OrchUsageProviderWindow $days 'claude' $weekFrom
    $wd = Get-OrchUsageProviderWindow $days 'deepseek' $weekFrom
    $missing = @()
    $cost = 0.0
    $todayModels = @($Totals.models | Where-Object { [string]$_.date -eq $today })
    if ([long]$tc.total -gt 0 -and $todayModels.Count -eq 0) { $missing += 'claude (models not cached)' }
    foreach ($m in $todayModels) {
        $price = $null
        if ($null -ne $prices) {
            if ($prices.claude.ContainsKey([string]$m.model)) { $price = $prices.claude[[string]$m.model] }
            elseif ($null -ne $prices.claudeDefault) { $price = $prices.claudeDefault }
        }
        if ($null -eq $price) { $missing += [string]$m.model; continue }
        $cr = [long]$m.cacheRead
        if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_DROP_CACHE_READ') -eq '1') { $cr = [long]0 }
        $cost += ([double]$m.input * $price.input + [double]$m.cacheWrite * $price.cacheWrite +
            [double]$cr * $price.cacheRead + [double]$m.output * $price.output) / 1000000.0
    }
    if ([long]$td.total -gt 0) {
        if ($null -eq $prices -or $null -eq $prices.deepseek) { $missing += 'deepseek' }
        else {
            $p = $prices.deepseek
            $cr = [long]$td.cacheRead
            if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_DROP_CACHE_READ') -eq '1') { $cr = [long]0 }
            $cost += ([double]$td.input * $p.input + [double]$td.cacheWrite * $p.cacheWrite +
                [double]$cr * $p.cacheRead + [double]$td.output * $p.output) / 1000000.0
        }
    }
    $missing = @($missing | Select-Object -Unique)
    $budget = $settings.dailyBudgetUsd
    $budgetSet = ($null -ne $budget)
    $pct = 0.0
    if ($budgetSet -and [double]$budget -gt 0) { $pct = [math]::Round(100.0 * $cost / [double]$budget, 1); if ($pct -gt 100) { $pct = 100 } }
    $spend = [ordered]@{
        cost = [math]::Round($cost, 4); costText = (Format-OrchUsageSpend $cost); missing = @($missing)
        budgetUsd = $budget; budgetSet = $budgetSet; pct = $pct
    }
    $working = @($Now.claude | Where-Object { [string]$_.status -eq 'working' }).Count + @($Now.deepseek).Count
    $waiting = @($Now.claude | Where-Object { [string]$_.status -eq 'waiting' }).Count
    $knownSessions = @($Totals.sessions | Where-Object { (Get-OrchUsageDayOf ([string]$_.last)) -eq $today }).Count
    $knownRuns = @($Totals.runs | Where-Object { (Get-OrchUsageDayOf ([string]$_.start)) -eq $today }).Count
    $holder = $Now.editor.holder
    $editorHeld = ($null -ne $holder)
    $editorWhat = ''
    if ($editorHeld) { $editorWhat = [string]$holder.booking; if ([string]::IsNullOrWhiteSpace($editorWhat)) { $editorWhat = [string]$holder.owner } }
    $agents = [ordered]@{
        working = $working; knownToday = ($knownSessions + $knownRuns); waiting = $waiting
        editorHeld = $editorHeld; editorWhat = $editorWhat
        editorText = $(if ($editorHeld) { 'held by ' + $editorWhat } else { 'free' })
        editorSlots = $(if ($editorHeld) { '1 / 1' } else { '0 / 1' })
    }
    $calls = @()
    foreach ($c in @($Now.calls)) {
        $local = ConvertTo-OrchUsageDate ([string]$c.utc)
        $calls += [pscustomobject][ordered]@{
            utc = [string]$c.utc; startUtc = [string]$c.startUtc
            local = $(if ($local -eq [DateTime]::MinValue) { '' } else { $local.ToLocalTime().ToString('MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture) })
            slot = [string]$c.slot; actor = [string]$c.actor; exit = $c.exit; durationMs = $c.durationMs
        }
    }
    $bookings = @(($Totals.bookings | Select-Object -Last 100))
    $health = Get-OrchUsageTestHealth $Root
    $dispatch = [ordered]@{ inboxNew = 0; new = @() }
    if (Get-Command Get-OrchDispatchSummary -ErrorAction SilentlyContinue) { $dispatch = Get-OrchDispatchSummary $Root }
    foreach ($s in @($sessions)) {
        $hasBlender = Test-OrchUsageCliBlenderSource $cli 'claude' ([string]$s.id)
        $s | Add-Member -NotePropertyName icons -NotePropertyValue @(Get-OrchRowIcons 'claude' '' $hasBlender $cli.availableIcons) -Force
    }
    foreach ($r in @($runs)) {
        $hasBlender = Test-OrchUsageCliBlenderSource $cli 'deepseek' ([string]$r.folder)
        $r | Add-Member -NotePropertyName icons -NotePropertyValue @(Get-OrchRowIcons 'deepseek' '' $hasBlender $cli.availableIcons) -Force
    }
    $split = [ordered]@{
        claudeTotal = [long]$tc.total; deepseekTotal = [long]$td.total
        claudeCacheReadShare = [double]$tc.cacheReadShare
        claudeIcons = @(Get-OrchRowIcons 'claude' '' $false $cli.availableIcons)
        deepseekIcons = @(Get-OrchRowIcons 'deepseek' '' $false $cli.availableIcons)
    }
    return [ordered]@{
        generatedUtc = (Get-OrchUtc); staleAfterSeconds = 60; testData = (Test-OrchUsageUnderTest $Root)
        localNow = (Get-Date).ToString('HH:mm', [Globalization.CultureInfo]::InvariantCulture)
        since = $Since; by = $By; today = $today
        spend = $spend; tokens = [ordered]@{
            todayClaude = $tc; todayDeepSeek = $td; weekClaude = $wc; weekDeepSeek = $wd
            total = [long]$tc.total + [long]$td.total; messages = [long]$tc.messages + [long]$td.messages
            input = [long]$tc.input + [long]$td.input; output = [long]$tc.output + [long]$td.output
            cacheWrite = [long]$tc.cacheWrite + [long]$td.cacheWrite; cacheRead = [long]$tc.cacheRead + [long]$td.cacheRead
        }
        agents = $agents; testHealth = $health; split = $split; cli = $cli
        fleet = (Get-OrchUsageFleet $Root)
        mail = (Get-OrchUsageMail $Root)
        resources = (Get-OrchUsageResources $Root $Now)
        processes = @(Get-OrchUsageProcessView $Totals $Now $Root $cli)
        activity = [ordered]@{ hours = @(Get-OrchUsageActivityHours $Totals) }
        sessions = @($sessions); runs = @($runs); runStats = $runStats; days = @($days)
        bookings = @($bookings); checks = $checkView; calls = @($calls); results = @($health.records)
        decisions = @($Now.decisions); holds = @($Now.editor.holds); prices = $prices
        dispatch = $dispatch
    }
}

function Write-OrchUsagePage {
    param([string] $Root, $Totals, $Now, [string] $Since, [string] $By)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $view = Get-OrchUsageViewData -Root $Root -Totals $Totals -Now $Now -Since $Since -By $By
    $html = Get-OrchUsagePageBody $view
    $clock.Stop()
    $html = $html.Replace('__BUILD_MS__', [string][math]::Round($clock.Elapsed.TotalMilliseconds, 0))
    $json = ConvertTo-Json -InputObject $view -Depth 18 -Compress
    $json = $json.Replace('&', '\u0026').Replace('<', '\u003c').Replace('>', '\u003e')
    $json = $json.Replace(([string][char]0x2028), '\u2028').Replace(([string][char]0x2029), '\u2029')
    $html = $html.Replace('__DATA__', $json)
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($html)
    if ($bytes.Length -ge 2 * 1024 * 1024) {
        # A very long history must not make the page unreadable or exceed the 2 MB cap.
        $view.sessions = @($view.sessions | Select-Object -First 20)
        $view.runs = @($view.runs | Select-Object -First 50)
        $view.bookings = @($view.bookings | Select-Object -First 20)
        $view.results = @($view.results | Select-Object -First 50)
        $view.processes = @($view.processes | Select-Object -First 20)
        $json = ConvertTo-Json -InputObject $view -Depth 18 -Compress
        $json = $json.Replace('&', '\u0026').Replace('<', '\u003c').Replace('>', '\u003e')
        $html = $html.Replace('__DATA__', $json)
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($html)
    }
    if ($bytes.Length -ge 2 * 1024 * 1024) { Throw-Orch 4 'usage page would exceed 2 MB' }
    $usageDir = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
    $path = Join-Path $usageDir 'index.html'
    Write-OrchTextAtomic -Path $path -Text $html
    return [pscustomobject]@{ Path = $path; Bytes = $bytes.Length; BuildMs = [math]::Round($clock.Elapsed.TotalMilliseconds, 0) }
}
