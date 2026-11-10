# OrchAssetCheck.ps1 - on-disk checks for orch asset, split out of OrchAsset.ps1.
# Function definitions only: dot-sourcing it loads no other file and touches no disk.

function Resolve-OrchAssetCheckFile {
    param([string] $Pattern, [string] $RepoRoot, [string] $Type, [hashtable] $Values)
    if ($Pattern -eq '{lastRunStdout}') { return (Get-OrchAssetLastRunStdout $RepoRoot $Type) }
    $relative = Expand-OrchAssetText $Pattern $Values
    if ($relative -match '^[A-Za-z]:[\\/]') { return [IO.Path]::GetFullPath($relative) }
    return (Join-Path $RepoRoot ($relative -replace '/', '\'))
}

function New-OrchAssetCheckResult {
    param([string] $Name, [bool] $Ok, [string] $Detail, [string] $File, [string] $Age)
    return [ordered]@{ name = $Name; ok = [bool]$Ok; detail = [string]$Detail; file = [string]$File; age = [string]$Age }
}

function Test-OrchAssetKvCheck {
    param($Check, [string] $File, [string] $Age)
    $text = [IO.File]::ReadAllText($File)
    $values = @{}
    foreach ($line in @($text -split "`r?`n")) {
        if ($line.Trim() -eq '--- details ---') { break }
        $at = $line.IndexOf('=')
        if ($at -lt 1) { continue }
        $values[$line.Substring(0, $at).Trim()] = $line.Substring($at + 1).Trim()
    }
    $failures = @()
    foreach ($name in @($Check.expect.PSObject.Properties.Name)) {
        $want = [string]$Check.expect.$name
        if (-not $values.ContainsKey($name)) { $failures += "$name missing"; continue }
        if ([string]$values[$name] -cne $want) { $failures += "$name=$($values[$name]) want $want" }
    }
    if ([string]$Check.jobLike) {
        $job = if ($values.ContainsKey('job')) { [string]$values['job'] } else { '' }
        if ($job.IndexOf([string]$Check.jobLike, [StringComparison]::OrdinalIgnoreCase) -lt 0) { $failures += "job does not contain $($Check.jobLike)" }
    }
    foreach ($detail in @($Check.detailsContains)) {
        if (-not $text.Contains([string]$detail)) { $failures += "details missing $detail" }
    }
    return (New-OrchAssetCheckResult 'kv' ($failures.Count -eq 0) ($failures -join '; ') $File $Age)
}

function Test-OrchAssetJsonAllCheck {
    param($Check, [string] $File, [string] $Age)
    $text = [IO.File]::ReadAllText($File)
    if (-not $text.TrimStart().StartsWith('[')) { return (New-OrchAssetCheckResult 'json-all' $false 'root is not a JSON array' $File $Age) }
    try { $parsed = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { return (New-OrchAssetCheckResult 'json-all' $false 'invalid JSON' $File $Age) }
    $items = @($parsed)
    if ($items.Count -eq 0) { return (New-OrchAssetCheckResult 'json-all' $false 'empty array' $File $Age) }
    $failed = @()
    for ($i = 0; $i -lt $items.Count; $i++) {
        if (-not (Test-OrchAssetFieldEquals $items[$i] $Check.field $Check.value)) { $failed += "[$i] $($Check.field)" }
    }
    return (New-OrchAssetCheckResult 'json-all' ($failed.Count -eq 0) (($failed -join ', ') + $(if ($failed.Count -gt 0) { ' mismatch' } else { '' })) $File $Age)
}

function Test-OrchAssetFieldEquals {
    param($Object, [string] $Field, $Expected)
    if ($null -eq $Object) { return $false }
    $property = $Object.PSObject.Properties[$Field]
    if ($null -eq $property) { return $false }
    if ($Expected -is [bool]) { return ([bool]$property.Value -eq [bool]$Expected) }
    if ($Expected -is [int] -or $Expected -is [long]) { return ([string]$property.Value -ceq [string]$Expected) }
    return ([string]$property.Value -ceq [string]$Expected)
}

function Test-OrchAssetJsonMapAllCheck {
    param($Check, [string] $File, [string] $Age, [string] $Select)
    $text = [IO.File]::ReadAllText($File)
    if (-not $text.TrimStart().StartsWith('{')) { return (New-OrchAssetCheckResult 'json-map-all' $false 'root is not a JSON object' $File $Age) }
    try { $parsed = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { return (New-OrchAssetCheckResult 'json-map-all' $false 'invalid JSON' $File $Age) }
    $properties = @($parsed.PSObject.Properties)
    if ($properties.Count -eq 0) { return (New-OrchAssetCheckResult 'json-map-all' $false 'empty object' $File $Age) }
    $keys = @()
    if ([string]::IsNullOrWhiteSpace($Select)) {
        $keys = @($properties.Name)
    } else {
        $keys = @($Select -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    }
    $failed = @()
    foreach ($key in $keys) {
        $property = $parsed.PSObject.Properties[$key]
        if ($null -eq $property) { $failed += "$key missing"; continue }
        if (-not (Test-OrchAssetFieldEquals $property.Value $Check.field $Check.value)) { $failed += "$key.$($Check.field)" }
        foreach ($also in @($Check.also)) {
            if (-not (Test-OrchAssetFieldEquals $property.Value $also.field $also.value)) { $failed += "$key.$($also.field)" }
        }
    }
    return (New-OrchAssetCheckResult 'json-map-all' ($failed.Count -eq 0) (($failed -join ', ') + $(if ($failed.Count -gt 0) { ' mismatch' } else { '' })) $File $Age)
}

function Test-OrchAssetMarkerCheck {
    param($Check, [string] $File, [string] $Age)
    $text = [IO.File]::ReadAllText($File)
    $markers = @($Check.markers | Where-Object { $null -ne $_ })
    $missing = @($markers | Where-Object { -not $text.Contains([string]$_) })
    if ($missing.Count -eq 0 -and $markers.Count -gt 0) {
        return (New-OrchAssetCheckResult 'marker' $true '' $File $Age)
    }
    $alternatives = @($Check.alternatives | Where-Object { $null -ne $_ })
    if ($alternatives.Count -gt 0) {
        foreach ($alternative in $alternatives) {
            if ($text.Contains([string]$alternative)) { return (New-OrchAssetCheckResult 'marker' $true "alternative $alternative" $File $Age) }
        }
    }
    if ($markers.Count -eq 0) { return (New-OrchAssetCheckResult 'marker' $false 'no markers declared' $File $Age) }
    return (New-OrchAssetCheckResult 'marker' $false ("missing " + ($missing -join ', ')) $File $Age)
}

function Test-OrchAssetFileGlobCheck {
    param([string] $File, [string] $Age)
    $dir = Split-Path $File -Parent
    $leaf = Split-Path $File -Leaf
    if ([string]::IsNullOrWhiteSpace($dir) -or -not [IO.Directory]::Exists($dir)) {
        return (New-OrchAssetCheckResult 'file-glob' $false 'directory is missing' $File $Age)
    }
    $found = @(Get-ChildItem -LiteralPath $dir -Filter $leaf -File -Force -ErrorAction SilentlyContinue)
    return (New-OrchAssetCheckResult 'file-glob' ($found.Count -gt 0) "matches=$($found.Count)" $File $Age)
}

function Invoke-OrchAssetSingleCheck {
    param($Check, [string] $RepoRoot, [string] $Type, [hashtable] $Values)
    $file = Resolve-OrchAssetCheckFile ([string]$Check.file) $RepoRoot $Type $Values
    $kind = [string]$Check.kind
    if ($kind -eq 'file-glob') { return (Test-OrchAssetFileGlobCheck $file '') }
    if ([string]::IsNullOrWhiteSpace($file) -or -not [IO.File]::Exists($file)) {
        return (New-OrchAssetCheckResult $kind $false 'report file is missing' ([string]$file) 'missing')
    }
    $age = Get-OrchAssetAgeText $file
    $select = ''
    if ($Values.ContainsKey('select')) { $select = [string]$Values['select'] }
    switch ($kind) {
        'kv' { return (Test-OrchAssetKvCheck $Check $file $age) }
        'json-all' { return (Test-OrchAssetJsonAllCheck $Check $file $age) }
        'json-map-all' { return (Test-OrchAssetJsonMapAllCheck $Check $file $age $select) }
        'marker' { return (Test-OrchAssetMarkerCheck $Check $file $age) }
        default { return (New-OrchAssetCheckResult $kind $false 'unknown check kind' $file $age) }
    }
}

function Invoke-OrchAssetCheck {
    param($Entry, [string] $Type, [string] $RepoRoot, [hashtable] $Values)
    $checks = @($Entry.check)
    $slotChecks = @($Entry.slotChecks | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) })
    $results = New-Object System.Collections.ArrayList
    $lines = @()
    foreach ($check in $checks) {
        $result = Invoke-OrchAssetSingleCheck $check $RepoRoot $Type $Values
        [void]$results.Add($result)
        $status = if ($result.ok) { 'pass' } else { 'fail' }
        $lines += "check=$($result.name) status=$status file=$($result.file) age=$($result.age) $($result.detail)".Trim()
    }
    foreach ($slotCheck in $slotChecks) { $lines += "needs-slot: $slotCheck" }
    $failed = @($results | Where-Object { -not $_.ok })
    $exit = if ($failed.Count -gt 0) { 1 } elseif ($results.Count -eq 0 -and $slotChecks.Count -gt 0) { 2 } elseif ($results.Count -eq 0) { 1 } else { 0 }
    if ($results.Count -eq 0 -and $slotChecks.Count -eq 0) { $lines += 'check=fail status=fail reason=no check declared' }
    $data = [ordered]@{
        schema = 'orch.asset.check/1'; type = $Type; ok = ($failed.Count -eq 0 -and $results.Count -gt 0)
        needsSlot = ($results.Count -eq 0 -and $slotChecks.Count -gt 0); checks = @($results); slotChecks = @($slotChecks); exit = $exit
    }
    return (New-OrchOutput $lines $data)
}
