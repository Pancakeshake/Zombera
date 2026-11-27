# Test-ChatJobRetry.ps1 - guarded worker-leaf retry and lineage tests (fake provider only).
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = Join-Path $repo 'test-state'
$root = Join-Path $testBase ('retry-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root -Force
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name $Detail" }
}
function Write-Json([string] $Path, $Value) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = New-Item -ItemType Directory -Path $dir -Force }
    [IO.File]::WriteAllText($Path, ((ConvertTo-Json -InputObject $Value -Depth 8 -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
. (Join-Path $repo 'scripts\orch\OrchStore.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatOps.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadGrandPlan.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadActions.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendNonces.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatJobRetry.ps1')

$script:passes = 0; $script:failures = 0; $script:launches = 0
$script:nextRunState = 'failed'; $script:mode = 'deepseek'; $script:hold = $false
$script:pool = @('luna')
$script:fixtureImage = Join-Path $root 'original-upload.png'
[IO.File]::WriteAllBytes($script:fixtureImage, [byte[]](137,80,78,71,13,10,26,10))
$ancestorData = Join-Path $root 'ancestor-data'
$null = New-Item -ItemType Directory -Path $ancestorData -Force
$ancestorFile = Join-Path $ancestorData 'safe.txt'
[IO.File]::WriteAllText($ancestorFile, 'fixture')
$ancestorLink = Join-Path $testBase ('retry-parent-link-' + [guid]::NewGuid().ToString('N'))
$null = cmd.exe /c ('mklink /J "' + $ancestorLink + '" "' + $root + '"') 2>&1
if ($LASTEXITCODE -ne 0) { throw 'fixture could not create the ancestor reparse junction' }
$script:fixtureAttachment = [pscustomobject]@{ id='fake-upload-001'; path=$script:fixtureImage; mime='image/png'; alt='original user image'; source='user-upload' }
Check 'a reparse ancestor above an otherwise ordinary root is refused' `
    (-not (Test-OrchChatRetrySafePath -Root (Join-Path $ancestorLink 'ancestor-data') -Path (Join-Path $ancestorLink 'ancestor-data\safe.txt'))) ''
function Get-OrchMode { param([string] $Root) return $script:mode }
function Get-OrchReadState { param([string] $Root) return [pscustomobject]@{ State=[pscustomobject]@{ holds=@() } } }
function Test-OrchHoldSet { param($State,[string] $Name) return [bool]$script:hold }
function Read-OrchProfileConfig { param([string] $Root) return [pscustomobject]@{ workerAuto=$false; workers=@($script:pool) } }
function Get-OrchWorkerAvailability {
    param([string] $Root,[string] $Id,[DateTime] $NowUtc=[DateTime]::UtcNow)
    if ($Id -eq 'luna') { return [pscustomobject]@{ available=$true; reason='fixture'; provider='codex'; model='gpt-6.2-astra' } }
    return [pscustomobject]@{ available=($Id -eq 'deepseek'); reason='fixture'; provider=$Id; model='deepseek-flash' }
}
function Resolve-OrchChatUploadIds { param([string] $Root,[string[]] $Ids) if (@($Ids).Count -eq 1 -and [string]$Ids[0] -ceq 'fake-upload-001') { return @($script:fixtureAttachment) }; throw 'unexpected image ID' }
function Invoke-OrchThreadDeepSeek {
    param([string] $Root,[string] $Name,[string] $TaskFile,[string] $Lab,[int] $TimeoutSec=3600,[string] $MessageId='', [string] $SessionId='')
    $script:launches++
    $runDir = Join-Path $Lab ('artifacts\agent-bridge\run-' + $MessageId)
    $null = New-Item -ItemType Directory -Path $runDir -Force
    $failed = ($script:nextRunState -eq 'failed')
    $record = [ordered]@{ ok=(-not $failed); exitCode=$(if($failed){1}else{0}); runDir=$runDir; final=$(if($failed){''}else{'REPLY: fake success'}); sessionId='fixture-session' }
    # DeepSeek's native contract is the canonical JSON record on bridge stdout;
    # no run.json is required for a retryable terminal failure.
    $out = Join-Path (Get-OrchThreadDir $Root $Name) ('.run-' + $MessageId + '.out.txt')
    [IO.File]::WriteAllText($out, ((ConvertTo-Json -InputObject $record -Compress -Depth 8) + "`n"), (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{ pid=0; stdoutPath=$out; stderrPath=''; runDir=$runDir; startedUtc=(New-OrchThreadUtc); startedLowerBoundUtc=(New-OrchThreadUtc) }
}
function Invoke-OrchThreadCodex {
    param([string] $Root,[string] $Name,[string] $TaskFile,[string] $Lab,[int] $TimeoutSec=3600,[string] $MessageId='',
        [string] $SessionId='',[string] $Model='',[string] $Effort='',[string] $ProfileId='',[string] $Role='',[string] $Address='', [string[]] $Attachments=@())
    $script:launches++
    $runDir = Join-Path $Lab ('artifacts\agent-bridge\run-' + $MessageId)
    $null = New-Item -ItemType Directory -Path $runDir -Force
    $failed = ($script:nextRunState -eq 'failed')
    $record = [ordered]@{ provider='codex'; ok=(-not $failed); exitCode=$(if($failed){1}else{0}); runDir=$runDir; final=$(if($failed){''}else{'REPLY: fake success'}); sessionId='fixture-codex'; model=$Model }
    Write-Json (Join-Path $runDir 'run.json') $record
    $out = Join-Path (Get-OrchThreadDir $Root $Name) ('.run-' + $MessageId + '.out.txt')
    [IO.File]::WriteAllText($out, ((ConvertTo-Json -InputObject $record -Compress -Depth 8) + "`n"), (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{ pid=0; stdoutPath=$out; stderrPath=''; runDir=$runDir; startedUtc=(New-OrchThreadUtc); startedLowerBoundUtc=(New-OrchThreadUtc) }
}

function Add-TestParent {
    param([string] $ThreadName = 'grandplan')
    $parentId = New-OrchThreadId; $clientId = [guid]::NewGuid().ToString()
    $text = 'Original user task with exact text and a clear requested worker scope.'
    $hash = Get-OrchChatSendPayloadHash -Name $ThreadName -Text $text -Route 'codex' -ProfileId 'gpt62-astra-high' -WorkerAuto $false -Workers @('deepseek')
    $reservation = Begin-OrchChatSendNonce -Root $root -ClientSendId $clientId -PayloadHash $hash -Name $ThreadName -ServerMessageId $parentId
    $receipt = [ordered]@{ ok=$true; action='chat-send'; clientSendId=$clientId; id=$parentId; status='sent' }
    $null = Complete-OrchChatSendNonce -Root $root -ClientSendId $clientId -PayloadHash $hash -Name $ThreadName -Receipt $receipt
    $null = Add-OrchThreadMessage -Root $root -Name $ThreadName -From 'user' -Route 'codex' -Text $text -Status 'sent' -Id $parentId -Extra (@{ clientSendId=$clientId; clientPayloadHash=$hash; profileId='gpt62-astra-high' })
    return [pscustomobject]@{ messageId=$parentId; clientSendId=$clientId; text=$text }
}

function New-ManualFailureFixture {
    param([string] $Name, [switch] $MissingLineage, [switch] $NoFailureRow, [switch] $Pending, [switch] $BadNonce, [switch] $Malformed, [switch] $Unowned, [switch] $WrongProvider)
    $parent = Add-TestParent
    $jobId = New-OrchThreadId
    $lab = Join-Path $root ('threads-labs\' + $Name)
    $runDir = Join-Path $lab ('artifacts\agent-bridge\run-' + $jobId)
    $taskFile = Join-Path (Get-OrchThreadDir $root $Name) 'turn-original.md'
    $null = New-Item -ItemType Directory -Path $runDir -Force
    $null = New-Item -ItemType Directory -Path (Get-OrchThreadDir $root $Name) -Force
    [IO.File]::WriteAllText($taskFile, 'original server task')
    $stdoutPath = Join-Path (Get-OrchThreadDir $root $Name) ('.run-' + $jobId + '.out.txt')
    [IO.File]::WriteAllText($stdoutPath, "`n")
    $evidenceRun = $runDir
    if ($Unowned) { $evidenceRun = Join-Path $root 'outside\run'; $null = New-Item -ItemType Directory -Path $evidenceRun -Force }
    if ($Malformed) { [IO.File]::WriteAllText((Join-Path $runDir 'run.json'), '{bad') }
    else { Write-Json (Join-Path $runDir 'run.json') ([ordered]@{ provider=$(if($WrongProvider){'codex'}else{'deepseek'}); ok=$false; exitCode=1; runDir=$runDir }) }
    $clientForJob = [string]$parent.clientSendId
    if ($BadNonce) { $clientForJob = [guid]::NewGuid().ToString() }
    $extra = @{ role='worker'; workerId='deepseek'; provider='deepseek'; model='deepseek-flash'; taskType='fully-specified-implementation' }
    if (-not $MissingLineage) { $extra.parentMessageId=$parent.messageId; $extra.parentClientSendId=$clientForJob }
    $null = Add-OrchThreadMessage -Root $root -Name $Name -From 'grandplan' -Route 'worker' -Text 'original server task' -Status 'sent' -Id $jobId -Extra $extra
    if ($Pending) { Write-Json (Join-Path (Get-OrchThreadDir $root $Name) ('.pending-' + $jobId + '.json')) @{ messageId=$jobId; name=$Name; pid=0 } }
    if (-not $NoFailureRow) {
        $e = [ordered]@{ name=$Name; messageId=$jobId; provider='deepseek'; workerId='deepseek'; lab=$lab; runDir=$evidenceRun; taskFile=$taskFile; stdoutPath=$stdoutPath; parentMessageId=$parent.messageId; parentClientSendId=$parent.clientSendId; processAlive=$false; terminal='failed' }
        $null = Add-OrchThreadSystem -Root $root -Name $Name -Text 'failed: fixture terminal run' -SourceId ('run-failed:' + $jobId) -Extra (@{ retryEvidence=$e })
    }
    return [pscustomobject]@{ name=$Name; messageId=$jobId; parent=$parent; lab=$lab; runDir=$runDir; taskFile=$taskFile }
}

# Actual worker launch + collector path creates the retry evidence from a failed provider run.
$parent = Add-TestParent
$script:nextRunState = 'failed'
$originalText = 'Implement this narrowly scoped change and retain the image context.'
$jobId = New-OrchThreadId
$sent = Start-OrchThreadWorkerTurn -Root $root -Name 'retry-leaf' -Text $originalText -MessageId $jobId -WorkerId 'luna' `
    -WorkerAuto $false -Workers @('luna') -Attachments @($script:fixtureAttachment) -RequestedProfile 'worker-pool' -RoutingReason 'test' `
    -ParentMessageId $parent.messageId -ParentClientSendId $parent.clientSendId
$collected = Collect-OrchThreadRuns -Root $root -Name 'retry-leaf'
$eligibility = Get-OrchChatRetryEligibility -Root $root -Name 'retry-leaf' -MessageId $jobId
Check 'terminal provider failure is collected with verified server lineage and exact run/task identity' `
    ($sent.ok -and $collected.failed -eq 1 -and $eligibility.eligible -and $eligibility.job.text -ceq $originalText) $eligibility.reason
$activeSibling = Join-Path (Get-OrchThreadDir $root 'retry-leaf') ('.pending-' + (New-OrchThreadId) + '.json')
Write-Json $activeSibling @{ messageId='active-sibling'; name='retry-leaf'; pid=0 }
$activeEligibility = Get-OrchChatRetryEligibility -Root $root -Name 'retry-leaf' -MessageId $jobId
Remove-Item -LiteralPath $activeSibling
Check 'a different active attempt in the same thread blocks retry eligibility' (-not $activeEligibility.eligible) $activeEligibility.reason

# Refused mode, hold, and changed current pool never invoke the fake provider.
$before = $script:launches
$script:mode = 'shadow'
$modeReply = Invoke-OrchChatJobRetry -Root $root -Body ([pscustomobject]@{ action='retry'; kind='chat-job'; name='retry-leaf'; messageId=$jobId; clientSendId=[guid]::NewGuid().ToString() })
$script:mode = 'deepseek'; $script:hold = $true
$holdReply = Invoke-OrchChatJobRetry -Root $root -Body ([pscustomobject]@{ action='retry'; kind='chat-job'; name='retry-leaf'; messageId=$jobId; clientSendId=[guid]::NewGuid().ToString() })
$script:hold = $false; $script:pool = @('deepseek')
$poolReply = Invoke-OrchChatJobRetry -Root $root -Body ([pscustomobject]@{ action='retry'; kind='chat-job'; name='retry-leaf'; messageId=$jobId; clientSendId=[guid]::NewGuid().ToString() })
Check 'mode, current bridge-launch hold and changed worker pool all fail closed' `
    ($modeReply.status -eq 'refused' -and $holdReply.status -eq 'refused' -and $poolReply.status -eq 'refused' -and $script:launches -eq $before) ''

# Fresh idempotency key dispatches exactly once with the original server text and scope.
$script:pool = @('luna'); $script:nextRunState = 'success'
$attemptId = [guid]::NewGuid().ToString()
$body = [pscustomobject]@{ action='retry'; kind='chat-job'; name='retry-leaf'; messageId=$jobId; clientSendId=$attemptId
    text='FORGED BODY TEXT'; provider='luna'; model='forged-model'; sessionId='forged-session'
    taskFile='C:\outside\task.md'; command='FORGED COMMAND'; path='C:\outside'; attachmentIds=@('forged-image-id') }
$before = $script:launches
$retry = Invoke-OrchChatJobRetry -Root $root -Body $body
$retryRow = @((Read-OrchThreadMessagesTail -Root $root -Name 'retry-leaf' -Last 2000) | Where-Object { [string]$_.id -ceq [string]$retry.id })[0]
$pendingPath = Join-Path (Get-OrchThreadDir $root 'retry-leaf') ('.pending-' + [string]$retry.id + '.json')
$retryPending = Read-OrchThreadPending $pendingPath
Check 'retry dispatch is queued once and preserves original text, root lineage and attempt identity' `
    ($retry.ok -and $retry.status -eq 'queued' -and $retry.retryOf -eq $jobId -and $script:launches -eq ($before + 1) -and
     [string]$retryRow.text -ceq $originalText -and [string]$retryRow.parentMessageId -ceq $parent.messageId -and
     [string]$retryRow.parentClientSendId -ceq $parent.clientSendId -and [string]$retryRow.retryOf -ceq $jobId -and
     [string]$retryPending.retryClientSendId -ceq $attemptId -and [string]$retryPending.provider -ceq 'codex' -and
     [string]$retryPending.model -ceq 'gpt-6.2-astra' -and [string]$retryPending.sessionId -cne 'forged-session' -and
     [string]$retryPending.taskFile -cne [string]$body.taskFile -and @($retryPending.attachmentIds).Count -eq 1 -and
     [string]$retryPending.attachmentIds[0] -ceq 'fake-upload-001' -and
     [IO.File]::ReadAllText([string]$retryPending.taskFile,[Text.Encoding]::UTF8).Contains($script:fixtureImage)) ''
$again = Invoke-OrchChatJobRetry -Root $root -Body $body
Check 'same retry nonce replays its receipt without launching again' ($again.id -eq $retry.id -and $script:launches -eq ($before + 1)) ''
$conflict = $false
try { $null = Invoke-OrchChatJobRetry -Root $root -Body ([pscustomobject]@{ action='retry'; kind='chat-job'; name='retry-leaf'; messageId=(New-OrchThreadId); clientSendId=$attemptId }) }
catch { $conflict = ($_.Exception.Data['OrchHttpStatus'] -eq 409) }
Check 'same retry nonce with a changed request conflicts' $conflict ''
$afterRetry = Get-OrchChatRetryEligibility -Root $root -Name 'retry-leaf' -MessageId $jobId
Check 'a new retry nonce is refused after the original leaf already has an attempt' (-not $afterRetry.eligible -and $afterRetry.job.currentAttemptId -eq $retry.id) $afterRetry.reason

# Read-only eligibility refuses success, unresolved pending, absent or malformed terminal evidence, and forged ancestry.
$success = New-ManualFailureFixture -Name 'success-leaf' -NoFailureRow
$successRun = Join-Path $success.runDir 'run.json'
Write-Json $successRun @{ provider='deepseek'; ok=$true; exitCode=0; runDir=$success.runDir }
$running = New-ManualFailureFixture -Name 'running-leaf' -Pending
$missing = New-ManualFailureFixture -Name 'missing-evidence' -NoFailureRow
$malformed = New-ManualFailureFixture -Name 'malformed-evidence' -Malformed
$unowned = New-ManualFailureFixture -Name 'unowned-evidence' -Unowned
$forged = New-ManualFailureFixture -Name 'forged-lineage' -BadNonce
$wrongProvider = New-ManualFailureFixture -Name 'wrong-provider' -WrongProvider
$rootJob = Get-OrchChatRetryEligibility -Root $root -Name 'grandplan' -MessageId $parent.messageId
$beforeCount = (Read-OrchThreadMessagesTail -Root $root -Name 'success-leaf' -Last 2000).Count
$checks = @(
    (Get-OrchChatRetryEligibility -Root $root -Name $success.name -MessageId $success.messageId),
    (Get-OrchChatRetryEligibility -Root $root -Name $running.name -MessageId $running.messageId),
    (Get-OrchChatRetryEligibility -Root $root -Name $missing.name -MessageId $missing.messageId),
    (Get-OrchChatRetryEligibility -Root $root -Name $malformed.name -MessageId $malformed.messageId),
    (Get-OrchChatRetryEligibility -Root $root -Name $unowned.name -MessageId $unowned.messageId),
    (Get-OrchChatRetryEligibility -Root $root -Name $forged.name -MessageId $forged.messageId)
    (Get-OrchChatRetryEligibility -Root $root -Name $wrongProvider.name -MessageId $wrongProvider.messageId)
)
$afterCount = (Read-OrchThreadMessagesTail -Root $root -Name 'success-leaf' -Last 2000).Count
Check 'success, pending, missing/malformed evidence, unowned run, forged lineage and GrandPlan root are refused' `
    (@($checks | Where-Object { [bool]$_.eligible }).Count -eq 0 -and -not $rootJob.eligible -and $afterCount -eq $beforeCount) ''

Write-Host "chat job retry: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
