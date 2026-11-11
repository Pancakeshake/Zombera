<#
.SYNOPSIS
    Tests the ponytail + ctx prompt parts and the default SigMap in the DeepSeek bridge.

.DESCRIPTION
    Runs the real Invoke-DeepSeek.ps1 and Invoke-DeepSeekBatch.ps1 against fake-dsh.js and a fake
    sigmap under this lab's test-state. No dsh, no real sigmap, no network. Exit 0 means all passed.

    Covered: vendored prompt (no front matter, no slash commands), parts in order after the scope
    lock, insertion at the top without one, the batch-rule block and its no-duplicate rule,
    -NoStyle / ORCH_BRIDGE_STYLE=none / batch "style":"none", default SigMap question,
    missing/failing SigMap carrying on as skipped, and -NoSigmap making no sigmap call at all.
#>
[CmdletBinding()]
param([string] $Only)

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot '..\..\orch\tests\TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
. (Join-Path $PSScriptRoot '..\..\orch\OrchProcessTree.ps1')

$agents = Split-Path $PSScriptRoot
$bridge = Join-Path $agents 'Invoke-DeepSeek.ps1'
$batch = Join-Path $agents 'Invoke-DeepSeekBatch.ps1'
$fakeDsh = Join-Path $PSScriptRoot 'fake-dsh.js'
$psExe = Join-Path $PSHOME 'powershell.exe'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = Join-Path $labRoot 'test-state'
$root = Join-Path $testState ('bridge-style-test-' + $PID)
$null = New-Item -ItemType Directory -Path $root -Force
# Fake runs must not append to the lab's shared prompt-budget ledger.
$script:previousPromptLedger = $env:ORCH_BRIDGE_PROMPT_LEDGER
$env:ORCH_BRIDGE_PROMPT_LEDGER = Join-Path $testState ('bridge-style-prompt-budget-' + $PID + '.ndjson')
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:failures = 0
$script:passes = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

# The fake sigmap must live under the lab test-state: SigmapContext.ps1 honours the test hook there only.
$script:fakeSigmap = Join-Path $root 'fake-sigmap.ps1'
$script:missingSigmap = Join-Path $root 'no-such-sigmap.ps1'
$fakeSigmapText = @'
param([Parameter(ValueFromRemainingArguments = $true)] [string[]] $Rest)
$log = $env:FAKE_SIGMAP_LOG
if ($log) { Add-Content -LiteralPath $log -Value ($Rest -join ' ') }
if ($env:FAKE_SIGMAP_MODE -eq 'fail') { [Console]::Error.WriteLine('fake sigmap failure'); exit 1 }
if ($env:FAKE_SIGMAP_MODE -eq 'forbidden') { exit 7 }
'{"results":[{"rank":1,"file":"Assets/Fake.cs","score":9.5,"sigs":["class Fake"]}]}'
'@
[IO.File]::WriteAllText($script:fakeSigmap, $fakeSigmapText, $utf8)

function Invoke-Host([string[]] $HostArgs, [hashtable] $Env = @{}, [int] $LimitSec = 120) {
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
    $startedAfter = Get-Date
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit($LimitSec * 1000)
    if (-not $exited) { $null = Stop-OrchProcessTree -RootId $p.Id -StartedAfter $startedAfter }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    $line = $stdout -split "`r?`n" | Where-Object { $_.Trim().StartsWith('{') } | Select-Object -Last 1
    $record = if ($line) { try { $line | ConvertFrom-Json } catch { $null } } else { $null }
    return [pscustomobject]@{ exited = $exited; exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); stderr = $stderr; record = $record }
}

