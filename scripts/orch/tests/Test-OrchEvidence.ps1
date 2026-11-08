<#
.SYNOPSIS
    Offline tests for `orch evidence`: the no-slot pack, the byte-window log rules, the token cap,
    the slot gates and `orch evidence last`.

.DESCRIPTION
    Every state root, fixture, stub and pack is under A:\ZomberaTemp\orch-lab*\test-state; the path
    guard throws before any write leaves it. Slot parts are exercised through the recipe entry's
    -TestExecutorPath seam and the job runner's -UnityExe seam, both pointed at a stub inside the
    same test-state. No editor, Unity process or network call is involved.
#>
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) { $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('evidence-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID) }
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "refusing a path outside the lab test-state: $full" }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $PSHOME 'powershell.exe'
. (Join-Path $labRoot 'scripts\orch\OrchEvidence.ps1')
$utf8 = New-Object System.Text.UTF8Encoding($false)
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$script:passes = 0; $script:failures = 0
$script:labArtifactsBefore = @(Get-ChildItem -LiteralPath (Join-Path $labRoot 'artifacts') -Force -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" } else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function Quote-Arg([string] $A) { if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }; return $A }
function Invoke-Host([string[]] $HostArgs, [hashtable] $Vars = @{}, [int] $LimitSec = 120) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $StateRoot
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi
    $null = $p.Start(); $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync(); $err = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit($LimitSec * 1000)) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(5000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(5000)) { $stderr = $err.Result } } catch { }
    return [pscustomobject]@{ exit = $(if ($p.HasExited) { $p.ExitCode } else { -999 }); out = $stdout; err = $stderr }
}
function Invoke-OrchCli([string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}) { return Invoke-Host (@($orch) + $OrchArgs + @('-StateRoot', $Root)) $Vars }
function New-Case([string] $Name) { $dir = Assert-TestPath (Join-Path $StateRoot $Name); $null = New-Item -ItemType Directory -Path $dir -Force; return $dir }
function New-Log([string] $Case, [string[]] $Lines) {
    $path = Assert-TestPath (Join-Path $Case 'Editor.log')
    [IO.File]::WriteAllText($path, (($Lines -join "`r`n") + "`r`n"), $utf8); return $path
}
function New-Jobs([string] $Case) {
    $dir = Assert-TestPath (Join-Path $Case 'jobs'); $null = New-Item -ItemType Directory -Path $dir -Force
    [IO.File]::WriteAllText((Join-Path $dir 'last-job.txt'), "running=false`r`nok=true`r`nerror=`r`n", $utf8)
    [IO.File]::WriteAllText((Join-Path $dir 'last-step.json'), '{"step":"fixture"}', $utf8)
    return $dir
}
function Get-NewestPack([string] $OutRoot) {
    if (-not (Test-Path -LiteralPath $OutRoot)) { return $null }
    $packs = @(Get-ChildItem -LiteralPath $OutRoot -Directory -Force | Where-Object { $_.Name -match '^\d{8}-\d{6}-[0-9a-f]{6}$' } |
        Sort-Object @{ Expression = { $_.LastWriteTimeUtc }; Descending = $true }, @{ Expression = { $_.Name }; Descending = $true })
    if ($packs.Count -eq 0) { return $null }
    return $packs[0]
}
function Read-Evidence($Pack) {
    $path = Join-Path $Pack.FullName 'evidence.json'
    if (-not (Test-Path -LiteralPath $path)) { return $null }
    return (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json)
}
function Get-Part($Document, [string] $Name) { return @($Document.parts | Where-Object { [string]$_.name -eq $Name })[0] }
function New-StoreRoot([string] $RecipeLab) {
    $root = Assert-TestPath (Join-Path $RecipeLab 'test-state\store'); $null = New-Item -ItemType Directory -Path $root -Force
    $r = Invoke-OrchCli $root @('log', 'seed', '-Actor', 'tester')
    if ($r.exit -ne 0) { throw "could not seed store $root : $($r.err)" }
    return $root
}
function Book-And-Go([string] $Root, [string] $Id, [string] $Kind, [string] $Owner) {
    $booking = Join-Path $Root 'booking.json'
    [IO.File]::WriteAllText($booking, '{"runner":"run.ps1","gates":["exit-code-0"],"kind":"editor"}', $utf8)
    $r = Invoke-OrchCli $Root @('queue', 'book', $Id, '-Owner', $Owner, '-Kind', $Kind, '-Booking', $booking, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "book $Id failed: $($r.err)" }
    $r = Invoke-OrchCli $Root @('queue', 'go', $Id, '-Actor', $Owner)
    if ($r.exit -ne 0) { throw "go $Id failed: $($r.err)" }
}
function New-EvidenceStub([string] $Case, [switch] $Blank) {
    $png = Assert-TestPath (Join-Path $Case 'shot.png')
    if ($Blank) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'fixtures\evidence\shot-blank-boot.png') -Destination $png -Force
    } elseif (-not (Test-Path -LiteralPath $png)) {
        Add-Type -AssemblyName System.Drawing
        $bitmap = New-Object System.Drawing.Bitmap 1280, 720
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $rect = New-Object System.Drawing.Rectangle 0, 0, 1280, 720
            $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::Black), ([System.Drawing.Color]::White), 0
            $graphics.FillRectangle($brush, $rect); $brush.Dispose()
            $graphics.FillRectangle([System.Drawing.Brushes]::Red, 100, 100, 200, 200)
        } finally { $graphics.Dispose() }
        $bitmap.Save($png, [System.Drawing.Imaging.ImageFormat]::Png); $bitmap.Dispose()
    }
    $body = @'
