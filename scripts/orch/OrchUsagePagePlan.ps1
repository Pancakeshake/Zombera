# OrchUsagePagePlan.ps1 - weekly plan quota cards and compact provider token totals.
# Server markup and the matching in-page redraw. Quota comes only from the existing
# Get-OrchWeeklyLeftSummary; Codex tokens come only from the optional cached
# Get-OrchCodexUsage helper. Nothing here reads a rollout, auth file, network or writes.
# Windows PowerShell 5.1 only.

# The data worker owns the Codex usage helper. Load it only when it has landed.
if (-not (Test-Path function:Get-OrchCodexUsage)) {
    foreach ($module in @(Get-ChildItem -Path $PSScriptRoot -Filter 'OrchCodexUsage*.ps1' -ErrorAction SilentlyContinue | Sort-Object Name)) {
        . $module.FullName
        if (Test-Path function:Get-OrchCodexUsage) { break }
    }
}
if (-not (Test-Path function:Get-OrchWeeklyLeftSummary)) { . (Join-Path $PSScriptRoot 'OrchWeeklyLeft.ps1') }
if (-not (Test-Path function:Get-OrchUsageProviderMark)) { . (Join-Path $PSScriptRoot 'OrchUsagePageChatMarks.ps1') }
if (-not (Test-Path function:Get-OrchAntigravityUsage) -and [IO.File]::Exists((Join-Path $PSScriptRoot 'OrchAntigravityUsage.ps1'))) {
    . (Join-Path $PSScriptRoot 'OrchAntigravityUsage.ps1')
}

function Get-OrchUsagePlanField {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $property = $Object.PSObject.Properties[$Name]
    if ($null -eq $property) { return $Default }
    return $property.Value
}

function Set-OrchUsagePlanField {
    param($Object, [string] $Name, $Value)
    if ($null -eq $Object) { return }
    if ($Object -is [System.Collections.IDictionary]) { $Object[$Name] = $Value; return }
    $null = $Object | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
}

