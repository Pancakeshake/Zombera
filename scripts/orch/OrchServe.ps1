# OrchServe.ps1 - `orch serve`, the local control server for the ORCH / LAB page.
# Windows PowerShell 5.1 only. It serves the generated page and a small fixed JSON API.
# SAFETY 1: the only listener prefix is http://127.0.0.1:<port>/ - never +, * or a LAN address.
# SAFETY 4: this file never starts the editor or deletes a file. It starts only its own
# refresh child and stops that child's creation-checked tree with the shared helper.
if (-not (Test-Path function:Read-OrchServeStateSnapshot)) {
    . (Join-Path $PSScriptRoot 'OrchServeSnapshot.ps1')
}
if (-not (Test-Path function:Update-OrchCliHistorySnapshot)) {
    . (Join-Path $PSScriptRoot 'OrchUsageCliHistory.ps1')
    . (Join-Path $PSScriptRoot 'OrchCliHistorySnapshot.ps1')
}
if (-not (Test-Path function:Start-OrchOllamaIfDown)) {
    . (Join-Path $PSScriptRoot 'OrchOllamaStart.ps1')
}

function New-OrchServeToken {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return ([BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant()
}

function New-OrchServeListener {
    param([int] $Port)
    $listener = New-Object System.Net.HttpListener
    # Safety 1: built from the loopback literal. No caller can pass a host name in.
    $prefix = 'http://127.0.0.1:' + [string]$Port + '/'
    $listener.Prefixes.Add($prefix)
    return $listener
}

function Update-OrchServePage {
    param([string] $Root)
    $totals = Update-OrchUsage $Root
    $now = Get-OrchUsageNow $Root $totals 24
    $written = Write-OrchUsagePage $Root $totals $now '' 'session'
    Add-OrchUsageLog $Root ('serve page updated bytes=' + [string]$written.Bytes)
    return $written
}

function New-OrchServePlaceholderPage {
    param([string] $Token, [int] $Port)
    $cfg = '<script>window.__ORCH_CTRL__={"token":"' + $Token + '","port":' + [string]$Port + '};</script>'
    return '<!doctype html><html lang="en"><head><meta charset="utf-8"><title>ORCH / LAB - preparing</title>' +
        $cfg + '</head><body><main><h1>ORCH / LAB</h1><p>Preparing dashboard. Last completed data will appear when available.</p></main></body></html>'
}

function Update-OrchServeLocalWorkerHealth {
    param([string] $Root)
    try {
        if (-not (Test-Path function:Get-OrchOllamaStatus)) { . (Join-Path $PSScriptRoot 'OrchOllama.ps1') }
        $configPath = Join-Path $Root 'usage\ollama-config.json'
        if (-not [IO.File]::Exists($configPath)) { throw 'verified RX 6600 Ollama config is missing' }
        $config = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($configPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
        $backends = @($config.backends)
        if ($backends.Count -ne 1) { throw 'Ollama config must contain only the RX 6600 backend' }
        $backend = $backends[0]
        if ([string]$backend.name -cne 'rx6600' -or [string]$backend.baseUrl -cne 'http://127.0.0.1:11434' -or [string]$backend.gpu -cne 'RX 6600') {
            throw 'Ollama config does not match the verified RX 6600 loopback backend'
        }
        $status = Get-OrchOllamaStatus -Root $Root -Backend 'rx6600'
        $rows = @($status.backends)
        if ($rows.Count -ne 1) { throw 'RX 6600 Ollama status did not produce exactly one backend' }
        $row = $rows[0]
        if (-not [bool]$status.ok -or -not [bool]$row.ok) {
            $reason = [string]$row.error
            if ([string]::IsNullOrWhiteSpace($reason)) { $reason = 'RX 6600 Ollama status is unhealthy' }
            throw $reason
        }
        $hasModel = @($row.models | ForEach-Object { [string]$_.name }) -contains 'qwen2.5-coder:7b'
        if (-not [bool]$row.ok -or [string]$row.name -cne 'rx6600' -or [string]$row.baseUrl -cne 'http://127.0.0.1:11434' -or
            [string]$row.gpu -cne 'RX 6600' -or -not $hasModel) {
            $reason = [string]$row.error
            if ([string]::IsNullOrWhiteSpace($reason)) { $reason = 'RX 6600 backend did not verify the required local model' }
            throw $reason
        }
        Add-OrchUsageLog $Root ('serve local Ollama status refreshed backend=rx6600 model=qwen2.5-coder:7b checked=' + [string]$row.checkedUtc)
        return $true
    } catch {
        try { Add-OrchUsageLog $Root ('serve local Ollama refresh error ' + $_.Exception.Message) } catch { }
        return $false
    }
}

# Start the local model server when the dashboard is up. The helper never throws into
# the refresh pass; the 2 s probe inside is the only wait it can add.
function Invoke-OrchServeOllamaAutostart {
    param([string] $Root)
    try {
        if (-not (Test-Path function:Start-OrchOllamaIfDown)) { return $null }
        return (Start-OrchOllamaIfDown -Root $Root)
    } catch { return $null }
}

# Free Claude plan estimate between the paid readings. It reads local transcripts only,
# and the script owns its 10-minute throttle. A failure is logged and never stops the pass.
function Update-OrchServeClaudeEstimate {
    param([string] $Root)
    if ((Test-Path function:Test-OrchUnderTestState) -and (Test-OrchUnderTestState $Root)) { return }
    try {
        # shortcut: fixed 3.10 install path for a serve loop started without python on PATH, change it when Python is upgraded
        $python = (Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
        if (-not $python) { $python = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python310\python.exe' }
        $line = @(& $python -I (Join-Path $PSScriptRoot 'orch_usage_estimate.py') --root $Root) | Select-Object -Last 1
        Add-OrchUsageLog $Root ('serve claude plan ' + [string]$line)
    } catch { Add-OrchUsageLog $Root ('serve claude plan estimate error ' + $_.Exception.Message) }
}

# One refresh child per pass. The HTTP loop only starts/monitors it; no page or chat
# scan runs inside the acceptance loop.
function Invoke-OrchServeRefreshOnce {
    param([string] $Root)
    $delay = 0
    if (Test-Path function:Test-OrchUnderTestState) {
        if (Test-OrchUnderTestState $Root) {
            $raw = [string]$env:ORCH_TEST_SERVE_REFRESH_DELAY_MS
            if (-not [string]::IsNullOrWhiteSpace($raw)) { $null = [int]::TryParse($raw, [ref]$delay) }
            if ($env:ORCH_TEST_SERVE_REFRESH_FAIL -eq '1') { throw 'serve refresh: fixture failure' }
        }
    }
    if ($delay -gt 0) { Start-Sleep -Milliseconds $delay }
    # The active server refreshes the paid DeepSeek balance in this background pass, never
    # in GET / or the browser poll. The updater owns its interval, one-fetch lock and the
    # 10-second HTTP timeout; a failure is cached honestly and cannot stop the page build.
    if (Test-Path function:Update-OrchDeepSeekBalance) {
        try { $null = Update-OrchDeepSeekBalance -Root $Root }
        catch { Add-OrchUsageLog $Root ('serve balance refresh error ' + $_.Exception.Message) }
    }
    Update-OrchServeClaudeEstimate -Root $Root
    # Tools card connection checks: bounded loopback probes, own 5-minute TTL and lock, never in GET / or the poll.
    if (Test-Path function:Update-OrchToolsHealth) {
        try { $null = Update-OrchToolsHealth -RepositoryRoot ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))) }
        catch { Add-OrchUsageLog $Root ('serve tools health refresh error ' + $_.Exception.Message) }
    }
    $null = Invoke-OrchServeOllamaAutostart -Root $Root
    $null = Update-OrchServeLocalWorkerHealth -Root $Root
    if (Test-Path function:Update-OrchUsageUnityBestState) { Update-OrchUsageUnityBestState -Root $Root }
    $written = Update-OrchServePage $Root
    $actionLock = $null
    try {
        $actionLock = Enter-OrchServeActionLock -Root $Root -TimeoutMs 30000
        Add-OrchUsageLog $Root 'serve action lock held collector'
        if (Test-Path function:Test-OrchUnderTestState) {
            if (Test-OrchUnderTestState $Root -and $env:ORCH_TEST_SERVE_COLLECT_HOLD_MS -match '^\d+$') {
                Start-Sleep -Milliseconds ([int]$env:ORCH_TEST_SERVE_COLLECT_HOLD_MS)
            }
        }
        try { $null = Collect-OrchThreadRuns $Root } catch { Add-OrchUsageLog $Root ('serve thread collect error ' + $_.Exception.Message) }
        try { $null = Update-OrchGrandPlanThread $Root } catch { Add-OrchUsageLog $Root ('serve thread grandplan error ' + $_.Exception.Message) }
    } finally { Exit-OrchServeActionLock $actionLock }
    try {
        $historySnapshot = Update-OrchCliHistorySnapshot -Root $Root
        if (-not $historySnapshot.ok) { Add-OrchUsageLog $Root ('serve CLI history snapshot skipped: ' + [string]$historySnapshot.notice) }
    } catch { Add-OrchUsageLog $Root 'serve CLI history snapshot skipped: refresh error' }
    $state = Get-OrchServeState -Root $Root -Fresh
    if ($null -eq $state -or $null -eq $state.chat) { throw 'serve refresh: no completed chat state' }
    $path = Write-OrchServeStateSnapshot -Root $Root -State $state
    Add-OrchUsageLog $Root ('serve snapshot written bytes=' + [string]$written.Bytes)
    return [pscustomobject]@{ Path = $path; Bytes = [int]$written.Bytes }
}

function Start-OrchServeRefreshWorker {
    param([string] $Root)
    $worker = $script:OrchServeRefreshWorker
    if ($null -ne $worker -and $null -ne $worker.Process) {
        try { if (-not $worker.Process.HasExited) { return $false } } catch { }
        try { $worker.Process.Dispose() } catch { }
        $script:OrchServeRefreshWorker = $null
    }
    $exe = Join-Path $PSHOME 'powershell.exe'
    $orch = Join-Path $PSScriptRoot 'orch.ps1'
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $orch + '" serve -RefreshOnly true -StateRoot "' + $Root + '"'
    $psi.WorkingDirectory = $PSScriptRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    foreach ($key in [Environment]::GetEnvironmentVariables().Keys) {
        $psi.EnvironmentVariables[[string]$key] = [string][Environment]::GetEnvironmentVariable([string]$key)
    }
    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi
    $started = Get-Date
    try {
        $null = $proc.Start()
        $script:OrchServeRefreshWorker = @{ Process = $proc; StartedAt = $started }
        Add-OrchUsageLog $Root ('serve refresh worker start pid=' + [string]$proc.Id)
        return $true
    } catch {
        try { $proc.Dispose() } catch { }
        Add-OrchUsageLog $Root ('serve refresh worker start error ' + $_.Exception.Message)
        return $false
    }
}

function Update-OrchServeRefreshWorker {
    param([string] $Root, [int] $IntervalSeconds)
    $worker = $script:OrchServeRefreshWorker
    if ($null -ne $worker -and $null -ne $worker.Process) {
        $exited = $false
        try { $exited = $worker.Process.HasExited } catch { $exited = $true }
        if ($exited) {
            $code = ''
            try { $code = [string]$worker.Process.ExitCode } catch { }
            Add-OrchUsageLog $Root ('serve refresh worker exit=' + $code)
            try { $worker.Process.Dispose() } catch { }
            $script:OrchServeRefreshWorker = $null
            $script:OrchServeRefreshNext = [DateTime]::UtcNow.AddSeconds($IntervalSeconds)
        }
    }
    if ($null -eq $script:OrchServeRefreshWorker -and [DateTime]::UtcNow -ge $script:OrchServeRefreshNext) {
        $null = Start-OrchServeRefreshWorker $Root
        $script:OrchServeRefreshNext = [DateTime]::UtcNow.AddSeconds($IntervalSeconds)
    }
}

function Stop-OrchServeRefreshWorker {
    param([string] $Root)
    $worker = $script:OrchServeRefreshWorker
    $script:OrchServeRefreshWorker = $null
    if ($null -eq $worker -or $null -eq $worker.Process) { return }
    try { if (-not $worker.Process.HasExited) { $null = Stop-OrchProcessTree -RootId $worker.Process.Id -StartedAfter $worker.StartedAt } } catch { Add-OrchUsageLog $Root ('serve refresh worker stop error ' + $_.Exception.Message) }
    try { $worker.Process.Dispose() } catch { }
}

function Invoke-OrchServeCommand {
    param([string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    if (@($parsed.Positionals).Count -gt 0) { Throw-Orch 3 'usage: orch serve [-Port 8790]' }
    $port = 8790
    $raw = Get-OrchOpt $parsed 'port'
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
            Throw-Orch 3 'usage: -Port must be 1..65535'
        }
    }
    $nowSeconds = 15
    $raw = Get-OrchOpt $parsed 'nowseconds'
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$nowSeconds) -or $nowSeconds -lt 1) {
            Throw-Orch 3 'usage: -NowSeconds must be a positive integer'
        }
    }
    $totalsSeconds = 60
    $raw = Get-OrchOpt $parsed 'totalsseconds'
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$totalsSeconds) -or $totalsSeconds -lt 1) {
            Throw-Orch 3 'usage: -TotalsSeconds must be a positive integer'
        }
    }
    if ((Get-OrchOpt $parsed 'refreshonly') -eq 'true') {
        try {
            $written = Invoke-OrchServeRefreshOnce -Root $Root
            return (New-OrchOutput ('serve refresh: ' + [string]$written.Bytes + ' bytes') ([ordered]@{ refreshed = $true; bytes = [int]$written.Bytes; path = [string]$written.Path }))
        } catch {
            Add-OrchUsageLog $Root ('serve refresh failed ' + $_.Exception.Message)
            Throw-Orch 1 ('serve refresh failed: ' + $_.Exception.Message)
        }
    }
    # A fresh 32-byte hex token for every start. It is written into the served page and
    # required in X-Orch-Token on every POST.
    $script:OrchServeToken = New-OrchServeToken
    $script:OrchServePort = $port
    $script:OrchServeLastRefresh = [DateTime]::MinValue
    $script:OrchServeRefreshWorker = $null
    $script:OrchServeRefreshNext = [DateTime]::UtcNow
    $listener = New-OrchServeListener -Port $port
    try {
        try { $listener.Start() }
        catch {
            Throw-Orch 4 ("serve: cannot listen on http://127.0.0.1:$port/ : " + $_.Exception.Message)
        }
        Add-OrchUsageLog $Root "serve start pid=$PID port=$port"
        $ollamaStart = Invoke-OrchServeOllamaAutostart -Root $Root
        if ($null -ne $ollamaStart -and [bool]$ollamaStart.launched) {
            Add-OrchUsageLog $Root ('serve ollama autostart state=' + [string]$ollamaStart.state + ' ' + [string]$ollamaStart.reason)
        }
        # Never build the page/snapshot before accepting requests. The last completed
        # page/snapshot is served immediately; one worker refreshes in the background.
        $null = Start-OrchServeRefreshWorker $Root
        $pending = $listener.GetContextAsync()
        while ($true) {
            $saw = $false
            try { $saw = $pending.Wait(100) }
            catch { break }
            if ($saw) {
                $context = $null
                try {
                    $context = $pending.Result
                    Invoke-OrchServeRequest -Context $context -Root $Root -Port $port
                } catch {
                    try { Write-OrchServeJson $context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message }) } catch { }
                } finally {
                    if ($null -ne $context) { try { $context.Response.Close() } catch { } }
                }
                $pending = $listener.GetContextAsync()
            }
            Update-OrchServeRefreshWorker -Root $Root -IntervalSeconds $nowSeconds
        }
    } finally {
        Add-OrchUsageLog $Root 'serve stop'
        Stop-OrchServeRefreshWorker $Root
        try { $listener.Stop() } catch { }
        try { $listener.Close() } catch { }
    }
    return (New-OrchOutput 'serve: stopped' ([ordered]@{ stopped = $true }))
}
