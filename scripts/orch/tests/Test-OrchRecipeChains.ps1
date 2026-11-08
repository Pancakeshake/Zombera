# Test-OrchRecipeChains.ps1 - offline tests for chain validation, linking, baselines,
# repeat benching, JSONL capping and the CLI toolkit speed card.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$runRoot = Join-Path $labRoot ('test-state\recipe-chains-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $runRoot -Force
$orch = Join-Path $PSScriptRoot '..'
. (Join-Path $orch 'OrchRecipePaths.ps1')
. (Join-Path $orch 'OrchRecipeCatalog.ps1')
. (Join-Path $orch 'OrchRecipeValidate.ps1')
. (Join-Path $orch 'OrchRecipeChain.ps1')
. (Join-Path $orch 'OrchRecipeChainRun.ps1')
. (Join-Path $orch 'OrchRecipeBench.ps1')
. (Join-Path $orch 'OrchStore.ps1')
. (Join-Path $orch 'OrchGateCommands.ps1')
. (Join-Path $orch 'OrchRecipeGate.ps1')
. (Join-Path $orch 'OrchUsageBenchmarkDisplay.ps1')
. (Join-Path $orch 'OrchUsageCliHistory.ps1')
. (Join-Path $orch 'OrchUsageRecipeBench.ps1')
. (Join-Path $orch 'OrchUsageBenchmarks.ps1')
$script:checks = 0
function Check([string] $Name, [bool] $Pass, [string] $Detail = '') {
    $script:checks++
    if ($Pass) { Write-Output ("ok  " + $Name) }
    else { throw ("FAIL: " + $Name + " " + $Detail) }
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
    $event = [ordered]@{ seq = $seq; utc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ss.fffZ'); actor = 'tester'; cmd = $Cmd }
    foreach ($key in $Fields.Keys) { $event[$key] = $Fields[$key] }
    [IO.File]::AppendAllText($path, (($event | ConvertTo-Json -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}
function Book-And-Go([string] $Root, [string] $Id, [string] $Kind, [string] $Owner) {
    Add-TestEvent $Root 'queue.book' @{ id = $Id; owner = $Owner; kind = $Kind; booking = 'fake.json' }
    Add-TestEvent $Root 'queue.go' @{ id = $Id }
}
function New-Recipe($Id, $Kind, $Params, $Outputs) {
    return [pscustomobject]@{
        id = $Id; title = $Id; kind = $Kind; operation = 'noop'; validation = 'noop'
        parameters = $Params; projectOutputs = @(); outputs = @($Outputs)
        limits = [pscustomobject]@{ timeoutSeconds = 30; maxStdoutBytes = 65536; maxStderrBytes = 65536 }
    }
}
$emptyParams = [pscustomobject]@{}
$abParams = [pscustomobject]@{
    a = [pscustomobject]@{ type = 'string'; required = $true; maxLength = 1024 }
    b = [pscustomobject]@{ type = 'string'; required = $true; maxLength = 1024 }
}
$countParams = [pscustomobject]@{
    expectedCount = [pscustomobject]@{ type = 'int'; required = $false; min = 1; max = 5 }
}
$catalog = [pscustomobject]@{
    Schema = 'orch.recipe.catalog/1'; Version = 1; ProjectPath = 'A:\Zombera'
    Recipes = @(
        (New-Recipe 'tool.shot' 'tool' $emptyParams @([pscustomobject]@{ name = 'png'; path = 'shot.png' })),
        (New-Recipe 'tool.diff' 'tool' $abParams @([pscustomobject]@{ name = 'png'; path = 'diff.png' })),
        (New-Recipe 'tool.count' 'tool' $countParams @()),
        (New-Recipe 'tool.pass' 'tool' $emptyParams @()),
        (New-Recipe 'tool.bad' 'tool' $emptyParams @()),
        (New-Recipe 'unity.ping' 'unity' $emptyParams @()),
        (New-Recipe 'blender.ping' 'blender' $emptyParams @())
    )
}
function Write-ChainFile([string] $Name, $Chains) {
    $path = Join-Path (New-Case $Name) 'chains.json'
    $doc = [ordered]@{ schema = 'orch.recipe.chains/1'; version = 'chains-v1'; chains = @($Chains) }
    [IO.File]::WriteAllText($path, ($doc | ConvertTo-Json -Depth 12), (New-Object Text.UTF8Encoding($false)))
    return $path
}
function New-Chain($Id, $Steps) {
    return [ordered]@{ id = $Id; title = ('Chain ' + $Id); steps = @($Steps) }
}
function New-Step($Recipe, $Alias, $OnFail, $Params = $null) {
    $row = [ordered]@{ recipe = $Recipe; params = [ordered]@{}; as = $Alias; onFail = $OnFail }
    if ($null -ne $Params) { $row.params = $Params }
    return $row
}
function Test-ChainThrows([string] $Name, [scriptblock] $Action, [string] $Needle) {
    try { & $Action; return $false }
    catch { return ($_.Exception.Message -match $Needle) }
}
function New-Sample([int] $Ms, [string] $Status = 'passed') {
    $stamp = (Get-OrchRecipeUtcNow)
    return [pscustomobject]@{
        WallMs = $Ms; Status = $Status; StartedUtc = (Format-OrchRecipeUtc $stamp); EndedUtc = (Format-OrchRecipeUtc $stamp)
        Steps = @([pscustomobject]@{ Alias = 'recipe'; Recipe = 'unity.editor-version'; WallMs = $Ms; Status = $Status })
    }
}
function Invoke-Cli([string[]] $CliArgs, [string] $WorkingDirectory) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe')
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $CliArgs | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.WorkingDirectory = $WorkingDirectory
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    $null = $p.WaitForExit(120000)
    $stdout = ''; $stderr = ''
    try { if ($out.Wait(10000)) { $stdout = $out.Result } } catch { }
    try { if ($err.Wait(10000)) { $stderr = $err.Result } } catch { }
    $code = if ($p.HasExited) { $p.ExitCode } else { -999 }
    $p.Dispose()
    return [pscustomobject]@{ exit = $code; out = $stdout; err = $stderr }
}

Write-Output '1: chain load validation'
$validPath = Write-ChainFile 'validation' @((New-Chain 'test.valid' @((New-Step 'tool.shot' 'now' 'stop'))))
$loaded = Read-OrchRecipeChains -Path $validPath -Catalog $catalog
Check 'valid chain loads' (@($loaded.Chains).Count -eq 1 -and [string]$loaded.Chains[0].id -eq 'test.valid')
$path = Write-ChainFile 'bad-unknown' @((New-Chain 'test.unknown' @((New-Step 'tool.nope' 'now' 'stop'))))
Check 'unknown recipe fails' (Test-ChainThrows 'unknown' { Read-OrchRecipeChains -Path $path -Catalog $catalog } 'unknown recipe')
$path = Write-ChainFile 'bad-forward' @((New-Chain 'test.forward' @(
    (New-Step 'tool.diff' 'first' 'stop' ([ordered]@{ a = '${later.png}'; b = '${later.png}' })),
    (New-Step 'tool.shot' 'later' 'stop'))))
Check 'forward reference fails' (Test-ChainThrows 'forward' { Read-OrchRecipeChains -Path $path -Catalog $catalog } 'forward or unknown reference')
$path = Write-ChainFile 'bad-output' @((New-Chain 'test.output-name' @(
    (New-Step 'tool.shot' 'now' 'stop'),
    (New-Step 'tool.diff' 'diff' 'stop' ([ordered]@{ a = '${now.nope}'; b = '${now.png}' })))))
Check 'bad output name fails' (Test-ChainThrows 'output' { Read-OrchRecipeChains -Path $path -Catalog $catalog } 'unknown output')
$bad = New-Chain 'test.extra' @((New-Step 'tool.shot' 'now' 'stop')); $bad['extra'] = 'nope'
$path = Write-ChainFile 'bad-extra' @($bad)
Check 'extra field fails' (Test-ChainThrows 'extra' { Read-OrchRecipeChains -Path $path -Catalog $catalog } 'unknown field')
$path = Write-ChainFile 'bad-onfail' @((New-Chain 'test.onfail' @((New-Step 'tool.shot' 'now' 'ignore'))))
Check 'invalid onFail fails' (Test-ChainThrows 'onfail' { Read-OrchRecipeChains -Path $path -Catalog $catalog } 'invalid onFail')
$path = Write-ChainFile 'bad-bounds' @((New-Chain 'test.bounds' @((New-Step 'tool.count' 'count' 'stop' ([ordered]@{ expectedCount = 99 })))))
Check 'recipe parameter bounds are enforced at load' (Test-ChainThrows 'bounds' { Read-OrchRecipeChains -Path $path -Catalog $catalog } 'do not pass recipe')

Write-Output '2: gate refusal before any step'
$gateCase = New-Case 'gate'
$path = Write-ChainFile 'gate-chain' @((New-Chain 'test.gate' @((New-Step 'unity.ping' 'u' 'stop'), (New-Step 'tool.pass' 'p' 'stop'))))
$gateChain = (Read-OrchRecipeChains -Path $path -Catalog $catalog).Chains[0]
$script:gateCalls = 0
$gateInvoker = { param($Step) $script:gateCalls++; [pscustomobject]@{ Status = 'passed'; ExitCode = 0; RunDir = $Step.RunDir; Outputs = @{}; ErrorCode = ''; Detail = '' } }
$gateRun = Invoke-OrchRecipeChain -Catalog $catalog -Chain $gateChain -LabRoot $gateCase -StateRoot $gateCase -Slot 'e1' -TestStepInvoker $gateInvoker
Check 'missing store refuses with 6' ($gateRun.ExitCode -eq 6 -and [string]$gateRun.Manifest.status -eq 'blocked')
Check 'gate refusal ran no step' ($script:gateCalls -eq 0 -and (Test-Path (Join-Path $gateRun.RunDir 'manifest.json')))
$mixedCase = New-Case 'gate-mixed'; Book-And-Go $mixedCase 'e1' 'editor' 'alice'
$path = Write-ChainFile 'gate-mixed-chain' @((New-Chain 'test.mixed' @((New-Step 'unity.ping' 'u' 'stop'), (New-Step 'blender.ping' 'b' 'stop'))))
$mixedChain = (Read-OrchRecipeChains -Path $path -Catalog $catalog).Chains[0]
$script:gateCalls = 0
$mixedRun = Invoke-OrchRecipeChain -Catalog $catalog -Chain $mixedChain -LabRoot $mixedCase -StateRoot $mixedCase -Slot 'e1' -TestStepInvoker $gateInvoker
Check 'a chain checks every needed kind before step one' ($mixedRun.ExitCode -eq 6 -and $script:gateCalls -eq 0 -and [string]$mixedRun.Manifest.gate.kind -eq 'blender')

Write-Output '3: onFail stop and continue'
$stopCase = New-Case 'stop'
$path = Write-ChainFile 'stop-chain' @((New-Chain 'test.stop' @(
    (New-Step 'tool.bad' 'bad' 'stop'), (New-Step 'tool.pass' 'after' 'stop'))))
$stopChain = (Read-OrchRecipeChains -Path $path -Catalog $catalog).Chains[0]
$script:seen = @(); $script:failAlias = 'bad'
$invoker = {
    param($Step)
    $script:seen += [string]$Step.Alias
    if (-not (Test-Path -LiteralPath $Step.RunDir)) { $null = New-Item -ItemType Directory -Path $Step.RunDir -Force }
    $file = Join-Path $Step.RunDir 'file.png'
    [IO.File]::WriteAllBytes($file, [byte[]](1, 2, 3))
    $status = if ([string]$Step.Alias -eq [string]$script:failAlias) { 'failed' } else { 'passed' }
    $code = if ($status -eq 'passed') { 0 } else { 1 }
    return [pscustomobject]@{ Status = $status; ExitCode = $code; RunDir = $Step.RunDir; Outputs = @{ png = $file }; ErrorCode = ''; Detail = '' }
}
$stopRun = Invoke-OrchRecipeChain -Catalog $catalog -Chain $stopChain -LabRoot $stopCase -StateRoot $stopCase -TestStepInvoker $invoker
Check 'onFail stop halts later steps' ($stopRun.ExitCode -eq 1 -and @($script:seen).Count -eq 1 -and $script:seen[0] -eq 'bad' -and [string]$stopRun.Manifest.steps[1].status -eq 'not-run')
$continueCase = New-Case 'continue'
$path = Write-ChainFile 'continue-chain' @((New-Chain 'test.continue' @(
    (New-Step 'tool.bad' 'bad' 'continue'), (New-Step 'tool.pass' 'after' 'stop'))))
$continueChain = (Read-OrchRecipeChains -Path $path -Catalog $catalog).Chains[0]
$script:seen = @()
$continueRun = Invoke-OrchRecipeChain -Catalog $catalog -Chain $continueChain -LabRoot $continueCase -StateRoot $continueCase -TestStepInvoker $invoker
Check 'onFail continue runs later steps but fails the chain' ($continueRun.ExitCode -eq 1 -and @($script:seen).Count -eq 2 -and [string]$continueRun.Manifest.steps[1].status -eq 'passed')

Write-Output '4: output references resolve inside the chain run dir'
$outputCase = New-Case 'output'
$path = Write-ChainFile 'output-chain' @((New-Chain 'test.output' @(
    (New-Step 'tool.shot' 'now' 'stop'),
    (New-Step 'tool.diff' 'diff' 'stop' ([ordered]@{ a = '${now.png}'; b = '${now.png}' })))))
$outputChain = (Read-OrchRecipeChains -Path $path -Catalog $catalog).Chains[0]
$script:seen = @(); $script:params = @()
$outputInvoker = {
    param($Step)
    $script:seen += [string]$Step.Alias
    $script:params += [pscustomobject]@{ Alias = [string]$Step.Alias; A = [string]$Step.Parameters['a']; B = [string]$Step.Parameters['b'] }
    if (-not (Test-Path -LiteralPath $Step.RunDir)) { $null = New-Item -ItemType Directory -Path $Step.RunDir -Force }
    $file = Join-Path $Step.RunDir 'file.png'
    [IO.File]::WriteAllBytes($file, [byte[]](1, 2, 3))
    return [pscustomobject]@{ Status = 'passed'; ExitCode = 0; RunDir = $Step.RunDir; Outputs = @{ png = $file }; ErrorCode = ''; Detail = '' }
}
$outputRun = Invoke-OrchRecipeChain -Catalog $catalog -Chain $outputChain -LabRoot $outputCase -StateRoot $outputCase -TestStepInvoker $outputInvoker
$second = $script:params[1]
Check 'linked parameter is an existing path inside the chain run dir' ($outputRun.ExitCode -eq 0 -and $second.A.StartsWith($outputRun.RunDir, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $second.A) -and $second.A -eq $second.B)
Check 'manifest records the linked output path' ([string]$outputRun.Manifest.steps[0].outputs.png -eq $second.A)
Check 'manifest.json is written once at the chain root' (Test-Path (Join-Path $outputRun.RunDir 'manifest.json'))

Write-Output '5: shot-retest baseline from the previous successful run'
$baselineCase = New-Case 'baseline'
$path = Write-ChainFile 'baseline-chain' @((New-Chain 'test.baseline' @(
    (New-Step 'tool.shot' 'now' 'stop'),
    (New-Step 'tool.diff' 'diff' 'stop' ([ordered]@{ a = '${baseline.png}'; b = '${now.png}' })))))
$baselineChain = (Read-OrchRecipeChains -Path $path -Catalog $catalog).Chains[0]
$script:params = @()
$first = Invoke-OrchRecipeChain -Catalog $catalog -Chain $baselineChain -LabRoot $baselineCase -StateRoot $baselineCase -TestStepInvoker $outputInvoker
Check 'first run records a baseline and marks the diff not-run' ($first.ExitCode -eq 0 -and [string]$first.Manifest.steps[1].status -eq 'not-run' -and [string]$first.Manifest.steps[1].detail -eq 'not-run: no baseline' -and -not [bool]$first.Manifest.baseline.used)
Start-Sleep -Milliseconds 30
$second = Invoke-OrchRecipeChain -Catalog $catalog -Chain $baselineChain -LabRoot $baselineCase -StateRoot $baselineCase -TestStepInvoker $outputInvoker
$baselineParam = $script:params[$script:params.Count - 1]
Check 'second run uses the previous successful baseline' ([bool]$second.Manifest.baseline.used -and [string]$second.Manifest.baseline.sourceRun -eq [string]$first.RunDir -and [string]$second.Manifest.steps[1].status -eq 'passed')
Check 'baseline path is copied inside the second chain run dir' ($baselineParam.A.StartsWith($second.RunDir, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path -LiteralPath $baselineParam.A))

Write-Output '6: repeat warm-up and percentiles'
$script:seq = 0; $script:values = @(999, 10, 20, 30, 40)
$repeatInvoker = {
    param($Ctx)
    $script:seq++
    return [pscustomobject]@{ WallMs = [double]$Ctx.Values[$script:seq - 1]; Status = 'passed'; StartedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow)); EndedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow)); Steps = @() }
}
$batch = Invoke-OrchRecipeBenchRepeat -Repeat 4 -Invoker $repeatInvoker -Context @{ Values = $script:values }
Check 'repeat runs one excluded warm-up then N samples' ($script:seq -eq 5 -and @($batch.Samples).Count -eq 4 -and [double]$batch.Warmup.WallMs -eq 999)
Check 'nearest-rank p50/p95/min/max are correct' ([double]$batch.Stats.P50 -eq 20 -and [double]$batch.Stats.P95 -eq 40 -and [double]$batch.Stats.Min -eq 10 -and [double]$batch.Stats.Max -eq 40)
$stats = Get-OrchRecipeBenchStats @(10, 20, 30, 40)
Check 'percentile helper matches the repeat summary' ([double]$stats.P50 -eq 20 -and [double]$stats.P95 -eq 40)
$benchCase = New-Case 'bench'
$samples = @($batch.Samples)
$null = Add-OrchRecipeBenchRecord -StateRoot $benchCase -Id 'unity.editor-version' -Kind 'recipe' -Title 'Version' -Repeat 4 -Samples $samples -StartedUtc ([string]$samples[0].StartedUtc) -EndedUtc ([string]$samples[0].EndedUtc)
$logLines = @(Get-Content (Join-Path $benchCase 'usage\recipe-bench.jsonl'))
Check 'warm-up is excluded from the JSONL log' ($logLines.Count -eq 4)
$summary = Read-OrchRecipeBenchSummary $benchCase
Check 'summary stores the latest p50 and sample count' ([double]$summary.entries.'unity.editor-version'.latest.p50Ms -eq 20 -and [int]$summary.entries.'unity.editor-version'.latest.samples -eq 4)

