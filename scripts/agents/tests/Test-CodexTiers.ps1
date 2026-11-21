<#
.SYNOPSIS
    Offline contract tests for the Codex tier defaults, the default SigMap question and
    the tier fields in Invoke-Codex.ps1's summary.txt and JSON record.
.DESCRIPTION
    Fake codex and fake sigmap only: no model call, no network, no real SigMap. Every
    fixture and every process lives under <LabRoot>\test-state.
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-Codex.ps1'
$tiers = Join-Path $agents 'CodexTiers.ps1'
$fakeCodex = Join-Path $PSScriptRoot 'fake-codex.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRoot = Join-Path $labRoot 'test-state'
$root = Join-Path $stateRoot ('codex-tiers-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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
Write-Output ('{"query":"' + $query + '","results":[{"rank":1,"file":"scripts/agents/Invoke-Codex.ps1","score":9,"sigs":["Invoke-Codex"]}]}')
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

function Invoke-CodexCase([string] $Name, [string] $BriefText, [string[]] $Extra = @(), [hashtable] $Env = @{}) {
    $case = New-Case $Name $BriefText
    $argvFile = Join-Path $case.dir 'argv.json'
    $vars = @{ FAKE_CODEX_MODE = 'healthy'; FAKE_CODEX_RECORD = $argvFile; ORCH_REPO_ROOT = $case.repo; ORCH_TEST_SIGMAP = $fakeSigmap }
    foreach ($k in $Env.Keys) { $vars[$k] = $Env[$k] }
    $hostArgs = @($bridge, '-TaskFile', $case.brief, '-WorkDir', $case.lab, '-LabRoot', $case.lab,
        '-ProtectedRoot', $case.protected, '-StateRoot', (Join-Path $root 'orch-state'), '-CodexEntry', $fakeCodex,
        '-ResultJson') + $Extra
    $r = Invoke-BridgeHost $hostArgs -Env $vars
    $argv = @()
    if (Test-Path -LiteralPath $argvFile) { $argv = @((ConvertFrom-Json ([IO.File]::ReadAllText($argvFile, $utf8))).args) }
    $summary = ''
    $runDir = [string]$r.record.runDir
    if ($runDir -and (Test-Path -LiteralPath (Join-Path $runDir 'summary.txt'))) {
        $summary = [IO.File]::ReadAllText((Join-Path $runDir 'summary.txt'), $utf8)
    }
    return [pscustomobject]@{ exit = $r.exit; stdout = $r.stdout; stderr = $r.stderr; record = $r.record; argv = $argv; summary = $summary; runDir = $runDir }
}
function Get-ArgAfter([string[]] $Argv, [string] $Name) {
    $i = [Array]::IndexOf($Argv, $Name)
    if ($i -ge 0 -and ($i + 1) -lt $Argv.Count) { return [string]$Argv[$i + 1] }
    return ''
}
function Get-EffortArg([string[]] $Argv) {
    $prefix = 'model_reasoning_effort='
    foreach ($value in @($Argv)) {
        if ([string]$value -like ($prefix + '*')) { return ([string]$value).Substring($prefix.Length) }
    }
    return ''
}
function Get-SigmapCalls([string] $LogPath) {
    if (-not (Test-Path -LiteralPath $LogPath)) { return @() }
    return @([IO.File]::ReadAllLines($LogPath, $utf8) | Where-Object { $_.Length -gt 0 })
}

Write-Host 'codex tiers: fake-only contract tests'

if (Test-Only 'table') {
    . $tiers
    $names = @(Get-CodexTierNames)
    Check 'the tier table names exactly mechanical and design' (@($names).Count -eq 2 -and $names -contains 'mechanical' -and $names -contains 'design') ($names -join ',')
    $mechanical = Get-CodexTierLaunch -Tier 'mechanical'
    Check 'mechanical defaults to gpt-6.2-astra at medium' ($mechanical.Model -eq 'gpt-6.2-astra' -and $mechanical.ReasoningEffort -eq 'medium') ($mechanical | ConvertTo-Json -Compress)
    $design = Get-CodexTierLaunch -Tier 'design'
    Check 'design defaults to gpt-6.2-astra at high' ($design.Model -eq 'gpt-6.2-astra' -and $design.ReasoningEffort -eq 'high') ($design | ConvertTo-Json -Compress)
    $explicit = Get-CodexTierLaunch -Tier 'design' -Model 'gpt-6-luna' -ReasoningEffort 'low'
    Check 'an explicit model and effort win over the tier' ($explicit.Model -eq 'gpt-6-luna' -and $explicit.ReasoningEffort -eq 'low') ($explicit | ConvertTo-Json -Compress)
    $profileText = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchOrchestratorProfiles.ps1'), $utf8)
    Check 'orch profiles pin gpt-6.2-astra medium and high' `
        ($profileText.Contains("id='gpt62-astra-medium'") -and $profileText.Contains("model='gpt-6.2-astra'; effort='medium'") -and
         $profileText.Contains("id='gpt62-astra-high'") -and $profileText.Contains("model='gpt-6.2-astra'; effort='high'")) ''
    $routingText = [IO.File]::ReadAllText((Join-Path $labRoot 'scripts\orch\OrchWorkerRouting.ps1'), $utf8)
    Check 'orch workers pin gpt-6.2-astra medium and high profiles' `
        ($routingText.Contains("model='gpt-6.2-astra'; effort='medium'; profileId='gpt62-astra-medium'") -and
         $routingText.Contains("model='gpt-6.2-astra'; effort='high'; profileId='gpt62-astra-high'")) ''
}

if (Test-Only 'mechanical') {
    $r = Invoke-CodexCase 'mechanical' "# fake brief`n`nbody`n"
    Check 'a default run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'no -Model passes -m gpt-6.2-astra' ((Get-ArgAfter $r.argv '-m') -eq 'gpt-6.2-astra') "argv=$($r.argv -join ' ')"
    Check 'no -ReasoningEffort passes medium' ((Get-EffortArg $r.argv) -eq 'medium') "argv=$($r.argv -join ' ')"
    Check 'summary.txt records tier, model and effort' ($r.summary -match '(?m)^tier: mechanical\r?$' -and $r.summary -match '(?m)^model: gpt-6\.2-astra\r?$' -and $r.summary -match '(?m)^effort: medium\r?$') $r.summary
    Check 'the JSON record carries tier, model and effort' ($null -ne $r.record -and [string]$r.record.tier -eq 'mechanical' -and [string]$r.record.model -eq 'gpt-6.2-astra' -and [string]$r.record.effort -eq 'medium') ($r.record | ConvertTo-Json -Compress -Depth 4)
    Check 'run.json carries tier, model and effort' ((Test-Path -LiteralPath (Join-Path $r.runDir 'run.json')) -and ([IO.File]::ReadAllText((Join-Path $r.runDir 'run.json'), $utf8) -match '"tier":"mechanical"')) $r.runDir
}

if (Test-Only 'design') {
    $r = Invoke-CodexCase 'design' "# design brief`n" @('-Tier', 'design')
    Check 'design exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check '-Tier design passes -m gpt-6.2-astra' ((Get-ArgAfter $r.argv '-m') -eq 'gpt-6.2-astra') "argv=$($r.argv -join ' ')"
    Check '-Tier design passes high effort' ((Get-EffortArg $r.argv) -eq 'high') "argv=$($r.argv -join ' ')"
    Check 'design is recorded in summary.txt and the JSON record' ($r.summary -match '(?m)^tier: design\r?$' -and [string]$r.record.tier -eq 'design' -and [string]$r.record.model -eq 'gpt-6.2-astra' -and [string]$r.record.effort -eq 'high') ($r.record | ConvertTo-Json -Compress -Depth 4)
}

if (Test-Only 'explicit') {
    $r = Invoke-CodexCase 'explicit' "# explicit brief`n" @('-Tier', 'design', '-Model', 'gpt-6-luna', '-ReasoningEffort', 'low')
    Check 'an explicit -Model wins over the design tier' ((Get-ArgAfter $r.argv '-m') -eq 'gpt-6-luna') "argv=$($r.argv -join ' ')"
    Check 'an explicit -ReasoningEffort wins over the design tier' ((Get-EffortArg $r.argv) -eq 'low') "argv=$($r.argv -join ' ')"
    Check 'the record keeps the explicit model and effort' ([string]$r.record.model -eq 'gpt-6-luna' -and [string]$r.record.effort -eq 'low')
}

if (Test-Only 'sigmap-default') {
    $log = Join-Path $root 'sigmap-default.log'
    $r = Invoke-CodexCase 'sigmap-default' "# First Line As Question`n`nbody`n" -Env @{ ORCH_TEST_SIGMAP = $fakeSigmap; ORCH_TEST_SIGMAP_LOG = $log }
    $calls = @(Get-SigmapCalls $log)
    Check 'with no -SigmapQuestion the fake SigMap is called once' ($r.exit -eq 0 -and $calls.Count -eq 1) "exit=$($r.exit) calls=$($calls.Count) $($r.stderr)"
    Check 'the default question is the first line with # stripped' ($calls.Count -eq 1 -and [string]$calls[0] -eq 'First Line As Question') "calls=$($calls -join '|')"
    Check 'a successful SigMap is recorded as sigmap=ok' ($r.summary -match '(?m)^sigmap=ok files=1 secs=' -and [string]$r.record.sigmap -like 'ok files=*') $r.summary
}

if (Test-Only 'sigmap-skip') {
    $log = Join-Path $root 'sigmap-nosigmap.log'
    $r = Invoke-CodexCase 'sigmap-nosigmap' "# no sigmap`n" @('-NoSigmap') -Env @{ ORCH_TEST_SIGMAP = $fakeSigmap; ORCH_TEST_SIGMAP_LOG = $log }
    Check '-NoSigmap never calls the fake SigMap' ($r.exit -eq 0 -and @(Get-SigmapCalls $log).Count -eq 0) "exit=$($r.exit) calls=$(@(Get-SigmapCalls $log).Count)"
    Check '-NoSigmap records sigmap=off' ($r.summary -match '(?m)^sigmap=off\r?$' -and [string]$r.record.sigmap -eq 'off') $r.summary
}

if (Test-Only 'sigmap-fail') {
    $log = Join-Path $root 'sigmap-fail.log'
    $r = Invoke-CodexCase 'sigmap-fail' "# failing sigmap`n" -Env @{ ORCH_TEST_SIGMAP = $fakeSigmap; ORCH_TEST_SIGMAP_MODE = 'exit2'; ORCH_TEST_SIGMAP_LOG = $log }
    Check 'a failed SigMap does not fail the Codex run' ($r.exit -eq 0) "exit=$($r.exit) $($r.stderr)"
    Check 'a failed SigMap is recorded as sigmap=skipped with the reason' ($r.summary -match '(?m)^sigmap=skipped \(sigmap exited 2\)\r?$' -and [string]$r.record.sigmap -like 'skipped (sigmap exited 2)*') "summary=$($r.summary) record=$($r.record.sigmap)"
}

Write-Host ''
Write-Host "codex tiers: $script:passes passed, $script:failures failed. Fixtures: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
