# Read-only presentation of the fixed benchmark catalogue.
function Get-OrchUsageBenchmarkText {
    param($Value, [int] $Limit = 240)
    if ($null -eq $Value) { return '' }
    $text = [string]$Value
    if ($text.Length -gt $Limit) { $text = $text.Substring(0, $Limit) }
    return ConvertTo-OrchUsageHtmlText $text
}

function Get-OrchUsageBenchmarkCatalog {
    param([string] $CatalogPath = '')
    if ([string]::IsNullOrWhiteSpace($CatalogPath)) { $CatalogPath = Join-Path $PSScriptRoot 'benchmarks\catalog.json' }
    try {
        $file = Get-Item -LiteralPath $CatalogPath -ErrorAction Stop
        if ($file.Length -le 0 -or $file.Length -gt 65536) { return $null }
        $catalog = Get-Content -LiteralPath $CatalogPath -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
        if ([string]$catalog.version -ne 'bench-v1' -or @($catalog.tasks).Count -gt 32) { return $null }
        return $catalog
    } catch { return $null }
}

if (-not (Test-Path function:Test-OrchCliHistorySafePath)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
if (-not (Test-Path function:Resolve-OrchUsageDiscoveryCheck)) { . (Join-Path $PSScriptRoot 'OrchUsageDiscoveryCache.ps1') }

function Assert-OrchUsageUnityFields {
    param($Object, [string[]] $Allowed, [string[]] $Required)
    if ($null -eq $Object -or $Object -isnot [pscustomobject]) { throw 'invalid object' }
    $names = @($Object.PSObject.Properties | ForEach-Object { $_.Name })
    foreach ($name in $names) { if ($Allowed -cnotcontains $name) { throw 'unknown field' } }
    foreach ($name in $Required) { if ($names -cnotcontains $name) { throw 'missing field' } }
}

function ConvertTo-OrchUsageUnityTimestamp {
    param($Value)
    if ($Value -is [DateTimeOffset]) { if ($Value.Offset -ne [TimeSpan]::Zero) { throw 'timestamp must be UTC' }; $timestamp = $Value }
    elseif ($Value -is [DateTime]) { if ($Value.Kind -ne [DateTimeKind]::Utc) { throw 'timestamp must be UTC' }; $timestamp = [DateTimeOffset]$Value }
    elseif ($Value -is [string]) {
        if ($Value -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$') { throw 'timestamp must be UTC' }
        $timestamp = [DateTimeOffset]::MinValue
        if (-not [DateTimeOffset]::TryParse($Value, [ref]$timestamp)) { throw 'invalid timestamp' }
    } else { throw 'invalid timestamp type' }
    if ($timestamp -gt [DateTimeOffset]::UtcNow) { throw 'future timestamp' }
    return $timestamp.ToUniversalTime()
}

function Get-OrchUsageUnityFact {
    param($Facts, [string] $Name, [string] $Kind)
    $value = $Facts.PSObject.Properties[$Name].Value
    if ($Kind -eq 'bool') {
        if ($value -isnot [bool]) { throw 'invalid boolean fact' }
        return $value
    }
    if ($value -is [bool] -or $value.GetType().FullName -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Decimal')) { throw 'invalid numeric fact' }
    $number = 0.0
    if (-not [double]::TryParse([string]$value, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$number) -or $number -lt 0 -or $number -gt 1000000 -or [math]::Truncate($number) -ne $number) { throw 'invalid count fact' }
    return [long]$number
}

function Get-OrchUsageUnityCheckView {
    param($Check)
    Assert-OrchUsageUnityFields $Check @('id','status','durationMs','completedUtc','facts') @('id','status','durationMs','completedUtc','facts')
    if ($Check.id -isnot [string] -or $Check.status -isnot [string]) { throw 'invalid record types' }
    $id = [string]$Check.id
    $status = [string]$Check.status
    if ($status -cnotin @('passed','failed','blocked','not-run')) { throw 'invalid status' }
    $duration = $null
    if ($null -ne $Check.durationMs) {
        $type = $Check.durationMs.GetType().FullName
        if ($type -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Decimal')) { throw 'invalid duration type' }
        $duration = 0.0
        if (-not [double]::TryParse([string]$Check.durationMs, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$duration) -or $duration -lt 0 -or [double]::IsInfinity($duration) -or [double]::IsNaN($duration)) { throw 'invalid duration' }
    }
    $completed = ''
    if (-not [string]::IsNullOrWhiteSpace([string]$Check.completedUtc)) {
        $completed = (ConvertTo-OrchUsageUnityTimestamp $Check.completedUtc).ToString('o')
    }
    $facts = Get-OrchUsageUnityFactsView $id $Check.facts $status
    return [pscustomobject]@{
        id = $id; title = $facts.title; status = $status; durationMs = $duration
        evidence = $facts.evidence; completedUtc = $completed
    }
}

function Get-OrchUsageUnityFactsView {
    param([string] $Id, $Facts, [string] $Status)
    $schemas = @{
        'unity-v1-editor-ready' = @{ title='Editor readiness'; fields=@('ready','idle'); required=@('ready','idle') }
        'unity-v1-compilation' = @{ title='Compiler status'; fields=@('compilationFailed','compiling'); required=@('compilationFailed','compiling') }
        'unity-v1-open-scenes' = @{ title='EditMode scene precondition'; fields=@('sceneCount','dirtySceneCount','worldDirty'); required=@('sceneCount','dirtySceneCount','worldDirty') }
        'unity-v1-harness-selfcheck' = @{ title='Play-test harness self-check'; fields=@('failures'); required=@('failures') }
        'unity-v1-health-editmode' = @{ title='Health rules EditMode fixture'; fields=@('discovered','executed','blockedByDirtyScene'); required=@('discovered','executed','blockedByDirtyScene') }
        'unity-v1-outbreak-editmode' = @{ title='Outbreak parser EditMode fixture'; fields=@('discovered','executed','blockedByDirtyScene'); required=@('discovered','executed','blockedByDirtyScene') }
        'unity-v1-terrain-read' = @{ title='Unity Terrain inspection'; fields=@('activeTerrains','inspectionOnly'); required=@('activeTerrains','inspectionOnly') }
        'unity-v1-console-baseline' = @{ title='Console baseline'; fields=@('consoleErrors','consoleWarnings','compilationFailed','baselineOnly'); required=@('consoleErrors','consoleWarnings','compilationFailed','baselineOnly') }
        'unity-v1-test-discovery' = @{ title='EditMode test discovery'; fields=@('discovered','executed'); required=@('discovered','executed') }
        'unity-v1-scene-preservation' = @{ title='Open-scene metadata preserved'; fields=@('unchanged'); required=@('unchanged') }
    }
    if ($schemas.Keys -cnotcontains $Id) { throw 'unknown check ID' }
    $schema = $schemas[$Id]
    Assert-OrchUsageUnityFields $Facts $schema.fields $schema.required
    $values = @{}
    foreach ($field in $schema.fields) {
        $kind = if ($field -in @('ready','idle','compilationFailed','compiling','worldDirty','blockedByDirtyScene','inspectionOnly','baselineOnly','unchanged')) { 'bool' } else { 'count' }
        $values[$field] = Get-OrchUsageUnityFact $Facts $field $kind
    }
    $evidence = Get-OrchUsageUnityCheckEvidence $Id $values $Status
    return [pscustomobject]@{ title=$schema.title; evidence=$evidence }
}

function Get-OrchUsageUnityCheckEvidence {
    param([string] $Id, [hashtable] $F, [string] $Status)
    switch ($Id) {
        'unity-v1-editor-ready' { if ($Status -eq 'passed' -and (-not $F.ready -or -not $F.idle)) { throw 'contradictory readiness' }; return "Editor ready=$($F.ready); idle=$($F.idle)." }
        'unity-v1-compilation' { if ($Status -eq 'passed' -and ($F.compilationFailed -or $F.compiling)) { throw 'contradictory compilation' }; return "Compilation failed=$($F.compilationFailed); compiling=$($F.compiling)." }
        'unity-v1-open-scenes' { if ($F.dirtySceneCount -gt $F.sceneCount -or ($F.worldDirty -and $Status -ne 'blocked') -or ($Status -eq 'blocked' -and -not $F.worldDirty) -or ($Status -eq 'passed' -and $F.dirtySceneCount -gt 0)) { throw 'contradictory scene status' }; return "$($F.sceneCount) scenes; $($F.dirtySceneCount) dirty; World dirty=$($F.worldDirty)." }
        'unity-v1-harness-selfcheck' { if (($Status -eq 'passed' -and $F.failures -ne 0) -or ($Status -eq 'failed' -and $F.failures -eq 0)) { throw 'contradictory self-check' }; return "Self-check failures: $($F.failures)." }
        'unity-v1-health-editmode' { return Get-OrchUsageUnityTestEvidence $F $Status }
        'unity-v1-outbreak-editmode' { return Get-OrchUsageUnityTestEvidence $F $Status }
        'unity-v1-terrain-read' { if ($Status -eq 'passed' -and -not $F.inspectionOnly) { throw 'contradictory terrain scope' }; return "$($F.activeTerrains) active Unity Terrain objects; inspection only=$($F.inspectionOnly)." }
        'unity-v1-console-baseline' { if (($Status -eq 'passed' -and ($F.consoleErrors -gt 0 -or $F.compilationFailed)) -or ($Status -eq 'failed' -and $F.consoleErrors -eq 0 -and -not $F.compilationFailed)) { throw 'contradictory console status' }; return "$($F.consoleErrors) console errors; $($F.consoleWarnings) warnings; baseline only=$($F.baselineOnly); compilation failed=$($F.compilationFailed)." }
        'unity-v1-test-discovery' { if ($F.executed -gt $F.discovered) { throw 'invalid discovery totals' }; return "$($F.discovered) EditMode tests discovered; $($F.executed) executed. Discovery does not imply execution." }
        'unity-v1-scene-preservation' { if (($Status -eq 'passed') -ne $F.unchanged) { throw 'contradictory scene preservation' }; return "Open-scene metadata unchanged=$($F.unchanged)." }
    }
}

function Get-OrchUsageUnityTestEvidence {
    param([hashtable] $Facts, [string] $Status)
    if ($Facts.executed -gt $Facts.discovered -or
        ($Facts.blockedByDirtyScene -and ($Status -ne 'blocked' -or $Facts.executed -ne 0)) -or
        ($Status -eq 'blocked' -and (-not $Facts.blockedByDirtyScene -or $Facts.executed -ne 0)) -or
        ($Status -eq 'passed' -and $Facts.executed -eq 0) -or ($Status -eq 'not-run' -and $Facts.executed -gt 0)) { throw 'contradictory EditMode status' }
    return "$($Facts.discovered) tests discovered; $($Facts.executed) executed; blocked by dirty scene=$($Facts.blockedByDirtyScene)."
}

function Get-OrchUsageUnityChecks {
    param([string] $StateRoot)
    $script:OrchUsageLastStateRoot = $StateRoot
    $result = [ordered]@{ available = $false; generatedUtc = ''; checks = @(); message = 'Unity check evidence unavailable.' }
    try {
        if (-not (Test-Path function:Test-OrchCliHistorySafePath)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
        if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $StateRoot)) { throw 'unsafe state root' }
        $path = Join-Path $StateRoot 'usage\unity-checks.json'
        if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $path)) { throw 'unsafe evidence path' }
        $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try {
            if ($stream.Length -le 0 -or $stream.Length -gt 131072) { throw 'invalid evidence size' }
            $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
            try {
                $buffer = New-Object char[] 131073; $length = 0
                while ($length -lt $buffer.Length) { $read = $reader.ReadBlock($buffer, $length, $buffer.Length - $length); if ($read -eq 0) { break }; $length += $read }
                if ($length -ge $buffer.Length) { throw 'evidence exceeds bounded read limit' }
                $json = New-Object string($buffer, 0, $length)
            } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        $data = ConvertFrom-Json -InputObject $json -ErrorAction Stop
        Assert-OrchUsageUnityFields $data @('version','generatedUtc','projectPath','slotId','checks') @('version','generatedUtc','projectPath','slotId','checks')
        if ($data.version -isnot [string] -or ($data.generatedUtc -isnot [string] -and $data.generatedUtc -isnot [DateTime] -and $data.generatedUtc -isnot [DateTimeOffset]) -or $data.projectPath -isnot [string] -or $data.slotId -isnot [string] -or $data.checks -isnot [System.Collections.IList] -or
            $data.version -cne 'unity-checks-v2' -or $data.checks.Count -gt 32 -or $data.projectPath -cne 'A:\Zombera' -or [string]::IsNullOrWhiteSpace($data.slotId) -or $data.slotId.Length -gt 120) { throw 'invalid evidence envelope' }
        $generated = ConvertTo-OrchUsageUnityTimestamp $data.generatedUtc
        $records = @(); $seen = @{}
        foreach ($check in @($data.checks)) {
            $record = Get-OrchUsageUnityCheckView $check
            if ($seen.ContainsKey($record.id)) { throw 'duplicate check ID' }
            $seen[$record.id] = $true; $records += $record
        }
        $result.available = $true; $result.generatedUtc = $generated.ToString('o')
        $records = @(Resolve-OrchUsageDiscoveryCheck -StateRoot $StateRoot -ProjectRoot ([string]$data.projectPath) -Checks $records)
        $result.checks = @(Add-OrchUsageUnityBestTimes -Root $StateRoot -Checks $records -ReadOnly); $result.message = ''
    } catch { }
    return $result
}

function Get-OrchUsageUnityBestPath {
    param([string] $Root)
    return Join-Path (Join-Path $Root 'usage') 'unity-cli-best.json'
}

function Read-OrchUsageUnityBest {
    param([string] $Root)
    $path = Get-OrchUsageUnityBestPath $Root
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $Root)) { return @{ '__invalid' = $true } }
    if (-not [IO.File]::Exists($path)) { return @{} }
    if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $path)) { return @{ '__invalid' = $true } }
    try {
        $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try {
            if ($stream.Length -le 0 -or $stream.Length -gt 32768) { return @{ '__invalid' = $true } }
            $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
            try { $buffer = New-Object char[] 32769; $length = 0; while ($length -lt $buffer.Length) { $read = $reader.ReadBlock($buffer, $length, $buffer.Length - $length); if ($read -eq 0) { break }; $length += $read }; if ($length -ge $buffer.Length) { return @{ '__invalid' = $true } }; $data = ConvertFrom-Json -InputObject (New-Object string($buffer, 0, $length)) -ErrorAction Stop } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        if ($data.version -cne 'unity-cli-best-v1' -or $data.entries -isnot [System.Collections.IList] -or $data.entries.Count -gt 32) { return @{ '__invalid' = $true } }
        $map = @{}; $bad = $false
        foreach ($entry in $data.entries) {
            $names = @($entry.PSObject.Properties | ForEach-Object { $_.Name })
            if ($names.Count -ne 4 -or @('key','bestMs','latest','samples' | Where-Object { $names -cnotcontains $_ }).Count -gt 0 -or
                $entry.key -isnot [string] -or $entry.key -notmatch '^[a-f0-9]{64}$' -or $entry.bestMs -isnot [ValueType] -or $entry.bestMs -is [bool] -or
                [double]$entry.bestMs -lt 0 -or [double]::IsInfinity([double]$entry.bestMs) -or [double]::IsNaN([double]$entry.bestMs) -or
                $entry.latest -isnot [string] -or $entry.latest -notmatch '^[a-f0-9]{64}$' -or $entry.samples.GetType().FullName -notin @('System.Int32','System.Int64') -or $entry.samples -lt 1 -or $entry.samples -gt 2 -or $map.ContainsKey([string]$entry.key)) { $bad = $true; continue }
            $map[$entry.key] = $entry
        }
        if ($bad) { return @{ '__invalid' = $true } }
        return $map
    } catch { return @{ '__invalid' = $true } }
}