Write-Output '7: JSONL is capped at 500 lines'
$capCase = New-Case 'cap'
for ($i = 0; $i -lt 505; $i++) { Add-OrchRecipeBenchJsonLine -StateRoot $capCase -Record ([ordered]@{ schema = 'orch.recipe.bench.line/1'; n = $i }) }
$capLines = @(Get-Content (Join-Path $capCase 'usage\recipe-bench.jsonl'))
Check 'JSONL keeps exactly the last 500 lines' ($capLines.Count -eq 500 -and $capLines[0] -match '"n":5' -and $capLines[499] -match '"n":504')

Write-Output '8: card improvement and escaping'
$cardCase = New-Case 'card'
$hostile = '<img src=x onerror=alert(1)>'
$firstSamples = @((New-Sample 100), (New-Sample 110), (New-Sample 90))
$null = Add-OrchRecipeBenchRecord -StateRoot $cardCase -Id 'unity.editor-version' -Kind 'recipe' -Title $hostile -Repeat 3 -Samples $firstSamples -StartedUtc ([string]$firstSamples[0].StartedUtc) -EndedUtc ([string]$firstSamples[0].EndedUtc)
$view = Read-OrchUsageRecipeBench $cardCase
$card = Get-OrchUsageRecipeBenchCardHtml $cardCase
Check 'one batch leaves both improvement cells blank' (@($view.entries).Count -eq 1 -and [string](Get-OrchUsageRecipeBenchImprovement $view.entries[0].latest $view.entries[0].history 'last') -eq '' -and $card.Contains('<td class="num">—</td><td class="num">—</td>'))
Check 'hostile title is HTML-escaped' ($card.Contains('&lt;img src=x onerror=alert(1)&gt;') -and -not $card.Contains('<img src=x onerror=alert(1)>'))
Start-Sleep -Milliseconds 20
$secondSamples = @((New-Sample 50), (New-Sample 60), (New-Sample 40))
$null = Add-OrchRecipeBenchRecord -StateRoot $cardCase -Id 'unity.editor-version' -Kind 'recipe' -Title $hostile -Repeat 3 -Samples $secondSamples -StartedUtc ([string]$secondSamples[0].StartedUtc) -EndedUtc ([string]$secondSamples[0].EndedUtc)
$view = Read-OrchUsageRecipeBench $cardCase
$card2 = Get-OrchUsageRecipeBenchCardHtml $cardCase
Check 'two comparable runs produce improvement on p50' ([string](Get-OrchUsageRecipeBenchImprovement $view.entries[0].latest $view.entries[0].history 'last') -eq '50.0%' -and [string](Get-OrchUsageRecipeBenchImprovement $view.entries[0].latest $view.entries[0].history 'first') -eq '50.0%' -and ([regex]::Matches($card2, '>50\.0%</td>').Count -eq 2) -and $card2.Contains('>CLI toolkit speed<'))
$script:OrchUsageRecipeBenchStateRoot = $cardCase
$pageCard = Get-OrchUsageUnityChecksHtml ([pscustomobject]@{ available = $false })
Check 'the speed card renders after the existing Unity checks card' ($pageCard.IndexOf('id="unity-checks-card"') -ge 0 -and $pageCard.IndexOf('id="recipe-bench-card"') -gt $pageCard.IndexOf('id="unity-checks-card"'))
$futurePath = Join-Path $cardCase 'usage\recipe-bench.json'
$futureDoc = [IO.File]::ReadAllText($futurePath, [Text.Encoding]::UTF8) | ConvertFrom-Json
$futureDoc.generatedUtc = '2099-01-01T00:00:00.000Z'
[IO.File]::WriteAllText($futurePath, ($futureDoc | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))
Check 'future generated timestamp fails closed' (-not (Read-OrchUsageRecipeBench $cardCase).available)
$futureDoc.generatedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow))
$futureDoc.entries | Add-Member -NotePropertyName 'evil.id' -NotePropertyValue $futureDoc.entries.'unity.editor-version'
[IO.File]::WriteAllText($futurePath, ($futureDoc | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))
Check 'unknown ids fail closed' (-not (Read-OrchUsageRecipeBench $cardCase).available)

