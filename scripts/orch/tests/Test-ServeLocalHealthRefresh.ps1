# Test-ServeLocalHealthRefresh.ps1 - background-only, pinned local health refresh.
# Fake status producer only; never contacts Ollama or loads a model.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$root = Join-Path (Join-Path $labRoot 'test-state') ('serve-local-health-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path (Join-Path $root 'usage') -Force
$script:passes = 0; $script:failures = 0; $script:pageWrites = 0; $script:statusCalls = @(); $script:modelCalls = 0; $script:logs = @()
function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" } else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-TestConfig($Backends) {
    [IO.File]::WriteAllText((Join-Path $root 'usage\ollama-config.json'), (ConvertTo-Json -InputObject ([ordered]@{backends=@($Backends)}) -Depth 5 -Compress), (New-Object Text.UTF8Encoding($false)))
}
function Set-TestStatus([bool] $Ok = $true, [string] $Name = 'rx6600', [string] $Url = 'http://127.0.0.1:11434', [string] $Gpu = 'RX 6600', [string[]] $Models = @('qwen2.5-coder:7b')) {
    $modelRows = @($Models | ForEach-Object { [pscustomobject]@{name=[string]$_} })
    $script:statusPayload = [pscustomobject]@{ok=$Ok;backends=@([pscustomobject]@{name=$Name;baseUrl=$Url;gpu=$Gpu;ok=$Ok;error=$(if($Ok){''}else{'fixture endpoint unavailable'});checkedUtc=[DateTime]::UtcNow.ToString('o');models=$modelRows})}
}

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchServe.ps1')
function Get-OrchOllamaStatus { param([string]$Root,[string]$Backend) $script:statusCalls += [pscustomobject]@{Root=$Root;Backend=$Backend}; return $script:statusPayload }
function Invoke-OrchOllamaChat { param($Model,$Messages) $script:modelCalls++; throw 'model generation is forbidden in this fixture' }
function Add-OrchUsageLog { param([string]$Root,[string]$Text) $script:logs += [string]$Text }
function Update-OrchDeepSeekBalance { param([string]$Root) return $null }
function Update-OrchServePage { param([string]$Root) $script:pageWrites++; return [pscustomobject]@{Bytes=1} }
function Enter-OrchServeActionLock { param([string]$Root,[int]$TimeoutMs) return [pscustomobject]@{ok=$true} }
function Exit-OrchServeActionLock { param($Lock) }
function Collect-OrchThreadRuns { param([string]$Root) return 0 }
function Update-OrchGrandPlanThread { param([string]$Root) return 0 }
function Get-OrchServeState { param([string]$Root,[switch]$Fresh) return [pscustomobject]@{chat=[pscustomobject]@{threads=@()}} }
function Write-OrchServeStateSnapshot { param([string]$Root,$State) return (Join-Path $Root 'snapshot.json') }

$good = [ordered]@{name='rx6600';baseUrl='http://127.0.0.1:11434';gpu='RX 6600';slots=4;weight=1}
Write-TestConfig @($good); Set-TestStatus
$script:statusCalls = @(); $script:pageWrites = 0; $script:modelCalls = 0; $script:logs = @()
$result = Invoke-OrchServeRefreshOnce -Root $root
Check 'the background refresh hook verifies fresh RX6600+URL+Qwen data from the pinned status producer' ($script:statusCalls.Count -eq 1 -and $script:statusCalls[0].Root -eq $root -and $script:statusCalls[0].Backend -ceq 'rx6600' -and @($script:logs | Where-Object { $_ -match 'status refreshed backend=rx6600 model=qwen2.5-coder:7b' }).Count -eq 1 -and $script:pageWrites -eq 1 -and $script:modelCalls -eq 0 -and $result.Bytes -eq 1) "calls=$($script:statusCalls.Count) pages=$script:pageWrites models=$script:modelCalls logs=$($script:logs -join '|')"

$missingRoot = Join-Path (Join-Path $labRoot 'test-state') ('serve-local-health-missing-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path (Join-Path $missingRoot 'usage') -Force
$script:statusCalls = @(); $before = $script:pageWrites; $null = Invoke-OrchServeRefreshOnce -Root $missingRoot
Check 'missing backend config is refused before network probe without blocking page refresh' ($script:statusCalls.Count -eq 0 -and $script:pageWrites -eq ($before + 1)) ''

foreach ($bad in @(
    [ordered]@{name='rx6600';baseUrl='http://127.0.0.1:11437';gpu='RX 6600'},
    [ordered]@{name='rx6600';baseUrl='http://127.0.0.1:11434';gpu='RX 6800 XT'},
    [ordered]@{name='other';baseUrl='http://127.0.0.1:11434';gpu='RX 6600'}
)) {
    Write-TestConfig @($bad); $script:statusCalls = @(); $before = $script:pageWrites
    $null = Invoke-OrchServeRefreshOnce -Root $root
    Check ('config drift is refused before any Ollama probe (' + [string]$bad.name + '/' + [string]$bad.gpu + ')') ($script:statusCalls.Count -eq 0 -and $script:pageWrites -eq ($before + 1)) ''
}
Write-TestConfig @($good, [ordered]@{name='second';baseUrl='http://127.0.0.1:11436';gpu='RX 6600'})
$script:statusCalls = @(); $before = $script:pageWrites; $null = Invoke-OrchServeRefreshOnce -Root $root
Check 'multi-backend config is refused instead of allowing a broader collector' ($script:statusCalls.Count -eq 0 -and $script:pageWrites -eq ($before + 1)) ''

Write-TestConfig @($good); Set-TestStatus -Name 'rx6800' -Url 'http://127.0.0.1:11436' -Gpu 'RX 6800 XT'
$script:statusCalls = @(); $before = $script:pageWrites; $null = Invoke-OrchServeRefreshOnce -Root $root
Check 'status response mismatch is logged and never treated as RX6600 health' ($script:statusCalls.Count -eq 1 -and $script:statusCalls[0].Backend -ceq 'rx6600' -and $script:pageWrites -eq ($before + 1) -and @($script:logs | Where-Object { $_ -match 'refresh error' }).Count -gt 0) ''

Write-TestConfig @($good); Set-TestStatus -Models @('another-model')
$script:statusCalls = @(); $before = $script:pageWrites; $null = Invoke-OrchServeRefreshOnce -Root $root
Check 'missing Qwen model cannot produce a healthy local-worker refresh' ($script:statusCalls.Count -eq 1 -and $script:pageWrites -eq ($before + 1) -and @($script:logs | Where-Object { $_ -match 'required local model' }).Count -gt 0) ''

Write-TestConfig @($good); Set-TestStatus -Ok $false
$script:statusCalls = @(); $before = $script:pageWrites; $null = Invoke-OrchServeRefreshOnce -Root $root
Check 'endpoint failure remains unavailable but does not block the dashboard snapshot' ($script:statusCalls.Count -eq 1 -and $script:pageWrites -eq ($before + 1) -and $script:pageWrites -ge 6) ''
Check 'the refresh path never invokes generation' ($script:modelCalls -eq 0) ''
Write-Host "RESULT: $script:passes passed, $script:failures failed"
if ($script:failures -gt 0) { exit 1 }
