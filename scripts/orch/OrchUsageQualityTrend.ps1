# OrchUsageQualityTrend.ps1 - strict, read-only speed and code-quality trend card.
# Reads <StateRoot>\usage\quality-snapshot.json and quality-history.jsonl with bounded
# reads, validates every envelope, metric and history field against a fixed allowlist,
# and renders the benchmark trend card. This module never writes anything.

function ConvertTo-OrchUsageQualityTrendHtmlText {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;').Replace("'", '&#39;')
}

# Fixed catalogue. Order is the display order and the history value allowlist.
function Get-OrchUsageQualityTrendDefinitions {
    return @(
        [pscustomobject]@{ id = 'cs.files-over-500'; title = 'C# files over 500 lines'; unit = 'files'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'cs.new-over-500'; title = 'C# new over 500 lines'; unit = 'files'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'ps.files-over-500'; title = 'PowerShell files over 500 lines'; unit = 'files'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'ps.new-over-500'; title = 'PowerShell new over 500 lines'; unit = 'files'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'cs.methods-cc-over-15'; title = 'C# methods CC over 15 (approx)'; unit = 'methods'; direction = 'lower-better'; approx = $true },
        [pscustomobject]@{ id = 'cs.new-methods-cc-over-15'; title = 'C# new methods CC over 15 (approx)'; unit = 'methods'; direction = 'lower-better'; approx = $true },
        [pscustomobject]@{ id = 'cs.todo-hack'; title = 'C# TODO/HACK markers'; unit = 'matches'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'ps.missing-header'; title = 'PowerShell files missing header'; unit = 'files'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'rework-rate'; title = 'Rework rate (48 h)'; unit = 'percent'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'revert-commits'; title = 'Revert commits'; unit = 'commits'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'deepseek.task-wall-p50'; title = 'DeepSeek task wall p50'; unit = 'seconds'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'deepseek.task-wall-p95'; title = 'DeepSeek task wall p95'; unit = 'seconds'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'deepseek.success-rate'; title = 'DeepSeek success rate'; unit = 'percent'; direction = 'higher-better'; approx = $false },
        [pscustomobject]@{ id = 'deepseek.cache-read-share'; title = 'DeepSeek cache-read share'; unit = 'percent'; direction = 'higher-better'; approx = $false },
        [pscustomobject]@{ id = 'deepseek.cost-per-task'; title = 'DeepSeek cost per task'; unit = 'usd'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'orch-tests.pass'; title = 'Orch tests passing'; unit = 'tests'; direction = 'higher-better'; approx = $false },
        [pscustomobject]@{ id = 'orch-tests.fail'; title = 'Orch tests failing'; unit = 'tests'; direction = 'lower-better'; approx = $false },
        [pscustomobject]@{ id = 'orch-tests.wall-seconds'; title = 'Orch tests wall time'; unit = 'seconds'; direction = 'lower-better'; approx = $false }
    )
}

function Get-OrchUsageQualityTrendDefinition {
    param([string] $Id)
    foreach ($def in @(Get-OrchUsageQualityTrendDefinitions)) {
        if ($def.id -ceq $Id) { return $def }
    }
    return $null
}

# Own path helper: containment plus a reparse-point check on every existing component.
function Test-OrchUsageQualityTrendSafePath {
    param([string] $Root, [string] $Path)
    try {
        if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($Path)) { return $false }
        $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        $full = [IO.Path]::GetFullPath($Path)
        if ($rootFull.Length -eq 0) { return $false }
        if (-not ($full.TrimEnd('\').Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or
            $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase))) { return $false }
        $volume = [IO.Path]::GetPathRoot($full)
        if ([string]::IsNullOrWhiteSpace($volume)) { return $false }
        $cursor = $volume
        foreach ($part in $full.Substring($volume.Length).Split('\')) {
            if ([string]::IsNullOrWhiteSpace($part)) { continue }
            $cursor = Join-Path $cursor $part
            if (-not [IO.File]::Exists($cursor) -and -not [IO.Directory]::Exists($cursor)) { return $false }
            if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
        }
        return $true
    } catch { return $false }
}