function Invoke-Brief([string] $Name, [string] $Text, [string[]] $Extra = @(), [hashtable] $Env = @{}) {
    $dir = Join-Path $root $Name
    $null = New-Item -ItemType Directory -Path $dir -Force
    [IO.File]::WriteAllText((Join-Path $dir 'brief.md'), $Text, $utf8)
    $vars = @{
        FAKE_DSH_MODE = 'healthy'; FAKE_DSH_COUNTER = (Join-Path $dir 'launches.txt')
        FAKE_SIGMAP_LOG = (Join-Path $dir 'sigmap.log'); ORCH_TEST_SIGMAP = $script:missingSigmap
        FAKE_SIGMAP_MODE = 'ok'
    }
    foreach ($k in $Env.Keys) { $vars[$k] = $Env[$k] }
    $hostArgs = @($bridge, '-TaskFile', (Join-Path $dir 'brief.md'), '-WorkDir', $dir, '-DshEntry', $fakeDsh, '-ResultJson', '-Live') + $Extra
    $r = Invoke-Host $hostArgs $vars
    $r | Add-Member -NotePropertyName dir -NotePropertyValue $dir
    return $r
}

function Get-TaskText($Run) {
    if (-not $Run.record -or -not $Run.record.runDir) { return '' }
    $path = Join-Path $Run.record.runDir 'task.txt'
    if (-not [IO.File]::Exists($path)) { return '' }
    return [IO.File]::ReadAllText($path)
}

function Test-Install {
    Write-Host 'static install and vendored prompt'
    Check 'BridgeStyle.ps1 exists' ([IO.File]::Exists((Join-Path $agents 'BridgeStyle.ps1'))) ''
    $params = (Get-Command $bridge).Parameters
    Check 'bridge declares -NoStyle' ($params.ContainsKey('NoStyle')) ''
    Check 'bridge declares -NoSigmap' ($params.ContainsKey('NoSigmap')) ''
    $md = Join-Path $agents 'prompts\ponytail.md'
    $lic = Join-Path $agents 'prompts\ponytail.LICENSE'
    Check 'ponytail.md exists' ([IO.File]::Exists($md)) $md
    Check 'ponytail.LICENSE exists' ([IO.File]::Exists($lic)) $lic
    if ([IO.File]::Exists($md)) {
        $text = [IO.File]::ReadAllText($md)
        Check 'must-detect 5: no YAML front matter' (-not $text.StartsWith('---') -and -not ($text -match '(?m)^---\s*$')) ''
        Check 'must-detect 5: no slash-command or level text' (-not ($text -match '(?im)^\s*/ponytail\b|argument-hint|Switch level|Active for the whole session')) ''
        Check 'header names repo, commit and MIT' ($text -match 'github\.com/DietrichGebert/ponytail' -and $text -match '96608e078b2d5ea607c5c3b8b5a54d1c1fba6846' -and $text -match 'MIT') ''
        Check 'full-level body is present' ($text -match 'lazy senior developer' -and $text -match 'smallest complete change') ''
    }
    $vendorLic = Join-Path $labRoot 'vendor-ponytail\LICENSE'
    if ([IO.File]::Exists($lic) -and [IO.File]::Exists($vendorLic)) {
        Check 'LICENSE is the vendored file unchanged' ((Get-FileHash $lic).Hash -eq (Get-FileHash $vendorLic).Hash) ''
    }
}

function Test-DefaultParts {
    Write-Host 'must-detect 2 and 7: both parts once, in order, after the scope lock'
    $brief = "# Default brief`r`n`r`n## Scope lock`r`n`r`nLab only.`r`n`r`n## Build`r`n`r`nDo the work.`r`n"
    $r = Invoke-Brief 'default-parts' $brief @('-NoSigmap')
    if (-not $r.record) { Check 'default run produced a record' $false $r.stderr; return }
    $task = Get-TaskText $r
    Check 'run ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    $scope = $task.IndexOf('## Scope lock')
    $style = $task.IndexOf('## Working style (ponytail)')
    $ctx = $task.IndexOf('## Context tool (ctx)')
    $build = $task.IndexOf('## Build')
    Check 'ponytail part present once' (([regex]::Matches($task, [regex]::Escape('## Working style (ponytail)'))).Count -eq 1) ''
    Check 'ctx part present once' (([regex]::Matches($task, [regex]::Escape('ctx-guidance:v1:begin'))).Count -eq 1 -and ([regex]::Matches($task, [regex]::Escape('## Context tool (ctx)'))).Count -eq 1) ''
    Check 'parts after the scope lock and before the next section' ($scope -ge 0 -and $style -gt $scope -and $ctx -gt $style -and $build -gt $ctx) "scope=$scope style=$style ctx=$ctx build=$build"
    Check 'ponytail before ctx' ($style -lt $ctx) "style=$style ctx=$ctx"
    Check 'ctx part gives the absolute ctx.cmd path' ($task.Contains((Join-Path $agents 'ctx\ctx.cmd'))) ''
    Check 'task.txt records style=ponytail+ctx' ($task -match 'style=ponytail\+ctx') ''
    Check 'record says style=ponytail+ctx' ($r.record.style -eq 'ponytail+ctx') "style=$($r.record.style)"
}

