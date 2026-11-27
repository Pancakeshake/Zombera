<#
.SYNOPSIS
    Offline contract tests for Antigravity tiers, Invoke-Agy.ps1 and AgyEvents.ps1.
.DESCRIPTION
    Fake agy and fake sigmap only: no real model call, no network. Every fixture lives
    under <LabRoot>\test-state.
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-Agy.ps1'
$tiers = Join-Path $agents 'AgyTiers.ps1'
$eventsLib = Join-Path $agents 'AgyEvents.ps1'
$fakeAgy = Join-Path $PSScriptRoot 'fake-agy.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRoot = Join-Path $labRoot 'test-state'
$root = Join-Path $stateRoot ('agy-tiers-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$script:passes = 0
$script:failures = 0
$utf8 = New-Object Text.UTF8Encoding($false)

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Test-Only([string] $Name) { return ([string]::IsNullOrWhiteSpace($Only) -or $Only -eq $Name) }

function New-FakeSigmap([string] $Dir) {
    $path = Join-Path $Dir 'fake-sigmap.ps1'
    $body = @'
$ErrorActionPreference = 'Stop'
$query = ''
for ($i = 0; $i -lt $args.Count; $i++) {
    if ($args[$i] -eq '--query' -and $i + 1 -lt $args.Count) { $query = [string]$args[$i + 1]; $i++ }
}
if ($env:ORCH_TEST_SIGMAP_LOG) { [IO.File]::AppendAllText($env:ORCH_TEST_SIGMAP_LOG, $query + "`n") }
if ($env:ORCH_TEST_SIGMAP_MODE -eq 'exit2') { exit 2 }
Write-Output ('{"query":"' + $query + '","results":[{"rank":1,"file":"scripts/agents/Invoke-Agy.ps1","score":9,"sigs":["Invoke-Agy"]}]}')
'@
    [IO.File]::WriteAllText($path, $body, $utf8)
    return $path
}
$fakeSigmap = New-FakeSigmap $root

function Invoke-BridgeHost([string[]] $HostArgs, [hashtable] $Env = @{}, [int] $LimitSec = 90) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.WorkingDirectory = $root
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Env.Keys) { $psi.EnvironmentVariables[$k] = $Env[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $started = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) {
        . (Join-Path $agents '..\orch\OrchProcessTree.ps1')
        $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $started
    }
    $stdout = ''; $stderr = ''
    try { if ($outTask.Wait(5000)) { $stdout = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $stderr = $errTask.Result } } catch { }
    $record = $null
    $line = $stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    if ($line) { try { $record = $line | ConvertFrom-Json } catch { } }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); stdout = $stdout; stderr = $stderr; record = $record }
}

function New-Case([string] $Name, [string] $BriefText) {
    $dir = Join-Path $root $Name
    $lab = Join-Path $dir 'lab'
    $protected = Join-Path $dir 'protected'
    $null = New-Item -ItemType Directory -Path $lab -Force
    $null = New-Item -ItemType Directory -Path $protected -Force
    $brief = Join-Path $dir 'brief.md'
    [IO.File]::WriteAllText($brief, $BriefText, $utf8)
    return [pscustomobject]@{ dir = $dir; lab = $lab; protected = $protected; brief = $brief; repo = $dir }
}

function Invoke-AgyCase([string] $Name, [string] $BriefText, [string[]] $Extra = @(), [hashtable] $Env = @{}) {
    $case = New-Case $Name $BriefText
    $argvFile = Join-Path $case.dir 'argv.json'
    $vars = @{
        FAKE_AGY_MODE = 'healthy'; FAKE_AGY_RECORD = $argvFile
        ORCH_REPO_ROOT = $case.repo; ORCH_TEST_SIGMAP = $fakeSigmap
        ANTIGRAVITY_CONVERSATION_ID = 'parent-conv-should-be-stripped'
    }
    foreach ($k in $Env.Keys) { $vars[$k] = $Env[$k] }
    $hostArgs = @($bridge, '-TaskFile', $case.brief, '-WorkDir', $case.lab, '-LabRoot', $case.lab,
        '-ProtectedRoot', $case.protected, '-StateRoot', (Join-Path $root 'orch-state'), '-AgyEntry', $fakeAgy,
        '-ResultJson') + $Extra
    $r = Invoke-BridgeHost $hostArgs -Env $vars
    $captured = $null
    if (Test-Path -LiteralPath $argvFile) { $captured = ConvertFrom-Json ([IO.File]::ReadAllText($argvFile, $utf8)) }
    $argv = if ($null -ne $captured) { @($captured.args) } else { @() }
    $summary = ''
    $runDir = [string]$r.record.runDir
    if ($runDir -and (Test-Path -LiteralPath (Join-Path $runDir 'summary.txt'))) {
        $summary = [IO.File]::ReadAllText((Join-Path $runDir 'summary.txt'), $utf8)
    }
    return [pscustomobject]@{ exit = $r.exit; stdout = $r.stdout; stderr = $r.stderr; record = $r.record; captured = $captured; argv = $argv; summary = $summary; runDir = $runDir; case = $case }
}

