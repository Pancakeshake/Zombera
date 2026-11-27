# ReliabilityChatSendController.ps1 - a separate-process chat-send nonce caller.
# The Execute callback starts a real fake child process and adds a real user row.
# Windows PowerShell 5.1 only.
param(
    [Parameter(Mandatory=$true)][string] $StateRoot,
    [Parameter(Mandatory=$true)][string] $ClientSendId,
    [Parameter(Mandatory=$true)][string] $Text,
    [Parameter(Mandatory=$true)][string] $Name,
    [Parameter(Mandatory=$true)][string] $BarrierDir,
    [Parameter(Mandatory=$true)][string] $CounterPath,
    [Parameter(Mandatory=$true)][string] $ProviderScript,
    [Parameter(Mandatory=$true)][string] $ResultPath,
    [string] $Role = 'a',
    [string] $FaultPoint = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReliabilityCommon.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\..')).TrimEnd('\')
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchDispatchJournal.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatSendNonces.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatSendRecovery.ps1')
Set-ReliabilityFault $FaultPoint
$null = New-Item -ItemType Directory -Path $BarrierDir -Force
[IO.File]::WriteAllText((Join-Path $BarrierDir ($Role + '.ready')), [string]$PID, (New-Object Text.UTF8Encoding($false)))
$hash = Get-OrchChatSendPayloadHash -Name $Name -Text $Text -Route 'auto' -ProfileId '' -WorkerAuto $false
$marker = Join-Path $BarrierDir ($Role + '.provider.started')
$execute = {
    param($serverId, $nonce, $payloadHash)
    $other = if ($Role -eq 'a') { 'b' } else { 'a' }
    $null = Wait-ReliabilityFile -Path (Join-Path $BarrierDir 'a.ready') -Seconds 10
    $null = Wait-ReliabilityFile -Path (Join-Path $BarrierDir 'b.ready') -Seconds 10
    $psExe = Join-Path $PSHOME 'powershell.exe'
    $argLine = '-NoProfile -ExecutionPolicy Bypass -File "' + $ProviderScript + '" -CounterPath "' + $CounterPath + '" -MarkerPath "' + $marker + '"'
    $p = Start-Process -FilePath $psExe -ArgumentList $argLine -PassThru -WindowStyle Hidden
    if ($null -ne $p) { $null = $p.WaitForExit(15000) }
    $null = Add-OrchThreadMessage -Root $StateRoot -Name $Name -From 'user' -Route 'deepseek' -Text $Text -Status 'sent' -Id $serverId `
        -Extra @{ clientSendId = $nonce; role = 'user' }
    return [ordered]@{ ok=$true; action='chat-send'; clientSendId=$nonce; id=$serverId; status='sent'; note='fixture send'; route='deepseek' }
}.GetNewClosure()
$receipt = Invoke-OrchChatSendIdempotent -Root $StateRoot -ClientSendId $ClientSendId -PayloadHash $hash -Name $Name -Execute $execute
Write-ReliabilityJson -Path $ResultPath -Value ([ordered]@{ role=$Role; receipt=$receipt; counter=(Get-ReliabilityCounter $CounterPath) })
