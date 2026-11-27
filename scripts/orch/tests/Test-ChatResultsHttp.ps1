# Test-ChatResultsHttp.ps1 - authenticated route and tagged conflict integration fixtures.
# All state stays under this lab's test-state; no provider/model action is run.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
Add-Type -AssemblyName System.Web
$root = Join-Path (Join-Path $labRoot 'test-state') ('chat-results-http-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path (Join-Path $root 'threads') -Force
$null = New-Item -ItemType Directory -Path (Join-Path $root 'handoff') -Force
$script:passes = 0; $script:failures = 0; $script:actionCalls = 0; $script:providerCalls = 0
function Check([string]$What,[bool]$Ok,[string]$Detail='') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" } else { $script:failures++; Write-Host "  FAIL  $What $Detail" }
}
function Get-TreeSnapshot([string]$Path) {
    return (@(Get-ChildItem -LiteralPath $Path -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object {
        $_.FullName + '|' + $_.Length + '|' + $_.LastWriteTimeUtc.Ticks
    } | Sort-Object) -join "`n")
}
. (Join-Path $labRoot 'scripts\orch\OrchServeHttp.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeSnapshot.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServeActions.ps1')
$script:OrchServeToken = 'results-test-token'
function Enter-OrchServeActionLock { param([string]$Root,[int]$TimeoutMs) return [pscustomobject]@{ ok=$true } }
function Exit-OrchServeActionLock { param($Lock) }
function Start-OrchThreadGrandPlanTurn { $script:providerCalls++; throw 'must not launch' }
function New-ResultHttpContext([string]$Url,[string]$Method='GET',[string]$Token='results-test-token',[string]$Origin='http://127.0.0.1:12345',[string]$HostHeader='127.0.0.1:12345',[string]$Body='') {
    $bytes=(New-Object Text.UTF8Encoding($false)).GetBytes($Body)
    $input=New-Object IO.MemoryStream(,$bytes); $output=New-Object IO.MemoryStream
    $uri=[uri]('http://127.0.0.1:12345'+$Url)
    $request=[pscustomobject]@{ HttpMethod=$Method; Headers=@{Host=$HostHeader;Origin=$Origin;'X-Orch-Token'=$Token}; Url=$uri; QueryString=[System.Web.HttpUtility]::ParseQueryString($uri.Query); ContentLength64=$bytes.Length; InputStream=$input }
    $response=[pscustomobject]@{ Headers=@{}; OutputStream=$output; StatusCode=0; ContentType=''; ContentLength64=[long]0 }
    return [pscustomobject]@{ Request=$request; Response=$response; Output=$output }
}
function Call-ResultHttp([string]$Url,[string]$Method='GET',[string]$Token='results-test-token',[string]$Origin='http://127.0.0.1:12345',[string]$HostHeader='127.0.0.1:12345',[string]$Body='') {
    $ctx=New-ResultHttpContext $Url $Method $Token $Origin $HostHeader $Body
    Invoke-OrchServeRequest -Context $ctx -Root $root -Port 12345
    $json=$null; try { $json=ConvertFrom-Json ((New-Object Text.UTF8Encoding($false)).GetString($ctx.Output.ToArray())) } catch { }
    return [pscustomobject]@{ Code=[int]$ctx.Response.StatusCode; Json=$json }
}
$before=Get-TreeSnapshot $root
$jobs=Call-ResultHttp '/api/chat-jobs?name=grandplan'
$search=Call-ResultHttp '/api/chat-search?name=grandplan&q=zz&last=40'
Check 'authenticated jobs and search endpoints return bounded read-only payloads' ($jobs.Code -eq 200 -and $jobs.Json.ok -and $jobs.Json.name -eq 'grandplan' -and @($jobs.Json.jobs).Count -eq 0 -and $search.Code -eq 200 -and $search.Json.ok -and $search.Json.name -eq 'grandplan' -and @($search.Json.results).Count -eq 0) "jobs=$($jobs.Code) search=$($search.Code)"
$noTokenJobs=Call-ResultHttp '/api/chat-jobs?name=grandplan' 'GET' ''
$noTokenSearch=Call-ResultHttp '/api/chat-search?name=grandplan&q=zz' 'GET' ''
$foreignOrigin=Call-ResultHttp '/api/chat-jobs?name=grandplan' 'GET' 'results-test-token' 'http://evil.example'
$foreignHost=Call-ResultHttp '/api/chat-search?name=grandplan&q=zz' 'GET' 'results-test-token' 'http://127.0.0.1:12345' 'evil.example:12345'
Check 'missing token and foreign Origin or Host are rejected before helper calls' ($noTokenJobs.Code -eq 403 -and $noTokenSearch.Code -eq 403 -and $foreignOrigin.Code -eq 403 -and $foreignHost.Code -eq 403) "token=$($noTokenJobs.Code)/$($noTokenSearch.Code) origin=$($foreignOrigin.Code) host=$($foreignHost.Code)"
$badQuery=Call-ResultHttp '/api/chat-search?name=grandplan&q=x'
$badLast=Call-ResultHttp '/api/chat-jobs?name=grandplan&last=51'
$badName=Call-ResultHttp '/api/chat-jobs?name=BadName'
$badLastText=Call-ResultHttp '/api/chat-search?name=grandplan&q=xx&last=nope'
Check 'invalid name, query and over-limit or malformed last are bounded 400 errors' ($badQuery.Code -eq 400 -and $badLast.Code -eq 400 -and $badName.Code -eq 400 -and $badLastText.Code -eq 400 -and $badLast.Json.error.Length -lt 200) "q=$($badQuery.Code) last=$($badLast.Code) name=$($badName.Code) lastText=$($badLastText.Code)"
function Invoke-OrchChatJobRetry { param([string]$Root,$Body) $script:actionCalls++; return [ordered]@{ok=$true;action='retry';kind='chat-job';clientSendId=[string]$Body.clientSendId;id='server-row';retryOf=[string]$Body.messageId;status='queued'} }
$retryBody=ConvertTo-Json -InputObject ([ordered]@{action='retry';kind='chat-job';name='worker-chat';messageId='failed-leaf';clientSendId='a392aa20-e568-4e0e-aec1-7bb0e978bd8e'}) -Compress
$retry=Call-ResultHttp '/api/action' 'POST' 'results-test-token' 'http://127.0.0.1:12345' '127.0.0.1:12345' $retryBody
Check 'HTTP retry action dispatches chat-job kind to the dedicated retry helper' ($retry.Code -eq 200 -and $retry.Json.ok -and $retry.Json.kind -eq 'chat-job' -and $retry.Json.retryOf -eq 'failed-leaf' -and $script:actionCalls -eq 1) "status=$($retry.Code) json=$(ConvertTo-Json $retry.Json -Compress)"
$script:actionCalls=0
function Invoke-OrchServeAction { param([string]$Action,$Body,[string]$Root) $script:actionCalls++; $ex=New-Object Exception('conflict'); $ex.Data['OrchExit']=4; $ex.Data['OrchHttpStatus']=409; $ex.Data['OrchErrorCode']='clientSendId_conflict'; $ex.Data['ClientSendId']=[string]$Body.clientSendId; throw $ex }
$conflictBody=ConvertTo-Json -InputObject ([ordered]@{action='chat-send';name='grandplan';text='changed';clientSendId='a392aa20-e568-4e0e-aec1-7bb0e978bd8e'}) -Compress
$conflict=Call-ResultHttp '/api/action' 'POST' 'results-test-token' 'http://127.0.0.1:12345' '127.0.0.1:12345' $conflictBody
Check 'actual HTTP action catch maps only tagged nonce conflicts to stable 409 JSON' ($conflict.Code -eq 409 -and $conflict.Json.ok -eq $false -and $conflict.Json.code -eq 'clientSendId_conflict' -and $conflict.Json.clientSendId -eq 'a392aa20-e568-4e0e-aec1-7bb0e978bd8e' -and $script:actionCalls -eq 1) "status=$($conflict.Code) json=$(ConvertTo-Json $conflict.Json -Compress)"
$script:actionCalls=0
function Invoke-OrchServeAction { param([string]$Action,$Body,[string]$Root) $script:actionCalls++; $ex=New-Object Exception('ordinary failure'); $ex.Data['OrchExit']=4; throw $ex }
$ordinary=Call-ResultHttp '/api/action' 'POST' 'results-test-token' 'http://127.0.0.1:12345' '127.0.0.1:12345' $conflictBody
Check 'untagged OrchExit 4 is not reclassified as the nonce 409 conflict' ($ordinary.Code -eq 500 -and $ordinary.Json.error -eq 'ordinary failure' -and $script:actionCalls -eq 1) "status=$($ordinary.Code) body=$(ConvertTo-Json $ordinary.Json -Compress)"
$after=Get-TreeSnapshot $root
Check 'GET endpoints do not write state, invoke actions or call a provider/model' ($before -eq $after -and $script:providerCalls -eq 0) "actions=$script:actionCalls providers=$script:providerCalls"
Write-Host ("chat results HTTP: passes={0} failures={1}" -f $script:passes,$script:failures)
if ($script:failures -gt 0) { exit 1 }
exit 0
