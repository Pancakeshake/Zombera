# OrchComputeTile.ps1 - the Compute tile: fleet worker states and local inference (T15).
# Windows PowerShell 5.1 only. It reads cached Ollama status and never calls the server.

if (-not (Test-Path function:Read-OrchFleetState)) { . (Join-Path $PSScriptRoot 'OrchFleetStore.ps1') }
if (-not (Test-Path function:Get-OrchUsagePricesPath)) { . (Join-Path $PSScriptRoot 'OrchUsageRead.ps1') }
if (-not (Test-Path function:Read-OrchUsagePrices)) { . (Join-Path $PSScriptRoot 'OrchUsagePrices.ps1') }

function ConvertTo-OrchComputeHtmlText {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Get-OrchComputeOllamaCache {
    param([string] $Root)
    $result = [ordered]@{
        available = $false; ok = $false; state = 'unknown'; error = ''
        loadedModel = ''; vramGB = $null; checkedUtc = ''; benchLine = ''; backends = @()
    }
    try {
        $statusPath = Join-Path $Root 'usage\ollama-status.json'
        if ([IO.File]::Exists($statusPath)) {
            $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statusPath)) -ErrorAction Stop
            $result.available = $true
            $result.ok = [bool]$raw.ok
            $result.state = $(if ($raw.ok) { 'up' } else { 'down' })
            $result.error = [string]$raw.error
            $result.checkedUtc = [string]$raw.checkedUtc
            $result.loadedModel = [string]$raw.loadedModel
            if ($null -ne $raw.PSObject.Properties['backends']) { $result.backends = @($raw.backends) }
            if ([string]::IsNullOrWhiteSpace($result.loadedModel) -and $null -ne $raw.PSObject.Properties['loaded']) {
                $loaded = @($raw.loaded)
                if ($loaded.Count -gt 0) { $result.loadedModel = [string]$loaded[0].name }
            }
            if ([string]::IsNullOrWhiteSpace($result.loadedModel) -and $result.ok -and $null -ne $raw.PSObject.Properties['models']) {
                $ms = @($raw.models)
                if ($ms.Count -gt 0) { $result.loadedModel = 'idle · ' + [string]$ms[0].name + ' ready' }
            }
            if ($null -ne $raw.PSObject.Properties['loaded']) {
                $loaded = @($raw.loaded)
                if ($loaded.Count -gt 0 -and $null -ne $loaded[0].PSObject.Properties['vramGB']) {
                    $result.vramGB = [math]::Round([double]$loaded[0].vramGB, 2)
                }
            }
        }
        $benchPath = Join-Path $Root 'usage\ollama-last-bench.json'
        if ([IO.File]::Exists($benchPath)) {
            $bench = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($benchPath)) -ErrorAction Stop
            $result.benchLine = [string]$bench.line
        }
    } catch { }
    return [pscustomobject]$result
}