function Get-ArgAfter([string[]] $Argv, [string] $Name) {
    $i = [Array]::IndexOf($Argv, $Name)
    if ($i -ge 0 -and ($i + 1) -lt $Argv.Count) { return [string]$Argv[$i + 1] }
    return ''
}

Write-Host 'antigravity tiers & bridge: fake-only contract tests'

if (Test-Only 'table') {
    . $tiers
    $names = @(Get-AgyTierNames)
    Check 'the tier table names exactly mechanical and design' (@($names).Count -eq 2 -and $names -contains 'mechanical' -and $names -contains 'design') ($names -join ',')
    $mechanical = Get-AgyTierLaunch -Tier 'mechanical'
    Check 'mechanical defaults to gemini-4-hydrogen-high at high' ($mechanical.Model -eq 'gemini-4-hydrogen-high' -and $mechanical.ReasoningEffort -eq 'high') ($mechanical | ConvertTo-Json -Compress)
    $design = Get-AgyTierLaunch -Tier 'design'
    Check 'design defaults to gemini-4-neon-xhigh at xhigh' ($design.Model -eq 'gemini-4-neon-xhigh' -and $design.ReasoningEffort -eq 'xhigh') ($design | ConvertTo-Json -Compress)
    $explicit = Get-AgyTierLaunch -Tier 'design' -Model 'gemini-3.8-flash-low' -ReasoningEffort 'low'
    Check 'explicit model and effort override tier defaults' ($explicit.Model -eq 'gemini-3.8-flash-low' -and $explicit.ReasoningEffort -eq 'low') ($explicit | ConvertTo-Json -Compress)
}

if (Test-Only 'mechanical') {
    $r = Invoke-AgyCase 'mechanical' "# fake brief`n`nbody`n"
    Check 'mechanical default run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'mechanical passes --model gemini-4-hydrogen-high without redundant --effort' ((Get-ArgAfter $r.argv '--model') -eq 'gemini-4-hydrogen-high' -and ($r.argv -notcontains '--effort')) "argv=$($r.argv -join ' ')"
    Check 'parent ANTIGRAVITY_CONVERSATION_ID is stripped and ORCH_BRIDGE_PROCESS=1 is set' ($null -ne $r.captured -and -not [bool]$r.captured.hasParentConv -and [string]$r.captured.bridgeFlag -eq '1') ''
    Check 'provider.txt records antigravity and run.json records ok=true' (([IO.File]::ReadAllText((Join-Path $r.runDir 'provider.txt'), $utf8)).Trim() -eq 'antigravity' -and [bool]$r.record.ok -and [string]$r.record.provider -eq 'antigravity' -and [string]$r.record.tier -eq 'mechanical' -and [string]$r.record.sessionId -eq 'fake-agy-conv-001') ''
    Check 'summary.txt records provider, tier, model, effort and tokens' ($r.summary -match '(?m)^provider: antigravity\r?$' -and $r.summary -match '(?m)^tier: mechanical\r?$' -and $r.summary -match '(?m)^model: gemini-4-hydrogen-high\r?$' -and $r.summary -match '(?m)^tokens: input=100') $r.summary
}