function Resolve-OrchUsageQualityTrendStateRoot {
    param([string] $StateRoot)
    if (-not [string]::IsNullOrWhiteSpace($StateRoot)) { return $StateRoot }
    $last = [string]$script:OrchUsageLastStateRoot
    if (-not [string]::IsNullOrWhiteSpace($last)) { return $last }
    return 'A:\Zombera\artifacts\orch'
}

function ConvertTo-OrchUsageQualityTrendTimestamp {
    param($Value)
    if ($Value -is [DateTimeOffset]) {
        if ($Value.Offset -ne [TimeSpan]::Zero) { throw 'timestamp must be UTC' }
        $stamp = $Value
    } elseif ($Value -is [DateTime]) {
        if ($Value.Kind -ne [DateTimeKind]::Utc) { throw 'timestamp must be UTC' }
        $stamp = [DateTimeOffset]$Value
    } elseif ($Value -is [string]) {
        if ($Value -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$') { throw 'timestamp must be UTC' }
        $stamp = [DateTimeOffset]::MinValue
        if (-not [DateTimeOffset]::TryParse($Value, [ref]$stamp)) { throw 'invalid timestamp' }
    } else { throw 'invalid timestamp' }
    if ($stamp.ToUniversalTime() -gt [DateTimeOffset]::UtcNow) { throw 'future timestamp' }
    return $stamp.ToUniversalTime()
}

function Get-OrchUsageQualityTrendNumber {
    param($Value, [bool] $AllowNull = $false)
    if ($null -eq $Value) {
        if ($AllowNull) { return $null }
        throw 'missing number'
    }
    if ($Value -is [bool]) { throw 'invalid number' }
    $type = $Value.GetType().FullName
    if ($type -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Decimal')) {
        throw 'invalid number type'
    }
    $number = [double]$Value
    if ([double]::IsNaN($number) -or [double]::IsInfinity($number) -or $number -lt 0) { throw 'invalid number' }
    return $number
}

function Assert-OrchUsageQualityTrendKeys {
    param($Object, [string[]] $Required)
    if ($null -eq $Object -or $Object -isnot [pscustomobject]) { throw 'expected object' }
    $names = @($Object.PSObject.Properties | ForEach-Object { $_.Name })
    if ($names.Count -ne $Required.Count) { throw 'invalid field count' }
    foreach ($name in $names) { if ($Required -cnotcontains $name) { throw 'unknown field' } }
    foreach ($name in $Required) { if ($names -cnotcontains $name) { throw 'missing field' } }
}

function Read-OrchUsageQualityTrendText {
    param([string] $Path, [int] $MaxBytes)
    $stream = $null; $reader = $null
    try {
        $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($stream.Length -gt $MaxBytes) { return $null }
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
        $buffer = New-Object char[] ($MaxBytes + 1)
        $length = 0
        while ($length -lt $buffer.Length) {
            $read = $reader.ReadBlock($buffer, $length, $buffer.Length - $length)
            if ($read -eq 0) { break }
            $length += $read
        }
        if ($length -ge $buffer.Length) { return $null }
        return (New-Object string($buffer, 0, $length))
    } catch { return $null }
    finally {
        if ($null -ne $reader) { $reader.Dispose() }
        if ($null -ne $stream) { $stream.Dispose() }
    }
}

function ConvertTo-OrchUsageQualityTrendMetric {
    param($Value)
    Assert-OrchUsageQualityTrendKeys $Value @('id','value','unit','direction','measured','approx','partial')
    if ($Value.id -isnot [string]) { throw 'invalid metric id' }
    $id = [string]$Value.id
    $def = Get-OrchUsageQualityTrendDefinition $id
    if ($null -eq $def) { throw 'unknown metric id' }
    if ($Value.unit -isnot [string] -or $Value.unit -cne $def.unit) { throw 'metric unit mismatch' }
    if ($Value.direction -isnot [string] -or $Value.direction -cne $def.direction) { throw 'metric direction mismatch' }
    if ($Value.measured -isnot [string]) { throw 'invalid measured text' }
    if ($Value.approx -isnot [bool] -or $Value.partial -isnot [bool]) { throw 'invalid metric flags' }
    $number = Get-OrchUsageQualityTrendNumber $Value.value $true
    if ($null -ne $number -and $def.unit -eq 'percent' -and ($number -lt 0 -or $number -gt 100)) { throw 'percent out of range' }
    return [pscustomobject]@{
        id = $id; title = $def.title; unit = $def.unit; direction = $def.direction
        value = $number; measured = [string]$Value.measured
        approx = [bool]$Value.approx; partial = [bool]$Value.partial
    }
}

function Read-OrchUsageQualityTrendSnapshot {
    param([string] $Path)
    $json = Read-OrchUsageQualityTrendText $Path 262144
    if ([string]::IsNullOrWhiteSpace($json)) { throw 'snapshot is empty' }
    $doc = ConvertFrom-Json -InputObject $json -ErrorAction Stop
    Assert-OrchUsageQualityTrendKeys $doc @('version','generatedUtc','repoRoot','sinceRev','sinceUtc','partial','metrics','topOffenders','skippedTests')
    if ($doc.version -isnot [string] -or $doc.version -cne 'orch-quality-snapshot-v1') { throw 'snapshot version mismatch' }
    if ($doc.repoRoot -isnot [string] -or $doc.sinceRev -isnot [string] -or $doc.sinceUtc -isnot [string]) { throw 'invalid snapshot fields' }
    if ($doc.partial -isnot [bool]) { throw 'invalid partial flag' }
    $generated = ConvertTo-OrchUsageQualityTrendTimestamp $doc.generatedUtc
    if ($doc.metrics -isnot [System.Collections.IList] -or $doc.topOffenders -isnot [System.Collections.IList] -or $doc.skippedTests -isnot [System.Collections.IList]) {
        throw 'invalid snapshot arrays'
    }
    $items = @($doc.metrics)
    if ($items.Count -gt 64) { throw 'too many metrics' }
    $metrics = @(); $seen = @{}
    foreach ($item in $items) {
        $metric = ConvertTo-OrchUsageQualityTrendMetric $item
        if ($seen.ContainsKey($metric.id)) { throw 'duplicate metric id' }
        $seen[$metric.id] = $true
        $metrics += $metric
    }
    return [pscustomobject]@{
        utc = $generated; generatedUtc = $generated.ToString('o')
        partial = [bool]$doc.partial; metrics = @($metrics)
    }
}

function ConvertTo-OrchUsageQualityTrendHistoryLine {
    param([string] $Line)
    $doc = ConvertFrom-Json -InputObject $Line -ErrorAction Stop
    Assert-OrchUsageQualityTrendKeys $doc @('version','generatedUtc','partial','values')
    if ($doc.version -isnot [string] -or $doc.version -cne 'orch-quality-history-v1') { throw 'history version mismatch' }
    if ($doc.partial -isnot [bool]) { throw 'invalid history partial flag' }
    if ($doc.values -isnot [pscustomobject]) { throw 'invalid history values' }
    $generated = ConvertTo-OrchUsageQualityTrendTimestamp $doc.generatedUtc
    $values = @{}
    foreach ($property in @($doc.values.PSObject.Properties)) {
        $name = [string]$property.Name
        $def = Get-OrchUsageQualityTrendDefinition $name
        if ($null -eq $def) { throw 'unknown history metric id' }
        $number = Get-OrchUsageQualityTrendNumber $property.Value $true
        if ($null -ne $number -and $def.unit -eq 'percent' -and ($number -lt 0 -or $number -gt 100)) { throw 'history percent out of range' }
        $values[$name] = $number
    }
    return [pscustomobject]@{ utc = $generated; partial = [bool]$doc.partial; values = $values }
}

function Read-OrchUsageQualityTrendHistory {
    param([string] $Path)
    $text = Read-OrchUsageQualityTrendText $Path 1048576
    if ($null -eq $text) { throw 'history is unreadable' }
    $lines = @()
    foreach ($line in [regex]::Split($text, "\r?\n")) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $lines += $line
    }
    if ($lines.Count -gt 365) { throw 'history is too long' }
    $entries = @()
    foreach ($line in $lines) { $entries += (ConvertTo-OrchUsageQualityTrendHistoryLine $line) }
    return @($entries)
}

