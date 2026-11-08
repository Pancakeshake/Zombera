# OrchRecipeBench.ps1 - wall-clock bench records for recipe and chain runs.
# One bounded JSONL line per measured sample, an atomic 500-line tail, and a small summary
# with per-id history so the Testing card can compare the latest batch with earlier batches.
# Numbers only: raw stdout/stderr and gate reasons never enter a bench record.

function Get-OrchRecipeBenchRoot {
    param([string] $StateRoot)
    if ([string]::IsNullOrWhiteSpace($StateRoot)) { throw 'StateRoot is required for a bench record' }
    return (Join-Path $StateRoot 'usage')
}

function New-OrchRecipeBenchStateDirectory {
    param([string] $Path, [string] $StateRoot)
    if (-not (Test-OrchRecipeUnder $Path $StateRoot)) { throw 'bench state path leaves StateRoot' }
    if (-not [IO.Directory]::Exists($Path)) {
        Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($Path))
        [void][IO.Directory]::CreateDirectory($Path)
    }
    Assert-OrchRecipeNoReparse $Path
    return $Path
}

function Get-OrchRecipeBenchStats {
    param([double[]] $Values)
    $sorted = @($Values | Sort-Object)
    if ($sorted.Count -eq 0) { return [pscustomobject]@{ P50 = 0; P95 = 0; Min = 0; Max = 0; Count = 0 } }
    $rank = {
        param([double] $Percent)
        $index = [int][Math]::Ceiling(($Percent / 100.0) * $sorted.Count) - 1
        if ($index -lt 0) { $index = 0 }
        if ($index -ge $sorted.Count) { $index = $sorted.Count - 1 }
        return [double]$sorted[$index]
    }
    return [pscustomobject]@{
        P50 = (& $rank 50); P95 = (& $rank 95)
        Min = [double]$sorted[0]; Max = [double]$sorted[$sorted.Count - 1]; Count = $sorted.Count
    }
}

function Write-OrchRecipeBenchAtomic {
    param([string] $Path, [string] $Text, [string] $StateRoot)
    $dir = [IO.Path]::GetDirectoryName($Path)
    $null = New-OrchRecipeBenchStateDirectory $dir $StateRoot
    $tmp = Join-Path $dir ('.' + [IO.Path]::GetFileName($Path) + '.' + [guid]::NewGuid().ToString('N') + '.tmp')
    $backup = $tmp + '.bak'
    try {
        [IO.File]::WriteAllText($tmp, $Text, (New-Object Text.UTF8Encoding($false)))
        if ([IO.File]::Exists($Path)) { [IO.File]::Replace($tmp, $Path, $backup) } else { [IO.File]::Move($tmp, $Path) }
    } finally {
        if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) }
        if ([IO.File]::Exists($backup)) { [IO.File]::Delete($backup) }
    }
}

function Add-OrchRecipeBenchJsonLine {
    param([string] $StateRoot, $Record)
    $dir = New-OrchRecipeBenchStateDirectory (Get-OrchRecipeBenchRoot $StateRoot) $StateRoot
    $path = Join-Path $dir 'recipe-bench.jsonl'
    $line = ($Record | ConvertTo-Json -Depth 8 -Compress)
    if ($line.Length -gt 8192) { throw 'bench record line is too large' }
    [IO.File]::AppendAllText($path, ($line + "`n"), (New-Object Text.UTF8Encoding($false)))
    $lines = @([IO.File]::ReadAllLines($path))
    if ($lines.Count -gt 500) {
        $keep = @($lines | Select-Object -Last 500)
        Write-OrchRecipeBenchAtomic $path (($keep -join "`n") + "`n") $StateRoot
    }
}

function Read-OrchRecipeBenchSummary {
    param([string] $StateRoot)
    $path = Join-Path (Get-OrchRecipeBenchRoot $StateRoot) 'recipe-bench.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try {
        $info = Get-Item -LiteralPath $path -Force
        if ($info.Length -le 0 -or $info.Length -gt 262144) { return $null }
        $doc = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) | ConvertFrom-Json
        if ([string]$doc.schema -cne 'orch.recipe.bench/1' -or [int]$doc.version -ne 1) { return $null }
        return $doc
    } catch { return $null }
}

function Get-OrchRecipeBenchStatus {
    param([string[]] $Statuses)
    $all = @($Statuses)
    if ($all -contains 'blocked') { return 'blocked' }
    if ($all -contains 'timed-out') { return 'timed-out' }
    if ($all -contains 'failed') { return 'failed' }
    if ($all -contains 'not-run') { return 'not-run' }
    return 'passed'
}