param([string]$Fixture)
$plan = Get-Content -LiteralPath (Join-Path (Get-Location) 'plan.json') -Raw | ConvertFrom-Json
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'ran.txt'), 'ran')
if ([string]$plan.recipe -eq 'unity.console-delta') {
    [Console]::Out.WriteLine('{"result":{"entries":[{"level":"error","message":"boom"},{"level":"warning","message":"careful"}],"cursor":"42","dropped":false,"reset":false}}')
    exit 0
}
$output = @($plan.outputs | Where-Object { [string]$_.name -eq 'png' })[0]
Copy-Item -LiteralPath $Fixture -Destination ([string]$output.path) -Force
$bytes = (Get-Item -LiteralPath ([string]$output.path)).Length
[Console]::Out.WriteLine("RECIPE_OK path=$([string]$output.path) bytes=$bytes width=1280 height=720")
exit 0
'@
    $stubPs1 = Assert-TestPath (Join-Path $Case 'stub.ps1'); [IO.File]::WriteAllText($stubPs1, $body, $utf8)
    $stubCmd = Assert-TestPath (Join-Path $Case 'stub.cmd')
    $cmdBody = "@echo off`r`n`"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe`" -NoProfile -ExecutionPolicy Bypass -File `"%~dp0stub.ps1`" -Fixture `"%~dp0shot.png`"`r`nexit /b %ERRORLEVEL%`r`n"
    [IO.File]::WriteAllText($stubCmd, $cmdBody, $utf8)
    return [pscustomobject]@{ Exe = $stubCmd; Marker = (Join-Path $Case 'ran.txt'); Png = $png }
}
function Get-SlotEnv($Stub, [string] $RecipeLab, [string] $Case) {
    return @{ ORCH_EVIDENCE_TEST_EXECUTOR = $Stub.Exe; ORCH_EVIDENCE_TEST_UNITY_EXE = $Stub.Exe
        ORCH_EVIDENCE_TEST_LAB_ROOT = $RecipeLab; ORCH_EVIDENCE_TEST_PROJECT = $Case }
}

function Test-NoSlot {
    Write-Host '1: a no-slot pack has log + jobs ok and console/shot skipped'
    $c = New-Case 'noslot'; $log = New-Log $c @('header', 'Error one', 'context', 'warning two', 'footer')
    $jobs = New-Jobs $c; $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-EditorLog', $log, '-JobsDir', $jobs, '-Parts', 'log,jobs,console,shot', '-OutRoot', $out)
    Check 'no-slot run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $pack = Get-NewestPack $out; Check 'a pack directory was created' ($null -ne $pack)
    if ($null -eq $pack) { return }
    $doc = Read-Evidence $pack; $logPart = Get-Part $doc 'log'; $jobPart = Get-Part $doc 'jobs'
    $consolePart = Get-Part $doc 'console'; $shotPart = Get-Part $doc 'shot'
    Check 'log part is ok' ($logPart.status -eq 'ok')
    Check 'jobs part is ok' ($jobPart.status -eq 'ok')
    Check 'console part is skipped: no slot' ($consolePart.status -eq 'skipped' -and $consolePart.reason -eq 'no slot')
    Check 'shot part is skipped: no slot' ($shotPart.status -eq 'skipped' -and $shotPart.reason -eq 'no slot')
    Check 'jobs pulled running/ok/error' ($jobPart.counts.running -eq 'false' -and $jobPart.counts.ok -eq 'true' -and $jobPart.counts.error -eq '')
    $summary = [IO.File]::ReadAllText((Join-Path $pack.FullName 'summary.md'))
    Check 'summary starts with a line per part' ($summary -match '(?m)^log: ok' -and $summary -match '(?m)^jobs: ok' -and $summary -match '(?m)^console: skipped \(no slot\)' -and $summary -match '(?m)^shot: skipped \(no slot\)')
    foreach ($name in @('editor-log.txt', 'last-job.txt', 'last-step.json', 'evidence.json', 'summary.md')) { Check "pack has $name" (Test-Path -LiteralPath (Join-Path $pack.FullName $name)) }
}