function Test-NoScopeLock {
    Write-Host 'must-detect 4: no scope lock means the parts go at the top'
    $r = Invoke-Brief 'no-scope' "# Top brief`r`n`r`nBody text.`r`n" @('-NoSigmap')
    if (-not $r.record) { Check 'no-scope run produced a record' $false $r.stderr; return }
    $task = Get-TaskText $r
    Check 'run ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit)"
    Check 'task starts with the ponytail heading' ($task.StartsWith('## Working style (ponytail)')) $task.Substring(0, [math]::Min(80, $task.Length))
    Check 'styles still recorded' ($r.record.style -eq 'ponytail+ctx') "style=$($r.record.style)"
}

function Test-StyleOptOuts {
    Write-Host 'must-detect 3: -NoStyle, ORCH_BRIDGE_STYLE=none and the batch field turn both parts off'
    $brief = "# Opt out`r`n`r`n## Scope lock`r`n`r`nlab only`r`n"
    $cases = @(
        @{ name = 'nostyle'; extra = @('-NoStyle', '-NoSigmap'); env = @{} },
        @{ name = 'envnone'; extra = @('-NoSigmap'); env = @{ ORCH_BRIDGE_STYLE = 'none' } }
    )
    foreach ($case in $cases) {
        $r = Invoke-Brief $case.name $brief $case.extra $case.env
        if (-not $r.record) { Check "$($case.name) produced a record" $false $r.stderr; continue }
        $task = Get-TaskText $r
        Check "$($case.name): run ok" ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit)"
        Check "$($case.name): no ponytail heading" (-not $task.Contains('## Working style (ponytail)')) ''
        Check "$($case.name): no ctx block" (-not $task.Contains('ctx-guidance:v1:begin')) ''
        Check "$($case.name): no batch rule" (-not $task.Contains('## Steps cost tokens')) ''
        Check "$($case.name): task.txt records style=none" ($task -match 'style=none') ''
        Check "$($case.name): record style=none" ($r.record.style -eq 'none') "style=$($r.record.style)"
    }

    Write-Host 'batch task "style":"none"'
    $dir = Join-Path $root 'batch-none'
    $null = New-Item -ItemType Directory -Path $dir -Force
    $tasksFile = Join-Path $dir 'tasks.json'
    [IO.File]::WriteAllText($tasksFile, '[{"id":"one","brief":"# Batch brief\r\n\r\n## Scope lock\r\n\r\nlab only\r\n","style":"none","sigmap":"none"}]', $utf8)
    $null = & git -C $dir init -q 2>&1
    $shim = Join-Path $dir 'npm'
    $null = New-Item -ItemType Directory -Path (Join-Path $shim 'node_modules\@deepseek-ai\dsh\lib') -Force
    Copy-Item $fakeDsh (Join-Path $shim 'node_modules\@deepseek-ai\dsh\lib\bin.js')
    Set-Content (Join-Path $shim 'dsh.ps1') '# fake shim'
    $hostArgs = @($batch, '-TasksFile', $tasksFile, '-WorkDir', $dir, '-OutDir', (Join-Path $dir 'out'), '-MaxParallel', '1', '-Live')
    $r = Invoke-Host $hostArgs @{ PATH = "$shim;$env:PATH"; FAKE_DSH_MODE = 'healthy'
                                  FAKE_DSH_COUNTER = (Join-Path $dir 'launches.txt'); ORCH_TEST_SIGMAP = $script:missingSigmap }
    if (-not $r.record) { Check 'batch produced a record' $false $r.stderr; return }
    Check 'batch run ok' ($r.record.ok) "$($r.exit) $($r.stderr)"
    Check 'batch record style=none' ($r.record.style -eq 'none') "style=$($r.record.style)"
    if ($r.record.runDir) {
        $taskPath = Join-Path $r.record.runDir 'task.txt'
        $task = if ([IO.File]::Exists($taskPath)) { [IO.File]::ReadAllText($taskPath) } else { '' }
        Check 'batch task.txt records style=none' ($task -match 'style=none') ''
        Check 'batch task.txt has no ponytail, ctx or batch part' (-not $task.Contains('## Working style (ponytail)') -and -not $task.Contains('ctx-guidance:v1:begin') -and -not $task.Contains('## Steps cost tokens')) ''
    }
}

