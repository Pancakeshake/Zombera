# Test-OrchAsset.ps1 - fake-only tests for the asset wrapper and its on-disk checks.
# Every store, report, executor and run directory lives under this lab's test-state.
[CmdletBinding()]
param()
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$ErrorActionPreference = 'Stop'

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = Join-Path $labRoot 'test-state'
$runRoot = Join-Path $testState ('asset-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$repoFixture = Join-Path $runRoot 'repo'
$null = New-Item -ItemType Directory -Path $runRoot -Force
$null = New-Item -ItemType Directory -Path $repoFixture -Force
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$script:passes = 0
$script:failures = 0

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function New-Case([string] $Name) {
    $dir = Join-Path $runRoot $Name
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
function New-Store([string] $Name) { return (New-Case $Name) }
function Book-And-Go([string] $Root, [string] $Id, [string] $Kind) {
    Add-TestEvent $Root 'queue.book' @{ id = $Id; owner = 'tester'; kind = $Kind; booking = 'fake.json' }
    Add-TestEvent $Root 'queue.go' @{ id = $Id }
}

. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchGateCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\tools\OrchToolStreamCapture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipePaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeGate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeProcess.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchAsset.ps1')

$fake = Join-Path $runRoot 'fake.ps1'
$fakeBody = @'
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$argvLine = ($args -join ' ')
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'fake-argv.txt'), $argvLine, $utf8)
$fixture = [string]$env:ORCH_ASSET_TEST_FIXTURE
if ($fixture) {
    $jobs = Join-Path $fixture 'artifacts\jobs'
    $regen = Join-Path $fixture 'artifacts\house-interior\regen'
    [void][IO.Directory]::CreateDirectory($jobs)
    [void][IO.Directory]::CreateDirectory($regen)
    [IO.File]::WriteAllText((Join-Path $jobs 'last-job.txt'), "job=house regenerate in place`r`nrunning=false`r`nok=true`r`nerror=", $utf8)
    [IO.File]::WriteAllText((Join-Path $regen 'regenerate-report.txt'), 'result=ok', $utf8)
}
$code = 0
if ($env:ORCH_ASSET_FAKE_EXIT) { $code = [int]$env:ORCH_ASSET_FAKE_EXIT }
exit $code
'@
[IO.File]::WriteAllText($fake, $fakeBody, (New-Object Text.UTF8Encoding($false)))

$savedDefault = $env:ORCH_TEST_DEFAULT_ROOT
$env:ORCH_TEST_DEFAULT_ROOT = (New-Case 'default-store')
function Invoke-OrchAssetCli([string[]] $Arguments, [hashtable] $Environment = @{}) {
    $saved = @{}
    foreach ($key in $Environment.Keys) {
        $saved[$key] = [Environment]::GetEnvironmentVariable($key, 'Process')
        [Environment]::SetEnvironmentVariable($key, [string]$Environment[$key], 'Process')
    }
    $savedErrorAction = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        $out = & $psExe -NoProfile -ExecutionPolicy Bypass -File $orch @Arguments 2>&1
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $savedErrorAction
        foreach ($key in $saved.Keys) { [Environment]::SetEnvironmentVariable($key, $saved[$key], 'Process') }
    }
    return [pscustomobject]@{ exit = $code; out = (($out | ForEach-Object { [string]$_ }) -join "`n") }
}

