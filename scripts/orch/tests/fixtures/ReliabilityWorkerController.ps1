# ReliabilityWorkerController.ps1 - a separate-process worker dispatch caller.
# The provider is a fake launcher that only increments a counter file.
# Windows PowerShell 5.1 only.
param(
    [Parameter(Mandatory=$true)][string] $StateRoot,
    [Parameter(Mandatory=$true)][string] $JobId,
    [Parameter(Mandatory=$true)][string] $Text,
    [Parameter(Mandatory=$true)][string] $CounterPath,
    [Parameter(Mandatory=$true)][string] $ResultPath,
    [string] $ThreadName = 'fault-thread',
    [string] $FaultPoint = '',
    [string] $HoldFlag = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReliabilityCommon.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\..')).TrimEnd('\')
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchDispatchJournal.ps1')
Set-ReliabilityFault $FaultPoint
function Get-OrchWorkerAvailability {
    param([string] $Root, [string] $Id, [DateTime] $NowUtc = [DateTime]::UtcNow)
    $provider = if ($Id -eq 'luna') { 'codex' } else { $Id }
    $model = switch ($Id) { 'luna' { 'gpt-6.2-astra' } 'deepseek' { 'deepseek-flash' } 'local' { 'qwen2.5-coder:7b' } default { 'unknown' } }
    return [pscustomobject]@{ available=$true; reason='fixture worker'; provider=$provider; model=$model }
}
function Get-OrchReadState { param([string] $Root) return [pscustomobject]@{ State=[pscustomobject]@{ holds=@() } } }
function Test-OrchHoldSet { param($State, [string] $Name) return (-not [string]::IsNullOrWhiteSpace($HoldFlag) -and [IO.File]::Exists($HoldFlag)) }
function Invoke-OrchThreadDeepSeek {
    param([string] $Root, [string] $Name, [string] $TaskFile, [string] $Lab, [int] $TimeoutSec = 3600,
        [string] $MessageId = '', [string] $SessionId = '')
    $null = Add-ReliabilityCounter -Path $CounterPath
    return [pscustomobject]@{ ok=$true; pid=0; stdoutPath=''; stderrPath=''; startedUtc=(New-OrchThreadUtc); startedLowerBoundUtc=(New-OrchThreadUtc) }
}
function Invoke-OrchThreadCodex {
    param([string] $Root, [string] $Name, [string] $TaskFile, [string] $Lab, [int] $TimeoutSec = 3600,
        [string] $MessageId = '', [string] $SessionId = '', [string] $Model = '', [string] $Effort = '',
        [string] $ProfileId = '', [string] $Role = '', [string] $Address = '', [string[]] $Attachments = @())
    $null = Add-ReliabilityCounter -Path $CounterPath
    return [pscustomobject]@{ ok=$true; pid=0; stdoutPath=''; stderrPath=''; startedUtc=(New-OrchThreadUtc); startedLowerBoundUtc=(New-OrchThreadUtc) }
}
try {
    $sent = Start-OrchThreadWorkerTurn -Root $StateRoot -Name $ThreadName -Text $Text -MessageId $JobId `
        -WorkerId 'deepseek' -WorkerAuto $false -Workers @('deepseek') -RoutingReason 'reliability fixture'
    $journal = Get-OrchDispatchJobStatus -Root $StateRoot -JobId $JobId
    $pendingPath = Join-Path (Get-OrchThreadDir $StateRoot $ThreadName) ('.pending-' + $JobId + '.json')
    $pendingState = ''
    if ([IO.File]::Exists($pendingPath)) {
        try { $pendingState = [string](ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($pendingPath, [Text.Encoding]::UTF8))).state } catch { $pendingState = 'unreadable' }
    }
    Write-ReliabilityJson -Path $ResultPath -Value ([ordered]@{
        status=[string]$sent.status; note=[string]$sent.note; id=[string]$sent.id
        journalState=[string]$journal.state; journalCorrupt=[bool]$journal.corrupt
        pendingState=$pendingState; counter=(Get-ReliabilityCounter $CounterPath)
    })
} catch {
    Write-ReliabilityJson -Path $ResultPath -Value ([ordered]@{
        error=$_.Exception.Message; httpStatus=$_.Exception.Data['OrchHttpStatus']
        journalState=(Get-OrchDispatchJobStatus -Root $StateRoot -JobId $JobId).state
        counter=(Get-ReliabilityCounter $CounterPath)
    })
    exit 1
}
