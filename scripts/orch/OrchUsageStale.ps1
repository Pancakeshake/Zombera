# OrchUsageStale.ps1 - the page's stale threshold from the watcher's measured cycle.
# Windows PowerShell 5.1 only. Reads usage\watch.log; writes nothing and changes no watcher.

function Get-OrchUsageStaleAfterSeconds {
    param([string] $Root)

    $fallback = 60
    if ([string]::IsNullOrWhiteSpace($Root)) { return [int]$fallback }

    $path = $null
    try { $path = Join-Path (Join-Path $Root 'usage') 'watch.log' } catch { return [int]$fallback }

    $lines = $null
    try {
        if (-not [IO.File]::Exists($path)) { return [int]$fallback }
        $lines = [IO.File]::ReadAllLines($path, (New-Object Text.UTF8Encoding($false)))
    } catch { return [int]$fallback }
    if ($null -eq $lines -or $lines.Length -lt 2) { return [int]$fallback }

    # Only complete page-write lines count; a partially written last line never matches.
    $pattern = '^\s*(\d{4}-\d{2}-\d{2}T[0-9:.]+Z)\s+page updated\b'
    $invariant = [Globalization.CultureInfo]::InvariantCulture
    $gaps = New-Object 'System.Collections.Generic.List[double]'
    $prev = [DateTime]::MinValue
    $havePrev = $false

    foreach ($line in $lines) {
        if ([string]::IsNullOrEmpty($line)) { continue }
        $m = [regex]::Match($line, $pattern)
        if (-not $m.Success) { continue }
        $stamp = [DateTime]::MinValue
        if (-not [DateTime]::TryParse($m.Groups[1].Value, $invariant,
            [Globalization.DateTimeStyles]::RoundtripKind, [ref]$stamp)) { continue }
        if ($havePrev) {
            $gap = ($stamp - $prev).TotalSeconds
            if ($gap -gt 0) { $gaps.Add([double]$gap) }
        }
        $prev = $stamp
        $havePrev = $true
    }

    if ($gaps.Count -lt 1) { return [int]$fallback }

    # Last 10 gaps only; the median, doubled, rounds up at .5 and never drops below 60.
    $take = [math]::Min(10, $gaps.Count)
    $recent = New-Object 'System.Collections.Generic.List[double]'
    for ($i = ($gaps.Count - $take); $i -lt $gaps.Count; $i++) { $recent.Add($gaps[$i]) }
    $sorted = $recent.ToArray()
    [Array]::Sort($sorted)
    $mid = [int][math]::Floor($sorted.Length / 2)
    if (($sorted.Length % 2) -eq 1) {
        $median = [double]$sorted[$mid]
    } else {
        $median = ([double]$sorted[$mid - 1] + [double]$sorted[$mid]) / 2.0
    }
    $value = [int][math]::Round($median * 2.0, 0, [MidpointRounding]::AwayFromZero)
    if ($value -lt $fallback) { $value = [int]$fallback }
    return [int]$value
}