Write-Output '9: CLI Run -Repeat records three samples and excludes the warm-up'
$cliCase = New-Case 'cli-repeat'; Book-And-Go $cliCase 'e1' 'editor' 'alice'
$fake = Join-Path $cliCase 'fake.ps1'
[IO.File]::WriteAllText($fake, '[Console]::Out.WriteLine(''{"result":"6000.3.10f1"}''); exit 0', (New-Object Text.UTF8Encoding($false)))
$recipeExe = Join-Path $orch 'Invoke-OrchRecipe.ps1'
$cli = Invoke-Cli @($recipeExe, 'Run', '-Recipe', 'unity.editor-version', '-StateRoot', $cliCase, '-Slot', 'e1', '-TestExecutorPath', $fake, '-Repeat', '3', '-Json') $cliCase
$cliResult = $null
try { $cliResult = $cli.out | ConvertFrom-Json } catch { }
Check 'CLI repeat run passes and reports three measured samples' ($cli.exit -eq 0 -and $null -ne $cliResult -and [string]$cliResult.status -eq 'passed' -and [int]$cliResult.bench.samples -eq 3 -and [bool]$cliResult.bench.warmup -and [double]$cliResult.bench.p50Ms -ge 0)
$cliLog = @(Get-Content (Join-Path $cliCase 'usage\recipe-bench.jsonl'))
$cliSummary = Read-OrchRecipeBenchSummary $cliCase
Check 'CLI repeat writes exactly the measured samples and one summary' ($cliLog.Count -eq 3 -and [int]$cliSummary.entries.'unity.editor-version'.latest.samples -eq 3)

Write-Output ''
Write-Output ("$script:checks checks passed. Evidence: $runRoot")
exit 0
