# OrchRouter.ps1 - task-type inference routing for the fleet (T15).
# Windows PowerShell 5.1 only. Local is text-only; an agent task can never run local.

if (-not (Test-Path function:Get-OrchUtc)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }
if (-not (Test-Path function:ConvertTo-OrchArgs)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }

function Get-OrchInferenceRoutesPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'usage') 'inference-routes.json')
}

function Get-OrchInferenceRouteDefaults {
    return [ordered]@{
        version = 1
        local = [ordered]@{ provider = 'ollama'; model = 'qwen2.5-coder:7b' }
        deepseek = [ordered]@{ model = '' }
        maxPromptChars = 12000
        maxQueueMs = 60000
        routes = [ordered]@{
            'log-read' = [ordered]@{ provider = 'local'; fallback = 'deepseek' }
            'chat-classify' = [ordered]@{ provider = 'local'; fallback = 'deepseek' }
            'handoff-draft' = [ordered]@{ provider = 'local'; fallback = 'deepseek' }
            'run-summary' = [ordered]@{ provider = 'local'; fallback = 'deepseek' }
            'chat-summary' = [ordered]@{ provider = 'local'; fallback = 'none' }
            'triage' = [ordered]@{ provider = 'local'; fallback = 'deepseek' }
            'default' = [ordered]@{ provider = 'deepseek'; fallback = '' }
        }
    }
}

function Get-OrchInferenceRouteValue {
    param($Node, [string] $Name)
    if ($null -eq $Node) { return $null }
    if ($Node -is [System.Collections.IDictionary]) {
        if ($Node.Contains($Name)) { return $Node[$Name] }
        return $null
    }
    if ($null -ne $Node.PSObject.Properties[$Name]) { return $Node.$Name }
    return $null
}

function ConvertTo-OrchInferenceProvider {
    param($Value)
    $p = ([string]$Value).Trim().ToLowerInvariant()
    if ($p -eq 'local' -or $p -eq 'ollama') { return 'ollama' }
    if ($p -eq 'deepseek') { return 'deepseek' }
    return 'deepseek'
}

function ConvertTo-OrchInferenceRouteEntry {
    param($Node, [string] $LocalModel)
    $provider = 'deepseek'
    $model = ''
    $fallback = ''
    if ($null -ne $Node) {
        if ($Node -is [string]) {
            $provider = ConvertTo-OrchInferenceProvider $Node
        } else {
            $p = Get-OrchInferenceRouteValue $Node 'provider'
            if ($null -ne $p) { $provider = ConvertTo-OrchInferenceProvider $p }
            $m = Get-OrchInferenceRouteValue $Node 'model'
            if ($null -ne $m) { $model = [string]$m }
            $f = Get-OrchInferenceRouteValue $Node 'fallback'
            if ($null -ne $f) { $fallback = ([string]$f).Trim().ToLowerInvariant() }
        }
    }
    if ($provider -eq 'ollama' -and [string]::IsNullOrWhiteSpace($model)) { $model = $LocalModel }
    return [pscustomobject]@{ provider = $provider; model = $model; fallback = $fallback }
}

