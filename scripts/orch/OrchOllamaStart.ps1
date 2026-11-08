# OrchOllamaStart.ps1 - start the local Ollama app when the dashboard is up.
# Windows PowerShell 5.1 only. This file never stops, kills or restarts Ollama.
# The RX 6600 is the only GPU that may load a model: the child environment pins
# GGML_VK_VISIBLE_DEVICES=1 and the four-slot context settings. A launch attempt is
# recorded in <Root>\usage\ollama-autostart.json so repeated ticks back off.
# Test seams: -Probe / -Launcher / -ProcessProbe, and under test-state only the
# ORCH_TEST_OLLAMA_PROBE (up|down|throw) and ORCH_TEST_OLLAMA_LAUNCHER env seams.

$script:OrchOllamaAutostartBackoffSeconds = 300

function Format-OrchOllamaStartUtc {
    param([DateTime] $When)
    return $When.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function ConvertTo-OrchOllamaStartUtc {
    param([string] $Stamp)
    if ([string]::IsNullOrWhiteSpace($Stamp)) { return [DateTime]::MinValue }
    try {
        return [DateTime]::Parse($Stamp, [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
    } catch { return [DateTime]::MinValue }
}

# True for the shared test-state root and for any folder literally named test-state.
# The second rule keeps suites that live in a differently named lab copy offline.
function Test-OrchOllamaAutostartTestState {
    param([string] $Root)
    if ([string]::IsNullOrWhiteSpace($Root)) { return $false }
    if (Get-Command Test-OrchUnderTestState -ErrorAction SilentlyContinue) {
        try { if (Test-OrchUnderTestState $Root) { return $true } } catch { }
    }
    try {
        $full = [IO.Path]::GetFullPath($Root)
        if ($full -match '(?i)(^|[\\/])test-state([\\/]|$)') { return $true }
    } catch { }
    return $false
}

function Get-OrchOllamaAutostartPath {
    param([string] $Root)
    return (Join-Path (Join-Path $Root 'usage') 'ollama-autostart.json')
}

function Read-OrchOllamaAutostartRecord {
    param([string] $Root)
    if ([string]::IsNullOrWhiteSpace($Root)) { return $null }
    try {
        $path = Get-OrchOllamaAutostartPath $Root
        if (-not [IO.File]::Exists($path)) { return $null }
        return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop)
    } catch { return $null }
}

function Write-OrchOllamaAutostartRecord {
    param([string] $Root, $Record)
    if ([string]::IsNullOrWhiteSpace($Root) -or $null -eq $Record) { return }
    try {
        $path = Get-OrchOllamaAutostartPath $Root
        $dir = [IO.Path]::GetDirectoryName($path)
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        $text = (ConvertTo-Json -InputObject $Record -Depth 6 -Compress) + "`n"
        [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding($false)))
    } catch { }
}

# One HTTP probe with a two-second cap. Any failure is data, never an exception.
function Invoke-OrchOllamaStartProbe {
    param([string] $Root)
    if (-not (Get-Command Invoke-OrchOllamaRequest -ErrorAction SilentlyContinue)) {
        . (Join-Path $PSScriptRoot 'OrchOllama.ps1')
    }
    $base = ''
    if (Get-Command Get-OrchOllamaDefaultBaseUrl -ErrorAction SilentlyContinue) {
        $base = [string](Get-OrchOllamaDefaultBaseUrl)
    }
    $call = @{ Method = 'GET'; Path = '/api/version'; TimeoutSec = 2; Root = $Root }
    if (-not [string]::IsNullOrWhiteSpace($base)) { $call['BaseUrl'] = $base }
    $response = Invoke-OrchOllamaRequest @call
    return [bool]$response.ok
}

function Test-OrchOllamaProcessPresent {
    try {
        foreach ($name in @('ollama', 'ollama app')) {
            if (@(Get-Process -Name $name -ErrorAction SilentlyContinue).Count -gt 0) { return $true }
        }
    } catch { }
    return $false
}

# Hidden, non-blocking child start. EnvironmentVariables is per-child, so the
# dashboard's own environment is never mutated.
function Start-OrchOllamaAppProcess {
    param([string] $Path, $Environment)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $Path
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.WindowStyle = [System.Diagnostics.ProcessWindowStyle]::Hidden
    try { $psi.WorkingDirectory = [IO.Path]::GetDirectoryName($Path) } catch { }
    foreach ($key in $Environment.Keys) {
        $psi.EnvironmentVariables[[string]$key] = [string]$Environment[$key]
    }
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    try {
        $started = $proc.Start()
        return [bool]$started
    } finally {
        try { $proc.Dispose() } catch { }
    }
}

function Start-OrchOllamaIfDown {
    param(
        [string] $Root,
        [DateTime] $NowUtc = ([DateTime]::UtcNow),
        [scriptblock] $Probe = $null,
        [scriptblock] $Launcher = $null,
        [scriptblock] $ProcessProbe = $null
    )
    $result = [ordered]@{
        state = 'unknown'; launched = $false; reason = ''
        checkedUtc = (Format-OrchOllamaStartUtc $NowUtc)
    }
    if ([string]::IsNullOrWhiteSpace($Root)) {
        $result.reason = 'no state root'
        return $result
    }
    $isTest = Test-OrchOllamaAutostartTestState $Root
    try {
        # (a) Probe. Test-state without a seam is inert: no network, no launch.
        $up = $false
        $probeRan = $false
        if ($null -ne $Probe) {
            $up = [bool](& $Probe)
            $probeRan = $true
        } elseif ($isTest) {
            $mode = [string]$env:ORCH_TEST_OLLAMA_PROBE
            if ($mode -eq 'up') { $up = $true; $probeRan = $true }
            elseif ($mode -eq 'down') { $up = $false; $probeRan = $true }
            elseif ($mode -eq 'throw') { throw 'fixture probe failure' }
        } else {
            $up = [bool](Invoke-OrchOllamaStartProbe -Root $Root)
            $probeRan = $true
        }
        if (-not $probeRan) {
            $result.state = 'unknown'
            $result.reason = 'test-state: autostart probe is not configured'
            return $result
        }
        if ($up) {
            $result.state = 'running'
            $result.reason = 'probe ok'
            return $result
        }

        # (b) A running process may still be loading; never race it with a launch.
        $present = $false
        if ($null -ne $ProcessProbe) { $present = [bool](& $ProcessProbe) }
        elseif (-not $isTest) { $present = Test-OrchOllamaProcessPresent }
        if ($present) {
            $result.state = 'starting'
            $result.reason = 'an ollama process is already present'
            return $result
        }

        # (d) Back-off before any launch attempt.
        $record = Read-OrchOllamaAutostartRecord -Root $Root
        $last = [DateTime]::MinValue
        if ($null -ne $record) {
            $last = ConvertTo-OrchOllamaStartUtc ([string]$record.lastAttemptUtc)
        }
        if ($last -ne [DateTime]::MinValue) {
            $age = ($NowUtc.ToUniversalTime() - $last).TotalSeconds
            if ($age -ge 0 -and $age -lt [double]$script:OrchOllamaAutostartBackoffSeconds) {
                $result.state = 'backoff'
                $result.reason = 'last launch attempt ' + [string][int]$age + 's ago'
                return $result
            }
        }

        $exe = ''
        if (-not [string]::IsNullOrWhiteSpace([string]$env:LOCALAPPDATA)) {
            $exe = Join-Path (Join-Path $env:LOCALAPPDATA 'Programs\Ollama') 'ollama app.exe'
        }
        $childEnv = [ordered]@{
            GGML_VK_VISIBLE_DEVICES = '1'
            OLLAMA_NUM_PARALLEL = '4'
            OLLAMA_CONTEXT_LENGTH = '8192'
        }
        $launcherKind = ''
        $launcherScript = ''
        if ($null -ne $Launcher) {
            $launcherKind = 'scriptblock'
        } elseif ($isTest) {
            $seam = [string]$env:ORCH_TEST_OLLAMA_LAUNCHER
            if (-not [string]::IsNullOrWhiteSpace($seam) -and [IO.File]::Exists($seam)) {
                $launcherKind = 'script'
                $launcherScript = $seam
            }
        }
        if ($launcherKind -eq '' -and $isTest) {
            $result.state = 'unknown'
            $result.reason = 'test-state: autostart launcher is not configured'
            return $result
        }
        if ($launcherKind -eq '' -and [string]::IsNullOrWhiteSpace($exe)) {
            $result.state = 'down'
            $result.reason = 'LOCALAPPDATA is not set'
            return $result
        }
        if ($launcherKind -eq '' -and -not [IO.File]::Exists($exe)) {
            $result.state = 'down'
            $result.reason = 'ollama app not found at ' + $exe
            return $result
        }

        # (c) Launch and record the attempt in one place. A failure is still an
        # attempt, so the same 300-second back-off applies to it.
        $started = $false
        $failure = ''
        try {
            if ($launcherKind -eq 'scriptblock') { $null = & $Launcher $exe $childEnv; $started = $true }
            elseif ($launcherKind -eq 'script') { $null = & $launcherScript -Path $exe -EnvVars $childEnv; $started = $true }
            else { $started = [bool](Start-OrchOllamaAppProcess -Path $exe -Environment $childEnv) }
        } catch {
            $started = $false
            $failure = [string]$_.Exception.Message
        }
        Write-OrchOllamaAutostartRecord -Root $Root -Record ([ordered]@{
            lastAttemptUtc = [string]$result.checkedUtc
            state = $(if ($started) { 'launched' } else { 'failed' })
            reason = $(if ($started) { 'dashboard autostart' } else { $failure })
            path = $exe
        })
        if (-not $started) {
            $result.state = 'down'
            $result.reason = 'launch failed: ' + $(if ([string]::IsNullOrWhiteSpace($failure)) { 'launcher did not start' } else { $failure })
            return $result
        }
        $result.state = 'launched'
        $result.launched = $true
        $result.reason = 'launched ollama app'
        return $result
    } catch {
        $result.state = 'down'
        $result.launched = $false
        $result.reason = 'probe error: ' + [string]$_.Exception.Message
        return $result
    }
}
