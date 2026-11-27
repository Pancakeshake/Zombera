# Test-ServeResponsiveness.ps1 - proof that GET / and /api/state stay prompt while one
# refresh worker is slow, that the last completed snapshot is retained, and that a failed
# refresh does not replace it. Fixture-only, WinPS 5.1, isolated loopback port.
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state = Join-Path (Join-Path $labRoot 'test-state') ('serve-responsive-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $state -Force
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
function Invoke-Http([int] $Port, [string] $Method = 'GET', [string] $Path = '/', [string] $Body = '', [hashtable] $Headers = @{}) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $req = $null
    try {
        $req = [Net.HttpWebRequest]::Create('http://127.0.0.1:' + [string]$Port + $Path)
        $req.Method = $Method; $req.Timeout = 2500; $req.ReadWriteTimeout = 2500; $req.Proxy = $null
        foreach ($k in $Headers.Keys) { $req.Headers[[string]$k] = [string]$Headers[$k] }
        if ($Body -ne '') { $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($Body); $req.ContentType = 'application/json'; $req.ContentLength = $bytes.Length; $rs = $req.GetRequestStream(); $rs.Write($bytes, 0, $bytes.Length); $rs.Dispose() }
        $res = $req.GetResponse()
        $status = [int]$res.StatusCode
        try { $reader = New-Object IO.StreamReader($res.GetResponseStream()); $text = $reader.ReadToEnd(); $reader.Dispose() } finally { $res.Dispose() }
        $sw.Stop()
        return [pscustomobject]@{ Status = $status; Body = $text; Ms = $sw.Elapsed.TotalMilliseconds; TimedOut = $false }
    } catch {
        $sw.Stop()
        $status = 0; $text = $_.Exception.Message; $timedOut = $true
        $m = [regex]::Match([string]$text, '\((\d{3})\)')
        if ($m.Success) { $status = [int]$m.Groups[1].Value; $timedOut = $false }
        $res = $null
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
function Write-FixtureText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Seed-State([string] $Root, [string] $OldUtc) {
    $page = '<!doctype html><html><head></head><body><span id="pause-btn" title="stops new runs; running ones finish" disabled></span><span class="serve-note" id="serve-note">start orch serve to enable actions</span></body></html>'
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
function Start-Serve([string] $Root, [int] $Port, [hashtable] $Extra = @{}, [int] $NowSeconds = 1) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $orch + '" serve -Port ' + [string]$Port + ' -StateRoot "' + $Root + '" -NowSeconds ' + [string]$NowSeconds
    $psi.WorkingDirectory = $labRoot; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $envs = @{
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $Root 'bridge'); ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $Root 'claude')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $Root 'no-job.txt'); ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
        ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $Root 'chats-sessions'); ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $Root 'chats-projects')
        ORCH_TEST_CODEX_ROOT = (Join-Path $Root 'codex-home'); ORCH_TEST_CODEX_SESSIONS_ROOT = (Join-Path $Root 'codex-sessions')
        ORCH_TEST_DEEPSEEK_RUN_ROOTS = (Join-Path $Root 'deepseek-runs'); ORCH_DEEPSEEK_RUN_ROOTS = ''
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
function Get-WorkerStartCount([string] $Root) {
    $path = Join-Path $Root 'usage\watch.log'
    if (-not (Test-Path $path)) { return 0 }
    return @([IO.File]::ReadLines($path) | Where-Object { $_.Contains('serve refresh worker start') }).Count
}
function Get-WorkerPid([string] $Root) {
    $path = Join-Path $Root 'usage\watch.log'
    if (-not (Test-Path $path)) { return 0 }
    $line = @([IO.File]::ReadLines($path) | Where-Object { $_.Contains('serve refresh worker start') } | Select-Object -Last 1)
    if ($line.Count -eq 0) { return 0 }
    $m = [regex]::Match($line[0], 'pid=(\d+)')
    if ($m.Success) { return [int]$m.Groups[1].Value }
    return 0
}
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
$oldUtc = [DateTime]::UtcNow.AddMinutes(-6).ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
Seed-State $state $oldUtc
$sentinelPsi = New-Object Diagnostics.ProcessStartInfo
$sentinelPsi.FileName = $psExe; $sentinelPsi.Arguments = '-NoProfile -Command "Start-Sleep -Seconds 60"'
$sentinelPsi.UseShellExecute = $false; $sentinelPsi.CreateNoWindow = $true
$sentinel = New-Object Diagnostics.Process; $sentinel.StartInfo = $sentinelPsi; $sentinelStart = Get-Date; $null = $sentinel.Start()
$server = $null
try {
    $port = Get-FreePort
    $server = Start-Serve $state $port @{ ORCH_TEST_SERVE_REFRESH_DELAY_MS = '4000' }
    $token = ''
    $page = Invoke-Http -Port $port -Path '/'
    $m = [regex]::Match($page.Body, '__ORCH_CTRL__=\{"token":"([0-9a-f]{64})"')
    if ($m.Success) { $token = $m.Groups[1].Value }
    Check 'GET / is prompt while the refresh worker is busy' ($page.Status -eq 200 -and $page.Ms -lt 2000) "status=$($page.Status) ms=$($page.Ms)"
    $cached = Invoke-Http -Port $port -Path '/api/state'
    Check 'GET /api/state is prompt while the refresh worker is busy' ($cached.Status -eq 200 -and $cached.Ms -lt 2000) "status=$($cached.Status) ms=$($cached.Ms)"
    $json = $null; try { $json = ConvertFrom-Json -InputObject $cached.Body } catch { $json = $null }
    Check 'cached state returns the last completed snapshot' ($null -ne $json -and [bool]$json.snapshotAvailable -and $json.generatedUtc -eq $oldUtc) "generated=$($json.generatedUtc) available=$($json.snapshotAvailable)"
    Check 'cached state is serverMode=true and reports its age' ($null -ne $json -and [bool]$json.chat.serverMode -and [double]$json.snapshotAgeSeconds -ge 120 -and [bool]$json.snapshotStale) "serverMode=$($json.chat.serverMode) age=$($json.snapshotAgeSeconds) stale=$($json.snapshotStale)"
    $localOrigin = @{ 'X-Orch-Token' = $token; 'Origin' = ('http://127.0.0.1:' + [string]$port) }
    $manualRefresh = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers $localOrigin
    $manualRefreshBody = $null; try { $manualRefreshBody = ConvertFrom-Json -InputObject $manualRefresh.Body } catch { }
    Check 'manual refresh acknowledges an already-running owned worker promptly' ($manualRefresh.Status -eq 200 -and $manualRefresh.Ms -lt 2000 -and $manualRefreshBody.result -eq 'already-running') "status=$($manualRefresh.Status) ms=$($manualRefresh.Ms) body=$($manualRefresh.Body)"
    $afterManualGet = Invoke-Http -Port $port -Path '/api/state'
    Check 'state GET remains responsive after manual refresh acknowledgement' ($afterManualGet.Status -eq 200 -and $afterManualGet.Ms -lt 2000) "status=$($afterManualGet.Status) ms=$($afterManualGet.Ms)"
    $pauseDuringRefresh = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"pause"}' -Headers $localOrigin
    Check 'pause action remains responsive while refresh work is in the child' ($pauseDuringRefresh.Status -eq 200 -and $pauseDuringRefresh.Ms -lt 2000) "status=$($pauseDuringRefresh.Status) ms=$($pauseDuringRefresh.Ms)"
    Start-Sleep -Milliseconds 1800
    $starts = Get-WorkerStartCount $state
    Check 'only one refresh worker starts while the first is busy' ($starts -eq 1) "starts=$starts"
    $workerPid = Get-WorkerPid $state
    $fresh = $false; $deadline = (Get-Date).AddSeconds(20)
    while ((Get-Date) -lt $deadline) {
        $r = Invoke-Http -Port $port -Path '/api/state'
        try { $j = ConvertFrom-Json -InputObject $r.Body; if ([string]$j.generatedUtc -ne $oldUtc -and [bool]$j.snapshotAvailable) { $fresh = $true; break } } catch { }
        Start-Sleep -Milliseconds 500
    }
    Check 'the worker eventually adopts a fresh completed snapshot' $fresh
    Check 'the real fresh snapshot round-trips with honest recent age' ($fresh -and [bool]$j.snapshotAvailable -and [bool]$j.chat.serverMode -and [double]$j.snapshotAgeSeconds -lt 120 -and -not [bool]$j.snapshotStale) "available=$($j.snapshotAvailable) age=$($j.snapshotAgeSeconds) stale=$($j.snapshotStale)"
    $noToken = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}'
    $foreign = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = $token; 'Origin' = 'http://evil.example' }
    $valid = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"pause"}' -Headers @{ 'X-Orch-Token' = $token; 'Origin' = ('http://127.0.0.1:' + [string]$port) }
    for ($i = 0; $i -lt 5 -and $valid.Status -eq 409; $i++) { Start-Sleep -Milliseconds 600; $valid = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"pause"}' -Headers @{ 'X-Orch-Token' = $token; 'Origin' = ('http://127.0.0.1:' + [string]$port) } }
    Check 'POST token and Origin checks remain enforced' ($noToken.Status -eq 403 -and $foreign.Status -eq 403 -and $valid.Status -eq 200) "no=$($noToken.Status) foreign=$($foreign.Status) valid=$($valid.Status)"
    $events = Join-Path $state 'events.jsonl'
    $sayCount = 0
    if (Test-Path $events) { foreach ($line in [IO.File]::ReadLines($events)) { if ($line.Contains('"user.say"')) { $sayCount++ } } }
    Check 'API checks create no fake user.say' ($sayCount -eq 0) "user.say=$sayCount"
} finally {
    Stop-Serve $server
    Start-Sleep -Milliseconds 800
    if ($workerPid -gt 0) { Check 'the refresh worker is gone after server shutdown' (-not (Get-Process -Id $workerPid -ErrorAction SilentlyContinue)) "pid=$workerPid" }
    Check 'an unrelated sentinel survives server/worker cleanup' (-not $sentinel.HasExited)
    if (-not $sentinel.HasExited) { $null = Stop-OrchProcessTree -RootId $sentinel.Id -StartedAfter $sentinelStart }
}