function ConvertTo-OrchUsagePlanText {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Format-OrchUsagePlanNumber {
    param($Value)
    $n = 0.0
    if ($null -eq $Value -or -not [double]::TryParse([string]$Value,
        [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$n)) { return '' }
    if ($n -lt 0) { $n = 0 }
    if ($n -gt 100) { $n = 100 }
    return $n.ToString('0.##', [Globalization.CultureInfo]::InvariantCulture)
}

function Format-OrchUsagePlanPercent {
    param($Value)
    $number = Format-OrchUsagePlanNumber $Value
    if ([string]::IsNullOrWhiteSpace($number)) { return '-' }
    return $number + '%'
}

function Format-OrchUsagePlanStamp {
    param($Value)
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return '' }
    $text = [string]$Value
    try {
        $d = [DateTime]::Parse($text, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind)
        $local = $d.ToLocalTime()
        $zone = [TimeZoneInfo]::Local
        $label = $(if ($zone.IsDaylightSavingTime($local)) { $zone.DaylightName } else { $zone.StandardName })
        if ($zone.Id -eq 'AUS Eastern Standard Time') {
            $label = $(if ($zone.IsDaylightSavingTime($local)) { 'AEDT' } else { 'AEST' })
        }
        return $local.ToString('yyyy-MM-dd HH:mm', [Globalization.CultureInfo]::InvariantCulture) + ' ' + $label
    } catch { return $text }
}

function Format-OrchUsagePlanAge {
    param($Seconds)
    if ($null -eq $Seconds) { return '' }
    $s = [double]$Seconds
    if ($s -lt 0) { $s = 0 }
    if ($s -ge 86400) { return ([long][math]::Floor($s / 86400.0)).ToString() + 'd ago' }
    if ($s -ge 3600) { return ([long][math]::Floor($s / 3600.0)).ToString() + 'h ago' }
    if ($s -ge 60) { return ([long][math]::Floor($s / 60.0)).ToString() + 'm ago' }
    return ([long][math]::Floor($s)).ToString() + 's ago'
}

function New-OrchUsagePlanUnavailable {
    param([string] $Provider)
    return [ordered]@{
        provider = $Provider; windowMinutes = 10080; usedPercent = $null; leftPercent = $null
        available = $false; unknown = $true; reason = 'weekly summary unavailable'; asOfUtc = ''
        ageSeconds = $null; stale = $true; source = ''; windowSlot = ''; resetsAt = ''
        manual = $null; measurement = $null; freshness = 'unknown'; resetPassed = $false; expiresUtc = ''
    }
}

function Test-OrchUsagePlanFutureAsOf {
    param($Plan)
    $raw = [string](Get-OrchUsagePlanField $Plan 'asOfUtc' '')
    if ([string]::IsNullOrWhiteSpace($raw)) { return $false }
    try {
        $when = [DateTime]::Parse($raw, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
        return ($when -gt [DateTime]::UtcNow.AddMinutes(5))
    } catch { return $false }
}

function Get-OrchUsagePlanState {
    param($Plan)
    $available = [bool](Get-OrchUsagePlanField $Plan 'available' $false)
    $unknownRaw = Get-OrchUsagePlanField $Plan 'unknown' $null
    $unknown = $(if ($null -eq $unknownRaw) { -not $available } else { [bool]$unknownRaw })
    $used = Get-OrchUsagePlanField $Plan 'usedPercent' $null
    $left = Get-OrchUsagePlanField $Plan 'leftPercent' $null
    $usedNumber = 0.0; $leftNumber = 0.0
    $usedOk = [double]::TryParse([string]$used, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$usedNumber)
    $leftOk = [double]::TryParse([string]$left, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$leftNumber)
    $finite = (-not [double]::IsNaN($usedNumber) -and -not [double]::IsInfinity($usedNumber) -and
        -not [double]::IsNaN($leftNumber) -and -not [double]::IsInfinity($leftNumber))
    $inRange = ($usedNumber -ge 0 -and $usedNumber -le 100 -and $leftNumber -ge 0 -and $leftNumber -le 100)
    $consistent = ([math]::Abs(($usedNumber + $leftNumber) - 100.0) -le 0.02)
    $known = ($available -and -not $unknown -and $usedOk -and $leftOk -and $finite -and $inRange -and $consistent)
    if (-not $known) { return [ordered]@{ key = 'unknown'; label = 'UNKNOWN'; known = $false; lastKnown = $false } }
    $stale = [bool](Get-OrchUsagePlanField $Plan 'stale' $false)
    $resetPassed = [bool](Get-OrchUsagePlanField $Plan 'resetPassed' $false)
    $manual = $null -ne (Get-OrchUsagePlanField $Plan 'manual' $null)
    $freshness = [string](Get-OrchUsagePlanField $Plan 'freshness' '')
    $lastKnown = ($manual -or $stale -or $resetPassed -or (Test-OrchUsagePlanFutureAsOf $Plan) -or $freshness -in @('manual', 'stale'))
    if ($lastKnown) { return [ordered]@{ key = 'last-known'; label = 'LAST KNOWN'; known = $true; lastKnown = $true } }
    return [ordered]@{ key = 'fresh'; label = 'FRESH'; known = $true; lastKnown = $false }
}

function New-OrchUsagePlanMetaRow {
    param([string] $Label, [string] $Value)
    return '<div><dt>' + (ConvertTo-OrchUsagePlanText $Label) + '</dt><dd>' + (ConvertTo-OrchUsagePlanText $Value) + '</dd></div>'
}

function Get-OrchUsagePlanWindowText {
    param($Plan)
    $minutes = Get-OrchUsagePlanField $Plan 'windowMinutes' $null
    if ($null -eq $minutes) { return 'Weekly window' }
    $n = 0
    if (-not [int]::TryParse([string]$minutes, [ref]$n) -or $n -le 0) { return 'Weekly window' }
    if ($n -eq 10080) { return 'Weekly - 7 days' }
    return 'Window - ' + [string]$n + ' min'
}

function Get-OrchUsagePlanCardHtml {
    param([string] $Provider, $Plan)
    $name = $(if ($Provider -eq 'codex') { 'Codex' } else { 'Claude' })
    $state = Get-OrchUsagePlanState $Plan
    $futureAsOf = Test-OrchUsagePlanFutureAsOf $Plan
    $used = Get-OrchUsagePlanField $Plan 'usedPercent' $null
    $left = Get-OrchUsagePlanField $Plan 'leftPercent' $null
    $usedText = $(if ($state.known) { Format-OrchUsagePlanPercent $used } else { '-' })
    $leftText = $(if ($state.known) { Format-OrchUsagePlanPercent $left } else { '-' })
    $mark = ''
    if (Test-Path function:Get-OrchUsageProviderMark) {
        $mark = Get-OrchUsageProviderMark $Provider 'plan-logo'
    }
    $freshness = [string](Get-OrchUsagePlanField $Plan 'freshness' '')
    if ([string]::IsNullOrWhiteSpace($freshness)) { $freshness = $(if ($state.lastKnown) { 'stale' } else { 'fresh' }) }
    $age = Format-OrchUsagePlanAge (Get-OrchUsagePlanField $Plan 'ageSeconds' $null)
    $freshText = $(if ($state.lastKnown) { 'last known' } else { 'fresh' })
    if ($state.known) {
        $freshText += $(if ($age) { ' - updated ' + $age } else { ' - age not supplied' })
        if ($freshness -eq 'manual') { $freshText += ' - manual reading' }
        if ($state.lastKnown -and $freshness -eq 'stale') { $freshText += ' - stale' }
        if ($futureAsOf) { $freshText += ' - future as-of' }
    }
    $expires = Format-OrchUsagePlanStamp (Get-OrchUsagePlanField $Plan 'expiresUtc' '')
    if ($expires) {
        if ([bool](Get-OrchUsagePlanField $Plan 'stale' $false)) {
            $freshText += ' - expired ' + $expires
        } else {
            $freshText += ' - expires ' + $expires
        }
    }
    $asOf = Format-OrchUsagePlanStamp (Get-OrchUsagePlanField $Plan 'asOfUtc' '')
    $reset = Format-OrchUsagePlanStamp (Get-OrchUsagePlanField $Plan 'resetsAt' '')
    if ([bool](Get-OrchUsagePlanField $Plan 'resetPassed' $false)) { $reset += ' - passed' }
    $source = [string](Get-OrchUsagePlanField $Plan 'source' '')
    $windowText = Get-OrchUsagePlanWindowText $Plan
    $rows = ''
    $rows += New-OrchUsagePlanMetaRow 'Weekly window' $windowText
    $rows += New-OrchUsagePlanMetaRow 'Resets' $(if ($reset) { $reset } else { 'not supplied' })
    $rows += New-OrchUsagePlanMetaRow 'As of' $(if ($asOf) { $asOf } else { 'not supplied' })
    $rows += New-OrchUsagePlanMetaRow 'Source' $(if ($source) { $source } else { 'not supplied' })
    $rows += New-OrchUsagePlanMetaRow 'Freshness' $freshText
    $meter = ''
    if ($state.known) {
        $now = Format-OrchUsagePlanNumber $used
        $width = $now
        $valueText = (Format-OrchUsagePlanPercent $used) + ' used, ' + (Format-OrchUsagePlanPercent $left) + ' remaining, ' + $state.label.ToLowerInvariant()
        $meter = '<div class="plan-meter" role="meter" aria-label="' + (ConvertTo-OrchUsagePlanText ($name + ' weekly plan used')) + '"' +
            ' aria-valuemin="0" aria-valuemax="100" aria-valuenow="' + $now + '" aria-valuetext="' + (ConvertTo-OrchUsagePlanText $valueText) + '">' +
            '<span style="width:' + $width + '%"></span></div>'
    }
    $note = ''
    $reason = [string](Get-OrchUsagePlanField $Plan 'reason' '')
    if (-not $state.known) {
        if ([string]::IsNullOrWhiteSpace($reason)) { $reason = 'no weekly measurement' }
        $note = '<p class="plan-note">No weekly plan reading. ' + (ConvertTo-OrchUsagePlanText $reason) + '.</p>'
    } elseif ($state.lastKnown) {
        $parts = @()
        if (-not [string]::IsNullOrWhiteSpace($reason)) { $parts += $reason }
        if ($futureAsOf) { $parts += 'as-of time is in the future; value is shown as last known, not current' }
        if ($freshness -eq 'manual') { $parts += 'Manual reading; last known value, not a live read' }
        if ($parts.Count -gt 0) { $note = '<p class="plan-note">' + (ConvertTo-OrchUsagePlanText (($parts -join '. ') + '.')) + '</p>' }
    }
    $qLevel = ''
    if ($state.known) {
        $leftNum = 0.0
        if ([double]::TryParse([string]$left, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$leftNum)) {
            $qLevel = if ($leftNum -lt 10.0) { 'crit' } elseif ($leftNum -lt 20.0) { 'warn' } else { 'ok' }
        }
    }
    $qAttr = if ($qLevel) { ' data-quota-level="' + $qLevel + '"' } else { '' }
    $html = '<article class="card plan-card" id="plan-' + $Provider + '" data-provider="' + $Provider +
        '" data-known="' + $state.known.ToString().ToLowerInvariant() + '" data-freshness="' + $state.key + '"' + $qAttr + '>'
    $html += '<div class="plan-head"><div class="plan-title">' + $mark + '<h2 id="plan-title-' + $Provider + '">' + $name + '</h2></div>'
    $html += '<span class="pill plan-state ' + $state.key + '">' + $state.label + '</span></div>'
    $html += '<div class="plan-stats"><div class="plan-stat"><span class="plan-number">' + (ConvertTo-OrchUsagePlanText $usedText) + '</span><span class="plan-word">used</span></div>'
    $html += '<div class="plan-stat"><span class="plan-number">' + (ConvertTo-OrchUsagePlanText $leftText) + '</span><span class="plan-word">remaining</span></div></div>'
    $html += $meter
    $html += '<dl class="plan-meta">' + $rows + '</dl>'
    $html += $note
    return $html + '</article>'
}

function Get-OrchUsagePlanSectionHtml {
    param($View)
    $plan = Get-OrchUsagePlanField $View 'planUsage' $null
    $claude = Get-OrchUsagePlanField $plan 'claude' $null
    $codex = Get-OrchUsagePlanField $plan 'codex' $null
    $agy = Get-OrchUsagePlanField $View 'antigravityUsage' $null
    if ($null -eq $claude) { $claude = New-OrchUsagePlanUnavailable 'claude' }
    if ($null -eq $codex) { $codex = New-OrchUsagePlanUnavailable 'codex' }
    $html = '<section class="card usage-plan" id="usage-plan" aria-labelledby="usage-plan-title">'
    $html += '<div class="card-head"><span id="usage-plan-title">Weekly plan &amp; Antigravity usage</span><span>provider quota &amp; local telemetry</span></div>'
    $html += '<div class="plan-grid" id="plan-usage">'
    $html += (Get-OrchUsagePlanCardHtml 'claude' $claude)
    $html += (Get-OrchUsagePlanCardHtml 'codex' $codex)
    if (Test-Path function:Get-OrchAntigravityPlanCardHtml) { $html += (Get-OrchAntigravityPlanCardHtml $agy) }
    $html += '</div><p class="note">Claude/Codex percentages reflect provider weekly windows. Antigravity and local token totals below are observed locally.</p></section>'
    return $html
}

function Get-OrchUsagePlanTokenText {
    param([string] $Provider, $Sum, [string] $Field, [bool] $Available)
    if (-not $Available) { return '-' }
    if ($Provider -eq 'codex' -and $Field -eq 'cacheWrite') { return 'not reported' }
    if ($Provider -eq 'deepseek' -and $Field -eq 'thinking') { return 'not reported' }
    $value = Get-OrchUsagePlanField $Sum $Field 0
    if ($Field -eq 'messages') { return (Format-OrchUsageNumber $value) }
    return (Format-OrchUsageNumber ([long]$value))
}

function Get-OrchUsagePlanTokenRowHtml {
    param([string] $Provider, [string] $Name, [string] $Window, $Sum, [bool] $Available)
    $mark = ''
    if (Test-Path function:Get-OrchUsageProviderMark) {
        $mark = Get-OrchUsageProviderMark $Provider 'token-logo'
    }
    $html = '<tr data-provider="' + $Provider + '" data-window="' + (ConvertTo-OrchUsagePlanText $Window) + '">'
    $html += '<th scope="row"><span class="token-provider">' + $mark + '<span>' + $Name + '</span></span></th>'
    $html += '<td>' + (ConvertTo-OrchUsagePlanText $Window) + '</td>'
    foreach ($field in @('total', 'input', 'cacheRead', 'cacheWrite', 'output', 'thinking', 'messages')) {
        $html += '<td class="num">' + (ConvertTo-OrchUsagePlanText (Get-OrchUsagePlanTokenText $Provider $Sum $field $Available)) + '</td>'
    }
    return $html + '</tr>'
}

function Get-OrchUsageCodexStatusText {
    param($CodexUsage)
    $available = [bool](Get-OrchUsagePlanField $CodexUsage 'available' $false)
    $notice = [string](Get-OrchUsagePlanField $CodexUsage 'notice' '')
    $backlog = [long](Get-OrchUsagePlanField $CodexUsage 'backlogBytes' 0)
    $pending = [int](Get-OrchUsagePlanField $CodexUsage 'pendingFiles' 0)
    $progress = [long](Get-OrchUsagePlanField $CodexUsage 'bytesRead' 0)
    $backlogText = ''
    if ($backlog -gt 0 -or $pending -gt 0) { $backlogText = ' - backlog ' + $backlog.ToString('N0', [Globalization.CultureInfo]::InvariantCulture) + ' bytes in ' + $pending + ' files' }
    if ($progress -gt 0) { $backlogText += ' - read ' + $progress.ToString('N0', [Globalization.CultureInfo]::InvariantCulture) + ' bytes this pass' }
    if (-not $available) {
        if ([string]::IsNullOrWhiteSpace($notice)) { $notice = 'Codex usage has not been collected.' }
        return 'Codex usage unavailable' + $backlogText + ' - ' + $notice
    }
    $bits = @()
    if ([bool](Get-OrchUsagePlanField $CodexUsage 'partial' $false)) { $bits += 'partial data' }
    if ([bool](Get-OrchUsagePlanField $CodexUsage 'catchingUp' $false)) { $bits += 'collection catching up' }
    if ($backlogText) { $bits += $backlogText.TrimStart(' ', '-') }
    $last = Format-OrchUsagePlanStamp (Get-OrchUsagePlanField $CodexUsage 'latestUsageUtc' '')
    if ($last) { $bits += 'last usage ' + $last } else { $bits += 'last usage not supplied' }
    $collection = Format-OrchUsagePlanStamp (Get-OrchUsagePlanField $CodexUsage 'collectionAsOfUtc' '')
    if (-not $collection) { $collection = Format-OrchUsagePlanStamp (Get-OrchUsagePlanField $CodexUsage 'asOfUtc' '') }
    $label = [string](Get-OrchUsagePlanField $CodexUsage 'asOfLabel' '')
    if ([string]::IsNullOrWhiteSpace($label)) { $label = 'collection' }
    if ($collection) { $bits += $label + ' ' + $collection } else { $bits += $label + ' time not supplied' }
    if (-not [string]::IsNullOrWhiteSpace($notice)) { $bits += $notice }
    return 'Codex: ' + ($bits -join ' - ')
}

function Get-OrchUsagePlanTokenTotalsHtml {
    param($View)
    $tokens = Get-OrchUsagePlanField $View 'tokens' $null
    $codexUsage = Get-OrchUsagePlanField $View 'codexUsage' $null
    $codexAvailable = [bool](Get-OrchUsagePlanField $codexUsage 'available' $false)
    $agyUsage = Get-OrchUsagePlanField $View 'antigravityUsage' $null
    $agyAvailable = [bool](Get-OrchUsagePlanField $agyUsage 'available' $false)
    $providers = @(
        [ordered]@{ provider = 'claude'; name = 'Claude'; today = 'todayClaude'; week = 'weekClaude' },
        [ordered]@{ provider = 'codex'; name = 'Codex'; today = 'todayCodex'; week = 'weekCodex' },
        [ordered]@{ provider = 'deepseek'; name = 'DeepSeek'; today = 'todayDeepSeek'; week = 'weekDeepSeek' },
        [ordered]@{ provider = 'antigravity'; name = 'Antigravity'; today = 'todayAntigravity'; week = 'weekAntigravity' }
    )
    $body = ''
    $shares = @()
    foreach ($p in $providers) {
        $available = if ($p.provider -eq 'codex') { $codexAvailable } elseif ($p.provider -eq 'antigravity') { $agyAvailable } else { $true }
        $todaySum = Get-OrchUsagePlanField $tokens $p.today $null
        $weekSum = Get-OrchUsagePlanField $tokens $p.week $null
        $body += Get-OrchUsagePlanTokenRowHtml $p.provider $p.name 'Today' $todaySum $available
        $body += Get-OrchUsagePlanTokenRowHtml $p.provider $p.name 'Last 7 days' $weekSum $available
        $share = $(if ($available) { (Format-OrchUsageNumber ([double](Get-OrchUsagePlanField $todaySum 'cacheReadShare' 0))) + '%' } else { '-' })
        $shares += ($p.name + ' ' + $share)
    }
    $html = '<section class="card usage-tokens" id="usage-tokens" aria-labelledby="usage-tokens-title">'
    $html += '<div class="card-head"><span id="usage-tokens-title">Local token totals</span><span>Claude - Codex - DeepSeek - Antigravity</span></div>'
    $html += '<p class="note" id="token-scope-note">Observed local tokens from logs this page already reads. This is separate from the provider weekly plan quota above and is never used to infer it. Reasoning is part of output and is not added again.</p>'
    $html += '<div class="table-scroll"><table class="token-table"><thead><tr><th scope="col">Provider</th><th scope="col">Window</th>'
    foreach ($header in @('Total', 'Input', 'Cache read', 'Cache write', 'Output', 'Reasoning', 'Messages / steps')) {
        $html += '<th scope="col" class="num">' + $header + '</th>'
    }
    $html += '</tr></thead><tbody id="token-totals-body">' + $body + '</tbody></table></div>'
    $html += '<p class="note" id="token-cache-share">Cache-read share of today: ' + (ConvertTo-OrchUsagePlanText ($shares -join ' - ')) + '.</p>'
    $codexNote = Get-OrchUsageCodexStatusText $codexUsage
    if ($codexNote) { $html += '<p class="note" id="codex-usage-note">' + (ConvertTo-OrchUsagePlanText $codexNote) + '</p>' }
    else { $html += '<p class="note" id="codex-usage-note"></p>' }
    return $html + '</section>'
}

function Get-OrchUsageCodexSnapshot {
    param([string] $Root)
    $empty = [ordered]@{
        available = $false; days = @(); asOfUtc = ''; collectionAsOfUtc = ''; asOfLabel = ''
        latestUsageUtc = ''; stale = $true; partial = $false; catchingUp = $false
        scope = ''; notice = 'Codex usage helper is not installed.'
    }
    if (-not (Test-Path function:Get-OrchCodexUsage)) { return $empty }
    try { $raw = Get-OrchCodexUsage -Root $Root } catch { $empty.notice = 'Cached Codex usage could not be read.'; return $empty }
    if ($null -eq $raw) { $empty.notice = 'Cached Codex usage could not be read.'; return $empty }
    $snapshot = [ordered]@{
        available = [bool](Get-OrchUsagePlanField $raw 'available' $false)
        days = @(Get-OrchUsagePlanField $raw 'days' @())
        asOfUtc = [string](Get-OrchUsagePlanField $raw 'asOfUtc' '')
        collectionAsOfUtc = [string](Get-OrchUsagePlanField $raw 'collectionAsOfUtc' '')
        asOfLabel = [string](Get-OrchUsagePlanField $raw 'asOfLabel' '')
        latestUsageUtc = [string](Get-OrchUsagePlanField $raw 'latestUsageUtc' '')
        stale = [bool](Get-OrchUsagePlanField $raw 'stale' $true)
        partial = [bool](Get-OrchUsagePlanField $raw 'partial' $false)
        catchingUp = [bool](Get-OrchUsagePlanField $raw 'catchingUp' $false)
        backlogBytes = [long](Get-OrchUsagePlanField $raw 'backlogBytes' 0)
        pendingFiles = [int](Get-OrchUsagePlanField $raw 'pendingFiles' 0)
        bytesRead = [long](Get-OrchUsagePlanField $raw 'bytesRead' 0)
        scope = [string](Get-OrchUsagePlanField $raw 'scope' '')
        notice = [string](Get-OrchUsagePlanField $raw 'notice' '')
    }
    return $snapshot
}

function Get-OrchUsageCodexProjection {
    param([string] $Root, [string] $Today, [string] $WeekFrom, [string] $Since)
    $snapshot = Get-OrchUsageCodexSnapshot -Root $Root
    $allDays = @($snapshot.days | Where-Object {
        $null -ne $_ -and [string](Get-OrchUsagePlanField $_ 'provider' '') -eq 'codex' -and
        ([string]::IsNullOrWhiteSpace($Today) -or [string](Get-OrchUsagePlanField $_ 'date' '') -le $Today)
    })
    $chartDays = @($allDays | Where-Object {
        [string]::IsNullOrWhiteSpace($Since) -or [string](Get-OrchUsagePlanField $_ 'date' '') -ge $Since
    })
    if ($chartDays.Count -gt 30) {
        $chartDays = @($chartDays | Sort-Object { [string](Get-OrchUsagePlanField $_ 'date' '') } | Select-Object -Last 30)
    }
    return [ordered]@{
        days = @($chartDays)
        today = (Get-OrchUsageProviderWindow $allDays 'codex' $Today)
        week = (Get-OrchUsageProviderWindow $allDays 'codex' $WeekFrom)
        codexUsage = [ordered]@{
            available = [bool]$snapshot.available; asOfUtc = [string]$snapshot.asOfUtc
            collectionAsOfUtc = [string]$snapshot.collectionAsOfUtc; asOfLabel = [string]$snapshot.asOfLabel
            latestUsageUtc = [string]$snapshot.latestUsageUtc; stale = [bool]$snapshot.stale
            partial = [bool]$snapshot.partial; catchingUp = [bool]$snapshot.catchingUp
            backlogBytes = [long]$snapshot.backlogBytes; pendingFiles = [int]$snapshot.pendingFiles
            bytesRead = [long]$snapshot.bytesRead
            scope = [string]$snapshot.scope; notice = [string]$snapshot.notice
            provider = 'codex'; tokenSource = 'local Codex rollout snapshots'; cacheWriteReported = $false; cacheWriteNotReported = $true
            coverage = [ordered]@{ today = $Today; weekFrom = $WeekFrom; days = [int]$allDays.Count }
        }
        revision = ([string]$snapshot.asOfUtc + '|' + [string]$snapshot.latestUsageUtc + '|' +
            [string]$snapshot.backlogBytes + '|' + [string]$snapshot.pendingFiles + '|' + [string]$snapshot.bytesRead + '|' + $Today + '|' + $Since)
    }
}

function Add-OrchUsagePlanData {
    param($View, [string] $Root, $Days, [string] $Today, [string] $WeekFrom, [string] $Since)
    if ($null -eq $View) { return $View }
    $plan = $null
    if (Test-Path function:Get-OrchWeeklyLeftSummary) {
        try { $plan = Get-OrchWeeklyLeftSummary -Root $Root -NowUtc ([DateTime]::UtcNow) } catch { $plan = $null }
    }
    if ($null -eq $plan) {
        $plan = [ordered]@{ claude = (New-OrchUsagePlanUnavailable 'claude'); codex = (New-OrchUsagePlanUnavailable 'codex') }
    }
    $projection = Get-OrchUsageCodexProjection -Root $Root -Today $Today -WeekFrom $WeekFrom -Since $Since
    $agyProj = if (Test-Path function:Get-OrchAntigravityProjection) { Get-OrchAntigravityProjection -Root $Root -Since $Since } else { $null }
    $allDays = @(@($Days) + @($projection.days))
    if ($null -ne $agyProj -and @($agyProj.days).Count -gt 0) { $allDays = @($allDays + @($agyProj.days)) }
    Set-OrchUsagePlanField $View 'days' $allDays
    if ($null -eq (Get-OrchUsagePlanField $View 'tokens' $null)) { Set-OrchUsagePlanField $View 'tokens' ([ordered]@{}) }
    $tokens = Get-OrchUsagePlanField $View 'tokens' $null
    Set-OrchUsagePlanField $tokens 'todayCodex' $projection.today
    Set-OrchUsagePlanField $tokens 'weekCodex' $projection.week
    if ($null -ne $agyProj) {
        Set-OrchUsagePlanField $tokens 'todayAntigravity' $agyProj.today
        Set-OrchUsagePlanField $tokens 'weekAntigravity' $agyProj.week
        Set-OrchUsagePlanField $View 'antigravityUsage' $agyProj.usage
    }
    Set-OrchUsagePlanField $View 'planUsage' $plan
    Set-OrchUsagePlanField $View 'codexUsage' $projection.codexUsage
    Set-OrchUsagePlanField $View 'codexRevision' $projection.revision
    return $View
}

function Get-OrchUsagePlanScript {
    return @'
/* Usage & Cost: weekly plan quota cards, Antigravity telemetry, and compact provider tokens. */
function planName(p){return p==="codex"?"Codex":(p==="deepseek"?"DeepSeek":(p==="antigravity"?"Antigravity":"Claude"));}
function planVal(o,k,d){if(!o||o[k]===undefined||o[k]===null){return d;}return o[k];}
function planNum(v){if(v===null||v===undefined||isNaN(Number(v))){return "";}var n=Number(v);if(n<0){n=0;}if(n>100){n=100;}return String(Math.round(n*100)/100);}
function planPct(v){var n=planNum(v);return n===""?"-":n+"%";}
function planAge(v){if(v===null||v===undefined||isNaN(Number(v))){return "";}var s=Math.max(0,Number(v));if(s>=86400){return Math.floor(s/86400)+"d ago";}if(s>=3600){return Math.floor(s/3600)+"h ago";}if(s>=60){return Math.floor(s/60)+"m ago";}return Math.floor(s)+"s ago";}
function planStamp(v){if(!v){return "";}var d=new Date(v);if(isNaN(d.getTime())){return String(v);}var parts=new Intl.DateTimeFormat(undefined,{year:"numeric",month:"2-digit",day:"2-digit",hour:"2-digit",minute:"2-digit",hour12:false}).formatToParts(d),get=function(t){for(var i=0;i<parts.length;i++){if(parts[i].type===t){return parts[i].value;}}return "";};var tz="";try{var z=new Intl.DateTimeFormat(undefined,{timeZoneName:"short"}).formatToParts(d);for(var j=0;j<z.length;j++){if(z[j].type==="timeZoneName"){tz=z[j].value;break;}}}catch(e){tz="";}return get("year")+"-"+get("month")+"-"+get("day")+" "+get("hour")+":"+get("minute")+(tz?" "+tz:"");}
function planValid(v){if(v===null||v===undefined||typeof v==="boolean"){return false;}var n=Number(v);return isFinite(n)&&n>=0&&n<=100;}
function planFuture(p){var v=planVal(p,"asOfUtc","");if(!v){return false;}var d=new Date(v);return !isNaN(d.getTime())&&d.getTime()>Date.now()+300000;}
function planState(p){var av=!!planVal(p,"available",false),un=planVal(p,"unknown",!av),used=planVal(p,"usedPercent",null),left=planVal(p,"leftPercent",null);var known=av&&!un&&planValid(used)&&planValid(left)&&Math.abs(Number(used)+Number(left)-100)<=0.02;if(!known){return {key:"unknown",label:"UNKNOWN",known:false,lastKnown:false};}var manual=planVal(p,"manual",null)!==null;var last=manual||!!planVal(p,"stale",false)||!!planVal(p,"resetPassed",false)||planFuture(p)||planVal(p,"freshness","")==="manual"||planVal(p,"freshness","")==="stale";return last?{key:"last-known",label:"LAST KNOWN",known:true,lastKnown:true}:{key:"fresh",label:"FRESH",known:true,lastKnown:false};}
function planMark(provider){var name=planName(provider),s=el("span","provider-mark driver-"+provider+(provider==="antigravity"?"":(" provider-logo "+(provider==="codex"?"provider-codex":"ico ico-"+provider))));s.setAttribute("data-driver",provider);s.setAttribute("role","img");s.setAttribute("aria-label",name);s.title=name;if(provider==="antigravity"){var g=svgEl("svg",{viewBox:"0 0 16 16",focusable:"false"});g.appendChild(svgEl("path",{d:"M8 1.2 10 6l4.8 2L10 10l-2 4.8L6 10 1.2 8 6 6z",fill:"none",stroke:"currentColor","stroke-width":"1.35","stroke-linejoin":"round"}));s.appendChild(g);}s.appendChild(el("span","sr-only",name));return s;}
function planMeta(dl,label,value){var row=el("div");row.appendChild(el("dt",null,label));row.appendChild(el("dd",null,value));dl.appendChild(row);}
function planCard(provider,p){p=p||{};var name=planName(provider),state=planState(p);var card=el("article","card plan-card");card.id="plan-"+provider;card.setAttribute("data-provider",provider);card.setAttribute("data-known",state.known?"true":"false");card.setAttribute("data-freshness",state.key);card.setAttribute("aria-labelledby","plan-title-"+provider);
  var leftN=Number(planVal(p,"leftPercent",100));if(state.known&&isFinite(leftN)){card.setAttribute("data-quota-level",leftN<10?"crit":(leftN<20?"warn":"ok"));}
  var head=el("div","plan-head"),title=el("div","plan-title");title.appendChild(planMark(provider));var h=el("h2",null,name);h.id="plan-title-"+provider;title.appendChild(h);head.appendChild(title);head.appendChild(el("span","pill plan-state "+state.key,state.label));card.appendChild(head);
  var stats=el("div","plan-stats"),usedStat=el("div","plan-stat"),leftStat=el("div","plan-stat");usedStat.appendChild(el("span","plan-number",state.known?planPct(planVal(p,"usedPercent",null)):"-"));usedStat.appendChild(el("span","plan-word","used"));leftStat.appendChild(el("span","plan-number",state.known?planPct(planVal(p,"leftPercent",null)):"-"));leftStat.appendChild(el("span","plan-word","remaining"));stats.appendChild(usedStat);stats.appendChild(leftStat);card.appendChild(stats);
  if(state.known){var used=planNum(planVal(p,"usedPercent",0)),left=planNum(planVal(p,"leftPercent",0));var meter=el("div","plan-meter");meter.setAttribute("role","meter");meter.setAttribute("aria-label",name+" weekly plan used");meter.setAttribute("aria-valuemin","0");meter.setAttribute("aria-valuemax","100");meter.setAttribute("aria-valuenow",used);meter.setAttribute("aria-valuetext",used+"% used, "+left+"% remaining, "+state.label.toLowerCase());var fill=el("span");fill.style.width=used+"%";meter.appendChild(fill);card.appendChild(meter);}
  var meta=el("dl","plan-meta"),mins=planVal(p,"windowMinutes",null),windowText=(Number(mins)===10080?"Weekly - 7 days":(mins?"Window - "+Number(mins)+" min":"Weekly window"));var asOf=planStamp(planVal(p,"asOfUtc","")),reset=planStamp(planVal(p,"resetsAt","")),source=planVal(p,"source",""),age=planAge(planVal(p,"ageSeconds",null)),fresh=planVal(p,"freshness","");if(!fresh){fresh=state.lastKnown?"stale":"fresh";}var freshText=(state.lastKnown?"last known":"fresh")+(age?" - updated "+age:" - age not supplied");if(state.known&&fresh==="manual"){freshText+=" - manual reading";}if(state.lastKnown&&fresh==="stale"){freshText+=" - stale";}if(planFuture(p)){freshText+=" - future as-of";}var expires=planStamp(planVal(p,"expiresUtc",""));if(expires){freshText+=(planVal(p,"stale",false)?" - expired ":" - expires ")+expires;}if(planVal(p,"resetPassed",false)){reset+=" - passed";}
  planMeta(meta,"Weekly window",windowText);planMeta(meta,"Resets",reset||"not supplied");planMeta(meta,"As of",asOf||"not supplied");planMeta(meta,"Source",source||"not supplied");planMeta(meta,"Freshness",freshText);card.appendChild(meta);
  var reason=planVal(p,"reason",""),note=null;if(!state.known){note=el("p","plan-note","No weekly plan reading. "+(reason||"no weekly measurement")+".");}else if(state.lastKnown){var parts=[];if(reason){parts.push(reason);}if(planFuture(p)){parts.push("as-of time is in the future; value is shown as last known, not current");}if(fresh==="manual"){parts.push("Manual reading; last known value, not a live read");}if(parts.length){note=el("p","plan-note",parts.join(". ")+".");}}if(note){card.appendChild(note);}return card;}
function agyPct(v){if(v===null||v===undefined||isNaN(Number(v))){return "-";}return Math.min(100,Math.max(0,Math.round(Number(v)*10)/10)).toString()+"%";}
function agyMeter(lbl,used,known){var r=el("div","agy-meter-row"),m=el("div","plan-meter"),f=el("span"),u=known?Math.min(100,Math.max(0,Number(used||0))):0;r.appendChild(el("span",null,lbl));m.setAttribute("role","meter");m.setAttribute("aria-label",lbl);m.setAttribute("aria-valuemin","0");m.setAttribute("aria-valuemax","100");m.setAttribute("aria-valuenow",u.toFixed(1));f.style.width=u.toFixed(1)+"%";m.appendChild(f);r.appendChild(m);return r;}
function agyPlanCard(u){u=u||{};var av=!!u.available,q=u.quota||{},cal=!!q.calibrated,q5=q.window5h||{},qw=q.weekly||{},k5=!!q5.known,kw=!!qw.known,key=(cal||av)?"fresh":"unknown",lbl=cal?"SYNCED":(av?"LIVE":"NO DATA"),w5=u.window5h||{},wk=u.week||{};
  var card=el("article","card plan-card");card.id="plan-antigravity";card.setAttribute("data-provider","antigravity");card.setAttribute("data-known",(cal||av)?"true":"false");card.setAttribute("data-freshness",key);if(q.quotaLevel){card.setAttribute("data-quota-level",String(q.quotaLevel));}
  var head=el("div","plan-head"),title=el("div","plan-title"),h=el("h2",null,"Antigravity");title.appendChild(planMark("antigravity"));h.id="plan-title-antigravity";title.appendChild(h);head.appendChild(title);head.appendChild(el("span","pill plan-state "+key,lbl));card.appendChild(head);
  var l5=k5?agyPct(q5.leftPercent):"-",lw=kw?agyPct(qw.leftPercent):"-",n5=k5?l5:(av?fmt(w5.total||0):"-"),nw=kw?lw:(av?fmt(wk.total||0):"-"),stats=el("div","plan-stats"),s1=el("div","plan-stat"),s2=el("div","plan-stat");s1.appendChild(el("span","plan-number",n5));s1.appendChild(el("span","plan-word",k5?"5h left":"5h tokens"));s2.appendChild(el("span","plan-number",nw));s2.appendChild(el("span","plan-word",kw?"weekly left":"7d tokens"));stats.appendChild(s1);stats.appendChild(s2);card.appendChild(stats);
  var ms=el("div","agy-meters");ms.appendChild(agyMeter("5h left "+l5,q5.usedPercent,k5));ms.appendChild(agyMeter("Weekly left "+lw,qw.usedPercent,kw));card.appendChild(ms);
  var meta=el("dl","plan-meta"),m0=(u.topModels&&u.topModels.length)?u.topModels[0]:null;
  planMeta(meta,"5h rolling window",av?(fmt(w5.total||0)+" tok \u00b7 "+fmt1(w5.messages||0)+" steps \u00b7 "+Number(w5.cacheReadShare||0).toFixed(1)+"% cache"):"not supplied");
  planMeta(meta,"7d weekly window",av?(fmt(wk.total||0)+" tok \u00b7 "+fmt1(wk.messages||0)+" steps \u00b7 "+(wk.sessions||0)+" sessions"):"not supplied");
  planMeta(meta,"Top model (7d)",m0?(m0.model+" ("+fmt(m0.tokens)+" \u00b7 "+Number(m0.cacheHitPct||0).toFixed(1)+"% cache)"):"n/a");
  planMeta(meta,"CLI Quota Guard",(u.cliModel||"default")+" \u00b7 useG1Credits "+(u.useG1Credits?"ON":"false (hard stop)"));
  planMeta(meta,"Quota sync",(q.source||"uncalibrated")+" \u00b7 "+(planStamp(q.asOfUtc||u.asOfUtc)||"n/a"));card.appendChild(meta);
  var bar=el("div","agy-sync-row"),in5=el("input"),inw=el("input"),btn=el("button","btn","Sync %"),msg=el("span","note");
  in5.type="number";in5.id="agy-sync-5h";in5.min="0";in5.max="100";in5.step="1";in5.placeholder="5h % left";if(k5){in5.value=String(Math.round(Number(q5.leftPercent)));}
  inw.type="number";inw.id="agy-sync-wk";inw.min="0";inw.max="100";inw.step="1";inw.placeholder="Weekly % left";if(kw){inw.value=String(Math.round(Number(qw.leftPercent)));}
  btn.type="button";btn.id="agy-sync-save";msg.id="agy-sync-msg";
  btn.addEventListener("click",function(){var v5=in5.value===""?null:Number(in5.value),vw=inw.value===""?null:Number(inw.value),tok=(window.__ORCH_CTRL__&&window.__ORCH_CTRL__.token)||"";if(v5===null&&vw===null){msg.textContent="Enter 5h or weekly % left";return;}if(!tok){msg.textContent="Open via Hub to save";return;}btn.disabled=true;msg.textContent="Saving...";fetch("/api/antigravity/quota",{method:"POST",headers:{"Content-Type":"application/json","X-Orch-Token":tok},body:JSON.stringify({left5h:v5,leftWeekly:vw})}).then(function(r){return r.json();}).then(function(j){btn.disabled=false;if(!j||!j.ok){msg.textContent=(j&&j.error)||"Failed";return;}if(j.usage){DATA.antigravityUsage=j.usage;}if(j.chipValue){var chip=document.querySelector('#orch-top-chips .top-chip[data-op="antigravity"]');if(chip){var cv=chip.querySelector(".top-chip-value");if(cv){cv.textContent=j.chipValue;}if(j.quotaLevel){chip.setAttribute("data-quota-level",j.quotaLevel);}else{chip.removeAttribute("data-quota-level");}}if(DATA.chat&&DATA.chat.orch&&DATA.chat.orch.ops&&DATA.chat.orch.ops.antigravity){DATA.chat.orch.ops.antigravity.value=j.chipValue;DATA.chat.orch.ops.antigravity.quotaLevel=j.quotaLevel||"";}}renderPlanUsage();}).catch(function(e){btn.disabled=false;msg.textContent=String(e);});});
  bar.appendChild(in5);bar.appendChild(inw);bar.appendChild(btn);bar.appendChild(msg);card.appendChild(bar);return card;}
function renderPlanUsage(){var host=document.getElementById("plan-usage");if(!host){return;}while(host.firstChild){host.removeChild(host.firstChild);}var plan=DATA.planUsage||{};host.appendChild(planCard("claude",plan.claude||{}));host.appendChild(planCard("codex",plan.codex||{}));host.appendChild(agyPlanCard(DATA.antigravityUsage||{}));}
function tokenAvailable(provider){if(provider==="codex"){return !!(DATA.codexUsage&&DATA.codexUsage.available);}if(provider==="antigravity"){return !!(DATA.antigravityUsage&&DATA.antigravityUsage.available);}return true;}
function tokenText(provider,sum,field){if(!tokenAvailable(provider)){return "-";}if(provider==="codex"&&field==="cacheWrite"){return "not reported";}if(provider==="deepseek"&&field==="thinking"){return "not reported";}var v=sum&&sum[field]!==undefined?sum[field]:0;return fmt(v);}
function codexStatus(cu){cu=cu||{};var notice=String(cu.notice||""),backlog=Number(cu.backlogBytes||0),pending=Number(cu.pendingFiles||0),progress=Number(cu.bytesRead||0),progressText="";if(backlog>0||pending>0){progressText="backlog "+backlog.toLocaleString()+" bytes in "+pending+" files";}if(progress>0){progressText+=(progressText?" - ":"")+"read "+progress.toLocaleString()+" bytes this pass";}if(!cu.available){return "Codex usage unavailable"+(progressText?" - "+progressText:"")+" - "+(notice||"Codex usage has not been collected.");}var bits=[];if(cu.partial){bits.push("partial data");}if(cu.catchingUp){bits.push("collection catching up");}if(progressText){bits.push(progressText);}bits.push(cu.latestUsageUtc?("last usage "+planStamp(cu.latestUsageUtc)):"last usage not supplied");var collection=planStamp(cu.collectionAsOfUtc||cu.asOfUtc||""),label=cu.asOfLabel||"collection";bits.push(collection?(label+" "+collection):(label+" time not supplied"));if(notice){bits.push(notice);}return "Codex: "+bits.join(" - ");}
function renderTokenTotals(){var body=document.getElementById("token-totals-body");if(!body){return;}while(body.firstChild){body.removeChild(body.firstChild);}var tok=DATA.tokens||{},providers=[{key:"claude",name:"Claude",today:"todayClaude",week:"weekClaude"},{key:"codex",name:"Codex",today:"todayCodex",week:"weekCodex"},{key:"deepseek",name:"DeepSeek",today:"todayDeepSeek",week:"weekDeepSeek"},{key:"antigravity",name:"Antigravity",today:"todayAntigravity",week:"weekAntigravity"}];var fields=["total","input","cacheRead","cacheWrite","output","thinking","messages"],shares=[];providers.forEach(function(p){var available=tokenAvailable(p.key),today=tok[p.today]||{},week=tok[p.week]||{};[["Today",today],["Last 7 days",week]].forEach(function(w){var tr=el("tr");tr.setAttribute("data-provider",p.key);tr.setAttribute("data-window",w[0]);var th=el("th");th.setAttribute("scope","row");var wrap=el("span","token-provider");wrap.appendChild(planMark(p.key));wrap.appendChild(el("span",null,p.name));th.appendChild(wrap);tr.appendChild(th);tr.appendChild(el("td",null,w[0]));fields.forEach(function(f){tr.appendChild(el("td","num",tokenText(p.key,w[1],f)));});body.appendChild(tr);});var share=available?fmt(planVal(today,"cacheReadShare",0))+"%":"-";shares.push(p.name+" "+share);});var shareNode=document.getElementById("token-cache-share");if(shareNode){shareNode.textContent="Cache-read share of today: "+shares.join(" - ")+".";}var note=document.getElementById("codex-usage-note");if(note){note.textContent=codexStatus(DATA.codexUsage);}}
'@
}