function Add-OrchUsageUnityBestTimes {
    param([string] $Root, [object[]] $Checks, [switch] $ReadOnly)
    foreach ($check in $Checks) {
        $check.PSObject.Properties.Remove('bestDurationMs')
        $check.PSObject.Properties.Remove('bestSampleCount')
    }
    $map = Read-OrchUsageUnityBest $Root
    if ($map.ContainsKey('__invalid')) { return $Checks }
    foreach ($check in $Checks) {
        if ($check.status -cne 'passed') { continue }
        $sha = [Security.Cryptography.SHA256]::Create()
        try {
            # shortcut: normalized evidence text fingerprints the facts; formatter changes start a separate best series.
            $key = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes([string]$check.id + "`npassed`n" + [string]$check.evidence)))).Replace('-','').ToLowerInvariant()
            $observation = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key + "`n" + [string]$check.completedUtc + "`n" + [string]$check.durationMs)))).Replace('-','').ToLowerInvariant()
        } finally { $sha.Dispose() }
        $old = $map[$key]
        if ($null -ne $old) {
            $check | Add-Member -NotePropertyName bestDurationMs -NotePropertyValue ([double]$old.bestMs) -Force
            $check | Add-Member -NotePropertyName bestSampleCount -NotePropertyValue ([int]$old.samples) -Force
        }
        if ($null -eq $check.durationMs -or [string]::IsNullOrWhiteSpace($check.completedUtc)) { continue }
        $best = [double]$check.durationMs; $samples = 1
        if ($null -ne $old) { $best = [math]::Min($best, [double]$old.bestMs); $samples = [math]::Min(2, [int]$old.samples + [int]($old.latest -cne $observation)) }
        $map[$key] = [pscustomobject]@{ key=$key; bestMs=$best; latest=$observation; samples=$samples }
        $check | Add-Member -NotePropertyName bestDurationMs -NotePropertyValue $best -Force
        $check | Add-Member -NotePropertyName bestSampleCount -NotePropertyValue $samples -Force
    }
    if (-not $ReadOnly -and $map.Count -gt 0) {
        $path = Get-OrchUsageUnityBestPath $Root; $temp = $null
        try {
            if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $Root)) { return $Checks }
            $usage = Split-Path -Parent $path
            if (-not [IO.Directory]::Exists($usage)) { [void][IO.Directory]::CreateDirectory($usage) }
            if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $usage) -or ([IO.File]::Exists($path) -and -not (Test-OrchCliHistorySafePath -Root $Root -Path $path))) { return $Checks }
            $entries = @(); $selected = @{}
            foreach ($check in $Checks) {
                if ($check.status -cne 'passed') { continue }
                $sha = [Security.Cryptography.SHA256]::Create()
                try { $key = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes([string]$check.id + "`npassed`n" + [string]$check.evidence)))).Replace('-','').ToLowerInvariant() } finally { $sha.Dispose() }
                if ($map.ContainsKey($key) -and -not $selected.ContainsKey($key)) { $entries += $map[$key]; $selected[$key] = $true }
            }
            foreach ($key in @($map.Keys | Sort-Object)) { if ($entries.Count -ge 32) { break }; if (-not $selected.ContainsKey($key)) { $entries += $map[$key]; $selected[$key] = $true } }
            $json = ConvertTo-Json -InputObject ([pscustomobject]@{ version='unity-cli-best-v1'; entries=$entries }) -Depth 4 -Compress
            $temp = $path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
            [IO.File]::WriteAllText($temp, $json, (New-Object Text.UTF8Encoding($false)))
            if (-not (Test-OrchCliHistorySafePath -Root $Root -Path $temp)) { [IO.File]::Delete($temp); return $Checks }
            if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp, $path, [NullString]::Value) } else { [IO.File]::Move($temp, $path) }
        } catch { if ($null -ne $temp) { try { [IO.File]::Delete($temp) } catch { } } }
    }
    return $Checks
}

