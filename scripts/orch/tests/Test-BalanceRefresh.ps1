# Test-BalanceRefresh.ps1 - proof that active orch serve refreshes the DeepSeek paid
# balance in its background worker: once when due, never on GET, throttled by the attempt
# interval, honest on failure, disabled never fetches, and a test root never reaches the
# real network. Fixture-only, WinPS 5.1, isolated loopback ports, owned-tree cleanup.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$script:state = Join-Path (Join-Path $labRoot 'test-state') ('balance-refresh-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $script:state -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0; $script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host ('  ok    ' + $What) }
    else { $script:failures++; Write-Host ('  FAIL  ' + $What + ' ' + $Detail) }
}
function Get-FreePort {
    $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    try { $l.Start(); return ([Net.IPEndPoint]$l.LocalEndpoint).Port } finally { $l.Stop() }
}
function Write-FixtureText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Invoke-Http([int] $Port, [string] $Path = '/') {
    $sw = [Diagnostics.Stopwatch]::StartNew(); $req = $null; $res = $null; $text = ''
    try {
        $req = [Net.HttpWebRequest]::Create('http://127.0.0.1:' + [string]$Port + $Path)
        $req.Method = 'GET'; $req.Timeout = 2500; $req.ReadWriteTimeout = 2500; $req.Proxy = $null
        $res = $req.GetResponse(); $status = [int]$res.StatusCode
        try { $reader = New-Object IO.StreamReader($res.GetResponseStream()); $text = $reader.ReadToEnd(); $reader.Dispose() } finally { $res.Dispose() }
        $sw.Stop()
        return [pscustomobject]@{ Status = $status; Body = $text; Ms = $sw.Elapsed.TotalMilliseconds; TimedOut = $false }
    } catch {
        $sw.Stop(); $status = 0; $timedOut = $true
        $ex = $_.Exception
        while ($null -ne $ex -and $ex -isnot [Net.WebException]) { $ex = $ex.InnerException }
        if ($null -ne $ex) { try { $res = $ex.Response } catch { } }
        if ($null -ne $res) {
            try { $status = [int]$res.StatusCode.value__ } catch { try { $status = [int]$res.StatusCode } catch { } }
            $timedOut = ($status -eq 0)
            try {
                $stream = $res.GetResponseStream()
                if ($null -ne $stream) { $reader = New-Object IO.StreamReader($stream); $text = $reader.ReadToEnd(); $reader.Dispose() }
            } catch { }
            try { $res.Dispose() } catch { }
        }
        return [pscustomobject]@{ Status = $status; Body = $text; Ms = $sw.Elapsed.TotalMilliseconds; TimedOut = $timedOut }
    }
}
function Seed-State([string] $Root, [string] $OldUtc) {
    $page = '<!doctype html><html><head></head><body><article class="card kpi" id="tile-balance"><div class="big">-</div></article></body></html>'
    Write-FixtureText (Join-Path $Root 'usage\index.html') $page
    $chat = [ordered]@{
        generatedUtc = $OldUtc; serverMode = $false; mode = 'claude'; root = $Root
        chatsError = ''; codexError = ''; sidebar = @([ordered]@{ name = 'grandplan'; title = 'Grand Orchestrator'; state = 'idle'; carrier = 'claude'; lastUtc = $OldUtc; lastFrom = 'system'; lastText = 'seeded'; pending = $false; messageCount = 1 })
        board = @(); info = [ordered]@{}; orch = [ordered]@{}; summaries = [ordered]@{}; topics = $null
        deepSeekOmitted = 0; threads = [ordered]@{}
    }
    $state = [ordered]@{
        generatedUtc = $OldUtc; store = 'ok'; holds = @(); paused = $false; pausedNames = @()
        inboxNew = 0; inbox = @(); chat = $chat
        threads = [ordered]@{ grandplan = [ordered]@{ name = 'grandplan'; lastFrom = 'system'; utc = $OldUtc; lastUtc = $OldUtc; text = 'seeded'; pending = $false } }
    }
    Write-FixtureText (Join-Path $Root 'usage\serve-state.json') (ConvertTo-Json -InputObject $state -Depth 12 -Compress)
}
function Seed-GoodBalance([string] $Root, [string] $Utc, [double] $Total) {
    $record = [ordered]@{
        utc = $Utc; ok = $true; status = 'ok'; isAvailable = $true; currency = 'USD'
        total = $Total; granted = 0.0; toppedUp = $Total; error = ''
        lastSuccessUtc = $Utc; lastAttemptUtc = $Utc; lastAttemptStatus = 'ok'
    }
    Write-FixtureText (Join-Path $Root 'usage\deepseek-balance.json') ((ConvertTo-Json -InputObject $record -Depth 6 -Compress) + "`n")
}
function Start-Serve([string] $Root, [int] $Port, [hashtable] $Extra, [int] $NowSeconds = 1) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $orch + '" serve -Port ' + [string]$Port + ' -StateRoot "' + $Root + '" -NowSeconds ' + [string]$NowSeconds
    $psi.WorkingDirectory = $labRoot; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $envs = @{
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $Root 'bridge'); ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $Root 'claude')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $Root 'no-job.txt'); ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
        ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $Root 'chats-sessions'); ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $Root 'chats-projects')
    }
    foreach ($k in $envs.Keys) { $psi.EnvironmentVariables[$k] = [string]$envs[$k] }
    foreach ($k in $Extra.Keys) { $psi.EnvironmentVariables[$k] = [string]$Extra[$k] }
    $p = New-Object Diagnostics.Process; $p.StartInfo = $psi; $started = Get-Date; $null = $p.Start()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline) {
        if ($p.HasExited) { break }
        $r = Invoke-Http -Port $Port -Path '/'
        if ($r.Status -eq 200) { return [pscustomobject]@{ Process = $p; StartedAt = $started; Out = $out; Err = $err; Port = $Port } }
        Start-Sleep -Milliseconds 150
    }
    $text = ''
    if (-not $p.HasExited) { $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $started }
    try { $null = $p.WaitForExit(5000) } catch { }
    try { if ($err.Wait(2000)) { $text = $err.Result } } catch { }
    throw ('serve did not start on ' + $Port + ': ' + $text)
}
function Stop-Serve($Server) {
    if ($null -eq $Server) { return }
    try { if (-not $Server.Process.HasExited) { $null = Stop-OrchProcessTree -RootId $Server.Process.Id -StartedAfter $Server.StartedAt } } catch { }
    try { $null = $Server.Process.WaitForExit(5000) } catch { }
    try { $Server.Process.Dispose() } catch { }
}
function Get-FakeCount([string] $Root) {
    $path = Join-Path $Root 'usage\balance-fake-fetch-count.txt'
    if (-not [IO.File]::Exists($path)) { return 0 }
    return @([IO.File]::ReadAllLines($path) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
}
function Wait-Until([scriptblock] $Probe, [int] $Seconds = 20) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        try { if (& $Probe) { return $true } } catch { }
        Start-Sleep -Milliseconds 250
    }
    return $false
}
function Get-BalanceFile([string] $Root) {
    $path = Join-Path $Root 'usage\deepseek-balance.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop) } catch { return $null }
}
function Get-HistoryCount([string] $Root) {
    $path = Join-Path $Root 'usage\deepseek-balance-history.jsonl'
    if (-not [IO.File]::Exists($path)) { return 0 }
    return @([IO.File]::ReadAllLines($path) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }).Count
}
function Test-KeyInFiles([string] $Root, [string] $Key) {
    foreach ($file in @(Get-ChildItem -LiteralPath $Root -Recurse -File)) {
        try { if ([IO.File]::ReadAllText($file.FullName).Contains($Key)) { return $true } } catch { }
    }
    return $false
}
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchBalance.ps1')
$oldUtc = [DateTime]::UtcNow.AddMinutes(-20).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
$key = 'T13K-REFRESH-FAKE-KEY-NEVER-LEAK'

