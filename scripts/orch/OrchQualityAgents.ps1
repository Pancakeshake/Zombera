# OrchQualityAgents.ps1 - read-only DeepSeek speed/quality metrics from bridge run dirs.
# Each run dir is artifacts\agent-bridge\<stamp>: summary.txt holds elapsed/exit and
# events.ndjson holds per-step usage. Missing fields stay null; nothing is guessed.

function Read-OrchQualityTextFile {
    param([string] $Path, [int] $MaxBytes = 8388608)
    if (-not [IO.File]::Exists($Path)) { return $null }
    $stream = $null
    $reader = $null
    try {
        $stream = [IO.File]::Open($Path, [IO.FileMode]::Open, [IO.FileAccess]::Read,
            ([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
        if ($stream.Length -le 0 -or $stream.Length -gt $MaxBytes) { return $null }
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
        return $reader.ReadToEnd()
    } catch {
        return $null
    } finally {
        if ($null -ne $reader) { $reader.Dispose() } elseif ($null -ne $stream) { $stream.Dispose() }
    }
}

function Get-OrchQualityRunUsage {
    param([string] $Path)
    $text = Read-OrchQualityTextFile $Path 8388608
    if ($null -eq $text) { return $null }
    $cacheMatches = [regex]::Matches($text, '"cacheReadTokens"\s*:\s*([0-9]+)')
    $totalMatches = [regex]::Matches($text, '"totalTokens"\s*:\s*([0-9]+)')
    if ($cacheMatches.Count -eq 0 -or $cacheMatches.Count -ne $totalMatches.Count) { return $null }
    $cacheRead = [double]0
    $total = [double]0
    foreach ($match in $cacheMatches) { $cacheRead += [double]::Parse($match.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) }
    foreach ($match in $totalMatches) { $total += [double]::Parse($match.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) }
    if ($total -le 0) { return $null }
    return [pscustomobject]@{ cacheRead = $cacheRead; total = $total }
}

function Get-OrchQualityRunCost {
    param([string] $Summary, [string] $EventsPath)
    if (-not [string]::IsNullOrWhiteSpace($Summary)) {
        $match = [regex]::Match($Summary, '(?im)^\s*cost(?:usd)?\s*:\s*\$?\s*([0-9]+(?:\.[0-9]+)?)')
        if ($match.Success) { return [double]::Parse($match.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) }
    }
    $text = Read-OrchQualityTextFile $EventsPath 8388608
    if ($null -eq $text) { return $null }
    $match = [regex]::Match($text, '"(?:costUsd|cost)"\s*:\s*([0-9]+(?:\.[0-9]+)?)')
    if (-not $match.Success) { return $null }
    return [double]::Parse($match.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture)
}

function Get-OrchQualityPercentile {
    param([double[]] $Values, [double] $Percent)
    if ($null -eq $Values -or $Values.Count -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    $index = [int][math]::Ceiling(($Percent / 100.0) * $sorted.Count) - 1
    if ($index -lt 0) { $index = 0 }
    if ($index -ge $sorted.Count) { $index = $sorted.Count - 1 }
    return [double]$sorted[$index]
}

function Get-OrchQualityAgentScan {
    param([string] $RepoRoot, $SinceUtc = $null, $Budget = $null)
    $result = [pscustomobject]@{
        tasks = 0; wallP50 = $null; wallP95 = $null; successRate = $null
        cacheReadShare = $null; costPerTask = $null; partial = $false
    }
    $root = Join-Path $RepoRoot 'artifacts\agent-bridge'
    if (-not [IO.Directory]::Exists($root)) { return $result }
    $since = $null
    if ($null -ne $SinceUtc) { $since = ([DateTimeOffset]$SinceUtc).UtcDateTime }

    $walls = New-Object System.Collections.Generic.List[double]
    $knownExit = 0
    $success = 0
    $cacheRead = [double]0
    $tokens = [double]0
    $costSum = [double]0
    $costCount = 0
    try { $dirs = [IO.Directory]::GetDirectories($root) } catch { return $result }

    foreach ($dir in $dirs) {
        if (Test-OrchQualityBudgetExhausted $Budget) { $result.partial = $true; break }
        $summaryPath = Join-Path $dir 'summary.txt'
        if (-not [IO.File]::Exists($summaryPath)) { continue }
        if ($null -ne $since -and [IO.Directory]::GetLastWriteTimeUtc($dir) -lt $since) { continue }
        $result.tasks++
        $summary = Read-OrchQualityTextFile $summaryPath 65536
        $elapsed = $null
        $exit = $null
        $badRun = $false
        if ($null -ne $summary) {
            foreach ($line in ($summary -split "`n")) {
                if ($line -match '^elapsed:\s*([0-9]+(?:\.[0-9]+)?)s') { $elapsed = [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture) }
                elseif ($line -match '^exit:\s*(-?\d+)') { $exit = [int]$Matches[1] }
                elseif ($line -match '^error:\s*(?:empty run|dead start)') { $badRun = $true }
            }
        }
        if ($null -ne $elapsed) { $walls.Add($elapsed) }
        if ($null -ne $exit) {
            $knownExit++
            if ($exit -eq 0 -and -not $badRun) { $success++ }
        }
        $eventsPath = Join-Path $dir 'events.ndjson'
        $usage = Get-OrchQualityRunUsage $eventsPath
        if ($null -ne $usage) { $cacheRead += $usage.cacheRead; $tokens += $usage.total }
        $cost = Get-OrchQualityRunCost $summary $eventsPath
        if ($null -ne $cost) { $costSum += $cost; $costCount++ }
    }

    if ($walls.Count -gt 0) {
        $result.wallP50 = [math]::Round((Get-OrchQualityPercentile $walls.ToArray() 50), 2)
        $result.wallP95 = [math]::Round((Get-OrchQualityPercentile $walls.ToArray() 95), 2)
    }
    if ($knownExit -gt 0) { $result.successRate = [math]::Round(($success / $knownExit) * 100.0, 2) }
    if ($tokens -gt 0) { $result.cacheReadShare = [math]::Round(($cacheRead / $tokens) * 100.0, 2) }
    if ($costCount -gt 0) { $result.costPerTask = [math]::Round(($costSum / $costCount), 6) }
    return $result
}
