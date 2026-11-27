# OrchOllamaConfig.ps1 - local Ollama backends: defaults, migration, validation and slot load.
# Windows PowerShell 5.1 only. No network here: it only reads and writes usage\ollama-config.json.
# OrchOllama.ps1 owns the one default-URL literal and sets OrchOllamaDefaultBaseUrl.

function Get-OrchOllamaDefaultBaseUrl {
    $value = [string]$script:OrchOllamaDefaultBaseUrl
    if ([string]::IsNullOrWhiteSpace($value)) {
        throw 'ollama: default baseUrl is not initialized (load OrchOllama.ps1 first)'
    }
    return $value
}

function Get-OrchOllamaConfigPath {
    param([string] $Root)
    return (Join-Path $Root 'usage\ollama-config.json')
}

function Get-OrchOllamaConfigValue {
    param($Node, [string] $Name)
    if ($null -eq $Node) { return $null }
    if ($Node -is [System.Collections.IDictionary]) {
        if ($Node.Contains($Name)) { return $Node[$Name] }
        return $null
    }
    if ($null -ne $Node.PSObject.Properties[$Name]) { return $Node.$Name }
    return $null
}

function Get-OrchOllamaDefaultBackends {
    return @([pscustomobject][ordered]@{
        name = 'rx6600'; baseUrl = (Get-OrchOllamaDefaultBaseUrl)
        slots = 4; weight = 1; gpu = 'RX 6600'; pauseDuringEditorSlot = $false
    })
}

# Every backend URL is local and uses the literal 127.0.0.1: localhost costs ~2 s per
# request on this machine, so it is rewritten with a warning instead of being accepted.
function Assert-OrchOllamaLocalBaseUrl {
    param([string] $Value, [string] $Name)
    $text = ([string]$Value).Trim()
    if ([string]::IsNullOrWhiteSpace($text)) { throw "ollama: backend '$Name' has no baseUrl" }
    $rewritten = $false
    if ($text -match '(?i)://localhost(?=[:/]|$)') {
        $text = $text -replace '(?i)://localhost(?=[:/]|$)', '://127.0.0.1'
        $rewritten = $true
        [Console]::Error.WriteLine("warning: ollama: backend '$Name' baseUrl used localhost; rewritten to 127.0.0.1 (localhost costs about 2 s per lookup on this machine)")
    }
    $uri = $null
    if (-not [Uri]::TryCreate($text, [UriKind]::Absolute, [ref]$uri)) {
        throw "ollama: backend '$Name' baseUrl is not an absolute URL: $Value"
    }
    if (@('http', 'https') -notcontains $uri.Scheme.ToLowerInvariant()) {
        throw "ollama: backend '$Name' baseUrl must be http or https: $Value"
    }
    if ($uri.Host.TrimEnd('.').ToLowerInvariant() -ne '127.0.0.1') {
        throw "ollama: refusing backend '$Name' non-local baseUrl '$Value' (every baseUrl must be 127.0.0.1)"
    }
    return [pscustomobject]@{ Url = $text.TrimEnd('/'); Rewritten = $rewritten }
}

function ConvertTo-OrchOllamaBackend {
    param($Node, [int] $Index)
    $name = [string](Get-OrchOllamaConfigValue $Node 'name')
    if ([string]::IsNullOrWhiteSpace($name)) { $name = "backend-$($Index + 1)" }
    $base = [string](Get-OrchOllamaConfigValue $Node 'baseUrl')
    $local = Assert-OrchOllamaLocalBaseUrl $base $name
    $slots = 1
    $rawSlots = Get-OrchOllamaConfigValue $Node 'slots'
    if ($null -ne $rawSlots) {
        $v = 0
        if (-not [int]::TryParse([string]$rawSlots, [ref]$v) -or $v -lt 1) {
            throw "ollama: backend '$name' slots must be a positive integer: $rawSlots"
        }
        $slots = $v
    }
    $weight = 1.0
    $rawWeight = Get-OrchOllamaConfigValue $Node 'weight'
    if ($null -ne $rawWeight) {
        $w = 0.0
        if (-not [double]::TryParse([string]$rawWeight, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref]$w) -or $w -le 0) {
            throw "ollama: backend '$name' weight must be a positive number: $rawWeight"
        }
        $weight = $w
    }
    $gpu = [string](Get-OrchOllamaConfigValue $Node 'gpu')
    $pause = [bool](Get-OrchOllamaConfigValue $Node 'pauseDuringEditorSlot')
    return [pscustomobject][ordered]@{
        name = $name; baseUrl = [string]$local.Url; slots = $slots; weight = $weight
        gpu = $gpu; pauseDuringEditorSlot = $pause; rewritten = [bool]$local.Rewritten
    }
}