# 1. Active serve fetches once when due, never on GET, and does not refetch inside 5 min.
$autoState = Join-Path $script:state 'auto'
$null = New-Item -ItemType Directory -Path $autoState -Force
Seed-State $autoState $oldUtc
$autoServer = $null
try {
    $autoPort = Get-FreePort
    $autoServer = Start-Serve $autoState $autoPort @{
        ORCH_TEST_BALANCE_FETCH_MODE = 'ok'; ORCH_TEST_BALANCE_KEY = $key
        ORCH_TEST_BALANCE_FETCH_TOTAL = '33.30'; ORCH_TEST_BALANCE_FETCH_DELAY_MS = '1800'
    }
    $during = Invoke-Http -Port $autoPort -Path '/'
    Check 'GET / stays prompt while the background balance fetch is slow' ($during.Status -eq 200 -and $during.Ms -lt 2000) ("status=$($during.Status) ms=$($during.Ms)")
    $fetched = Wait-Until { (Get-FakeCount $autoState) -eq 1 } 20
    Check 'active serve performs exactly one automatic fetch when the balance is due' $fetched ("calls=" + (Get-FakeCount $autoState))
    $null = Wait-Until { $null -ne (Get-BalanceFile $autoState) -and [bool](Get-BalanceFile $autoState).ok } 20
    $balance = Get-BalanceFile $autoState
    Check 'the automatic fetch caches the current paid/total/granted numbers' ($null -ne $balance -and [bool]$balance.ok -and [double]$balance.total -eq 33.30) ([string]$balance.total)
    Check 'success records both the measurement and the attempt stamp' ([string]$balance.lastSuccessUtc -ne '' -and [string]$balance.lastAttemptUtc -ne '' -and [string]$balance.lastSuccessUtc -eq [string]$balance.utc) ('utc=' + [string]$balance.utc)
    $pageUpdated = Wait-Until { [IO.File]::Exists((Join-Path $autoState 'usage\index.html')) -and [IO.File]::ReadAllText((Join-Path $autoState 'usage\index.html')).Contains('$33.30') } 20
    Check 'the completed page shows the refreshed paid balance without a manual refresh' $pageUpdated
    for ($i = 0; $i -lt 4; $i++) { $null = Invoke-Http -Port $autoPort -Path '/'; $null = Invoke-Http -Port $autoPort -Path '/api/state'; Start-Sleep -Milliseconds 600 }
    Start-Sleep -Seconds 2
    Check 'browser-style GET polling does not fetch or refetch the balance' ((Get-FakeCount $autoState) -eq 1) ("calls=" + (Get-FakeCount $autoState))
    Check 'a second background pass inside the 5-minute interval is throttled' ((Get-FakeCount $autoState) -eq 1) ("calls=" + (Get-FakeCount $autoState))
    $view = Get-OrchBalanceView $autoState
    Check 'a fresh success is not stale and has no error' (-not [bool]$view.stale -and [string]$view.status -eq 'ok' -and [string]$view.error -eq '') ('stale=' + [string]$view.stale)
    $log = ''
    if (Test-Path (Join-Path $autoState 'usage\watch.log')) { $log = [IO.File]::ReadAllText((Join-Path $autoState 'usage\watch.log')) }
    Check 'the worker logs safe attempt/success lines without the key' ($log.Contains('balance fetch attempt') -and $log.Contains('balance fetch ok') -and -not $log.Contains($key)) 'missing or leaking log'
    Check 'no file in the served state contains the fake API key' (-not (Test-KeyInFiles $autoState $key)) 'key found'
} finally { Stop-Serve $autoServer }