function Get-OrchUsageQualityTrendImprovement {
    param($Baseline, $Current, [string] $Direction)
    if ($null -eq $Baseline -or $null -eq $Current) { return $null }
    $base = [double]$Baseline
    $now = [double]$Current
    if ($base -eq 0) {
        if ($now -eq 0) { return [double]0 }
        return $null
    }
    if ($Direction -eq 'lower-better') { $value = (($base - $now) / $base) * 100.0 }
    else { $value = (($now - $base) / $base) * 100.0 }
    if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { return $null }
    return [double]$value
}

function Get-OrchUsageQualityTrendDirection {
    param($VsLast, $VsFirst)
    $value = $VsLast
    if ($null -eq $value) { $value = $VsFirst }
    if ($null -eq $value) { return '' }
    $epsilon = 0.000000001
    if ([double]$value -gt $epsilon) { return 'better' }
    if ([double]$value -lt (0.0 - $epsilon)) { return 'worse' }
    return 'same'
}

function Get-OrchUsageQualityTrendSeries {
    param($Current, [object[]] $History)
    $series = @()
    foreach ($entry in $History) {
        if ($null -eq $entry) { continue }
        if ($entry.utc -ge $Current.utc) { continue }
        $series += $entry
    }
    if ($series.Count -gt 1) { $series = @($series | Sort-Object -Property utc) }
    $series += $Current
    return @($series)
}