Write-Host '1: catalog, fields, eval files and parallelism'
$catalog = Read-OrchAssetCatalog
Check 'catalog has exactly twelve types' (@($catalog.types.PSObject.Properties.Name).Count -eq 12) "count=$(@($catalog.types.PSObject.Properties.Name).Count)"
foreach ($type in @('prop', 'garment', 'house', 'world', 'anim', 'weapon', 'zombie', 'kit-fence', 'kit-fence-barbed', 'kit-wall-rail', 'kit-arch3', 'vehicle')) {
    $entry = $catalog.types.$type
    foreach ($field in @('owner', 'doc', 'kind', 'gate', 'run', 'check', 'params', 'inputs', 'outputs', 'neverDo')) {
        Check "$type has $field" (Test-OrchAssetField $entry $field) ''
    }
    Check "$type declares a check kind" (@($entry.check).Count -gt 0) ''
    foreach ($check in @($entry.check)) { Check "$type check kind is known" ([string]$check.kind -in @('kv', 'json-all', 'json-map-all', 'marker', 'file-glob')) ([string]$check.kind) }
}
Check 'anim is explicitly not wired' ($null -eq $catalog.types.anim.run -and $catalog.types.anim.notWired) ''
$evalDir = Join-Path $labRoot 'scripts\orch\recipes\asset-evals'
Check 'house queued eval exists' ((Get-Content -LiteralPath (Join-Path $evalDir 'house.cs') -Raw) -match 'QueueRegenerateAllInPlace') ''
Check 'house dry-run eval exists' ((Get-Content -LiteralPath (Join-Path $evalDir 'house-dryrun.cs') -Raw) -match 'DryRunRegenerateAllInPlace') ''
Check 'world full eval exists' ((Get-Content -LiteralPath (Join-Path $evalDir 'world.cs') -Raw) -match 'QueueFullRun') ''
Check 'world content eval exists' ((Get-Content -LiteralPath (Join-Path $evalDir 'world-content.cs') -Raw) -match 'QueueContentRun') ''
$propArgv = @(Get-OrchAssetTemplateArgv $catalog.types.prop)
$workers = [array]::IndexOf($propArgv, '--workers')
Check 'prop template fixes --workers 1' ($workers -ge 0 -and $propArgv[$workers + 1] -eq '1') ($propArgv -join '|')
$garmentArgv = @(Get-OrchAssetTemplateArgv $catalog.types.garment)
$jobs = [array]::IndexOf($garmentArgv, '--jobs')
Check 'garment template fixes --jobs 1' ($jobs -ge 0 -and $garmentArgv[$jobs + 1] -eq '1') ($garmentArgv -join '|')
foreach ($type in @('prop', 'garment')) {
    $names = @($catalog.types.$type.params.PSObject.Properties.Name | Where-Object { $_ })
    Check "$type has no workers/jobs parameter" (-not ($names -contains 'workers') -and -not ($names -contains 'jobs')) ($names -join ',')
}

Write-Host '2: list starts no process'
Remove-Item -LiteralPath (Join-Path $runRoot 'fake-argv.txt') -ErrorAction SilentlyContinue
$r = Invoke-OrchAssetCli @('asset', 'list')
Check 'asset list exits 0 and prints twelve types' ($r.exit -eq 0 -and @($r.out -split "`n" | Where-Object { $_ -match '^type=' }).Count -eq 12) "exit=$($r.exit) $($r.out)"
foreach ($type in @('prop', 'garment', 'house', 'world', 'anim', 'weapon', 'zombie', 'kit-fence', 'kit-fence-barbed', 'kit-wall-rail', 'kit-arch3', 'vehicle')) {
    $r = Invoke-OrchAssetCli @('asset', $type, 'list')
    Check "$type list exits 0" ($r.exit -eq 0) "exit=$($r.exit) $($r.out)"
    Check "$type list prints owner, command and check" ($r.out -match 'owner:' -and $r.out -match 'command:' -and $r.out -match 'check:') $r.out
}
Check 'list started no process' (-not (Test-Path -LiteralPath (Join-Path $runRoot 'fake-argv.txt'))) ''
Check 'list wrote no run directory' (-not (Test-Path -LiteralPath (Join-Path $repoFixture 'artifacts\orch-asset'))) ''