# 2. Disabled config never fetches and never invents a balance record.
$offState = Join-Path $script:state 'disabled'
$null = New-Item -ItemType Directory -Path $offState -Force
Seed-State $offState $oldUtc
Write-FixtureText (Join-Path $offState 'usage\balance-config.json') '{"enabled":false,"intervalSeconds":300,"toppedUpTotalUsd":null}'
$offServer = $null
try {
    $offPort = Get-FreePort
    $offServer = Start-Serve $offState $offPort @{ ORCH_TEST_BALANCE_FETCH_MODE = 'ok'; ORCH_TEST_BALANCE_KEY = $key; ORCH_TEST_BALANCE_FETCH_TOTAL = '33.30' }
    Start-Sleep -Seconds 4
    Check 'disabled refresh performs no automatic fetch' ((Get-FakeCount $offState) -eq 0) ("calls=" + (Get-FakeCount $offState))
    Check 'disabled refresh writes no fabricated balance record' (-not [IO.File]::Exists((Join-Path $offState 'usage\deepseek-balance.json')))
    $offView = Get-OrchBalanceView $offState
    Check 'disabled refresh keeps config disabled and reports no data honestly' (-not [bool]$offView.config.enabled -and -not [bool]$offView.available) ('enabled=' + $offView.config.enabled)
} finally { Stop-Serve $offServer }

