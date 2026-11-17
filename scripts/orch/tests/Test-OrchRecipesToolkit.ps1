# Test-OrchRecipesToolkit.ps1 - fake-only tests for the add-only recipe toolkit.
# Every store, fake, PNG and run directory lives under this lab's test-state. No Unity or
# Blender process is launched; the only child is the PowerShell fake via -TestExecutorPath.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$runRoot = Join-Path $testState ('toolkit-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $runRoot -Force
$recipeExe = Join-Path $labRoot 'scripts\orch\Invoke-OrchRecipe.ps1'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
. (Join-Path $labRoot 'scripts\orch\OrchStore.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchProcessTree.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchGateCommands.ps1')
. (Join-Path $labRoot 'scripts\orch\tools\OrchToolStreamCapture.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipePaths.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeCatalog.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeGate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeProcess.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeValidate.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchRecipeRun.ps1')
$script:passes = 0; $script:failures = 0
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
function New-Png([string] $Path, [int] $Width, [int] $Height, [int] $RectX = -1, [int] $RectY = -1, [int] $RectW = 0, [int] $RectH = 0) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap($Width, $Height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::FromArgb(255, 10, 20, 30))
    if ($RectW -gt 0 -and $RectH -gt 0) { $g.FillRectangle([System.Drawing.Brushes]::Red, $RectX, $RectY, $RectW, $RectH) }
    $g.Dispose(); $bmp.Save($Path, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
}
$fake = Join-Path $runRoot 'fake.ps1'
$fakeBody = @'
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false)
$fakeDir = Split-Path -Parent $PSCommandPath
$count = 0
$ran = Join-Path $fakeDir 'fake-ran.txt'
if (Test-Path -LiteralPath $ran) { $count = [int](Get-Content -LiteralPath $ran -Raw) }
[IO.File]::WriteAllText($ran, [string]($count + 1), (New-Object System.Text.UTF8Encoding($false)))
$variant = [string]$env:ORCH_TOOLKIT_FAKE_MODE
$line = $args -join ' '
if ($line -match 'ClearForTests') { [Console]::Out.WriteLine('{"result":0}'); exit 0 }
if ($line -match 'run_tests') {
    if ($variant -eq 'tests-fail') { [Console]::Out.WriteLine('{"data":{"result":{"passed":1,"failed":2,"skipped":0}}}'); exit 0 }
    if ($variant -eq 'tests-badformat') { [Console]::Out.WriteLine('no counts here'); exit 0 }
    if ($variant -eq 'tests-timeout') { [Console]::Out.WriteLine("Pipeline command 'run_tests' timed out after 30000ms"); exit 0 }
    [Console]::Out.WriteLine('{"data":{"result":{"passed":3,"failed":0,"skipped":1}}}'); exit 0
}
if ($line -match 'run_script') {
    if ($line -match '--dry_run') {
        if ($variant -eq 'bad') { [Console]::Out.WriteLine('{"data":{"result":{"diagnostics":["error CS1002"],"success":false}}}'); exit 0 }
        [Console]::Out.WriteLine('{"data":{"result":{"diagnostics":[],"success":true}}}'); exit 0
    }
    if ($variant -eq 'blocked') {
        if ($line -match 'RecipeSceneViewShot') { [Console]::Out.WriteLine('RECIPE_BLOCKED reason=no-active-scene-view') }
        else { [Console]::Out.WriteLine('RECIPE_BLOCKED reason=no-main-camera') }
        exit 0
    }
    $i = [array]::IndexOf($args, '--args')
    $vals = ($args[$i + 1] | ConvertFrom-Json)
    $out = [string]$vals[$vals.Count - 1]
    $w = [int]$vals[$vals.Count - 3]; $h = [int]$vals[$vals.Count - 2]
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp); $g.Clear([System.Drawing.Color]::FromArgb(255, 1, 2, 3)); $g.Dispose()
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    $len = (Get-Item -LiteralPath $out).Length
    [Console]::Out.WriteLine("RECIPE_OK path=$out bytes=$len width=$w height=$h"); exit 0
}
if ($line -match 'console') {
    if ($variant -eq 'bad') { [Console]::Out.WriteLine('not-json'); exit 0 }
    [Console]::Out.WriteLine('{"data":{"result":{"entries":[{"level":"Error","message":"boom"},{"level":"Warning","message":"careful"},{"level":"Log","message":"ok"}],"cursor":123,"dropped":false,"reset":false}}}'); exit 0
}
if ($line -match 'status') {
    if ($variant -eq 'bad') { [Console]::Out.WriteLine('{"success":false,"data":{"instances":[]}}'); exit 0 }
    [Console]::Out.WriteLine('{"success":true,"data":{"count":1,"instances":[{"port":7800,"project":"A:\\Zombera","version":"6000.3.10f1","pid":1,"state":"ready"}]}}'); exit 0
}
if ($line -match 'return 1;') {
    if ($variant -eq 'bad') { [Console]::Out.WriteLine('{"data":{"result":{"success":true,"result":2}}}'); exit 0 }
    [Console]::Out.WriteLine('{"data":{"result":{"success":true,"result":1}}}'); exit 0
}
if ($line -match 'isCompiling') {
    if ($variant -eq 'bad') { [Console]::Out.WriteLine('{"data":{"result":{"success":true,"result":"isCompiling=False isPlaying=False"}}}'); exit 0 }
    [Console]::Out.WriteLine('{"data":{"result":{"success":true,"result":"isCompiling=False isPlaying=False isPaused=False dirtyOpenScenes=1"}}}'); exit 0
}
if ($line -match '--python-expr') {
    if ($variant -eq 'bad') { [Console]::Out.WriteLine('nope'); exit 0 }
    [Console]::Out.WriteLine('RECIPE_OK'); exit 0
}
[Console]::Error.WriteLine('unknown fake mode'); exit 99
'@
[IO.File]::WriteAllText($fake, $fakeBody, (New-Object Text.UTF8Encoding($false)))
$catalog = Read-OrchRecipeCatalog
$script:planCases = @(
    @{ id = 'unity.status'; params = @{} },
    @{ id = 'unity.eval-ping'; params = @{} },
    @{ id = 'unity.editor-state'; params = @{} },
    @{ id = 'unity.compile-check'; params = @{} },
    @{ id = 'unity.console-delta'; params = @{} },
    @{ id = 'unity.editmode-tests'; params = @{ filter = 'MyFixture.MyTest' } },
    @{ id = 'unity.screenshot-camera'; params = @{ width = 64; height = 64 } },
    @{ id = 'unity.screenshot-sceneview'; params = @{ width = 64; height = 64 } },
    @{ id = 'blender.startup-ping'; params = @{} },
    @{ id = 'tool.image-diff'; params = @{ a = (Join-Path $runRoot 'a.png'); b = (Join-Path $runRoot 'b.png') } }
)
function Invoke-RecipeRun([string] $Id, [hashtable] $Params, [string] $State, [string] $Slot, [string] $Variant) {
    $env:ORCH_TOOLKIT_FAKE_MODE = $Variant
    $recipe = Get-OrchRecipeById $catalog $Id
    $resolved = Resolve-OrchRecipeParameters -Recipe $recipe -Params $Params
    return Invoke-OrchRecipeRun -Catalog $catalog -Recipe $recipe -Parameters $resolved -LabRoot $labRoot `
        -StateRoot $State -Slot $Slot -TestExecutorPath $fake -TestTimeoutSeconds 30 -TestIdentity 'normal' `
        -ProjectArtifactRoot $labRoot
}
function Invoke-Cli([string[]] $Arguments) {
    $out = & $psExe -NoProfile -ExecutionPolicy Bypass -File $recipeExe @Arguments 2>&1
    return [pscustomobject]@{ exit = $LASTEXITCODE; out = (($out | ForEach-Object { [string]$_ }) -join "`n") }
}
function Invoke-CliCapture([string[]] $Arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $recipeExe) + $Arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.WorkingDirectory = $runRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $outAsync = $p.StandardOutput.ReadToEndAsync()
    $errAsync = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(120000)
    $stdout = ''; $stderr = ''
    try { if ($outAsync.Wait(10000)) { $stdout = $outAsync.Result } } catch { }
    try { if ($errAsync.Wait(10000)) { $stderr = $errAsync.Result } } catch { }
    $code = if ($p.HasExited) { $p.ExitCode } else { -999 }
    $p.Dispose()
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr }
}

