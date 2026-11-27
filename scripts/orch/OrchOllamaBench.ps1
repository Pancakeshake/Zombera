# OrchOllamaBench.ps1 - parallel local-model benchmark with timings, queue and samples.
# Windows PowerShell 5.1 only. Every request goes through Invoke-OrchOllamaChat.

. (Join-Path $PSScriptRoot 'OrchOllamaBenchProbe.ps1')
if (-not (Test-Path function:Invoke-OrchOllamaChat)) { . (Join-Path $PSScriptRoot 'OrchOllama.ps1') }

function Get-OrchOllamaPromptSet {
    param([string] $Name = 'default')
    if ($Name -ne 'default') { throw "ollama: unknown prompt set '$Name' (only default)" }
    $zombieScript = @'
Write a Unity C# MonoBehaviour named ZombieAI for a survival game. The zombie must
wander, detect a player within 12 units, chase, attack on a cooldown, and return to
wander when the player escapes. Use NavMeshAgent, keep it frame-rate independent, add
clear serialized tuning fields, and include the full script with short comments.
'@
    $zombiePerformance = @'
I have 200 zombie GameObjects in Unity, each with a NavMeshAgent, an Animator and a
script that calls Physics.OverlapSphere every frame. Analyse the likely CPU cost and
give a concrete optimisation plan covering update frequency, spatial hashing, LOD,
animation culling and object pooling. Use estimated numbers and say what to measure.
'@
    $inventoryJson = @'
Return only a JSON test plan for an inventory system. The JSON must be an object with
"suite", "cases" and, for each case, "name", "given", "when" and "then". Cover add,
stack, split, drop, pickup, capacity and save/load round-trip. No prose outside JSON.
'@
    return @(
        [pscustomobject]@{ Name = 'zombie-script'; Format = ''; Prompt = $zombieScript.Trim() },
        [pscustomobject]@{ Name = 'zombie-performance'; Format = ''; Prompt = $zombiePerformance.Trim() },
        [pscustomobject]@{ Name = 'inventory-json'; Format = 'json'; Prompt = $inventoryJson.Trim() }
    )
}

function Get-OrchOllamaPercentile {
    param($Values, [double] $P)
    $list = @($Values | Where-Object { $null -ne $_ } | ForEach-Object { [double]$_ } | Sort-Object)
    if ($list.Count -eq 0) { return $null }
    $index = [int][math]::Ceiling($P * $list.Count) - 1
    if ($index -lt 0) { $index = 0 }
    if ($index -ge $list.Count) { $index = $list.Count - 1 }
    return [math]::Round($list[$index], 1)
}

function Get-OrchOllamaMetric {
    param($Values)
    $list = @($Values | Where-Object { $null -ne $_ } | ForEach-Object { [double]$_ })
    if ($list.Count -eq 0) { return [ordered]@{ available = $false; peak = $null; mean = $null; count = 0 } }
    $peak = ($list | Measure-Object -Maximum).Maximum
    $mean = ($list | Measure-Object -Average).Average
    return [ordered]@{ available = $true; peak = [math]::Round($peak, 2); mean = [math]::Round($mean, 2); count = $list.Count }
}

function Get-OrchOllamaPsRecord {
    param([string] $Root, [string] $Backend = '')
    $r = Invoke-OrchOllamaRequestCompat -Method GET -Path '/api/ps' -TimeoutSec 10 -Root $Root -Backend $Backend
    if (-not $r.ok) { return [ordered]@{ ok = $false; error = [string]$r.error; models = @() } }
    $models = @()
    if ($null -ne $r.json -and $null -ne $r.json.PSObject.Properties['models']) { $models = @($r.json.models) }
    return [ordered]@{ ok = $true; error = ''; models = @($models) }
}

