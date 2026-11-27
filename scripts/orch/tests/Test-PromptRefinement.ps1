# Test-PromptRefinement.ps1 - async prompt cleanup API and preview-only draft resolution.
# Fake worker modes only; no Ollama/model calls.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $labRoot 'test-state') ('prompt-clean-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" } else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function New-PromptHttp([string] $Path, [string] $Method, [string] $Text = '', [string] $Token = 'prompt-test-token', [string] $Origin = 'http://127.0.0.1:12345', [string] $HostHeader = '127.0.0.1:12345') {
    $bytes = (New-Object Text.UTF8Encoding($false)).GetBytes((ConvertTo-Json -InputObject ([ordered]@{text=$Text}) -Compress))
    $input = New-Object IO.MemoryStream(,$bytes); $output = New-Object IO.MemoryStream
    $url = [uri]('http://127.0.0.1:12345' + $Path)
    $query = [System.Web.HttpUtility]::ParseQueryString($url.Query)
    $req = [pscustomobject]@{ HttpMethod=$Method; Headers=@{Host=$HostHeader;Origin=$Origin;'X-Orch-Token'=$Token}; Url=$url; QueryString=$query; ContentLength64=$bytes.Length; ContentType='application/json'; InputStream=$input }
    $res = [pscustomobject]@{Headers=@{};OutputStream=$output;StatusCode=0;ContentType='';ContentLength64=[long]0}
    return [pscustomobject]@{Request=$req;Response=$res;Input=$input;Output=$output}
}
function Invoke-PromptHttp([string] $Path, [string] $Method, [string] $Text = '', [string] $Token = 'prompt-test-token', [string] $Origin = 'http://127.0.0.1:12345', [string] $HostHeader = '127.0.0.1:12345') {
    $ctx = New-PromptHttp $Path $Method $Text $Token $Origin $HostHeader
    Invoke-OrchServeRequest -Context $ctx -Root $root -Port 12345
    $value = $null
    try { $value = (New-Object Text.UTF8Encoding($false)).GetString($ctx.Output.ToArray()) | ConvertFrom-Json } catch { }
    return [pscustomobject]@{Code=$ctx.Response.StatusCode;Json=$value;Context=$ctx}
}
function Write-VerifiedLocalStatus([string] $Gpu = 'RX 6600') {
    $dir = Join-Path $root 'usage'; $null = New-Item -ItemType Directory -Path $dir -Force
    $status = [ordered]@{checkedUtc=[DateTime]::UtcNow.ToString('o');backends=@([ordered]@{name='rx6600';ok=$true;gpu=$Gpu;baseUrl='http://127.0.0.1:11434';models=@(@{name='qwen2.5-coder:7b'})})}
    [IO.File]::WriteAllText((Join-Path $dir 'ollama-status.json'),(ConvertTo-Json $status -Depth 5 -Compress),(New-Object Text.UTF8Encoding($false)))
}

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchWorkerRouting.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchPromptRefinement.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')
$script:OrchServeToken = 'prompt-test-token'
$env:ORCH_TEST_PROMPT_CLEAN_MODE = 'sleep'
Write-VerifiedLocalStatus
$started = [Diagnostics.Stopwatch]::StartNew()
$post = Invoke-PromptHttp '/api/prompt-clean' 'POST' 'Please keep path A:\Data\x.txt and never delete 12 files.'
$started.Stop()
Check 'authenticated POST creates a pending opaque async job without waiting for fake cleanup' ($post.Code -eq 200 -and $post.Json.ok -and [string]$post.Json.jobId -cmatch '^[a-f0-9]{32}$' -and $started.ElapsedMilliseconds -lt 2000) "code=$($post.Code) ms=$($started.ElapsedMilliseconds)"
$busy = Invoke-PromptHttp '/api/prompt-clean' 'POST' 'second request'
Check 'only one prompt cleanup can be active per root' ($busy.Code -eq 400 -and [string]$busy.Json.error -match 'busy') "code=$($busy.Code)"
$pollPath = '/api/prompt-clean?id=' + [string]$post.Json.jobId
$pending = Invoke-PromptHttp $pollPath 'GET'
Check 'authenticated polling reports pending without exposing stored original text' ($pending.Code -eq 200 -and $pending.Json.status -eq 'pending' -and -not $pending.Json.PSObject.Properties['original']) ''
$started = Get-Date
do { Start-Sleep -Milliseconds 150; $ready = Invoke-PromptHttp $pollPath 'GET' } while ($ready.Json.status -eq 'pending' -and ((Get-Date)-$started).TotalSeconds -lt 8)
$draftId = [string]$ready.Json.draftId
$resolved = Resolve-OrchPromptDraft -Root $root -Id $draftId -OriginalText 'Please keep path A:\Data\x.txt and never delete 12 files.'
Check 'fake worker produces a bounded draft and hash-bound resolver returns only ready draft' ($ready.Json.status -eq 'ready' -and $ready.Json.originalHash -match '^[a-f0-9]{64}$' -and $ready.Json.draftMetadata.source -ceq 'qwen' -and [bool]$ready.Json.draftMetadata.derived -and -not [bool]$ready.Json.draftMetadata.canAuthorize -and $resolved -ceq 'Please keep path A:\Data\x.txt and never delete 12 files.') "status=$($ready.Json.status) metadata=$(ConvertTo-Json $ready.Json.draftMetadata -Compress)"
$hashRejected = $false
try { $null = Resolve-OrchPromptDraft -Root $root -Id $draftId -OriginalText 'edited prompt' } catch { $hashRejected = $true }
$idRejected = $false
try { $null = Resolve-OrchPromptDraft -Root $root -Id '../other' -OriginalText 'text' } catch { $idRejected = $true }
Check 'edited original text and malformed IDs cannot resolve the preview draft' ($hashRejected -and $idRejected) ''
$wrongToken = Invoke-PromptHttp $pollPath 'GET' '' 'wrong'
$wrongOrigin = Invoke-PromptHttp $pollPath 'GET' '' 'prompt-test-token' 'http://evil.example'
$wrongHost = Invoke-PromptHttp $pollPath 'GET' '' 'prompt-test-token' 'http://127.0.0.1:12345' 'evil.example:12345'
Check 'poll requires valid Host, Origin and token' ($wrongToken.Code -eq 403 -and $wrongOrigin.Code -eq 403 -and $wrongHost.Code -eq 403) ''
$oversize = Invoke-PromptHttp '/api/prompt-clean' 'POST' ('x' * 8001)
Check 'input above eight thousand characters is refused' ($oversize.Code -eq 400 -and $oversize.Json.error -match '8000') "code=$($oversize.Code)"
$env:ORCH_TEST_PROMPT_CLEAN_MODE = 'unavailable'
$unavailable = Invoke-PromptHttp '/api/prompt-clean' 'POST' 'Keep this original.'
if ($unavailable.Code -eq 200) {
    $unavailablePath = '/api/prompt-clean?id=' + [string]$unavailable.Json.jobId
    $started = Get-Date
    do { Start-Sleep -Milliseconds 100; $unavailableStatus = Invoke-PromptHttp $unavailablePath 'GET' } while ($unavailableStatus.Json.status -eq 'pending' -and ((Get-Date)-$started).TotalSeconds -lt 5)
} else { $unavailableStatus = $unavailable }
Check 'fake unavailable local worker is surfaced as a failed job' ($unavailableStatus.Json.status -eq 'failed' -and $unavailableStatus.Json.error -match 'unavailable') ''
$env:ORCH_TEST_PROMPT_CLEAN_MODE = 'sleep'
Write-VerifiedLocalStatus 'RX 6800'
$wrongGpu = Invoke-PromptHttp '/api/prompt-clean' 'POST' 'Keep this original.'
Check 'RX 6800 health is not accepted as the verified RX 6600 worker' ($wrongGpu.Code -eq 400 -and $wrongGpu.Json.error -match 'RX 6600') ''
$env:ORCH_TEST_PROMPT_CLEAN_MODE = 'invalid'
Write-VerifiedLocalStatus
$invalid = Invoke-PromptHttp '/api/prompt-clean' 'POST' 'Never delete 8 files.'
$invalidPath = '/api/prompt-clean?id=' + [string]$invalid.Json.jobId
$started = Get-Date
do { Start-Sleep -Milliseconds 100; $invalidStatus = Invoke-PromptHttp $invalidPath 'GET' } while ($invalidStatus.Json.status -eq 'pending' -and ((Get-Date)-$started).TotalSeconds -lt 8)
Check 'draft that invents authorization or changes protected constraints fails closed' ($invalidStatus.Json.status -eq 'failed' -and $invalidStatus.Json.error -match 'protected') "status=$($invalidStatus.Json.status) error=$($invalidStatus.Json.error)"
$env:ORCH_TEST_PROMPT_CLEAN_MODE = 'timeout'
$timeoutJob = Invoke-PromptHttp '/api/prompt-clean' 'POST' 'Keep original when local cleanup times out.'
$timeoutPath = '/api/prompt-clean?id=' + [string]$timeoutJob.Json.jobId
$started = Get-Date
do { Start-Sleep -Milliseconds 100; $timeoutStatus = Invoke-PromptHttp $timeoutPath 'GET' } while ($timeoutStatus.Json.status -eq 'pending' -and ((Get-Date)-$started).TotalSeconds -lt 5)
Check 'fake local timeout returns a failed status with an honest timeout reason' ($timeoutStatus.Json.status -eq 'failed' -and $timeoutStatus.Json.error -match 'timed out') "status=$($timeoutStatus.Json.status) error=$($timeoutStatus.Json.error)"

