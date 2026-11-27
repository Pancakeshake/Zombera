<#
.SYNOPSIS
    Offline tests for `orch serve`: loopback binding, token/Host/Origin checks, the
    fixed action list, pause/resume, dispatch, retry, refresh throttling and the
    test-only Host-check control.
.DESCRIPTION
    Every state root and fixture is under <LabRoot>\test-state. The server is a child
    PowerShell 5.1 process with an explicit -StateRoot and a fake launcher. Exit 0 only
    when every check passes; the server is stopped in finally.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('serve-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServe.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Get-FreePort {
    $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $l.Start()
    $port = ([Net.IPEndPoint]$l.LocalEndpoint).Port
    $l.Stop()
    return $port
}

function Invoke-Http {
    param(
        [int] $Port,
        [string] $Method,
        [string] $Path,
        [string] $Body = '',
        [hashtable] $Headers = @{},
        [string] $HostHeader = ''
    )
    $req = [System.Net.HttpWebRequest]::Create("http://127.0.0.1:$Port$Path")
    $req.Method = $Method
    $req.Timeout = 15000
    $req.ReadWriteTimeout = 15000
    $req.Proxy = $null
    $req.KeepAlive = $false
    if (-not [string]::IsNullOrWhiteSpace($HostHeader)) { $req.Host = $HostHeader }
    foreach ($k in $Headers.Keys) { $req.Headers[[string]$k] = [string]$Headers[$k] }
    if ($Body.Length -gt 0) {
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($Body)
        $req.ContentType = 'application/json'
        $req.ContentLength = $bytes.Length
        $stream = $req.GetRequestStream()
        try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    }
    try {
        $resp = $req.GetResponse()
        try {
            $reader = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)
            try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = $text }
        } finally { $resp.Dispose() }
    } catch {
        $we = $_.Exception
        if ($we -isnot [System.Net.WebException] -and $null -ne $we.InnerException) { $we = $we.InnerException }
        if ($we -is [System.Net.WebException] -and $null -ne $we.Response) {
            $resp = $we.Response
            try {
                $reader = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)
                try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
                return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = $text }
            } finally { $resp.Dispose() }
        }
        return [pscustomobject]@{ Status = 0; Body = $we.Message }
    }
}

function New-ServerVars([string] $Root, [hashtable] $Extra = @{}) {
    $vars = @{
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $Root 'bridge')
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $Root 'claude')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $Root 'no-job.txt')
        ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
        ORCH_TEST_SERVE_SKIP_HOST = ''
        # /api/state includes T13a's chat; keep that build on the fixture, not the real roots.
        ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $Root 'chats-sessions')
        ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $Root 'chats-projects')
    }
    foreach ($k in $Extra.Keys) { $vars[$k] = $Extra[$k] }
    return $vars
}