function Get-OrchUsageQualityTrendAgeInfo {
    param($GeneratedUtc)
    $stamp = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse([string]$GeneratedUtc, [ref]$stamp)) {
        return [pscustomobject]@{ label = '—'; title = 'Generation timestamp invalid' }
    }
    $utc = $stamp.ToUniversalTime()
    $delta = [DateTimeOffset]::UtcNow - $utc
    if ($delta.TotalMinutes -lt 0 -or [double]::IsNaN($delta.TotalMinutes) -or [double]::IsInfinity($delta.TotalMinutes)) {
        return [pscustomobject]@{ label = '—'; title = 'Generation timestamp is in the future' }
    }
    if ($delta.TotalMinutes -lt 60) { $label = ([math]::Floor($delta.TotalMinutes)).ToString([Globalization.CultureInfo]::InvariantCulture) + 'm' }
    elseif ($delta.TotalMinutes -lt 1440) { $label = ([math]::Floor($delta.TotalHours)).ToString([Globalization.CultureInfo]::InvariantCulture) + 'h' }
    else { $label = ([math]::Floor($delta.TotalDays)).ToString([Globalization.CultureInfo]::InvariantCulture) + 'd' }
    return [pscustomobject]@{ label = $label; title = 'Generated at ' + $utc.ToString('o') + ' UTC' }
}

function Get-OrchUsageQualityTrendGeneratedLabel {
    param($GeneratedUtc)
    $stamp = [DateTimeOffset]::MinValue
    if ([DateTimeOffset]::TryParse([string]$GeneratedUtc, [ref]$stamp)) {
        $utc = $stamp.ToUniversalTime()
        return [pscustomobject]@{
            iso = $utc.ToString('o')
            label = $utc.ToString('MMM d, HH:mm', [Globalization.CultureInfo]::InvariantCulture) + ' UTC'
        }
    }
    return [pscustomobject]@{ iso = ''; label = '—' }
}

function Format-OrchUsageQualityTrendValue {
    param($Value, [string] $Unit)
    if ($null -eq $Value) { return '—' }
    $number = [double]$Value
    $culture = [Globalization.CultureInfo]::InvariantCulture
    if ($Unit -eq 'percent') { return $number.ToString('0.0', $culture) + '%' }
    if ($Unit -eq 'seconds') { return $number.ToString('0.00', $culture) + ' s' }
    if ($Unit -eq 'usd') { return '$' + $number.ToString('0.0000', $culture) }
    return $number.ToString('0', $culture)
}

