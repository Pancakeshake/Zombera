# OrchWeeklyLeft.ps1 - weekly provider budget as a remaining percentage, from local data.
# One window only: 10080 minutes (7 days). Missing/invalid data stays unknown, never 0/100.
# Manual user readings are keyed provider+window and supersede an older cached reading.
# Manual schema: <Root>\usage\weekly-left-manual.json (or weekly-observations.json)
#   {"version":1,"readings":[{"provider":"claude","windowMinutes":10080,
#     "usedPercent":100,"observedUtc":"2026-11-07T04:42:44.324Z",
#     "resetsAt":"2026-11-13T23:02:43Z","source":"user.say 895","note":"..."}]}
# weekly-observations.json accepts the same rows under "observations" and also
# "windowDurationMins"/"asOfUtc". A reading expires at resetsAt, or after the standard
# stale threshold when no reset is known; it is never reported fresh forever.
# Windows PowerShell 5.1 only. Read-only: no auth file, no network, no payment.

if (-not (Test-Path function:Get-OrchUtc)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

$script:OrchWeeklyWindowMinutes = 10080
# A weekly reading older than six hours is shown as stale. The known Claude cache from
# 2026-11-06T23:13:38Z is older than this and must not be presented as current.
$script:OrchWeeklyStaleSeconds = 21600
$script:OrchWeeklyCodexSessionsDefault = 'C:\Users\codyc\.codex\sessions'

function ConvertTo-OrchWeeklyNumber {
    param($Value)
    if ($null -eq $Value -or $Value -is [bool]) { return $null }
    try {
        $n = [Convert]::ToDouble($Value, [Globalization.CultureInfo]::InvariantCulture)
        if ([double]::IsNaN($n) -or [double]::IsInfinity($n)) { return $null }
        return $n
    } catch { return $null }
}

function ConvertTo-OrchWeeklyUtc {
    param($Value)
    if ($null -eq $Value) { return [DateTime]::MinValue }
    if ($Value -is [DateTime]) { return ([DateTime]$Value).ToUniversalTime() }
    $text = [string]$Value
    if ([string]::IsNullOrWhiteSpace($text)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

function Format-OrchWeeklyUtc {
    param([DateTime] $Value)
    if ($Value -eq [DateTime]::MinValue) { return '' }
    return $Value.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
}

function ConvertTo-OrchWeeklyEpoch {
    param($Value)
    $n = ConvertTo-OrchWeeklyNumber $Value
    if ($null -eq $n) { return '' }
    try { return [DateTimeOffset]::FromUnixTimeSeconds([long][math]::Floor($n)).UtcDateTime.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture) }
    catch { return '' }
}

function ConvertTo-OrchWeeklyLabelKey {
    param($Label)
    $text = ([string]$Label).ToLowerInvariant()
    $text = $text.Replace([string][char]0x00B7, '').Replace('.', '')
    return ([regex]::Replace($text, '\s+', ''))
}

function Get-OrchCodexWeeklySessionsRoot {
    param([string] $Root)
    if (Test-OrchUnderTestState $Root) {
        $override = $env:ORCH_TEST_CODEX_SESSIONS_ROOT
        if (-not [string]::IsNullOrWhiteSpace($override)) {
            try { return [IO.Path]::GetFullPath($override) } catch { return '' }
        }
        return ''
    }
    return $script:OrchWeeklyCodexSessionsDefault
}

# Fourteen bounded day folders, newest first, then only the newest three files.
function Get-OrchWeeklyCodexFiles {
    param([string] $SessionsRoot, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    if ([string]::IsNullOrWhiteSpace($SessionsRoot)) { return @() }
    $files = New-Object 'System.Collections.Generic.List[object]'
    $today = $NowUtc.ToLocalTime().Date
    for ($offset = 0; $offset -lt 14; $offset++) {
        $day = $today.AddDays(-$offset)
        $dir = Join-Path (Join-Path (Join-Path $SessionsRoot $day.ToString('yyyy')) $day.ToString('MM')) $day.ToString('dd')
        try {
            $info = New-Object IO.DirectoryInfo($dir)
            if (-not $info.Exists) { continue }
            if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
            foreach ($file in @($info.GetFiles('rollout-*.jsonl', [IO.SearchOption]::TopDirectoryOnly))) {
                if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
                $files.Add($file)
            }
        } catch { continue }
    }
    return @($files | Sort-Object -Property LastWriteTimeUtc -Descending | Select-Object -First 3)
}

function Read-OrchWeeklyTailText {
    param([string] $Path, [int] $MaxBytes = 1048576)
    if (-not [IO.File]::Exists($Path)) { return '' }
    $fs = $null
    try {
        $fs = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        $take = [Math]::Min([long]$MaxBytes, [long]$fs.Length)
        if ($take -le 0) { return '' }
        $null = $fs.Seek(-$take, [IO.SeekOrigin]::End)
        $bytes = New-Object byte[] ([int]$take)
        $read = 0
        while ($read -lt $take) {
            $n = $fs.Read($bytes, $read, [int]($take - $read))
            if ($n -le 0) { break }
            $read += $n
        }
        return (New-Object Text.UTF8Encoding($false, $false)).GetString($bytes, 0, $read)
    } catch { return '' } finally { if ($null -ne $fs) { $fs.Dispose() } }
}

function ConvertTo-OrchWeeklyReset {
    param($Value)
    if ($null -eq $Value -or $Value -is [bool]) { return [DateTime]::MinValue }
    $n = ConvertTo-OrchWeeklyNumber $Value
    if ($null -ne $n -and $n -gt 1000000000) {
        try { return [DateTimeOffset]::FromUnixTimeSeconds([long][math]::Floor($n)).UtcDateTime } catch { return [DateTime]::MinValue }
    }
    return (ConvertTo-OrchWeeklyUtc $Value)
}

function New-OrchWeeklyView {
    param([string] $Provider)
    return [ordered]@{
        provider = $Provider; windowMinutes = [int]$script:OrchWeeklyWindowMinutes
        usedPercent = $null; leftPercent = $null; available = $false; unknown = $true
        reason = 'no weekly measurement'; asOfUtc = ''; ageSeconds = $null; stale = $true
        source = ''; windowSlot = ''; resetsAt = ''; manual = $null; measurement = $null
        freshness = 'unknown'; resetPassed = $false; expiresUtc = ''
    }
}

function Set-OrchWeeklyPercent {
    param($View, $UsedPercent, [string] $Reason = '')
    $n = ConvertTo-OrchWeeklyNumber $UsedPercent
    if ($null -eq $n -or $n -lt 0 -or $n -gt 100) {
        $View.usedPercent = $null; $View.leftPercent = $null; $View.available = $false; $View.unknown = $true
        $View.reason = $(if ($Reason) { $Reason } else { 'invalid used_percent; not treated as 0 or 100' })
        return $View
    }
    $View.usedPercent = [math]::Round($n, 2)
    $left = 100.0 - $n
    if ($left -lt 0) { $left = 0 }
    if ($left -gt 100) { $left = 100 }
    $View.leftPercent = [math]::Round($left, 2)
    $View.available = $true; $View.unknown = $false; $View.reason = ''
    return $View
}

function Complete-OrchWeeklyView {
    param($View, [string] $AsOf, [string] $Source, $NowUtc)
    $View.asOfUtc = [string]$AsOf
    $View.source = [string]$Source
    $when = ConvertTo-OrchWeeklyUtc $AsOf
    if ($when -eq [DateTime]::MinValue) {
        $View.ageSeconds = $null; $View.stale = $true
    } else {
        $age = [math]::Round(($NowUtc - $when).TotalSeconds, 0)
        if ($age -lt 0) { $age = 0 }
        $View.ageSeconds = $age
        $View.stale = ($age -gt $script:OrchWeeklyStaleSeconds)
    }
    $reset = ConvertTo-OrchWeeklyReset ([string]$View.resetsAt)
    if ($reset -ne [DateTime]::MinValue) {
        $View.resetPassed = ($reset -le $NowUtc)
        if ($View.resetPassed) {
            $View.stale = $true
            $View.reason = 'reset passed; last known reading only'
        }
    }
    return $View
}

function Get-OrchClaudeWeeklyMeasurement {
    param([string] $Root, $NowUtc)
    $view = New-OrchWeeklyView 'claude'
    $path = Join-Path (Join-Path $Root 'usage') 'claude-plan.json'
    if (-not [IO.File]::Exists($path)) { $view.reason = 'claude-plan.json missing'; return $view }
    try { $file = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { $view.reason = 'claude-plan.json malformed'; return $view }
    if ($null -eq $file -or $null -eq $file.PSObject.Properties['windows']) { $view.reason = 'claude-plan has no windows'; return $view }
    $best = $null; $bestRank = 99
    foreach ($w in @($file.windows)) {
        if ($null -eq $w) { continue }
        $key = ConvertTo-OrchWeeklyLabelKey $w.label
        $rank = 99
        if ($key -eq 'weeklyallmodels') { $rank = 0 }
        elseif ($key -eq 'weekly') { $rank = 1 }
        elseif ($key.StartsWith('weekly')) { $rank = 2 }
        if ($rank -lt $bestRank) { $bestRank = $rank; $best = $w }
    }
    if ($null -eq $best) { $view.reason = 'no weekly window (5-hour is not weekly)'; return $view }
    $view.windowSlot = [string]$best.label
    $view.resetsAt = [string]$best.resetsAt
    $used = $null
    if ($null -ne $best.PSObject.Properties['percentUsed']) { $used = $best.percentUsed }
    $null = Set-OrchWeeklyPercent $view $used
    return (Complete-OrchWeeklyView $view ([string]$file.asOfUtc) 'claude-plan' $NowUtc)
}

function Get-OrchCodexWeeklyMeasurement {
    param([string] $Root, $NowUtc)
    $view = New-OrchWeeklyView 'codex'
    $sessions = Get-OrchCodexWeeklySessionsRoot $Root
    if ([string]::IsNullOrWhiteSpace($sessions)) { $view.reason = 'no local Codex sessions seam'; return $view }
    $files = @(Get-OrchWeeklyCodexFiles $sessions $NowUtc)
    if ($files.Count -eq 0) { $view.reason = 'no local Codex rollouts'; return $view }
    $best = $null; $bestTime = [DateTime]::MinValue; $bestFile = ''
    foreach ($file in $files) {
        $text = Read-OrchWeeklyTailText $file.FullName
        foreach ($line in @($text -split "`n")) {
            if ($line.IndexOf('"rate_limits"', [StringComparison]::Ordinal) -lt 0) { continue }
            $event = $null
            try { $event = ConvertFrom-Json -InputObject $line -ErrorAction Stop } catch { continue }
            $limits = $null
            try { $limits = $event.payload.rate_limits } catch { $limits = $null }
            if ($null -eq $limits) { continue }
            $stamp = ConvertTo-OrchWeeklyUtc $event.timestamp
            if ($stamp -eq [DateTime]::MinValue) { $stamp = $file.LastWriteTimeUtc }
            if ($null -ne $best -and $stamp -lt $bestTime) { continue }
            foreach ($slot in @('primary', 'secondary')) {
                $w = $null
                if ($null -ne $limits.PSObject.Properties[$slot]) { $w = $limits.$slot }
                if ($null -eq $w) { continue }
                $minutes = ConvertTo-OrchWeeklyNumber $w.window_minutes
                if ($null -eq $minutes -or [long]$minutes -ne [long]$script:OrchWeeklyWindowMinutes) { continue }
                $best = [pscustomobject]@{ Window = $w; Slot = $slot; Stamp = $stamp; File = $file.Name }
                $bestTime = $stamp; $bestFile = $file.Name
                break
            }
        }
    }
    if ($null -eq $best) { $view.reason = 'no 10080-minute rate_limits window in local rollouts'; return $view }
    $view.windowSlot = $best.Slot
    if ($null -ne $best.Window.PSObject.Properties['resets_at']) { $view.resetsAt = ConvertTo-OrchWeeklyEpoch $best.Window.resets_at }
    $used = $null
    if ($null -ne $best.Window.PSObject.Properties['used_percent']) { $used = $best.Window.used_percent }
    $null = Set-OrchWeeklyPercent $view $used
    $view.sourceDetail = $bestFile
    return (Complete-OrchWeeklyView $view (Format-OrchWeeklyUtc $bestTime) 'codex-rollout' $NowUtc)
}

function Get-OrchWeeklyManualReadings {
    param([string] $Root, [string] $Provider = '')
    $out = @()
    foreach ($pathName in @('weekly-left-manual.json', 'weekly-observations.json')) {
        $path = Join-Path (Join-Path $Root 'usage') $pathName
        if (-not [IO.File]::Exists($path)) { continue }
        try { $doc = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
        catch { continue }
        if ($null -eq $doc) { continue }
        $rows = @()
        if ($null -ne $doc.PSObject.Properties['readings']) { $rows = @($doc.readings) }
        elseif ($null -ne $doc.PSObject.Properties['observations']) { $rows = @($doc.observations) }
        foreach ($r in @($rows)) {
            if ($null -eq $r) { continue }
            $p = ([string]$r.provider).ToLowerInvariant()
            if ($p -notin @('codex', 'claude')) { continue }
            if ($Provider -and $p -ne $Provider) { continue }
            $minutes = $null
            if ($null -ne $r.PSObject.Properties['windowMinutes']) { $minutes = ConvertTo-OrchWeeklyNumber $r.windowMinutes }
            if ($null -eq $minutes -and $null -ne $r.PSObject.Properties['windowDurationMins']) { $minutes = ConvertTo-OrchWeeklyNumber $r.windowDurationMins }
            if ($null -eq $minutes -or [long]$minutes -ne [long]$script:OrchWeeklyWindowMinutes) { continue }
            $observedRaw = $r.observedUtc
            if ($null -eq $observedRaw -and $null -ne $r.PSObject.Properties['asOfUtc']) { $observedRaw = $r.asOfUtc }
            $observed = ConvertTo-OrchWeeklyUtc $observedRaw
            if ($observed -eq [DateTime]::MinValue) { continue }
            $used = ConvertTo-OrchWeeklyNumber $r.usedPercent
            if ($null -eq $used -or $used -lt 0 -or $used -gt 100) { continue }
            $resetRaw = ''
            if ($null -ne $r.PSObject.Properties['resetsAt']) { $resetRaw = [string]$r.resetsAt }
            elseif ($null -ne $r.PSObject.Properties['resetAt']) { $resetRaw = [string]$r.resetAt }
            $out += [pscustomobject]@{
                Provider = $p; UsedPercent = [double]$used; ObservedUtc = (Format-OrchWeeklyUtc $observed)
                Observed = $observed; Source = $(if ($r.source) { [string]$r.source } else { 'user-manual' })
                Note = $(if ($r.note) { [string]$r.note } elseif ($r.sourceUserSeq) { 'user.say ' + [string]$r.sourceUserSeq } else { '' })
                ResetsAt = $resetRaw
            }
        }
    }
    return @($out | Sort-Object -Property Observed)
}

function Get-OrchWeeklyLeft {
    param([string] $Root, [string] $Provider, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    $view = $(if ($Provider -eq 'claude') { Get-OrchClaudeWeeklyMeasurement $Root $NowUtc } else { Get-OrchCodexWeeklyMeasurement $Root $NowUtc })
    $manual = @(Get-OrchWeeklyManualReadings -Root $Root -Provider $Provider)
    $chosen = $null
    if ($manual.Count -gt 0) {
        $chosen = $manual[$manual.Count - 1]
        $measurementTime = ConvertTo-OrchWeeklyUtc $view.asOfUtc
        if ($null -eq $view.leftPercent -or $chosen.Observed -ge $measurementTime) {
            $view.measurement = [ordered]@{
                usedPercent = $view.usedPercent; leftPercent = $view.leftPercent; asOfUtc = $view.asOfUtc
                source = $view.source; stale = $view.stale; unknown = $view.unknown
            }
            $reset = ConvertTo-OrchWeeklyReset ([string]$chosen.ResetsAt)
            $expires = $chosen.Observed.AddSeconds($script:OrchWeeklyStaleSeconds)
            if ($reset -ne [DateTime]::MinValue -and $reset -lt $expires) { $expires = $reset }
            $expired = ($reset -ne [DateTime]::MinValue -and $NowUtc -ge $reset) -or
                ($NowUtc - $chosen.Observed).TotalSeconds -gt $script:OrchWeeklyStaleSeconds
            $view.manual = [ordered]@{
                usedPercent = $chosen.UsedPercent; observedUtc = $chosen.ObservedUtc
                source = $chosen.Source; note = $chosen.Note; resetsAt = [string]$chosen.ResetsAt
            }
            $null = Set-OrchWeeklyPercent $view $chosen.UsedPercent
            $view.asOfUtc = $chosen.ObservedUtc
            $view.source = $chosen.Source
            $view.resetsAt = [string]$chosen.ResetsAt
            $view.expiresUtc = (Format-OrchWeeklyUtc $expires)
            $view.resetPassed = ($reset -ne [DateTime]::MinValue -and $NowUtc -ge $reset)
            $view.stale = [bool]$expired
            $view.freshness = $(if ($expired) { 'stale' } else { 'manual' })
            if ($expired) { $view.reason = 'manual reading expired; last known reading only' }
            $view.ageSeconds = [math]::Round(($NowUtc - $chosen.Observed).TotalSeconds, 0)
            if ($view.ageSeconds -lt 0) { $view.ageSeconds = 0 }
            return $view
        }
    }
    $view.freshness = $(if ($view.unknown) { 'unknown' } elseif ($view.stale) { 'stale' } else { 'fresh' })
    return $view
}

# Compact sidebar text: remaining percentage only. Details stay in the title/tooltip.
function Get-OrchWeeklyLeftText {
    param($View)
    if ($null -eq $View -or -not [bool]$View.available -or $null -eq $View.leftPercent) { return 'unknown' }
    $text = ([double]$View.leftPercent).ToString('0.#', [Globalization.CultureInfo]::InvariantCulture) + '% left'
    if ([string]$View.freshness -eq 'stale') { $text += ' (stale)' }
    return $text
}

# Convenience for the background chat snapshot and tests.
function Get-OrchWeeklyLeftSummary {
    param([string] $Root, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    return [ordered]@{
        codex = (Get-OrchWeeklyLeft -Root $Root -Provider 'codex' -NowUtc $NowUtc)
        claude = (Get-OrchWeeklyLeft -Root $Root -Provider 'claude' -NowUtc $NowUtc)
    }
}
