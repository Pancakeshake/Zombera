# Test-ChatRetryCold.ps1 - cold HTTP retry through the production ServeActions branch.
# Windows PowerShell 5.1. A new native orch server, private loopback, fake Codex only.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = Join-Path $repo 'test-state'
$root = Join-Path $testBase ('retry-cold-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Value) { Write-Text $Path ((ConvertTo-Json -InputObject $Value -Depth 12) + "`n") }
function Get-CounterCount([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return 0 }
    return @([IO.File]::ReadAllLines($Path, [Text.Encoding]::UTF8)).Count
}

foreach ($file in @('OrchStore.ps1', 'OrchChatOps.ps1', 'OrchThreads.ps1', 'OrchThreadsCodex.ps1',
    'OrchChatSendNonces.ps1', 'OrchProcessTree.ps1', 'OrchTestProviderGuard.ps1')) {
    . (Join-Path $repo ('scripts\orch\' + $file))
}

$psExe = Join-Path $PSHOME 'powershell.exe'
$orch = Join-Path $repo 'scripts\orch\orch.ps1'
$fake = Join-Path $root 'fake-codex.ps1'
$counter = Join-Path $root 'fake-counter.txt'
$negCounter = Join-Path $root 'negative-counter.txt'
$fakeText = @'
param([string]$TaskFile,[string]$LabRoot,[string]$WorkDir,[int]$TimeoutSec,[switch]$ResultJson,[string]$Role,[string]$Model,[string]$ReasoningEffort,[string]$ProfileId,[string]$Address,[string[]]$Image,[string]$SessionId,[string]$Tier = 'mechanical')
[IO.File]::AppendAllText($env:ORCH_TEST_COLD_COUNTER, ([DateTime]::UtcNow.ToString('o') + '|' + $Role + '|' + $Address + "`n"))
$record = [ordered]@{ provider='codex'; ok=$true; exitCode=0; final='REPLY: cold fake worker'; model=$Model; sessionId='fake-cold'; runDir='' }
[Console]::Out.WriteLine(($record | ConvertTo-Json -Compress -Depth 5))
'@
Write-Text $fake $fakeText

function Get-FreePort {
    $listener = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $listener.Start(); $port = ([Net.IPEndPoint]$listener.LocalEndpoint).Port; $listener.Stop(); return $port
}
function Get-ColdOwnedRootIdentity {
    param($Process, [string] $ExpectedScript, [string] $ExpectedStateRoot)
    if ($null -eq $Process) { return $null }
    try { $Process.Refresh(); if ($Process.HasExited) { return $null } } catch { return $null }
    $row = $null
    try { $row = Get-CimInstance Win32_Process -Filter ('ProcessId=' + [int]$Process.Id) -ErrorAction Stop } catch { return $null }
    if ($null -eq $row) { return $null }
    $created = ConvertTo-OrchProcessTreeTime $row.CreationDate
    $line = [string]$row.CommandLine
    $scriptFull = [IO.Path]::GetFullPath($ExpectedScript)
    $stateFull = [IO.Path]::GetFullPath($ExpectedStateRoot)
    if ($null -eq $created -or [string]::IsNullOrWhiteSpace($line) -or
        $line.IndexOf($scriptFull, [StringComparison]::OrdinalIgnoreCase) -lt 0 -or
        $line.IndexOf($stateFull, [StringComparison]::OrdinalIgnoreCase) -lt 0) { return $null }
    try { $Process.Refresh(); if ($Process.HasExited) { return $null } } catch { return $null }
    return [pscustomobject]@{ Process=$Process; Created=$created; ExpectedScript=$scriptFull; StateRoot=$stateFull }
}
function Test-ColdOwnedRootIdentity {
    param($Owned)
    if ($null -eq $Owned) { return $false }
    $current = Get-ColdOwnedRootIdentity -Process $Owned.Process -ExpectedScript $Owned.ExpectedScript -ExpectedStateRoot $Owned.StateRoot
    return ($null -ne $current -and $current.Created -eq $Owned.Created -and
        [int]$current.Process.Id -eq [int]$Owned.Process.Id)
}
function Stop-ColdOwnedProcessTree {
    param($Owned)
    if (-not (Test-ColdOwnedRootIdentity $Owned)) { throw 'cold process identity changed or is unavailable; refusing tree stop' }
    $tree = @(Get-OrchProcessTree -RootId ([int]$Owned.Process.Id) -StartedAfter $Owned.Created)
    $root = @($tree | Where-Object { [int]$_.ProcessId -eq [int]$Owned.Process.Id } | Select-Object -First 1)
    if ($root.Count -ne 1 -or (ConvertTo-OrchProcessTreeTime $root[0].CreationDate) -ne $Owned.Created) {
        throw 'cold process tree root does not match the held process identity'
    }
    if (-not (Test-ColdOwnedRootIdentity $Owned)) { throw 'cold process identity changed before tree stop' }
    return @(Stop-OrchProcessTree -RootId ([int]$Owned.Process.Id) -StartedAfter $Owned.Created)
}
function Invoke-ColdHttp {
    param([int] $Port, [string] $Method, [string] $Path, [string] $Body = '', [hashtable] $Headers = @{}, [int] $TimeoutMs = 60000)
    $req = [Net.HttpWebRequest]::Create("http://127.0.0.1:$Port$Path")
    $req.Method = $Method; $req.Timeout = $TimeoutMs; $req.ReadWriteTimeout = $TimeoutMs; $req.Proxy = $null; $req.KeepAlive = $false
    foreach ($key in $Headers.Keys) { $req.Headers[[string]$key] = [string]$Headers[$key] }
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
function Start-ColdServer {
    param([string] $OrchScript, [string] $StateRoot, [hashtable] $Env, [string] $FakePath, [string] $CounterPath)
    $port = Get-FreePort
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = ((@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $OrchScript, 'serve',
        '-Port', [string]$port, '-StateRoot', $StateRoot, '-NowSeconds', '3600') | ForEach-Object { '"' + $_ + '"' }) -join ' ')
    $psi.WorkingDirectory = $repo; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($key in @('ORCH_TEST_THREAD_CODEX_LAUNCHER', 'ORCH_TEST_COLD_COUNTER', 'CODEX_HOME', 'ORCH_REPO_ROOT', 'ORCH_TEST_SERVE_REFRESH_DELAY_MS')) {
        $value = [string]$Env[$key]
        if (-not [string]::IsNullOrWhiteSpace($value)) { $psi.EnvironmentVariables[$key] = $value }
        else { $psi.EnvironmentVariables.Remove($key) }
    }
    $psi.EnvironmentVariables['ORCH_TEST_THREAD_CODEX_LAUNCHER'] = $FakePath
    $psi.EnvironmentVariables['ORCH_TEST_COLD_COUNTER'] = $CounterPath
    $proc = New-Object Diagnostics.Process; $proc.StartInfo = $psi
    $null = $proc.Start()
    $owned = Get-ColdOwnedRootIdentity -Process $proc -ExpectedScript $OrchScript -ExpectedStateRoot $StateRoot
    $proc.StandardInput.Close()
    $out = $proc.StandardOutput.ReadToEndAsync(); $err = $proc.StandardError.ReadToEndAsync()
    $ready = $false; $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        if ($proc.HasExited) { break }
        $probe = Invoke-ColdHttp -Port $port -Method 'GET' -Path '/api/state' -TimeoutMs 5000
        if ($probe.Status -eq 200) { $ready = $true; break }
        Start-Sleep -Milliseconds 250
    }
    if (-not $ready) {
        $cleanupError = ''
        try { $null = Stop-ColdOwnedProcessTree $owned } catch { $cleanupError = [string]$_.Exception.Message }
        $text = ''; try { if ($err.Wait(3000)) { $text = [string]$err.Result } } catch { }
        try { $proc.Dispose() } catch { }
        throw ('cold server did not become ready: ' + $text + ' cleanup=' + $cleanupError)
    }
    $page = Invoke-ColdHttp -Port $port -Method 'GET' -Path '/' -TimeoutMs 10000
    $match = [regex]::Match($page.Body, 'window\.__ORCH_CTRL__=\{"token":"([0-9a-f]{64})"')
    if (-not $match.Success) {
        $cleanupError = ''
        try { $null = Stop-ColdOwnedProcessTree $owned } catch { $cleanupError = [string]$_.Exception.Message }
        try { $proc.Dispose() } catch { }
        if (-not [string]::IsNullOrWhiteSpace($cleanupError)) { throw ('cold server page has no control token; cleanup=' + $cleanupError) }
        throw 'cold server page has no control token'
    }
    # The one startup refresh child briefly owns the action lock. Wait for it to exit so
    # the POSTs below exercise retry, not the collector; the next refresh is an hour away.
    Start-Sleep -Seconds 2
    $quiet = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $quiet) {
        if (-not (Test-ColdOwnedRootIdentity $owned)) { throw 'cold server identity changed while waiting for startup child' }
        $tree = @(Get-OrchProcessTree -RootId $proc.Id -StartedAfter $owned.Created)
        if ($tree.Count -le 1) { break }
        Start-Sleep -Milliseconds 300
    }
    return [pscustomobject]@{ Process = $proc; Owned = $owned; Port = $port; Token = $match.Groups[1].Value; Out = $out; Err = $err }
}
function Invoke-ColdAction {
    param([int] $Port, [string] $Token, [string] $Body)
    $reply = $null
    for ($i = 0; $i -lt 40; $i++) {
        $reply = Invoke-ColdHttp -Port $Port -Method 'POST' -Path '/api/action' -Body $Body -Headers @{ 'X-Orch-Token'=$Token }
        if ($reply.Status -eq 409 -and $reply.Body -match 'action busy') { Start-Sleep -Milliseconds 500; continue }
        return $reply
    }
    return $reply
}
function Stop-ColdServer {
    param($Server)
    if ($null -eq $Server) { return }
    if (-not (Test-ColdOwnedRootIdentity $Server.Owned)) { throw 'cold server identity changed; refusing cleanup' }
    $tree = @(Get-OrchProcessTree -RootId $Server.Process.Id -StartedAfter $Server.Owned.Created)
    $root = @($tree | Where-Object { [int]$_.ProcessId -eq [int]$Server.Process.Id } | Select-Object -First 1)
    if ($root.Count -ne 1 -or (ConvertTo-OrchProcessTreeTime $root[0].CreationDate) -ne $Server.Owned.Created) {
        throw 'cold server tree root does not match the held process identity'
    }
    $stopped = @(Stop-ColdOwnedProcessTree $Server.Owned)
    $null = $Server.Process.WaitForExit(8000)
    if (-not $Server.Process.HasExited) { throw 'cold server root did not exit within 8s' }
    foreach ($row in @($tree)) {
        if ($null -ne (Get-Process -Id ([int]$row.ProcessId) -ErrorAction SilentlyContinue)) {
            throw ('cold server tree survivor ' + [string]$row.ProcessId)
        }
    }
    $Server.Process.Dispose()
}
function Invoke-ColdPair {
    param([int] $Port, [string] $Token, [string] $BodyOne, [string] $BodyTwo)
    Add-Type -AssemblyName System.Net.Http -ErrorAction SilentlyContinue
    $handler = New-Object Net.Http.HttpClientHandler; $handler.UseProxy = $false
    $client = New-Object Net.Http.HttpClient($handler); $client.Timeout = [TimeSpan]::FromSeconds(60)
    $requests = @()
    foreach ($body in @($BodyOne, $BodyTwo)) {
        $request = New-Object Net.Http.HttpRequestMessage([Net.Http.HttpMethod]::Post, ('http://127.0.0.1:' + [string]$Port + '/api/action'))
        $request.Headers.Add('X-Orch-Token', $Token)
        $request.Content = New-Object Net.Http.StringContent($body, [Text.Encoding]::UTF8, 'application/json')
        $requests += $request
    }
    $tasks = @($client.SendAsync($requests[0]), $client.SendAsync($requests[1]))
    [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]$tasks)
    $replies = @()
    foreach ($task in $tasks) {
        $response = $task.Result
        $json = $response.Content.ReadAsStringAsync().Result
        $replies += [pscustomobject]@{ Status = [int]$response.StatusCode; Body = $json }
        $response.Dispose()
    }
    foreach ($request in $requests) { $request.Dispose() }
    $client.Dispose()
    return $replies
}