Write-Host '3: run without -Execute prints the plan and starts nothing'
$r = Invoke-OrchAssetCli @('asset', 'prop', 'run', '-StateRoot', $runRoot, '-TestRepoRoot', $repoFixture, '-Param', 'stage=D:\Stage', '-Param', 'sourceRoot=D:\Source', '-Param', 'limit=12')
Check 'prop plan exits 0' ($r.exit -eq 0) "exit=$($r.exit) $($r.out)"
Check 'prop plan shows the exact command and gate' ($r.out -match 'command: python scripts/blender/props/run_convert.py' -and $r.out -match '--workers 1' -and $r.out -match 'gate=blender') $r.out
Check 'prop plan says plan only' ($r.out -match 'plan only') $r.out
$r = Invoke-OrchAssetCli @('asset', 'house', 'run', '-StateRoot', $runRoot, '-TestRepoRoot', $repoFixture, '-Param', 'mode=regenerate')
Check 'house plan selects house.cs' ($r.exit -eq 0 -and $r.out -match 'asset-evals/house\.cs' -and $r.out -notmatch 'house-dryrun') "exit=$($r.exit) $($r.out)"
Check 'plan started no process' (-not (Test-Path -LiteralPath (Join-Path $runRoot 'fake-argv.txt'))) ''
Check 'plan wrote no run directory' (-not (Test-Path -LiteralPath (Join-Path $repoFixture 'artifacts\orch-asset'))) ''

Write-Host '4: usage errors are exit 3'
$r = Invoke-OrchAssetCli @('asset', 'nope', 'list')
Check 'unknown type exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'prop', 'nope')
Check 'unknown verb exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'prop', 'run', '-Param', 'nope=1', '-Param', 'stage=D:\Stage', '-Param', 'sourceRoot=D:\Source')
Check 'unknown param exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'prop', 'run', '-Param', 'stage=D:\..\x', '-Param', 'sourceRoot=D:\Source')
Check 'traversal param exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
$control = 'reduce=dec' + [char]1 + 'imate'
$r = Invoke-OrchAssetCli @('asset', 'prop', 'run', '-Param', $control, '-Param', 'stage=D:\Stage', '-Param', 'sourceRoot=D:\Source')
Check 'control character exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'prop', 'run', '-Param', 'workers=1', '-Param', 'stage=D:\Stage', '-Param', 'sourceRoot=D:\Source')
Check 'workers override exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'garment', 'run', '-Param', 'jobs=1', '-Param', 'items=shirt')
Check 'jobs override exits 3' ($r.exit -eq 3) "exit=$($r.exit) $($r.out)"

Write-Host '5: parallelism is forced even if a tampered argv says otherwise'
$forced = @(Set-OrchAssetParallelArgs @('--workers', '8', '--jobs', '4'))
Check 'forced parallel args both become 1' (($forced -join ' ') -eq '--workers 1 --jobs 1') ($forced -join ' ')

Write-Host '6: -Execute without a matching holder exits 6 and starts nothing'
$emptyStore = New-Store 'empty-store'
$blenderStore = New-Store 'blender-store'
Book-And-Go $blenderStore 'b1' 'blender'
$editorStore = New-Store 'editor-store'
Book-And-Go $editorStore 'e1' 'editor'
$r = Invoke-OrchAssetCli @('asset', 'prop', 'run', '-StateRoot', $blenderStore, '-Slot', 'wrong', '-TestRepoRoot', $repoFixture, '-Param', 'stage=D:\Stage', '-Param', 'sourceRoot=D:\Source', '-Execute')
Check 'blender kind without its holder exits 6' ($r.exit -eq 6 -and $r.out -match 'blocked:') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'house', 'run', '-StateRoot', $editorStore, '-Slot', 'b1', '-TestRepoRoot', $repoFixture, '-Execute')
Check 'unity kind without its holder exits 6' ($r.exit -eq 6 -and $r.out -match 'blocked:') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'prop', 'run', '-StateRoot', $emptyStore, '-Slot', 'b1', '-TestRepoRoot', $repoFixture, '-Param', 'stage=D:\Stage', '-Param', 'sourceRoot=D:\Source', '-Execute')
Check 'missing store exits 6' ($r.exit -eq 6) "exit=$($r.exit) $($r.out)"
Check 'blocked runs started no process' (-not (Test-Path -LiteralPath (Join-Path $runRoot 'fake-argv.txt'))) ''

