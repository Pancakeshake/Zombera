$ErrorActionPreference = 'Stop'
$guard = Join-Path $PSScriptRoot 'TestLabGuard.ps1'
. $guard
Assert-OrchLabSuite $PSScriptRoot
$lab = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
if (-not [IO.Path]::GetFullPath($PSScriptRoot).StartsWith([IO.Path]::GetFullPath($lab),[StringComparison]::OrdinalIgnoreCase)) { throw 'test lab guard failed' }
$root = Join-Path $lab ('test-state\thread-actions-' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($root)
. (Join-Path $PSScriptRoot '..\OrchStoreWrite.ps1')
$script:atomicWriteCore = (Get-Command Write-OrchTextAtomic).ScriptBlock
$script:fakeMarker = 'TEST_FAKE_ACTION_SEAMS'
function Write-OrchTextAtomic { param([string]$Path,[string]$Text) if ($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS' -or -not [IO.Path]::GetFullPath($Path).StartsWith([IO.Path]::GetFullPath($root)+'\',[StringComparison]::OrdinalIgnoreCase)) { throw 'fake atomic seam refused path' }; & $script:atomicWriteCore -Path $Path -Text $Text }
function New-OrchThreadUtc { [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ') }
$script:messages = @{}
$script:effects = New-Object System.Collections.Generic.List[string]
$script:workerCalls = New-Object System.Collections.Generic.List[object]
$script:lines = @{}
$script:throwLine = ''
$script:injectionFired = $false
$script:throwWorker = ''
$script:returnFailedText = ''
$script:holdWorker = $false
$script:providerTripwireHits = 0
function Get-OrchMode { param($Root) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake mode seam missing'}; return [string]$script:mode }
$script:mode = 'deepseek'
function Read-OrchProfileConfig { param($Root) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake profile seam missing'}; return [pscustomobject]@{workerAuto=$true;workers=@('local')} }
function New-OrchThreadId { return ('unstable-' + [guid]::NewGuid().ToString('N')) }
function Add-OrchThreadMessage { param($Root,$Name,$From,$Route,$Text,$RunDir,$SessionId,$Status,$SourceId,$Extra) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake message seam missing'}; if ($script:messages.ContainsKey($SourceId)) { return [pscustomobject]@{Added=$false;Message=$script:messages[$SourceId]} }; $m=[pscustomobject]@{id=('m'+($script:messages.Count+1));sourceId=$SourceId;from=$From;text=$Text}; $script:messages[$SourceId]=$m; return [pscustomobject]@{Added=$true;Message=$m} }
function Read-OrchStore { param($Root) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake store seam missing'}; return [pscustomobject]@{Events=@()} }
function Read-OrchThreadMessages { param($Root,$Name) return @($script:messages.Values) }
function Read-OrchThreadMessagesTail { param($Root,$Name,$Last,$MaxBytes) return @($script:messages.Values | Where-Object { $_.from -eq 'user' }) }
function Read-OrchChatSendNonce { param($Root,$ClientSendId) if($ClientSendId -eq 'client-send'){return [pscustomobject]@{name='grandplan';messageId='user-before-actions';clientSendId='client-send'}}; return $null }
function Add-OrchThreadSystem { param($Root,$Name,$Text,$SourceId,$Extra) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake system seam missing'}; if ($script:throwLine -eq $SourceId) { $script:throwLine=''; $script:injectionFired=$true; throw 'INJECTED_LINE_INTERRUPTION' }; if ($script:lines.ContainsKey($SourceId)) { return [pscustomobject]@{Added=$false} }; $script:lines[$SourceId]=$Text; return [pscustomobject]@{Added=$true} }
function Get-OrchThreadReplyFromText { param([string]$Text) return 'reply' }
function Start-OrchThreadWorkerTurn { param($Root,$Name,$Text,$MessageId,$WorkerId,$WorkerAuto,$Workers,$RequestedProfile,$RoutingReason,$ParentMessageId,$ParentClientSendId,$Attachments=@()) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake worker seam missing'}; $script:workerCalls.Add([pscustomobject]@{text=$Text;messageId=$MessageId;parentMessageId=$ParentMessageId;parentClientSendId=$ParentClientSendId;attachments=@($Attachments).Count}); if ($script:holdWorker) { Start-Sleep -Milliseconds 250 }; if ($script:throwWorker -eq $Text) { $script:throwWorker=''; $script:effects.Add($Text); throw 'INJECTED_DISPATCH_INTERRUPTION' }; $script:effects.Add($Text); if($script:returnFailedText -eq $Text){$script:returnFailedText=''; return [pscustomobject]@{status='failed';note='fake provider failed after start'}}; return [pscustomobject]@{status='sent';id=$MessageId} }
function Invoke-OrchManagerAction { param($Root,$Action,$Shadow) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake manager seam missing'}; return [pscustomobject]@{Kind=[string]$Action.action;Status='ok';Reason='';Detail=''} }
function Start-Process { $script:providerTripwireHits++; throw 'PROVIDER_LAUNCH_TRIPWIRE' }
function Invoke-OrchThreadCodex { $script:providerTripwireHits++; throw 'PROVIDER_LAUNCH_TRIPWIRE' }
function Invoke-OrchThreadDeepSeek { $script:providerTripwireHits++; throw 'PROVIDER_LAUNCH_TRIPWIRE' }
function Invoke-OrchOllamaChat { $script:providerTripwireHits++; throw 'PROVIDER_LAUNCH_TRIPWIRE' }
function Send-OrchThreadToClaude { $script:providerTripwireHits++; throw 'PROVIDER_LAUNCH_TRIPWIRE' }
. (Join-Path $PSScriptRoot '..\OrchThreadActionLedger.ps1')
. (Join-Path $PSScriptRoot '..\OrchThreadActions.ps1')
. (Join-Path $PSScriptRoot '..\OrchThreadGrandPlanReply.ps1')
$script:actionCore = (Get-Command Invoke-OrchThreadActions).ScriptBlock
function Assert-TestActionSeams {
    foreach($name in @('Start-OrchThreadWorkerTurn','Invoke-OrchManagerAction','Write-OrchTextAtomic','Add-OrchThreadMessage','Read-OrchStore','Read-OrchProfileConfig','Add-OrchThreadSystem')) {
        $command=Get-Command $name -ErrorAction Stop
        if($command.ScriptBlock.ToString().IndexOf('TEST_FAKE_ACTION_SEAMS',[StringComparison]::Ordinal) -lt 0) { throw ('test seam replaced: ' + $name) }
    }
    if((Get-Command Invoke-OrchThreadCodex).ScriptBlock.ToString() -notmatch 'PROVIDER_LAUNCH_TRIPWIRE' -or
       (Get-Command Invoke-OrchThreadDeepSeek).ScriptBlock.ToString() -notmatch 'PROVIDER_LAUNCH_TRIPWIRE' -or
       (Get-Command Invoke-OrchOllamaChat).ScriptBlock.ToString() -notmatch 'PROVIDER_LAUNCH_TRIPWIRE' -or
       (Get-Command Send-OrchThreadToClaude).ScriptBlock.ToString() -notmatch 'PROVIDER_LAUNCH_TRIPWIRE' -or
       (Get-Command Start-Process).ScriptBlock.ToString() -notmatch 'PROVIDER_LAUNCH_TRIPWIRE') { throw 'provider tripwire replaced' }
}
function Invoke-OrchThreadActions {
    param([string] $Root, $Actions, [string] $SourceId = '', [string] $ParentMessageId = '',
        [string] $ParentClientSendId = '', [switch] $LegacyReply)
    Assert-TestActionSeams
    & $script:actionCore -Root $Root -Actions $Actions -SourceId $SourceId -ParentMessageId $ParentMessageId `
        -ParentClientSendId $ParentClientSendId -LegacyReply:$LegacyReply
}
$pass=0
function Check([string]$Name,[bool]$Ok) { if (-not $Ok) { throw ('FAIL: ' + $Name) }; $script:pass++; Write-Output ('PASS: ' + $Name) }
function New-Actions { @([pscustomobject]@{action='thread-send';name='worker-a';text='ONE'},[pscustomobject]@{action='thread-send';name='worker-b';text='TWO'}) }
function Invoke-Reply([string]$Key,[string]$Text='REPLY: reply') { Invoke-OrchThreadGrandPlanReply -Root $root -Text $Text -RunDir $Key -MessageId ('user-' + $Key) }
$actions=New-Actions
# Interruption after worker side effect and before its visible result line.
$script:throwWorker='ONE'
Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId 'repro' | Out-Null
$ledger=Read-OrchThreadActionLedger -Root $root -SourceId 'repro' -Actions $actions
Check 'ambiguous dispatch is uncertain and blocks later action' ($script:effects.Count -eq 1 -and [string]$ledger.Ledger.actions[0].state -eq 'uncertain' -and [string]$ledger.Ledger.actions[1].state -eq 'pending' -and $script:lines.ContainsKey('repro:recovery'))
Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId 'repro' | Out-Null
Check 'uncertain action is not automatically retried' ($script:effects.Count -eq 1)
# Completed first result repairs a missing line and resumes second action.
$script:throwLine='repair:action:1'
try { Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId 'repair' -ParentMessageId 'user-message' -ParentClientSendId 'client-send' | Out-Null } catch { if ($_.Exception.Message -ne 'INJECTED_LINE_INTERRUPTION') { throw } }
Check 'visible result interruption fired through real formatter' $script:injectionFired
$script:injectionFired=$false
$repairLedgerBeforeReplay=Read-OrchThreadActionLedger -Root $root -SourceId 'repair' -Actions $actions
Check 'completion is durable before visible result write' ($script:effects.Count -eq 2 -and [string]$repairLedgerBeforeReplay.Ledger.actions[0].state -eq 'completed' -and [string]$repairLedgerBeforeReplay.Ledger.actions[1].state -eq 'pending' -and -not $script:lines.ContainsKey('repair:action:1'))
$repairResume=Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId 'repair' -ParentMessageId 'user-message' -ParentClientSendId 'client-send'
Check 'missing completed line repairs once; pending second resumes' ($script:effects.Count -eq 3 -and $script:lines.ContainsKey('repair:action:1') -and $script:effects[2] -eq 'TWO' -and $repairResume.repairedLines -eq 1)
$beforeVisibleCount=$script:lines.Count
$repairReplay=Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId 'repair' -ParentMessageId 'user-message' -ParentClientSendId 'client-send'
Check 'normal duplicate execution is zero and adds no visible line' ($script:effects.Count -eq 3 -and $repairReplay.repairedLines -eq 0 -and $script:lines.Count -eq $beforeVisibleCount)
$repairLedger=Read-OrchThreadActionLedger -Root $root -SourceId 'repair' -Actions $actions
$repairWorkerIds=@($repairLedger.Ledger.actions | ForEach-Object { [string]$_.workerMessageId })
$repairCalls=@($script:workerCalls | Where-Object { [string]$_.messageId -in $repairWorkerIds })
Check 'worker IDs are stable per action and user lineage is preserved' ($repairCalls.Count -eq 2 -and $repairCalls[0].messageId -eq [string]$repairLedger.Ledger.actions[0].workerMessageId -and $repairCalls[1].messageId -eq [string]$repairLedger.Ledger.actions[1].workerMessageId -and $repairCalls[0].messageId -ne $repairCalls[1].messageId -and $repairCalls[0].parentMessageId -eq 'user-message' -and $repairCalls[0].parentClientSendId -eq 'client-send' -and $repairCalls[1].parentMessageId -eq 'user-message' -and $repairCalls[1].parentClientSendId -eq 'client-send')
# Payload mutation and malformed ledger fail closed.
try { Invoke-OrchThreadActions -Root $root -Actions @([pscustomobject]@{action='thread-send';name='worker-a';text='MUTATED'}) -SourceId 'repair' | Out-Null; throw 'payload mutation accepted' } catch { if ($_.Exception.Message -eq 'payload mutation accepted') { throw } }
Check 'payload mutation is refused without another side effect' ($script:effects.Count -eq 3)
$bad='malformed'; $badPrep=Read-OrchThreadActionLedger -Root $root -SourceId $bad -Actions $actions; [IO.File]::WriteAllText($badPrep.Path,'{broken')
try { Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId $bad | Out-Null; throw 'malformed ledger accepted' } catch { if ($_.Exception.Message -eq 'malformed ledger accepted') { throw } }
Check 'malformed ledger fails closed' ($script:effects.Count -eq 3)
# Legacy reply without a ledger is recorded as unknown and never replayed.
$legacyText='REPLY: reply' + "`n" + '{"actions":[{"action":"thread-send","name":"worker-a","text":"ONE"},{"action":"thread-send","name":"worker-b","text":"TWO"}]}'
$script:messages['run:legacy']= [pscustomobject]@{id='old-user';sourceId='run:legacy';from='deepseek';text='reply'}
$legacyFirst=Invoke-OrchThreadGrandPlanReply -Root $root -Text $legacyText -RunDir 'legacy' -MessageId 'user-legacy'
$legacyReplay=Invoke-OrchThreadGrandPlanReply -Root $root -Text $legacyText -RunDir 'legacy' -MessageId 'user-legacy'
Check 'legacy unknown recovery is surfaced once and never rerun' ($script:effects.Count -eq 3 -and $script:lines.ContainsKey('gp:legacy:action:1') -and $legacyFirst.recovered -eq 1 -and $legacyReplay.recovered -eq 0)
$script:messages['run:legacy-complete']=[pscustomobject]@{id='old-complete';sourceId='run:legacy-complete';from='deepseek';text='reply'}
$script:messages['gp:legacy-complete:action:1']=[pscustomobject]@{id='old-line-1';sourceId='gp:legacy-complete:action:1';from='system';text='action 1'}
$script:messages['gp:legacy-complete:action:2']=[pscustomobject]@{id='old-line-2';sourceId='gp:legacy-complete:action:2';from='system';text='action 2'}
Invoke-OrchThreadGrandPlanReply -Root $root -Text $legacyText -RunDir 'legacy-complete' -MessageId 'user-legacy-complete' | Out-Null
Check 'legacy action result lines prevent replay and false recovery warning' ($script:effects.Count -eq 3 -and -not $script:lines.ContainsKey('gp:legacy-complete:recovery'))
# Crash after new reply append but before action engine: prepared pending ledger safely resumes.
$script:messages['user:before-actions']=[pscustomobject]@{id='user-before-actions';sourceId='user:before-actions';from='user';clientSendId='client-send';text='request'}
$beforeActionCallCount=$script:workerCalls.Count
$realInvoke=(Get-Command Invoke-OrchThreadActions).ScriptBlock
function Invoke-OrchThreadActions { param($Root,$Actions,$SourceId,$ParentMessageId,$ParentClientSendId,$LegacyReply) throw 'INJECTED_BEFORE_ACTIONS' }
try { Invoke-Reply 'before-actions' $legacyText | Out-Null } catch { if ($_.Exception.Message -ne 'INJECTED_BEFORE_ACTIONS') { throw } }
Set-Item Function:Invoke-OrchThreadActions $realInvoke
Invoke-Reply 'before-actions' $legacyText | Out-Null
Check 'reply-before-actions interruption resumes pending ledger' ($script:effects.Count -eq 5)
$recoveredReplyCalls=@($script:workerCalls | Select-Object -Skip $beforeActionCallCount)
Check 'reply path validates and preserves parent nonce lineage' ($recoveredReplyCalls.Count -eq 2 -and $recoveredReplyCalls[0].parentMessageId -eq 'user-before-actions' -and $recoveredReplyCalls[0].parentClientSendId -eq 'client-send' -and $recoveredReplyCalls[1].parentMessageId -eq 'user-before-actions' -and $recoveredReplyCalls[1].parentClientSendId -eq 'client-send')
# Existing reply without a ledger creates unknown entries before any execution.
$script:messages['run:old']= [pscustomobject]@{id='old';sourceId='run:old';from='deepseek';text='reply'}
Invoke-Reply 'old' $legacyText | Out-Null
Check 'old reply missing ledger remains unknown' ($script:effects.Count -eq 5)
$script:mode='claude'
Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId 'claude' | Out-Null
$script:mode='shadow'
Invoke-OrchThreadActions -Root $root -Actions $actions -SourceId 'shadow' | Out-Null
Check 'claude and shadow modes preserve no-worker behavior' ($script:effects.Count -eq 5)
$script:mode='deepseek'
$over=@(1..6 | ForEach-Object { [pscustomobject]@{action='thread-send';name='worker-a';text=('CAP'+$_)} })
Invoke-OrchThreadActions -Root $root -Actions $over -SourceId 'cap' | Out-Null
Check 'five-action cap remains' ($script:effects.Count -eq 10)
if($script:providerTripwireHits -ne 0){throw 'provider tripwire fired in fake action checks'}
$script:returnFailedText='FAILED'
$failedAction=@([pscustomobject]@{action='thread-send';name='worker-a';text='FAILED'})
Invoke-OrchThreadActions -Root $root -Actions $failedAction -SourceId 'returned-failure' | Out-Null
$failedLedger=Read-OrchThreadActionLedger -Root $root -SourceId 'returned-failure' -Actions $failedAction
Invoke-OrchThreadActions -Root $root -Actions $failedAction -SourceId 'returned-failure' | Out-Null
Check 'failed launch result is uncertain and never retried' ($script:effects.Count -eq 11 -and [string]$failedLedger.Ledger.actions[0].state -eq 'uncertain')
if($script:providerTripwireHits -ne 0){throw 'provider tripwire fired in fake action checks'}
$concurrentRoot=Join-Path $root 'concurrent'; $null=[IO.Directory]::CreateDirectory($concurrentRoot)
$orchDir=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$child=Join-Path $concurrentRoot 'claim.ps1'
@'
param([string]$state,[string]$orch)
$ErrorActionPreference='Stop'
. (Join-Path $orch 'tests\TestLabGuard.ps1')
Assert-OrchLabSuite $state
. (Join-Path $orch 'OrchStoreWrite.ps1')
$script:atomicWriteCore=(Get-Command Write-OrchTextAtomic).ScriptBlock
$script:fakeMarker='TEST_FAKE_ACTION_SEAMS'
function Write-OrchTextAtomic { param([string]$Path,[string]$Text) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS' -or -not [IO.Path]::GetFullPath($Path).StartsWith([IO.Path]::GetFullPath($state)+'\',[StringComparison]::OrdinalIgnoreCase)){throw 'fake atomic seam refused path'}; & $script:atomicWriteCore -Path $Path -Text $Text }
function New-OrchThreadUtc { [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ') }
function Get-OrchMode { if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake mode seam missing'}; 'deepseek' }
function Read-OrchProfileConfig { if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake profile seam missing'}; [pscustomobject]@{workerAuto=$true;workers=@('local')} }
function Read-OrchStore { if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake store seam missing'}; [pscustomobject]@{Events=@()} }
function Add-OrchThreadMessage { param($Root,$Name,$From,$Route,$Text,$RunDir,$SessionId,$Status,$Ref,$SourceId,$Id,$Extra,$DedupeLast) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake message seam missing'}; [pscustomobject]@{Added=$true;Message=[pscustomobject]@{id=$Id;sourceId=$SourceId}} }
function Add-OrchThreadSystem { param($Root,$Name,$Text,$SourceId,$Extra) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake system seam missing'}; $dir=Join-Path $Root 'fake-visible-lines'; $null=[IO.Directory]::CreateDirectory($dir); $path=Join-Path $dir ((Get-OrchActionSha256 $SourceId)+'.txt'); try { $stream=[IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None); try { $bytes=[Text.Encoding]::UTF8.GetBytes($Text); $stream.Write($bytes,0,$bytes.Length) } finally { $stream.Dispose() }; return [pscustomobject]@{Added=$true} } catch [IO.IOException] { if([IO.File]::Exists($path)){return [pscustomobject]@{Added=$false}}; throw } }
function Add-OrchThreadActionResultLine { param($Root,$Result,$SourceId) Add-OrchThreadSystem $Root grandplan $Result.Status $SourceId $null }
function Start-OrchThreadWorkerTurn { param($Root,$Name,$Text,$MessageId,$WorkerId,$WorkerAuto,$Workers,$RequestedProfile,$RoutingReason,$ParentMessageId,$ParentClientSendId,$Attachments=@()); if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake worker seam missing'}; Start-Sleep -Milliseconds 350; [IO.File]::AppendAllText((Join-Path $Root 'effects.log'),$Text+"`n"); [pscustomobject]@{status='sent'} }
function Invoke-OrchManagerAction { param($Root,$Action,$Shadow) if($script:fakeMarker -cne 'TEST_FAKE_ACTION_SEAMS'){throw 'fake manager seam missing'}; [pscustomobject]@{Kind=[string]$Action.action;Status='ok';Reason='';Detail='fake'} }
function Invoke-TestProviderTripwire { param([string]$Name) [IO.File]::AppendAllText((Join-Path $state 'provider-tripwire-hit.txt'),$Name+"`n"); throw 'PROVIDER_LAUNCH_TRIPWIRE' }
function Start-Process { Invoke-TestProviderTripwire 'Start-Process' }
function Invoke-OrchThreadCodex { Invoke-TestProviderTripwire 'Codex' }
function Invoke-OrchThreadDeepSeek { Invoke-TestProviderTripwire 'DeepSeek' }
function Invoke-OrchOllamaChat { Invoke-TestProviderTripwire 'Ollama' }
function Send-OrchThreadToClaude { Invoke-TestProviderTripwire 'Claude' }
. (Join-Path $orch 'OrchThreadActionLedger.ps1')
. (Join-Path $orch 'OrchThreadActions.ps1')
foreach($name in @('Start-OrchThreadWorkerTurn','Invoke-OrchManagerAction','Write-OrchTextAtomic','Add-OrchThreadMessage','Read-OrchStore','Read-OrchProfileConfig','Add-OrchThreadSystem')){if((Get-Command $name).ScriptBlock.ToString().IndexOf('TEST_FAKE_ACTION_SEAMS',[StringComparison]::Ordinal)-lt 0){throw('test seam replaced: '+$name)}}
if((Get-Command Invoke-TestProviderTripwire).ScriptBlock.ToString()-notmatch 'PROVIDER_LAUNCH_TRIPWIRE' -or
   (Get-Command Invoke-OrchThreadCodex).ScriptBlock.ToString()-notmatch 'Invoke-TestProviderTripwire' -or
   (Get-Command Invoke-OrchThreadDeepSeek).ScriptBlock.ToString()-notmatch 'Invoke-TestProviderTripwire' -or
   (Get-Command Invoke-OrchOllamaChat).ScriptBlock.ToString()-notmatch 'Invoke-TestProviderTripwire' -or
   (Get-Command Send-OrchThreadToClaude).ScriptBlock.ToString()-notmatch 'Invoke-TestProviderTripwire' -or
   (Get-Command Start-Process).ScriptBlock.ToString()-notmatch 'Invoke-TestProviderTripwire'){throw 'provider tripwire replaced'}
try { Invoke-OrchThreadActions -Root $state -Actions @([pscustomobject]@{action='thread-send';name='worker';text='ONCE'}) -SourceId 'concurrent' | Out-Null }
catch { if($_.Exception.Message -ne 'action ledger is busy'){throw}; [IO.File]::WriteAllText((Join-Path $state 'busy.txt'),'1') }
[IO.File]::WriteAllText((Join-Path $state 'provider-tripwire-count.txt'),'0')
[IO.File]::WriteAllText((Join-Path $state ('child-complete-'+$PID+'.txt')),'completed')
'@ | Set-Content -LiteralPath $child -Encoding UTF8
$stdout=Join-Path $concurrentRoot 'child.out'; $stderr=Join-Path $concurrentRoot 'child.err'
$exe=Join-Path $PSHOME 'powershell.exe'
$args1='-NoProfile -ExecutionPolicy Bypass -File ' + $child + ' ' + $concurrentRoot + ' ' + $orchDir
$p1=Microsoft.PowerShell.Management\Start-Process -FilePath $exe -ArgumentList $args1 -PassThru -WindowStyle Hidden -RedirectStandardOutput $stdout -RedirectStandardError $stderr
$p2=Microsoft.PowerShell.Management\Start-Process -FilePath $exe -ArgumentList $args1 -PassThru -WindowStyle Hidden -RedirectStandardOutput ($stdout+'.2') -RedirectStandardError ($stderr+'.2')
$p1Done=$p1.WaitForExit(20000); $p2Done=$p2.WaitForExit(20000)
if(-not $p1Done -or -not $p2Done){throw ('fake claim wait timed out; pid1='+$p1.Id+' alive1='+(-not $p1Done)+' pid2='+$p2.Id+' alive2='+(-not $p2Done)+'; children left to natural bounded exit')}
$child1Complete = [IO.File]::Exists((Join-Path $concurrentRoot ('child-complete-'+$p1.Id+'.txt')))
$child2Complete = [IO.File]::Exists((Join-Path $concurrentRoot ('child-complete-'+$p2.Id+'.txt')))
$childExit = "pid1=$($p1.Id) complete1=$child1Complete pid2=$($p2.Id) complete2=$child2Complete"
[IO.File]::WriteAllText((Join-Path $concurrentRoot 'child-exits.txt'),$childExit+"`nstdout1="+(Get-Content $stdout -Raw)+"`nstdout2="+(Get-Content ($stdout+'.2') -Raw)+"`nstderr1="+(Get-Content $stderr -Raw)+"`nstderr2="+(Get-Content ($stderr+'.2') -Raw))
if (-not [IO.File]::Exists((Join-Path $concurrentRoot ('child-complete-'+$p1.Id+'.txt'))) -or -not [IO.File]::Exists((Join-Path $concurrentRoot ('child-complete-'+$p2.Id+'.txt')))) { throw ($childExit + "`n" + (Get-Content $stderr -Raw) + (Get-Content ($stderr+'.2') -Raw) + (Get-Content $stdout -Raw) + (Get-Content ($stdout+'.2') -Raw)) }
$replayOut=Join-Path $concurrentRoot 'replay.out'; $replayErr=Join-Path $concurrentRoot 'replay.err'
$p3=Microsoft.PowerShell.Management\Start-Process -FilePath $exe -ArgumentList $args1 -PassThru -WindowStyle Hidden -RedirectStandardOutput $replayOut -RedirectStandardError $replayErr
if(-not $p3.WaitForExit(20000)){throw ('fake replay timed out; pid='+$p3.Id+'; child left to natural bounded exit')}
if(-not [IO.File]::Exists((Join-Path $concurrentRoot ('child-complete-'+$p3.Id+'.txt')))){throw ("replay pid=$($p3.Id) did not reach completion marker`n"+(Get-Content $replayErr -Raw)+(Get-Content $replayOut -Raw))}
$concurrentEffects=@([IO.File]::ReadAllLines((Join-Path $concurrentRoot 'effects.log')))
Check 'concurrent claims serialize; busy is surfaced and replay adds no dispatch' ($concurrentEffects.Count -eq 1 -and $concurrentEffects[0] -eq 'ONCE' -and (Get-Content (Join-Path $concurrentRoot 'provider-tripwire-count.txt') -Raw) -eq '0' -and -not [IO.File]::Exists((Join-Path $concurrentRoot 'provider-tripwire-hit.txt')) -and @((Get-ChildItem $concurrentRoot -Filter 'busy.txt')).Count -le 1)
Write-Output ("PASS total=" + $pass + ' fake state=' + $root)
