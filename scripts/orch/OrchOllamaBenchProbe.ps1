# OrchOllamaBenchProbe.ps1 - queue math, GPU/process sampling and the request worker text.
# Windows PowerShell 5.1 only. No network here: the request worker calls the one seam.

function Get-OrchOllamaQueueMs {
    param($WallMs, $ServerTotalMs = $null, $LoadMs = $null, $PromptEvalMs = $null, $EvalMs = $null)
    $wall = 0.0; $server = 0.0
    if ($null -eq $WallMs) { return $null }
    if (-not [double]::TryParse([string]$WallMs, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$wall)) { return $null }
    # T15: Ollama's total_duration includes its own wait for a slot. The client wait is
    # wall minus the work it actually did; the old wall-minus-total value is overheadMs.
    if ($null -ne $LoadMs -or $null -ne $PromptEvalMs -or $null -ne $EvalMs) {
        $sum = 0.0
        foreach ($value in @($LoadMs, $PromptEvalMs, $EvalMs)) {
            $v = 0.0
            if ($null -eq $value) { continue }
            if (-not [double]::TryParse([string]$value, [Globalization.NumberStyles]::Float,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$v)) { return $null }
            $sum += $v
        }
        return [math]::Round($wall - $sum, 1)
    }
    if ($null -eq $ServerTotalMs) { return $null }
    if (-not [double]::TryParse([string]$ServerTotalMs, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$server)) { return $null }
    return [math]::Round($wall - $server, 1)
}

function Get-OrchOllamaCounterSample {
    param([string] $Counter)
    $out = [ordered]@{ available = $false; value = $null; error = '' }
    if ([string]::IsNullOrWhiteSpace($Counter)) { $out.error = 'counter not configured'; return [pscustomobject]$out }
    try {
        $sample = Get-Counter -Counter $Counter -MaxSamples 1 -ErrorAction Stop
        $values = @($sample.CounterSamples | ForEach-Object { [double]$_.CookedValue })
        if ($values.Count -eq 0) { $out.error = 'counter returned no samples'; return [pscustomobject]$out }
        $out.available = $true
        $out.value = ($values | Measure-Object -Sum).Sum
    } catch { $out.error = $_.Exception.Message }
    return [pscustomobject]$out
}

# Per-instance counters: the instance name carries the adapter LUID, so adapters are never
# summed together (that is how an 8 GB card once reported 19.1 GB of VRAM).
function Get-OrchOllamaCounterInstanceSample {
    param([string] $Counter)
    $out = [ordered]@{ available = $false; instances = @(); error = '' }
    if ([string]::IsNullOrWhiteSpace($Counter)) { $out.error = 'counter not configured'; return [pscustomobject]$out }
    try {
        $sample = Get-Counter -Counter $Counter -MaxSamples 1 -ErrorAction Stop
        $rows = @()
        foreach ($s in @($sample.CounterSamples)) {
            $rows += [pscustomobject]@{ instance = [string]$s.InstanceName; value = [double]$s.CookedValue }
        }
        if ($rows.Count -eq 0) { $out.error = 'counter returned no samples'; return [pscustomobject]$out }
        $out.available = $true
        $out.instances = @($rows)
    } catch { $out.error = $_.Exception.Message }
    return [pscustomobject]$out
}

function ConvertFrom-OrchGpuInstanceName {
    param($InstanceName)
    $text = [string]$InstanceName
    $m = [regex]::Match($text, '(?i)(luid_[0-9a-fx]+_[0-9a-fx]+)')
    if ($m.Success) { return $m.Groups[1].Value.ToLowerInvariant() }
    if ([string]::IsNullOrWhiteSpace($text)) { return 'unknown' }
    return $text.ToLowerInvariant()
}

function Group-OrchGpuAdapters {
    param($UtilizationInstances, $MemoryInstances)
    $util = @{}
    $mem = @{}
    foreach ($row in @($UtilizationInstances)) {
        if ($null -eq $row) { continue }
        $luid = ConvertFrom-OrchGpuInstanceName $row.instance
        if (-not $util.ContainsKey($luid)) { $util[$luid] = [double]0 }
        $util[$luid] = [double]$util[$luid] + [double]$row.value
    }
    foreach ($row in @($MemoryInstances)) {
        if ($null -eq $row) { continue }
        $luid = ConvertFrom-OrchGpuInstanceName $row.instance
        if (-not $mem.ContainsKey($luid)) { $mem[$luid] = [double]0 }
        $mem[$luid] = [double]$mem[$luid] + [double]$row.value
    }
    $keys = @(@($util.Keys) + @($mem.Keys) | Sort-Object -Unique)
    $adapters = @()
    foreach ($luid in $keys) {
        if ([string]::IsNullOrWhiteSpace([string]$luid)) { continue }
        $adapters += [pscustomobject][ordered]@{
            luid = [string]$luid
            utilizationPct = $(if ($util.ContainsKey($luid)) { [math]::Round([double]$util[$luid], 1) } else { $null })
            memoryBytes = $(if ($mem.ContainsKey($luid)) { [long]$mem[$luid] } else { $null })
        }
    }
    return @($adapters)
}

