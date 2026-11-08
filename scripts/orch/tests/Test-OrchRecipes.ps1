<#
.SYNOPSIS
    Fake-only tests for the CLI job recipes: catalogue, Plan, strict gates, semantic failures and run records.
.DESCRIPTION
    Every store, fake executable and input directory lives under this lab's test-state. The fake
    executor is a private -TestExecutorPath seam and is only accepted with a test-state root.
#>
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
$runRoot = Join-Path $testState ('recipes-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runRoot -Force
$recipeExe = Join-Path $labRoot 'scripts\orch\Invoke-OrchRecipe.ps1'
$orchExe = Join-Path $labRoot 'scripts\orch\orch.ps1'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeProcess.ps1')
$script:passes = 0
$script:failures = 0
$linkBase = Join-Path 'A:\ZomberaTemp' ((Split-Path $labRoot -Leaf) + '-linktargets')
$linkRoot = Join-Path $linkBase (Split-Path $runRoot -Leaf)
$null = New-Item -ItemType Directory -Path $linkRoot -Force; $script:testLinks = @()

function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) { throw "outside test-state: $full" }
    return $full
}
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
    $psi.WorkingDirectory = $runRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = [string]$Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $originalPid = [int]$p.Id
    $originalNet = $null; $originalCim = $null; $originalSafe = $null; $identityOk = $false
    try {
        $originalNet = $p.StartTime.ToUniversalTime()
        $originalSafe = $p.SafeHandle
        $originalCim = Get-OrchRecipeCimCreationUtc $originalPid
        $handleOk = ($null -ne $originalSafe -and -not $originalSafe.IsClosed -and -not $originalSafe.IsInvalid)
        $identityOk = ($handleOk -and (Test-OrchRecipeTimeWithinMicrosecond $originalNet $originalCim))
    } catch { $identityOk = $false }
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $exited = $p.WaitForExit(120000)
    if (-not $exited -and -not $p.HasExited) {
        $null = Stop-OrchRecipeTimedOutTree -Process $p -ExpectedPid $originalPid `
            -ExpectedCimStartUtc $originalCim -ExpectedNetStartUtc $originalNet `
            -SafeHandle $originalSafe -IdentityAvailable $identityOk
    }
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(10000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(10000)) { $stderr = $err.Result } } catch { }
    $code = if ($p.HasExited) { $p.ExitCode } else { -999 }
    $p.Dispose()
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr }
}
function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $runRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    return $dir
}
function Add-TestEvent([string] $Root, [string] $Cmd, [hashtable] $Fields = @{}) {
    $path = Join-Path $Root 'events.jsonl'
    $seq = 1
    if (Test-Path -LiteralPath $path) { $seq = @(Get-Content -LiteralPath $path | Where-Object { $_.Trim() }).Count + 1 }
    $event = [ordered]@{
        seq = $seq; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
        actor = 'tester'; cmd = $Cmd
    }
    foreach ($key in $Fields.Keys) { $event[$key] = $Fields[$key] }
    [IO.File]::AppendAllText($path, (($event | ConvertTo-Json -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function New-Store([string] $Name) {
    return (New-Case $Name)
}
function Book-And-Go([string] $Root, [string] $Id, [string] $Kind, [string] $Owner) {
    Add-TestEvent $Root 'queue.book' @{ id = $Id; owner = $Owner; kind = $Kind; booking = 'fake.json' }
    Add-TestEvent $Root 'queue.go' @{ id = $Id }
}
function Set-Hold([string] $Root, [string] $Name) {
    Add-TestEvent $Root 'hold.set' @{ name = $Name; reason = 'test hold' }
}
function New-Fake([string] $Dir) {
    $fake = Assert-TestPath (Join-Path $Dir 'fake.ps1')
    $body = @'
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$fakeDir = [string]$env:ORCH_RECIPE_FAKE_DIR
$mode = [string]$env:ORCH_RECIPE_FAKE_MODE
[IO.File]::WriteAllText((Join-Path $fakeDir 'fake-ran.txt'), $mode, (New-Object System.Text.UTF8Encoding($false)))
[IO.File]::WriteAllText((Join-Path $fakeDir 'argv.txt'), ($args -join "`n"), (New-Object System.Text.UTF8Encoding($false)))
if ($mode -eq 'sleep') { [IO.File]::WriteAllText((Join-Path $fakeDir 'pid.txt'), [string]$PID, (New-Object System.Text.UTF8Encoding($false))); Start-Sleep -Seconds 3; exit 0 }
if ($mode -eq 'exit7') { [Console]::Error.WriteLine('fake failure'); exit 7 }
if ($mode -eq 'bigout') { [Console]::Out.Write(('A' * 2100000)); exit 0 }
if ($mode -eq 'bigerr') { [Console]::Error.Write(('B' * 2100000)); exit 0 }
if ($mode -eq 'version-ok') { [Console]::Out.WriteLine('{"result":"6000.3.10f1"}'); exit 0 }
if ($mode -eq 'version-bad') { [Console]::Out.WriteLine('{"result":"not-a-unity-version"}'); exit 0 }
if ($mode -eq 'status-ok') { [Console]::Out.WriteLine('armed=False isPlaying=False compiling=False jobRunning=False restorePending=False leaveInPlayMode=False runId=<none> latest=idle gameManagers=0'); exit 0 }
if ($mode -eq 'status-bad') { [Console]::Out.WriteLine('armed=False compiling=False jobRunning=False restorePending=False leaveInPlayMode=False runId=<none> latest=idle'); exit 0 }
if ($mode -eq 'selfcheck-ok' -or $mode -eq 'selfcheck-nowrite') {
    if ($mode -eq 'selfcheck-ok') {
        $target = Join-Path ([string]$env:ORCH_RECIPE_FAKE_PROJECT_DIR) 'artifacts\playtest\selfcheck.txt'
        $null = New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force
        [IO.File]::WriteAllText($target, 'failures=0' + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
    }
    [Console]::Out.WriteLine('SelfCheck failures=0 -> A:\Zombera\artifacts\playtest\selfcheck.txt'); exit 0
}
if ($mode -eq 'selfcheck-body-bad') {
    $target = Join-Path ([string]$env:ORCH_RECIPE_FAKE_PROJECT_DIR) 'artifacts\playtest\selfcheck.txt'
    $null = New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force
    [IO.File]::WriteAllText($target, 'failures=2' + "`r`n", (New-Object System.Text.UTF8Encoding($false)))
    [Console]::Out.WriteLine('SelfCheck failures=0 -> A:\Zombera\artifacts\playtest\selfcheck.txt'); exit 0
}
if ($mode -eq 'selfcheck-bad') { [Console]::Out.WriteLine('SelfCheck failures=2 -> A:\Zombera\artifacts\playtest\selfcheck.txt'); exit 0 }
if ($mode -eq 'selfcheck-malformed') { [Console]::Out.WriteLine('SelfCheck failures=zero -> A:\Zombera\artifacts\playtest\selfcheck.txt'); exit 0 }
if ($mode -eq 'selfcheck-missing') { [Console]::Out.WriteLine('all checks completed'); exit 0 }
if ($mode -like 'blender-*') {
    $inputDir = $null; $report = $null; $expectedCount = 0; $expectedFaces = 0
    for ($i = 0; $i -lt $args.Count; $i++) {
        if ($args[$i] -eq '--dir') { $inputDir = [string]$args[$i + 1] }
        elseif ($args[$i] -eq '--report') { $report = [string]$args[$i + 1] }
        elseif ($args[$i] -eq '--expected-count') { $expectedCount = [int]$args[$i + 1] }
        elseif ($args[$i] -eq '--expected-faces') { $expectedFaces = [int]$args[$i + 1] }
    }
    if ($mode -eq 'blender-missing') { exit 0 }
    if ($mode -eq 'blender-malformed') { [IO.File]::WriteAllText($report, '{not-json', (New-Object System.Text.UTF8Encoding($false))); exit 0 }
    $files = @(Get-ChildItem -LiteralPath $inputDir -Filter '*_Retopo.fbx' -File | Sort-Object Name)
    $rows = @()
    foreach ($f in $files) {
        $poly = if ($expectedFaces -gt 0) { $expectedFaces } else { 10 }
        $rows += [pscustomobject]@{ name = $f.Name; verts = 8; polys = $poly; weighted = 8; groups = 2; bones = 3; bound = $true; uv = $true; base = 'body_basecolor.png'; base_packed = $true; rough = $null; normal = $null }
    }
    if ($mode -eq 'blender-badrow' -and $rows.Count -gt 0) { $rows[0].weighted = 7 }
    if ($mode -eq 'blender-badexpectedfaces' -and $rows.Count -gt 0) { $rows[0].polys = 9 }
    if ($mode -eq 'blender-count' -and $rows.Count -gt 0) { $rows = @($rows | Select-Object -First ($rows.Count - 1)) }
    $generated = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ')
    if ($mode -eq 'blender-stale') { $generated = '2000-01-01T00:00:00.000Z' }
    $declaredExpected = if ($expectedCount -gt 0) { $expectedCount } else { $files.Count }
    $facesValue = if ($expectedFaces -gt 0) { $expectedFaces } else { $null }
    $doc = [ordered]@{
        schema = 'orch.recipe.blender-fbx-audit/1'; generatedUtc = $generated
        inputCount = $files.Count; expectedCount = $declaredExpected; expectedFaces = $facesValue
        files = @($rows)
        checks = [ordered]@{ allFilesPassed = $true; expectedCount = $true; expectedFaces = $true }
        limitations = @()
    }
    [IO.File]::WriteAllText($report, ($doc | ConvertTo-Json -Depth 8), (New-Object System.Text.UTF8Encoding($false)))
    exit 0
}
[Console]::Error.WriteLine('unknown fake mode'); exit 99
'@
    [IO.File]::WriteAllText($fake, $body, (New-Object Text.UTF8Encoding($false)))
    return $fake
}
function New-NodeFake([string] $Dir) {
    $fake = Assert-TestPath (Join-Path $Dir 'fake-native.js')
    $body = @'
const fs = require('fs');
const path = require('path');
const dir = process.env.ORCH_RECIPE_FAKE_DIR;
const args = process.argv.slice(2);
fs.writeFileSync(path.join(dir, 'argv.json'), JSON.stringify(args));
if (!args.includes('--background')) {
  process.stdout.write(JSON.stringify({ result: '6000.3.10f1' }));
  process.exit(0);
}
const value = name => { const i = args.indexOf(name); return i >= 0 ? args[i + 1] : null; };
const inputDir = value('--dir');
const report = value('--report');
const expectedFaces = Number(value('--expected-faces') || 0);
const expectedCount = Number(value('--expected-count') || 0);
const files = fs.readdirSync(inputDir).filter(n => n.toLowerCase().endsWith('_retopo.fbx')).sort();
const rows = files.map(n => ({ name: n, verts: 8, polys: expectedFaces || 10, weighted: 8, groups: 2,
  bones: 3, bound: true, uv: true, base: 'body.png', base_packed: true, rough: null, normal: null }));
const doc = { schema: 'orch.recipe.blender-fbx-audit/1', generatedUtc: new Date().toISOString(),
  inputCount: rows.length, expectedCount: expectedCount || rows.length, expectedFaces: expectedFaces || null,
  files: rows, checks: { allFilesPassed: true, expectedCount: true, expectedFaces: true }, limitations: [] };
fs.writeFileSync(report, JSON.stringify(doc));
'@
    [IO.File]::WriteAllText($fake, $body, (New-Object Text.UTF8Encoding($false)))
    return $fake
}
function Invoke-Recipe([string[]] $RecipeArgs, [string] $Fake, [string] $Mode, [string] $FakeDir, [hashtable] $ExtraVars = @{}) {
    $all = @($RecipeArgs)
    if ($all -contains 'Run' -and -not ($all -contains '-TestExecutorPath')) {
        if ([string]::IsNullOrWhiteSpace($Fake)) { throw 'Invoke-Recipe: Run without a test executor' }
        $full = Assert-TestPath $Fake
        if (-not (Test-Path -LiteralPath $full)) { throw "Invoke-Recipe: test executor not found: $full" }
        $all += @('-TestExecutorPath', $full)
    }
    $vars = @{ ORCH_RECIPE_FAKE_MODE = $Mode; ORCH_RECIPE_FAKE_DIR = $FakeDir }
    foreach ($k in $ExtraVars.Keys) { $vars[$k] = $ExtraVars[$k] }
    return Invoke-Host (@($recipeExe) + $all) $vars
}
function Read-Result([string] $Out) { return ($Out | ConvertFrom-Json) }
function New-FbxDir([string] $Root, [int] $Count = 2) {
    $dir = Assert-TestPath (Join-Path $Root 'fbx assets')
    $null = New-Item -ItemType Directory -Path $dir -Force
    for ($i = 0; $i -lt $Count; $i++) { [IO.File]::WriteAllText((Join-Path $dir ("item$i`_Retopo.fbx")), 'fake-fbx', (New-Object Text.UTF8Encoding($false))) }
    return $dir
}
function New-TestLink([string] $Path, [string] $Target, [string] $Kind) {
    $full = Assert-TestPath $Path; $t = [IO.Path]::GetFullPath($Target).TrimEnd('\')
    if ($t.Equals($labRoot, [StringComparison]::OrdinalIgnoreCase) -or $t.StartsWith($labRoot + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "link target is inside the lab: $t" }
    if ($full.TrimEnd('\').StartsWith($t + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "link target is an ancestor of the link: $t" }
    $null = New-Item -ItemType $Kind -Path $full -Target $t -ErrorAction SilentlyContinue
    if (-not (Test-Path -LiteralPath $full)) { return $false }
    $script:testLinks += $full; return $true
}
function Remove-TestLink([string] $Path) {
    try { $attrs = [IO.File]::GetAttributes($Path) } catch { return }
    if (($attrs -band [IO.FileAttributes]::ReparsePoint) -eq 0) { return }
    if (($attrs -band [IO.FileAttributes]::Directory) -ne 0) { [IO.Directory]::Delete($Path, $false) } else { [IO.File]::Delete($Path) }
}
function Get-ReparsePoints([string] $Root) {
    $found = @()
    foreach ($i in @(Get-ChildItem -LiteralPath $Root -Force -ErrorAction SilentlyContinue)) {
        if (($i.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { $found += $i.FullName } elseif ($i.PSIsContainer) { $found += @(Get-ReparsePoints $i.FullName) }
    }
    return $found
}
function Remove-TestLinks {
    foreach ($path in @($script:testLinks)) { Remove-TestLink $path }; $script:testLinks = @()
    if ((Test-Path -LiteralPath $linkRoot) -and (([IO.File]::GetAttributes($linkRoot)) -band [IO.FileAttributes]::ReparsePoint) -eq 0 -and -not @(Get-ReparsePoints $linkRoot)) { Remove-Item -LiteralPath $linkRoot -Recurse -Force }
    if ((Test-Path -LiteralPath $linkBase) -and -not @(Get-ChildItem -LiteralPath $linkBase -Force)) { Remove-Item -LiteralPath $linkBase -Force }
}
trap { Remove-TestLinks; throw $_ }

Write-Host '1: List and Plan start no process'
$r = Invoke-Host @($recipeExe, 'List')
Check 'List exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
$catalogIds = @((Get-Content -LiteralPath (Join-Path $labRoot 'scripts\orch\recipes\catalog.json') -Raw | ConvertFrom-Json).recipes | ForEach-Object { [string]$_.id } | Sort-Object)
$listedIds = @($r.out -split "`n" | ForEach-Object { if ($_ -match '^([A-Za-z][A-Za-z0-9.-]*)\s+kind=') { $Matches[1] } } | Sort-Object)
Check 'List has all catalog recipes' (($catalogIds -join ',') -eq ($listedIds -join ',')) $r.out
Check 'List declares the known SelfCheck project output' ($r.out -match 'known project output: A:\\Zombera\\artifacts\\playtest\\selfcheck\.txt') $r.out
$case = New-Case 'plan'; $fake = New-Fake $case
$r = Invoke-Recipe @('Plan', '-Recipe', 'unity.editor-version') $fake '' $case
Check 'Plan exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
$plan = Read-Result $r.out
Check 'Plan has no process exit' ($plan.status -eq 'planned' -and $null -eq $plan.processExit) $r.out
Check 'Plan argv pins project path' (($plan.argv -join '|') -match '--project-path\|A:\\Zombera') ($plan.argv -join '|')
Check 'Plan ran no fake' (-not (Test-Path (Join-Path $case 'fake-ran.txt')))
$case = New-Case 'plan-blender'; $fake = New-Fake $case; $fbx = New-FbxDir $case
$r = Invoke-Recipe @('Plan', '-Recipe', 'blender.fbx-audit', '-InputDir', $fbx) $fake '' $case
$plan = Read-Result $r.out
Check 'Blender Plan exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
Check 'Blender argv has one -- separator' ((($plan.argv -join ' ') -split ' -- ').Count -eq 2) ($plan.argv -join '|')
Check 'Blender Plan ran no fake' (-not (Test-Path (Join-Path $case 'fake-ran.txt')))
$r = Invoke-Host @($recipeExe, 'Plan', '-Recipe', 'unity.harness-selfcheck')
$plan = Read-Result $r.out
Check 'SelfCheck Plan declares its known project artifact' ([string]$plan.projectOutputs[0].path -eq 'A:\Zombera\artifacts\playtest\selfcheck.txt') ($plan | ConvertTo-Json -Compress)

Write-Host '1b: native Node argv keeps the Blender -- separator and space-containing paths'
$case = New-Store 'argv-native'; $nodeFake = New-NodeFake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-TestExecutorPath', $nodeFake, '-Json') $nodeFake '' $case
$argv = Get-Content (Join-Path $case 'argv.json') -Raw | ConvertFrom-Json
Check 'native Unity run passes' ($r.exit -eq 0) "exit=$($r.exit) $($r.err)"
Check 'native Unity argv is exact' (($argv.Count -eq 5) -and $argv[0] -eq 'command' -and $argv[1] -eq 'eval' -and $argv[2] -eq 'return UnityEngine.Application.unityVersion;' -and $argv[3] -eq '--project-path' -and $argv[4] -eq 'A:\Zombera') ($argv -join '|')
$case = New-Store 'argv-native-blender'; $nodeFake = New-NodeFake $case; Book-And-Go $case 'b1' 'blender' 'bob'; $fbx = New-FbxDir $case
$r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', $fbx, '-StateRoot', $case, '-Slot', 'b1', '-TestExecutorPath', $nodeFake, '-Json') $nodeFake '' $case
$argv = Get-Content (Join-Path $case 'argv.json') -Raw | ConvertFrom-Json
$adapter = Join-Path $labRoot 'scripts\blender\OrchRecipeBlenderAudit.py'
Check 'native Blender run passes' ($r.exit -eq 0) "exit=$($r.exit) $($r.err) $($r.out)"
Check 'native Blender argv keeps one bare --' (($argv.Count -eq 10) -and $argv[0] -eq '--background' -and $argv[1] -eq '--factory-startup' -and $argv[2] -eq '--disable-autoexec' -and $argv[3] -eq '--python' -and $argv[4] -eq $adapter -and $argv[5] -eq '--' -and $argv[6] -eq '--dir' -and $argv[7] -eq $fbx -and $argv[8] -eq '--report') ($argv -join '|')
Check 'native Blender report path is inside the private run' ([string]$argv[9] -match '(?i)\\artifacts\\orch-recipes\\[0-9a-f-]{36}\\blender-audit\.json$') $argv[9]

Write-Host '2: strict gates close the legacy status/list exemption'
$case = New-Case 'gate-nostore'; $fake = New-Fake $case
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-status', '-StateRoot', $case, '-Slot', 'e1', '-Json') $fake 'status-ok' $case
Check 'missing store blocks status with 6' ($r.exit -eq 6 -and (Read-Result $r.out).errorCode -eq 'store') "exit=$($r.exit) $($r.out)"
Check 'missing store ran no fake' (-not (Test-Path (Join-Path $case 'fake-ran.txt')))
$case = New-Store 'gate-corrupt'; $fake = New-Fake $case
[IO.File]::AppendAllText((Join-Path $case 'events.jsonl'), 'not-json' + "`n", (New-Object Text.UTF8Encoding($false)))
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-Json') $fake 'version-ok' $case
Check 'corrupt store blocks with 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.out)"
$case = New-Store 'gate-wrongslot'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-status', '-StateRoot', $case, '-Slot', 'nope', '-Json') $fake 'status-ok' $case
Check 'wrong slot blocks with 6' ($r.exit -eq 6 -and (Read-Result $r.out).errorCode -eq 'editor') "exit=$($r.exit) $($r.out)"
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-status', '-StateRoot', $case, '-Json') $fake 'status-ok' $case
Check 'missing slot blocks status with 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.out)"
$case = New-Store 'gate-wrongkind'; $fake = New-Fake $case; Book-And-Go $case 'b1' 'blender' 'bob'
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'b1', '-Json') $fake 'version-ok' $case
Check 'Unity recipe rejects a blender booking with 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.out)"
$r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', (New-FbxDir $case), '-StateRoot', $case, '-Slot', 'b1', '-Json') $fake 'blender-ok' $case
Check 'blender recipe accepts its own blender holder' ($r.exit -eq 0) "exit=$($r.exit) $($r.out) $($r.err)"
$case = New-Store 'gate-hold'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'; Set-Hold $case 'editor'
foreach ($recipe in @('unity.editor-version', 'unity.harness-status', 'unity.harness-selfcheck')) {
    $r = Invoke-Recipe @('Run', '-Recipe', $recipe, '-StateRoot', $case, '-Slot', 'e1', '-Json') $fake 'version-ok' $case
    Check "hold editor blocks $recipe with 6" ($r.exit -eq 6 -and -not (Test-Path (Join-Path $case 'fake-ran.txt'))) "exit=$($r.exit) $($r.out)"
}
Check 'public blocked result omits the raw hold reason' (-not $r.out.Contains('test hold')) ($r.out)
$case = New-Store 'gate-bridge'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'; Set-Hold $case 'bridge-launch'
foreach ($recipe in @('unity.editor-version', 'unity.harness-status', 'unity.harness-selfcheck')) {
    $r = Invoke-Recipe @('Run', '-Recipe', $recipe, '-StateRoot', $case, '-Slot', 'e1', '-Json') $fake 'version-ok' $case
    Check "hold bridge-launch blocks $recipe with 6" ($r.exit -eq 6 -and (Read-Result $r.out).errorCode -eq 'bridge-launch' -and -not (Test-Path (Join-Path $case 'fake-ran.txt'))) "exit=$($r.exit) $($r.out)"
}
$case = New-Store 'gate-blender-hold'; $fake = New-Fake $case; Book-And-Go $case 'b1' 'blender' 'bob'; Set-Hold $case 'blender'
$r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', (New-FbxDir $case), '-StateRoot', $case, '-Slot', 'b1', '-Json') $fake 'blender-ok' $case
Check 'hold blender blocks the blender recipe' ($r.exit -eq 6 -and (Read-Result $r.out).errorCode -eq 'blender') "exit=$($r.exit) $($r.out)"

Write-Host '2b: a test-state store without a fake executor refuses before any process'
$case = New-Store 'noexec-editor'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Host @($recipeExe, 'Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-Json')
Check 'editor test store without fake exits 3' ($r.exit -eq 3 -and $r.err -match 'requires an explicit -TestExecutorPath') "exit=$($r.exit) $($r.err)"
Check 'editor test store without fake ran nothing' (-not (Test-Path (Join-Path $case 'fake-ran.txt')))
$case = New-Store 'noexec-blender'; $fake = New-Fake $case; Book-And-Go $case 'b1' 'blender' 'bob'; $fbx = New-FbxDir $case
$r = Invoke-Host @($recipeExe, 'Run', '-Recipe', 'blender.fbx-audit', '-InputDir', $fbx, '-StateRoot', $case, '-Slot', 'b1', '-Json')
Check 'blender test store without fake exits 3' ($r.exit -eq 3 -and $r.err -match 'requires an explicit -TestExecutorPath') "exit=$($r.exit) $($r.err)"
Check 'blender test store without fake ran nothing' (-not (Test-Path (Join-Path $case 'fake-ran.txt')))

Write-Host '3: parameters and paths fail closed'
$case = New-Store 'paths'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Recipe @('Run', '-Recipe', 'nope.recipe', '-StateRoot', $case, '-Slot', 'e1') $fake 'version-ok' $case
Check 'unknown recipe exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-ExpectedFaces', '10', '-StateRoot', $case, '-Slot', 'e1') $fake 'version-ok' $case
Check 'unknown parameter exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
$r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', 'relative\fbx', '-StateRoot', $case, '-Slot', 'e1') $fake 'blender-ok' $case
Check 'relative input exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-LabRoot', 'A:\Zombera') $fake 'version-ok' $case
Check 'LabRoot outside ZomberaTemp exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-Report', 'C:\x.json') $fake 'version-ok' $case
Check 'caller output destination is an unknown option' ($r.exit -eq 3) "exit=$($r.exit) $($r.err)"
$labTarget = Join-Path $linkRoot 'lab-root'; $null = New-Item -ItemType Directory -Path $labTarget -Force; $junction = Assert-TestPath (Join-Path $case 'lab-junction')
if (New-TestLink $junction $labTarget 'Junction') {
    try {
        $r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-LabRoot', $junction) $fake 'version-ok' $case
        Check 'junction LabRoot exits 3' ($r.exit -eq 3 -and $r.err -match 'reparse point is not allowed') "exit=$($r.exit) $($r.err)"
    } finally { Remove-TestLink $junction }
} else { Check 'junction LabRoot test skipped (no junction permission)' $true }
$case = New-Store 'input-links'; $fake = New-Fake $case; Book-And-Go $case 'b1' 'blender' 'bob'; $fbx = New-FbxDir $case
$outside = Join-Path $linkRoot 'outside.fbx'; [IO.File]::WriteAllText($outside, 'fake-fbx', (New-Object Text.UTF8Encoding($false)))
$link = Assert-TestPath (Join-Path $fbx 'linked_Retopo.fbx')
if (New-TestLink $link $outside 'SymbolicLink') {
    try {
        $r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', $fbx, '-StateRoot', $case, '-Slot', 'b1') $fake 'blender-ok' $case
        Check 'linked FBX file input exits 3' ($r.exit -eq 3 -and $r.err -match 'linked input is not allowed in InputDir') "exit=$($r.exit) $($r.err)"
    } finally { Remove-TestLink $link }
} else { Check 'linked FBX file input test skipped (no symlink permission)' $true }
$fbxTarget = Join-Path $linkRoot 'fbx assets'; $null = New-Item -ItemType Directory -Path $fbxTarget -Force
foreach ($n in 'item0_Retopo.fbx', 'item1_Retopo.fbx') { [IO.File]::WriteAllText((Join-Path $fbxTarget $n), 'fake-fbx', (New-Object Text.UTF8Encoding($false))) }
$junctionInput = Assert-TestPath (Join-Path $case 'linked-fbx-dir')
if (New-TestLink $junctionInput $fbxTarget 'Junction') {
    try {
        $r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', $junctionInput, '-StateRoot', $case, '-Slot', 'b1') $fake 'blender-ok' $case
        Check 'junction FBX input directory exits 3' ($r.exit -eq 3 -and $r.err -match 'reparse point is not allowed') "exit=$($r.exit) $($r.err)"
    } finally { Remove-TestLink $junctionInput }
} else { Check 'junction FBX input test skipped (no junction permission)' $true }

Write-Host '4: exit 0 with bad semantics fails'
$case = New-Store 'semantics'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$proj = Assert-TestPath (Join-Path $case 'project-artifacts'); $null = New-Item -ItemType Directory -Path $proj -Force
$cases = @(
    @('unity.editor-version', 'version-bad', 'version'),
    @('unity.harness-status', 'status-bad', 'status'),
    @('unity.harness-selfcheck', 'selfcheck-bad', 'selfcheck'),
    @('unity.harness-selfcheck', 'selfcheck-malformed', 'selfcheck'),
    @('unity.harness-selfcheck', 'selfcheck-missing', 'selfcheck')
)
foreach ($c in $cases) {
    $list = @('Run', '-Recipe', $c[0], '-StateRoot', $case, '-Slot', 'e1', '-Json')
    if ($c[0] -eq 'unity.harness-selfcheck') { $list += @('-TestProjectArtifactRoot', $proj) }
    $r = Invoke-Recipe $list $fake $c[1] $case @{ ORCH_RECIPE_FAKE_PROJECT_DIR = $proj }
    $res = Read-Result $r.out
    Check "$($c[0]) $($c[1]) fails" ($r.exit -eq 1 -and $res.status -eq 'failed' -and $res.errorCode -eq $c[2]) "exit=$($r.exit) $($r.out)"
}
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-selfcheck', '-StateRoot', $case, '-Slot', 'e1', '-TestProjectArtifactRoot', $proj, '-Json') $fake 'selfcheck-ok' $case @{ ORCH_RECIPE_FAKE_PROJECT_DIR = $proj }
$res = Read-Result $r.out
Check 'selfcheck passes only with its fresh project artifact' ($r.exit -eq 0 -and $res.projectOutput.exists -and $res.projectOutput.fresh -and $res.projectOutput.snapshot) "exit=$($r.exit) $($r.out)"
Check 'selfcheck snapshot is inside the private run' ((Test-Path $res.projectOutput.snapshot) -and $res.projectOutput.snapshot.StartsWith($res.artifacts.runDir, [StringComparison]::OrdinalIgnoreCase)) $res.projectOutput
$priorPath = Join-Path $proj 'artifacts\playtest\selfcheck.txt'
[IO.File]::WriteAllText($priorPath, 'PRIOR-REPORT', (New-Object Text.UTF8Encoding($false)))
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-selfcheck', '-StateRoot', $case, '-Slot', 'e1', '-TestProjectArtifactRoot', $proj, '-Json') $fake 'selfcheck-ok' $case @{ ORCH_RECIPE_FAKE_PROJECT_DIR = $proj }
$res = Read-Result $r.out
Check 'prior SelfCheck report is backed up before execution' ($r.exit -eq 0 -and $res.projectOutputBackup.existed -and (Get-Content $res.projectOutputBackup.backup -Raw) -eq 'PRIOR-REPORT') "exit=$($r.exit) $($r.out)"
Check 'prior backup records a sha256' ([string]$res.projectOutputBackup.sha256 -match '^[0-9a-f]{64}$') $res.projectOutputBackup
$case = New-Store 'selfcheck-unsafe'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$projUnsafe = Assert-TestPath (Join-Path $case 'project-artifacts'); $null = New-Item -ItemType Directory -Path $projUnsafe -Force
$unsafePrior = Join-Path $projUnsafe 'artifacts\playtest\selfcheck.txt'
$null = New-Item -ItemType Directory -Path (Split-Path $unsafePrior -Parent) -Force
[IO.File]::WriteAllBytes($unsafePrior, (New-Object byte[] 1048577))
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-selfcheck', '-StateRoot', $case, '-Slot', 'e1', '-TestProjectArtifactRoot', $projUnsafe, '-Json') $fake 'selfcheck-ok' $case @{ ORCH_RECIPE_FAKE_PROJECT_DIR = $projUnsafe }
$res = Read-Result $r.out
Check 'unsafe prior SelfCheck artifact fails before process' ($r.exit -eq 1 -and $res.errorCode -eq 'selfcheck-backup') "exit=$($r.exit) $($r.out)"
Check 'unsafe prior artifact ran no fake' (-not (Test-Path (Join-Path $case 'fake-ran.txt')))
$case = New-Store 'selfcheck-unwritten'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$projUnwritten = Assert-TestPath (Join-Path $case 'project-artifacts'); $null = New-Item -ItemType Directory -Path $projUnwritten -Force
$unwritten = Join-Path $projUnwritten 'artifacts\playtest\selfcheck.txt'
$null = New-Item -ItemType Directory -Path (Split-Path $unwritten -Parent) -Force
[IO.File]::WriteAllText($unwritten, 'failures=0' + "`r`n", (New-Object Text.UTF8Encoding($false)))
(Get-Item -LiteralPath $unwritten).LastWriteTimeUtc = [DateTime]::UtcNow.AddSeconds(30)
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-selfcheck', '-StateRoot', $case, '-Slot', 'e1', '-TestProjectArtifactRoot', $projUnwritten, '-Json') $fake 'selfcheck-nowrite' $case @{ ORCH_RECIPE_FAKE_PROJECT_DIR = $projUnwritten }
$res = Read-Result $r.out
Check 'fresh but unwritten prior report fails' ($r.exit -eq 1 -and $res.errorCode -eq 'selfcheck-output') "exit=$($r.exit) $($r.out)"
$case = New-Store 'selfcheck-body'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$projBody = Assert-TestPath (Join-Path $case 'project-artifacts'); $null = New-Item -ItemType Directory -Path $projBody -Force
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-selfcheck', '-StateRoot', $case, '-Slot', 'e1', '-TestProjectArtifactRoot', $projBody, '-Json') $fake 'selfcheck-body-bad' $case @{ ORCH_RECIPE_FAKE_PROJECT_DIR = $projBody }
$res = Read-Result $r.out
Check 'contradictory failures body fails even with marker 0' ($r.exit -eq 1 -and $res.errorCode -eq 'selfcheck-output') "exit=$($r.exit) $($r.out)"
$projNow = Assert-TestPath (Join-Path $case 'project-artifacts-nowrite'); $null = New-Item -ItemType Directory -Path $projNow -Force
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.harness-selfcheck', '-StateRoot', $case, '-Slot', 'e1', '-TestProjectArtifactRoot', $projNow, '-Json') $fake 'selfcheck-nowrite' $case @{ ORCH_RECIPE_FAKE_PROJECT_DIR = $projNow }
$res = Read-Result $r.out
Check 'selfcheck marker 0 with no written artifact fails' ($r.exit -eq 1 -and $res.errorCode -eq 'selfcheck-output') "exit=$($r.exit) $($r.out)"
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-Json') $fake 'exit7' $case
$res = Read-Result $r.out
Check 'nonzero exit fails even with no semantic run' ($r.exit -eq 1 -and $res.errorCode -eq 'process-exit') "exit=$($r.exit) $($r.out)"
Check 'failed evidence is retained' ((Test-Path $res.artifacts.stdout) -and (Test-Path $res.artifacts.stderr)) $res.artifacts
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-Json') $fake 'bigout' $case
$res = Read-Result $r.out
Check 'stdout overflow fails generically' ($r.exit -eq 1 -and $res.errorCode -eq 'output-overflow') "exit=$($r.exit) $($res.errorCode)"
Check 'overflow summary is small' ($r.out.Length -lt 20000) "len=$($r.out.Length)"
$streams = Get-Content (Join-Path $res.artifacts.runDir 'streams.json') -Raw | ConvertFrom-Json
Check 'stream evidence records overflow' ([bool]$streams.stdoutOverflow -and [long]$streams.stdoutBytes -gt 2097152) ($streams | ConvertTo-Json -Compress)

Write-Host '5: Blender report failures and expected values'
$case = New-Store 'blender-reports'; $fake = New-Fake $case; Book-And-Go $case 'b1' 'blender' 'bob'; $fbx = New-FbxDir $case
$blenderCases = @(
    @('blender-ok', 0, ''),
    @('blender-badrow', 1, 'report-validation'),
    @('blender-malformed', 1, 'report-json'),
    @('blender-missing', 1, 'report-missing'),
    @('blender-stale', 1, 'report-validation'),
    @('blender-count', 1, 'report-validation')
)
foreach ($c in $blenderCases) {
    $r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', $fbx, '-StateRoot', $case, '-Slot', 'b1', '-Json') $fake $c[0] $case
    $res = Read-Result $r.out
    Check "$($c[0]) status/exit" ($r.exit -eq $c[1] -and ($c[1] -eq 0 -or $res.status -eq 'failed')) "exit=$($r.exit) $($r.out)"
    if ($c[2]) { Check "$($c[0]) errorCode $($c[2])" ($res.errorCode -eq $c[2]) "got=$($res.errorCode) $($r.out)" }
}
$r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', $fbx, '-ExpectedFaces', '10', '-StateRoot', $case, '-Slot', 'b1', '-Json') $fake 'blender-badexpectedfaces' $case
Check 'expected faces mismatch fails' ($r.exit -eq 1) "exit=$($r.exit) $($r.out)"
$r = Invoke-Recipe @('Run', '-Recipe', 'blender.fbx-audit', '-InputDir', $fbx, '-ExpectedCount', '3', '-StateRoot', $case, '-Slot', 'b1', '-Json') $fake 'blender-ok' $case
Check 'expected count mismatch fails' ($r.exit -eq 1) "exit=$($r.exit) $($r.out)"

Write-Host '6: timeout and identity safety'
$case = New-Store 'timeout'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-TestTimeoutSeconds', '1', '-Json') $fake 'sleep' $case
$res = Read-Result $r.out
Check 'timeout returns 124' ($r.exit -eq 124 -and $res.status -eq 'timed-out') "exit=$($r.exit) $($r.out)"
Check 'timeout stopped its own verified tree' ([bool]$res.stop.Attempted -and $res.stop.Result -eq 'stopped') ($res.stop | ConvertTo-Json -Compress)
$pidFile = Join-Path $case 'pid.txt'
if (Test-Path -LiteralPath $pidFile) {
    $childPid = [int](Get-Content -LiteralPath $pidFile -Raw)
    Start-Sleep -Milliseconds 250
    $alive = Get-Process -Id $childPid -ErrorAction SilentlyContinue
    Check 'timeout actually stopped the fake-owned process' ($null -eq $alive) "pid=$childPid"
}
$case = New-Store 'timeout-missing'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-TestTimeoutSeconds', '1', '-TestIdentity', 'missing', '-Json') $fake 'sleep' $case
$res = Read-Result $r.out
Check 'missing identity returns 124' ($r.exit -eq 124) "exit=$($r.exit) $($r.out)"
Check 'missing identity performs no unsafe stop' ((-not [bool]$res.stop.Attempted) -and $res.stop.Result -eq 'unsafe-stop-skipped') ($res.stop | ConvertTo-Json -Compress)
$case = New-Store 'timeout-mismatch'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-TestTimeoutSeconds', '1', '-TestIdentity', 'mismatch', '-Json') $fake 'sleep' $case
$res = Read-Result $r.out
Check 'mismatched identity performs no unsafe stop' ($r.exit -eq 124 -and -not [bool]$res.stop.Attempted) ($res.stop | ConvertTo-Json -Compress)

Write-Host '7: run record truth'
$case = New-Store 'record'; $fake = New-Fake $case; Book-And-Go $case 'e1' 'editor' 'alice'
$r = Invoke-Recipe @('Run', '-Recipe', 'unity.editor-version', '-StateRoot', $case, '-Slot', 'e1', '-Json') $fake 'version-ok' $case
$res = Read-Result $r.out
$runDir = [string]$res.artifacts.runDir
Check 'passed run lives under the lab artifact root' ($runDir -match '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*\\artifacts\\orch-recipes\\[0-9a-f-]{36}$') $runDir
Check 'start/end are ISO UTC' ($res.startUtc -match 'Z$' -and $res.endUtc -match 'Z$') "$($res.startUtc) $($res.endUtc)"
Check 'durations are truthful and separated' ([int]$res.durationMs -ge [int]$res.processDurationMs -and [int]$res.validationDurationMs -ge 0 -and [int]$res.processDurationMs -gt 0) ($res | ConvertTo-Json -Compress)
Check 'plan hash is unchanged' ($res.planUnchanged -and $res.planSha256Before -eq $res.planSha256After) ($res.planSha256Before)
Check 'artifacts are inside the run directory' ((Test-Path $res.artifacts.plan) -and (Test-Path $res.artifacts.result) -and (Test-Path $res.artifacts.stdout) -and (Test-Path $res.artifacts.streams)) $res.artifacts
Remove-TestLinks; $left = @(Get-ReparsePoints $runRoot)
Check 'no links left behind in the run root' ($left.Count -eq 0) ($left -join '; ')
Check 'link-target dir removed' (-not (Test-Path -LiteralPath $linkRoot)) $linkRoot

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