function Test-SigmapDefault {
    Write-Host 'must-detect 7 and 8: SigMap defaults to the first line, bad SigMap only skips'
    $brief = "# SigMap Probe Query`r`n`r`nBody.`r`n"
    $log = Join-Path $root 'sigmap-default.log'
    $r = Invoke-Brief 'sigmap-default' $brief @('-NoStyle') @{ ORCH_TEST_SIGMAP = $script:fakeSigmap; FAKE_SIGMAP_LOG = $log }
    if (-not $r.record) { Check 'default SigMap run produced a record' $false $r.stderr; return }
    $task = Get-TaskText $r
    Check 'run ok with SigMap' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'record says sigmap ok' ("$($r.record.sigmap)" -match '^ok') "sigmap=$($r.record.sigmap)"
    Check 'SigMap block is in task.txt' ($task.Contains('## Start here (SigMap') -and $task.Contains('Assets/Fake.cs')) ''
    Check 'the question is the first line without #' ((Test-Path $log) -and ((Get-Content $log -Raw) -match [regex]::Escape('--query SigMap Probe Query'))) ''

    Write-Host 'missing sigmap carries on as skipped'
    $r = Invoke-Brief 'sigmap-missing' "# Missing SigMap Probe`r`n" @('-NoStyle')
    if (-not $r.record) { Check 'missing SigMap run produced a record' $false $r.stderr; return }
    Check 'run still ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'record says sigmap skipped' ("$($r.record.sigmap)" -match '^skipped ') "sigmap=$($r.record.sigmap)"
    Check 'no SigMap block when skipped' (-not (Get-TaskText $r).Contains('## Start here (SigMap')) ''

    Write-Host 'failing sigmap carries on as skipped'
    $log = Join-Path $root 'sigmap-fail.log'
    $r = Invoke-Brief 'sigmap-fail' "# Failing SigMap Probe`r`n" @('-NoStyle') @{ ORCH_TEST_SIGMAP = $script:fakeSigmap; FAKE_SIGMAP_MODE = 'fail'; FAKE_SIGMAP_LOG = $log }
    if (-not $r.record) { Check 'failing SigMap run produced a record' $false $r.stderr; return }
    Check 'run still ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'the fake was called' (Test-Path $log) ''
    Check 'record says sigmap skipped' ("$($r.record.sigmap)" -match '^skipped ') "sigmap=$($r.record.sigmap)"
}

function Test-NoSigmap {
    Write-Host 'must-detect 9: -NoSigmap makes no sigmap call'
    $log = Join-Path $root 'sigmap-nosigmap.log'
    $r = Invoke-Brief 'sigmap-none' "# No SigMap Probe`r`n" @('-NoStyle', '-NoSigmap') @{ ORCH_TEST_SIGMAP = $script:fakeSigmap; FAKE_SIGMAP_MODE = 'forbidden'; FAKE_SIGMAP_LOG = $log }
    if (-not $r.record) { Check '-NoSigmap run produced a record' $false $r.stderr; return }
    Check 'run ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'the fake that fails if called was never called' (-not (Test-Path $log)) ''
    Check 'record says sigmap skipped (NoSigmap)' ("$($r.record.sigmap)" -eq 'skipped (NoSigmap)') "sigmap=$($r.record.sigmap)"
}

