<#
.SYNOPSIS
    Offline tests for T0: `orch lint editor-calls` scans fixture trees under test-state.
.DESCRIPTION
    Every path is under A:\ZomberaTemp\orch-lab\test-state; the guard throws before any write
    if a path leaves it. Exit 0 only when every check passes.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('lint-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(120000)
    if (-not $exited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr }
}

function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}) {
    $all = @($orch) + $OrchArgs + @('-StateRoot', $Root)
    return Invoke-Host $all $Vars
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}

function New-File([string] $Path, [string[]] $Lines) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    $null = New-Item -ItemType Directory -Path $dir -Force
    [IO.File]::WriteAllText($full, (($Lines -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
}

function Get-Findings([string] $Text) {
    $list = @()
    foreach ($line in ($Text -split "`r?`n")) {
        $m = [regex]::Match($line, '^FINDING (.+):(\d+) (.*)$')
        if ($m.Success) {
            $list += [pscustomobject]@{ path = $m.Groups[1].Value; line = [int]$m.Groups[2].Value; text = $m.Groups[3].Value }
        }
    }
    return @($list)
}

function Get-RootLines([string] $Text) {
    return @($Text -split "`r?`n" | Where-Object { $_ -like 'ROOT *' })
}

function Invoke-Git([string] $Repo, [string[]] $GitArgs) {
    $out = @(& git -C $Repo @GitArgs 2>&1)
    if ($LASTEXITCODE -ne 0) { throw "git $($GitArgs -join ' ') failed: $($out -join ' ')" }
    return @($out)
}

function Test-Three {
    Write-Host 'three: .ps1, .sh and .py calls are three findings with exact lines'
    $repo = New-Case 'three\repo'
    New-File (Join-Path $repo 'scripts\a.ps1') @('# ps1', 'Write-Host ''start''', 'unity recompile --project-path A:\Zombera')
    New-File (Join-Path $repo 'scripts\b.sh') @('#!/bin/sh', 'unity test A:\Zombera --mode EditMode')
    New-File (Join-Path $repo 'AgentScripts\c.py') @('print("before")', 'unity command eval "return 1;"')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    Check 'lint exits 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.err)"
    Check 'exactly three findings' ($f.Count -eq 3 -and $r.out -match 'findings=3') "count=$($f.Count) $($r.out)"
    Check 'a.ps1 line 3' (@($f | Where-Object { $_.path -like '*a.ps1' -and $_.line -eq 3 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'b.sh line 2' (@($f | Where-Object { $_.path -like '*b.sh' -and $_.line -eq 2 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'c.py line 2' (@($f | Where-Object { $_.path -like '*c.py' -and $_.line -eq 2 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'summary is FAIL' ($r.out -match 'EDITOR-CALLS files=\d+ findings=3 budgetExhausted=false verdict=FAIL') $r.out
}

function Test-Allowed {
    Write-Host 'allowed: orch implementation, runner scripts, worktree copy, .md and pruned folders are skipped'
    $repo = New-Case 'allowed\repo'
    New-File (Join-Path $repo 'scripts\orch\x.ps1') @('unity recompile --project-path A:\Zombera')
    New-File (Join-Path $repo 'scripts\Run-UnityJob.ps1') @('unity test A:\Zombera')
    New-File (Join-Path $repo 'scripts\Restart-Unity.ps1') @('unity command list')
    New-File (Join-Path $repo '.claude\worktrees\w1\scripts\orch\x.ps1') @('unity recompile')
    New-File (Join-Path $repo '.claude\worktrees\w1\scripts\Run-UnityJob.ps1') @('unity test')
    New-File (Join-Path $repo 'scripts\notes.md') @('unity recompile --project-path A:\Zombera')
    New-File (Join-Path $repo 'Library\hidden.ps1') @('unity recompile --project-path A:\Zombera')
    New-File (Join-Path $repo 'scripts\__pycache__\hidden.ps1') @('unity recompile --project-path A:\Zombera')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    Check 'lint exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'no findings' (@(Get-Findings $r.out).Count -eq 0) $r.out
    Check 'summary says PASS' ($r.out -match 'findings=0 budgetExhausted=false verdict=PASS') $r.out
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo, '-All')
    Check '-All still skips the allowed worktree copy' ($r.exit -eq 0 -and @(Get-Findings $r.out).Count -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
}

function Test-Markers {
    Write-Host 'markers: a three-word reason suppresses, an empty marker is itself a finding'
    $repo = New-Case 'markers\repo'
    New-File (Join-Path $repo 'scripts\good.ps1') @('unity recompile # orch-lint: allow because the lab says so')
    New-File (Join-Path $repo 'scripts\empty.ps1') @('Write-Host ''x''', 'unity recompile # orch-lint: allow')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    Check 'one finding' ($f.Count -eq 1 -and $r.out -match 'findings=1') "count=$($f.Count) $($r.out)"
    Check 'the bad marker is reported as allow marker without a reason' ($f.Count -eq 1 -and $f[0].text -eq 'allow marker without a reason' -and $f[0].line -eq 2) ($f | ConvertTo-Json -Depth 4)
    Check 'exit is 2' ($r.exit -eq 2) "exit=$($r.exit)"
}

function Test-Budget {
    Write-Host 'budget: a 5-file budget on a 10-file tree fails the scan'
    $repo = New-Case 'budget\repo'
    for ($i = 1; $i -le 10; $i++) {
        New-File (Join-Path $repo ("scripts\f{0}.ps1" -f $i)) @("Write-Host 'file $i'")
    }
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo) @{ ORCH_TEST_LINT_MAX_FILES = '5' }
    Check 'exit is 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'budgetExhausted=true and FAIL' ($r.out -match 'budgetExhausted=true verdict=FAIL') $r.out
}

function Test-CandidateBudget {
    Write-Host 'budget: only scanned extensions count, so 30 noise files and 3 candidates fit a budget of 5'
    $repo = New-Case 'candidate\repo'
    for ($i = 1; $i -le 30; $i++) {
        New-File (Join-Path $repo ("scripts\noise{0}.txt" -f $i)) @('not scanned')
    }
    for ($i = 1; $i -le 3; $i++) {
        New-File (Join-Path $repo ("scripts\code{0}.ps1" -f $i)) @("Write-Host 'file $i'")
    }
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo) @{ ORCH_TEST_LINT_MAX_FILES = '5' }
    Check 'exit is 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'three candidate files, no exhaustion' ($r.out -match 'EDITOR-CALLS files=3 findings=0 budgetExhausted=false verdict=PASS') $r.out
}

function Test-EntryCeiling {
    Write-Host 'entry ceiling: many empty files trip the test-only entry limit'
    $repo = New-Case 'entries\repo'
    for ($i = 1; $i -le 25; $i++) {
        New-File (Join-Path $repo ("scripts\empty{0}.txt" -f $i)) @('')
    }
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo) @{ ORCH_TEST_LINT_MAX_ENTRIES = '10' }
    Check 'exit is 2' ($r.exit -eq 2) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'budgetExhausted=true and FAIL' ($r.out -match 'budgetExhausted=true verdict=FAIL') $r.out
    Check 'the root is incomplete' ($r.out -match 'ROOT .*\\scripts files=0 findings=0 complete=false') $r.out
}

function Test-Comments {
    Write-Host 'comments: block help, # lines, REM and :: lines are not calls'
    $repo = New-Case 'comments\repo'
    New-File (Join-Path $repo 'scripts\block.ps1') @(
        '<#',
        'unity recompile --project-path A:\Zombera',
        '#>',
        '# unity test A:\Zombera',
        "Write-Host 'x' # unity command eval",
        "Write-Host 'ok'",
        'unity recompile --project-path A:\Zombera'
    )
    New-File (Join-Path $repo 'scripts\comments.cmd') @(
        'REM unity test A:\Zombera',
        ':: unity command eval',
        'echo ok',
        'unity recompile A:\Zombera'
    )
    New-File (Join-Path $repo 'scripts\comments.sh') @('# unity test A:\Zombera', 'echo ok', 'unity command eval')
    New-File (Join-Path $repo 'scripts\comments.py') @('# unity recompile', 'print("ok")', 'unity test A:\Zombera')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    Check 'exactly four findings' ($f.Count -eq 4) "count=$($f.Count) $($r.out)"
    Check 'ps1 code line 7 is the only ps1 finding' (@($f | Where-Object { $_.path -like '*block.ps1' -and $_.line -eq 7 }).Count -eq 1 -and @($f | Where-Object { $_.path -like '*block.ps1' }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'cmd code line 4 is the only cmd finding' (@($f | Where-Object { $_.path -like '*comments.cmd' -and $_.line -eq 4 }).Count -eq 1 -and @($f | Where-Object { $_.path -like '*comments.cmd' }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'sh code line 3 is the only sh finding' (@($f | Where-Object { $_.path -like '*comments.sh' -and $_.line -eq 3 }).Count -eq 1 -and @($f | Where-Object { $_.path -like '*comments.sh' }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'py code line 3 is the only py finding' (@($f | Where-Object { $_.path -like '*comments.py' -and $_.line -eq 3 }).Count -eq 1 -and @($f | Where-Object { $_.path -like '*comments.py' }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
}

function Test-GateFiles {
    Write-Host 'gate files: SlotRules and the gate tests are allowed, another agents file is not'
    $repo = New-Case 'gates\repo'
    New-File (Join-Path $repo 'scripts\agents\SlotRules.ps1') @('unity recompile')
    New-File (Join-Path $repo 'scripts\agents\tests\x.ps1') @('unity test')
    New-File (Join-Path $repo 'scripts\orch\tests\y.ps1') @('unity command eval')
    New-File (Join-Path $repo 'scripts\agents\other.ps1') @('unity command eval')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    Check 'one finding, only the other agents file' ($f.Count -eq 1 -and $f[0].path -like '*scripts\agents\other.ps1') "count=$($f.Count) $($r.out)"
    Check 'exit is 2' ($r.exit -eq 2) "exit=$($r.exit)"
}

function Test-Scopes {
    Write-Host 'scopes: default ignores artifacts and worktrees, -All finds both in deterministic order'
    $repo = New-Case 'scopes\repo'
    New-File (Join-Path $repo 'scripts\ok.ps1') @('Write-Host ''ok''')
    New-File (Join-Path $repo 'artifacts\main.ps1') @('unity recompile')
    New-File (Join-Path $repo '.claude\worktrees\w1\tools\w1.ps1') @('unity test')
    New-File (Join-Path $repo '.claude\worktrees\w2\scripts\w2.ps1') @('unity command eval')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    Check 'default exits 0 with no findings' ($r.exit -eq 0 -and @(Get-Findings $r.out).Count -eq 0) "exit=$($r.exit) $($r.out)"
    Check 'default has no artifacts root' ($r.out -notmatch 'ROOT .*\\artifacts ') $r.out
    Check 'default has no worktree root' ($r.out -notmatch 'ROOT .*\\\.claude\\') $r.out
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo, '-All')
    Check '-All exits 2 with three findings' ($r.exit -eq 2 -and @(Get-Findings $r.out).Count -eq 3) "exit=$($r.exit) $($r.out)"
    $roots = @(Get-RootLines $r.out)
    $mainArtifacts = [array]::IndexOf($roots, ($roots | Where-Object { $_ -like "*$repo\artifacts files=*" } | Select-Object -First 1))
    $worktree1 = [array]::IndexOf($roots, ($roots | Where-Object { $_ -like "*\.claude\worktrees\w1\tools files=*" } | Select-Object -First 1))
    $worktree2 = [array]::IndexOf($roots, ($roots | Where-Object { $_ -like "*\.claude\worktrees\w2\scripts files=*" } | Select-Object -First 1))
    Check 'main artifacts root comes before worktree roots' ($mainArtifacts -ge 0 -and $worktree1 -gt $mainArtifacts -and $worktree2 -gt $mainArtifacts) ($roots -join '|')
    Check 'worktrees are in name order' ($worktree1 -ge 0 -and $worktree2 -gt $worktree1) ($roots -join '|')
}

function Test-Booking {
    Write-Host 'booking: only the booked folder is scanned; unknown and ? bookings exit 3'
    $repo = New-Case 'booking\repo'
    $store = New-Case 'booking\store'
    $slotA = Join-Path $repo 'artifacts\weapons\p3\slotA'
    $slotB = Join-Path $repo 'artifacts\weapons\p3\slotB'
    New-File (Join-Path $slotA 'session.sh') @('unity test A:\Zombera')
    New-File (Join-Path $slotB 'session.sh') @('unity recompile A:\Zombera')
    $null = Invoke-OrchCli $store @('log', 'seed', '-Actor', 'tester')
    $null = Invoke-OrchCli $store @('queue', 'book', 'b1', '-Owner', 'alice', '-Kind', 'editor',
        '-Booking', (Join-Path $slotA 'session.sh'), '-Actor', 'alice')
    $r = Invoke-OrchCli $store @('lint', 'editor-calls', '-Repo', $repo, '-Booking', 'b1')
    $f = @(Get-Findings $r.out)
    $roots = @(Get-RootLines $r.out)
    Check 'exit is 2 with one finding' ($r.exit -eq 2 -and $f.Count -eq 1) "exit=$($r.exit) $($r.out)"
    Check 'the finding is in slotA only' ($f.Count -eq 1 -and $f[0].path -like '*slotA\session.sh') ($f | ConvertTo-Json -Depth 4)
    Check 'exactly one ROOT line, for slotA' ($roots.Count -eq 1 -and $roots[0] -like "*$([IO.Path]::GetFullPath($slotA)) files=*") ($roots -join '|')

    $r = Invoke-OrchCli $store @('lint', 'editor-calls', '-Repo', $repo, '-Booking', 'no-such-booking')
    Check 'unknown booking exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out) $($r.err)"
    Check 'unknown booking message' ($r.err -match "unknown booking 'no-such-booking'") $r.err

    $null = Invoke-OrchCli $store @('queue', 'book', 'b2', '-Owner', 'alice', '-Kind', 'editor',
        '-Booking', '?', '-Actor', 'alice')
    $r = Invoke-OrchCli $store @('lint', 'editor-calls', '-Repo', $repo, '-Booking', 'b2')
    Check '? booking exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out) $($r.err)"
    Check '? booking message' ($r.err -match "booking 'b2' has no booking path") $r.err

    $missing = Join-Path $repo 'artifacts\weapons\p3\gone\session.sh'
    $null = Invoke-OrchCli $store @('queue', 'book', 'b3', '-Owner', 'alice', '-Kind', 'editor',
        '-Booking', $missing, '-Actor', 'alice')
    $r = Invoke-OrchCli $store @('lint', 'editor-calls', '-Repo', $repo, '-Booking', 'b3')
    Check 'missing booking path exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out) $($r.err)"
}

function Test-PartialRoot {
    Write-Host 'partial root: roots cut off by the budget print complete=false'
    $repo = New-Case 'partial\repo'
    for ($i = 1; $i -le 6; $i++) {
        New-File (Join-Path $repo ("scripts\f{0}.ps1" -f $i)) @("Write-Host 'file $i'")
    }
    New-File (Join-Path $repo 'tools\ok.ps1') @('Write-Host ''ok''')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo, '-Roots', 'scripts,tools') @{ ORCH_TEST_LINT_MAX_FILES = '3' }
    $roots = @(Get-RootLines $r.out)
    Check 'budgetExhausted=true and exit 2' ($r.exit -eq 2 -and $r.out -match 'budgetExhausted=true verdict=FAIL') "exit=$($r.exit) $($r.out)"
    Check 'two ROOT lines' ($roots.Count -eq 2) ($roots -join '|')
    Check 'scripts was cut off at 3 files' (@($roots | Where-Object { $_ -match '\\scripts files=3 findings=0 complete=false source=walk$' }).Count -eq 1) ($roots -join '|')
    Check 'tools was not reached' (@($roots | Where-Object { $_ -match '\\tools files=0 findings=0 complete=false source=walk$' }).Count -eq 1) ($roots -join '|')
}

function Test-VariableForms {
    Write-Host 'variables: a variable containing the CLI name plus a verb is a call'
    $repo = New-Case 'variables\repo'
    New-File (Join-Path $repo 'scripts\var-command.ps1') @('& $UnityExe command run_script --file A:\Zombera\foo.cs')
    New-File (Join-Path $repo 'scripts\var-recompile.ps1') @('& $unityCli recompile --project-path A:\Zombera')
    New-File (Join-Path $repo 'tools\var-env.ps1') @('${env:UNITY} test A:\Zombera --mode EditMode')
    New-File (Join-Path $repo 'scripts\var-version.ps1') @('$UnityExeVersion = 1')
    New-File (Join-Path $repo 'scripts\var-assign.ps1') @('$unityExe = ''x''')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    Check 'exit is 2 with three findings' ($r.exit -eq 2 -and $f.Count -eq 3) "exit=$($r.exit) count=$($f.Count) $($r.out)"
    Check 'the $UnityExe command call is found' (@($f | Where-Object { $_.path -like '*var-command.ps1' -and $_.line -eq 1 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'the $unityCli recompile call is found' (@($f | Where-Object { $_.path -like '*var-recompile.ps1' -and $_.line -eq 1 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'the ${env:UNITY} test call is found' (@($f | Where-Object { $_.path -like '*var-env.ps1' -and $_.line -eq 1 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'a version variable and a verb-less assignment are not findings' (@($f | Where-Object { $_.path -like '*var-version.ps1' -or $_.path -like '*var-assign.ps1' }).Count -eq 0) ($f | ConvertTo-Json -Depth 4)
}

function Test-ListForms {
    Write-Host 'lists: Python two-element call lists are findings, a non-verb list is not'
    $repo = New-Case 'lists\repo'
    New-File (Join-Path $repo 'scripts\literal.py') @('subprocess.run(["unity", "command", "eval"])')
    New-File (Join-Path $repo 'scripts\variable.py') @('subprocess.run([unity_exe, "recompile"])')
    New-File (Join-Path $repo 'scripts\status.py') @('subprocess.run(["unity", "status"])')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    Check 'exit is 2 with two findings' ($r.exit -eq 2 -and $f.Count -eq 2) "exit=$($r.exit) count=$($f.Count) $($r.out)"
    Check 'the literal list call is found' (@($f | Where-Object { $_.path -like '*literal.py' -and $_.line -eq 1 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'the variable list call is found' (@($f | Where-Object { $_.path -like '*variable.py' -and $_.line -eq 1 }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'the status list is not a finding' (@($f | Where-Object { $_.path -like '*status.py' }).Count -eq 0) ($f | ConvertTo-Json -Depth 4)
}

function Test-GitScope {
    Write-Host 'scope: git default skips ignored output and sees tracked plus untracked'
    $repo = New-Case 'gitscope\repo'
    New-File (Join-Path $repo '.gitignore') @('tools/ignored/')
    New-File (Join-Path $repo 'scripts\tracked.ps1') @('& $UnityExe command run_script --file A:\Zombera\foo.cs')
    New-File (Join-Path $repo 'tools\untracked.ps1') @('& $unityCli recompile --project-path A:\Zombera')
    New-File (Join-Path $repo 'tools\ignored\hidden.ps1') @('& $UnityExe command run_script --file A:\Zombera\hidden.cs')
    $null = Invoke-Git $repo @('init', '-q')
    $null = Invoke-Git $repo @('add', '--', '.gitignore', 'scripts/tracked.ps1')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    $roots = @(Get-RootLines $r.out)
    Check 'exit is 2 with two findings' ($r.exit -eq 2 -and $f.Count -eq 2) "exit=$($r.exit) count=$($f.Count) $($r.out) $($r.err)"
    Check 'the tracked file is found' (@($f | Where-Object { $_.path -like '*scripts\tracked.ps1' }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'the untracked-not-ignored file is found' (@($f | Where-Object { $_.path -like '*tools\untracked.ps1' }).Count -eq 1) ($f | ConvertTo-Json -Depth 4)
    Check 'the ignored file is not scanned' (@($f | Where-Object { $_.path -like '*tools\ignored\hidden.ps1' }).Count -eq 0) ($f | ConvertTo-Json -Depth 4)
    Check 'the scripts ROOT says source=git' (@($roots | Where-Object { $_ -like "*$repo\scripts files=* source=git" }).Count -eq 1) ($roots -join '|')
    Check 'the tools ROOT says source=git' (@($roots | Where-Object { $_ -like "*$repo\tools files=* source=git" }).Count -eq 1) ($roots -join '|')
    Check 'no filesystem-fallback INFO line' ($r.out -notmatch 'INFO default scope: filesystem walk') $r.out
}

function Test-GitFallback {
    Write-Host 'scope: a non-git repo falls back to the walk and says so'
    $repo = New-Case 'gitfallback\repo'
    New-File (Join-Path $repo 'scripts\call.ps1') @('& $UnityExe command run_script --file A:\Zombera\foo.cs')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    $roots = @(Get-RootLines $r.out)
    Check 'the walk finds the call' ($r.exit -eq 2 -and $f.Count -eq 1) "exit=$($r.exit) $($r.out)"
    Check 'the INFO fallback line is printed' ($r.out -match 'INFO default scope: filesystem walk \(git unavailable\)') $r.out
    Check 'the ROOT says source=walk' (@($roots | Where-Object { $_ -like "*$repo\scripts files=* source=walk" }).Count -eq 1) ($roots -join '|')
}

function Test-BookingAmend {
    Write-Host 'booking: a ? booking amended to a real folder is scanned'
    $repo = New-Case 'amendbooking\repo'
    $store = New-Case 'amendbooking\store'
    $slot = Join-Path $repo 'artifacts\weapons\p3\slotA'
    New-File (Join-Path $slot 'session.sh') @('& $UnityExe command run_script --file A:\Zombera\foo.cs')
    $null = Invoke-OrchCli $store @('log', 'seed', '-Actor', 'tester')
    $null = Invoke-OrchCli $store @('queue', 'book', 'b1', '-Owner', 'alice', '-Kind', 'editor',
        '-Booking', '?', '-Actor', 'alice')
    $a = Invoke-OrchCli $store @('queue', 'amend', 'b1', '-Booking', (Join-Path $slot 'session.sh'), '-Actor', 'alice')
    Check 'the amend succeeds' ($a.exit -eq 0) "exit=$($a.exit) $($a.out) $($a.err)"
    $r = Invoke-OrchCli $store @('lint', 'editor-calls', '-Repo', $repo, '-Booking', 'b1')
    $f = @(Get-Findings $r.out)
    $roots = @(Get-RootLines $r.out)
    Check 'exit is 2 with the corrected folder finding' ($r.exit -eq 2 -and $f.Count -eq 1 -and $f[0].path -like '*slotA\session.sh') "exit=$($r.exit) $($r.out)"
    Check 'the ROOT is the corrected folder' ($roots.Count -eq 1 -and $roots[0] -like "*$([IO.Path]::GetFullPath($slot)) files=*") ($roots -join '|')
}

function Test-Timing {
    Write-Host 'timing: 2,000 scanned files, 20 containing the word, 5 calls'
    $repo = New-Case 'timing\repo'
    $finding = 0
    for ($i = 1; $i -le 2000; $i++) {
        $dir = Join-Path $repo ('scripts\bulk\b{0:D2}' -f [int]([math]::Floor(($i - 1) / 100)))
        $null = New-Item -ItemType Directory -Path $dir -Force
        $body = @('param()', "Write-Host 'file $i line 2'", "Write-Host 'file $i line 3'")
        if (($i % 100) -eq 0 -and $finding -lt 5) {
            $body += 'unity recompile --project-path A:\Zombera'
            $finding++
        } elseif (($i % 100) -eq 0) {
            $body += "Write-Host 'unity helper note $i'"
        } else {
            $body += "Write-Host 'ordinary line $i'"
        }
        $body += "Write-Host 'file $i line 5'"
        $body += "Write-Host 'file $i line 6'"
        New-File (Join-Path $dir ('g{0:D4}.ps1' -f $i)) $body
    }
    $null = Invoke-Git $repo @('init', '-q')
    $null = Invoke-Git $repo @('add', '-A')
    $r = Invoke-OrchCli $StateRoot @('lint', 'editor-calls', '-Repo', $repo)
    $f = @(Get-Findings $r.out)
    Check 'five findings' ($f.Count -eq 5) "count=$($f.Count) $($r.err)"
    Check 'summary reports secs=' ($r.out -match 'EDITOR-CALLS .*findings=5 .*secs=\d+\.\d') $r.out
    $summary = @($r.out -split "`r?`n" | Where-Object { $_ -like 'EDITOR-CALLS *' } | Select-Object -First 1)
    if ($summary.Count -eq 1) { Write-Host "  timing: $($summary[0])" }
}

try {
    Test-Three
    Test-Allowed
    Test-Markers
    Test-Budget
    Test-CandidateBudget
    Test-EntryCeiling
    Test-Comments
    Test-GateFiles
    Test-Scopes
    Test-Booking
    Test-PartialRoot
    Test-VariableForms
    Test-ListForms
    Test-GitScope
    Test-GitFallback
    Test-BookingAmend
    Test-Timing
}
finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