function Update-OrchUsageUnityBestState {
    param([string] $Root)
    $view = Get-OrchUsageUnityChecks $Root
    if ($view.available) { $null = Add-OrchUsageUnityBestTimes -Root $Root -Checks $view.checks }
}

. (Join-Path $PSScriptRoot 'OrchUsageBenchmarkResults.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageBenchmarkDisplay.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageRecipeBench.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageQualityTrend.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageModelBench.ps1')

function Get-OrchUsageBenchmarkResultMap {
    param($Results, [bool] $Available)
    $map = New-Object 'System.Collections.Generic.Dictionary[string,object]' ([StringComparer]::Ordinal)
    if ($Available) { foreach ($row in @($Results.rows)) { if ($null -ne $row -and $row.taskId -is [string] -and -not $map.ContainsKey($row.taskId)) { $map.Add($row.taskId, $row) } } }
    return ,$map
}
function Get-OrchUsageBenchmarkTaskRowHtml {
    param($Task, $ResultsByTask)
    $id = [string]$Task.id
    $suite = [string]$Task.suite
    if ([string]::IsNullOrWhiteSpace($suite)) { $suite = 'orchestrator' }
    $suiteText = Get-OrchUsageBenchmarkText $suite 48
    $mode = [string]$Task.executionMode
    if ($mode -notin @('prompt-only','tool-workspace','manual','unity-fixture')) { $mode = 'unknown' }
    $result = if ($ResultsByTask.ContainsKey($id)) { $ResultsByTask[$id] } else { $null }
    $status = if ($null -eq $result) { 'not-run' } else { [string]$result.status }
    $duration = '—'; $durationTitle = 'Bridge duration not recorded'
    if ($null -ne $result -and (Test-OrchUsageBenchmarkNumber $result.bridgeDurationMs $true $false) -and $null -ne $result.bridgeDurationMs) {
        $duration = ([double]$result.bridgeDurationMs).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture)
        $durationTitle = 'Elapsed model bridge duration in milliseconds; not end-to-end wall time'
    }
    $title = Get-OrchUsageBenchmarkText $Task.title 120
    if ([string]::IsNullOrWhiteSpace($title)) { $title = Get-OrchUsageBenchmarkText $id 80 }
    $html = '<tr data-benchmark-id="' + $id + '" data-suite="' + $suiteText + '"><td><details class="benchmark-details"><summary><strong class="benchmark-title">'
    $html += $title + '</strong></summary><dl class="benchmark-meta"><div><dt>Suite</dt><dd>' + $suiteText + '</dd></div>'
    $html += '<div><dt>Type</dt><dd>' + (Get-OrchUsageBenchmarkText $Task.type 48) + '</dd></div><div><dt>Scoring</dt><dd>' + (Get-OrchUsageBenchmarkText $Task.scoring 48) + '</dd></div></dl>'
    $html += '<p>' + (Get-OrchUsageBenchmarkText $Task.description 500) + '</p><strong>Pass criteria</strong><ul>'
    $criteria = @($Task.passCriteria | Select-Object -First 8)
    if ($criteria.Count -eq 0) { $html += '<li>Criteria unavailable.</li>' }
    foreach ($criterion in $criteria) { $html += '<li>' + (Get-OrchUsageBenchmarkText $criterion 180) + '</li>' }
    return $html + '</ul></details></td><td>' + (Get-OrchUsageBenchmarkText $mode 32) + '</td><td>' + (Get-OrchUsageBenchmarkResultStatusHtml $status) + '</td><td class="num" title="' + $durationTitle + '">' + $duration + '</td></tr>'
}