function Get-OrchComputeTileData {
    param([string] $Root)
    $jobs = @()
    $fleetState = $null
    try { $fleetState = Read-OrchFleetState $Root; $jobs = @(Get-OrchFleetJobs $fleetState) } catch { $jobs = @() }
    $workers = [ordered]@{
        queued = 0; runningLocal = 0; runningDeepseek = 0; done = 0; failed = 0; fellBack = 0
        'running-local' = 0; 'running-deepseek' = 0; 'fell-back' = 0
    }
    $localJobs = @()
    foreach ($job in $jobs) {
        $kind = [string]$job.kind
        if ([string]::IsNullOrWhiteSpace($kind)) { $kind = 'deepseek' }
        if ($kind -eq 'ollama') { $localJobs += $job }
        if (-not [string]::IsNullOrWhiteSpace([string]$job.fallbackTo)) {
            $workers.fellBack++
            $workers['fell-back']++
            continue
        }
        $state = [string]$job.state
        if ($state -eq 'queued' -or $state -eq 'starting') { $workers.queued++; continue }
        if ($state -eq 'running') {
            if ($kind -eq 'ollama') { $workers.runningLocal++; $workers['running-local']++ }
            else { $workers.runningDeepseek++; $workers['running-deepseek']++ }
            continue
        }
        if ($state -eq 'finished') {
            if ([string]$job.result -eq 'pass') { $workers.done++ } else { $workers.failed++ }
        }
    }
    $finishedLocal = @($localJobs | Where-Object { [string]$_.state -eq 'finished' } |
        Sort-Object @{ Expression = { [string]$_.finishedUtc }; Descending = $true })
    $last20 = @($finishedLocal | Select-Object -First 20)
    $queues = @($last20 | Where-Object { $null -ne $_.queueMs } | ForEach-Object { [double]$_.queueMs })
    $rates = @($last20 | Where-Object { $null -ne $_.evalTokensPerSec } | ForEach-Object { [double]$_.evalTokensPerSec })
    $meanWait = $null; $meanRate = $null
    if ($queues.Count -gt 0) { $meanWait = [math]::Round(($queues | Measure-Object -Average).Average, 1) }
    if ($rates.Count -gt 0) { $meanRate = [math]::Round(($rates | Measure-Object -Average).Average, 2) }
    $promptTokens = [long]0; $evalTokens = [long]0
    foreach ($job in $localJobs) {
        if ($null -ne $job.promptTokens) { $promptTokens += [long]$job.promptTokens }
        if ($null -ne $job.evalTokens) { $evalTokens += [long]$job.evalTokens }
    }
    $prices = $null
    try { $prices = Read-OrchUsagePrices $Root } catch { $prices = $null }
    $cost = [ordered]@{
        known = $false; text = 'price unknown'; usd = $null
        promptTokens = $promptTokens; evalTokens = $evalTokens
    }
    if ($null -ne $prices -and $null -ne $prices.deepseek) {
        $p = $prices.deepseek
        $usd = ([double]$promptTokens * [double]$p.input + [double]$evalTokens * [double]$p.output) / 1000000.0
        $cost.known = $true
        $cost.usd = [math]::Round($usd, 4)
        $cost.text = '$' + $usd.ToString('0.0000', [Globalization.CultureInfo]::InvariantCulture)
    }
    $cache = Get-OrchComputeOllamaCache $Root
    $waitText = $(if ($null -ne $meanWait) { [string]$meanWait + ' ms' } else { 'no local jobs' })
    $rateText = $(if ($null -ne $meanRate) { [string]$meanRate + ' tok/s' } else { 'no local jobs' })
    $vramText = $(if ($null -ne $cache.vramGB) { [string]$cache.vramGB + ' GB' } else { '-' })
    $modelText = [string]$cache.loadedModel
    if ([string]::IsNullOrWhiteSpace($modelText)) { $modelText = 'none loaded' }
    $benchText = [string]$cache.benchLine
    if ([string]::IsNullOrWhiteSpace($benchText)) { $benchText = 'no bench yet' }
    $cached = @{}
    foreach ($b in @($cache.backends)) { $cached[([string]$b.name).ToLowerInvariant()] = $b }
    $loads = @()
    try { $loads = @(Get-OrchOllamaBackendLoad -Root $Root -State $fleetState) } catch { $loads = @() }
    $backends = @()
    foreach ($l in $loads) {
        $hit = $cached[([string]$l.name).ToLowerInvariant()]
        $up = $false
        if ($null -ne $hit) { $up = [bool]$hit.ok }
        $backends += [ordered]@{
            name = [string]$l.name; state = $(if ($up) { 'up' } else { 'down' }); ok = $up
            busy = [int]$l.busy; slots = [int]$l.slots; free = [int]$l.free
            tokensPerSec = $l.tokensPerSec; gpu = [string]$l.gpu
            pauseDuringEditorSlot = [bool]$l.pauseDuringEditorSlot; paused = [bool]$l.paused
        }
    }
    if ($backends.Count -eq 0) {
        foreach ($b in @($cache.backends)) {
            $backends += [ordered]@{
                name = [string]$b.name; state = $(if ([bool]$b.ok) { 'up' } else { 'down' }); ok = [bool]$b.ok
                busy = [int]$b.busy; slots = [int]$b.slots; free = 0
                tokensPerSec = $b.tokensPerSec; gpu = [string]$b.gpu
                pauseDuringEditorSlot = [bool]$b.pauseDuringEditorSlot; paused = $false
            }
        }
    }
    return [ordered]@{
        available = $true; jobs = $jobs.Count; workers = $workers; backends = @($backends)
        local = [ordered]@{
            state = [string]$cache.state; ok = [bool]$cache.ok; error = [string]$cache.error
            model = $modelText; vramGB = $cache.vramGB; vramText = $vramText
            benchLine = $benchText; checkedUtc = [string]$cache.checkedUtc
            meanWaitMs = $meanWait; meanTokensPerSec = $meanRate
            waitText = $waitText; tokensText = $rateText; localJobs = $localJobs.Count
        }
        cost = $cost
    }
}

