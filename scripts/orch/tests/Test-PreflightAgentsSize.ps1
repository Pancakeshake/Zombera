<#
.SYNOPSIS
    Offline tests for the AGENTS.md size gate in `orch preflight`.
.DESCRIPTION
    The gate warns above 31,000 bytes and fails at Codex's 32,768-byte read cut,
    naming the section that falls past the cut. Every fixture lives under
    <LabRoot>\test-state; the fake SigMap keeps preflight offline.
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$stateRoot = Join-Path $labRoot 'test-state'
$root = Join-Path $stateRoot ('agents-size-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$utf8 = New-Object Text.UTF8Encoding($false)
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Test-Only([string] $Name) { return ([string]::IsNullOrWhiteSpace($Only) -or $Only -eq $Name) }

# ASCII only, so the file size in bytes is the text length. The optional trailing
# heading starts after the 32,768-byte cut.
function Write-AgentsFixture([string] $Path, [int] $Size, [switch] $PastCutHeading) {
    $head = "# AGENTS.md`n`n## Section One`n"
    $tail = ''
    if ($PastCutHeading) { $tail = "`n## Section Past The Cut`nlast line`n" }
    $filler = $Size - $head.Length - $tail.Length
    if ($filler -lt 1) { throw "fixture size too small: $Size" }
    [IO.File]::WriteAllText($Path, $head + ('a' * $filler) + $tail, $utf8)
}

function New-FakeSigmap([string] $Dir) {
    $path = Join-Path $Dir 'fake-sigmap.ps1'
    $body = @'
$ErrorActionPreference = 'Stop'
$query = ''
for ($i = 0; $i -lt $args.Count; $i++) {
    if ($args[$i] -eq '--query' -and $i + 1 -lt $args.Count) { $query = [string]$args[$i + 1]; $i++ }
}
Write-Output ('{"query":"' + $query + '","results":[{"rank":1,"file":"scripts/orch/OrchPreflight.ps1","score":9,"sigs":[]}]}')
'@
    [IO.File]::WriteAllText($path, $body, $utf8)
    return $path
}

# Local stand-in for the real Add-OrchPreflightCheck so the check is unit-testable
# without loading the whole preflight; the CLI cases below exercise the real one.
function Add-OrchPreflightCheck {
    param($Checks, [string] $Name, [string] $Status, [string] $Detail)
    $clean = ([string]$Detail) -replace "`r?`n", ' '
    if ([string]::IsNullOrWhiteSpace($clean)) { $clean = 'ok' }
    $Checks.Add([pscustomobject]@{ name = $Name; status = $Status; detail = $clean })
}

. (Join-Path $labRoot 'scripts\orch\OrchPreflightAgentsSize.ps1')

function Get-Check([string] $Path) {
    $checks = New-Object 'System.Collections.Generic.List[object]'
    $repo = Split-Path $Path -Parent
    Add-OrchPreflightAgentsSizeCheck $checks $repo
    if ($checks.Count -eq 0) { return $null }
    return $checks[0]
}

function Invoke-Preflight([string] $Repo, [string] $Saves, [string] $Jobs, [string] $Case, [hashtable] $Env = @{}) {
    if (-not [IO.Directory]::Exists($Case)) { $null = New-Item -ItemType Directory -Path $Case -Force }
    $hostArgs = @($orch, 'preflight', '-Offline', '-Repo', $Repo, '-SavesDir', $Saves, '-JobsDir', $Jobs,
        '-CpuSample', '5', '-MinFreeGB', '0', '-BlenderNames', 'zzz-no-such-blender',
        '-PlayerNames', 'zzz-no-such-player', '-Actor', 'tester', '-StateRoot', $Case)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $hostArgs | ForEach-Object {
        if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ }
    }) -join ' '
    $psi.WorkingDirectory = $Case
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Env.Keys) { $psi.EnvironmentVariables[$k] = $Env[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $outTask = $p.StandardOutput.ReadToEndAsync()
    $errTask = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit(120000)) { $null = Stop-OrchTestTree $p.Id }
    $stdout = ''; $stderr = ''
    try { if ($outTask.Wait(5000)) { $stdout = $outTask.Result } } catch { }
    try { if ($errTask.Wait(5000)) { $stderr = $errTask.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr }
}

function New-GitRepo([string] $Dir) {
    $repo = Join-Path $Dir 'repo'
    $null = New-Item -ItemType Directory -Path $repo -Force
    [IO.File]::WriteAllText((Join-Path $repo 'a.txt'), 'base-a', $utf8)
    $null = & git -C $repo init -q 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t add -A 2>&1
    $null = & git -C $repo -c user.name=t -c user.email=t@t commit -qm base 2>&1
    return $repo
}

Write-Host 'agents.md size gate: 31,000 WARN and 32,768 FAIL'

if (Test-Only 'unit') {
    $dir = Join-Path $root 'unit'
    $null = New-Item -ItemType Directory -Path $dir -Force
    $small = Join-Path $dir 'small'
    $null = New-Item -ItemType Directory -Path $small -Force
    Write-AgentsFixture (Join-Path $small 'AGENTS.md') 30000
    $c = Get-Check (Join-Path $small 'AGENTS.md')
    Check '30,000 bytes: PASS with headroom named' ($c.status -eq 'PASS' -and $c.detail -match 'bytes=30000' -and $c.detail -match 'headroom=2768') "$($c.status) $($c.detail)"

    $warn = Join-Path $dir 'warn'
    $null = New-Item -ItemType Directory -Path $warn -Force
    Write-AgentsFixture (Join-Path $warn 'AGENTS.md') 31500
    $c = Get-Check (Join-Path $warn 'AGENTS.md')
    Check '31,500 bytes: WARN, exit-0 class, headroom named' ($c.status -eq 'WARN' -and $c.detail -match 'bytes=31500' -and $c.detail -match 'headroom=1268') "$($c.status) $($c.detail)"

    $near = Join-Path $dir 'near'
    $null = New-Item -ItemType Directory -Path $near -Force
    Write-AgentsFixture (Join-Path $near 'AGENTS.md') 31962
    $c = Get-Check (Join-Path $near 'AGENTS.md')
    Check 'the 31,962-byte trimmed file stays below the hard cut (WARN, 806 bytes left)' ($c.status -eq 'WARN' -and $c.detail -match 'headroom=806') "$($c.status) $($c.detail)"

    $cut = Join-Path $dir 'cut'
    $null = New-Item -ItemType Directory -Path $cut -Force
    Write-AgentsFixture (Join-Path $cut 'AGENTS.md') 33000 -PastCutHeading
    $c = Get-Check (Join-Path $cut 'AGENTS.md')
    Check '33,000 bytes: FAIL and names the section past the cut' ($c.status -eq 'FAIL' -and $c.detail -match "section='## Section Past The Cut'" -and $c.detail -match 'startsAtByte=32\d\d\d') "$($c.status) $($c.detail)"

    $missing = Join-Path $dir 'missing'
    $null = New-Item -ItemType Directory -Path $missing -Force
    $c = Get-Check (Join-Path $missing 'AGENTS.md')
    Check 'a repo with no AGENTS.md is INFO, never a failure' ($c.status -eq 'INFO' -and $c.detail -match 'missing') "$($c.status) $($c.detail)"
}

if (Test-Only 'gate') {
    $fakeSigmap = New-FakeSigmap $root
    $extractor = Join-Path $root 'csharp.js'
    [IO.File]::WriteAllText($extractor, '(?:(?:abstract|sealed|static|partial)\s+)*', $utf8)
    $envs = @{ ORCH_TEST_SIGMAP = $fakeSigmap; ORCH_TEST_SIGMAP_EXTRACTOR = $extractor }
    $sizes = @(
        [pscustomobject]@{ name = 'near'; size = 31962; past = $false; status = 'WARN'; exit = 0; section = '' },
        [pscustomobject]@{ name = 'warn'; size = 31500; past = $false; status = 'WARN'; exit = 0; section = '' },
        [pscustomobject]@{ name = 'cut'; size = 33000; past = $true; status = 'FAIL'; exit = 2; section = '## Section Past The Cut' }
    )
    foreach ($case in $sizes) {
        $dir = Join-Path $root $case.name
        $null = New-Item -ItemType Directory -Path $dir -Force
        $repo = New-GitRepo $dir
        Write-AgentsFixture (Join-Path $repo 'AGENTS.md') $case.size -PastCutHeading:([bool]$case.past)
        $saves = Join-Path $dir 'saves'; $null = New-Item -ItemType Directory -Path $saves -Force
        $jobs = Join-Path $dir 'jobs'; $null = New-Item -ItemType Directory -Path $jobs -Force
        [IO.File]::WriteAllText((Join-Path $jobs 'last-job.txt'), "running=false`n", $utf8)
        $r = Invoke-Preflight $repo $saves $jobs (Join-Path $dir 'state') $envs
        $line = @($r.out -split "`r?`n" | Where-Object { $_ -match 'agents-md-size' }) -join ' | '
        $ok = ($r.exit -eq $case.exit -and $line -match ('^' + $case.status + ' agents-md-size') -and $line -match ('bytes=' + $case.size))
        if ($case.section) { $ok = $ok -and ($line.Contains($case.section)) }
        Check ("preflight on {0} bytes: {1}, exit {2}{3}" -f $case.size, $case.status, $case.exit, $(if ($case.section) { ", names $($case.section)" } else { '' })) $ok "exit=$($r.exit) line=$line err=$($r.err)"
    }
}

Write-Host ''
Write-Host "agents size gate: $script:passes passed, $script:failures failed. Fixtures: $root"
if ($script:failures -gt 0) { exit 1 }
exit 0
