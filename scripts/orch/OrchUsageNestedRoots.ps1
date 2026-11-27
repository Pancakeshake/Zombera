# One extra task level only: <temp>\<lab>\<task>\artifacts\agent-bridge.
# The versioned usage-state cache avoids repeating the measured multi-second walk per CLI call.
$script:OrchUsageNestedBridgeCache = @{}
function Test-OrchUsageSafeDirectory {
    param([string] $Path)
    if (-not [IO.Directory]::Exists($Path)) { return $false }
    try {
        $attrs = [IO.File]::GetAttributes($Path)
        $blocked = [IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::System -bor [IO.FileAttributes]::Hidden
        return (($attrs -band $blocked) -eq 0)
    } catch { return $false }
}
function Test-OrchUsageNestedBridgePath {
    param([string] $TempRoot, [string] $BridgeRoot)
    try {
        $base = [IO.Path]::GetFullPath($TempRoot).TrimEnd('\') + '\'
        $full = [IO.Path]::GetFullPath($BridgeRoot)
        if (-not $full.StartsWith($base, [StringComparison]::OrdinalIgnoreCase)) { return $false }
        $parts = $full.Substring($base.Length).Split([char]'\')
        if ($parts.Count -ne 4 -or $parts[2] -cne 'artifacts' -or $parts[3] -cne 'agent-bridge') { return $false }
        $current = [IO.Path]::GetFullPath($TempRoot)
        foreach ($part in $parts) {
            $current = [IO.Path]::Combine($current, $part)
            if (-not (Test-OrchUsageSafeDirectory $current)) { return $false }
        }
        return $true
    } catch { return $false }
}
function Get-OrchUsageNestedBridgeRoots {
    param([string] $Root, [string] $TempRoot = 'A:\ZomberaTemp')
    $testOverride = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_NESTED_TEMP_ROOT'
    if ($null -ne $testOverride) { $TempRoot = [IO.Path]::GetFullPath($testOverride) }
    if (-not (Test-OrchUsageSafeDirectory $TempRoot)) { return @() }
    $tempFull = [IO.Path]::GetFullPath($TempRoot).TrimEnd('\')
    $stateFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $cacheKey = ($stateFull + '|' + $tempFull).ToLowerInvariant()
    $usageDir = Join-Path $stateFull 'usage'
    $cachePath = Join-Path $usageDir 'nested-bridge-roots.v1.json'
    $hit = $script:OrchUsageNestedBridgeCache[$cacheKey]
    if ($null -ne $hit -and [int]$hit.Schema -eq 1 -and
        ([DateTime]::UtcNow - [DateTime]$hit.CachedAtUtc).TotalSeconds -ge 0 -and
        ([DateTime]::UtcNow - [DateTime]$hit.CachedAtUtc).TotalSeconds -lt [int]$hit.TtlSeconds) {
        if ($hit.Incomplete) { Write-Warning 'Nested bridge discovery reached its entry budget; usage coverage may be incomplete.' }
        return @($hit.Roots)
    }
    if ([IO.File]::Exists($cachePath)) {
        try {
            if ((New-Object IO.FileInfo($cachePath)).Length -le 10MB) {
                $disk = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($cachePath, [Text.Encoding]::UTF8)) -ErrorAction Stop
                $cachedAt = [DateTime]::Parse([string]$disk.cachedAtUtc).ToUniversalTime()
                $age = ([DateTime]::UtcNow - $cachedAt).TotalSeconds
                $ttl = 600
                if ([bool]$disk.incomplete) { $ttl = 30 }
                $valid = ([int]$disk.schema -eq 1 -and [string]$disk.tempRoot -eq $tempFull -and
                    $age -ge 0 -and $age -lt $ttl -and @($disk.roots).Count -le 30000)
                $roots = New-Object 'System.Collections.Generic.List[string]'
                if ($valid) {
                    foreach ($cachedRoot in @($disk.roots)) {
                        if (-not (Test-OrchUsageNestedBridgePath $tempFull ([string]$cachedRoot))) { $valid = $false; break }
                        $roots.Add([IO.Path]::GetFullPath([string]$cachedRoot))
                    }
                }
                if ($valid) {
                    $values = @($roots | Sort-Object -Unique)
                    $script:OrchUsageNestedBridgeCache[$cacheKey] = [pscustomobject]@{ Schema = 1; CachedAtUtc = $cachedAt; TtlSeconds = $ttl; Roots = $values; Incomplete = [bool]$disk.incomplete }
                    if ([bool]$disk.incomplete) { Write-Warning 'Nested bridge discovery reached its entry budget; usage coverage may be incomplete.' }
                    return $values
                }
            }
        } catch { }
    }
    $roots = New-Object 'System.Collections.Generic.List[string]'
    $labLimit = 130000
    $taskLimit = 30000
    $tasksSeen = 0
    $capped = $false
    $labs = @()
    try { $labs = @([IO.Directory]::EnumerateDirectories($tempFull) | Sort-Object { [IO.Path]::GetFileName($_) }) } catch { $capped = $true }
    if ($labs.Count -gt $labLimit) { $labs = @($labs | Select-Object -First $labLimit); $capped = $true }
    foreach ($lab in $labs) {
        if (-not (Test-OrchUsageSafeDirectory $lab)) { continue }
        $tasks = @()
        try { $tasks = @([IO.Directory]::EnumerateDirectories($lab) | Sort-Object { [IO.Path]::GetFileName($_) }) } catch { $capped = $true; continue }
        if (($tasksSeen + $tasks.Count) -gt $taskLimit) {
            $remaining = [Math]::Max(0, $taskLimit - $tasksSeen)
            $tasks = @($tasks | Select-Object -First $remaining)
            $capped = $true
        }
        $tasksSeen += $tasks.Count
        foreach ($task in $tasks) {
            if (-not (Test-OrchUsageSafeDirectory $task)) { continue }
            $artifacts = [IO.Path]::Combine($task, 'artifacts')
            if (-not (Test-OrchUsageSafeDirectory $artifacts)) { continue }
            $bridge = [IO.Path]::Combine($artifacts, 'agent-bridge')
            if (Test-OrchUsageSafeDirectory $bridge) { $roots.Add([IO.Path]::GetFullPath($bridge)) }
        }
        if ($tasksSeen -ge $taskLimit) { break }
    }
    $unique = @($roots | Sort-Object -Unique)
    $now = [DateTime]::UtcNow
    $ttl = 600
    if ($capped) { $ttl = 30; Write-Warning 'Nested bridge discovery reached its entry budget; usage coverage may be incomplete.' }
    $script:OrchUsageNestedBridgeCache[$cacheKey] = [pscustomobject]@{ Schema = 1; CachedAtUtc = $now; TtlSeconds = $ttl; Roots = $unique; Incomplete = $capped }
    try {
        if (-not [IO.Directory]::Exists($usageDir)) { $null = [IO.Directory]::CreateDirectory($usageDir) }
        $payload = [pscustomobject]@{ schema = 1; cachedAtUtc = $now.ToString('o'); tempRoot = $tempFull; roots = $unique; incomplete = $capped }
        $json = ConvertTo-Json -InputObject $payload -Depth 4
        if ($json.Length -le 10MB) {
            $tempPath = $cachePath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
            [IO.File]::WriteAllText($tempPath, $json, (New-Object Text.UTF8Encoding($false)))
            if ([IO.File]::Exists($cachePath)) { [IO.File]::Replace($tempPath, $cachePath, [NullString]::Value) }
            else { [IO.File]::Move($tempPath, $cachePath) }
        }
    } catch { }
    return $unique
}