Write-Host '7: check fails on a missing report and passes on a fixture report'
$r = Invoke-OrchAssetCli @('asset', 'prop', 'check', '-StateRoot', $emptyStore, '-TestRepoRoot', $repoFixture)
Check 'missing report fails' ($r.exit -eq 1 -and $r.out -match 'status=fail' -and $r.out -match 'missing') "exit=$($r.exit) $($r.out)"
$progressDir = Join-Path $repoFixture 'artifacts\prop-bake\_pipeline-pilot'
$null = New-Item -ItemType Directory -Path $progressDir -Force
$progress = Join-Path $progressDir 'convert-progress.json'
[IO.File]::WriteAllText($progress, '{"one":{"pass":true,"state":"done"},"two":{"pass":false,"state":"done"}}', (New-Object Text.UTF8Encoding($false)))
$r = Invoke-OrchAssetCli @('asset', 'prop', 'check', '-StateRoot', $emptyStore, '-TestRepoRoot', $repoFixture, '-Param', 'select=one')
Check 'selected map entry passes' ($r.exit -eq 0 -and $r.out -match 'status=pass' -and $r.out -match 'age=') "exit=$($r.exit) $($r.out)"
$r = Invoke-OrchAssetCli @('asset', 'prop', 'check', '-StateRoot', $emptyStore, '-TestRepoRoot', $repoFixture)
Check 'unselected failing map entry fails' ($r.exit -eq 1) "exit=$($r.exit) $($r.out)"
[IO.File]::WriteAllText($progress, '[]', (New-Object Text.UTF8Encoding($false)))
$r = Invoke-OrchAssetCli @('asset', 'prop', 'check', '-StateRoot', $emptyStore, '-TestRepoRoot', $repoFixture)
Check 'empty map fails' ($r.exit -eq 1) "exit=$($r.exit) $($r.out)"
[IO.File]::WriteAllText($progress, '{"one":{"pass":true,"state":"done"}}', (New-Object Text.UTF8Encoding($false)))
$fakeEntry = [pscustomobject]@{ check = @(); slotChecks = @('editor evidence') }
$slotOnly = Invoke-OrchAssetCheck -Entry $fakeEntry -Type 'fake' -RepoRoot $repoFixture -Values @{}
Check 'slot-only check exits 2' ($slotOnly.Data.needsSlot -and $slotOnly.Data.exit -eq 2) ($slotOnly.Data | ConvertTo-Json -Compress)

