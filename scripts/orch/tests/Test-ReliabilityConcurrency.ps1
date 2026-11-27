# Test-ReliabilityConcurrency.ps1 - parallel duplicate chat sends and retries with real
# separate PowerShell processes. Fake providers only. Windows PowerShell 5.1.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $repo 'test-state') ('reliability-concurrency-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $root -Force
$fixtures = Join-Path $PSScriptRoot 'fixtures'
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-Json([string] $Path, $Value) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, ((ConvertTo-Json -InputObject $Value -Depth 8 -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function Read-Json([string] $Path) {
    if (-not [IO.File]::Exists($Path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop) } catch { return $null }
}
function Quote-Arg([string] $Value) { if ($Value -match '[\s"]') { return '"' + ($Value -replace '"', '\"') + '"' }; return '"' + $Value + '"' }
function Start-FixtureProcess {
    param([string] $Script, [string[]] $Arguments)
    $line = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $Script) + @($Arguments) | ForEach-Object { Quote-Arg ([string]$_) }) -join ' '
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = Join-Path $PSHOME 'powershell.exe'
    $psi.Arguments = $line
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $creationTimeUtc = $p.StartTime.ToUniversalTime()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    return [pscustomobject]@{ Process=$p; CreationTimeUtc=$creationTimeUtc; OutTask=$outTask; ErrTask=$errTask }
}
function Wait-FixtureProcess {
    param($Handle, [int] $TimeoutSec = 90)
    $exited = $Handle.Process.WaitForExit($TimeoutSec * 1000)
    if (-not $exited) { Stop-OrchTestTree -RootId $Handle.Process.Id -StartedAfter $Handle.CreationTimeUtc }
    $outText = ''; $errText = ''
    try { if ($Handle.OutTask.Wait(5000)) { $outText = $Handle.OutTask.Result } } catch { }
    try { if ($Handle.ErrTask.Wait(5000)) { $errText = $Handle.ErrTask.Result } } catch { }
    $code = -999
    if ($Handle.Process.HasExited) { $code = [int]$Handle.Process.ExitCode }
    return [pscustomobject]@{ exit=$code; out=$outText; err=$errText }
}
. (Join-Path $repo 'scripts\orch\OrchStore.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreads.ps1')
. (Join-Path $repo 'scripts\orch\OrchDispatchJournal.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendNonces.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatSendRecovery.ps1')
. (Join-Path $repo 'scripts\orch\OrchChatJobRetry.ps1')
. (Join-Path $fixtures 'ReliabilityCommon.ps1')

