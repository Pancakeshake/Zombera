# ReliabilityRetryController.ps1 - a separate-process chat-job retry caller.
# The provider is a fake launcher that only increments a counter file.
# Windows PowerShell 5.1 only.
param(
    [Parameter(Mandatory=$true)][string] $StateRoot,
    [Parameter(Mandatory=$true)][string] $BodyPath,
    [Parameter(Mandatory=$true)][string] $CounterPath,
    [Parameter(Mandatory=$true)][string] $ResultPath,
    [Parameter(Mandatory=$true)][string] $BarrierDir,
    [Parameter(Mandatory=$true)][string] $Role
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReliabilityCommon.ps1')
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\..')).TrimEnd('\')
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchThreads.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchDispatchJournal.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatSendNonces.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchChatJobRetry.ps1')
function Get-OrchMode { param([string] $Root) return 'deepseek' }
function Read-OrchProfileConfig { param([string] $Root) return [pscustomobject]@{ workerAuto=$false; workers=@('deepseek') } }
function Get-OrchWorkerAvailability {
    param([string] $Root, [string] $Id, [DateTime] $NowUtc = [DateTime]::UtcNow)
    return [pscustomobject]@{ available=($Id -eq 'deepseek'); reason='fixture worker'; provider=$Id; model='deepseek-flash' }
}
function Invoke-OrchThreadDeepSeek {
    param([string] $Root, [string] $Name, [string] $TaskFile, [string] $Lab, [int] $TimeoutSec = 3600,
        [string] $MessageId = '', [string] $SessionId = '')
    $null = Wait-ReliabilityFile -Path (Join-Path $BarrierDir 'a.ready') -Seconds 10
    $null = Wait-ReliabilityFile -Path (Join-Path $BarrierDir 'b.ready') -Seconds 10
    $null = Add-ReliabilityCounter -Path $CounterPath
    $dir = Get-OrchThreadDir $Root $Name
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $runDir = Join-Path $Lab ('artifacts\agent-bridge\run-' + $MessageId)
    if (-not [IO.Directory]::Exists($runDir)) { $null = [IO.Directory]::CreateDirectory($runDir) }
    $out = Join-Path $dir ('.run-' + $MessageId + '.out.txt')
    $record = [ordered]@{ provider='deepseek'; ok=$true; exitCode=0; runDir=$runDir; final='REPLY: fixture retry success'; sessionId='fixture-retry' }
    [IO.File]::WriteAllText($out, ((ConvertTo-Json -InputObject $record -Compress -Depth 6) + "`n"), (New-Object Text.UTF8Encoding($false)))
    Start-Sleep -Milliseconds 200
    return [pscustomobject]@{ ok=$true; pid=0; stdoutPath=$out; stderrPath=''; runDir=$runDir; startedUtc=(New-OrchThreadUtc); startedLowerBoundUtc=(New-OrchThreadUtc) }
}
$body = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($BodyPath, [Text.Encoding]::UTF8))
if (-not [IO.Directory]::Exists($BarrierDir)) { $null = [IO.Directory]::CreateDirectory($BarrierDir) }
[IO.File]::WriteAllText((Join-Path $BarrierDir ($Role + '.ready')), [string]$PID, (New-Object Text.UTF8Encoding($false)))
try {
    $reply = Invoke-OrchChatJobRetry -Root $StateRoot -Body $body
    Write-ReliabilityJson -Path $ResultPath -Value ([ordered]@{ role=$Role; reply=$reply; counter=(Get-ReliabilityCounter $CounterPath) })
} catch {
    Write-ReliabilityJson -Path $ResultPath -Value ([ordered]@{ role=$Role; error=$_.Exception.Message; httpStatus=$_.Exception.Data['OrchHttpStatus']; counter=(Get-ReliabilityCounter $CounterPath) })
    exit 1
}