Write-Host '8: unity run routes the fixed runner to the fake executor'
$env:ORCH_ASSET_TEST_FIXTURE = $repoFixture
$env:ORCH_ASSET_FAKE_EXIT = '1'
$r = Invoke-OrchAssetCli @('asset', 'house', 'run', '-StateRoot', $editorStore, '-Slot', 'e1', '-TestExecutorPath', $fake, '-TestRepoRoot', $repoFixture, '-Execute')
Remove-Item Env:ORCH_ASSET_FAKE_EXIT -ErrorAction SilentlyContinue
Check 'unity run exits 0 when the check passes' ($r.exit -eq 0 -and $r.out -match 'status: passed') "exit=$($r.exit) $($r.out)"
$argvPath = Join-Path $runRoot 'fake-argv.txt'
Check 'fake executor recorded argv' (Test-Path -LiteralPath $argvPath) $argvPath
$argvLine = if (Test-Path -LiteralPath $argvPath) { Get-Content -LiteralPath $argvPath -Raw } else { '' }
Check 'argv uses the fixed queue route' ($argvLine -match '-File scripts/Run-UnityJob\.ps1' -and $argvLine -match '-EvalFile scripts/orch/recipes/asset-evals/house-dryrun\.cs' -and $argvLine -match '-Slot e1') $argvLine
Check 'argv never calls the editor directly' ($argvLine -notmatch 'unity\.exe') $argvLine
$runDir = Get-ChildItem -LiteralPath (Join-Path $repoFixture 'artifacts\orch-asset') -Directory -Filter 'house-*' | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
Check 'unity run wrote the four required files' ($null -ne $runDir -and (Test-Path (Join-Path $runDir.FullName 'plan.json')) -and (Test-Path (Join-Path $runDir.FullName 'stdout.txt')) -and (Test-Path (Join-Path $runDir.FullName 'stderr.txt')) -and (Test-Path (Join-Path $runDir.FullName 'result.json'))) $(if ($runDir) { $runDir.FullName } else { 'no run dir' })
$result = Get-Content -LiteralPath (Join-Path $runDir.FullName 'result.json') -Raw | ConvertFrom-Json
Check 'result records passed despite child exit 1' ($result.status -eq 'passed' -and [int]$result.exit -eq 1) ($result | ConvertTo-Json -Depth 4 -Compress)
Check 'result includes kv and marker checks' (@($result.checks | Where-Object { $_.name -eq 'kv' -and $_.ok }).Count -eq 1 -and @($result.checks | Where-Object { $_.name -eq 'marker' -and $_.ok }).Count -eq 1) ($result.checks | ConvertTo-Json -Depth 4 -Compress)
$r = Invoke-OrchAssetCli @('asset', 'house', 'check', '-StateRoot', $emptyStore, '-TestRepoRoot', $repoFixture)
Check 'house check passes on the fake reports' ($r.exit -eq 0 -and $r.out -match 'status=pass') "exit=$($r.exit) $($r.out)"

Write-Host '9: dependency files load only when the command runs'
$depsParent = Split-Path $labRoot -Parent
$depsRoot = Join-Path $depsParent ('tmp-deps-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
if (-not ([IO.Path]::GetFullPath($depsRoot)).StartsWith([IO.Path]::GetFullPath($depsParent) + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "dependency fixture is outside the lab parent: $depsRoot"
}
$null = New-Item -ItemType Directory -Path $depsRoot -Force
try {
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\orch\OrchAsset.ps1') -Destination $depsRoot
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\orch\OrchAssetRun.ps1') -Destination $depsRoot
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\orch\OrchAssetCheck.ps1') -Destination $depsRoot
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\orch\OrchAssetLibrary.ps1') -Destination $depsRoot
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\orch\OrchAssetExport.ps1') -Destination $depsRoot
    $depsRecipes = Join-Path $depsRoot 'recipes'
    $null = New-Item -ItemType Directory -Path $depsRecipes -Force
    Copy-Item -LiteralPath (Join-Path $labRoot 'scripts\orch\recipes\assets.json') -Destination $depsRecipes
    foreach ($dep in @('OrchRecipePaths.ps1', 'OrchProcessTree.ps1', 'OrchRecipeGate.ps1', 'OrchRecipeProcess.ps1', 'tools\OrchToolStreamCapture.ps1')) {
        Check "temp folder omits $dep" (-not (Test-Path -LiteralPath (Join-Path $depsRoot $dep))) ''
    }
    $script:OrchAssetDepsLoaded = $false
    $dotError = ''
    try { . (Join-Path $depsRoot 'OrchAsset.ps1') } catch { $dotError = $_.Exception.Message }
    Check 'OrchAsset dot-sources without dependency files' ($dotError -eq '') $dotError
    $importError = ''
    try { $null = Invoke-OrchAssetCommand -Verb 'list' -Tokens @() -Root $testState } catch { $importError = $_.Exception.Message }
    Check 'asset list needs scripts/orch when dependencies are missing' ($importError -match 'needs scripts/orch/') $importError
} finally {
    if (Test-Path -LiteralPath $depsRoot) { Remove-Item -LiteralPath $depsRoot -Recurse -Force }
}

$env:ORCH_TEST_DEFAULT_ROOT = $savedDefault
Remove-Item Env:ORCH_ASSET_TEST_FIXTURE -ErrorAction SilentlyContinue
Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