function Add-OrchRecipeBenchRecord {
    param(
        [string] $StateRoot, [string] $Id, [string] $Kind, [string] $Title,
        [int] $Repeat, [object[]] $Samples, [string] $StartedUtc, [string] $EndedUtc
    )
    if ($Id -notmatch '^[a-z][a-z0-9.-]{1,63}$') { throw "bench id is not allowlisted: $Id" }
    if ($Kind -notin @('recipe', 'chain')) { throw "bench kind is invalid: $Kind" }
    $rows = @($Samples)
    if ($rows.Count -lt 1 -or $rows.Count -gt 20) { throw 'bench sample count is out of bounds' }
    $values = @()
    $statuses = @()
    foreach ($row in $rows) {
        $ms = [double]$row.WallMs
        if ([double]::IsNaN($ms) -or [double]::IsInfinity($ms) -or $ms -lt 0 -or $ms -gt 86400000) { throw 'bench wall time is out of bounds' }
        $values += $ms
        $statuses += [string]$row.Status
    }
    $stats = Get-OrchRecipeBenchStats $values
    $status = Get-OrchRecipeBenchStatus $statuses
    $index = 0
    foreach ($row in $rows) {
        $steps = @()
        foreach ($step in @($row.Steps)) {
            $steps += [ordered]@{
                alias = [string]$step.Alias; recipe = [string]$step.Recipe
                wallMs = [int]$step.WallMs; status = [string]$step.Status
            }
        }
        $record = [ordered]@{
            schema = 'orch.recipe.bench.line/1'; id = $Id; kind = $Kind; status = [string]$row.Status
            repeat = [int]$Repeat; sample = $index; sampleCount = $rows.Count
            wallMs = [int]$row.WallMs; startedUtc = [string]$row.StartedUtc; endedUtc = [string]$row.EndedUtc
            steps = @($steps)
        }
        Add-OrchRecipeBenchJsonLine $StateRoot $record
        $index++
    }
    $doc = Read-OrchRecipeBenchSummary $StateRoot
    $entries = @{}
    if ($null -ne $doc -and $null -ne $doc.entries) {
        foreach ($name in @($doc.entries.PSObject.Properties.Name | Where-Object { $_ })) {
            $old = $doc.entries.$name
            $history = @()
            if ($null -ne $old.PSObject.Properties['history']) { $history = @($old.history) }
            if ($history.Count -gt 50) { $history = @($history | Select-Object -Last 50) }
            $entries[[string]$name] = [ordered]@{ id = [string]$name; kind = [string]$old.kind; title = [string]$old.title; latest = $old.latest; history = @($history) }
        }
    }
    $current = $entries[$Id]
    $entry = [ordered]@{
        id = $Id; kind = $Kind; title = $Title
        latest = [ordered]@{
            utc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow)); status = $status
            p50Ms = [double]$stats.P50; p95Ms = [double]$stats.P95; minMs = [double]$stats.Min; maxMs = [double]$stats.Max
            samples = [int]$stats.Count; repeat = [int]$Repeat
        }
        history = @()
    }
    if ($null -ne $current) {
        $history = @($current.history)
        if ($null -ne $current.latest) { $history += @($current.latest) }
        if ($history.Count -gt 50) { $history = @($history | Select-Object -Last 50) }
        $entry.history = @($history)
    }
    $entries[$Id] = $entry
    $out = [ordered]@{
        schema = 'orch.recipe.bench/1'; version = 1; generatedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow))
        entries = $entries
    }
    $path = Join-Path (Get-OrchRecipeBenchRoot $StateRoot) 'recipe-bench.json'
    Write-OrchRecipeBenchAtomic $path ($out | ConvertTo-Json -Depth 10) $StateRoot
    return [pscustomobject]@{ Stats = $stats; Status = $status; SummaryPath = $path }
}

# Repeat N: one extra warm-up is executed first and discarded, then N measured samples.
# Without -Repeat the caller uses Repeat = 0 and exactly one measured sample.
function Invoke-OrchRecipeBenchRepeat {
    param([int] $Repeat, [scriptblock] $Invoker, [hashtable] $Context = @{})
    if ($Repeat -lt 0 -or $Repeat -gt 20) { throw '-Repeat must be 0..20' }
    $warmup = $null
    if ($Repeat -ge 1) { $warmup = & $Invoker $Context }
    $count = 1
    if ($Repeat -ge 1) { $count = $Repeat }
    $samples = @()
    for ($i = 0; $i -lt $count; $i++) { $samples += (& $Invoker $Context) }
    $values = @($samples | ForEach-Object { [double]$_.WallMs })
    return [pscustomobject]@{ Warmup = $warmup; Samples = @($samples); Stats = (Get-OrchRecipeBenchStats $values) }
}

function Get-OrchRecipeBenchRecordedStatus {
    param([object[]] $Samples)
    $statuses = @($Samples | ForEach-Object { [string]$_.Status })
    return (Get-OrchRecipeBenchStatus $statuses)
}
