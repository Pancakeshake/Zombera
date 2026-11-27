# Test-WorkerAutoActionReason.ps1 - actual ledger repair preserves the computed Auto Why.
[CmdletBinding()]
param([string] $LabRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($LabRoot)) { $LabRoot = $repo }
$state = Join-Path $repo ('test-state\worker-auto-why-' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory($state)
. (Join-Path $repo 'scripts\orch\OrchStoreWrite.ps1')
$script:atomicCore = (Get-Command Write-OrchTextAtomic).ScriptBlock
$script:fakeMarker = 'AUTO_WHY_LEDGER_FIXTURE'
$script:dispatches = New-Object System.Collections.Generic.List[object]
$script:visible = @{}
$script:interruptSource = 'why-repair:action:1'
$script:interrupted = $false
$script:providerTrips = 0
function Write-OrchTextAtomic {
    param([string] $Path, [string] $Text)
    $full = [IO.Path]::GetFullPath($Path)
    if ($script:fakeMarker -cne 'AUTO_WHY_LEDGER_FIXTURE' -or -not $full.StartsWith([IO.Path]::GetFullPath($state) + '\',[StringComparison]::OrdinalIgnoreCase)) { throw 'fixture write escaped its state root' }
    & $script:atomicCore -Path $Path -Text $Text
}
function New-OrchThreadUtc { [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ') }
function Get-OrchMode { param($Root) if($script:fakeMarker -cne 'AUTO_WHY_LEDGER_FIXTURE'){throw 'fixture mode seam lost'}; 'deepseek' }
function Read-OrchProfileConfig { param($Root) if($script:fakeMarker -cne 'AUTO_WHY_LEDGER_FIXTURE'){throw 'fixture config seam lost'}; [pscustomobject]@{workerAuto=$true;workers=@('deepseek')} }
function Read-OrchStore { param($Root) [pscustomobject]@{Events=@()} }
function Add-OrchThreadMessage { param($Root,$Name,$From,$Route,$Text,$RunDir,$SessionId,$Status,$SourceId,$Extra) return [pscustomobject]@{Added=$true;Message=[pscustomobject]@{text=$Text;sourceId=$SourceId}} }
function Add-OrchThreadSystem {
    param([string] $Root,[string] $Name,[string] $Text,[string] $SourceId,$Extra)
    if ($script:fakeMarker -cne 'AUTO_WHY_LEDGER_FIXTURE') { throw 'fixture system seam lost' }
    if ($SourceId -eq $script:interruptSource -and -not $script:interrupted) { $script:interrupted=$true; throw 'INJECTED_COMPLETED_LINE_GAP' }
    if ($script:visible.ContainsKey($SourceId)) { return [pscustomobject]@{Added=$false} }
    $script:visible[$SourceId]=$Text
    return [pscustomobject]@{Added=$true}
}
function Start-OrchThreadWorkerTurn {
    param($Root,$Name,$Text,$MessageId,$WorkerId,$WorkerAuto,$Workers,$RequestedProfile,$RoutingReason,$ParentMessageId,$ParentClientSendId,$Attachments=@())
    if ($script:fakeMarker -cne 'AUTO_WHY_LEDGER_FIXTURE') { throw 'fixture dispatch seam lost' }
    $script:dispatches.Add([pscustomobject]@{name=$Name;text=$Text;messageId=$MessageId})
    return [pscustomobject]@{ok=$true;id=$MessageId;status='sent';worker='deepseek';reason='auto: deepseek; measured benchmark favored this worker'}
}
function Invoke-OrchManagerAction { param($Root,$Action,$Shadow) [pscustomobject]@{Kind=$Action.action;Status='ok';Reason='';Detail=''} }
function Start-Process { $script:providerTrips++; throw 'PROVIDER_TRIPWIRE' }
function Invoke-OrchThreadCodex { $script:providerTrips++; throw 'PROVIDER_TRIPWIRE' }
function Invoke-OrchThreadDeepSeek { $script:providerTrips++; throw 'PROVIDER_TRIPWIRE' }
function Invoke-OrchOllamaChat { $script:providerTrips++; throw 'PROVIDER_TRIPWIRE' }
. (Join-Path $repo 'scripts\orch\OrchThreadActionLedger.ps1')
. (Join-Path $repo 'scripts\orch\OrchThreadActions.ps1')
$passes=0
function Check([string]$Name,[bool]$Ok) { if(-not $Ok){throw ('FAIL: '+$Name)}; $script:passes++; Write-Output ('PASS: '+$Name) }
$actions=@([pscustomobject]@{action='thread-send';name='worker-child';text='Review this exact implementation request'})
try { Invoke-OrchThreadActions -Root $state -Actions $actions -SourceId 'why-repair' | Out-Null }
catch { if($_.Exception.Message -ne 'INJECTED_COMPLETED_LINE_GAP'){throw} }
$stored=Read-OrchThreadActionLedger -Root $state -SourceId 'why-repair' -Actions $actions
$result=$stored.Ledger.actions[0].result
$base='posted to worker-child status=sent'
Check 'completed ledger stores posted/status and computed Why separately from Detail' ([string]$result.Status -eq 'executed' -and [string]$result.Detail -eq $base -and [string]$result.Reason -like ($base+'; why: auto: deepseek*') -and $stored.Ledger.actions[0].state -eq 'completed')
Check 'the injected gap occurred after completion was durable' ($script:interrupted -and -not $script:visible.ContainsKey('why-repair:action:1') -and $script:dispatches.Count -eq 1)
$repaired=Invoke-OrchThreadActions -Root $state -Actions $actions -SourceId 'why-repair'
$line=[string]$script:visible['why-repair:action:1']
Check 'replay repairs one visible line with the original Why and does not redispatch' ($repaired.repairedLines -eq 1 -and $line -like ('action thread-send: executed '+$base+'; why: auto: deepseek*') -and $script:dispatches.Count -eq 1)
$again=Invoke-OrchThreadActions -Root $state -Actions $actions -SourceId 'why-repair'
Check 'normal replay adds no duplicate line and keeps the frozen result' ($again.repairedLines -eq 0 -and $script:visible.Count -eq 1 -and $script:dispatches.Count -eq 1 -and [string]@($again.actions)[0].Reason -eq [string]$result.Reason)
Check 'the original task text and stable worker message ID are preserved' ([string]$script:dispatches[0].text -ceq 'Review this exact implementation request' -and [string]$script:dispatches[0].messageId -ceq [string]$stored.Ledger.actions[0].workerMessageId)
if($script:providerTrips -ne 0){throw 'provider tripwire fired'}
Write-Output "worker auto action reason: $script:passes passed, 0 failed"
