# OrchUsageRecipeBench.ps1 - strict read-only view of <StateRoot>\usage\recipe-bench.json.
# The card is server-rendered from bounded summary fields only. Ids must exist in the recipe
# catalogue or the chain catalogue; timestamps must be UTC and not in the future; every string
# is HTML-escaped and every width is clamped. The reader never writes anything.

function Get-OrchUsageRecipeBenchText {
    param($Value, [int] $Limit = 160)
    if ($null -eq $Value) { return '' }
    $text = [string]$Value
    if ($text.Length -gt $Limit) { $text = $text.Substring(0, $Limit) }
    if (Test-Path function:ConvertTo-OrchUsageHtmlText) { return (ConvertTo-OrchUsageHtmlText $text) }
    return $text.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Get-OrchUsageRecipeBenchAllowlist {
    $allowed = @{}
    $recipesPath = Join-Path $PSScriptRoot 'recipes\catalog.json'
    $chainsPath = Join-Path $PSScriptRoot 'recipes\chains.json'
    foreach ($path in @($recipesPath, $chainsPath)) {
        $info = Get-Item -LiteralPath $path -ErrorAction Stop
        if ($info.Length -le 0 -or $info.Length -gt 1048576) { throw 'catalogue is not bounded' }
    }
    $recipes = Get-Content -LiteralPath $recipesPath -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
    $chains = Get-Content -LiteralPath $chainsPath -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
    foreach ($recipe in @($recipes.recipes)) {
        $id = [string]$recipe.id
        if ($id -match '^[a-z][a-z0-9.-]{1,63}$') { $allowed[$id] = 'recipe' }
    }
    foreach ($chain in @($chains.chains)) {
        $id = [string]$chain.id
        if ($id -match '^[a-z][a-z0-9.-]{1,63}$') { $allowed[$id] = 'chain' }
    }
    if ($allowed.Count -eq 0) { throw 'no allowlisted recipe or chain id' }
    return $allowed
}

function ConvertTo-OrchUsageRecipeBenchTimestamp {
    param($Value)
    if ($Value -isnot [string] -or $Value -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$') { throw 'timestamp must be UTC' }
    $stamp = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse($Value, [ref]$stamp)) { throw 'invalid timestamp' }
    if ($stamp.ToUniversalTime() -gt [DateTimeOffset]::UtcNow) { throw 'future timestamp' }
    return $stamp.ToUniversalTime()
}

function Get-OrchUsageRecipeBenchNumber {
    param($Value)
    if ($Value -is [bool]) { throw 'invalid number' }
    $type = $Value.GetType().FullName
    if ($type -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Decimal')) {
        throw 'invalid number type'
    }
    $number = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { throw 'invalid number' }
    if ([double]::IsNaN($number) -or [double]::IsInfinity($number) -or $number -lt 0 -or $number -gt 86400000) { throw 'number out of bounds' }
    return $number
}

function Get-OrchUsageRecipeBenchInt {
    param($Value, [int] $Min, [int] $Max)
    if ($Value -is [bool]) { throw 'invalid integer' }
    $type = $Value.GetType().FullName
    if ($type -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64')) { throw 'invalid integer type' }
    $number = [long]$Value
    if ($number -lt $Min -or $number -gt $Max) { throw 'integer out of bounds' }
    return [int]$number
}

function Assert-OrchUsageRecipeBenchKeys {
    param($Object, [string[]] $Allowed, [string[]] $Required, [string] $Where)
    if ($null -eq $Object -or $Object -isnot [pscustomobject]) { throw "$Where must be an object" }
    $names = @($Object.PSObject.Properties | ForEach-Object { $_.Name })
    foreach ($name in $names) { if ($Allowed -cnotcontains $name) { throw "$Where has an unknown field" } }
    foreach ($name in $Required) { if ($names -cnotcontains $name) { throw "$Where is missing a field" } }
}

function Get-OrchUsageRecipeBenchHistoryRow {
    param($Row)
    Assert-OrchUsageRecipeBenchKeys $Row @('utc','p50Ms','p95Ms','minMs','maxMs','samples','status','repeat') @('utc','p50Ms','p95Ms','minMs','maxMs','samples','status') 'recipe bench history row'
    $utc = ConvertTo-OrchUsageRecipeBenchTimestamp $Row.utc
    $status = [string]$Row.status
    if ($status -cnotin @('passed','failed','blocked','timed-out','not-run')) { throw 'invalid bench status' }
    $repeat = $null
    if ($null -ne $Row.PSObject.Properties['repeat'] -and $null -ne $Row.repeat) { $repeat = (Get-OrchUsageRecipeBenchInt $Row.repeat 1 20) }
    return [pscustomobject]@{
        utc = $utc.ToString('o'); p50Ms = (Get-OrchUsageRecipeBenchNumber $Row.p50Ms)
        p95Ms = (Get-OrchUsageRecipeBenchNumber $Row.p95Ms)
        minMs = (Get-OrchUsageRecipeBenchNumber $Row.minMs); maxMs = (Get-OrchUsageRecipeBenchNumber $Row.maxMs)
        samples = (Get-OrchUsageRecipeBenchInt $Row.samples 1 20); repeat = $repeat; status = $status
    }
}

function Get-OrchUsageRecipeBenchEntry {
    param($Id, $Row, [hashtable] $Allowlist)
    if (-not $Allowlist.ContainsKey($Id)) { throw "bench id is not allowlisted: $Id" }
    Assert-OrchUsageRecipeBenchKeys $Row @('id','kind','title','latest','history') @('id','kind','title','latest','history') 'recipe bench entry'
    $kind = [string]$Row.kind
    if ($kind -cne $Allowlist[$Id]) { throw 'bench kind does not match the catalogue' }
    $title = [string]$Row.title
    if ($title.Length -gt 160) { $title = $title.Substring(0, 160) }
    $latest = $Row.latest
    Assert-OrchUsageRecipeBenchKeys $latest @('utc','status','p50Ms','p95Ms','minMs','maxMs','samples','repeat') @('utc','status','p50Ms','p95Ms','minMs','maxMs','samples') 'recipe bench latest'
    $latestSamples = Get-OrchUsageRecipeBenchInt $latest.samples 1 20
    $latestRepeat = $latestSamples
    if ($null -ne $latest.PSObject.Properties['repeat'] -and $null -ne $latest.repeat) { $latestRepeat = Get-OrchUsageRecipeBenchInt $latest.repeat 1 20 }
    $latestRow = [pscustomobject]@{
        utc = (ConvertTo-OrchUsageRecipeBenchTimestamp $latest.utc).ToString('o')
        status = [string]$latest.status
        p50Ms = (Get-OrchUsageRecipeBenchNumber $latest.p50Ms); p95Ms = (Get-OrchUsageRecipeBenchNumber $latest.p95Ms)
        minMs = (Get-OrchUsageRecipeBenchNumber $latest.minMs); maxMs = (Get-OrchUsageRecipeBenchNumber $latest.maxMs)
        samples = $latestSamples; repeat = $latestRepeat
    }
    if ($latestRow.status -cnotin @('passed','failed','blocked','timed-out','not-run')) { throw 'invalid bench status' }
    $history = @()
    foreach ($item in @($Row.history)) { $history += (Get-OrchUsageRecipeBenchHistoryRow $item) }
    if ($history.Count -gt 50) { throw 'bench history is too long' }
    return [pscustomobject]@{ id = $Id; kind = $kind; title = $title; latest = $latestRow; history = @($history) }
}

function Read-OrchUsageRecipeBench {
    param([string] $StateRoot)
    $result = [ordered]@{ available = $false; generatedUtc = ''; entries = @(); message = 'CLI toolkit bench data unavailable.' }
    try {
        if ([string]::IsNullOrWhiteSpace($StateRoot)) { throw 'state root is required' }
        if (-not (Test-Path function:Test-OrchCliHistorySafePath)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
        if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $StateRoot)) { throw 'unsafe state root' }
        $path = Join-Path $StateRoot 'usage\recipe-bench.json'
        if (-not [IO.File]::Exists($path)) { $result.available = $true; $result.message = ''; return $result }
        if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $path)) { throw 'unsafe bench path' }
        $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try {
            if ($stream.Length -le 0 -or $stream.Length -gt 262144) { throw 'invalid bench size' }
            $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
            try {
                $buffer = New-Object char[] 262145; $length = 0
                while ($length -lt $buffer.Length) { $read = $reader.ReadBlock($buffer, $length, $buffer.Length - $length); if ($read -eq 0) { break }; $length += $read }
                if ($length -ge $buffer.Length) { throw 'bench exceeds bounded read limit' }
                $json = New-Object string($buffer, 0, $length)
            } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        $doc = ConvertFrom-Json -InputObject $json -ErrorAction Stop
        Assert-OrchUsageRecipeBenchKeys $doc @('schema','version','generatedUtc','entries') @('schema','version','generatedUtc','entries') 'recipe bench summary'
        if ([string]$doc.schema -cne 'orch.recipe.bench/1' -or [int]$doc.version -ne 1) { throw 'bench version mismatch' }
        $generated = ConvertTo-OrchUsageRecipeBenchTimestamp $doc.generatedUtc
        $allowlist = Get-OrchUsageRecipeBenchAllowlist
        $names = @($doc.entries.PSObject.Properties.Name | Where-Object { $_ })
        if ($names.Count -gt 64) { throw 'bench has too many entries' }
        $entries = @()
        foreach ($name in $names) { $entries += (Get-OrchUsageRecipeBenchEntry ([string]$name) $doc.entries.$name $allowlist) }
        $result.available = $true; $result.generatedUtc = $generated.ToString('o')
        $result.entries = @($entries); $result.message = ''
    } catch { }
    return $result
}