function Format-OrchUsageQualityTrendImprovement {
    param($Value)
    if ($null -eq $Value) { return '—' }
    $number = [double]$Value
    $text = $number.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture)
    if ($number -ge 0) { $text = '+' + $text }
    return $text + '%'
}

function Get-OrchUsageQualityTrendRows {
    param($Current, [object[]] $Series)
    $byId = @{}
    foreach ($metric in @($Current.metrics)) { $byId[$metric.id] = $metric }
    $age = Get-OrchUsageQualityTrendAgeInfo $Current.generatedUtc
    $lastBaseline = $null
    $firstBaseline = $null
    if ($Series.Count -ge 2) {
        $lastBaseline = $Series[$Series.Count - 2]
        $firstBaseline = $Series[0]
    }
    $rows = @()
    foreach ($def in @(Get-OrchUsageQualityTrendDefinitions)) {
        if (-not $byId.ContainsKey($def.id)) { continue }
        $metric = $byId[$def.id]
        $vsLast = $null
        $vsFirst = $null
        if ($null -ne $lastBaseline) {
            $vsLast = Get-OrchUsageQualityTrendImprovement $lastBaseline.values[$def.id] $metric.value $def.direction
            $vsFirst = Get-OrchUsageQualityTrendImprovement $firstBaseline.values[$def.id] $metric.value $def.direction
        }
        $rows += [pscustomobject]@{
            id = $def.id; title = $def.title; unit = $def.unit; direction = $def.direction
            now = $metric.value; vsLast = $vsLast; vsFirst = $vsFirst
            trend = (Get-OrchUsageQualityTrendDirection $vsLast $vsFirst)
            snapshots = [int]$Series.Count; ageLabel = $age.label; ageTitle = $age.title
            approx = [bool]$metric.approx; partial = [bool]$metric.partial; measured = $metric.measured
        }
    }
    return @($rows)
}

function Get-OrchUsageQualityTrend {
    param([string] $StateRoot = '')
    $result = [ordered]@{
        available = $false; generatedUtc = ''; partial = $false; snapshots = 0
        rows = @(); message = 'Quality trend unavailable.'
    }
    try {
        $root = Resolve-OrchUsageQualityTrendStateRoot $StateRoot
        $script:OrchUsageLastStateRoot = $root
        if (-not (Test-OrchUsageQualityTrendSafePath -Root $root -Path $root)) { throw 'unsafe state root' }
        $snapshotPath = Join-Path $root 'usage\quality-snapshot.json'
        if (-not [IO.File]::Exists($snapshotPath)) {
            $result.message = 'No quality snapshot recorded yet.'
            return $result
        }
        if (-not (Test-OrchUsageQualityTrendSafePath -Root $root -Path $snapshotPath)) { throw 'unsafe snapshot path' }
        $snapshot = Read-OrchUsageQualityTrendSnapshot $snapshotPath
        $history = @()
        $historyPath = Join-Path $root 'usage\quality-history.jsonl'
        if ([IO.File]::Exists($historyPath) -and (Test-OrchUsageQualityTrendSafePath -Root $root -Path $historyPath)) {
            try { $history = @(Read-OrchUsageQualityTrendHistory $historyPath) }
            catch { $history = @() }
        }
        $series = @(Get-OrchUsageQualityTrendSeries $snapshot $history)
        $result.available = $true
        $result.generatedUtc = $snapshot.generatedUtc
        $result.partial = [bool]$snapshot.partial
        $result.snapshots = [int]$series.Count
        $result.rows = @(Get-OrchUsageQualityTrendRows $snapshot $series)
        $result.message = ''
        return $result
    } catch {
        $result.available = $false
        $result.generatedUtc = ''
        $result.partial = $false
        $result.snapshots = 0
        $result.rows = @()
        $result.message = 'Quality trend unavailable.'
        return $result
    }
}