function Start-Server([string] $Root, [int] $Port, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch, 'serve', '-Port', [string]$Port, '-StateRoot', $Root)
    $psi.Arguments = (@($all | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $pStarted = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $ready = $false
    $deadline = (Get-Date).AddSeconds(35)
    while ((Get-Date) -lt $deadline) {
        if ($p.HasExited) { break }
        $r = Invoke-Http -Port $Port -Method 'GET' -Path '/api/state'
        if ($r.Status -eq 200) { $ready = $true; break }
        Start-Sleep -Milliseconds 200
    }
    if (-not $ready) {
        $errText = ''
        if (-not $p.HasExited) { $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $pStarted }
        try { if ($err.Wait(3000)) { $errText = $err.Result } } catch { }
        throw "server did not start on $Port`: $errText"
    }
    return [pscustomobject]@{ Process = $p; StartedAt = $pStarted; Out = $out; Err = $err; Port = $Port }
}

function Stop-Server($Server) {
    if ($null -eq $Server) { return }
    try { if (-not $Server.Process.HasExited) { $null = Stop-OrchProcessTree -RootId $Server.Process.Id -StartedAfter $Server.StartedAt } } catch { }
    try { $null = $Server.Process.WaitForExit(5000) } catch { }
}

function Get-ServerToken([int] $Port) {
    $r = Invoke-Http -Port $Port -Method 'GET' -Path '/'
    $m = [regex]::Match($r.Body, 'window\.__ORCH_CTRL__=\{"token":"([0-9a-f]{64})"')
    if (-not $m.Success) { throw 'served page has no control token' }
    return $m.Groups[1].Value
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $orch) + $OrchArgs + @('-StateRoot', $Root)
    $psi.Arguments = (@($all | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $null = $p.WaitForExit(120000)
    $stdout = $p.StandardOutput.ReadToEnd()
    $stderr = $p.StandardError.ReadToEnd()
    $code = -999; if ($p.HasExited) { $code = $p.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr }
}

function New-Run([string] $Root, [DateTime] $When, [int] $FakePid, [string] $Task, [string] $Summary = '') {
    $name = $When.ToString('yyyyMMdd-HHmmss', [Globalization.CultureInfo]::InvariantCulture) + '-' + $FakePid
    $folder = Assert-TestPath (Join-Path (Join-Path $Root 'bridge') $name)
    $null = New-Item -ItemType Directory -Path $folder -Force
    [IO.File]::WriteAllText((Join-Path $folder 'task.txt'), $Task, (New-Object Text.UTF8Encoding($false)))
    if (-not [string]::IsNullOrWhiteSpace($Summary)) {
        [IO.File]::WriteAllText((Join-Path $folder 'summary.txt'), $Summary, (New-Object Text.UTF8Encoding($false)))
    }
    return [pscustomobject]@{ Name = $name; Folder = $folder }
}

function Read-Events([string] $Root) {
    $path = Join-Path $Root 'events.jsonl'
    if (-not [IO.File]::Exists($path)) { return @() }
    $out = @()
    foreach ($line in [IO.File]::ReadAllLines($path, [Text.Encoding]::UTF8)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $out += (ConvertFrom-Json -InputObject $line)
    }
    return @($out)
}

function Get-InboxFiles([string] $Root) {
    $dir = Join-Path (Join-Path (Join-Path (Join-Path $Root 'artifacts') 'orch') 'dispatch') 'inbox'
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    return @(Get-ChildItem -LiteralPath $dir -Filter '*.json' -File | Sort-Object Name)
}

function Get-InboxPath([string] $Root) {
    return (Join-Path (Join-Path (Join-Path (Join-Path $Root 'artifacts') 'orch') 'dispatch') 'inbox')
}

$main = Assert-TestPath (Join-Path $StateRoot 'main')
$null = New-Item -ItemType Directory -Path $main -Force
$null = New-Item -ItemType Directory -Path (Join-Path $main 'bridge') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $main 'claude') -Force
$now = Get-Date
$stopped = New-Run $main $now.AddMinutes(-10) 910001 "# Stopped retry task`nbody"
$failed = New-Run $main $now.AddMinutes(-20) 910002 "# Failed retry task`nbody" "elapsed: 1s`nexit: 1`n"
$completed = New-Run $main $now.AddMinutes(-30) 910003 "# Completed task`nbody" "elapsed: 1s`nexit: 0`n"
$launcherMarker = Assert-TestPath (Join-Path $StateRoot 'fake-launcher-ran.txt')
$fakeLauncher = Assert-TestPath (Join-Path $StateRoot 'fake-launcher.ps1')
[IO.File]::WriteAllText($fakeLauncher, "param([string]`$Marker)`n[IO.File]::WriteAllText(`$Marker, 'ran')`n", (New-Object Text.UTF8Encoding($false)))
$baseVars = New-ServerVars $main @{ ORCH_TEST_FAKE_LAUNCHER = $fakeLauncher; ORCH_TEST_SERVE_LAUNCHER = $fakeLauncher }

$server = $null
$control = $null
$controlDetected = $false
try {
    $setEditor = Invoke-OrchCli $main @('hold', 'set', 'editor', '-Reason', 'grandplan holds the editor', '-Actor', 'grandplan')
    Check 'grandplan sets the editor hold before the dashboard runs' ($setEditor.exit -eq 0) "exit=$($setEditor.exit) $($setEditor.err)"
    $prePage = Invoke-OrchCli $main @('usage', '-Html') $baseVars
    Check 'fixture page is built before the non-blocking server starts' ($prePage.exit -eq 0 -and (Test-Path (Join-Path $main 'usage\index.html'))) "exit=$($prePage.exit) $($prePage.err)"

    $probePort = Get-FreePort
    $probe = New-OrchServeListener -Port $probePort
    try {
        $prefixes = @($probe.Prefixes)
        Check 'listener prefix is http://127.0.0.1:<port>/ only' ($prefixes.Count -eq 1 -and
            $prefixes[0] -eq "http://127.0.0.1:$probePort/" -and
            $prefixes[0] -notmatch '(\+|\*|0\.0\.0\.0|192\.168\.)') ($prefixes -join ',')
    } finally { $probe.Close() }

    $port = Get-FreePort
    $server = Start-Server $main $port $baseVars
    $token = Get-ServerToken $port
    Check 'server ready and serves a 32-byte hex token' ($token -match '^[0-9a-f]{64}$') $token
    $servedPage = Invoke-Http -Port $port -Method 'GET' -Path '/'
    Check 'served page carries the token and enables the controls' ($servedPage.Body -match '__ORCH_CTRL__=\{"token"' -and
        -not $servedPage.Body.Contains('id="serve-note"') -and
        $servedPage.Body -notmatch 'id="pause-btn"[^>]*disabled' -and
        $servedPage.Body -notmatch 'id="dispatch-send"[^>]*disabled')

    $noToken = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}'
    Check 'POST without a token is 403' ($noToken.Status -eq 403) "status=$($noToken.Status) $($noToken.Body)"
    $wrong = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = 'deadbeef' }
    Check 'POST with a wrong token is 403' ($wrong.Status -eq 403) "status=$($wrong.Status) $($wrong.Body)"
    $evilHost = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = $token } -HostHeader 'evil.example'
    Check 'Host: evil.example is 403' ($evilHost.Status -eq 403) "status=$($evilHost.Status) $($evilHost.Body)"
    $foreign = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = $token; 'Origin' = 'http://evil.example' }
    Check 'foreign Origin is 403' ($foreign.Status -eq 403) "status=$($foreign.Status) $($foreign.Body)"
    $okLocalhost = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = $token } -HostHeader "localhost:$port"
    Check 'right token and Host localhost:<port> is 200' ($okLocalhost.Status -eq 200) "status=$($okLocalhost.Status) $($okLocalhost.Body)"
    $sameOrigin = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = $token; 'Origin' = "http://127.0.0.1:$port" }
    $refreshBody = $null; try { $refreshBody = ConvertFrom-Json -InputObject $sameOrigin.Body } catch { }
    Check 'same-origin refresh reports queued, already-running or throttled without blocking' ($sameOrigin.Status -eq 200 -and $sameOrigin.Ms -lt 2000 -and $refreshBody.result -in @('queued','already-running','throttled')) "status=$($sameOrigin.Status) ms=$($sameOrigin.Ms) $($sameOrigin.Body)"
    $getFile = Invoke-Http -Port $port -Method 'GET' -Path '/events.jsonl'
    $getUsageFile = Invoke-Http -Port $port -Method 'GET' -Path '/usage/index.html'
    Check 'GET never serves a file by path' ($getFile.Status -eq 404 -and $getUsageFile.Status -eq 404) "events=$($getFile.Status) usage=$($getUsageFile.Status)"
    $postOther = Invoke-Http -Port $port -Method 'POST' -Path '/not-an-api' -Body '{"action":"refresh"}'
    $postOtherToken = Invoke-Http -Port $port -Method 'POST' -Path '/not-an-api' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = $token }
    Check 'every POST needs the token, even an unknown path' ($postOther.Status -eq 403 -and $postOtherToken.Status -eq 404) "no-token=$($postOther.Status) token=$($postOtherToken.Status)"

    $unknown = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"run-anything"}' -Headers @{ 'X-Orch-Token' = $token }
    Check 'unknown action is 400' ($unknown.Status -eq 400) "status=$($unknown.Status) $($unknown.Body)"

    $eventsPath = Join-Path $main 'events.jsonl'
    $eventsBefore = ([IO.FileInfo]$eventsPath).Length
    $inboxBefore = @(Get-InboxFiles $main).Count
    $extraFields = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"run-anything","command":"calc.exe","path":"..\\..\\x"}' -Headers @{ 'X-Orch-Token' = $token }
    $eventsAfter = ([IO.FileInfo]$eventsPath).Length
    $inboxAfter = @(Get-InboxFiles $main).Count
    Check 'command/path fields are ignored and change nothing on disk' ($extraFields.Status -eq 400 -and $eventsAfter -eq $eventsBefore -and $inboxAfter -eq $inboxBefore) "status=$($extraFields.Status) events=$eventsBefore/$eventsAfter inbox=$inboxBefore/$inboxAfter"

    $pause1 = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"pause"}' -Headers @{ 'X-Orch-Token' = $token }
    $pj = $null
    try { $pj = ConvertFrom-Json -InputObject $pause1.Body -ErrorAction Stop } catch { }
    Check 'pause is 200 and sets the three dashboard holds' ($pause1.Status -eq 200 -and $null -ne $pj -and @($pj.set).Count -eq 3 -and @($pj.set) -contains 'bridge-launch' -and @($pj.set) -contains 'blender' -and @($pj.set) -contains 'commits') "status=$($pause1.Status) $($pause1.Body)"
    $events = @(Read-Events $main)
    $dashboardSets = @($events | Where-Object { [string]$_.cmd -eq 'hold.set' -and [string]$_.actor -eq 'user-dashboard' })
    $editorSet = @($events | Where-Object { [string]$_.cmd -eq 'hold.set' -and [string]$_.name -eq 'editor' })
    Check 'pause appends hold.set with actor=user-dashboard for all three' ($dashboardSets.Count -eq 3) "count=$($dashboardSets.Count)"
    Check 'the grandplan editor hold is still actor=grandplan' ($editorSet.Count -eq 1 -and [string]$editorSet[0].actor -eq 'grandplan') ($editorSet | ConvertTo-Json -Depth 4)
    $clicks = @($events | Where-Object { [string]$_.cmd -eq 'user.click' })
    Check 'pause records a user.click with the button label' ($clicks.Count -eq 1 -and [string]$clicks[0].words -eq 'Pause all') ($clicks | ConvertTo-Json -Depth 4)

    $pause2 = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"pause"}' -Headers @{ 'X-Orch-Token' = $token }
    $pj2 = $null
    try { $pj2 = ConvertFrom-Json -InputObject $pause2.Body -ErrorAction Stop } catch { }
    Check 'a second pause skips all three already-set holds' ($pause2.Status -eq 200 -and @($pj2.set).Count -eq 0 -and @($pj2.already).Count -eq 3) "status=$($pause2.Status) $($pause2.Body)"

    $resume = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"resume"}' -Headers @{ 'X-Orch-Token' = $token }
    $rj = $null
    try { $rj = ConvertFrom-Json -InputObject $resume.Body -ErrorAction Stop } catch { }
    $keptNames = @($rj.kept | ForEach-Object { [string]$_.name })
    Check 'resume lifts the three dashboard holds' ($resume.Status -eq 200 -and @($rj.cleared).Count -eq 3 -and -not (@($rj.cleared) -contains 'editor')) "status=$($resume.Status) $($resume.Body)"
    Check 'resume keeps and names the grandplan editor hold' (@($keptNames) -contains 'editor' -and $resume.Body -match 'editor' -and $resume.Body -match 'grandplan') $resume.Body
    $statusAfterResume = Invoke-OrchCli $main @('status', '-Json')
    $stateAfterResume = $null
    try { $stateAfterResume = ConvertFrom-Json -InputObject $statusAfterResume.out.Trim() -ErrorAction Stop } catch { }
    Check 'only the editor hold remains after resume' ($null -ne $stateAfterResume -and @($stateAfterResume.holds).Count -eq 1 -and [string]@($stateAfterResume.holds)[0].name -eq 'editor') "exit=$($statusAfterResume.exit) $($statusAfterResume.out)"

    $dispatch = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"dispatch","agent":"deepseek","text":"do the thing","command":"calc.exe","path":"..\\..\\x"}' -Headers @{ 'X-Orch-Token' = $token }
    $dj = $null
    try { $dj = ConvertFrom-Json -InputObject $dispatch.Body -ErrorAction Stop } catch { }
    Check 'dispatch is 200 and says queued for GrandPlan' ($dispatch.Status -eq 200 -and $null -ne $dj -and [string]$dj.message -eq 'queued for GrandPlan') "status=$($dispatch.Status) $($dispatch.Body)"
    $files = @(Get-InboxFiles $main)
    Check 'dispatch writes exactly one inbox file' ($files.Count -eq 1) "count=$($files.Count)"
    $rec = $null
    if ($files.Count -eq 1) { try { $rec = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($files[0].FullName)) -ErrorAction Stop } catch { } }
    Check 'the inbox record keeps agent/text/time/state and no command or path' ($null -ne $rec -and [string]$rec.agent -eq 'deepseek' -and [string]$rec.text -eq 'do the thing' -and [string]$rec.state -eq 'new' -and $null -eq $rec.PSObject.Properties['command'] -and $null -eq $rec.PSObject.Properties['path']) ($rec | ConvertTo-Json -Depth 4)
    $statusInbox = Invoke-OrchCli $main @('status')
    Check 'orch status shows dispatch inbox: 1 new and the first 60 chars' ($statusInbox.exit -eq 0 -and $statusInbox.out -match 'dispatch inbox: 1 new' -and $statusInbox.out -match 'do the thing') "exit=$($statusInbox.exit) $($statusInbox.out)"
    $list = Invoke-OrchCli $main @('dispatch', 'list')
    Check 'orch dispatch list shows the queued id' ($list.exit -eq 0 -and $list.out -match [regex]::Escape([string]$dj.id) -and $list.out -match 'state=new') "exit=$($list.exit) $($list.out)"
    $take = Invoke-OrchCli $main @('dispatch', 'take', '-Id', [string]$dj.id, '-Actor', 'grandplan')
    Check 'orch dispatch take marks the request taken' ($take.exit -eq 0 -and $take.out -match 'taken') "exit=$($take.exit) $($take.err)"
    $filesAfterTake = @(Get-InboxFiles $main)
    $recAfterTake = $null
    if ($filesAfterTake.Count -eq 1) { try { $recAfterTake = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($filesAfterTake[0].FullName)) -ErrorAction Stop } catch { } }
    Check 'the inbox file is state=taken by grandplan' ($null -ne $recAfterTake -and [string]$recAfterTake.state -eq 'taken' -and [string]$recAfterTake.takenBy -eq 'grandplan') ($recAfterTake | ConvertTo-Json -Depth 4)
    $statusTaken = Invoke-OrchCli $main @('status')
    Check 'orch status shows dispatch inbox: 0 new after take' ($statusTaken.exit -eq 0 -and $statusTaken.out -match 'dispatch inbox: 0 new') "exit=$($statusTaken.exit) $($statusTaken.out)"

    $beforeRetry = @(Get-InboxFiles $main).Count
    $badRetry1 = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"retry","run":"..\\..\\x"}' -Headers @{ 'X-Orch-Token' = $token }
    $badRetry2 = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"retry","run":"20260101-000000-999999"}' -Headers @{ 'X-Orch-Token' = $token }
    $afterRetry = @(Get-InboxFiles $main).Count
    Check 'retry with ..\\..\\x is 400 and writes no file' ($badRetry1.Status -eq 400) "status=$($badRetry1.Status) $($badRetry1.Body)"
    Check 'retry with an unknown run name is 400 and writes no file' ($badRetry2.Status -eq 400 -and $afterRetry -eq $beforeRetry) "status=$($badRetry2.Status) count=$beforeRetry/$afterRetry"
    $retry = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body ('{"action":"retry","run":"' + $stopped.Name + '"}') -Headers @{ 'X-Orch-Token' = $token }
    $rtj = $null
    try { $rtj = ConvertFrom-Json -InputObject $retry.Body -ErrorAction Stop } catch { }
    Check 'retry of a stopped run is 200 and queued for GrandPlan' ($retry.Status -eq 200 -and $null -ne $rtj -and [string]$rtj.message -eq 'queued for GrandPlan' -and [string]$rtj.run -eq $stopped.Name) "status=$($retry.Status) $($retry.Body)"
    $retryFiles = @(Get-InboxFiles $main)
    $retryRec = $null
    foreach ($f in $retryFiles) {
        $candidate = $null
        try { $candidate = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($f.FullName)) -ErrorAction Stop } catch { }
        if ($null -ne $candidate -and [string]$candidate.retryOf -eq $stopped.Name) { $retryRec = $candidate; break }
    }
    Check 'retry writes a deepseek dispatch with retryOf and the task first line' ($null -ne $retryRec -and [string]$retryRec.agent -eq 'deepseek' -and [string]$retryRec.retryOf -eq $stopped.Name -and [string]$retryRec.text -eq '# Stopped retry task') ($retryRec | ConvertTo-Json -Depth 4)
    $failedRetry = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body ('{"action":"retry","run":"' + $failed.Name + '"}') -Headers @{ 'X-Orch-Token' = $token }
    $failedRec = $null
    foreach ($f in @(Get-InboxFiles $main)) {
        $candidate = $null
        try { $candidate = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($f.FullName)) -ErrorAction Stop } catch { }
        if ($null -ne $candidate -and [string]$candidate.retryOf -eq $failed.Name) { $failedRec = $candidate; break }
    }
    Check 'retry of a failed run is queued with its task first line' ($failedRetry.Status -eq 200 -and $null -ne $failedRec -and [string]$failedRec.text -eq '# Failed retry task') "status=$($failedRetry.Status) $($failedRetry.Body)"
    $beforeCompleted = @(Get-InboxFiles $main).Count
    $completedRetry = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body ('{"action":"retry","run":"' + $completed.Name + '"}') -Headers @{ 'X-Orch-Token' = $token }
    $afterCompleted = @(Get-InboxFiles $main).Count
    Check 'retry of a completed run is 400 and writes no file' ($completedRetry.Status -eq 400 -and $afterCompleted -eq $beforeCompleted) "status=$($completedRetry.Status) count=$beforeCompleted/$afterCompleted"
    $serverText = ''
    foreach ($name in @('OrchServe.ps1', 'OrchServeActions.ps1', 'OrchServeHttp.ps1', 'OrchServeDispatch.ps1')) {
        $serverText += [IO.File]::ReadAllText((Join-Path $labRoot ('scripts\orch\' + $name)))
    }
    $forbidden = [regex]::IsMatch($serverText, '(?i)(Stop-Process|Start-Process|Remove-Item|\[IO\.File\]::Delete|\[IO\.Directory\]::Delete|Unity\.exe)')
    Check 'server code never starts an editor/launcher, kills a process or deletes a file' (-not $forbidden)
    Check 'the fake launcher was never started by any action' (-not [IO.File]::Exists($launcherMarker)) $launcherMarker

    $savedSkip = $env:ORCH_TEST_SERVE_SKIP_HOST
    $env:ORCH_TEST_SERVE_SKIP_HOST = '1'
    try {
        $outside = Test-OrchServeSkipHost 'A:\Zombera'
        $inside = Test-OrchServeSkipHost $main
    } finally {
        if ($null -eq $savedSkip) { Remove-Item Env:\ORCH_TEST_SERVE_SKIP_HOST -ErrorAction SilentlyContinue }
        else { $env:ORCH_TEST_SERVE_SKIP_HOST = $savedSkip }
    }
    Check 'the Host-check test switch is ignored outside test-state' ((-not $outside) -and $inside) "outside=$outside inside=$inside"

    $controlPort = Get-FreePort
    $controlVars = New-ServerVars $main @{ ORCH_TEST_SERVE_SKIP_HOST = '1'; ORCH_TEST_FAKE_LAUNCHER = $fakeLauncher }
    $control = Start-Server $main $controlPort $controlVars
    $controlToken = Get-ServerToken $controlPort
    $controlEvil = Invoke-Http -Port $controlPort -Method 'POST' -Path '/api/action' -Body '{"action":"refresh"}' -Headers @{ 'X-Orch-Token' = $controlToken } -HostHeader 'evil.example'
    $controlDetected = ($evilHost.Status -eq 403 -and $controlEvil.Status -eq 200)
    Check 'must-detect control: skipping the Host check makes Host: evil.example pass (detected)' $controlDetected "normal=$($evilHost.Status) control=$($controlEvil.Status) $($controlEvil.Body)"
    if ($controlDetected) { Write-Host '  must-detect: the control was detected, so the Host check is active' }
} finally {
    Stop-Server $control
    Stop-Server $server
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0 -or -not $controlDetected) {
    if (-not $controlDetected) { Write-Host 'ERROR: the must-detect Host-check control was not detected.' }
    exit 1
}
exit 0