# 3. A temporary failure keeps the last good amount and timestamp, stays stale, and retries once due.
$failState = Join-Path $script:state 'failure'
$null = New-Item -ItemType Directory -Path $failState -Force
Seed-State $failState $oldUtc
Write-FixtureText (Join-Path $failState 'usage\balance-config.json') '{"enabled":true,"intervalSeconds":60,"toppedUpTotalUsd":null}'
Seed-GoodBalance $failState $oldUtc 33.30
Add-Content -LiteralPath (Join-Path $failState 'usage\deepseek-balance-history.jsonl') -Value ('{"utc":"' + $oldUtc + '","ok":true,"status":"ok","isAvailable":true,"currency":"USD","total":33.30,"granted":0,"toppedUp":33.30}')
$failServer = $null
try {
    $failPort = Get-FreePort
    $failServer = Start-Serve $failState $failPort @{
        ORCH_TEST_BALANCE_FETCH_MODE = 'fail'; ORCH_TEST_BALANCE_KEY = $key
        ORCH_TEST_BALANCE_FETCH_ERROR = ('HTTP 500 ' + $key)
    }
    $tried = Wait-Until { (Get-FakeCount $failState) -ge 1 } 20
    Check 'a due failure is attempted in the background' $tried ("calls=" + (Get-FakeCount $failState))
    $null = Wait-Until { $null -ne (Get-BalanceFile $failState) -and -not [bool](Get-BalanceFile $failState).ok } 20
    $failed = Get-BalanceFile $failState
    Check 'a failed fetch retains the last good total' ($null -ne $failed -and [double]$failed.total -eq 33.30) ([string]$failed.total)
    Check 'a failed fetch retains the last-success measurement timestamp' ([string]$failed.utc -eq $oldUtc -and [string]$failed.lastSuccessUtc -eq $oldUtc) ('utc=' + [string]$failed.utc)
    Check 'a failed fetch records the later attempt and a sanitized error' ([string]$failed.lastAttemptUtc -ne $oldUtc -and [string]$failed.error -eq 'HTTP 500' -and [string]$failed.status -eq 'error') ('attempt=' + [string]$failed.lastAttemptUtc + ' error=' + [string]$failed.error)
    $failView = Get-OrchBalanceView $failState
    Check 'a failed fetch is marked stale with the preserved amount' ([bool]$failView.stale -and [double]$failView.total -eq 33.30 -and [string]$failView.lastAttemptStatus -eq 'error') ('stale=' + [string]$failView.stale)
    Check 'a failed fetch never appends spend history' ((Get-HistoryCount $failState) -eq 1) ("lines=" + (Get-HistoryCount $failState))
    $failPage = Wait-Until { [IO.File]::Exists((Join-Path $failState 'usage\index.html')) -and [IO.File]::ReadAllText((Join-Path $failState 'usage\index.html')).Contains('$33.30') } 20
    Check 'the page keeps the last good paid amount after a failed refresh' $failPage
    Check 'no file in the failed state contains the fake API key' (-not (Test-KeyInFiles $failState $key)) 'key found'
    $failLog = ''
    if (Test-Path (Join-Path $failState 'usage\watch.log')) { $failLog = [IO.File]::ReadAllText((Join-Path $failState 'usage\watch.log')) }
    Check 'the failure is logged safely without request headers or the key' ($failLog.Contains('balance fetch failed') -and -not $failLog.Contains($key)) 'missing or leaking log'
} finally { Stop-Serve $failServer }

# 4. A retry is allowed only after the attempt interval, then records a new success.
$retryServer = $null
try {
    $record = Get-BalanceFile $failState
    if ($null -ne $record) {
        $record.lastAttemptUtc = [DateTime]::UtcNow.AddSeconds(-61).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
        Write-FixtureText (Join-Path $failState 'usage\deepseek-balance.json') ((ConvertTo-Json -InputObject $record -Depth 6 -Compress) + "`n")
    }
    $retryPort = Get-FreePort
    $before = Get-FakeCount $failState
    $retryServer = Start-Serve $failState $retryPort @{
        ORCH_TEST_BALANCE_FETCH_MODE = 'ok'; ORCH_TEST_BALANCE_KEY = $key
        ORCH_TEST_BALANCE_FETCH_TOTAL = '32.00'
    }
    $retried = Wait-Until { (Get-FakeCount $failState) -ge ($before + 1) } 20
    Check 'a due retry is attempted after the interval' $retried ("calls=" + (Get-FakeCount $failState))
    $null = Wait-Until { $null -ne (Get-BalanceFile $failState) -and [bool](Get-BalanceFile $failState).ok } 20
    $recovered = Get-BalanceFile $failState
    Check 'a successful retry records the new amount and success stamp' ($null -ne $recovered -and [bool]$recovered.ok -and [double]$recovered.total -eq 32.00 -and [string]$recovered.utc -ne $oldUtc) ([string]$recovered.total)
    Check 'a successful retry appends exactly one changed history point' ((Get-HistoryCount $failState) -eq 2) ("lines=" + (Get-HistoryCount $failState))
} finally { Stop-Serve $retryServer }

Write-Host ''
Write-Host ('balance refresh: ' + $script:passes + ' passed, ' + $script:failures + ' failed')
if ($script:failures -gt 0) { exit 1 }
exit 0