# A missing counter is unavailable, never zero. The two halves are reported separately.
function Get-OrchOllamaGpuSample {
    param(
        [string] $UtilizationCounter = '\GPU Engine(*engtype_3D)\Utilization Percentage',
        [string] $MemoryCounter = '\GPU Adapter Memory(*)\Dedicated Usage'
    )
    $util = Get-OrchOllamaCounterInstanceSample $UtilizationCounter
    $mem = Get-OrchOllamaCounterInstanceSample $MemoryCounter
    $errors = @()
    if (-not $util.available -and $util.error) { $errors += $util.error }
    if (-not $mem.available -and $mem.error) { $errors += $mem.error }
    $adapters = @(Group-OrchGpuAdapters $util.instances $mem.instances)
    $utilPeak = $null; $memPeak = $null
    foreach ($a in $adapters) {
        if ($null -ne $a.utilizationPct -and ($null -eq $utilPeak -or $a.utilizationPct -gt $utilPeak)) { $utilPeak = $a.utilizationPct }
        if ($null -ne $a.memoryBytes -and ($null -eq $memPeak -or $a.memoryBytes -gt $memPeak)) { $memPeak = $a.memoryBytes }
    }
    return [pscustomobject]@{
        available = ($util.available -or $mem.available)
        utilizationAvailable = [bool]$util.available
        memoryAvailable = [bool]$mem.available
        utilizationPct = $utilPeak
        memoryBytes = $memPeak
        adapters = @($adapters)
        error = ($errors -join '; ')
    }
}

# Per-adapter peaks over a batch. The adapter whose dedicated usage rises is the one
# Ollama loaded a model on; only that adapter belongs in the one-line summary.
function Get-OrchOllamaGpuAdapterSummary {
    param($Samples)
    $map = @{}
    foreach ($sample in @($Samples)) {
        if ($null -eq $sample) { continue }
        $rows = @()
        if ($null -ne $sample.PSObject.Properties['gpuAdapters']) { $rows = @($sample.gpuAdapters) }
        else { $rows = @($sample.adapters) }
        foreach ($a in $rows) {
            if ($null -eq $a) { continue }
            $luid = [string]$a.luid
            if ([string]::IsNullOrWhiteSpace($luid)) { continue }
            if (-not $map.ContainsKey($luid)) {
                $map[$luid] = [ordered]@{ luid = $luid; utilPeak = $null; memPeak = $null; firstMem = $null; lastMem = $null }
            }
            $e = $map[$luid]
            if ($null -ne $a.PSObject.Properties['utilizationPct'] -and $null -ne $a.utilizationPct) {
                $v = [double]$a.utilizationPct
                if ($null -eq $e.utilPeak -or $v -gt $e.utilPeak) { $e.utilPeak = $v }
            }
            if ($null -ne $a.PSObject.Properties['memoryBytes'] -and $null -ne $a.memoryBytes) {
                $m = [long]$a.memoryBytes
                if ($null -eq $e.firstMem) { $e.firstMem = $m }
                $e.lastMem = $m
                if ($null -eq $e.memPeak -or $m -gt $e.memPeak) { $e.memPeak = $m }
            }
        }
    }
    $best = ''; $bestDelta = 0.0
    $adapters = @()
    foreach ($luid in @($map.Keys | Sort-Object)) {
        $e = $map[$luid]
        $delta = $null
        if ($null -ne $e.firstMem -and $null -ne $e.lastMem) { $delta = [long]$e.lastMem - [long]$e.firstMem }
        if ($null -ne $delta -and [double]$delta -gt $bestDelta) { $bestDelta = [double]$delta; $best = [string]$luid }
        $adapters += [pscustomobject][ordered]@{
            luid = [string]$luid; utilizationPct = $e.utilPeak; memoryBytes = $e.memPeak
            memoryDeltaBytes = $delta; ollamaAdapter = $false
        }
    }
    foreach ($a in $adapters) { if ([string]$a.luid -eq $best) { $a.ollamaAdapter = $true } }
    return [pscustomobject]@{ available = ($adapters.Count -gt 0); adapters = @($adapters); ollamaAdapter = $best; error = '' }
}