function ConvertTo-OrchInferenceRouteTable {
    param($Raw, [string] $Path = '')
    $defaults = Get-OrchInferenceRouteDefaults
    $localModel = [string]$defaults.local.model
    $localNode = Get-OrchInferenceRouteValue $Raw 'local'
    $rawLocalModel = Get-OrchInferenceRouteValue $localNode 'model'
    if (-not [string]::IsNullOrWhiteSpace([string]$rawLocalModel)) { $localModel = [string]$rawLocalModel }
    $localProvider = 'ollama'
    $rawLocalProvider = Get-OrchInferenceRouteValue $localNode 'provider'
    if ($null -ne $rawLocalProvider) { $localProvider = ConvertTo-OrchInferenceProvider $rawLocalProvider }
    $deepseekNode = Get-OrchInferenceRouteValue $Raw 'deepseek'
    $deepseekModel = [string](Get-OrchInferenceRouteValue $deepseekNode 'model')
    $maxPrompt = [int]$defaults.maxPromptChars
    $maxQueue = [int]$defaults.maxQueueMs
    $rawRoutes = $null
    if ($null -ne $Raw) {
        $rawPrompt = Get-OrchInferenceRouteValue $Raw 'maxPromptChars'
        if ($null -ne $rawPrompt) {
            $v = 0
            if ([int]::TryParse([string]$rawPrompt, [ref]$v) -and $v -gt 0) { $maxPrompt = $v }
        }
        $rawQueue = Get-OrchInferenceRouteValue $Raw 'maxQueueMs'
        if ($null -ne $rawQueue) {
            $v = 0
            if ([int]::TryParse([string]$rawQueue, [ref]$v) -and $v -ge 0) { $maxQueue = $v }
        }
        $rawRoutes = Get-OrchInferenceRouteValue $Raw 'routes'
        if ($null -eq $rawRoutes) { $rawRoutes = Get-OrchInferenceRouteValue $Raw 'tasks' }
    }
    $routes = @{}
    if ($null -ne $rawRoutes) {
        if ($rawRoutes -is [System.Collections.IDictionary]) {
            foreach ($key in @($rawRoutes.Keys)) { $routes[[string]$key] = ConvertTo-OrchInferenceRouteEntry $rawRoutes[$key] $localModel }
        } else {
            foreach ($p in @($rawRoutes.PSObject.Properties)) {
                $routes[[string]$p.Name] = ConvertTo-OrchInferenceRouteEntry $p.Value $localModel
            }
        }
    } else {
        foreach ($p in @($defaults.routes.Keys)) {
            $routes[[string]$p] = ConvertTo-OrchInferenceRouteEntry $defaults.routes[$p] $localModel
        }
    }
    # A route file written by an older lab may predate a default task type. The new
    # local-only summary route must still exist, so fill any missing default key.
    foreach ($key in @($defaults.routes.Keys)) {
        if (-not $routes.ContainsKey([string]$key)) {
            $routes[[string]$key] = ConvertTo-OrchInferenceRouteEntry $defaults.routes[$key] $localModel
        }
    }
    return [pscustomobject]@{
        path = $Path; version = 1
        local = [pscustomobject]@{ provider = $localProvider; model = $localModel }
        deepseek = [pscustomobject]@{ model = $deepseekModel }
        maxPromptChars = $maxPrompt; maxQueueMs = $maxQueue; routes = $routes
    }
}

function Read-OrchInferenceRouteTable {
    param([string] $Root)
    $path = Get-OrchInferenceRoutesPath $Root
    if (-not [IO.File]::Exists($path)) {
        $defaults = Get-OrchInferenceRouteDefaults
        $dir = [IO.Path]::GetDirectoryName($path)
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $json = (ConvertTo-Json -InputObject $defaults -Depth 10) + "`n"
        [IO.File]::WriteAllText($path, $json, (New-Object Text.UTF8Encoding($false)))
        return (ConvertTo-OrchInferenceRouteTable $defaults $path)
    }
    try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { Throw-Orch 5 "router: inference-routes.json is invalid: $($_.Exception.Message)" }
    return (ConvertTo-OrchInferenceRouteTable $raw $path)
}

function Get-OrchInferenceRouteEntry {
    param($Table, [string] $TaskType)
    if ($null -eq $Table -or [string]::IsNullOrWhiteSpace($TaskType)) { return $null }
    if ($Table.routes.ContainsKey($TaskType)) { return $Table.routes[$TaskType] }
    return $null
}

function Split-OrchInferenceNeeds {
    param($Needs)
    if ($null -eq $Needs) { return @() }
    $text = (@($Needs) | ForEach-Object { [string]$_ }) -join ','
    return @($text -split '[,;\s]+' | ForEach-Object { ([string]$_).Trim().ToLowerInvariant() } | Where-Object { $_ })
}

function Test-OrchInferenceAgentNeeds {
    param($Needs)
    return (@(Split-OrchInferenceNeeds $Needs) -contains 'agent')
}

