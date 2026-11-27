# WorkflowAcceptance.helpers.ps1 - lab-only infrastructure for the connected acceptance suite.
# Windows PowerShell 5.1. Every write stays under the lab test-state; no live call is made.

function Save-WfText([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, [string]$Text, (New-Object Text.UTF8Encoding($false)))
}
function Save-WfJson([string] $Path, $Value) { Save-WfText $Path ((ConvertTo-Json -InputObject $Value -Depth 12) + "`n") }
function Read-WfJson([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop) } catch { return $null }
}
function Get-WfSha([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return '' }
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}
function Get-WfFingerprint([string[]] $Paths) {
    $rows = @()
    foreach ($path in @($Paths | Sort-Object -Unique)) {
        if ([IO.File]::Exists($path)) { $rows += ((Get-WfSha $path) + '  ' + $path) }
        else { $rows += ('MISSING  ' + $path) }
    }
    return ($rows -join "`n")
}
function Assert-WfUnderState([string] $Root, [string] $Path) {
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $full = [IO.Path]::GetFullPath($Path)
    if (-not ($full.Equals($rootFull, [StringComparison]::OrdinalIgnoreCase) -or $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase))) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
function Test-WfProcessCreationIdentity {
    param([int] $ExpectedPid, [datetime] $ExpectedCreatedUtc, [int] $ObservedPid, [datetime] $ObservedCreatedUtc)
    return ($ExpectedPid -gt 0 -and $ObservedPid -eq $ExpectedPid -and
        $ExpectedCreatedUtc.Kind -eq [DateTimeKind]::Utc -and $ObservedCreatedUtc.Kind -eq [DateTimeKind]::Utc -and
        $ExpectedCreatedUtc.Ticks -eq $ObservedCreatedUtc.Ticks)
}
function Get-WfObservedProcessCreatedUtc([int] $ProcessId) {
    $row = Get-CimInstance Win32_Process -Filter ("ProcessId=" + [string]$ProcessId) -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $row) { return $null }
    try { return (ConvertTo-OrchProcessTreeTime $row.CreationDate) } catch { return $null }
}
function Get-WfProcessStartUtc([int] $ProcessId) {
    try { return (Get-Process -Id $ProcessId -ErrorAction Stop).StartTime.ToUniversalTime() } catch { return $null }
}
function Wait-WfObservedProcessCreatedUtc($Process, [int] $TimeoutMs = 2000) {
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    do {
        $created = Get-WfObservedProcessCreatedUtc ([int]$Process.Id)
        if ($null -ne $created) { return $created }
        try { if ($Process.HasExited) { return $null } } catch { return $null }
        Start-Sleep -Milliseconds 25
    } while ($deadline.ElapsedMilliseconds -lt $TimeoutMs)
    return $null
}
function Test-WfHeldProcessIdentity($Process, [datetime] $CreatedUtc) {
    if ($null -eq $Process) { return $false }
    try { if ($Process.HasExited) { return $false } } catch { return $false }
    $observed = Get-WfObservedProcessCreatedUtc ([int]$Process.Id)
    if ($null -eq $observed) { return $false }
    return (Test-WfProcessCreationIdentity -ExpectedPid ([int]$Process.Id) -ExpectedCreatedUtc $CreatedUtc -ObservedPid ([int]$Process.Id) -ObservedCreatedUtc $observed)
}
function Test-WfCaptureProcessLive($Capture) {
    if ($null -eq $Capture -or [int]$Capture.pid -le 0) { return $false }
    $expected = [datetime]::MinValue
    try { $expected = [datetime]::Parse([string]$Capture.creationUtc, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind) } catch { return $false }
    if ($expected.Kind -ne [DateTimeKind]::Utc) { return $false }
    $deadline = [Diagnostics.Stopwatch]::StartNew()
    do {
        $observed = Get-WfProcessStartUtc ([int]$Capture.pid)
        if ($null -ne $observed) { return (Test-WfProcessCreationIdentity ([int]$Capture.pid) $expected ([int]$Capture.pid) $observed) }
        Start-Sleep -Milliseconds 25
    } while ($deadline.ElapsedMilliseconds -lt 1000)
    return $false
}
function Stop-WfOwnedProcessTree($Process, [datetime] $CreatedUtc, [datetime] $StartedAfter) {
    if (-not (Test-WfHeldProcessIdentity $Process $CreatedUtc)) { throw 'workflow acceptance: refusing to stop a process without the held creation identity' }
    return @(Stop-OrchProcessTree -RootId ([int]$Process.Id) -StartedAfter $StartedAfter)
}
function Get-WfFreePort {
    $listener = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $listener.Start(); $port = ([Net.IPEndPoint]$listener.LocalEndpoint).Port; $listener.Stop(); return $port
}
function Invoke-WfHttp {
    param([int] $Port, [string] $Method, [string] $Path, [string] $Body = '', [hashtable] $Headers = @{}, [int] $TimeoutMs = 60000)
    if (Get-Command Assert-WorkflowAcceptanceHttpBaseUri -ErrorAction SilentlyContinue) { $null = Assert-WorkflowAcceptanceHttpBaseUri ('http://127.0.0.1:' + [string]$Port) }
    $req = [System.Net.HttpWebRequest]::Create("http://127.0.0.1:$Port$Path")
    $req.Method = $Method; $req.Timeout = $TimeoutMs; $req.ReadWriteTimeout = $TimeoutMs; $req.Proxy = $null; $req.KeepAlive = $false
    foreach ($k in $Headers.Keys) { $req.Headers[[string]$k] = [string]$Headers[$k] }
    if ($Body.Length -gt 0) {
        $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes($Body)
        $req.ContentType = 'application/json'; $req.ContentLength = $bytes.Length
        $stream = $req.GetRequestStream(); try { $stream.Write($bytes, 0, $bytes.Length) } finally { $stream.Dispose() }
    }
    try {
        $resp = $req.GetResponse(); $code = [int]$resp.StatusCode
        try { $reader = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8); try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() } }
        finally { $resp.Dispose() }
        return [pscustomobject]@{ Status = $code; Body = $text }
    } catch {
        $we = $_.Exception
        if ($we -isnot [Net.WebException] -and $null -ne $we.InnerException) { $we = $we.InnerException }
        if ($we -is [Net.WebException] -and $null -ne $we.Response) {
            $resp = $we.Response; $code = [int]$resp.StatusCode
            try { $reader = New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8); try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() } }
            finally { $resp.Dispose() }
            return [pscustomobject]@{ Status = $code; Body = $text }
        }
        return [pscustomobject]@{ Status = 0; Body = [string]$we.Message }
    }
}
function Quote-WfArg([string] $Value) { if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }; return $Value }
function Start-WfCliProcess {
    param([string] $Exe, [string[]] $Arguments, [string] $WorkDir, [hashtable] $Env = @{}, [int] $TimeoutMs = 180000, [bool] $CaptureOutput = $true)
    $exeFull = [IO.Path]::GetFullPath($Exe)
    if ($script:WfAllowedExe.Count -gt 0 -and -not (@($script:WfAllowedExe) -contains $exeFull)) { throw "acceptance boundary: executable is not pinned/allowlisted: $exeFull" }
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $exeFull; $psi.Arguments = (($Arguments | ForEach-Object { Quote-WfArg ([string]$_) }) -join ' ')
    $psi.WorkingDirectory = $WorkDir; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $CaptureOutput; $psi.RedirectStandardOutput = $CaptureOutput; $psi.RedirectStandardError = $CaptureOutput
    foreach ($k in $Env.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Env[$k] }
    $p = New-Object Diagnostics.Process; $p.StartInfo = $psi; $started = (Get-Date).ToUniversalTime()
    $null = $p.Start(); $originalHandle = $p.Handle; $createdUtc = Wait-WfObservedProcessCreatedUtc $p
    if ($CaptureOutput) { $p.StandardInput.Close() }
    if ($null -eq $createdUtc) { if ($p.HasExited) { $createdUtc = $p.StartTime.ToUniversalTime() } else { throw 'workflow acceptance: started child identity could not be read; refusing unsafe cleanup' } }
    $out = if ($CaptureOutput) { $p.StandardOutput.ReadToEndAsync() } else { $null }
    $err = if ($CaptureOutput) { $p.StandardError.ReadToEndAsync() } else { $null }
    if (-not $p.WaitForExit($TimeoutMs)) {
        try { Stop-WfOwnedProcessTree $p $createdUtc $started | Out-Null } catch { }
        throw 'workflow acceptance: a bound child did not finish'
    }
    if ($CaptureOutput) { $null = $p.WaitForExit(1000) }
    return [pscustomobject]@{ Exit = $p.ExitCode; Out = $(if($CaptureOutput){$out.Result}else{''}); Err = $(if($CaptureOutput){$err.Result}else{''}); CreatedUtc = $createdUtc; StartedAfter = $started }
}
function Start-WfServer {
    param($Ctx)
    $port = Get-WfFreePort
    if (Get-Command Assert-WorkflowAcceptanceHttpBaseUri -ErrorAction SilentlyContinue) { $null = Assert-WorkflowAcceptanceHttpBaseUri ('http://127.0.0.1:' + [string]$port) }
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $Ctx.PsExe
    $args = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $Ctx.Orch, 'serve', '-Port', [string]$port, '-StateRoot', $Ctx.StateRoot)
    $psi.Arguments = (($args | ForEach-Object { Quote-WfArg $_ }) -join ' ')
    $psi.WorkingDirectory = $Ctx.LabRoot; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in $Ctx.Env.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$Ctx.Env[$k] }
    $p = New-Object Diagnostics.Process; $p.StartInfo = $psi; $started = (Get-Date).ToUniversalTime(); $null = $p.Start(); $originalHandle = $p.Handle; $createdUtc = Wait-WfObservedProcessCreatedUtc $p; $p.StandardInput.Close()
    if ($null -eq $createdUtc) { if ($p.HasExited) { $createdUtc = $p.StartTime.ToUniversalTime() } else { throw 'workflow acceptance: started server identity could not be read; refusing unsafe cleanup' } }
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    $ready = $false; $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        if ($p.HasExited) { break }
        $r = Invoke-WfHttp -Port $port -Method 'GET' -Path '/api/state' -TimeoutMs 5000
        if ($r.Status -eq 200) { $ready = $true; break }
        Start-Sleep -Milliseconds 300
    }
    if (-not $ready) {
        try { Stop-WfOwnedProcessTree $p $createdUtc $started | Out-Null } catch { }
        $text = ''; try { if ($err.Wait(3000)) { $text = [string]$err.Result } } catch { }
        throw ("workflow acceptance: serve did not become ready: " + $text)
    }
    return [pscustomobject]@{ Process = $p; CreatedUtc = $createdUtc; StartedAfter = $started; Port = $port; Out = $out; Err = $err }
}
function Stop-WfServer {
    param($Ctx)
    $server = $Ctx.Server
    if ($null -eq $server) { return [pscustomobject]@{ ok = $false; errors = @('no server was started'); stopped = @(); survivors = @(); tree = @() } }
    $errors = @(); $tree = @()
    $owned = Test-WfHeldProcessIdentity $server.Process $server.CreatedUtc
    if (-not $owned) { $errors += 'held server process is exited or its current creation identity differs' }
    try { if ($owned) { $tree = @(Get-OrchProcessTree -RootId $server.Process.Id -StartedAfter $server.StartedAfter) } }
    catch { $errors += ('tree enumeration failed: ' + $_.Exception.Message) }
    if (-not $server.Process.HasExited -and $tree.Count -eq 0) { $errors += 'tree enumeration returned empty for a live server root' }
    $stopped = @()
    try { if ($owned) { $stopped = @(Stop-WfOwnedProcessTree $server.Process $server.CreatedUtc $server.StartedAfter) } }
    catch { $errors += ('tree stop failed: ' + $_.Exception.Message) }
    $exited = $false
    try { $exited = [bool]$server.Process.WaitForExit(8000) } catch { $errors += ('WaitForExit failed: ' + $_.Exception.Message) }
    if (-not $exited) { $errors += 'server root did not exit within 8s' }
    $survivors = @()
    foreach ($row in @($tree)) {
        $id = [int]$row.ProcessId
        try {
            $live = Get-CimInstance Win32_Process -Filter ("ProcessId=" + [string]$id) -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($null -ne $live -and (ConvertTo-OrchProcessTreeTime $live.CreationDate) -eq (ConvertTo-OrchProcessTreeTime $row.CreationDate)) { $survivors += $id }
        } catch { $errors += ('survivor check failed for ' + [string]$id) }
    }
    if ($owned -and -not $server.Process.WaitForExit(1) -and $survivors -notcontains $server.Process.Id) { $survivors += [int]$server.Process.Id }
    if ($survivors.Count -gt 0) { $errors += ('live survivors: ' + (($survivors | ForEach-Object { [string]$_ }) -join ',')) }
    return [pscustomobject]@{ ok = ($errors.Count -eq 0); errors = @($errors); stopped = @($stopped); survivors = @($survivors); tree = @($tree | ForEach-Object { [int]$_.ProcessId }) }
}
function Get-WfToken {
    param([int] $Port)
    $page = Invoke-WfHttp -Port $Port -Method 'GET' -Path '/'
    $m = [regex]::Match($page.Body, 'window\.__ORCH_CTRL__=\{"token":"([0-9a-f]{64})"')
    if (-not $m.Success) { throw 'workflow acceptance: served page has no control token' }
    return $m.Groups[1].Value
}
function Invoke-WfOrch {
    param($Ctx, [string[]] $Arguments, [int] $TimeoutMs = 180000, [bool] $CaptureOutput = $true)
    $all = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $Ctx.Orch) + $Arguments + @('-StateRoot', $Ctx.StateRoot)
    return (Start-WfCliProcess -Exe $Ctx.PsExe -Arguments $all -WorkDir $Ctx.LabRoot -Env $Ctx.Env -TimeoutMs $TimeoutMs -CaptureOutput $CaptureOutput)
}
function Invoke-WfRefresh {
    param($Ctx, [int] $TimeoutMs = 180000)
    return (Invoke-WfOrch -Ctx $Ctx -Arguments @('serve', '-RefreshOnly', 'true') -TimeoutMs $TimeoutMs -CaptureOutput $false)
}
function Wait-WfStateChat {
    param($Ctx, [int] $TimeoutMs = 90000)
    $deadline = (Get-Date).AddMilliseconds($TimeoutMs)
    $last = $null
    while ((Get-Date) -lt $deadline) {
        $r = Invoke-WfHttp -Port $Ctx.Server.Port -Method 'GET' -Path '/api/state' -TimeoutMs 10000
        $j = $null; try { $j = ConvertFrom-Json -InputObject $r.Body -ErrorAction Stop } catch { }
        if ($null -ne $j -and $null -ne $j.chat -and $null -ne $j.chat.orchestrator -and [string]::IsNullOrWhiteSpace([string]$j.chat.chatsError)) { return $j }
        $last = $j
        $null = Invoke-WfRefresh -Ctx $Ctx -TimeoutMs 120000
        Start-Sleep -Milliseconds 300
    }
    throw 'workflow acceptance: the production chat snapshot never became complete'
}
function Get-WfThreadMessages {
    param($Ctx, [string] $Name, [int] $Last = 80)
    $r = Invoke-WfHttp -Port $Ctx.Server.Port -Method 'GET' -Path ('/api/thread?name=' + [Uri]::EscapeDataString($Name) + '&last=' + [string]$Last)
    if ($r.Status -ne 200) { return @() }
    try { return @((ConvertFrom-Json -InputObject $r.Body).messages) } catch { return @() }
}
function Get-WfProgress {
    param($Ctx, [string] $Name)
    $r = Invoke-WfHttp -Port $Ctx.Server.Port -Method 'GET' -Path ('/api/progress?name=' + [Uri]::EscapeDataString($Name) + '&last=40') -Headers @{ 'X-Orch-Token' = $Ctx.Token }
    if ($r.Status -ne 200) { return $null }
    try { return (ConvertFrom-Json -InputObject $r.Body) } catch { return $null }
}
function Get-WfJobs {
    param($Ctx, [string] $Name)
    $r = Invoke-WfHttp -Port $Ctx.Server.Port -Method 'GET' -Path ('/api/chat-jobs?name=' + [Uri]::EscapeDataString($Name) + '&last=20') -Headers @{ 'X-Orch-Token' = $Ctx.Token }
    if ($r.Status -ne 200) { return @() }
    try { return @((ConvertFrom-Json -InputObject $r.Body).jobs) } catch { return @() }
}
function Get-WfCaptures {
    param($Ctx)
    $dir = Join-Path $Ctx.StateRoot 'captures'
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    $out = @()
    foreach ($file in @(Get-ChildItem -LiteralPath $dir -Filter 'capture-*.json' -File | Sort-Object Name)) { $out += (Read-WfJson $file.FullName) }
    return @($out | Where-Object { $null -ne $_ })
}
function Wait-WfCapture {
    param($Ctx, [string] $Role, [string] $Nonce, [int] $TimeoutMs = 120000)
    $deadline = (Get-Date).AddMilliseconds($TimeoutMs)
    while ((Get-Date) -lt $deadline) {
        $hit = @(Get-WfCaptures $Ctx | Where-Object { [string]$_.role -eq $Role -and [string]$_.nonce -eq $Nonce })
        if ($hit.Count -gt 0) { return $hit }
        Start-Sleep -Milliseconds 300
    }
    return @()
}
function Get-WfHttpBytes {
    param([int] $Port, [string] $Path, [int] $TimeoutMs = 30000)
    if (Get-Command Assert-WorkflowAcceptanceHttpBaseUri -ErrorAction SilentlyContinue) { $null = Assert-WorkflowAcceptanceHttpBaseUri ('http://127.0.0.1:' + [string]$Port) }
    $req = [System.Net.HttpWebRequest]::Create("http://127.0.0.1:$Port$Path")
    $req.Method = 'GET'; $req.Timeout = $TimeoutMs; $req.ReadWriteTimeout = $TimeoutMs; $req.Proxy = $null; $req.KeepAlive = $false
    try {
        $resp = $req.GetResponse()
        try {
            $memory = New-Object IO.MemoryStream
            $stream = $resp.GetResponseStream()
            try { $stream.CopyTo($memory) } finally { $stream.Dispose() }
            $bytes = $memory.ToArray(); $memory.Dispose()
            return [pscustomobject]@{ Status = [int]$resp.StatusCode; Bytes = $bytes; ContentType = [string]$resp.ContentType; Length = [long]$resp.ContentLength }
        } finally { $resp.Dispose() }
    } catch {
        $we = $_.Exception
        return [pscustomobject]@{ Status = 0; Bytes = [byte[]]@(); ContentType = ''; Length = 0; Error = $we.Message }
    }
}
function Wait-WfRefreshUntil {
    param($Ctx, [scriptblock] $Condition, [int] $TimeoutMs = 180000, [int] $RefreshEveryMs = 4000)
    $watch = [Diagnostics.Stopwatch]::StartNew(); $lastRefresh = -999999
    while ($watch.ElapsedMilliseconds -lt $TimeoutMs) {
        if (& $Condition) { return $true }
        if (($watch.ElapsedMilliseconds - $lastRefresh) -ge $RefreshEveryMs) {
            try { $null = Invoke-WfRefresh -Ctx $Ctx -TimeoutMs ([Math]::Min(120000, $TimeoutMs)) } catch { }
            $lastRefresh = $watch.ElapsedMilliseconds
        }
        Start-Sleep -Milliseconds 350
    }
    return $false
}
function Get-WfCaseJoins {
    param($Ctx, [string] $Nonce, [string] $WorkerThread, [string] $ClientSendId)
    $grand = @(Get-WfThreadMessages $Ctx 'grandplan')
    $user = @($grand | Where-Object { [string]$_.from -eq 'user' -and [string]$_.clientSendId -eq $ClientSendId })
    $captures = @(Get-WfCaptures $Ctx)
    $orch = @($captures | Where-Object { [string]$_.role -eq 'orchestrator' -and [string]$_.nonce -eq $Nonce })
    $worker = @($captures | Where-Object { [string]$_.role -eq 'worker' -and [string]$_.nonce -eq $Nonce })
    $workerMessages = @(Get-WfThreadMessages $Ctx $WorkerThread)
    $pending = @($workerMessages | Where-Object { [string]$_.from -eq 'grandplan' -and [string]$_.role -eq 'worker' })
    $results = @($workerMessages | Where-Object { [string]$_.sourceId -match '^(run:|run-failed:)' })
    $jobs = @(Get-WfJobs $Ctx $WorkerThread)
    $orchReply = @()
    if ($orch.Count -gt 0) { $orchReply = @($grand | Where-Object { [string]$_.sourceId -eq ('run:' + [string]$orch[0].runDir) }) }
    return [pscustomobject]@{ user = $user; grand = $grand; captures = $captures; orch = $orch; worker = $worker
        workerMessages = $workerMessages; pending = $pending; results = $results; jobs = $jobs; orchReply = $orchReply }
}
function Wait-WfResultMessage {
    param($Ctx, [string] $Name, [int] $Expected = 1, [int] $TimeoutMs = 180000)
    $deadline = (Get-Date).AddMilliseconds($TimeoutMs)
    while ((Get-Date) -lt $deadline) {
        $messages = @(Get-WfThreadMessages $Ctx $Name)
        $result = @($messages | Where-Object { [string]$_.sourceId -match '^(run:|run-failed:)' })
        if ($result.Count -ge $Expected) { return [pscustomobject]@{ messages = $messages; results = $result } }
        Start-Sleep -Milliseconds 500
    }
    return [pscustomobject]@{ messages = @(Get-WfThreadMessages $Ctx $Name); results = @() }
}
function Invoke-WfNode {
    param($Ctx, [string] $Mode, [hashtable] $Scenario, [int] $TimeoutMs = 180000)
    $scenario.baseUrl = 'http://127.0.0.1:' + [string]$Ctx.Server.Port
    $scenario.token = $Ctx.Token
    $scenario.clientPath = $Ctx.GeneratedClient
    $scenario.mode = $Mode
    $n = [int]$Ctx.NodeRuns + 1; $Ctx.NodeRuns = $n
    $scenarioPath = Join-Path $Ctx.ClientDir ('scenario-' + $Mode + '-' + [string]$n + '.json')
    $outPath = Join-Path $Ctx.ClientDir ('result-' + $Mode + '-' + [string]$n + '.json')
    Save-WfJson $scenarioPath $Scenario
    $run = Start-WfCliProcess -Exe $Ctx.NodeExe -Arguments @($Ctx.ClientScript, $scenarioPath, $outPath) -WorkDir $Ctx.LabRoot -Env $Ctx.NodeEnv -TimeoutMs $TimeoutMs
    $result = Read-WfJson $outPath
    if ($null -eq $result) { throw ("workflow acceptance: Node client produced no result (exit=$($run.Exit)): " + [string]$run.Err) }
    $result | Add-Member -NotePropertyName exit -NotePropertyValue ([int]$run.Exit) -Force
    $result | Add-Member -NotePropertyName stderr -NotePropertyValue ([string]$run.Err) -Force
    return $result
}
function New-WfCase {
    param([string] $Id, [string] $Title)
    return [pscustomobject]@{ id = $Id; title = $Title; status = 'running'; checks = @(); startedUtc = (Get-Date).ToUniversalTime().ToString('o'); durationMs = 0; joins = [ordered]@{}; blocked = @() }
}
function Set-WfCaseResult {
    param($Ctx, $Case)
    for ($i = 0; $i -lt @($Ctx.Cases).Count; $i++) {
        if ([string]$Ctx.Cases[$i].id -eq [string]$Case.id) { $Ctx.Cases[$i] = $Case; return $Case }
    }
    $Ctx.Cases += $Case
    return $Case
}
function Get-WfStageStatus {
    param($Case, [string[]] $Patterns)
    $checks = @($Case.checks | Where-Object { $name = [string]$_.name; @($Patterns | Where-Object { $name -match $_ }).Count -gt 0 })
    if ($checks.Count -eq 0) { return 'not reached' }
    if (@($checks | Where-Object { -not [bool]$_.ok }).Count -gt 0) { return 'FAIL' }
    return 'pass'
}
function Add-WfCheck {
    param($Case, [string] $Name, [bool] $Ok, [string] $Detail = '')
    $Case.checks += [pscustomobject]@{ name = $Name; ok = [bool]$Ok; detail = [string]$Detail }
    if (-not $Ok) { $Case.status = 'failed' }
    return $Ok
}
function Add-WfNodeChecks {
    param($Case, $NodeResult)
    foreach ($c in @($NodeResult.checks)) { $null = Add-WfCheck $Case ([string]$c.name) ([bool]$c.ok) ([string]$c.detail) }
    $exitOk = ($null -ne $NodeResult -and $null -ne $NodeResult.exit -and [int]$NodeResult.exit -eq 0)
    $errorOk = ($null -ne $NodeResult -and [string]::IsNullOrWhiteSpace([string]$NodeResult.error))
    $null = Add-WfCheck $Case 'Node client exited successfully without a runtime error' ($exitOk -and $errorOk) ("exit=$($NodeResult.exit) error=$(([string]$NodeResult.error).Substring(0,[Math]::Min(160,([string]$NodeResult.error).Length)))")
}
function Get-WfOverallStatus {
    param([bool] $Stable, [bool] $ClosureOk, [string] $SetupError, [object[]] $Cases)
    $expected = @('happy','image','reconnect','duplicate','failure','late')
    if (-not $Stable -or -not $ClosureOk -or -not [string]::IsNullOrWhiteSpace($SetupError) -or
        @($Cases | Where-Object { $_.status -eq 'failed' }).Count -gt 0) { return 'FAIL' }
    if (@($Cases | Where-Object { $_.status -eq 'blocked' }).Count -gt 0) { return 'BLOCKED' }
    foreach ($id in $expected) {
        $matches = @($Cases | Where-Object { [string]$_.id -eq $id -and [string]$_.status -eq 'passed' })
        if ($matches.Count -ne 1) { return 'FAIL' }
    }
    return 'PASS'
}
function Complete-WfCase {
    param($Case, [int] $DurationMs = 0)
    if ($Case.status -ne 'failed' -and @($Case.blocked).Count -gt 0) { $Case.status = 'blocked' }
    if ($Case.status -eq 'running') { $Case.status = 'passed' }
    $Case.durationMs = $DurationMs
    return $Case
}
function Test-WfSingleUserEvent {
    param($Messages, [string] $ClientSendId)
    return (@($Messages | Where-Object { [string]$_.from -eq 'user' -and [string]$_.clientSendId -eq $ClientSendId }).Count -eq 1)
}
function Test-WfSingleResult {
    param($Messages)
    return (@($Messages | Where-Object { [string]$_.sourceId -match '^(run:|run-failed:)' }).Count -eq 1)
}
function Test-WfSingleLaunch {
    param($Captures, [string] $Role, [string] $Nonce)
    return (@($Captures | Where-Object { [string]$_.role -eq $Role -and [string]$_.nonce -eq $Nonce }).Count -eq 1)
}
function Test-WfReviewableArtifact {
    param([string] $RunDir)
    if ([string]::IsNullOrWhiteSpace($RunDir) -or -not [IO.Directory]::Exists($RunDir)) { return $false }
    return ([IO.File]::Exists((Join-Path $RunDir 'final.txt')) -and [IO.File]::Exists((Join-Path $RunDir 'run.json')))
}