function Get-OrchUsageQualityTrendTrendHtml {
    param([string] $Trend)
    if ([string]::IsNullOrWhiteSpace($Trend)) { return '' }
    $title = ' title="Compared with the previous snapshot"'
    if ($Trend -eq 'better') { return '<span class="unity-check-status status-passed"' + $title + '><span class="unity-check-dot" aria-hidden="true"></span>Better</span>' }
    if ($Trend -eq 'worse') { return '<span class="unity-check-status status-failed"' + $title + '><span class="unity-check-dot" aria-hidden="true"></span>Worse</span>' }
    return '<span class="unity-check-status status-not-run"' + $title + '><span class="unity-check-dot" aria-hidden="true"></span>Same</span>'
}

function Get-OrchUsageQualityTrendRowHtml {
    param($Row)
    $title = ConvertTo-OrchUsageQualityTrendHtmlText $Row.title
    $id = ConvertTo-OrchUsageQualityTrendHtmlText $Row.id
    $measured = ConvertTo-OrchUsageQualityTrendHtmlText $Row.measured
    $badges = ''
    if ($Row.approx) { $badges += '<span class="benchmark-read-only">approx</span>' }
    if ($Row.partial) { $badges += '<span class="benchmark-read-only">partial</span>' }
    $compareTitle = ' title="Positive means improvement; negative means regression"'
    $html = '<tr><td><details class="benchmark-details"><summary><strong class="benchmark-title">' + $title + '</strong>' + $badges + '</summary><code>' + $id + '</code><span class="note">' + $measured + '</span></details></td>'
    $html += '<td class="num">' + (Format-OrchUsageQualityTrendValue $Row.now $Row.unit) + '</td>'
    $html += '<td class="num"' + $compareTitle + '>' + (Format-OrchUsageQualityTrendImprovement $Row.vsLast) + '</td>'
    $html += '<td class="num"' + $compareTitle + '>' + (Format-OrchUsageQualityTrendImprovement $Row.vsFirst) + '</td>'
    $html += '<td>' + (Get-OrchUsageQualityTrendTrendHtml $Row.trend) + '</td>'
    $html += '<td class="num">' + ([int]$Row.snapshots).ToString([Globalization.CultureInfo]::InvariantCulture) + '</td>'
    $html += '<td title="' + (ConvertTo-OrchUsageQualityTrendHtmlText $Row.ageTitle) + '">' + (ConvertTo-OrchUsageQualityTrendHtmlText $Row.ageLabel) + '</td></tr>'
    return $html
}

function Get-OrchUsageQualityTrendHtml {
    param([string] $StateRoot = '')
    $data = Get-OrchUsageQualityTrend -StateRoot $StateRoot
    $html = '<section class="card benchmark-card" id="quality-trend-card"><div class="card-head"><div class="benchmark-card-heading"><span>Speed &amp; code quality trend</span><span class="benchmark-read-only">Read-only</span></div>'
    if ($data.available -and -not [string]::IsNullOrWhiteSpace([string]$data.generatedUtc)) {
        $generated = Get-OrchUsageQualityTrendGeneratedLabel $data.generatedUtc
        $iso = ConvertTo-OrchUsageQualityTrendHtmlText $generated.iso
        $html += '<time class="benchmark-generated" datetime="' + $iso + '" title="Generated at ' + $iso + ' UTC">' + (ConvertTo-OrchUsageQualityTrendHtmlText $generated.label) + '</time>'
    }
    if ($data.partial) { $html += '<span class="benchmark-read-only">partial</span>' }
    $html += '</div>'
    if (-not $data.available) {
        return $html + '<div class="empty">No quality snapshots recorded yet.</div></section>'
    }
    $note = 'Improvement is (baseline - current) / baseline for lower-better and the reverse for higher-better; positive is better. Comparisons stay blank until comparable history exists. approx/partial values are marked.'
    if ($data.partial) { $note = 'Snapshot is partial. ' + $note }
    $html += '<p class="note">' + $note + '</p>'
    $html += '<div class="table-scroll"><table class="benchmarks-table"><thead><tr><th>Metric</th><th>Now</th><th>vs last %</th><th>vs first %</th><th>Trend</th><th>Snapshots</th><th>Age</th></tr></thead><tbody>'
    foreach ($row in @($data.rows)) { $html += Get-OrchUsageQualityTrendRowHtml $row }
    return $html + '</tbody></table></div></section>'
}
