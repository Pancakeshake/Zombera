# OrchOllamaCommands.ps1 - `orch ollama status|ask|bench`. Windows PowerShell 5.1 only.
# The command layer never builds a URL; all traffic goes through OrchOllama.ps1.

if (-not (Test-Path function:Get-OrchOllamaStatus)) { . (Join-Path $PSScriptRoot 'OrchOllama.ps1') }

function Format-OrchOllamaNumber {
    param($Value, [int] $Digits = 1)
    if ($null -eq $Value) { return '-' }
    try {
        $fmt = '0'
        if ($Digits -gt 0) { $fmt = '0.' + ('0' * $Digits) }
        return ([double]$Value).ToString($fmt, [Globalization.CultureInfo]::InvariantCulture)
    } catch { return '-' }
}

function Format-OrchOllamaStatusText {
    param($Status)
    $lines = @()
    $backends = @()
    if ($null -ne $Status.PSObject.Properties['backends']) { $backends = @($Status.backends) }
    $backendLines = @()
    foreach ($b in $backends) {
        $state = $(if ([bool]$b.ok) { 'up' } else { 'down' })
        $rate = '-'
        if ($null -ne $b.tokensPerSec) { $rate = (Format-OrchOllamaNumber $b.tokensPerSec 2) + ' tok/s' }
        $line = "  $($b.name) $state slots=$([int]$b.busy)/$([int]$b.slots) tok/s=$rate gpu=$($b.gpu)"
        if (-not [bool]$b.ok -and -not [string]::IsNullOrWhiteSpace([string]$b.error)) { $line += " error=$($b.error)" }
        $backendLines += $line
    }
    if (-not $Status.ok) {
        $err = [string]$Status.error
        if ([string]::IsNullOrWhiteSpace($err)) { $err = 'not reachable' }
        $lines += "ollama down error=$err checked=$($Status.checkedUtc)"
        $lines += "backends=$($backends.Count)"
        $lines += $backendLines
        return $lines
    }
    $lines += "ollama ok version=$($Status.version) checked=$($Status.checkedUtc)"
    $lines += "backends=$($backends.Count)"
    $lines += $backendLines
    $models = @($Status.models)
    $lines += "models=$($models.Count)"
    foreach ($m in $models) { $lines += "  $($m.name) size=$($m.sizeGB)GB family=$($m.family) params=$($m.parameterSize) quant=$($m.quantization)" }
    $loaded = @($Status.loaded)
    $lines += "loaded=$($loaded.Count)"
    foreach ($m in $loaded) { $lines += "  $($m.name) vram=$($m.vramGB)GB size=$($m.size) expires=$($m.expiresAt)" }
    return $lines
}

function Format-OrchOllamaTimingLine {
    param($Timings)
    if ($null -eq $Timings) { return 'timings unavailable' }
    return ("timings total={0}ms load={1}ms prompt={2}ms eval={3}ms promptTokens={4} evalTokens={5} evalTokensPerSec={6}" -f
        (Format-OrchOllamaNumber $Timings.totalMs 0), (Format-OrchOllamaNumber $Timings.loadMs 0),
        (Format-OrchOllamaNumber $Timings.promptEvalMs 0), (Format-OrchOllamaNumber $Timings.evalMs 0),
        $Timings.promptEvalCount, $Timings.evalCount, (Format-OrchOllamaNumber $Timings.evalTokensPerSec 2))
}

function Invoke-OrchOllamaStatusCommand {
    param([string] $Root, [string] $Backend = '')
    $status = Get-OrchOllamaStatus -Root $Root -Backend $Backend
    return (New-OrchOutput (Format-OrchOllamaStatusText $status) $status)
}

function Invoke-OrchOllamaAskCommand {
    param($Parsed, [string] $Root)
    $model = Require-OrchValue (Get-OrchOpt $Parsed 'model') '-Model'
    $prompt = Require-OrchValue (Get-OrchOpt $Parsed 'prompt') '-Prompt'
    $format = ''
    if ((Get-OrchOpt $Parsed 'format') -eq 'json' -or $Parsed.Options.ContainsKey('jsonformat')) { $format = 'json' }
    $result = Invoke-OrchOllamaChat -Model $model -Messages @(@{ role = 'user'; content = $prompt }) -Format $format -Root $Root
    if (-not $result.ok) { Throw-Orch 2 ("ollama: " + [string]$result.error) }
    $data = [ordered]@{ ok = $true; model = $result.model; reply = $result.reply; timings = $result.timings }
    $text = @($result.reply, (Format-OrchOllamaTimingLine $result.timings))
    return (New-OrchOutput $text $data)
}

function Invoke-OrchOllamaBenchCommand {
    param($Parsed, [string] $Root)
    if (-not (Test-Path function:Invoke-OrchOllamaBench)) { . (Join-Path $PSScriptRoot 'OrchOllamaBench.ps1') }
    $model = Require-OrchValue (Get-OrchOpt $Parsed 'model') '-Model'
    $concurrency = 1
    $raw = Get-OrchOpt $Parsed 'concurrency'
    if ([string]::IsNullOrWhiteSpace($raw) -or -not [int]::TryParse($raw, [ref]$concurrency) -or $concurrency -lt 1) {
        Throw-Orch 3 'ollama: -Concurrency must be a positive integer'
    }
    $requests = 0
    $rawRequests = Get-OrchOpt $Parsed 'requests'
    if (-not [string]::IsNullOrWhiteSpace($rawRequests)) {
        if (-not [int]::TryParse($rawRequests, [ref]$requests) -or $requests -lt 1) { Throw-Orch 3 'ollama: -Requests must be a positive integer' }
    }
    $promptSet = Get-OrchOpt $Parsed 'promptset'
    if ([string]::IsNullOrWhiteSpace($promptSet)) { $promptSet = 'default' }
    $timeout = 300
    $rawTimeout = Get-OrchOpt $Parsed 'timeoutsec'
    if (-not [string]::IsNullOrWhiteSpace($rawTimeout)) {
        if (-not [int]::TryParse($rawTimeout, [ref]$timeout) -or $timeout -lt 1) { Throw-Orch 3 'ollama: -TimeoutSec must be a positive integer' }
    }
    $backend = [string](Get-OrchOpt $Parsed 'backend')
    if ([string]::IsNullOrWhiteSpace($backend)) { $backend = 'all' }
    $bench = Invoke-OrchOllamaBench -Model $model -Concurrency $concurrency -Requests $requests -PromptSet $promptSet -Root $Root -TimeoutSec $timeout -Backend $backend
    return (New-OrchOutput ([string]$bench.text) $bench)
}

function Invoke-OrchOllamaCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'status' { return (Invoke-OrchOllamaStatusCommand $Root ([string](Get-OrchOpt $parsed 'backend'))) }
        'ask' { return (Invoke-OrchOllamaAskCommand $parsed $Root) }
        'bench' { return (Invoke-OrchOllamaBenchCommand $parsed $Root) }
        default { Throw-Orch 3 "usage: unknown ollama verb '$Verb'" }
    }
}