function Get-OrchUsageBenchmarkResultsNoteHtml {
    param($Results, [bool] $Available)
    if (-not $Available) { return '<p class="note">Run results unavailable or out of date. Catalog tasks without a bound result remain Not run.</p>' }
    $generated = Get-OrchUsageBenchmarkGeneratedLabel $Results.generatedUtc
    $model = (Get-OrchUsageBenchmarkText $Results.modelName 80) + ' · ' + (Get-OrchUsageBenchmarkText $Results.modelProvider 80)
    $note = 'Model ' + $model + ' · generated ' + (Get-OrchUsageBenchmarkText $generated.label 32) + ' · Bridge time is model-bridge elapsed time, not end-to-end wall time.'
    return '<p class="note">' + $note + '</p>'
}

function Get-OrchUsageBenchmarksHtml {
    param([string] $CatalogPath = '', $RunResults = $null)
    $catalog = Get-OrchUsageBenchmarkCatalog $CatalogPath
    if ($null -eq $catalog) { return '<section class="card" id="benchmarks-card"><div class="card-head"><span>Benchmarks</span></div><div class="empty">Catalogue unavailable.</div></section>' }
    if ($null -eq $RunResults) { $RunResults = Get-OrchUsageBenchmarkResults }
    $available = ($null -ne $RunResults -and $RunResults.available -eq $true)
    $resultByTask = Get-OrchUsageBenchmarkResultMap $RunResults $available

    $body = ''; $count = 0; $seen = @{}
    foreach ($task in @($catalog.tasks)) {
        $id = [string]$task.id
        if ($id -notmatch '^bench-v1-[a-z0-9-]{1,64}$' -or $seen.ContainsKey($id)) { continue }
        $seen[$id] = $true; $count++
        $body += Get-OrchUsageBenchmarkTaskRowHtml $task $resultByTask
    }
    $title = (Get-OrchUsageBenchmarkText $catalog.version 32) + ' · ' + $count + ' tasks'
    $html = '<section class="card benchmark-card" id="benchmarks-card"><div class="card-head"><div class="benchmark-card-heading"><span>Benchmarks · ' + $title + '</span><span class="benchmark-read-only">Read-only</span></div><label>Suite <select id="benchmark-suite"><option value="all">All suites</option><option value="orchestrator">Orchestrator</option><option value="unity">Unity</option></select></label></div>'
    $html += Get-OrchUsageBenchmarkCatalogSummaryHtml $count $RunResults
    $timeHeading = if ($available) { 'Bridge time (ms)' } else { 'Duration (ms)' }
    $html += '<div class="table-scroll"><table class="benchmarks-table"><thead><tr><th>Task</th><th>Execution mode</th><th>Status</th><th>' + $timeHeading + '</th></tr></thead><tbody>' + $body + '</tbody></table></div>'
    $html += Get-OrchUsageBenchmarkResultsNoteHtml $RunResults $available
    return $html + '<script>(function(){var f=document.getElementById("benchmark-suite");if(!f)return;f.addEventListener("change",function(){document.querySelectorAll("#benchmarks-card tr[data-suite]").forEach(function(r){r.hidden=f.value!=="all"&&r.dataset.suite!==f.value;});});}());</script></section>'
}