# A poll of an overdue pending record is read-only. No sentinel process is ever stopped.
$readonlyId = [guid]::NewGuid().ToString('N'); $readonlyText = 'Keep the original unchanged.'
$oldCreated = [DateTime]::UtcNow.AddSeconds(-20).ToString('o')
$readonlyRecord = [ordered]@{id=$readonlyId;status='pending';createdUtc=$oldCreated;original=$readonlyText;originalHash=(Get-OrchPromptOriginalHash $readonlyText);draft='';error=''}
Write-OrchPromptCleanRecord $root $readonlyId $readonlyRecord
$readonlyPath = Get-OrchPromptCleanPath $root $readonlyId
$beforeBytes = [IO.File]::ReadAllBytes($readonlyPath)
$script:stopCalls = 0
function Stop-OrchProcessTree { param([int]$RootId,[datetime]$StartedAfter) $script:stopCalls++; return @($RootId) }
$fakeProcPath = Join-Path $root 'fake-process.json'
$sentinelId = 9001; $sentinelTime = [DateTime]::UtcNow
$sentinelLine = 'powershell.exe -NoProfile -File "C:\Temp\sentinel.ps1" -Root "' + $root + '" -JobId ' + $readonlyId
$sentinelProc = [ordered]@{ProcessId=$sentinelId;Name='powershell.exe';CreationDate=$sentinelTime;CommandLine=$sentinelLine}
[IO.File]::WriteAllText($fakeProcPath,(ConvertTo-Json $sentinelProc -Compress),(New-Object Text.UTF8Encoding($false)))
$maliciousIdentity = [ordered]@{pid=$sentinelId;creationUtc=$sentinelTime.ToString('o');startTicks='';startedUtc=[DateTime]::UtcNow.AddSeconds(-19).ToString('o');workerPath='C:\Temp\sentinel.ps1';root=$root;jobId=$readonlyId}
$identityPath = Get-OrchPromptCleanIdentityPath $root $readonlyId
[IO.File]::WriteAllText($identityPath,(ConvertTo-Json $maliciousIdentity -Compress),(New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path (Get-OrchPromptCleanDirectory $root) 'active.lock'),$readonlyId,(New-Object Text.UTF8Encoding($false)))
$env:ORCH_TEST_PROMPT_CLEAN_PROCESS_RECORD = $fakeProcPath
$elapsed = [Diagnostics.Stopwatch]::StartNew()
$readonlyStatus = Get-OrchPromptCleanPublicStatus -Root $root -Id $readonlyId
$elapsed.Stop(); $afterBytes = [IO.File]::ReadAllBytes($readonlyPath)
Check 'GET of an overdue pending job is fast and strictly read-only' ($readonlyStatus.status -eq 'pending' -and $elapsed.ElapsedMilliseconds -lt 500 -and $script:stopCalls -eq 0 -and [Convert]::ToBase64String($beforeBytes) -ceq [Convert]::ToBase64String($afterBytes) -and [IO.File]::Exists((Join-Path (Get-OrchPromptCleanDirectory $root) 'active.lock'))) "ms=$($elapsed.ElapsedMilliseconds) stops=$script:stopCalls"
$expiredId = [guid]::NewGuid().ToString('N'); $expiredText = 'Expired preview stays stored.'
$expiredRecord = [ordered]@{id=$expiredId;status='ready';createdUtc=[DateTime]::UtcNow.AddMinutes(-21).ToString('o');original=$expiredText;originalHash=(Get-OrchPromptOriginalHash $expiredText);draft=$expiredText;error=''}
Write-OrchPromptCleanRecord $root $expiredId $expiredRecord
$expiredPath = Get-OrchPromptCleanPath $root $expiredId; $expiredBefore = [IO.File]::ReadAllBytes($expiredPath)
$expiredView = Get-OrchPromptCleanPublicStatus -Root $root -Id $expiredId
$expiredAfter = [IO.File]::ReadAllBytes($expiredPath)
Check 'TTL renders an expired preview as failed without deleting or rewriting its record' ($expiredView.status -eq 'failed' -and $expiredView.error -match 'expired' -and [IO.File]::Exists($expiredPath) -and [Convert]::ToBase64String($expiredBefore) -ceq [Convert]::ToBase64String($expiredAfter)) ''
$reapedMalicious = Stop-OrchPromptCleanTimedOutWorker -Root $root -Id $readonlyId
$afterMaliciousBytes = [IO.File]::ReadAllBytes($readonlyPath)
Check 'tampered identity and fake sentinel matching its JSON cannot stop or mutate another process/job' (-not $reapedMalicious -and $script:stopCalls -eq 0 -and [Convert]::ToBase64String($beforeBytes) -ceq [Convert]::ToBase64String($afterMaliciousBytes) -and [IO.File]::Exists((Join-Path (Get-OrchPromptCleanDirectory $root) 'active.lock'))) ''