function Test-PatternContext {
    Write-Host '2: pattern + context picks neighbours, collapses runs, and keeps the newest MaxLines'
    $c = New-Case 'pattern'; $log = New-Log $c @('header', 'ERROR first', 'context-a', 'ERROR dup', 'ERROR dup', 'ERROR dup', 'context-b', 'warning last', 'footer')
    $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-Parts', 'log', '-EditorLog', $log, '-Pattern', 'error|warning', '-Context', '1', '-MaxLines', '4', '-OutRoot', $out)
    Check 'pattern run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $pack = Get-NewestPack $out; if ($null -eq $pack) { return }
    $text = [IO.File]::ReadAllText((Join-Path $pack.FullName 'editor-log.txt')); $doc = Read-Evidence $pack; $part = Get-Part $doc 'log'
    Check 'identical consecutive lines collapse as (x3)' ($text -match 'ERROR dup \(x3\)')
    Check 'the newest lines are kept (footer present)' ($text -match '(?m)^footer\r?$')
    Check 'the oldest lines were dropped (header absent)' ($text -notmatch 'header')
    Check 'counts record matched=5 kept=4 dropped=3' ($part.counts.matched -eq 5 -and $part.counts.kept -eq 4 -and $part.counts.dropped -eq 3)
}

function Test-SinceCursor {
    Write-Host '3: -SinceCursor reads only bytes appended since the saved cursor'
    $c = New-Case 'cursor'; $log = New-Log $c @('error OLD'); $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-Parts', 'log', '-EditorLog', $log, '-OutRoot', $out)
    Check 'first run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $first = Get-NewestPack $out
    Add-Content -LiteralPath $log -Value 'error NEW'
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-Parts', 'log', '-SinceCursor', '-EditorLog', $log, '-OutRoot', $out)
    Check 'second run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $second = Get-NewestPack $out
    Check 'second run made a new pack' ($null -ne $second -and $second.FullName -ne $first.FullName)
    if ($null -eq $first -or $null -eq $second) { return }
    $text = [IO.File]::ReadAllText((Join-Path $second.FullName 'editor-log.txt'))
    Check 'the appended line is read' ($text -match 'error NEW')
    Check 'the earlier line is not re-read' ($text -notmatch 'error OLD')
    Check 'the window starts after byte 0' ((Get-Part (Read-Evidence $second) 'log').counts.windowStart -gt 0)
}

function Test-ShrunkLog {
    Write-Host '4: a shrunk Editor.log restarts the cursor at 0'
    $c = New-Case 'shrink'; $log = New-Log $c @('error FIRST', 'error SECOND'); $out = Join-Path $c 'out'
    $null = Invoke-OrchCli $c @('evidence', 'collect', '-Parts', 'log', '-EditorLog', $log, '-OutRoot', $out)
    [IO.File]::WriteAllText($log, "error SHRUNK`r`n", $utf8)
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-Parts', 'log', '-SinceCursor', '-EditorLog', $log, '-OutRoot', $out)
    Check 'shrunk-log run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $pack = Get-NewestPack $out; if ($null -eq $pack) { return }
    $text = [IO.File]::ReadAllText((Join-Path $pack.FullName 'editor-log.txt')); $part = Get-Part (Read-Evidence $pack) 'log'
    Check 'the new content is read from 0' ($text -match 'error SHRUNK' -and $text -notmatch 'error FIRST')
    Check 'the restart is recorded' ($part.counts.restartedFromZero -eq $true)
}

function Test-TokenCap {
    Write-Host '5: summary.md stays under -TokenCap and ends with the trimmed line'
    $c = New-Case 'cap'; $lines = @(); for ($i = 0; $i -lt 300; $i++) { $lines += "error line $i" }
    $log = New-Log $c $lines; $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-Parts', 'log', '-EditorLog', $log, '-Pattern', 'error', '-MaxLines', '400', '-TokenCap', '200', '-OutRoot', $out)
    Check 'token-cap run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $pack = Get-NewestPack $out; if ($null -eq $pack) { return }
    $summary = [IO.File]::ReadAllText((Join-Path $pack.FullName 'summary.md'))
    $tokens = [int][Math]::Ceiling($summary.Length / 4.0)
    $last = @($summary.TrimEnd() -split "`r?`n")[-1]
    Check "summary is under 200 tokens (was $tokens)" ($tokens -le 200)
    Check 'summary ends with the trimmed line' ($last -eq "(trimmed to 200 tokens; full files in $($pack.FullName))")
}