function Get-OrchOllamaWeightedCounts {
    param($Items, [int] $Total)
    $list = @($Items)
    if ($list.Count -eq 0 -or $Total -le 0) { return @() }
    $sum = 0.0
    foreach ($item in $list) {
        $w = [double]$item.weight
        if ($w -le 0) { $w = 1.0 }
        $sum += $w
    }
    $counts = @()
    $used = 0
    $fractions = @()
    foreach ($item in $list) {
        $w = [double]$item.weight
        if ($w -le 0) { $w = 1.0 }
        $raw = $Total * ($w / $sum)
        $n = [int][math]::Floor($raw)
        $counts += $n
        $used += $n
        $fractions += ($raw - $n)
    }
    while ($used -lt $Total) {
        $pick = 0
        for ($i = 1; $i -lt $counts.Count; $i++) { if ($fractions[$i] -gt $fractions[$pick]) { $pick = $i } }
        $counts[$pick] = [int]$counts[$pick] + 1
        $fractions[$pick] = -1.0
        $used++
    }
    return @($counts)
}

function Get-OrchOllamaArtifactDir {
    param([string] $Root)
    return (Join-Path $Root 'artifacts\orch\ollama')
}

function Invoke-OrchOllamaBench {
    param(
        [string] $Model, [int] $Concurrency = 1, [int] $Requests = 0, [string] $PromptSet = 'default',
        [string] $Root = '', [int] $TimeoutSec = 300, [int] $SampleMs = 500, [switch] $NoWrite,
        [string] $Backend = 'all'
    )
    if ([string]::IsNullOrWhiteSpace($Model)) { throw 'ollama: -Model is required' }
    if ($Concurrency -lt 1 -or $Concurrency -gt 64) { throw 'ollama: -Concurrency must be 1..64' }
    if ($Requests -le 0) { $Requests = $Concurrency }
    if ($Requests -lt 1 -or $Requests -gt 1000) { throw 'ollama: -Requests must be 1..1000' }
    if ($SampleMs -lt 100) { $SampleMs = 100 }
    $allBackends = @(Get-OrchOllamaBackends $Root)
    if ($allBackends.Count -eq 0) { throw 'ollama: no backends are configured' }
    $backendLabel = 'all'
    $selected = @()
    if ([string]::IsNullOrWhiteSpace($Backend) -or $Backend -ieq 'all') {
        $selected = @($allBackends)
    } else {
        $selected = @(Get-OrchOllamaBackend -Root $Root -Name $Backend)
        $backendLabel = [string]$selected[0].name
    }
    $counts = @(Get-OrchOllamaWeightedCounts $selected $Requests)
    $schedule = @()
    for ($i = 0; $i -lt $selected.Count; $i++) {
        for ($k = 0; $k -lt [int]$counts[$i]; $k++) { $schedule += $selected[$i] }
    }
    while ($schedule.Count -lt $Requests) { $schedule += $selected[$schedule.Count % $selected.Count] }
    $prompts = @(Get-OrchOllamaPromptSet $PromptSet)
    $orchDir = $PSScriptRoot
    $probePath = Join-Path $PSScriptRoot 'OrchOllamaBenchProbe.ps1'
    $scriptText = Get-OrchOllamaRequestScript
    $stamp = (Get-Date).ToString('yyyyMMdd-HHmmssfff', [Globalization.CultureInfo]::InvariantCulture)
    $psBefore = Get-OrchOllamaPsRecord $Root ([string]$selected[0].name)
    $psBeforeByBackend = @()
    foreach ($b in $selected) { $psBeforeByBackend += [ordered]@{ name = [string]$b.name; record = (Get-OrchOllamaPsRecord $Root ([string]$b.name)) } }

    $shared = [hashtable]::Synchronized(@{ stop = $false; samples = (New-Object System.Collections.ArrayList) })
    $sampler = [powershell]::Create()
    [void]$sampler.AddScript((Get-OrchOllamaSamplerScript)).AddArgument($probePath).AddArgument($shared).AddArgument($SampleMs)
    $samplerHandle = $null
    try { $samplerHandle = $sampler.BeginInvoke() } catch { }

    $pool = [runspacefactory]::CreateRunspacePool(1, $Concurrency)
    $pool.Open()
    $runs = @()
    $batchClock = [Diagnostics.Stopwatch]::StartNew()
    for ($i = 0; $i -lt $Requests; $i++) {
        $prompt = $prompts[$i % $prompts.Count]
        $target = $schedule[$i]
        $ps = [powershell]::Create()
        $ps.RunspacePool = $pool
        [void]$ps.AddScript($scriptText)
        [void]$ps.AddArgument($orchDir)
        [void]$ps.AddArgument($Root)
        [void]$ps.AddArgument($Model)
        [void]$ps.AddArgument([string]$prompt.Prompt)
        [void]$ps.AddArgument([string]$prompt.Format)
        [void]$ps.AddArgument($TimeoutSec)
        [void]$ps.AddArgument([string]$target.name)
        $runs += [pscustomobject]@{ PowerShell = $ps; Handle = $ps.BeginInvoke(); Index = $i; PromptName = [string]$prompt.Name; Backend = [string]$target.name }
    }
    $results = @()
    foreach ($run in $runs) {
        try {
            $out = @($run.PowerShell.EndInvoke($run.Handle))
            if ($out.Count -gt 0 -and $null -ne $out[0]) { $results += [pscustomobject]$out[0] }
            else { $results += [pscustomobject]@{ ok = $false; error = 'runspace returned no result'; backend = $run.Backend; format = ''; prompt = ''; wallMs = $null; totalMs = $null; queueMs = $null; overheadMs = $null; tokensPerSec = $null; evalCount = 0; evalMs = $null; jsonValid = $null; replyPreview = '' } }
        } catch {
            $results += [pscustomobject]@{ ok = $false; error = $_.Exception.Message; backend = $run.Backend; format = ''; prompt = ''; wallMs = $null; totalMs = $null; queueMs = $null; overheadMs = $null; tokensPerSec = $null; evalCount = 0; evalMs = $null; jsonValid = $null; replyPreview = '' }
        } finally {
            try { $run.PowerShell.Dispose() } catch { }
        }
    }
    $batchClock.Stop()
    $shared['stop'] = $true
    if ($null -ne $samplerHandle) { try { [void]$sampler.EndInvoke($samplerHandle) } catch { } }
    try { $sampler.Dispose() } catch { }
    try { $pool.Close(); $pool.Dispose() } catch { }
    $psAfter = Get-OrchOllamaPsRecord $Root ([string]$selected[0].name)
    $psAfterByBackend = @()
    foreach ($b in $selected) { $psAfterByBackend += [ordered]@{ name = [string]$b.name; record = (Get-OrchOllamaPsRecord $Root ([string]$b.name)) } }
    $samples = @($shared['samples'])
    $backendStats = @()
    foreach ($b in $selected) {
        $mine = @($results | Where-Object { [string]$_.backend -ieq [string]$b.name })
        $mineOk = @($mine | Where-Object { [bool]$_.ok })
        $mineRates = @($mineOk | Where-Object { $null -ne $_.tokensPerSec } | ForEach-Object { [double]$_.tokensPerSec })
        $mineMean = $null
        if ($mineRates.Count -gt 0) { $mineMean = [math]::Round(($mineRates | Measure-Object -Average).Average, 2) }
        $mineTokens = 0.0; $mineMs = 0.0
        foreach ($r in $mineOk) {
            $mineTokens += [double]$r.evalCount
            if ($null -ne $r.evalMs) { $mineMs += [double]$r.evalMs }
        }
        $mineAgg = $null
        if ($mineMs -gt 0) { $mineAgg = [math]::Round($mineTokens / ($mineMs / 1000.0), 2) }
        $backendStats += [ordered]@{
            name = [string]$b.name; weight = [double]$b.weight; requests = $mine.Count
            completed = $mineOk.Count; failed = ($mine.Count - $mineOk.Count)
            meanTokensPerSec = $mineMean; aggregateTokensPerSec = $mineAgg
        }
    }

    $completed = @($results | Where-Object { [bool]$_.ok }).Count
    $failed = $results.Count - $completed
    $latencies = @($results | Where-Object { $null -ne $_.wallMs } | ForEach-Object { [double]$_.wallMs })
    $queues = @($results | Where-Object { $null -ne $_.queueMs } | ForEach-Object { [double]$_.queueMs })
    $overheads = @($results | Where-Object { $null -ne $_.overheadMs } | ForEach-Object { [double]$_.overheadMs })
    $okResults = @($results | Where-Object { [bool]$_.ok })
    $rates = @($okResults | Where-Object { $null -ne $_.tokensPerSec } | ForEach-Object { [double]$_.tokensPerSec })
    $meanRate = $null
    if ($rates.Count -gt 0) { $meanRate = [math]::Round(($rates | Measure-Object -Average).Average, 2) }
    $totalEvalCount = 0.0; $totalEvalMs = 0.0
    foreach ($r in $okResults) {
        $totalEvalCount += [double]$r.evalCount
        if ($null -ne $r.evalMs) { $totalEvalMs += [double]$r.evalMs }
    }
    $aggregateRate = $null
    if ($totalEvalMs -gt 0) { $aggregateRate = [math]::Round($totalEvalCount / ($totalEvalMs / 1000.0), 2) }
    $maxQueue = $null
    if ($queues.Count -gt 0) { $maxQueue = [math]::Round(($queues | Measure-Object -Maximum).Maximum, 1) }
    $meanQueue = $null
    if ($queues.Count -gt 0) { $meanQueue = [math]::Round(($queues | Measure-Object -Average).Average, 1) }
    $maxOverhead = $null
    if ($overheads.Count -gt 0) { $maxOverhead = [math]::Round(($overheads | Measure-Object -Maximum).Maximum, 1) }
    $jsonInvalid = @($results | Where-Object { $_.format -eq 'json' -and $_.jsonValid -eq $false }).Count
    $gpuUtilAvailable = @($samples | Where-Object { [bool]$_.gpuUtilizationAvailable }).Count -gt 0
    $gpuMemAvailable = @($samples | Where-Object { [bool]$_.gpuMemoryAvailable }).Count -gt 0
    $gpuAdapterSummary = Get-OrchOllamaGpuAdapterSummary $samples
    $gpuError = ''
    foreach ($s in $samples) { if (-not [string]::IsNullOrWhiteSpace([string]$s.gpuError)) { $gpuError = [string]$s.gpuError; break } }
    $summary = [ordered]@{
        stamp = $stamp; model = $Model; concurrency = $Concurrency; requests = $Requests; promptSet = $PromptSet
        backend = $backendLabel; backends = @($backendStats)
        completed = $completed; failed = $failed; batchWallMs = [math]::Round($batchClock.Elapsed.TotalMilliseconds, 1)
        results = @($results)
        p50Ms = (Get-OrchOllamaPercentile $latencies 0.50); p95Ms = (Get-OrchOllamaPercentile $latencies 0.95)
        maxMs = $(if ($latencies.Count -gt 0) { [math]::Round(($latencies | Measure-Object -Maximum).Maximum, 1) } else { $null })
        meanTokensPerSec = $meanRate; aggregateTokensPerSec = $aggregateRate
        evalTokens = [long]$totalEvalCount; maxQueueMs = $maxQueue; meanQueueMs = $meanQueue
        maxOverheadMs = $maxOverhead; jsonInvalid = $jsonInvalid
        samples = [ordered]@{
            count = $samples.Count
            ramUsedGB = (Get-OrchOllamaMetric ($samples | ForEach-Object { $_.ramUsedGB }))
            ollamaWorkingSetMB = (Get-OrchOllamaMetric ($samples | ForEach-Object { $_.ollamaWorkingSetMB }))
            gpu = [ordered]@{
                available = ($gpuUtilAvailable -or $gpuMemAvailable)
                utilizationAvailable = $gpuUtilAvailable; memoryAvailable = $gpuMemAvailable
                utilizationPct = (Get-OrchOllamaMetric ($samples | ForEach-Object { $_.gpuUtilizationPct }))
                memoryBytes = (Get-OrchOllamaMetric ($samples | ForEach-Object { $_.gpuMemoryBytes }))
                adapters = @($gpuAdapterSummary.adapters)
                ollamaAdapter = [string]$gpuAdapterSummary.ollamaAdapter
                error = $gpuError
            }
        }
        psBefore = $psBefore; psAfter = $psAfter
        psBeforeByBackend = @($psBeforeByBackend); psAfterByBackend = @($psAfterByBackend)
    }
    $gpu = $summary.samples.gpu
    $ram = $summary.samples.ramUsedGB
    $ws = $summary.samples.ollamaWorkingSetMB
    $gpuText = 'gpu unavailable'
    if ($gpu.available) {
        $chosen = $null
        foreach ($a in @($gpu.adapters)) { if ([bool]$a.ollamaAdapter) { $chosen = $a; break } }
        if ($null -eq $chosen -and @($gpu.adapters).Count -gt 0) { $chosen = @($gpu.adapters)[0] }
        if ($null -ne $chosen) {
            $utilText = $(if ($null -ne $chosen.utilizationPct) { [string]$chosen.utilizationPct + '%' } else { 'unavailable' })
            $vramText = $(if ($null -ne $chosen.memoryBytes) { [math]::Round([double]$chosen.memoryBytes / 1073741824.0, 2).ToString([Globalization.CultureInfo]::InvariantCulture) + 'GB' } else { 'unavailable' })
            $gpuText = "gpu util=$utilText vram=$vramText adapter=$($chosen.luid)"
        }
    }
    $ramText = $(if ($ram.available) { 'ram=' + [string]$ram.peak + 'GB' } else { 'ram unavailable' })
    $wsText = $(if ($ws.available) { 'ollamaWS=' + [string]$ws.peak + 'MB' } else { 'ollama process unavailable' })
    $line = "ollama bench c=$Concurrency req=$Requests ok=$completed fail=$failed p50=$($summary.p50Ms)ms p95=$($summary.p95Ms)ms rate=$meanRate tok/s"
    $lines = @(
        "ollama bench $stamp backend=$backendLabel model=$Model concurrency=$Concurrency requests=$Requests promptSet=$PromptSet",
        "completed=$completed failed=$failed wall=$($summary.batchWallMs)ms p50=$($summary.p50Ms)ms p95=$($summary.p95Ms)ms max=$($summary.maxMs)ms",
        "tokens/s mean=$meanRate aggregate=$aggregateRate evalTokens=$([long]$totalEvalCount) maxQueue=$maxQueue ms maxOverhead=$maxOverhead ms jsonInvalid=$jsonInvalid",
        "$gpuText $ramText $wsText samples=$($samples.Count)",
        "api/ps before=$([bool]$psBefore.ok) after=$([bool]$psAfter.ok)"
    )
    if (-not $NoWrite -and -not [string]::IsNullOrWhiteSpace($Root)) {
        $dir = Get-OrchOllamaArtifactDir $Root
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $jsonPath = Join-Path $dir ("bench-$stamp.json")
        $textPath = Join-Path $dir ("bench-$stamp.txt")
        Write-OrchOllamaTextFile $jsonPath ((ConvertTo-Json -InputObject $summary -Depth 14) + "`n")
        Write-OrchOllamaTextFile $textPath (($lines -join "`r`n") + "`r`n")
        $lines += "json=$jsonPath"
        $lines += "txt=$textPath"
        $cache = [ordered]@{ stamp = $stamp; line = $line; model = $Model; concurrency = $Concurrency; requests = $Requests; completed = $completed; failed = $failed; backend = $backendLabel; backends = @($backendStats); json = $jsonPath }
        try { Write-OrchOllamaTextFile (Join-Path $Root 'usage\ollama-last-bench.json') ((ConvertTo-Json -InputObject $cache -Depth 4 -Compress) + "`n") } catch { }
    }
    $summary.text = ($lines -join [Environment]::NewLine)
    return [pscustomobject]$summary
}