function Write-OrchOllamaConfigFile {
    param([string] $Root, $Raw)
    $path = Get-OrchOllamaConfigPath $Root
    $dir = [IO.Path]::GetDirectoryName($path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($path, ((ConvertTo-Json -InputObject $Raw -Depth 12) + "`n"), (New-Object Text.UTF8Encoding($false)))
}

function Read-OrchOllamaConfig {
    param([string] $Root)
    $path = Get-OrchOllamaConfigPath $Root
    $raw = $null
    $dirty = $false
    if ([IO.File]::Exists($path)) {
        try { $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
        catch { throw "ollama: config is invalid: $($_.Exception.Message)" }
    } else {
        $raw = [pscustomobject]@{}
        $dirty = $true
    }
    if ($null -eq $raw) { $raw = [pscustomobject]@{}; $dirty = $true }
    $entries = @()
    $rawBackends = Get-OrchOllamaConfigValue $raw 'backends'
    if ($null -ne $rawBackends) { $entries = @($rawBackends) }
    if ($entries.Count -eq 0) {
        $base = [string](Get-OrchOllamaConfigValue $raw 'baseUrl')
        if ([string]::IsNullOrWhiteSpace($base)) { $base = (Get-OrchOllamaDefaultBaseUrl) }
        $local = Assert-OrchOllamaLocalBaseUrl $base 'rx6600'
        $backend = [pscustomobject][ordered]@{
            name = 'rx6600'; baseUrl = [string]$local.Url; slots = 4; weight = 1
            gpu = 'RX 6600'; pauseDuringEditorSlot = $false
        }
        $entries = @($backend)
        try { $raw | Add-Member -NotePropertyName baseUrl -NotePropertyValue ([string]$local.Url) -Force } catch { }
        $dirty = $true
    } else {
        # The 6800 XT is Unity's GPU: refuse the whole config before any other check.
        foreach ($node in @($entries)) {
            $gpu = [string](Get-OrchOllamaConfigValue $node 'gpu')
            if ($gpu -match '(?i)6800') {
                $name = [string](Get-OrchOllamaConfigValue $node 'name')
                if ([string]::IsNullOrWhiteSpace($name)) { $name = 'backend' }
                throw "ollama: refusing backend '$name': gpu '$gpu' is the RX 6800 XT, which is Unity's GPU and must never load a model"
            }
        }
        $normalized = @()
        for ($i = 0; $i -lt $entries.Count; $i++) {
            $b = ConvertTo-OrchOllamaBackend $entries[$i] $i
            if ([bool]$b.rewritten) { $dirty = $true }
            $normalized += [pscustomobject][ordered]@{
                name = [string]$b.name; baseUrl = [string]$b.baseUrl; slots = [int]$b.slots
                weight = [double]$b.weight; gpu = [string]$b.gpu
                pauseDuringEditorSlot = [bool]$b.pauseDuringEditorSlot
            }
        }
        $entries = @($normalized)
    }
    $names = @{}
    foreach ($b in $entries) {
        $key = ([string]$b.name).ToLowerInvariant()
        if ($names.ContainsKey($key)) { throw "ollama: duplicate backend name '$($b.name)'" }
        $names[$key] = $true
    }
    if ($dirty) {
        try { $raw | Add-Member -NotePropertyName backends -NotePropertyValue @($entries) -Force } catch { }
        Write-OrchOllamaConfigFile $Root $raw
    }
    return [pscustomobject]@{ path = $path; raw = $raw; backends = @($entries) }
}

function Get-OrchOllamaBackends {
    param([string] $Root)
    $config = Read-OrchOllamaConfig $Root
    return @($config.backends)
}

function Get-OrchOllamaBackend {
    param([string] $Root, [string] $Name)
    $backends = @(Get-OrchOllamaBackends $Root)
    foreach ($b in $backends) {
        if ([string]$b.name -ieq [string]$Name) { return $b }
    }
    throw "ollama: unknown backend '$Name' (configured: $(@($backends | ForEach-Object { $_.name }) -join ', '))"
}

function Get-OrchOllamaBaseUrl {
    param([string] $Root, [string] $Backend = '')
    if (-not [string]::IsNullOrWhiteSpace($Backend)) {
        return [string]((Get-OrchOllamaBackend -Root $Root -Name $Backend).baseUrl)
    }
    $backends = @(Get-OrchOllamaBackends $Root)
    if ($backends.Count -eq 0) { throw 'ollama: no backends are configured' }
    return [string]$backends[0].baseUrl
}

function Read-OrchOllamaFleetStateFile {
    param([string] $Root)
    $path = Join-Path (Join-Path $Root 'fleet') 'state.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop) }
    catch { return $null }
}

# Slots busy/total and tok/s over the last 20 finished local jobs, per backend.
# A job from before T15b has no backend, so it belongs to the first backend.
function Get-OrchOllamaBackendLoad {
    param([string] $Root, $State = $null, [bool] $EditorHeld = $false)
    $backends = @(Get-OrchOllamaBackends $Root)
    if ($backends.Count -eq 0) { return @() }
    if ($null -eq $State) { $State = Read-OrchOllamaFleetStateFile $Root }
    $jobs = @()
    if ($null -ne $State -and $null -ne $State.PSObject.Properties['jobs']) { $jobs = @($State.jobs) }
    $first = [string]$backends[0].name
    $busy = @{}
    $finished = @{}
    foreach ($b in $backends) { $busy[([string]$b.name).ToLowerInvariant()] = 0; $finished[([string]$b.name).ToLowerInvariant()] = @() }
    foreach ($job in $jobs) {
        if ([string]$job.kind -ne 'ollama') { continue }
        $name = [string]$job.backend
        if ([string]::IsNullOrWhiteSpace($name)) { $name = $first }
        $key = $name.ToLowerInvariant()
        if (-not $busy.ContainsKey($key)) { continue }
        $state = [string]$job.state
        if ($state -eq 'starting' -or $state -eq 'running') { $busy[$key] = [int]$busy[$key] + 1 }
        elseif ($state -eq 'finished') { $finished[$key] = @($finished[$key]) + $job }
    }
    $loads = @()
    foreach ($b in $backends) {
        $key = ([string]$b.name).ToLowerInvariant()
        $slots = [int]$b.slots
        $used = [int]$busy[$key]
        $free = $slots - $used
        if ($free -lt 0) { $free = 0 }
        $recent = @($finished[$key] | Sort-Object @{ Expression = { [string]$_.finishedUtc }; Descending = $true } |
            Select-Object -First 20)
        $rates = @($recent | Where-Object { $null -ne $_.evalTokensPerSec } | ForEach-Object { [double]$_.evalTokensPerSec })
        $rate = $null
        if ($rates.Count -gt 0) { $rate = [math]::Round(($rates | Measure-Object -Average).Average, 2) }
        $paused = ([bool]$b.pauseDuringEditorSlot -and $EditorHeld)
        $loads += [pscustomobject][ordered]@{
            name = [string]$b.name; baseUrl = [string]$b.baseUrl; gpu = [string]$b.gpu
            slots = $slots; weight = [double]$b.weight; busy = $used; free = $free
            pauseDuringEditorSlot = [bool]$b.pauseDuringEditorSlot; paused = $paused
            tokensPerSec = $rate; localJobs = @($finished[$key]).Count
        }
    }
    return @($loads)
}

# The local route picks the backend with free slots that has the most weight x free slots.
function Select-OrchOllamaBackend {
    param($Backends)
    $best = $null
    $bestScore = -1.0
    foreach ($b in @($Backends)) {
        if ($null -eq $b) { continue }
        if ([bool]$b.paused) { continue }
        if ([int]$b.free -le 0) { continue }
        $score = [double]$b.weight * [int]$b.free
        if ($score -gt $bestScore) { $best = $b; $bestScore = $score }
        elseif ($score -eq $bestScore -and $null -ne $best -and [string]$b.name -lt [string]$best.name) { $best = $b }
    }
    return $best
}
