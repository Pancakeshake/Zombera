# OrchOllama.ps1 - the single local Ollama seam, status and chat. Windows PowerShell 5.1 only.
# The only network endpoint this code may call is the local Ollama server, and the default
# URL literal lives only in this file. Every caller (CLI, bench, fleet worker) goes
# through Invoke-OrchOllamaRequest.

$script:OrchOllamaDefaultBaseUrl = 'http://127.0.0.1:11434'
if (-not (Test-Path function:Get-OrchOllamaBackends)) {
    . (Join-Path $PSScriptRoot 'OrchOllamaConfig.ps1')
}
if (-not (Test-Path function:Assert-OrchTestProviderExecutor)) {
    . (Join-Path $PSScriptRoot 'OrchTestProviderGuard.ps1')
}

# One HTTP call. Network failures come back as ok:false; only an unsafe base URL throws.
function Invoke-OrchOllamaRequest {
    param([string] $Method = 'GET', [string] $Path = '/api/version', $Body = $null,
        [int] $TimeoutSec = 120, [string] $Root = '', [string] $Backend = '', [string] $BaseUrl = '')
    # T18: an explicit loopback URL keeps read-only callers (dispatch suggest) from
    # creating usage\ollama-config.json just to find the one default backend.
    $base = $BaseUrl
    if ([string]::IsNullOrWhiteSpace($base)) { $base = Get-OrchOllamaBaseUrl -Root $Root -Backend $Backend }
    $uri = $base + '/' + ([string]$Path).TrimStart('/')
    $req = $null
    try {
        $req = [Net.HttpWebRequest]::Create($uri)
        $req.Method = ([string]$Method).ToUpperInvariant()
        $req.Accept = 'application/json'
        $req.ContentType = 'application/json'
        $req.Timeout = [Math]::Max(1000, $TimeoutSec * 1000)
        $req.ReadWriteTimeout = [Math]::Max(1000, $TimeoutSec * 1000)
        $req.KeepAlive = $false
        if ($null -ne $Body) {
            $payload = ConvertTo-Json -InputObject $Body -Depth 12 -Compress
            $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($payload)
            $req.ContentLength = $bytes.Length
            $stream = $req.GetRequestStream()
            try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
        }
        $resp = $req.GetResponse()
        try {
            $stream = $resp.GetResponseStream()
            $reader = New-Object IO.StreamReader($stream)
            try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $status = [int]$resp.StatusCode
        } finally { $resp.Dispose() }
        $json = $null
        if (-not [string]::IsNullOrWhiteSpace($text)) {
            try { $json = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { }
        }
        return [pscustomobject]@{ ok = ($status -ge 200 -and $status -lt 300); status = $status; json = $json; text = $text; error = '' }
    } catch [Net.WebException] {
        $status = 0
        $text = ''
        $message = $_.Exception.Message
        if ($null -ne $_.Exception.Response) {
            try { $status = [int]$_.Exception.Response.StatusCode } catch { }
            try {
                $reader = New-Object IO.StreamReader($_.Exception.Response.GetResponseStream())
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            } catch { }
        }
        if (-not [string]::IsNullOrWhiteSpace($text)) { $message = $message + ' :: ' + $text.Trim() }
        return [pscustomobject]@{ ok = $false; status = $status; json = $null; text = $text; error = $message }
    } catch {
        return [pscustomobject]@{ ok = $false; status = 0; json = $null; text = ''; error = $_.Exception.Message }
    } finally {
        if ($null -ne $req) { try { $req.Abort() } catch { } }
    }
}

# Older test seams replace Invoke-OrchOllamaRequest without a -Backend parameter; keep
# them working while the real seam routes each call to its backend.
function Invoke-OrchOllamaRequestCompat {
    param([string] $Method = 'GET', [string] $Path = '/api/version', $Body = $null,
        [int] $TimeoutSec = 120, [string] $Root = '', [string] $Backend = '', [string] $BaseUrl = '')
    $call = @{ Method = $Method; Path = $Path; Body = $Body; TimeoutSec = $TimeoutSec; Root = $Root }
    $cmd = Get-Command Invoke-OrchOllamaRequest -ErrorAction SilentlyContinue
    if (-not [string]::IsNullOrWhiteSpace($Backend) -and $null -ne $cmd -and $cmd.Parameters.ContainsKey('Backend')) {
        $call['Backend'] = $Backend
    }
    if (-not [string]::IsNullOrWhiteSpace($BaseUrl) -and $null -ne $cmd -and $cmd.Parameters.ContainsKey('BaseUrl')) {
        $call['BaseUrl'] = $BaseUrl
    }
    return (Invoke-OrchOllamaRequest @call)
}

function ConvertFrom-OrchOllamaNs {
    param($Nanoseconds)
    $value = 0.0
    if ($null -eq $Nanoseconds) { return $null }
    if (-not [double]::TryParse([string]$Nanoseconds, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$value)) { return $null }
    return [math]::Round($value / 1000000.0, 1)
}

function Get-OrchOllamaTokensPerSec {
    param($Count, $Nanoseconds)
    $c = 0.0; $n = 0.0
    if ($null -eq $Count -or $null -eq $Nanoseconds) { return $null }
    if (-not [double]::TryParse([string]$Count, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$c)) { return $null }
    if (-not [double]::TryParse([string]$Nanoseconds, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$n) -or $n -le 0) { return $null }
    return [math]::Round($c / ($n / 1000000000.0), 2)
}

function ConvertTo-OrchOllamaTimings {
    param($Response)
    $result = [ordered]@{
        totalMs = $null; loadMs = $null; promptEvalMs = $null; evalMs = $null
        promptEvalCount = 0; evalCount = 0; promptTokensPerSec = $null; evalTokensPerSec = $null
        totalNs = $null; loadNs = $null; promptEvalNs = $null; evalNs = $null
    }
    if ($null -eq $Response) { return [pscustomobject]$result }
    foreach ($pair in @(
        @('totalMs', 'total_duration', 'totalNs'), @('loadMs', 'load_duration', 'loadNs'),
        @('promptEvalMs', 'prompt_eval_duration', 'promptEvalNs'), @('evalMs', 'eval_duration', 'evalNs')
    )) {
        $ns = $null
        if ($null -ne $Response.PSObject.Properties[$pair[1]]) { $ns = $Response.($pair[1]) }
        $result[$pair[2]] = $ns
        $result[$pair[0]] = ConvertFrom-OrchOllamaNs $ns
    }
    if ($null -ne $Response.PSObject.Properties['prompt_eval_count']) { $result.promptEvalCount = [long]$Response.prompt_eval_count }
    if ($null -ne $Response.PSObject.Properties['eval_count']) { $result.evalCount = [long]$Response.eval_count }
    $result.promptTokensPerSec = Get-OrchOllamaTokensPerSec $result.promptEvalCount $result.promptEvalNs
    $result.evalTokensPerSec = Get-OrchOllamaTokensPerSec $result.evalCount $result.evalNs
    return [pscustomobject]$result
}

function Write-OrchOllamaTextFile {
    param([string] $Path, [string] $Text)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

function Write-OrchOllamaStatusCache {
    param([string] $Root, $Status)
    if ([string]::IsNullOrWhiteSpace($Root) -or $null -eq $Status) { return }
    try {
        $loaded = @($Status.loaded)
        $loadedModel = ''
        if ($loaded.Count -gt 0) { $loadedModel = [string]$loaded[0].name }
        $backendCache = @()
        foreach ($b in @($Status.backends)) {
            $bloaded = @($b.loaded)
            $bModel = ''
            if ($bloaded.Count -gt 0) { $bModel = [string]$bloaded[0].name }
            $backendCache += [ordered]@{
                name = [string]$b.name; baseUrl = [string]$b.baseUrl; gpu = [string]$b.gpu
                slots = [int]$b.slots; weight = [double]$b.weight
                pauseDuringEditorSlot = [bool]$b.pauseDuringEditorSlot
                ok = [bool]$b.ok; error = [string]$b.error; version = [string]$b.version
                checkedUtc = [string]$b.checkedUtc; loadedModel = $bModel
                busy = [int]$b.busy; tokensPerSec = $b.tokensPerSec
                loaded = @($bloaded); models = @($b.models)
            }
        }
        $cache = [ordered]@{
            ok = [bool]$Status.ok; version = [string]$Status.version; error = [string]$Status.error
            checkedUtc = [string]$Status.checkedUtc; loadedModel = $loadedModel
            loaded = @($loaded); models = @($Status.models); backends = @($backendCache)
        }
        Write-OrchOllamaTextFile (Join-Path $Root 'usage\ollama-status.json') ((ConvertTo-Json -InputObject $cache -Depth 10 -Compress) + "`n")
    } catch { }
}

function Get-OrchOllamaBackendStatus {
    param([string] $Root, $Backend, $Load = $null)
    $result = [ordered]@{
        name = [string]$Backend.name; baseUrl = [string]$Backend.baseUrl; gpu = [string]$Backend.gpu
        slots = [int]$Backend.slots; weight = [double]$Backend.weight
        pauseDuringEditorSlot = [bool]$Backend.pauseDuringEditorSlot
        ok = $false; error = ''; version = ''; models = @(); loaded = @()
        busy = 0; tokensPerSec = $null
        checkedUtc = ([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture))
    }
    if ($null -ne $Load) { $result.busy = [int]$Load.busy; $result.tokensPerSec = $Load.tokensPerSec }
    try {
        $version = Invoke-OrchOllamaRequestCompat -Method GET -Path '/api/version' -TimeoutSec 10 -Root $Root -Backend ([string]$Backend.name)
        if (-not $version.ok) {
            $result.error = [string]$version.error
            return [pscustomobject]$result
        }
        if ($null -ne $version.json -and $null -ne $version.json.PSObject.Properties['version']) {
            $result.version = [string]$version.json.version
        }
        $models = @()
        $tags = Invoke-OrchOllamaRequestCompat -Method GET -Path '/api/tags' -TimeoutSec 10 -Root $Root -Backend ([string]$Backend.name)
        if ($tags.ok -and $null -ne $tags.json -and $null -ne $tags.json.PSObject.Properties['models']) {
            foreach ($m in @($tags.json.models)) {
                $size = 0.0
                try { $size = [double]$m.size } catch { }
                $models += [pscustomobject]@{
                    name = [string]$m.name; size = [long]$size
                    sizeGB = [math]::Round($size / 1073741824.0, 2)
                    modifiedAt = [string]$m.modified_at
                    family = $(if ($null -ne $m.PSObject.Properties['details']) { [string]$m.details.family } else { '' })
                    parameterSize = $(if ($null -ne $m.PSObject.Properties['details']) { [string]$m.details.parameter_size } else { '' })
                    quantization = $(if ($null -ne $m.PSObject.Properties['details']) { [string]$m.details.quantization_level } else { '' })
                }
            }
        }
        $loaded = @()
        $ps = Invoke-OrchOllamaRequestCompat -Method GET -Path '/api/ps' -TimeoutSec 10 -Root $Root -Backend ([string]$Backend.name)
        if ($ps.ok -and $null -ne $ps.json -and $null -ne $ps.json.PSObject.Properties['models']) {
            foreach ($m in @($ps.json.models)) {
                $vram = 0.0
                try { $vram = [double]$m.size_vram } catch { }
                $loaded += [pscustomobject]@{
                    name = [string]$m.name; size = [long]$m.size
                    sizeVram = [long]$vram; vramGB = [math]::Round($vram / 1073741824.0, 2)
                    expiresAt = [string]$m.expires_at
                }
            }
        }
        $result.models = @($models)
        $result.loaded = @($loaded)
        $result.ok = $true
        if (-not $tags.ok) { $result.error = 'tags: ' + [string]$tags.error }
        if (-not $ps.ok) { $result.error = ([string]$result.error + ' ps: ' + [string]$ps.error).Trim() }
    } catch {
        $result.ok = $false
        $result.error = $_.Exception.Message
    }
    return [pscustomobject]$result
}

function Get-OrchOllamaStatus {
    param([string] $Root = '', [string] $Backend = '')
    $result = [ordered]@{
        ok = $false; error = ''; version = ''; models = @(); loaded = @()
        checkedUtc = ([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture))
    }
    $backends = @()
    if ([string]::IsNullOrWhiteSpace($Backend)) { $backends = @(Get-OrchOllamaBackends $Root) }
    else { $backends = @(Get-OrchOllamaBackend -Root $Root -Name $Backend) }
    $loads = @()
    try { $loads = @(Get-OrchOllamaBackendLoad -Root $Root) } catch { $loads = @() }
    $statuses = @()
    foreach ($b in $backends) {
        $load = $null
        foreach ($l in $loads) { if ([string]$l.name -ieq [string]$b.name) { $load = $l; break } }
        $statuses += (Get-OrchOllamaBackendStatus -Root $Root -Backend $b -Load $load)
    }
    $up = @($statuses | Where-Object { [bool]$_.ok })
    $down = @($statuses | Where-Object { -not [bool]$_.ok })
    $errors = @()
    foreach ($d in $down) { $errors += ("$($d.name): $($d.error)").Trim() }
    $result.backends = @($statuses)
    $result.ok = ($up.Count -gt 0)
    $result.error = ($errors -join '; ')
    $models = @()
    $loaded = @()
    foreach ($s in $up) {
        $models += @($s.models)
        $loaded += @($s.loaded)
        if ([string]::IsNullOrWhiteSpace([string]$result.version)) { $result.version = [string]$s.version }
    }
    $result.models = @($models)
    $result.loaded = @($loaded)
    Write-OrchOllamaStatusCache $Root ([pscustomobject]$result)
    return [pscustomobject]$result
}

function Invoke-OrchOllamaChat {
    param([string] $Model, $Messages, [string] $Format = '', $Options = $null,
        [int] $TimeoutSec = 300, [string] $Root = '', [string] $Backend = '', [string] $BaseUrl = '')
    # shortcut: blank Root cannot be associated with a test store; pass Root to guard it.
    if (-not [string]::IsNullOrWhiteSpace($Root)) {
        $null = Assert-OrchTestProviderExecutor -Root $Root -Provider 'Ollama'
    }
    $timings = ConvertTo-OrchOllamaTimings $null
    if ([string]::IsNullOrWhiteSpace($Model)) {
        return [pscustomobject]@{ ok = $false; error = 'ollama: -Model is required'; reply = ''; model = ''; backend = $Backend; timings = $timings }
    }
    $body = [ordered]@{ model = $Model; messages = @($Messages); stream = $false }
    if (-not [string]::IsNullOrWhiteSpace($Format)) { $body.format = $Format }
    if ($null -ne $Options) { $body.options = $Options }
    $response = Invoke-OrchOllamaRequestCompat -Method POST -Path '/api/chat' -Body $body -TimeoutSec $TimeoutSec -Root $Root -Backend $Backend -BaseUrl $BaseUrl
    if (-not $response.ok) {
        return [pscustomobject]@{ ok = $false; error = [string]$response.error; reply = ''; model = $Model; backend = $Backend; timings = $timings }
    }
    if ($null -eq $response.json) {
        return [pscustomobject]@{ ok = $false; error = 'ollama: response is not JSON'; reply = ''; model = $Model; backend = $Backend; timings = $timings }
    }
    $reply = ''
    $json = $response.json
    if ($null -ne $json.PSObject.Properties['message'] -and $null -ne $json.message -and
        $null -ne $json.message.PSObject.Properties['content']) { $reply = [string]$json.message.content }
    elseif ($null -ne $json.PSObject.Properties['response']) { $reply = [string]$json.response }
    $timings = ConvertTo-OrchOllamaTimings $json
    return [pscustomobject]@{ ok = $true; error = ''; reply = $reply; model = $Model; backend = $Backend; timings = $timings; done = $(if ($null -ne $json.PSObject.Properties['done']) { [bool]$json.done } else { $true }) }
}

function Test-OrchOllamaJsonText {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $false }
    $value = $Text.Trim()
    if ($value.StartsWith('```')) {
        $first = $value.IndexOf("`n")
        if ($first -ge 0) { $value = $value.Substring($first + 1) }
        $last = $value.LastIndexOf('```')
        if ($last -ge 0) { $value = $value.Substring(0, $last) }
        $value = $value.Trim()
    }
    try { $null = ConvertFrom-Json -InputObject $value -ErrorAction Stop; return $true } catch { return $false }
}

function Get-OrchOllamaPageData {
    param([string] $Root)
    $data = [ordered]@{ available = $false; ok = $false; state = 'unknown'; version = ''; loadedModel = ''; installedModel = ''; benchLine = ''; checkedUtc = '' }
    try {
        $statusPath = Join-Path $Root 'usage\ollama-status.json'
        if ([IO.File]::Exists($statusPath)) {
            $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($statusPath)) -ErrorAction Stop
            $data.available = $true
            $data.ok = [bool]$raw.ok
            $data.state = $(if ($raw.ok) { 'up' } else { 'down' })
            $data.version = [string]$raw.version
            $data.loadedModel = [string]$raw.loadedModel
            if ([string]::IsNullOrWhiteSpace($data.loadedModel) -and $null -ne $raw.PSObject.Properties['loaded']) {
                $ld = @($raw.loaded)
                if ($ld.Count -gt 0) { $data.loadedModel = [string]$ld[0].name }
            }
            if ($null -ne $raw.PSObject.Properties['models']) {
                $ms = @($raw.models)
                if ($ms.Count -gt 0) { $data.installedModel = [string]$ms[0].name }
            }
            $data.checkedUtc = [string]$raw.checkedUtc
        }
        $benchPath = Join-Path $Root 'usage\ollama-last-bench.json'
        if ([IO.File]::Exists($benchPath)) {
            $bench = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($benchPath)) -ErrorAction Stop
            $data.benchLine = [string]$bench.line
        }
    } catch { }
    return [pscustomobject]$data
}