function Get-OrchUsageUnityChecksCardHtml {
    param($Evidence)
    $html = '<section class="card benchmark-card" id="unity-checks-card"><div class="card-head"><div class="benchmark-card-heading"><span>Unity checks</span><span class="benchmark-read-only">Read-only</span></div>'
    if (-not $Evidence.available) { return $html + '</div><div class="empty">Unity check evidence unavailable.</div></section>' }
    $generated = Get-OrchUsageBenchmarkGeneratedLabel $Evidence.generatedUtc
    $html += '<time class="benchmark-generated" datetime="' + (Get-OrchUsageBenchmarkText $generated.iso 40) + '" title="Generated at ' + (Get-OrchUsageBenchmarkText $generated.iso 40) + ' UTC">' + (Get-OrchUsageBenchmarkText $generated.label 32) + '</time></div>'
    $checks = @($Evidence.checks | Select-Object -First 32)
    $html += Get-OrchUsageBenchmarkUnitySummaryHtml $checks
    $html += '<p class="note">CLI time is elapsed Unity CLI command time; orchestrator startup excluded. Best time tracks comparable successful observations only; test discovery does not imply execution.</p><div class="table-scroll"><table class="unity-checks-table"><thead><tr><th>Check</th><th>Status</th><th>Evidence</th><th>CLI time (ms)</th><th>Best CLI Time (ms)</th><th>Age</th></tr></thead><tbody>'
    foreach ($check in $checks) {
        $title = Get-OrchUsageBenchmarkText $check.title 120
        $age = Get-OrchUsageBenchmarkAgeInfo $check.completedUtc
        $status = [string]$check.status
        $duration = if ($null -eq $check.durationMs) { '—' } else { ([double]$check.durationMs).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) }
        $durationTitle = if ($null -eq $check.durationMs) { 'Not recorded' } else { 'Elapsed Unity CLI command duration in milliseconds' }
        $bestDuration = if ($status -ne 'passed' -or $null -eq $check.bestDurationMs) { '—' } else { ([double]$check.bestDurationMs).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture) }
        $bestTitle = if ($status -ne 'passed' -or $null -eq $check.bestDurationMs) { 'No comparable successful measurement' } elseif ($check.bestSampleCount -lt 2) { 'Single observed successful measurement' } else { 'Best across comparable successful observations' }
        $statusClass = Get-OrchUsageBenchmarkUnityStatusClass $status
        $html += '<tr class="unity-check-row ' + $statusClass + '"><td>' + $title + '</td><td>' + (Get-OrchUsageBenchmarkUnityStatusHtml $status) + '</td><td class="unity-check-evidence">' + (Get-OrchUsageBenchmarkText $check.evidence 240) + '</td><td class="num" title="' + $durationTitle + '">' + $duration + '</td><td class="num" title="' + $bestTitle + '">' + $bestDuration + '</td><td title="' + (Get-OrchUsageBenchmarkText $age.title 120) + '">' + (Get-OrchUsageBenchmarkText $age.label 32) + '</td></tr>'
    }
    if ($checks.Count -eq 0) { $html += '<tr><td colspan="6" class="empty">No check records are present.</td></tr>' }
    return $html + '</tbody></table></div></section>'
}

# One hook: render the CLI toolkit speed card and the speed/code-quality trend directly
# after the existing Unity checks card. Both cards read the StateRoot remembered by
# Get-OrchUsageUnityChecks, never a hard-coded path.
function Get-OrchUsageUnityChecksHtml {
    param($Evidence)
    $stateRoot = [string]$script:OrchUsageLastStateRoot
    if ([string]::IsNullOrWhiteSpace($stateRoot)) { $stateRoot = [string]$script:OrchUsageRecipeBenchStateRoot }
    return (Get-OrchUsageUnityChecksCardHtml $Evidence) + (Get-OrchUsageRecipeBenchCardHtml $stateRoot) + (Get-OrchUsageQualityTrendHtml $stateRoot) + (Get-OrchUsageModelBenchCardHtml)
}