function Resolve-OrchInferenceRoute {
    param(
        [string] $TaskType,
        [string] $Needs = '',
        [int] $PromptChars = -1,
        [string] $Root = '',
        $Table = $null
    )
    if ($null -eq $Table) { $Table = Read-OrchInferenceRouteTable $Root }
    $deepseekModel = [string]$Table.deepseek.model
    $wantsAgent = Test-OrchInferenceAgentNeeds $Needs
    $entry = Get-OrchInferenceRouteEntry $Table $TaskType
    if ($null -eq $entry) {
        return [pscustomobject]@{
            provider = 'deepseek'; model = $deepseekModel
            reason = "unknown task type '$TaskType'"
        }
    }
    # A chat summary is local-only: it never becomes an agent task and never falls back.
    if ($TaskType -eq 'chat-summary' -and [string]$entry.provider -eq 'ollama') {
        return [pscustomobject]@{
            provider = 'ollama'; model = [string]$entry.model
            reason = "task type 'chat-summary' routes to local ollama (no fallback)"
        }
    }
    if ($wantsAgent) {
        if ([string]$entry.provider -eq 'ollama') {
            return [pscustomobject]@{
                provider = 'deepseek'; model = $deepseekModel
                reason = "task type '$TaskType' needs an agent; local cannot take an agent task"
            }
        }
        return [pscustomobject]@{
            provider = 'deepseek'; model = $deepseekModel
            reason = "task type '$TaskType' needs an agent"
        }
    }
    if ([string]$entry.provider -ne 'ollama') {
        return [pscustomobject]@{
            provider = 'deepseek'; model = $(if ([string]::IsNullOrWhiteSpace([string]$entry.model)) { $deepseekModel } else { [string]$entry.model })
            reason = "task type '$TaskType' routes to deepseek"
        }
    }
    if ($PromptChars -ge 0 -and $PromptChars -gt [int]$Table.maxPromptChars) {
        return [pscustomobject]@{
            provider = 'deepseek'; model = $deepseekModel
            reason = "prompt $PromptChars chars exceeds maxPromptChars $($Table.maxPromptChars)"
        }
    }
    return [pscustomobject]@{
        provider = 'ollama'; model = [string]$entry.model
        reason = "task type '$TaskType' routes to local ollama"
    }
}

function Test-OrchInferenceTextOnly {
    param($Table, [string] $TaskType, $Needs = @())
    if (Test-OrchInferenceAgentNeeds $Needs) { return $false }
    $entry = Get-OrchInferenceRouteEntry $Table $TaskType
    if ($null -eq $entry) { return $false }
    return ([string]$entry.provider -eq 'ollama')
}

function Test-OrchInferenceFallbackAllowed {
    param([string] $Root, [string] $TaskType, $Needs = @())
    if ([string]::IsNullOrWhiteSpace($TaskType)) { return $false }
    try { $table = Read-OrchInferenceRouteTable $Root } catch { return $false }
    if (-not (Test-OrchInferenceTextOnly $table $TaskType $Needs)) { return $false }
    $entry = Get-OrchInferenceRouteEntry $table $TaskType
    return ([string]$entry.fallback -eq 'deepseek')
}

function Format-OrchInferenceRouteTableText {
    param($Table)
    $lines = @("inference routes $($Table.path)")
    $lines += "local: provider=$($Table.local.provider) model=$($Table.local.model) maxPromptChars=$($Table.maxPromptChars) maxQueueMs=$($Table.maxQueueMs)"
    foreach ($name in @($Table.routes.Keys | Sort-Object)) {
        $entry = $Table.routes[$name]
        $fallback = [string]$entry.fallback
        if ([string]::IsNullOrWhiteSpace($fallback)) { $fallback = '-' }
        $lines += "  $name -> $($entry.provider) model=$($entry.model) fallback=$fallback"
    }
    return $lines
}

function Invoke-OrchRouteCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    switch ($Verb) {
        'show' {
            $table = Read-OrchInferenceRouteTable $Root
            return (New-OrchOutput (Format-OrchInferenceRouteTableText $table) $table)
        }
        'test' {
            $taskType = Require-OrchValue (Get-OrchOpt $parsed 'tasktype') '-TaskType'
            $needs = Get-OrchOpt $parsed 'needs'
            $chars = -1
            $rawChars = Get-OrchOpt $parsed 'promptchars'
            if (-not [string]::IsNullOrWhiteSpace($rawChars) -and -not [int]::TryParse($rawChars, [ref]$chars)) {
                Throw-Orch 3 'route: -PromptChars must be an integer'
            }
            $decision = Resolve-OrchInferenceRoute -TaskType $taskType -Needs ([string]$needs) -PromptChars $chars -Root $Root
            $text = "provider=$($decision.provider) model=$($decision.model) reason=$($decision.reason)"
            return (New-OrchOutput $text $decision)
        }
        default { Throw-Orch 3 "usage: unknown route verb '$Verb'" }
    }
}