function Get-OrchComputeTileHtml {
    param($Data)
    if ($null -eq $Data) { $Data = Get-OrchComputeTileData '' }
    $w = $Data.workers
    $l = $Data.local
    $state = [string]$l.state
    if ([string]::IsNullOrWhiteSpace($state)) { $state = 'unknown' }
    $costText = [string]$Data.cost.text
    $html = '<section class="card" id="compute-card"><div class="card-head"><span>Compute</span><span>fleet + local inference</span></div>'
    $html += '<div class="fleet-counts">'
    $html += '<div class="fleet-count"><span>queued</span><b id="compute-queued">' + [string][int]$w.queued + '</b></div>'
    $html += '<div class="fleet-count"><span>local</span><b id="compute-running-local">' + [string][int]$w.runningLocal + '</b></div>'
    $html += '<div class="fleet-count"><span>deepseek</span><b id="compute-running-deepseek">' + [string][int]$w.runningDeepseek + '</b></div>'
    $html += '<div class="fleet-count"><span>done</span><b id="compute-done">' + [string][int]$w.done + '</b></div>'
    $html += '<div class="fleet-count"><span>failed</span><b id="compute-failed">' + [string][int]$w.failed + '</b></div>'
    $html += '<div class="fleet-count"><span>fell back</span><b id="compute-fell-back">' + [string][int]$w.fellBack + '</b></div>'
    $html += '</div>'
    $html += '<div class="res-row"><span class="k">local server</span><b id="compute-ollama">' + (ConvertTo-OrchComputeHtmlText $state) + '</b></div>'
    $backendList = @()
    if ($Data -is [System.Collections.IDictionary]) {
        if ($Data.Contains('backends')) { $backendList = @($Data['backends']) }
    } elseif ($null -ne $Data.PSObject.Properties['backends']) { $backendList = @($Data.backends) }
    $html += '<div class="res-row"><span class="k">backends</span><b id="compute-backends">' + [string]$backendList.Count + '</b></div>'
    foreach ($b in $backendList) {
        $bId = [regex]::Replace([string]$b.name, '[^A-Za-z0-9_-]', '-')
        $bRate = $(if ($null -ne $b.tokensPerSec) { [string]$b.tokensPerSec + ' tok/s' } else { 'no local jobs' })
        $bLine = "$($b.state) · slots $([int]$b.busy)/$([int]$b.slots) · $bRate"
        if ([bool]$b.paused) { $bLine += ' · paused for editor' }
        $html += '<div class="res-row" id="compute-backend-' + $bId + '"><span class="k">' + (ConvertTo-OrchComputeHtmlText $b.name) + '</span><b>' + (ConvertTo-OrchComputeHtmlText $bLine) + '</b></div>'
    }
    $html += '<div class="res-row"><span class="k">loaded model</span><b id="compute-model">' + (ConvertTo-OrchComputeHtmlText $l.model) + '</b></div>'
    $html += '<div class="res-row"><span class="k">VRAM</span><b id="compute-vram">' + (ConvertTo-OrchComputeHtmlText $l.vramText) + '</b></div>'
    $html += '<div class="res-row"><span class="k">mean wait / rate</span><b id="compute-wait">' + (ConvertTo-OrchComputeHtmlText $l.waitText) + '</b> · <b id="compute-tps">' + (ConvertTo-OrchComputeHtmlText $l.tokensText) + '</b></div>'
    $html += '<div class="res-row"><span class="k">cloud cost saved</span><b id="compute-cost">' + (ConvertTo-OrchComputeHtmlText $costText) + '</b></div>'
    $html += '<div class="res-row"><span class="k">last bench</span><b id="compute-bench">' + (ConvertTo-OrchComputeHtmlText $l.benchLine) + '</b></div>'
    $html += '<p class="note">Local is text-only; an agent task always goes to DeepSeek. Cost saved uses the DeepSeek price per token over prompt+eval tokens from local jobs.</p></section>'
    return $html
}