function Get-OrchOllamaSystemSample {
    $ramUsed = $null; $ramTotal = $null
    try {
        $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
        if ($null -ne $os) {
            $totalKB = [double]$os.TotalVisibleMemorySize
            $freeKB = [double]$os.FreePhysicalMemory
            $ramTotal = [math]::Round($totalKB / 1048576.0, 2)
            $ramUsed = [math]::Round(($totalKB - $freeKB) / 1048576.0, 2)
        }
    } catch { }
    $ws = $null; $ollamaAlive = $false
    try {
        $procs = @(Get-Process -Name ollama -ErrorAction SilentlyContinue)
        if ($procs.Count -gt 0) {
            $ollamaAlive = $true
            $sum = 0.0
            foreach ($p in $procs) { $sum += [double]$p.WorkingSet64 }
            $ws = [math]::Round($sum / 1048576.0, 1)
        }
    } catch { }
    return [pscustomobject]@{
        utc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        ramUsedGB = $ramUsed; ramTotalGB = $ramTotal
        ollamaWorkingSetMB = $ws; ollamaAvailable = $ollamaAlive
    }
}

function Get-OrchOllamaSamplerScript {
    return @'
param($ProbePath, $Shared, $IntervalMs)
. $ProbePath
while (-not [bool]$Shared['stop']) {
    try {
        $system = Get-OrchOllamaSystemSample
        $gpu = Get-OrchOllamaGpuSample
        $row = [pscustomobject]@{
            utc = $system.utc; ramUsedGB = $system.ramUsedGB; ramTotalGB = $system.ramTotalGB
            ollamaWorkingSetMB = $system.ollamaWorkingSetMB; ollamaAvailable = $system.ollamaAvailable
            gpuAvailable = $gpu.available; gpuUtilizationPct = $gpu.utilizationPct
            gpuUtilizationAvailable = $gpu.utilizationAvailable; gpuMemoryBytes = $gpu.memoryBytes
            gpuMemoryAvailable = $gpu.memoryAvailable; gpuAdapters = @($gpu.adapters); gpuError = $gpu.error
        }
        [void]$Shared['samples'].Add($row)
    } catch { }
    Start-Sleep -Milliseconds $IntervalMs
}
'@
}

function Get-OrchOllamaRequestScript {
    return @'
param($OrchDir, $StateRoot, $Model, $Prompt, $Format, $TimeoutSec, $Backend)
$ErrorActionPreference = 'Stop'
. (Join-Path $OrchDir 'OrchOllamaBenchProbe.ps1')
. (Join-Path $OrchDir 'OrchOllama.ps1')
$clock = [Diagnostics.Stopwatch]::StartNew()
try {
    $r = Invoke-OrchOllamaChat -Model $Model -Messages @(@{ role = 'user'; content = $Prompt }) -Format $Format -TimeoutSec $TimeoutSec -Root $StateRoot -Backend $Backend
    $clock.Stop()
    $wall = [math]::Round($clock.Elapsed.TotalMilliseconds, 1)
    $t = $r.timings
    $jsonValid = $null
    if ($r.ok -and $Format -eq 'json') { $jsonValid = Test-OrchOllamaJsonText ([string]$r.reply) }
    $preview = [string]$r.reply
    if ($preview.Length -gt 2000) { $preview = $preview.Substring(0, 2000) + '...' }
    [pscustomobject]@{
        ok = [bool]$r.ok; error = [string]$r.error; format = $Format; prompt = $Prompt; backend = $Backend
        wallMs = $wall; totalMs = $t.totalMs; loadMs = $t.loadMs; promptMs = $t.promptEvalMs; evalMs = $t.evalMs
        promptEvalCount = $t.promptEvalCount; evalCount = $t.evalCount
        tokensPerSec = $t.evalTokensPerSec
        queueMs = (Get-OrchOllamaQueueMs -WallMs $wall -LoadMs $t.loadMs -PromptEvalMs $t.promptEvalMs -EvalMs $t.evalMs)
        overheadMs = (Get-OrchOllamaQueueMs -WallMs $wall -ServerTotalMs $t.totalMs)
        jsonValid = $jsonValid; replyPreview = $preview
    }
} catch {
    $clock.Stop()
    [pscustomobject]@{
        ok = $false; error = $_.Exception.Message; format = $Format; prompt = $Prompt; backend = $Backend
        wallMs = [math]::Round($clock.Elapsed.TotalMilliseconds, 1); totalMs = $null; loadMs = $null
        promptMs = $null; evalMs = $null; promptEvalCount = 0; evalCount = 0; tokensPerSec = $null
        queueMs = $null; overheadMs = $null; jsonValid = $null; replyPreview = ''
    }
}
'@
}