# Path reparse seams cover both job records and worker identity records before any read.
$env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH = $readonlyPath
$leafBlocked = $null -eq (Read-OrchPromptCleanRecord $root $readonlyId)
$env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH = Get-OrchPromptCleanDirectory $root
$ancestorBlocked = $null -eq (Read-OrchPromptCleanRecord $root $readonlyId) -and $null -eq (Read-OrchPromptCleanIdentity $root $readonlyId)
Remove-Item Env:ORCH_TEST_CHAT_MEDIA_REPARSE_PATH -ErrorAction SilentlyContinue
Check 'record and identity readers reject redirected leaves and ancestor directories' ($leafBlocked -and $ancestorBlocked) ''

# A valid canonical worker identity can be reaped only by the explicit maintenance helper.
$validId = [guid]::NewGuid().ToString('N'); $validText = 'Keep this exact.'
$validCreated = [DateTime]::UtcNow.AddSeconds(-20)
$validRecord = [ordered]@{id=$validId;status='pending';createdUtc=$validCreated.ToString('o');original=$validText;originalHash=(Get-OrchPromptOriginalHash $validText);draft='';error=''}
Write-OrchPromptCleanRecord $root $validId $validRecord
$workerPath = [IO.Path]::GetFullPath((Join-Path $labRoot 'scripts\orch\OrchPromptRefinementWorker.ps1'))
$realProcTime = [DateTime]::UtcNow
$realProcTime = [DateTime]::SpecifyKind($realProcTime.AddTicks(-($realProcTime.Ticks % [TimeSpan]::TicksPerMillisecond)), [DateTimeKind]::Utc)
$validIdentity = [ordered]@{pid=9002;creationUtc=$realProcTime.ToString('o');startTicks='';startedUtc=$validCreated.AddSeconds(1).ToString('o');workerPath=$workerPath;root=[IO.Path]::GetFullPath($root);jobId=$validId}
$validCommand = 'C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe -NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $workerPath + '" -Root "' + $root + '" -JobId ' + $validId
[IO.File]::WriteAllText((Get-OrchPromptCleanIdentityPath $root $validId),(ConvertTo-Json $validIdentity -Compress),(New-Object Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path (Get-OrchPromptCleanDirectory $root) 'active.lock'),$validId,(New-Object Text.UTF8Encoding($false)))
$validProc = [ordered]@{ProcessId=9002;Name='powershell.exe';CreationDate=$realProcTime;CommandLine=$validCommand}
[IO.File]::WriteAllText($fakeProcPath,(ConvertTo-Json $validProc -Compress),(New-Object Text.UTF8Encoding($false)))
$validReaped = Stop-OrchPromptCleanTimedOutWorker -Root $root -Id $validId
$validAfter = Read-OrchPromptCleanRecord $root $validId
Check 'explicit reap accepts only exact canonical worker/root/job and creation identity' ($validReaped -and $script:stopCalls -eq 1 -and $validAfter.status -eq 'failed' -and $validAfter.error -match 'timed out') "reaped=$validReaped stops=$script:stopCalls"
Remove-Item Env:ORCH_TEST_PROMPT_CLEAN_MODE -ErrorAction SilentlyContinue
Remove-Item Env:ORCH_TEST_PROMPT_CLEAN_PROCESS_RECORD -ErrorAction SilentlyContinue
Write-Host "RESULT: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