if (Test-Only 'design') {
    $r = Invoke-AgyCase 'design' "# design brief`n" @('-Tier', 'design', '-SessionId', 'resume-conv-99')
    Check 'design run exits 0 and passes gemini-4-neon-xhigh plus --resume' ($r.exit -eq 0 -and (Get-ArgAfter $r.argv '--model') -eq 'gemini-4-neon-xhigh' -and (Get-ArgAfter $r.argv '--resume') -eq 'resume-conv-99' -and [string]$r.record.tier -eq 'design' -and [string]$r.record.sessionId -eq 'resume-conv-99') "argv=$($r.argv -join ' ')"
}

if (Test-Only 'image-and-tool') {
    $imgCase = New-Case 'img-src' 'img'
    $imgPath = Join-Path $imgCase.dir 'sample.png'
    [IO.File]::WriteAllBytes($imgPath, [Convert]::FromBase64String('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jU4sAAAAASUVORK5CYII='))
    $r = Invoke-AgyCase 'tool-img' "# inspect image`n" @('-Image', $imgPath, '-NoSigmap') -Env @{ FAKE_AGY_MODE = 'tool-write' }
    Check 'image attachment passes --add-dir and appears in stdin brief' ($r.exit -eq 0 -and (Get-ArgAfter $r.argv '--add-dir') -eq $imgCase.dir -and ([string]$r.captured.stdin).Contains($imgPath)) "argv=$($r.argv -join ' ')"
    Check 'write_file tool call is counted and recorded in filesWritten' ([int]$r.record.toolCalls -eq 1 -and @($r.record.filesWritten) -contains 'created.txt') ($r.record | ConvertTo-Json -Compress -Depth 4)
}

if (Test-Only 'errors') {
    $rErr = Invoke-AgyCase 'err-turn' "# failing turn`n" @('-NoSigmap') -Env @{ FAKE_AGY_MODE = 'error' }
    Check 'ERROR result turns exitCode into 1 and ok into false' ($rErr.exit -eq 1 -and -not [bool]$rErr.record.ok -and [int]$rErr.record.exitCode -eq 1) "exit=$($rErr.exit)"
    $rInc = Invoke-AgyCase 'inc-turn' "# incomplete turn`n" @('-NoSigmap') -Env @{ FAKE_AGY_MODE = 'incomplete-turn' }
    Check 'open turn without result event fails with exit 1 and ok=false' ($rInc.exit -eq 1 -and -not [bool]$rInc.record.ok -and ([string]($rInc.record.errors -join ' ')) -match 'turn still open') "exit=$($rInc.exit)"
}

if (Test-Only 'guards') {
    $badCaseDir = Join-Path $root 'guard-live'
    $badProtected = Join-Path $badCaseDir 'protected'
    $badTarget = Join-Path $badProtected 'secret.cs'
    $rLive = Invoke-AgyCase 'guard-live' "# try protected write`n" @('-NoSigmap') -Env @{ FAKE_AGY_MODE = 'guard-protected-write'; FAKE_AGY_PROTECTED_TARGET = $badTarget }
    Check 'LiveGuard trips with exit 4 when agy write_file targets ProtectedRoot' ($rLive.exit -eq 4 -and [bool]$rLive.record.liveGuard.tripped) "exit=$($rLive.exit) $($rLive.stderr)"
    $rSlot = Invoke-AgyCase 'guard-slot' "# try unity without slot`n" @('-NoSigmap') -Env @{ FAKE_AGY_MODE = 'guard-unity-cmd' }
    Check 'SlotRules trips with exit 4 when agy run_command calls unity without -AllowUnity' ($rSlot.exit -eq 4 -and [bool]$rSlot.record.slotGuard.tripped) "exit=$($rSlot.exit) $($rSlot.stderr)"
}

if (Test-Only 'mcp-guard-unit') {
    . $eventsLib
    $st = New-AgyRunState
    $line = '{"event":"step_update","step_update":{"step_index":3,"state":"ACTIVE","step_type":"tool","tool_name":"mcp__unity__scene-save","tool_info":{"name":"mcp__unity__scene-save","parameters":{}}}}'
    $info = Add-AgyEventLine $st $line
    Check 'AgyEvents maps Unity MCP tool call to unity guard command' ($info.Kind -eq 'tool' -and $info.Command -like 'unity command mcp *') $info.Command
}

Write-Host ''
Write-Host "antigravity tiers & bridge: $script:passes passed, $script:failures failed. Fixtures: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