function New-TestParent {
    $parentId = New-OrchThreadId
    $clientId = [guid]::NewGuid().ToString()
    $text = 'Original user request with trusted lineage.'
    $hash = Get-OrchChatSendPayloadHash -Name 'grandplan' -Text $text -Route 'deepseek' -ProfileId '' -WorkerAuto $false
    $null = Begin-OrchChatSendNonce -Root $root -ClientSendId $clientId -PayloadHash $hash -Name 'grandplan' -ServerMessageId $parentId
    $null = Complete-OrchChatSendNonce -Root $root -ClientSendId $clientId -PayloadHash $hash -Name 'grandplan' -Receipt ([ordered]@{ ok=$true; action='chat-send'; clientSendId=$clientId; id=$parentId; status='sent' })
    $null = Add-OrchThreadMessage -Root $root -Name 'grandplan' -From 'user' -Route 'deepseek' -Text $text -Status 'sent' -Id $parentId `
        -Extra @{ clientSendId=$clientId; clientPayloadHash=$hash; role='user' }
    return [pscustomobject]@{ messageId=$parentId; clientSendId=$clientId; text=$text }
}
function New-FailedJob {
    param([string] $Name, $Parent)
    $jobId = New-OrchThreadId
    $text = 'Retry fixture task for ' + $Name
    $threadDir = Get-OrchThreadDir $root $Name
    $null = New-Item -ItemType Directory -Path $threadDir -Force
    $lab = Join-Path $root ('threads-labs\' + $Name)
    $runDir = Join-Path $lab ('artifacts\agent-bridge\run-' + $jobId)
    $null = New-Item -ItemType Directory -Path $runDir -Force
    $taskFile = Join-Path $threadDir 'turn-1.md'
    [IO.File]::WriteAllText($taskFile, 'fixture task')
    $stdout = Join-Path $threadDir ('.run-' + $jobId + '.out.txt')
    [IO.File]::WriteAllText($stdout, "`n")
    Write-Json (Join-Path $runDir 'run.json') ([ordered]@{ provider='deepseek'; ok=$false; exitCode=1; runDir=$runDir })
    $null = Add-OrchThreadMessage -Root $root -Name $Name -From 'grandplan' -Route 'worker' -Text $text -Status 'sent' -Id $jobId `
        -Extra @{ role='worker'; workerId='deepseek'; provider='deepseek'; model='deepseek-flash'; parentMessageId=$Parent.messageId; parentClientSendId=$Parent.clientSendId }
    $evidence = [ordered]@{
        name=$Name; messageId=$jobId; provider='deepseek'; workerId='deepseek'; lab=$lab; runDir=$runDir
        taskFile=$taskFile; stdoutPath=$stdout; parentMessageId=$Parent.messageId; parentClientSendId=$Parent.clientSendId
        processAlive=$false; terminal='failed'; evidenceSource='fixture'
    }
    $null = Add-OrchThreadSystem -Root $root -Name $Name -Text 'failed: fixture terminal run' -SourceId ('run-failed:' + $jobId) -Extra @{ retryEvidence=$evidence }
    return [pscustomobject]@{ name=$Name; jobId=$jobId; text=$text; lab=$lab }
}

# --- simultaneous duplicate chat send ---------------------------------------
$chatController = Join-Path $fixtures 'ReliabilityChatSendController.ps1'
$providerScript = Join-Path $fixtures 'ReliabilityFakeProvider.ps1'
$chatBarrier = Join-Path $root 'chat-barrier'
$chatCounter = Join-Path $root 'chat-counter.txt'
$chatId = [guid]::NewGuid().ToString()
$chatText = 'parallel duplicate chat send'
$chatA = Join-Path $root 'chat-a.json'; $chatB = Join-Path $root 'chat-b.json'
$argsBase = @('-StateRoot',$root,'-ClientSendId',$chatId,'-Text',$chatText,'-Name','parallel-chat','-BarrierDir',$chatBarrier,'-CounterPath',$chatCounter,'-ProviderScript',$providerScript)
$handleA = Start-FixtureProcess -Script $chatController -Arguments (@($argsBase) + @('-ResultPath',$chatA,'-Role','a'))
$handleB = Start-FixtureProcess -Script $chatController -Arguments (@($argsBase) + @('-ResultPath',$chatB,'-Role','b'))
$runA = Wait-FixtureProcess $handleA
$runB = Wait-FixtureProcess $handleB
$infoA = Read-Json $chatA; $infoB = Read-Json $chatB
$chatRows = @(Read-OrchThreadMessages -Root $root -Name 'parallel-chat')
$chatUserRows = @($chatRows | Where-Object { [string]$_.from -eq 'user' })
$chatMarker = Join-Path $chatBarrier 'a.provider.started'
Check 'two simultaneous same-UUID chat sends launch the provider exactly once' `
    ($runA.exit -eq 0 -and $runB.exit -eq 0 -and (Get-ReliabilityCounter $chatCounter) -eq 1 -and [IO.File]::Exists($chatMarker)) `
    "exitA=$($runA.exit) exitB=$($runB.exit) count=$(Get-ReliabilityCounter $chatCounter) marker=$([IO.File]::Exists($chatMarker))"
Check 'both simultaneous chat callers see one stable server id and one user row' `
    ($null -ne $infoA -and $null -ne $infoB -and -not [string]::IsNullOrWhiteSpace([string]$infoA.receipt.id) -and
     [string]$infoA.receipt.id -eq [string]$infoB.receipt.id -and $chatUserRows.Count -eq 1 -and
     [string]$chatUserRows[0].id -eq [string]$infoA.receipt.id -and
     [string]$infoA.receipt.status -in @('sent','accepted','checking','unknown','running','completed','dispatching') -and
     [string]$infoB.receipt.status -in @('sent','accepted','checking','unknown','running','completed','dispatching')) `
    "A=$($infoA | ConvertTo-Json -Compress) B=$($infoB | ConvertTo-Json -Compress) rows=$($chatUserRows.Count)"

# --- same UUID different intent is a conflict ------------------------------
$intentId = [guid]::NewGuid().ToString()
$hashOne = Get-OrchChatSendPayloadHash -Name 'intent-chat' -Text 'first intent' -Route 'auto' -ProfileId '' -WorkerAuto $false
$hashTwo = Get-OrchChatSendPayloadHash -Name 'intent-chat' -Text 'changed intent' -Route 'auto' -ProfileId '' -WorkerAuto $false
$firstIntent = Begin-OrchChatSendNonce -Root $root -ClientSendId $intentId -PayloadHash $hashOne -Name 'intent-chat' -ServerMessageId (New-OrchThreadId)
$conflict = $false; $conflictStatus = 0; $conflictCode = ''
try { $null = Begin-OrchChatSendNonce -Root $root -ClientSendId $intentId -PayloadHash $hashTwo -Name 'intent-chat' }
catch { $conflict = $true; $conflictStatus = [int]$_.Exception.Data['OrchHttpStatus']; $conflictCode = [string]$_.Exception.Data['OrchErrorCode'] }
$newIntentId = [guid]::NewGuid().ToString()
$newIntent = Begin-OrchChatSendNonce -Root $root -ClientSendId $newIntentId -PayloadHash $hashTwo -Name 'intent-chat' -ServerMessageId (New-OrchThreadId)
Check 'same UUID with changed text is a tagged 409; a new UUID is distinct intent' `
    ($firstIntent.Execute -and $conflict -and $conflictStatus -eq 409 -and $conflictCode -eq 'clientSendId_conflict' -and $newIntent.Execute) `
    "first=$($firstIntent.Execute) conflict=$conflict status=$conflictStatus code=$conflictCode new=$($newIntent.Execute)"

# --- simultaneous duplicate retry, same nonce -------------------------------
$parent = New-TestParent
$sameJob = New-FailedJob -Name 'retry-same' -Parent $parent
$eligibility = Get-OrchChatRetryEligibility -Root $root -Name $sameJob.name -MessageId $sameJob.jobId
Check 'the retry fixture is a verified failed worker leaf' ([bool]$eligibility.eligible) ([string]$eligibility.reason)
$retryController = Join-Path $fixtures 'ReliabilityRetryController.ps1'
$retryCounter = Join-Path $root 'retry-same-counter.txt'
$retryBarrier = Join-Path $root 'retry-same-barrier'
$sameAttempt = [guid]::NewGuid().ToString()
$sameBody = Join-Path $root 'retry-same-body.json'
Write-Json $sameBody ([ordered]@{ action='retry'; kind='chat-job'; name=$sameJob.name; messageId=$sameJob.jobId; clientSendId=$sameAttempt })
$sameA = Join-Path $root 'retry-same-a.json'; $sameB = Join-Path $root 'retry-same-b.json'
$retryArgs = @('-StateRoot',$root,'-BodyPath',$sameBody,'-CounterPath',$retryCounter,'-BarrierDir',$retryBarrier)
$hA = Start-FixtureProcess -Script $retryController -Arguments (@($retryArgs) + @('-ResultPath',$sameA,'-Role','a'))
$hB = Start-FixtureProcess -Script $retryController -Arguments (@($retryArgs) + @('-ResultPath',$sameB,'-Role','b'))
$rA = Wait-FixtureProcess $hA; $rB = Wait-FixtureProcess $hB
$iA = Read-Json $sameA; $iB = Read-Json $sameB
$sameRows = @(Read-OrchThreadMessages -Root $root -Name $sameJob.name | Where-Object { [string]$_.retryOf -eq $sameJob.jobId })
Check 'two simultaneous same-nonce retry requests launch the provider exactly once' `
    ($rA.exit -eq 0 -and $rB.exit -eq 0 -and (Get-ReliabilityCounter $retryCounter) -eq 1) `
    "exitA=$($rA.exit) exitB=$($rB.exit) count=$(Get-ReliabilityCounter $retryCounter)"
Check 'both simultaneous retry callers share one stable retry job id and one retry row' `
    ($null -ne $iA -and $null -ne $iB -and [string]$iA.reply.id -eq [string]$iB.reply.id -and
     $sameRows.Count -eq 1 -and [string]$sameRows[0].id -eq [string]$iA.reply.id -and
     [string]$iA.reply.status -in @('queued','accepted','checking','running','completed') -and
     [string]$iB.reply.status -in @('queued','accepted','checking','running','completed')) `
    "A=$($iA | ConvertTo-Json -Compress) B=$($iB | ConvertTo-Json -Compress) rows=$($sameRows.Count)"

# --- simultaneous retry with two different nonces ---------------------------
$diffJob = New-FailedJob -Name 'retry-diff' -Parent $parent
$diffCounter = Join-Path $root 'retry-diff-counter.txt'
$diffBarrier = Join-Path $root 'retry-diff-barrier'
$diffBodyA = Join-Path $root 'retry-diff-a-body.json'
$diffBodyB = Join-Path $root 'retry-diff-b-body.json'
Write-Json $diffBodyA ([ordered]@{ action='retry'; kind='chat-job'; name=$diffJob.name; messageId=$diffJob.jobId; clientSendId=[guid]::NewGuid().ToString() })
Write-Json $diffBodyB ([ordered]@{ action='retry'; kind='chat-job'; name=$diffJob.name; messageId=$diffJob.jobId; clientSendId=[guid]::NewGuid().ToString() })
$diffA = Join-Path $root 'retry-diff-a.json'; $diffB = Join-Path $root 'retry-diff-b.json'
$dA = Start-FixtureProcess -Script $retryController -Arguments @('-StateRoot',$root,'-BodyPath',$diffBodyA,'-CounterPath',$diffCounter,'-BarrierDir',$diffBarrier,'-ResultPath',$diffA,'-Role','a')
$dB = Start-FixtureProcess -Script $retryController -Arguments @('-StateRoot',$root,'-BodyPath',$diffBodyB,'-CounterPath',$diffCounter,'-BarrierDir',$diffBarrier,'-ResultPath',$diffB,'-Role','b')
$dRA = Wait-FixtureProcess $dA; $dRB = Wait-FixtureProcess $dB
$dIA = Read-Json $diffA; $dIB = Read-Json $diffB
$diffRows = @(Read-OrchThreadMessages -Root $root -Name $diffJob.name | Where-Object { [string]$_.retryOf -eq $diffJob.jobId })
$statuses = @([string]$dIA.reply.status, [string]$dIB.reply.status)
Check 'two different retry nonces for one failed leaf still launch the provider once' `
    ($dRA.exit -eq 0 -and $dRB.exit -eq 0 -and (Get-ReliabilityCounter $diffCounter) -eq 1 -and $diffRows.Count -eq 1) `
    "exitA=$($dRA.exit) exitB=$($dRB.exit) count=$(Get-ReliabilityCounter $diffCounter) rows=$($diffRows.Count)"
Check 'the losing different-nonce retry is refused by existing retry lineage' `
    ($statuses -contains 'refused' -and @($statuses | Where-Object { $_ -in @('queued','accepted') }).Count -eq 1) `
    "statuses=$($statuses -join ',')"

Write-Host "reliability concurrency: passes=$($script:passes) failures=$($script:failures). Evidence: $root"
if ($script:failures -gt 0) { exit 1 }