function Get-OrchOllamaUsageHtml {
    param($Data)
    if ($null -eq $Data) { $Data = [pscustomobject]@{ state = 'unknown'; loadedModel = ''; installedModel = ''; benchLine = ''; version = '' } }
    $state = [string]$Data.state
    if ([string]::IsNullOrWhiteSpace($state)) { $state = 'unknown' }
    $big = $state
    $installed = if ($null -ne $Data.PSObject.Properties['installedModel']) { [string]$Data.installedModel } else { '' }
    $sub = 'no loaded model'
    if (-not [string]::IsNullOrWhiteSpace([string]$Data.loadedModel)) { $sub = 'loaded ' + [string]$Data.loadedModel }
    elseif ($state -eq 'up' -and -not [string]::IsNullOrWhiteSpace($installed)) { $sub = 'idle · ' + $installed + ' ready' }
    elseif ($state -eq 'down') { $sub = 'server not reachable' }
    elseif ($state -eq 'unknown') { $sub = 'run orch ollama status' }
    $bench = 'no bench yet'
    if (-not [string]::IsNullOrWhiteSpace([string]$Data.benchLine)) { $bench = [string]$Data.benchLine }
    $html = '<section class="card" id="ollama-card"><div class="card-head"><span>Local model</span><span>Ollama</span></div>'
    $html += '<div class="res-row"><span class="k">server</span><b id="ollama-state">' + (ConvertTo-OrchUsageHtmlText $big) + '</b></div>'
    $html += '<div class="res-row"><span class="k">model</span><b id="ollama-model">' + (ConvertTo-OrchUsageHtmlText $sub) + '</b></div>'
    $html += '<div class="res-row"><span class="k">last bench</span><b id="ollama-bench">' + (ConvertTo-OrchUsageHtmlText $bench) + '</b></div>'
    $html += '<p class="note">Local only. Status is refreshed by orch ollama status; bench writes usage\ollama-last-bench.json.</p></section>'
    return $html
}

# Test seam: the lab tests dot-source a fake into this variable. The fake replaces
# Invoke-OrchOllamaRequest and never touches the network.
$orchOllamaTestSeam = $env:ORCH_TEST_OLLAMA_SEAM
if (-not [string]::IsNullOrWhiteSpace($orchOllamaTestSeam) -and [IO.File]::Exists($orchOllamaTestSeam)) {
    . $orchOllamaTestSeam
}
Remove-Variable orchOllamaTestSeam -ErrorAction SilentlyContinue