function Test-BadProbe {
    Write-Host '6: a bad -Probe name is exit 3 and writes no pack'
    $c = New-Case 'badprobe'; $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-Probe', 'bad/name', '-Parts', 'probe', '-OutRoot', $out)
    Check 'bad probe name exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
    Check 'no pack was created for the bad option' ($null -eq (Get-NewestPack $out))
}

function Test-BlockedSlot {
    Write-Host '7: a non-holding slot is blocked (exit 6) and the pack is still written'
    $c = New-Case 'blocked'; $recipeLab = Assert-TestPath (Join-Path $c 'recipe-lab'); $root = New-StoreRoot $recipeLab
    Book-And-Go $root 'e1' 'editor' 'alice'; $stub = New-EvidenceStub $c
    $log = New-Log $c @('error blocked'); $jobs = New-Jobs $c; $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $root @('evidence', 'collect', '-Slot', 'nope', '-Parts', 'log,jobs,console,shot,probe', '-Probe', 'fixture', '-EditorLog', $log, '-JobsDir', $jobs, '-OutRoot', $out) (Get-SlotEnv $stub $recipeLab $c)
    Check 'blocked run exits 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.err)"
    $pack = Get-NewestPack $out; Check 'the blocked run still wrote a pack' ($null -ne $pack)
    if ($null -eq $pack) { return }
    $doc = Read-Evidence $pack
    Check 'log is ok on a blocked run' ((Get-Part $doc 'log').status -eq 'ok')
    foreach ($name in @('console', 'shot', 'probe')) { Check "$name is blocked" ((Get-Part $doc $name).status -eq 'blocked') }
    Check 'blocked console copied result.json' (Test-Path -LiteralPath (Join-Path $pack.FullName 'console-result.json'))
    Check 'blocked shot copied result.json' (Test-Path -LiteralPath (Join-Path $pack.FullName 'shot-result.json'))
    Check 'the stub never ran for a refused slot' (-not (Test-Path -LiteralPath $stub.Marker))
    Check 'summary.md exists for a blocked run' (Test-Path -LiteralPath (Join-Path $pack.FullName 'summary.md'))
}

function Test-SlotSuccess {
    Write-Host '8: the editor holder runs console + shot and copies their outputs'
    $c = New-Case 'success'; $recipeLab = Assert-TestPath (Join-Path $c 'recipe-lab'); $root = New-StoreRoot $recipeLab
    Book-And-Go $root 'e1' 'editor' 'alice'; $stub = New-EvidenceStub $c
    $log = New-Log $c @('error success'); $jobs = New-Jobs $c; $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $root @('evidence', 'collect', '-Slot', 'e1', '-Parts', 'console,shot', '-EditorLog', $log, '-JobsDir', $jobs, '-OutRoot', $out) (Get-SlotEnv $stub $recipeLab $c)
    Check 'holder run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $pack = Get-NewestPack $out; if ($null -eq $pack) { return }
    $doc = Read-Evidence $pack; $consolePart = Get-Part $doc 'console'; $shotPart = Get-Part $doc 'shot'
    Check 'console part is ok' ($consolePart.status -eq 'ok')
    Check 'console counts are 1 error / 1 warning' ($consolePart.counts.errors -eq 1 -and $consolePart.counts.warnings -eq 1)
    Check 'shot part is ok' ($shotPart.status -eq 'ok')
    Check 'shot dimensions are 1280x720' ($shotPart.counts.width -eq 1280 -and $shotPart.counts.height -eq 720)
    Check 'shot is not blank' ($shotPart.counts.distinctColours -gt 4)
    foreach ($name in @('console-delta.txt', 'console-delta.json', 'console-result.json', 'screenshot-camera.png', 'shot-result.json')) { Check "pack has $name" (Test-Path -LiteralPath (Join-Path $pack.FullName $name)) }
    Check 'the recipe stub actually ran' (Test-Path -LiteralPath $stub.Marker)
    $summary = [IO.File]::ReadAllText((Join-Path $pack.FullName 'summary.md'))
    Check 'summary has the first error line' ($summary -match '\[error\] boom')
}