# Collector actions and POST are serialized; GET stays responsive while the collector holds.
$lockState = Join-Path $script:state 'lock-state'
$null = New-Item -ItemType Directory -Path $lockState -Force
Seed-State $lockState $oldUtc
$lockServer = $null
try {
    $lockPort = Get-FreePort
    $lockServer = Start-Serve $lockState $lockPort @{ ORCH_TEST_SERVE_COLLECT_HOLD_MS = '3000'; ORCH_TEST_SERVE_REFRESH_DELAY_MS = '0' } 60
    $lockPage = Invoke-Http -Port $lockPort -Path '/'
    $lockToken = ''; $lm = [regex]::Match($lockPage.Body, '__ORCH_CTRL__=\{"token":"([0-9a-f]{64})"'); if ($lm.Success) { $lockToken = $lm.Groups[1].Value }
    $held = $false; $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline) {
        $log = ''; if (Test-Path (Join-Path $lockState 'usage\watch.log')) { $log = [IO.File]::ReadAllText((Join-Path $lockState 'usage\watch.log')) }
        if ($log.Contains('serve action lock held collector')) { $held = $true; break }
        Start-Sleep -Milliseconds 200
    }
    Check 'the refresh collector takes the action lock' $held
    $busy = Invoke-Http -Port $lockPort -Method 'POST' -Path '/api/action' -Body '{"action":"pause"}' -Headers @{ 'X-Orch-Token' = $lockToken }
    Check 'a POST cannot overlap the collector and gets an honest busy reply' ($busy.Status -eq 409 -and $busy.Body.Contains('action busy')) "status=$($busy.Status) $($busy.Body)"
    $still = Invoke-Http -Port $lockPort -Path '/api/state'
    Check 'GET stays prompt while the collector lock is busy' ($still.Status -eq 200 -and $still.Ms -lt 2000) "status=$($still.Status) ms=$($still.Ms)"
    $after = $null; $releaseDeadline = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $releaseDeadline) {
        $after = Invoke-Http -Port $lockPort -Method 'POST' -Path '/api/action' -Body '{"action":"pause"}' -Headers @{ 'X-Orch-Token' = $lockToken }
        if ($after.Status -eq 200) { break }
        if ($after.Status -ne 409) { break }
        Start-Sleep -Milliseconds 200
    }
    Check 'the same POST succeeds after the collector releases the lock' ($null -ne $after -and $after.Status -eq 200) "status=$($after.Status) $($after.Body)"
} finally { Stop-Serve $lockServer }

