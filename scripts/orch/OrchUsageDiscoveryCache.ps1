# Unity discovery cache: keys compiled script assemblies and caches EditMode test discovery for the Testing page.
function Get-OrchUsageScriptAssembliesKey {
    param([string] $ProjectRoot)
    if ([string]::IsNullOrWhiteSpace($ProjectRoot)) { return $null }
    $folder = Join-Path $ProjectRoot 'Library\ScriptAssemblies'
    if (-not [IO.Directory]::Exists($folder)) { return $null }
    $files = @(Get-ChildItem -LiteralPath $folder -Filter '*.dll' -File -ErrorAction SilentlyContinue)
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $newest = [DateTime]::MinValue
    foreach ($file in $files) {
        if ($null -eq $file -or $file -isnot [IO.FileInfo]) { continue }
        $lines.Add([string]$file.Name + '|' + [string]$file.Length + '|' + [string]$file.LastWriteTimeUtc.Ticks)
        if ($file.LastWriteTimeUtc -gt $newest) { $newest = $file.LastWriteTimeUtc }
    }
    if ($lines.Count -eq 0) { return $null }
    $sorted = $lines.ToArray()
    [Array]::Sort($sorted, [StringComparer]::Ordinal)
    $joined = [string]::Join("`n", $sorted)
    # shortcut: name+size+mtime, not content hashes (70 MB per render); upgrade if a same-size same-mtime rebuild is ever seen
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $key = ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($joined)))).Replace('-', '').ToLowerInvariant() } finally { $sha.Dispose() }
    return [pscustomobject]@{ key = $key; newestUtc = [DateTime]::SpecifyKind($newest, [DateTimeKind]::Utc) }
}

function Save-OrchUsageDiscoveryCache {
    param([string] $StateRoot, [string] $ProjectRoot, [string] $DiscoveryJson, $DurationMs, [string] $CompletedUtc)
    if (-not (Test-Path function:Test-OrchCliHistorySafePath)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
    if ($null -eq $DurationMs -or $DurationMs -is [bool] -or $DurationMs.GetType().FullName -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Decimal')) { throw 'invalid duration' }
    $duration = 0.0
    if (-not [double]::TryParse([string]$DurationMs, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$duration) -or $duration -lt 0 -or [double]::IsInfinity($duration) -or [double]::IsNaN($duration)) { throw 'invalid duration' }
    if ($CompletedUtc -isnot [string] -or $CompletedUtc -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$') { throw 'invalid completion time' }
    $completed = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse($CompletedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$completed)) { throw 'invalid completion time' }
    $completedUtcValue = $completed.UtcDateTime
    $json = [IO.File]::ReadAllText($DiscoveryJson)
    $doc = ConvertFrom-Json -InputObject $json -ErrorAction Stop
    if ($null -eq $doc -or $doc.success -isnot [bool] -or -not $doc.success) { throw 'discovery output is not successful' }
    $result = $doc.data.result
    if ($null -eq $result -or $result.Mode -isnot [string] -or $result.Mode -cne 'EditMode') { throw 'discovery output is not EditMode' }
    $count = $result.Count
    if ($null -eq $count -or $count -is [bool] -or $count.GetType().FullName -notin @('System.Int32','System.Int64')) { throw 'invalid discovery count' }
    $tests = @($result.Tests)
    if ($count -lt 0 -or [long]$count -ne $tests.Count) { throw 'discovery count does not match tests' }
    $current = Get-OrchUsageScriptAssembliesKey -ProjectRoot $ProjectRoot
    if ($null -eq $current) { throw 'no script assemblies found' }
    if ($current.newestUtc -gt $completedUtcValue) { throw 'assemblies are newer than the discovery output' }
    if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $StateRoot)) { throw 'unsafe state root' }
    $usage = Join-Path $StateRoot 'usage'
    $path = Join-Path $usage 'unity-discovery-cache.json'
    if (-not [IO.Directory]::Exists($usage)) { [void][IO.Directory]::CreateDirectory($usage) }
    if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $usage)) { throw 'unsafe usage directory' }
    if ([IO.File]::Exists($path) -and -not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $path)) { throw 'unsafe cache path' }
    $temp = $null
    try {
        $payload = [pscustomobject]@{ version='unity-discovery-cache-v1'; assembliesKey=$current.key; discovered=[int]$count; durationMs=$duration; completedUtc=$completedUtcValue.ToString('o') }
        $body = ConvertTo-Json -InputObject $payload -Depth 3 -Compress
        $temp = Join-Path $usage ('unity-discovery-cache.json.' + [guid]::NewGuid().ToString('N') + '.tmp')
        [IO.File]::WriteAllText($temp, $body, (New-Object Text.UTF8Encoding($false)))
        if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $temp)) { [IO.File]::Delete($temp); throw 'unsafe temp path' }
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($temp, $path, [NullString]::Value) } else { [IO.File]::Move($temp, $path) }
        $temp = $null
    } catch {
        if ($null -ne $temp) { try { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } } catch { } }
        throw
    }
}