function Test-SlotBlank {
    Write-Host '9: a blank screenshot is a warning, not a failure'
    $c = New-Case 'blank'; $recipeLab = Assert-TestPath (Join-Path $c 'recipe-lab'); $root = New-StoreRoot $recipeLab
    Book-And-Go $root 'e1' 'editor' 'alice'; $stub = New-EvidenceStub $c -Blank
    $log = New-Log $c @('error blank'); $jobs = New-Jobs $c; $out = Join-Path $c 'out'
    $r = Invoke-OrchCli $root @('evidence', 'collect', '-Slot', 'e1', '-Parts', 'console,shot', '-EditorLog', $log, '-JobsDir', $jobs, '-OutRoot', $out) (Get-SlotEnv $stub $recipeLab $c)
    Check 'blank run exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $pack = Get-NewestPack $out; if ($null -eq $pack) { return }
    $doc = Read-Evidence $pack; $shotPart = Get-Part $doc 'shot'
    Check 'shot part is blank' ($shotPart.status -eq 'blank') "status=$($shotPart.status)"
    Check 'blank shot has at most 4 colours' ($shotPart.counts.distinctColours -le 4) "colours=$($shotPart.counts.distinctColours)"
    $summary = [IO.File]::ReadAllText((Join-Path $pack.FullName 'summary.md'))
    Check 'summary has shot: blank' ($summary -match 'shot: blank')
}

function Test-Last {
    Write-Host '10: orch evidence last prints the newest pack summary'
    $c = New-Case 'last'; $log = New-Log $c @('error LAST-MARKER'); $jobs = New-Jobs $c; $out = Join-Path $c 'evidence'
    $r = Invoke-OrchCli $c @('evidence', 'collect', '-Parts', 'log,jobs', '-EditorLog', $log, '-JobsDir', $jobs, '-OutRoot', $out)
    Check 'collect for last exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    $r = Invoke-OrchCli $c @('evidence', 'last')
    Check 'last exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
    Check 'last prints the newest summary' ($r.out -match 'error LAST-MARKER' -and $r.out -match '(?m)^log: ok')
}

function Test-LiveLabRoot {
    Write-Host '11: a non-test root gets the fixed live LabRoot and creates no folder'
    $live = 'A:\ZomberaTemp\orch-evidence'; $before = Test-Path -LiteralPath $live
    $context = New-OrchEvidenceContext -Options @{} -Root 'A:\Zombera' -Actor 'tester' -PackDir ''
    Check 'a non-test context has the live LabRoot' ($context.LabRoot -eq $live) "LabRoot=$($context.LabRoot)"
    Check 'building the context creates no live LabRoot folder' ((Test-Path -LiteralPath $live) -eq $before)
}

function Test-LogJobsNoLabRoot {
    Write-Host '12: a log,jobs run creates no live LabRoot folder'
    $live = 'A:\ZomberaTemp\orch-evidence'; $before = Test-Path -LiteralPath $live
    $c = New-Case 'nolab'; $log = New-Log $c @('error none'); $jobs = New-Jobs $c; $out = Assert-TestPath (Join-Path $c 'out')
    $tokens = @('-Parts', 'log,jobs', '-EditorLog', $log, '-JobsDir', $jobs, '-OutRoot', $out)
    $null = Invoke-OrchEvidenceCollect -Tokens $tokens -Root 'A:\Zombera' -Actor 'tester'
    Check 'a log,jobs run creates no live LabRoot folder' ((Test-Path -LiteralPath $live) -eq $before)
    Check 'the log,jobs run wrote a pack' ($null -ne (Get-NewestPack $out))
}

function Test-NoOutsideWrites {
    Write-Host '13: nothing was written outside test-state'
    $after = @(Get-ChildItem -LiteralPath (Join-Path $labRoot 'artifacts') -Force -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
    Check 'the lab artifacts directory is unchanged' ((Compare-Object $script:labArtifactsBefore $after) -eq $null)
    Check 'no lab-level evidence directory was created' (-not (Test-Path -LiteralPath (Join-Path $labRoot 'evidence')))
    Check 'no lab-level recipe artifacts were created' (-not (Test-Path -LiteralPath (Join-Path $labRoot 'artifacts\orch-recipes')))
    Check 'the pack root is inside test-state' ((Assert-TestPath $StateRoot) -eq $StateRoot)
}

try {
    Test-NoSlot
    Test-PatternContext
    Test-SinceCursor
    Test-ShrunkLog
    Test-TokenCap
    Test-BadProbe
    Test-BlockedSlot
    Test-SlotSuccess
    Test-SlotBlank
    Test-Last
    Test-LiveLabRoot
    Test-LogJobsNoLabRoot
    Test-NoOutsideWrites
} finally {
}
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