function Get-OrchUsageRecipeBenchRepeatCount {
    param($Row)
    if ($null -ne $Row.PSObject.Properties['repeat'] -and $null -ne $Row.repeat) { return [int]$Row.repeat }
    return [int]$Row.samples
}

function Get-OrchUsageRecipeBenchImprovement {
    param($Latest, [object[]] $History, [string] $Which)
    if ((Get-OrchUsageRecipeBenchRepeatCount $Latest) -lt 3) { return '' }
    $comparable = @($History | Where-Object { (Get-OrchUsageRecipeBenchRepeatCount $_) -ge 3 })
    if ($comparable.Count -eq 0) { return '' }
    $baseline = $comparable[$comparable.Count - 1]
    if ($Which -eq 'first') { $baseline = $comparable[0] }
    $base = [double]$baseline.p50Ms
    if ($base -le 0) { return '' }
    $value = (($base - [double]$Latest.p50Ms) / $base) * 100.0
    return $value.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + '%'
}

function Format-OrchUsageBenchDuration {
    param([double] $Ms)
    if ([double]::IsNaN($Ms) -or [double]::IsInfinity($Ms) -or $Ms -lt 0) { return '—' }
    if ($Ms -ge 60000.0) {
        $totSec = [long][math]::Round($Ms / 1000.0)
        $mins = [long][math]::Floor($totSec / 60)
        $secs = [long]($totSec % 60)
        return ("$($mins)m $($secs)s")
    }
    if ($Ms -ge 1000.0) {
        return (([math]::Round($Ms / 1000.0, 1)).ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + 's')
    }
    return (([math]::Round($Ms, 0)).ToString('0', [Globalization.CultureInfo]::InvariantCulture) + ' ms')
}