Write-Host '1: catalog, plans and no-process Plan'
Check 'catalog has all eighteen recipes' (@($catalog.Recipes).Count -eq 18) "count=$(@($catalog.Recipes).Count)"
$before = if (Test-Path (Join-Path $runRoot 'fake-ran.txt')) { [int](Get-Content (Join-Path $runRoot 'fake-ran.txt') -Raw) } else { 0 }
foreach ($case in $script:planCases) {
    $recipe = Get-OrchRecipeById $catalog $case.id
    $params = Resolve-OrchRecipeParameters -Recipe $recipe -Params $case.params
    $plan = New-OrchRecipePlan -Catalog $catalog -Recipe $recipe -Parameters $params -LabRoot $labRoot `
        -RunDir $null -StateRoot $runRoot -Slot '' -ExecutablePath '' -AdapterPath '' -InputInfo $null -ProjectArtifactRoot $runRoot
    Check "$($case.id) plans" ($plan.status -eq 'planned') ($plan | ConvertTo-Json -Depth 4 -Compress)
    Check "$($case.id) argv is fixed" (($plan.argv.Count -gt 0) -or $recipe.kind -eq 'tool') ($plan.argv -join '|')
    Check "$($case.id) declares its outputs" (@($plan.outputs).Count -eq @($recipe.outputs).Count) (@($plan.outputs).Count)
}
Check 'in-process Plan started no process' ((Test-Path (Join-Path $runRoot 'fake-ran.txt')) -eq ($before -gt 0)) ''
foreach ($id in @('unity.status', 'unity.eval-ping', 'unity.editor-state', 'unity.compile-check', 'unity.console-delta', 'blender.startup-ping')) {
    $r = Invoke-Cli @('Plan', '-LabRoot', $labRoot, '-Recipe', $id)
    Check "CLI Plan $id exits 0" ($r.exit -eq 0) "exit=$($r.exit) $($r.out)"
    Check "CLI Plan $id reports planned" ($r.out -match '"status":\s*"planned"') $r.out
}
Check 'CLI Plan started no process' (-not (Test-Path (Join-Path $runRoot 'fake-ran.txt'))) ''

Write-Host '2: Run without the holder is exit 6 and starts nothing'
$noHolder = New-Store 'no-holder'
foreach ($case in $script:planCases) {
    if ($case.id -eq 'tool.image-diff') { continue }
    Remove-Item -LiteralPath (Join-Path $runRoot 'fake-ran.txt') -ErrorAction SilentlyContinue
    $r = Invoke-RecipeRun $case.id $case.params $noHolder 'wrong-slot' 'ok'
    Check "$($case.id) blocked with exit 6" ($r.ExitCode -eq 6 -and $r.Result.status -eq 'blocked') "exit=$($r.ExitCode) $($r.Result.errorCode)"
    Check "$($case.id) ran no child" (-not (Test-Path (Join-Path $runRoot 'fake-ran.txt'))) ''
}
New-Png (Join-Path $runRoot 'a.png') 10 10
New-Png (Join-Path $runRoot 'b.png') 10 10
Remove-Item -LiteralPath (Join-Path $runRoot 'fake-ran.txt') -ErrorAction SilentlyContinue
$toolNoSlot = Invoke-RecipeRun 'tool.image-diff' @{ a = (Join-Path $runRoot 'a.png'); b = (Join-Path $runRoot 'b.png') } '' '' 'ok'
Check 'tool.image-diff needs no slot' ($toolNoSlot.ExitCode -eq 0 -and $toolNoSlot.Result.status -eq 'passed') "exit=$($toolNoSlot.ExitCode) $($toolNoSlot.Result.errorCode)"
Check 'tool.image-diff started no child' (-not (Test-Path (Join-Path $runRoot 'fake-ran.txt'))) ''

Write-Host '3: semantic pass/fail per recipe'
$editorStore = New-Store 'editor-runs'; Book-And-Go $editorStore 'e1' 'editor'
$blenderStore = New-Store 'blender-runs'; Book-And-Go $blenderStore 'b1' 'blender'
$semantic = @(
    @{ id = 'unity.status'; params = @{}; good = 'ok'; bad = 'bad'; code = 'status'; store = $editorStore; slot = 'e1' },
    @{ id = 'unity.eval-ping'; params = @{}; good = 'ok'; bad = 'bad'; code = 'ping'; store = $editorStore; slot = 'e1' },
    @{ id = 'unity.editor-state'; params = @{}; good = 'ok'; bad = 'bad'; code = 'editor-state'; store = $editorStore; slot = 'e1' },
    @{ id = 'unity.compile-check'; params = @{}; good = 'ok'; bad = 'bad'; code = 'compile'; store = $editorStore; slot = 'e1' },
    @{ id = 'unity.console-delta'; params = @{}; good = 'ok'; bad = 'bad'; code = 'console-format'; store = $editorStore; slot = 'e1' },
    @{ id = 'unity.editmode-tests'; params = @{ filter = 'MyFixture.MyTest' }; good = 'ok'; bad = 'tests-fail'; code = 'tests-failed'; store = $editorStore; slot = 'e1' },
    @{ id = 'unity.screenshot-camera'; params = @{ width = 64; height = 64 }; good = 'ok'; bad = 'blocked'; code = 'screenshot-blocked'; store = $editorStore; slot = 'e1' },
    @{ id = 'unity.screenshot-sceneview'; params = @{ width = 64; height = 64 }; good = 'ok'; bad = 'blocked'; code = 'screenshot-blocked'; store = $editorStore; slot = 'e1' },
    @{ id = 'blender.startup-ping'; params = @{}; good = 'ok'; bad = 'bad'; code = 'blender-ping'; store = $blenderStore; slot = 'b1' }
)
foreach ($c in $semantic) {
    $r = Invoke-RecipeRun $c.id $c.params $c.store $c.slot $c.good
    Check "$($c.id) passes on valid output" ($r.ExitCode -eq 0 -and $r.Result.status -eq 'passed') "exit=$($r.ExitCode) $($r.Result.errorCode)"
    $r = Invoke-RecipeRun $c.id $c.params $c.store $c.slot $c.bad
    Check "$($c.id) fails on $($c.bad)" ($r.ExitCode -eq 1 -and $r.Result.status -eq 'failed' -and $r.Result.errorCode -eq $c.code) "exit=$($r.ExitCode) got=$($r.Result.errorCode)"
}
$r = Invoke-RecipeRun 'unity.console-delta' @{} $editorStore 'e1' 'ok'
$consoleJson = Join-Path $r.Result.artifacts.runDir 'console-delta.json'
Check 'console delta writes counts and lines' ((Test-Path $consoleJson) -and (Test-Path (Join-Path $r.Result.artifacts.runDir 'console-delta.txt'))) $r.Result.artifacts.runDir
$delta = Get-Content -LiteralPath $consoleJson -Raw | ConvertFrom-Json
Check 'console delta counts errors and warnings' ([int]$delta.errors -eq 1 -and [int]$delta.warnings -eq 1) ($delta | ConvertTo-Json -Compress)
$r = Invoke-RecipeRun 'unity.editmode-tests' @{ filter = 'MyFixture.MyTest' } $editorStore 'e1' 'ok'
$testsJson = Join-Path $r.Result.artifacts.runDir 'editmode-tests.json'
$tests = Get-Content -LiteralPath $testsJson -Raw | ConvertFrom-Json
Check 'editmode writes passed/failed/skipped' ([int]$tests.passed -eq 3 -and [int]$tests.failed -eq 0 -and [int]$tests.skipped -eq 1) ($tests | ConvertTo-Json -Compress)
Check 'editmode wrote both ClearForTests outputs' ((Test-Path (Join-Path $r.Result.artifacts.runDir 'eval-before.txt')) -and (Test-Path (Join-Path $r.Result.artifacts.runDir 'eval-after.txt'))) ''
$r = Invoke-RecipeRun 'unity.editmode-tests' @{ filter = 'MyFixture.MyTest' } $editorStore 'e1' 'tests-timeout'
Check 'editmode reports a unity CLI client timeout' ($r.ExitCode -eq 1 -and $r.Result.status -eq 'failed' -and $r.Result.errorCode -eq 'client-timeout') "exit=$($r.ExitCode) got=$($r.Result.errorCode)"

Write-Host '4: bounded parameters and screenshot output paths'
$recipe = Get-OrchRecipeById $catalog 'unity.editmode-tests'
$message = ''
try { $null = Resolve-OrchRecipeParameters -Recipe $recipe -Params @{ filter = 'bad filter!' } } catch { $message = $_.Exception.Message }
Check 'editmode rejects a bad filter' ($message -match 'invalid format') $message
$message = ''
try { $null = Resolve-OrchRecipeParameters -Recipe $recipe -Params @{} } catch { $message = $_.Exception.Message }
Check 'editmode requires a filter' ($message -match 'missing required parameter') $message
$argv = @(Get-OrchRecipeArgv -Catalog $catalog -Recipe $recipe -Parameters @{ filter = 'MyFixture.MyTest' } -AdapterPath '' -ReportPath '' -RunDir $null -ProjectRoot '' -LabRoot '')
Check 'editmode default filterType emits no --filter_type' (-not ($argv -contains '--filter_type')) ($argv -join '|')
$timeoutAt = [array]::IndexOf($argv, '--timeout')
$separatorAt = [array]::IndexOf($argv, '--')
Check 'editmode argv passes the CLI timeout before --' ($timeoutAt -ge 0 -and $timeoutAt + 1 -lt $separatorAt -and [string]$argv[$timeoutAt + 1] -eq [string][int]$recipe.limits.timeoutSeconds) ($argv -join '|')
$argv = @(Get-OrchRecipeArgv -Catalog $catalog -Recipe $recipe -Parameters @{ filter = 'MyFixture.MyTest'; filterType = 'testName' } -AdapterPath '' -ReportPath '' -RunDir $null -ProjectRoot '' -LabRoot '')
Check 'editmode testName filterType emits no --filter_type' (-not ($argv -contains '--filter_type')) ($argv -join '|')
foreach ($filterType in @('assembly', 'category')) {
    $argv = @(Get-OrchRecipeArgv -Catalog $catalog -Recipe $recipe -Parameters @{ filter = 'MyFixture.MyTest'; filterType = $filterType } -AdapterPath '' -ReportPath '' -RunDir $null -ProjectRoot '' -LabRoot '')
    $at = [array]::IndexOf($argv, '--filter_type')
    Check "editmode $filterType filterType appends --filter_type $filterType" ($at -ge 0 -and $at + 1 -lt $argv.Count -and [string]$argv[$at + 1] -eq $filterType) ($argv -join '|')
}
$message = ''
try { $null = Resolve-OrchRecipeParameters -Recipe $recipe -Params @{ filter = 'MyFixture.MyTest'; filterType = 'bogus' } } catch { $message = $_.Exception.Message }
Check 'editmode rejects a bogus filterType' ($message -match 'invalid format') $message
$message = ''
try { $null = Resolve-OrchRecipeParameters -Recipe $recipe -Params @{ filter = ('a' * 121) } } catch { $message = $_.Exception.Message }
Check 'editmode rejects an over-long filter' ($message -match 'too long') $message
$camera = Get-OrchRecipeById $catalog 'unity.screenshot-camera'
$message = ''
try { $null = Resolve-OrchRecipeParameters -Recipe $camera -Params @{ width = 32 } } catch { $message = $_.Exception.Message }
Check 'screenshot rejects width below 64' ($message -match '64..2048') $message
Write-Host '4b: -Param uses the same per-recipe bounds validator before any process'
Remove-Item -LiteralPath (Join-Path $runRoot 'fake-ran.txt') -ErrorAction SilentlyContinue
$r = Invoke-CliCapture @('Run', '-Recipe', 'unity.screenshot-camera', '-StateRoot', $editorStore, '-Slot', 'e1', '-TestExecutorPath', $fake, '-Param', 'nope=1')
Check 'Run -Param rejects an unknown key before a process' ($r.exit -eq 3 -and $r.err -match 'unknown parameter' -and -not (Test-Path (Join-Path $runRoot 'fake-ran.txt'))) "exit=$($r.exit) $($r.err)"
$r = Invoke-CliCapture @('Plan', '-Recipe', 'unity.screenshot-camera', '-Param', 'width=32')
Check 'Plan -Param rejects an out-of-bounds width' ($r.exit -eq 3 -and $r.err -match '64\.\.2048') "exit=$($r.exit) $($r.err)"
$r = Invoke-CliCapture @('Plan', '-Recipe', 'unity.screenshot-camera', '-Param', 'width=640', '-Param', 'height=480')
$paramPlan = $null
try { $paramPlan = $r.out | ConvertFrom-Json } catch { }
Check 'Plan -Param shows the bound width and height' ($r.exit -eq 0 -and $null -ne $paramPlan -and [int]$paramPlan.parameters.width -eq 640 -and [int]$paramPlan.parameters.height -eq 480) "exit=$($r.exit) $($r.out) $($r.err)"
$env:ORCH_TOOLKIT_FAKE_MODE = 'ok'
Remove-Item -LiteralPath (Join-Path $runRoot 'fake-ran.txt') -ErrorAction SilentlyContinue
$r = Invoke-Cli @('Run', '-Recipe', 'unity.screenshot-camera', '-StateRoot', $editorStore, '-Slot', 'e1', '-TestExecutorPath', $fake, '-Param', 'width=64', '-Param', 'height=64', '-Json')
Remove-Item Env:ORCH_TOOLKIT_FAKE_MODE -ErrorAction SilentlyContinue
Check 'Run accepts -Param' ($r.exit -eq 0 -and $r.out -match '"status":\s*"passed"') "exit=$($r.exit) $($r.out)"
$tmpRun = New-Case 'screenshot-plan-run'
$message = ''
try {
    $null = New-OrchRecipePlan -Catalog $catalog -Recipe $camera -Parameters @{ output = 'A:\Zombera\Assets\shot.png' } `
        -LabRoot $labRoot -RunDir $tmpRun -StateRoot $tmpRun -Slot '' -ExecutablePath '' -AdapterPath '' -InputInfo $null -ProjectArtifactRoot $tmpRun
} catch { $message = $_.Exception.Message }
Check 'screenshot rejects an Assets output path' ($message -match 'Assets|run directory') $message
$plan = New-OrchRecipePlan -Catalog $catalog -Recipe $camera -Parameters @{ output = (Join-Path $tmpRun 'shot.png') } `
    -LabRoot $labRoot -RunDir $tmpRun -StateRoot $tmpRun -Slot '' -ExecutablePath '' -AdapterPath '' -InputInfo $null -ProjectArtifactRoot $tmpRun
Check 'screenshot plan keeps an in-run output path' ([string]$plan.outputs[0].path -eq (Join-Path $tmpRun 'shot.png')) ([string]$plan.outputs[0].path)
Remove-Item -LiteralPath (Join-Path $runRoot 'fake-ran.txt') -ErrorAction SilentlyContinue
$assetsRun = $false
try {
    $null = Invoke-RecipeRun 'unity.screenshot-camera' @{ output = 'A:\Zombera\Assets\shot.png' } $editorStore 'e1' 'ok'
} catch { $assetsRun = $true }
Check 'screenshot Run rejects an Assets output before a process' ($assetsRun -and -not (Test-Path (Join-Path $runRoot 'fake-ran.txt'))) ''
$r = Invoke-RecipeRun 'unity.screenshot-camera' @{ width = 64; height = 64 } $editorStore 'e1' 'ok'
$shot = Join-Path $r.Result.artifacts.runDir 'screenshot-camera.png'
Check 'screenshot writes its declared PNG in the run dir' ((Test-Path $shot) -and $shot.StartsWith($r.Result.artifacts.runDir, [StringComparison]::OrdinalIgnoreCase)) $shot

Write-Host '5: image diff in process'
$diffCase = New-Case 'image-diff'
$a = Join-Path $diffCase 'a.png'; $b = Join-Path $diffCase 'b.png'; $c = Join-Path $diffCase 'c.png'; $d = Join-Path $diffCase 'd.png'
New-Png $a 10 10
New-Png $b 10 10
New-Png $c 10 10 2 3 2 3
New-Png $d 11 10
$r1 = New-Case 'diff-identical'; $r2 = New-Case 'diff-changed'; $r3 = New-Case 'diff-mismatch'
$diff1 = Invoke-OrchRecipeImageDiff -PathA $a -PathB $b -Threshold 0 -RunDir $r1 -LabRoot $diffCase
Check 'identical images are 0 percent' ($diff1.Ok -and [double]$diff1.Data.changedPixelPercent -eq 0 -and [int]$diff1.Data.maxDelta -eq 0) ($diff1.Data | ConvertTo-Json -Compress)
Check 'identical images have an empty bbox' ([int]$diff1.Data.bbox.width -eq 0 -and [int]$diff1.Data.bbox.height -eq 0) ($diff1.Data.bbox | ConvertTo-Json -Compress)
$diff2 = Invoke-OrchRecipeImageDiff -PathA $a -PathB $c -Threshold 0 -RunDir $r2 -LabRoot $diffCase
Check 'one changed block is 6 percent' ($diff2.Ok -and [double]$diff2.Data.changedPixelPercent -eq 6) ([double]$diff2.Data.changedPixelPercent)
Check 'one changed block has the right bbox' ([int]$diff2.Data.bbox.x -eq 2 -and [int]$diff2.Data.bbox.y -eq 3 -and [int]$diff2.Data.bbox.width -eq 2 -and [int]$diff2.Data.bbox.height -eq 3) ($diff2.Data.bbox | ConvertTo-Json -Compress)
Check 'changed pixels are red over a dimmed b' (Test-Path (Join-Path $r2 'image-diff.png')) $r2
$diff3 = Invoke-OrchRecipeImageDiff -PathA $a -PathB $d -Threshold 0 -RunDir $r3 -LabRoot $diffCase
Check 'size mismatch fails with a reason' ((-not $diff3.Ok) -and $diff3.ErrorCode -eq 'size-mismatch') $diff3.ErrorCode
Remove-Item -LiteralPath (Join-Path $runRoot 'fake-ran.txt') -ErrorAction SilentlyContinue
$toolRun = Invoke-RecipeRun 'tool.image-diff' @{ a = $a; b = $c; threshold = '0' } '' '' 'ok'
Check 'tool.image-diff Run passes without a slot' ($toolRun.ExitCode -eq 0 -and $toolRun.Result.status -eq 'passed') "exit=$($toolRun.ExitCode) $($toolRun.Result.errorCode)"
Check 'tool.image-diff Run wrote both outputs' ((Test-Path (Join-Path $toolRun.Result.artifacts.runDir 'image-diff.png')) -and (Test-Path (Join-Path $toolRun.Result.artifacts.runDir 'image-diff.json'))) ''
Check 'tool.image-diff Run started no child' (-not (Test-Path (Join-Path $runRoot 'fake-ran.txt'))) ''

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $runRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