function Add-Parent {
    param([string] $StateRoot)
    $parentId = New-OrchThreadId; $clientId = [guid]::NewGuid().ToString()
    $text = 'Original parent request for a cold retry.'
    $hash = Get-OrchChatSendPayloadHash -Name 'grandplan' -Text $text -Route 'codex' -ProfileId 'gpt62-astra-high' -WorkerAuto $false -Workers @('luna')
    $null = Begin-OrchChatSendNonce -Root $StateRoot -ClientSendId $clientId -PayloadHash $hash -Name 'grandplan' -ServerMessageId $parentId
    $receipt = [ordered]@{ ok=$true; action='chat-send'; clientSendId=$clientId; id=$parentId; status='sent' }
    $null = Complete-OrchChatSendNonce -Root $StateRoot -ClientSendId $clientId -PayloadHash $hash -Name 'grandplan' -Receipt $receipt
    $null = Add-OrchThreadMessage -Root $StateRoot -Name 'grandplan' -From 'user' -Route 'codex' -Text $text -Status 'sent' -Id $parentId `
        -Extra @{ clientSendId=$clientId; clientSendPayloadHash=$hash; profileId='gpt62-astra-high' }
    return [pscustomobject]@{ messageId=$parentId; clientSendId=$clientId; text=$text }
}
function Add-FailedLeaf {
    param([string] $StateRoot, [string] $Name)
    $parent = Add-Parent -StateRoot $StateRoot
    $jobId = New-OrchThreadId
    $threadDir = Get-OrchThreadDir $StateRoot $Name
    $lab = Join-Path $StateRoot ('threads-labs\' + $Name)
    $runDir = Join-Path $lab ('artifacts\agent-bridge\run-' + $jobId)
    $taskFile = Join-Path $threadDir 'turn-original.md'
    $stdout = Join-Path $threadDir ('.run-' + $jobId + '.out.txt')
    $original = 'Keep this original worker task exactly: implement the cold retry fix.'
    $null = New-Item -ItemType Directory -Path $runDir -Force
    $null = New-Item -ItemType Directory -Path $threadDir -Force
    Write-Text $taskFile 'original server task'
    Write-Text $stdout "`n"
    Write-Json (Join-Path $runDir 'run.json') ([ordered]@{ provider='codex'; ok=$false; exitCode=1; runDir=$runDir })
    $extra = @{ role='worker'; workerId='luna'; provider='codex'; model='gpt-6.2-astra'; taskType='fully-specified-implementation'
        parentMessageId=$parent.messageId; parentClientSendId=$parent.clientSendId }
    $null = Add-OrchThreadMessage -Root $StateRoot -Name $Name -From 'grandplan' -Route 'worker' -Text $original -Status 'sent' -Id $jobId -Extra $extra
    $evidence = [ordered]@{ name=$Name; messageId=$jobId; provider='codex'; workerId='luna'; lab=$lab; runDir=$runDir
        taskFile=$taskFile; stdoutPath=$stdout; parentMessageId=$parent.messageId; parentClientSendId=$parent.clientSendId
        processAlive=$false; terminal='failed' }
    $null = Add-OrchThreadSystem -Root $StateRoot -Name $Name -Text 'failed: cold fixture terminal run' `
        -SourceId ('run-failed:' + $jobId) -Extra (@{ retryEvidence=$evidence })
    return [pscustomobject]@{ name=$Name; messageId=$jobId; text=$original; parent=$parent }
}
function Get-RetryRows {
    param([string] $StateRoot, [string] $Name, [string] $MessageId)
    return @(Read-OrchThreadMessagesTail -Root $StateRoot -Name $Name -Last 2000 -MaxBytes 1048576 |
        Where-Object { [string]$_.retryOf -eq $MessageId -and [string]$_.role -eq 'worker' })
}
function Assert-ProviderSeam {
    param([string] $StateRoot)
    $seam = Get-OrchThreadCodexBridgePath $StateRoot
    Check 'the exact fake Codex launcher is the post-import seam' ($seam -eq $fake -and [IO.File]::Exists($seam)) $seam
    $missing = $true
    try { $null = Assert-OrchTestProviderExecutor -Root $StateRoot -Provider 'Codex' -ExecutorPath (Join-Path $root 'fake-missing.ps1') } catch { $missing = $false }
    Check 'a missing fake fails closed at the provider boundary' (-not $missing) ''
    $real = $true
    try { $null = Assert-OrchTestProviderExecutor -Root $StateRoot -Provider 'Codex' -ExecutorPath (Join-Path $repo 'scripts\agents\Invoke-Codex.ps1') } catch { $real = $false }
    Check 'the production bridge cannot stand in as a test fake' (-not $real) ''
    $accepted = $true
    try { $null = Assert-OrchTestProviderExecutor -Root $StateRoot -Provider 'Codex' -ExecutorPath $fake } catch { $accepted = $false }
    Check 'the existing explicit fake passes the provider boundary' $accepted ''
}

# One private state root, all generated data below the literal test-state directory.
if ($root -notmatch '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]+\\test-state\\retry-cold-[0-9a-f]{32}$') { throw 'fixture root is not a lab test-state GUID path' }
$state = Join-Path $root 'state'
$null = New-Item -ItemType Directory -Path $state -Force
$null = New-Item -ItemType Directory -Path (Join-Path $state 'usage') -Force
$codexHome = Join-Path $root 'codex-home'
Write-Json (Join-Path $codexHome 'models_cache.json') ([ordered]@{
    models = @([ordered]@{ slug='gpt-6.2-astra'; supported_in_api=$true;
        supported_reasoning_levels=@([ordered]@{ effort='medium' },[ordered]@{ effort='high' }); input_modalities=@('text','image') })
})
Write-Json (Join-Path $state 'usage\orchestrator-profiles.json') ([ordered]@{
    selectedProfile='gpt62-astra-high'; lowUsageThresholdPercent=15; workerAuto=$false; workers=@('luna')
})
Write-Json (Join-Path $state 'usage\weekly-left-manual.json') ([ordered]@{
    version=1; readings=@([ordered]@{ provider='codex'; windowMinutes=10080; usedPercent=7
        observedUtc=[DateTime]::UtcNow.ToString('o'); resetsAt=[DateTime]::UtcNow.AddDays(1).ToString('o'); source='cold-fixture' })
})
Write-Json (Join-Path $state 'orchestrator.json') ([ordered]@{ mode='deepseek'; since=[DateTime]::UtcNow.ToString('o'); by='cold-fixture' })
$env:ORCH_TEST_THREAD_CODEX_LAUNCHER = $fake

$leafA = Add-FailedLeaf -StateRoot $state -Name 'cold-a'
$leafB = Add-FailedLeaf -StateRoot $state -Name 'cold-b'
$leafC = Add-FailedLeaf -StateRoot $state -Name 'cold-c'
$leafD = Add-FailedLeaf -StateRoot $state -Name 'cold-d'
$leafE = Add-FailedLeaf -StateRoot $state -Name 'cold-e'
Assert-ProviderSeam -StateRoot $state
Check 'the fixture has one eligible failed leaf per cold case' (@($leafA, $leafB, $leafC, $leafD, $leafE | Where-Object { $null -ne $_.messageId }).Count -eq 5) ''
Check 'no fake provider ran before the first cold request' ((Get-CounterCount $counter) -eq 0) ''

$server = $null
try {
    $server = Start-ColdServer -OrchScript $orch -StateRoot $state -FakePath $fake -CounterPath $counter -Env @{
        CODEX_HOME=$codexHome; ORCH_REPO_ROOT=$repo; ORCH_TEST_SERVE_REFRESH_DELAY_MS='0' }
    Check 'a new native PowerShell 5.1 orch server is listening on private loopback' ($server.Process.Id -gt 0 -and $server.Port -gt 0) ''
    $tokenHeaders = @{ 'X-Orch-Token'=$server.Token }
    $bodyA = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafA.name; messageId=$leafA.messageId; clientSendId=[guid]::NewGuid().ToString() }) -Compress
    $unauth = Invoke-ColdHttp -Port $server.Port -Method 'POST' -Path '/api/action' -Body $bodyA
    $wrongOrigin = Invoke-ColdHttp -Port $server.Port -Method 'POST' -Path '/api/action' -Body $bodyA -Headers @{ 'X-Orch-Token'=$server.Token; 'Origin'='http://evil.invalid' }
    Check 'the cold server still refuses a POST with no token and a foreign Origin' ($unauth.Status -eq 403 -and $wrongOrigin.Status -eq 403 -and (Get-CounterCount $counter) -eq 0) "noToken=$($unauth.Status) origin=$($wrongOrigin.Status)"

    $attemptA = [guid]::NewGuid().ToString()
    $bodyA = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafA.name; messageId=$leafA.messageId; clientSendId=$attemptA
        text='FORGED BODY TEXT'; provider='deepseek'; command='FORGED COMMAND'; taskFile='C:\outside\task.md' }) -Compress
    $replyA = Invoke-ColdAction -Port $server.Port -Token $server.Token -Body $bodyA
    $jsonA = $null; try { $jsonA = ConvertFrom-Json -InputObject $replyA.Body } catch { }
    $rowsA = @(Get-RetryRows -StateRoot $state -Name $leafA.name -MessageId $leafA.messageId)
    Check 'the cold production retry POST queues instead of returning 500' ($replyA.Status -eq 200 -and $null -ne $jsonA -and [bool]$jsonA.ok -and [string]$jsonA.status -eq 'queued') "status=$($replyA.Status) body=$($replyA.Body)"
    Check 'the cold retry dispatches exactly one fake worker and writes one retry row' ((Get-CounterCount $counter) -eq 1 -and $rowsA.Count -eq 1) "calls=$(Get-CounterCount $counter) rows=$($rowsA.Count)"
    Check 'the retry row keeps the original server text, parent lineage and caller nonce' ($rowsA.Count -eq 1 -and
        [string]$rowsA[0].id -eq [string]$jsonA.id -and [string]$rowsA[0].text -ceq $leafA.text -and
        [string]$rowsA[0].parentMessageId -ceq $leafA.parent.messageId -and
        [string]$rowsA[0].parentClientSendId -ceq $leafA.parent.clientSendId -and
        [string]$rowsA[0].retryClientSendId -ceq $attemptA -and [string]$rowsA[0].text -cne 'FORGED BODY TEXT') ''
    $replayA = Invoke-ColdAction -Port $server.Port -Token $server.Token -Body $bodyA
    $jsonReplay = $null; try { $jsonReplay = ConvertFrom-Json -InputObject $replayA.Body } catch { }
    $rowsA2 = @(Get-RetryRows -StateRoot $state -Name $leafA.name -MessageId $leafA.messageId)
    Check 'a lost-acknowledgement replay returns the same id and never relaunches' ($replayA.Status -eq 200 -and $null -ne $jsonReplay -and [string]$jsonReplay.id -eq [string]$jsonA.id -and (Get-CounterCount $counter) -eq 1 -and $rowsA2.Count -eq 1) "status=$($replayA.Status) calls=$(Get-CounterCount $counter)"
    $conflictBody = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafB.name; messageId=$leafB.messageId; clientSendId=$attemptA }) -Compress
    $conflict = Invoke-ColdAction -Port $server.Port -Token $server.Token -Body $conflictBody
    Check 'the same retry nonce with a changed intent conflicts with HTTP 409' ($conflict.Status -eq 409 -and (Get-CounterCount $counter) -eq 1) "status=$($conflict.Status) body=$($conflict.Body)"

    $bodyB1 = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafB.name; messageId=$leafB.messageId; clientSendId=[guid]::NewGuid().ToString() }) -Compress
    $bodyB2 = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafB.name; messageId=$leafB.messageId; clientSendId=[guid]::NewGuid().ToString() }) -Compress
    $pair = Invoke-ColdPair -Port $server.Port -Token $server.Token -BodyOne $bodyB1 -BodyTwo $bodyB2
    $parsed = @(); foreach ($reply in $pair) { try { $parsed += (ConvertFrom-Json -InputObject $reply.Body) } catch { $parsed += $null } }
    $queued = @($pair | Where-Object { $_.Status -eq 200 }).Count
    $rowsB = @(Get-RetryRows -StateRoot $state -Name $leafB.name -MessageId $leafB.messageId)
    $statuses = @($parsed | ForEach-Object { if ($null -eq $_) { 'invalid' } else { [string]$_.status } })
    $loser = (@($statuses | Where-Object { $_ -eq 'refused' }).Count -ge 1) -or
        (@($pair | Where-Object { $_.Status -eq 409 -and $_.Body -match 'action busy' }).Count -ge 1)
    Check 'two simultaneous nonces for one leaf dispatch one fake worker and write one retry row' (
        $queued -ge 1 -and (Get-CounterCount $counter) -eq 2 -and $rowsB.Count -eq 1 -and
        (@($statuses | Where-Object { $_ -eq 'queued' }).Count -eq 1) -and $loser) "statuses=$($statuses -join ',') calls=$(Get-CounterCount $counter) rows=$($rowsB.Count)"

    $beforeHold = Get-CounterCount $counter
    $seq = @((Read-OrchStore $state).Events).Count + 1
    Add-OrchEvent -Root $state -Event ([ordered]@{ seq=$seq; utc=(Get-OrchUtc); actor='user'; cmd='hold.set'; name='bridge-launch'; reason='cold fixture hold' })
    $bodyC = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafC.name; messageId=$leafC.messageId; clientSendId=[guid]::NewGuid().ToString() }) -Compress
    $holdReply = Invoke-ColdAction -Port $server.Port -Token $server.Token -Body $bodyC
    $holdJson = $null; try { $holdJson = ConvertFrom-Json -InputObject $holdReply.Body } catch { }
    Check 'the cold path refuses a bridge-launch hold with zero launches' ($holdReply.Status -eq 200 -and [string]$holdJson.status -eq 'refused' -and
        [string]$holdJson.reason -match 'hold' -and (Get-CounterCount $counter) -eq $beforeHold) "body=$($holdReply.Body)"
    Add-OrchEvent -Root $state -Event ([ordered]@{ seq=($seq + 1); utc=(Get-OrchUtc); actor='user'; cmd='hold.clear'; name='bridge-launch' })

    Write-Json (Join-Path $state 'orchestrator.json') ([ordered]@{ mode='shadow'; since=[DateTime]::UtcNow.ToString('o'); by='cold-fixture' })
    $bodyD = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafD.name; messageId=$leafD.messageId; clientSendId=[guid]::NewGuid().ToString() }) -Compress
    $modeReply = Invoke-ColdAction -Port $server.Port -Token $server.Token -Body $bodyD
    $modeJson = $null; try { $modeJson = ConvertFrom-Json -InputObject $modeReply.Body } catch { }
    Check 'the cold path refuses shadow/claude mode with zero launches' ($modeReply.Status -eq 200 -and [string]$modeJson.status -eq 'refused' -and
        [string]$modeJson.reason -match 'mode blocks' -and (Get-CounterCount $counter) -eq $beforeHold) "body=$($modeReply.Body)"
    Write-Json (Join-Path $state 'orchestrator.json') ([ordered]@{ mode='deepseek'; since=[DateTime]::UtcNow.ToString('o'); by='cold-fixture' })

    $bodyE = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$leafE.name; messageId=[guid]::NewGuid().ToString(); clientSendId=[guid]::NewGuid().ToString() }) -Compress
    $eligReply = Invoke-ColdAction -Port $server.Port -Token $server.Token -Body $bodyE
    $eligJson = $null; try { $eligJson = ConvertFrom-Json -InputObject $eligReply.Body } catch { }
    Check 'the cold path refuses an ineligible leaf with zero launches' ($eligReply.Status -eq 200 -and [string]$eligJson.status -eq 'refused' -and
        (Get-CounterCount $counter) -eq $beforeHold) "body=$($eligReply.Body)"
} finally {
    try { Stop-ColdServer $server } catch { $script:failures++; Write-Host ('  FAIL  cold server cleanup: ' + $_.Exception.Message) }
}

# Negative control: the exact base-commit Retry file, a separate copied server and state.
$neg = Join-Path $root 'negative'
$null = New-Item -ItemType Directory -Path (Join-Path $neg 'scripts') -Force
Copy-Item -LiteralPath (Join-Path $repo 'scripts\orch') -Destination (Join-Path $neg 'scripts\orch') -Recurse
Copy-Item -LiteralPath (Join-Path $repo 'scripts\agents') -Destination (Join-Path $neg 'scripts\agents') -Recurse
$oldRetry = & git -C $repo show '69ef0ba77202a380df46969fbba88f6e2cfdee34:scripts/orch/OrchChatJobRetry.ps1' | Out-String
$negRetry = Join-Path $neg 'scripts\orch\OrchChatJobRetry.ps1'
Write-Text $negRetry $oldRetry
$negState = Join-Path $root 'negative-state'
$null = New-Item -ItemType Directory -Path (Join-Path $negState 'usage') -Force
Write-Json (Join-Path $negState 'usage\orchestrator-profiles.json') ([ordered]@{ selectedProfile='gpt62-astra-high'; lowUsageThresholdPercent=15; workerAuto=$false; workers=@('luna') })
Write-Json (Join-Path $negState 'usage\weekly-left-manual.json') ([ordered]@{ version=1; readings=@([ordered]@{ provider='codex'; windowMinutes=10080; usedPercent=7
    observedUtc=[DateTime]::UtcNow.ToString('o'); resetsAt=[DateTime]::UtcNow.AddDays(1).ToString('o'); source='cold-negative' }) })
Write-Json (Join-Path $negState 'orchestrator.json') ([ordered]@{ mode='deepseek'; since=[DateTime]::UtcNow.ToString('o'); by='cold-fixture' })
$negLeaf = Add-FailedLeaf -StateRoot $negState -Name 'cold-negative'
Check 'the negative control is the exact base Retry source with Local and GetNewClosure' (
    ([IO.File]::ReadAllText($negRetry)).Contains('Local\OrchChatJobRetry-') -and ([IO.File]::ReadAllText($negRetry)).Contains('.GetNewClosure()')) ''
$negServer = $null
try {
    $negServer = Start-ColdServer -OrchScript (Join-Path $neg 'scripts\orch\orch.ps1') -StateRoot $negState -FakePath $fake -CounterPath $negCounter -Env @{
        CODEX_HOME=$codexHome; ORCH_REPO_ROOT=$neg; ORCH_TEST_SERVE_REFRESH_DELAY_MS='0' }
    $negBody = ConvertTo-Json -InputObject ([ordered]@{ action='retry'; kind='chat-job'; name=$negLeaf.name; messageId=$negLeaf.messageId; clientSendId=[guid]::NewGuid().ToString() }) -Compress
    $negReply = Invoke-ColdAction -Port $negServer.Port -Token $negServer.Token -Body $negBody
    Check 'the old exact Retry file still fails the cold POST with 500 and the missing helper' ($negReply.Status -eq 500 -and $negReply.Body -match 'Enter-OrchChatJobRetryMutex') "status=$($negReply.Status) body=$($negReply.Body)"
    Check 'the negative control made zero fake-provider calls' ((Get-CounterCount $negCounter) -eq 0) "calls=$(Get-CounterCount $negCounter)"
} finally {
    try { Stop-ColdServer $negServer } catch { $script:failures++; Write-Host ('  FAIL  negative server cleanup: ' + $_.Exception.Message) }
}

Write-Host "chat retry cold: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