function Get-OrchUsageRecipeBenchCardHtml {
    param([string] $StateRoot = '')
    if ([string]::IsNullOrWhiteSpace($StateRoot)) {
        if (-not [string]::IsNullOrWhiteSpace($script:OrchUsageRecipeBenchStateRoot)) { $StateRoot = $script:OrchUsageRecipeBenchStateRoot }
        elseif (-not [string]::IsNullOrWhiteSpace($script:OrchUsageLastStateRoot)) { $StateRoot = $script:OrchUsageLastStateRoot }
        elseif (-not [string]::IsNullOrWhiteSpace($script:OrchRecipeLiveState)) { $StateRoot = $script:OrchRecipeLiveState }
        else { $StateRoot = 'A:\Zombera\artifacts\orch' }
    }
    $data = Read-OrchUsageRecipeBench $StateRoot
    $html = '<section class="card benchmark-card" id="recipe-bench-card"><div class="card-head"><div class="benchmark-card-heading"><span>CLI toolkit speed</span><span class="benchmark-read-only">Read-only</span></div>'
    if ($data.available -and -not [string]::IsNullOrWhiteSpace([string]$data.generatedUtc)) {
        $generated = Get-OrchUsageBenchmarkGeneratedLabel $data.generatedUtc
        $html += '<time class="benchmark-generated" datetime="' + (Get-OrchUsageRecipeBenchText $generated.iso 40) + '" title="Generated at ' + (Get-OrchUsageRecipeBenchText $generated.iso 40) + ' UTC">' + (Get-OrchUsageRecipeBenchText $generated.label 32) + '</time>'
    }
    $html += '</div>'
    if (-not $data.available) { return $html + '<div class="empty">CLI toolkit bench data unavailable.</div></section>' }
    $rows = @($data.entries | Sort-Object kind, id)
    if ($rows.Count -eq 0) { return $html + '<div class="empty">No recipe or chain bench runs recorded yet.</div></section>' }
    $html += '<p class="note">Wall-clock time around the CLI child, including process start and validation; one warm-up is excluded when -Repeat is used. Improvement uses p50 against earlier batches with at least three samples.</p><div class="table-scroll"><table class="benchmarks-table"><thead><tr><th>Recipe/Chain</th><th>Kind</th><th>Status</th><th>p50</th><th>p95</th><th>vs last run %</th><th>vs first run %</th><th>Runs</th><th>Age</th></tr></thead><tbody>'
    foreach ($row in $rows) {
        $latest = $row.latest
        $age = Get-OrchUsageBenchmarkAgeInfo $latest.utc
        $kindLabel = if ($row.kind -eq 'chain') { 'Chain' } else { 'Recipe' }
        $lastPct = Get-OrchUsageRecipeBenchImprovement $latest $row.history 'last'
        $firstPct = Get-OrchUsageRecipeBenchImprovement $latest $row.history 'first'
        if ([string]::IsNullOrWhiteSpace($lastPct)) { $lastPct = '—' }
        if ([string]::IsNullOrWhiteSpace($firstPct)) { $firstPct = '—' }
        $html += '<tr class="unity-check-row"><td><details class="benchmark-details"><summary><strong class="benchmark-title">' + (Get-OrchUsageRecipeBenchText $row.title 120) + '</strong></summary><code>' + (Get-OrchUsageRecipeBenchText $row.id 72) + '</code></details></td>'
        $html += '<td>' + $kindLabel + '</td><td>' + (Get-OrchUsageBenchmarkUnityStatusHtml $latest.status) + '</td>'
        $html += '<td class="num" title="' + ([double]$latest.p50Ms).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) + ' ms">' + (Format-OrchUsageBenchDuration ([double]$latest.p50Ms)) + '</td>'
        $html += '<td class="num" title="' + ([double]$latest.p95Ms).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) + ' ms">' + (Format-OrchUsageBenchDuration ([double]$latest.p95Ms)) + '</td>'
        $html += '<td class="num">' + (Get-OrchUsageRecipeBenchText $lastPct 16) + '</td><td class="num">' + (Get-OrchUsageRecipeBenchText $firstPct 16) + '</td>'
        $html += '<td class="num">' + [string]([int]$latest.samples) + '</td><td title="' + (Get-OrchUsageRecipeBenchText $age.title 120) + '">' + (Get-OrchUsageRecipeBenchText $age.label 32) + '</td></tr>'
    }
    return $html + '</tbody></table></div></section>'
}
