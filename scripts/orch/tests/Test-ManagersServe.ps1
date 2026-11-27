# Test-ManagersServe.ps1 - test 8: the decisions page records only typed words.


# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\OrchProcessTree.ps1')
$script:serveStateRoots = @()
function Get-FreePort {
    $l = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $l.Start()
    $port = ([Net.IPEndPoint]$l.LocalEndpoint).Port
    $l.Stop()
    return $port
}
function Invoke-Http {
    param([int] $Port, [string] $Method, [string] $Path, [string] $Body = '', [hashtable] $Headers = @{}, [string] $HostHeader = '')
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
function Start-DecisionsServer([pscustomobject] $Case, [int] $Port) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $script:psExe
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $script:orch, 'serve', '-Port', [string]$Port, '-StateRoot', $Case.State)
    $psi.Arguments = (@($all | ForEach-Object { Quote-Arg $_ }) -join ' ')
    $psi.WorkingDirectory = $Case.Root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $vars = @{
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $Case.Root 'bridge')
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $Case.Root 'claude')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $Case.Root 'no-job.txt')
        ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
        ORCH_TEST_CHATS_SESSIONS_ROOT = (Join-Path $Case.Root 'chats-sessions')
        ORCH_TEST_CHATS_PROJECTS_ROOT = (Join-Path $Case.Root 'chats-projects')
        ORCH_FLEET_ROOT = $Case.Fleet
    }
    foreach ($k in $vars.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $pStarted = Get-Date
    $null = $p.Start()
    $script:serveStateRoots = @($script:serveStateRoots) + [string]$Case.State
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
        if (-not $p.HasExited) { $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $pStarted }
        $errText = ''
        try { if ($err.Wait(3000)) { $errText = $err.Result } } catch { }
        throw "decisions server did not start: $errText"
    }
    return [pscustomobject]@{ Process = $p; StartedAt = $pStarted; Port = $Port; Out = $out; Err = $err }
}
function Stop-DecisionsServer($Server) {
    if ($null -eq $Server) { return }
    try { if (-not $Server.Process.HasExited) { $null = Stop-OrchProcessTree -RootId $Server.Process.Id -StartedAfter $Server.StartedAt } } catch { }
    try { $null = $Server.Process.WaitForExit(5000) } catch { }
}

function Assert-NoServeLeftover {
    $roots = @($script:serveStateRoots)
    $deadline = (Get-Date).AddSeconds(5)
    $left = @()
    do {
        $left = @()
        foreach ($row in @(Get-CimInstance Win32_Process -ErrorAction SilentlyContinue)) {
            if ([int]$row.ProcessId -eq $PID) { continue }
            foreach ($root in $roots) {
                if ($root -and ([string]$row.CommandLine).IndexOf([string]$root, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                    $left += $row
                    break
                }
            }
        }
        if ($left.Count -gt 0) { Start-Sleep -Milliseconds 200 }
    } while ($left.Count -gt 0 -and (Get-Date) -lt $deadline)
    Check 'no serve or refresh worker outlives the suite' ($left.Count -eq 0) (($left | ForEach-Object { [int]$_.ProcessId }) -join ',')
}

function Test-ManagerDecisions {
    $case = New-Case 'decisions'
    $null = Invoke-Orch $case.State @('decide', 'add', 'd1', '-Question', 'May the manager answer this?', '-Options', 'yes;no', '-Actor', 'orchestrator')
    $port = Get-FreePort
    $server = $null
    try {
        $server = Start-DecisionsServer $case $port
        $page = Invoke-Http -Port $port -Method 'GET' -Path '/decisions'
        Check 'the decisions page lists the open decision and a words box' ($page.Status -eq 200 -and
            $page.Body.Contains('d1') -and $page.Body.Contains('May the manager answer this?') -and
            $page.Body.Contains('id="words"')) "status=$($page.Status)"
        $tokenMatch = [regex]::Match($page.Body, 'window\.__ORCH_CTRL__=\{"token":"([0-9a-f]{64})"')
        $token = ''
        if ($tokenMatch.Success) { $token = $tokenMatch.Groups[1].Value }
        Check 'the decisions page carries a 64-hex control token' ($token -match '^[0-9a-f]{64}$') $token
        $missing = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"decide-answer","id":"d1","words":"yes"}'
        MustDetect 'a decision POST without the token is refused' ($missing.Status -eq 403)
        $buttonOnly = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body '{"action":"decide-answer","id":"d1"}' -Headers @{ 'X-Orch-Token' = $token }
        $eventsAfterButton = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'user.say' })
        MustDetect 'a button-only request is refused' ($buttonOnly.Status -eq 400 -and $eventsAfterButton.Count -eq 0)
        Check 'a button alone records nothing and answers nothing' ($buttonOnly.Status -eq 400 -and
            $eventsAfterButton.Count -eq 0 -and $buttonOnly.Body -match 'typed words') "status=$($buttonOnly.Status) $($buttonOnly.Body)"
        $typed = 'He said "yes" — naïve façade 日本語'
        $body = ConvertTo-Json -InputObject ([ordered]@{ action = 'decide-answer'; id = 'd1'; words = $typed }) -Compress
        $answer = Invoke-Http -Port $port -Method 'POST' -Path '/api/action' -Body $body -Headers @{ 'X-Orch-Token' = $token }
        $reply = $null
        try { $reply = ConvertFrom-Json -InputObject $answer.Body -ErrorAction Stop } catch { }
        $said = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'user.say' -and [string]$_.actor -eq 'user-dashboard' })
        $answered = @(Get-Events $case.State | Where-Object { [string]$_.cmd -eq 'decide.answer' -and [string]$_.id -eq 'd1' })
        Check 'typed words are recorded verbatim with actor user-dashboard' ($answer.Status -eq 200 -and
            $said.Count -eq 1 -and [string]$said[0].words -ceq $typed -and [int]$said[0].seq -eq [int]$reply.userSeq) "status=$($answer.Status) $($answer.Body)"
        Check 'the decision is answered only after the typed words' ($answered.Count -eq 1 -and [int]$answered[0].userSeq -eq [int]$said[0].seq) ($answered | ConvertTo-Json -Depth 4)
        $open = Invoke-Http -Port $port -Method 'GET' -Path '/api/decisions'
        Check 'the answered decision is no longer open' ($open.Status -eq 200 -and $open.Body -notmatch '"id":"d1"') $open.Body
    } finally { Stop-DecisionsServer $server }
    Assert-NoServeLeftover
}