function Test-OrchPonytailPolicy {
    Write-Host 'must-detect 10: orch already carries a ponytail policy, so the bridge skips its own'
    $brief = "# Policy brief`r`n`r`n## Scope lock`r`n`r`nLab only.`r`n`r`n<shared-coding-policy role=`"worker`">`r`n[ponytail-policy:v5.3.3]`r`nSmallest complete change.`r`n</shared-coding-policy>`r`n"
    $r = Invoke-Brief 'orch-ponytail-policy' $brief @('-NoSigmap')
    if (-not $r.record) { Check 'orch-policy run produced a record' $false $r.stderr; return }
    $task = Get-TaskText $r
    Check 'run ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'no bridge ponytail part' (-not $task.Contains('## Working style (ponytail)')) ''
    Check 'ctx part present once' (([regex]::Matches($task, [regex]::Escape('## Context tool (ctx)'))).Count -eq 1 -and ([regex]::Matches($task, [regex]::Escape('ctx-guidance:v1:begin'))).Count -eq 1) ''
    Check 'record style=ctx' ($r.record.style -eq 'ctx') "style=$($r.record.style)"
    Check 'task.txt records style=ctx' ($task -match '<!-- bridge-style: style=ctx;') ''
    Check 'batch rule present once with the policy' (([regex]::Matches($task, [regex]::Escape('## Steps cost tokens'))).Count -eq 1) ''
    Check 'batch rule names the absolute Run-Checks.ps1' ($task.Contains((Join-Path $agents 'Run-Checks.ps1'))) ''
}

function Test-BatchRule {
    Write-Host 'must-detect 12: the batch rule rides with the style parts, once'
    $heading = [regex]::Escape('## Steps cost tokens')
    $runChecks = [IO.Path]::GetFullPath((Join-Path $agents 'Run-Checks.ps1'))
    $brief = "# Batch brief`r`n`r`n## Scope lock`r`n`r`nLab only.`r`n`r`n## Build`r`n`r`nDo the work.`r`n"
    $r = Invoke-Brief 'batch-rule' $brief @('-NoSigmap')
    if (-not $r.record) { Check 'batch run produced a record' $false $r.stderr; return }
    $task = Get-TaskText $r
    Check 'run ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'batch rule present once' (([regex]::Matches($task, $heading)).Count -eq 1) ''
    Check 'batch rule names the absolute Run-Checks.ps1' ($task.Contains($runChecks)) $runChecks
    Check 'no {RUN_CHECKS} placeholder left' (-not $task.Contains('{RUN_CHECKS}')) ''
    Check 'batch rule keeps the one-command advice' ($task.Contains('-Script <a>,<b>')) ''
    Check 'batch rule sits after ctx and before the next section' ($task.IndexOf('## Context tool (ctx)') -lt $task.IndexOf('## Steps cost tokens') -and $task.IndexOf('## Steps cost tokens') -lt $task.IndexOf('## Build')) ''
    Check 'Style stays ponytail+ctx with the batch rule' ($r.record.style -eq 'ponytail+ctx') "style=$($r.record.style)"

    Write-Host 'an existing heading is not duplicated'
    $existing = "# Batch already`r`n`r`n## Steps cost tokens`r`n`r`nMine.`r`n`r`n## Scope lock`r`n`r`nLab only.`r`n"
    $r2 = Invoke-Brief 'batch-existing' $existing @('-NoSigmap')
    if (-not $r2.record) { Check 'existing-heading run produced a record' $false $r2.stderr; return }
    $task2 = Get-TaskText $r2
    Check 'run ok with an existing heading' ($r2.exit -eq 0 -and $r2.record.ok) "exit=$($r2.exit) $($r2.stderr)"
    Check 'existing heading is not duplicated' (([regex]::Matches($task2, $heading)).Count -eq 1) ''
    Check 'the brief keeps its own text under that heading' ($task2.Contains('Mine.')) ''
    Check 'Style stays ponytail+ctx with an existing heading' ($r2.record.style -eq 'ponytail+ctx') "style=$($r2.record.style)"

    Write-Host 'orch ponytail policy still gets the batch rule'
    $policy = "# Batch policy`r`n`r`n## Scope lock`r`n`r`nLab only.`r`n`r`n[ponytail-policy:v5.3.3]`r`n"
    $r3 = Invoke-Brief 'batch-policy' $policy @('-NoSigmap')
    if (-not $r3.record) { Check 'policy run produced a record' $false $r3.stderr; return }
    $task3 = Get-TaskText $r3
    Check 'run ok with the orch policy' ($r3.exit -eq 0 -and $r3.record.ok) "exit=$($r3.exit) $($r3.stderr)"
    Check 'orch policy: batch rule present once' (([regex]::Matches($task3, $heading)).Count -eq 1) ''
    Check 'orch policy: still no bridge ponytail part' (-not $task3.Contains('## Working style (ponytail)')) ''
    Check 'orch policy: Style stays ctx' ($r3.record.style -eq 'ctx') "style=$($r3.record.style)"
}

function Test-ResumeSkipsStyle {
    Write-Host 'must-detect 11: a resumed session gets no style parts, but SigMap still runs'
    $log = Join-Path $root 'sigmap-resume.log'
    $brief = "# Resume brief`r`n`r`n## Scope lock`r`n`r`nLab only.`r`n"
    $r = Invoke-Brief 'resume-session' $brief @('-SessionId', 'session-resume-t27b') @{ ORCH_TEST_SIGMAP = $script:fakeSigmap; FAKE_SIGMAP_LOG = $log }
    if (-not $r.record) { Check 'resume run produced a record' $false $r.stderr; return }
    $task = Get-TaskText $r
    Check 'run ok' ($r.exit -eq 0 -and $r.record.ok) "exit=$($r.exit) $($r.stderr)"
    Check 'no ponytail part on resume' (-not $task.Contains('## Working style (ponytail)')) ''
    Check 'no ctx part on resume' (-not $task.Contains('ctx-guidance:v1:begin')) ''
    Check 'no batch rule on resume' (-not $task.Contains('## Steps cost tokens')) ''
    Check 'record style=none on resume' ($r.record.style -eq 'none') "style=$($r.record.style)"
    Check 'SigMap still runs on resume' ("$($r.record.sigmap)" -match '^ok') "sigmap=$($r.record.sigmap)"
    Check 'SigMap not skipped (NoSigmap) on resume' ("$($r.record.sigmap)" -ne 'skipped (NoSigmap)') "sigmap=$($r.record.sigmap)"
}

# --- run ------------------------------------------------------------------------
$cases = 'Test-Install', 'Test-DefaultParts', 'Test-NoScopeLock', 'Test-StyleOptOuts', 'Test-SigmapDefault', 'Test-NoSigmap', 'Test-OrchPonytailPolicy', 'Test-BatchRule', 'Test-ResumeSkipsStyle'
try {
    foreach ($c in $cases) {
        if ($Only -and $c -notlike "*$Only*") { continue }
        & $c
    }
}
finally {
    if ($null -eq $script:previousPromptLedger) { Remove-Item -Path Env:\ORCH_BRIDGE_PROMPT_LEDGER -ErrorAction SilentlyContinue }
    else { $env:ORCH_BRIDGE_PROMPT_LEDGER = $script:previousPromptLedger }
    if ($script:failures -gt 0) { Write-Host "`nEvidence kept in $root" }
}

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed."
if ($script:failures -gt 0) { exit 1 }
Remove-Item $root -Recurse -Force -ErrorAction SilentlyContinue
exit 0