function Resolve-OrchUsageDiscoveryCheck {
    param([string] $StateRoot, [string] $ProjectRoot, $Checks)
    if (-not (Test-Path function:Test-OrchCliHistorySafePath)) { . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1') }
    $records = @($Checks)
    $hits = @($records | Where-Object { $null -ne $_ -and $_ -is [pscustomobject] -and $_.id -is [string] -and $_.id -ceq 'unity-v1-test-discovery' })
    if ($hits.Count -ne 1) { return $Checks }
    $target = $hits[0]
    try {
        if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $StateRoot)) { return $Checks }
        $usage = Join-Path $StateRoot 'usage'
        $path = Join-Path $usage 'unity-discovery-cache.json'
        if (-not [IO.File]::Exists($path)) { return $Checks }
        if (-not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $usage) -or -not (Test-OrchCliHistorySafePath -Root $StateRoot -Path $path)) { return $Checks }
        $stream = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        try {
            if ($stream.Length -le 0 -or $stream.Length -gt 32768) { return $Checks }
            $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
            try {
                $buffer = New-Object char[] 32769
                $length = 0
                while ($length -lt $buffer.Length) { $read = $reader.ReadBlock($buffer, $length, $buffer.Length - $length); if ($read -eq 0) { break }; $length += $read }
                if ($length -ge $buffer.Length) { return $Checks }
                $cache = ConvertFrom-Json -InputObject (New-Object string($buffer, 0, $length)) -ErrorAction Stop
            } finally { $reader.Dispose() }
        } finally { $stream.Dispose() }
        if ($null -eq $cache -or $cache -isnot [pscustomobject]) { return $Checks }
        $names = @($cache.PSObject.Properties | ForEach-Object { $_.Name })
        if ($names.Count -ne 5 -or @('version','assembliesKey','discovered','durationMs','completedUtc' | Where-Object { $names -cnotcontains $_ }).Count -gt 0) { return $Checks }
        if ($cache.version -isnot [string] -or $cache.version -cne 'unity-discovery-cache-v1') { return $Checks }
        if ($cache.assembliesKey -isnot [string] -or $cache.assembliesKey -notmatch '^[a-f0-9]{64}$') { return $Checks }
        $discovered = $cache.discovered
        if ($null -eq $discovered -or $discovered -is [bool] -or $discovered.GetType().FullName -notin @('System.Int32','System.Int64') -or [long]$discovered -lt 0) { return $Checks }
        $cachedDuration = $cache.durationMs
        if ($null -eq $cachedDuration -or $cachedDuration -is [bool] -or $cachedDuration.GetType().FullName -notin @('System.Byte','System.SByte','System.Int16','System.UInt16','System.Int32','System.UInt32','System.Int64','System.UInt64','System.Single','System.Double','System.Decimal')) { return $Checks }
        $duration = 0.0
        if (-not [double]::TryParse([string]$cachedDuration, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$duration) -or $duration -lt 0 -or [double]::IsInfinity($duration) -or [double]::IsNaN($duration)) { return $Checks }
        if ($cache.completedUtc -isnot [string] -or $cache.completedUtc -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|\+00:00)$') { return $Checks }
        $cachedCompleted = [DateTimeOffset]::MinValue
        if (-not [DateTimeOffset]::TryParse($cache.completedUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::AssumeUniversal, [ref]$cachedCompleted)) { return $Checks }
        $stopwatch = [Diagnostics.Stopwatch]::StartNew()
        $current = Get-OrchUsageScriptAssembliesKey -ProjectRoot $ProjectRoot
        $stopwatch.Stop()
        $elapsed = [double]$stopwatch.Elapsed.TotalMilliseconds
        if ($null -eq $current) { return $Checks }
        $cachedMinute = $cachedCompleted.UtcDateTime.ToString('yyyy-MM-ddTHH:mmZ')
        if ($current.key -ceq [string]$cache.assembliesKey) {
            $target.status = 'passed'
            $target.evidence = "$($discovered) EditMode tests discovered; 0 executed. Cached: assemblies unchanged since the editor list at $($cachedMinute). Discovery does not imply execution."
            $target.durationMs = $elapsed
            $target.completedUtc = [DateTime]::UtcNow.ToString('o')
        } else {
            $target.status = 'not-run'
            $target.evidence = "Assemblies changed since the editor list at $($cachedMinute); re-run list_tests in a Unity slot."
            $target.durationMs = $null
            $target.completedUtc = [string]$cache.completedUtc
        }
    } catch { return $Checks }
    return $Checks
}