# Missing snapshot is honest, not a fabricated zero/success.
$emptyState = Join-Path $script:state 'empty-state'
$null = New-Item -ItemType Directory -Path (Join-Path $emptyState 'usage') -Force
Write-FixtureText (Join-Path $emptyState 'usage\index.html') '<html><body>empty fixture</body></html>'
$emptyServer = $null
try {
    $emptyPort = Get-FreePort
    $emptyServer = Start-Serve $emptyState $emptyPort
    $e = Invoke-Http -Port $emptyPort -Path '/api/state'
    $ej = $null; try { $ej = ConvertFrom-Json -InputObject $e.Body } catch { }
    Check 'a missing snapshot returns 200 with an honest unavailable state' ($e.Status -eq 200 -and -not [bool]$ej.snapshotAvailable -and $ej.chat.chatsError -match 'unavailable') "status=$($e.Status) available=$($ej.snapshotAvailable) error=$($ej.chat.chatsError)"
} finally { Stop-Serve $emptyServer }

# Failure retention: a failed refresh must not replace the last good snapshot.
$failState = Join-Path $script:state 'fail-state'
$null = New-Item -ItemType Directory -Path $failState -Force
Seed-State $failState $oldUtc
$failServer = $null
try {
    $failPort = Get-FreePort
    $failServer = Start-Serve $failState $failPort @{ ORCH_TEST_SERVE_REFRESH_FAIL = '1'; ORCH_TEST_SERVE_REFRESH_DELAY_MS = '0' }
    Start-Sleep -Milliseconds 4000
    $r = Invoke-Http -Port $failPort -Path '/api/state'
    $j = $null; try { $j = ConvertFrom-Json -InputObject $r.Body } catch { }
    Check 'a failed refresh retains the last good snapshot' ($r.Status -eq 200 -and $j.generatedUtc -eq $oldUtc -and [bool]$j.snapshotAvailable) "status=$($r.Status) generated=$($j.generatedUtc)"
    $log = ''
    $logPath = Join-Path $failState 'usage\watch.log'
    $deadline = (Get-Date).AddSeconds(10)
    while ((Get-Date) -lt $deadline) {
        if (Test-Path $logPath) { $log = [IO.File]::ReadAllText($logPath) }
        if ($log.Contains('serve refresh failed') -or $log.Contains('serve refresh worker exit=1')) { break }
        Start-Sleep -Milliseconds 200
    }
    Check 'a failed refresh is logged honestly' ($log.Contains('serve refresh failed') -or $log.Contains('serve refresh worker exit=1')) 'missing failure log'
} finally { Stop-Serve $failServer }

# Must-detect control: a deliberate in-request stall is visible to this test harness.
$badState = Join-Path $script:state 'bad-state'
$null = New-Item -ItemType Directory -Path $badState -Force
Seed-State $badState $oldUtc
$badServer = $null
try {
    $badPort = Get-FreePort
    $badServer = Start-Serve $badState $badPort @{ ORCH_TEST_SERVE_STATE_STALL_MS = '3000' }
    $bad = Invoke-Http -Port $badPort -Path '/api/state'
    Check 'must-detect: a stalled state endpoint is caught' ($bad.TimedOut -or $bad.Ms -ge 2500) "timedOut=$($bad.TimedOut) ms=$($bad.Ms)"
} finally { Stop-Serve $badServer }

Write-Host ''
Write-Host ('serve responsiveness: ' + $script:passes + ' passed, ' + $script:failures + ' failed')
if ($script:failures -gt 0) { exit 1 }
exit 0
