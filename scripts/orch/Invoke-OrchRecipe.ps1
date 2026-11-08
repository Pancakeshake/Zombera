# Invoke-OrchRecipe.ps1 - native Windows PowerShell 5.1 entry point for the fixed recipe catalog.
# Modes: List (default with no recipe), Plan (default with -Recipe), explicit Run,
# and Chain (List / Plan -Chain / Run -Chain) with optional -Repeat for both Run forms.
[CmdletBinding(PositionalBinding = $false)]
param([Parameter(ValueFromRemainingArguments = $true)][string[]] $RawArgs)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
. (Join-Path $PSScriptRoot 'OrchStore.ps1')
. (Join-Path $PSScriptRoot 'OrchProcessTree.ps1')
. (Join-Path $PSScriptRoot 'OrchGateCommands.ps1')
. (Join-Path $PSScriptRoot 'tools\OrchToolStreamCapture.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipePaths.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeCatalog.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeGate.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeProcess.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeValidate.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeRun.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeChain.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeChainRun.ps1')
. (Join-Path $PSScriptRoot 'OrchRecipeBench.ps1')

$script:OrchRecipeRepo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$script:OrchRecipeLiveState = 'A:\Zombera\artifacts\orch'

function Write-OrchRecipeUsage {
    $lines = @(
        'usage: Invoke-OrchRecipe.ps1 List [-Json]',
        '       Invoke-OrchRecipe.ps1 Plan -Recipe <id> [-InputDir <abs>] [-ExpectedCount <n>] [-ExpectedFaces <n>] [-Param key=value] ...',
        '       Invoke-OrchRecipe.ps1 Run  -Recipe <id> -Slot <id> [-StateRoot <abs>] [-InputDir <abs>] [-Repeat <1..20>] [-Param key=value] ...',
        '       Invoke-OrchRecipe.ps1 Chain List [-Json]',
        '       Invoke-OrchRecipe.ps1 Chain -Chain <id> [-Json]',
        '       Invoke-OrchRecipe.ps1 Chain -Chain <id> -Run -Slot <id> [-UnitySlot <id>] [-BlenderSlot <id>] [-Repeat <1..20>]',
        '  Unity recipes take no parameters. blender.fbx-audit needs -InputDir inside -LabRoot.',
        '  A chain run checks every kind it needs before its first step. Run never accepts a script or executable path.'
    )
    [Console]::Error.WriteLine(($lines -join [Environment]::NewLine))
}

function Resolve-OrchRecipeStateRoot {
    param([string] $Value, [string] $LabRoot)
    if ([string]::IsNullOrWhiteSpace($Value)) { return $script:OrchRecipeLiveState }
    $full = ConvertTo-OrchRecipeAbsolutePath $Value 'StateRoot'
    $testState = Join-Path (Resolve-OrchRecipeLabRoot $LabRoot) 'test-state'
    if ($full.Equals($script:OrchRecipeLiveState, [StringComparison]::OrdinalIgnoreCase)) { return $full }
    if (Test-OrchRecipeUnder $full $testState) { return $full }
    throw 'StateRoot must be the live orch state or a directory under the declared lab test-state'
}

function Assert-OrchRecipeTestSeam {
    param([string] $StateRoot)
    if (-not (Test-OrchUnderTestState $StateRoot)) {
        throw 'test executor, timeout, identity and project-output seams are allowed only with an ownlab test-state root'
    }
}

function ConvertTo-OrchRecipeParsedArgs {
    param([string[]] $Tokens)
    $parsed = [ordered]@{
        Mode = $null; Recipe = $null; Chain = $null; StateRoot = $null; Slot = $null; LabRoot = $null
        UnitySlot = $null; BlenderSlot = $null; RunFlag = $false; ChainList = $false; Repeat = 0
        Json = $false; Help = $false; Params = @{}; TestExecutorPath = $null
        TestTimeoutSeconds = 0; TestIdentity = 'normal'; TestProjectArtifactRoot = $null
    }
    $valueOptions = @{
        '-Recipe' = 'Recipe'; '-Chain' = 'Chain'; '-StateRoot' = 'StateRoot'; '-Slot' = 'Slot'; '-LabRoot' = 'LabRoot'
        '-UnitySlot' = 'UnitySlot'; '-BlenderSlot' = 'BlenderSlot'
        '-InputDir' = 'inputDir'; '-ExpectedCount' = 'expectedCount'; '-ExpectedFaces' = 'expectedFaces'
        '-TestExecutorPath' = 'TestExecutorPath'; '-TestTimeoutSeconds' = 'TestTimeoutSeconds'; '-TestIdentity' = 'TestIdentity'
        '-TestProjectArtifactRoot' = 'TestProjectArtifactRoot'; '-Repeat' = 'Repeat'
    }
    $i = 0
    while ($i -lt @($Tokens).Count) {
        $token = [string]$Tokens[$i]
        if ($token -in @('List', 'Plan', 'Run', 'Chain')) {
            if ($token -eq 'List' -and $parsed.Mode -eq 'Chain') { $parsed.ChainList = $true; $i++; continue }
            if ($null -ne $parsed.Mode) { throw "duplicate mode: $token" }
            $parsed.Mode = $token; $i++; continue
        }
        if ($token -ieq '-Run') { $parsed.RunFlag = $true; $i++; continue }
        if ($token -ieq '-Param') {
            if ($i + 1 -ge @($Tokens).Count) { throw 'option needs a value: -Param' }
            $pair = [string]$Tokens[$i + 1]
            if ([string]::IsNullOrWhiteSpace($pair)) { throw 'option needs a non-empty value: -Param' }
            if (Test-OrchRecipeControlChars $pair) { throw 'option value contains control characters: -Param' }
            $split = $pair.IndexOf('=')
            if ($split -lt 1) { throw '-Param must be key=value' }
            $paramKey = $pair.Substring(0, $split)
            $paramValue = $pair.Substring($split + 1)
            if ($parsed.Params.Contains($paramKey)) { throw "duplicate -Param: $paramKey" }
            $parsed.Params[$paramKey] = $paramValue
            $i += 2; continue
        }
        if ($token -ieq '-Json') { $parsed.Json = $true; $i++; continue }
        if ($token -ieq '-Help' -or $token -ieq '--help' -or $token -eq '-?') { $parsed.Help = $true; $i++; continue }
        if (-not $valueOptions.ContainsKey($token)) { throw "unknown option: $token" }
        if ($i + 1 -ge @($Tokens).Count) { throw "option needs a value: $token" }
        $value = [string]$Tokens[$i + 1]
        if ([string]::IsNullOrWhiteSpace($value)) { throw "option needs a non-empty value: $token" }
        if (Test-OrchRecipeControlChars $value) { throw "option value contains control characters: $token" }
        $key = $valueOptions[$token]
        if ($key -in @('inputDir', 'expectedCount', 'expectedFaces')) { $parsed.Params[$key] = $value }
        elseif ($key -eq 'Repeat') {
            $n = 0
            if (-not [int]::TryParse($value, [ref]$n) -or $n -lt 1 -or $n -gt 20) { throw '-Repeat must be 1..20' }
            $parsed.Repeat = $n
        } elseif ($key -eq 'TestTimeoutSeconds') {
            $n = 0
            if (-not [int]::TryParse($value, [ref]$n) -or $n -lt 1 -or $n -gt 300) { throw '-TestTimeoutSeconds must be 1..300' }
            $parsed.TestTimeoutSeconds = $n
        } else { $parsed[$key] = $value }
        $i += 2
    }
    return $parsed
}

function Get-OrchRecipeListRows {
    param($Catalog)
    $rows = New-Object System.Collections.ArrayList
    foreach ($recipe in @($Catalog.Recipes)) {
        $params = @()
        foreach ($name in @($recipe.parameters.PSObject.Properties.Name | Where-Object { $_ })) {
            $def = $recipe.parameters.$name
            $required = if ([bool]$def.required) { 'required' } else { 'optional' }
            $bounds = if ([string]$def.type -eq 'int') { " $($def.min)..$($def.max)" } else { '' }
            $params += "$name($($def.type), $required$bounds)"
        }
        [void]$rows.Add([ordered]@{
            id = [string]$recipe.id; kind = [string]$recipe.kind; title = [string]$recipe.title
            timeoutSeconds = [int]$recipe.limits.timeoutSeconds; parameters = @($params)
            projectOutputs = @($recipe.projectOutputs | ForEach-Object { [string]$_.path })
        })
    }
    return @($rows)
}

function Get-OrchRecipeChainListRows {
    param($Chains)
    $rows = New-Object System.Collections.ArrayList
    foreach ($chain in @($Chains.Chains)) {
        [void]$rows.Add([ordered]@{
            id = [string]$chain.id; title = [string]$chain.title; steps = @($chain.steps).Count
            recipes = @($chain.steps | ForEach-Object { [string]$_.recipe })
        })
    }
    return @($rows)
}

function Get-OrchRecipeWorstExitCode {
    param([object[]] $Samples)
    $status = Get-OrchRecipeBenchRecordedStatus $Samples
    return (Get-OrchRecipeExitCode $status)
}

function Write-OrchRecipeBenchQuiet {
    param([string] $StateRoot, [string] $Id, [string] $Kind, [string] $Title, [int] $Repeat, [object[]] $Samples)
    try {
        $null = Add-OrchRecipeBenchRecord -StateRoot $StateRoot -Id $Id -Kind $Kind -Title $Title `
            -Repeat $Repeat -Samples $Samples -StartedUtc ([string]$Samples[0].StartedUtc) -EndedUtc ([string]$Samples[0].EndedUtc)
    } catch {
        [Console]::Error.WriteLine("orch-recipe-bench: $($_.Exception.Message)")
    }
}

function Invoke-OrchRecipeEntry {
    param([string[]] $Tokens)
    try { $parsed = ConvertTo-OrchRecipeParsedArgs $Tokens }
    catch { Write-OrchRecipeUsage; [Console]::Error.WriteLine("orch-recipe: $($_.Exception.Message)"); return 3 }
    if ($parsed.Help) { Write-OrchRecipeUsage; return 0 }
    if ([string]::IsNullOrWhiteSpace($parsed.LabRoot)) { $parsed.LabRoot = $script:OrchRecipeRepo }
    if ($parsed.RunFlag -and $parsed.Mode -ne 'Chain') { [Console]::Error.WriteLine('orch-recipe: -Run is only valid with Chain'); return 3 }
    if ($parsed.Mode -eq 'Chain' -and $parsed.Recipe) { [Console]::Error.WriteLine('orch-recipe: Chain does not take -Recipe'); return 3 }
    if ($parsed.Mode -ne 'Chain' -and $parsed.Chain) { [Console]::Error.WriteLine('orch-recipe: -Chain is only valid with Chain'); return 3 }
    if ($parsed.Mode -in @('Plan', 'Run') -and $parsed.RunFlag) { [Console]::Error.WriteLine('orch-recipe: -Run is only valid with Chain'); return 3 }
    try {
        $catalog = Read-OrchRecipeCatalog
        $labRoot = Resolve-OrchRecipeLabRoot $parsed.LabRoot
        $mode = $parsed.Mode
        if ($null -eq $mode) { $mode = if ($parsed.Chain) { 'Chain' } elseif ($parsed.Recipe) { 'Plan' } else { 'List' } }

        if ($mode -eq 'List') {
            if ($parsed.Recipe) { throw 'List does not take -Recipe' }
            if ($parsed.Params.Count -gt 0 -or $parsed.TestExecutorPath -or $parsed.TestTimeoutSeconds -gt 0 -or $parsed.TestIdentity -ne 'normal' -or $parsed.TestProjectArtifactRoot -or $parsed.Repeat -gt 0) {
                throw 'List does not take recipe parameters, repeat or test seams'
            }
            $rows = @(Get-OrchRecipeListRows $catalog)
            if ($parsed.Json) {
                [Console]::Out.WriteLine(([ordered]@{ schema = 'orch.recipe.list/1'; recipes = $rows } | ConvertTo-Json -Depth 8))
            } else {
                foreach ($row in $rows) {
                    [Console]::Out.WriteLine(('{0}  kind={1}  timeout={2}s  {3}' -f $row.id, $row.kind, $row.timeoutSeconds, $row.title))
                    if ($row.parameters.Count -gt 0) { [Console]::Out.WriteLine(('  params: ' + ($row.parameters -join ', '))) }
                    if (@($row.projectOutputs).Count -gt 0) { [Console]::Out.WriteLine(('  known project output: ' + ($row.projectOutputs -join ', '))) }
                }
            }
            return 0
        }

        if ($mode -eq 'Chain') {
            if ($parsed.Params.Count -gt 0) { throw 'Chain does not take -Param; set params in the chain step' }
            $chains = Read-OrchRecipeChains -Path $null -Catalog $catalog
            if ([string]::IsNullOrWhiteSpace($parsed.Chain)) {
                if ($parsed.RunFlag) { throw 'Chain -Run needs -Chain <id>' }
                if ($parsed.Params.Count -gt 0 -or $parsed.Slot -or $parsed.UnitySlot -or $parsed.BlenderSlot -or $parsed.StateRoot -or $parsed.Repeat -gt 0) {
                    throw 'Chain List does not take run options'
                }
                $rows = @(Get-OrchRecipeChainListRows $chains)
                if ($parsed.Json) {
                    [Console]::Out.WriteLine(([ordered]@{ schema = 'orch.recipe.chain-list/1'; chains = $rows } | ConvertTo-Json -Depth 8))
                } else {
                    foreach ($row in $rows) { [Console]::Out.WriteLine(('{0}  steps={1}  {2}' -f $row.id, $row.steps, $row.title)) }
                }
                return 0
            }
            $chain = Get-OrchRecipeChainById $chains $parsed.Chain
            $stateRoot = $null
            if (-not $parsed.RunFlag) {
                if ($parsed.TestExecutorPath -or $parsed.TestTimeoutSeconds -gt 0 -or $parsed.TestIdentity -ne 'normal' -or $parsed.TestProjectArtifactRoot) {
                    throw 'test seams are only valid for Chain -Run'
                }
                if ($parsed.Repeat -gt 0) { throw 'Chain Plan does not take -Repeat' }
                if (-not [string]::IsNullOrWhiteSpace($parsed.StateRoot)) { $stateRoot = Resolve-OrchRecipeStateRoot $parsed.StateRoot $labRoot }
                $plan = New-OrchRecipeChainPlan -Catalog $catalog -Chain $chain -LabRoot $labRoot -StateRoot $stateRoot `
                    -Slot $parsed.Slot -UnitySlot $parsed.UnitySlot -BlenderSlot $parsed.BlenderSlot
                [Console]::Out.WriteLine(($plan | ConvertTo-Json -Depth 12))
                return 0
            }
            $stateRoot = Resolve-OrchRecipeStateRoot $parsed.StateRoot $labRoot
            if ($parsed.TestExecutorPath -or $parsed.TestTimeoutSeconds -gt 0 -or $parsed.TestIdentity -ne 'normal' -or $parsed.TestProjectArtifactRoot) {
                Assert-OrchRecipeTestSeam $stateRoot
            }
            $projectRoot = Resolve-OrchRecipeProjectArtifactRoot -TestRoot $parsed.TestProjectArtifactRoot -StateRoot $stateRoot
            $repeat = $parsed.Repeat
            $ctx = @{
                Catalog = $catalog; Chain = $chain; LabRoot = $labRoot; StateRoot = $stateRoot
                Slot = $parsed.Slot; UnitySlot = $parsed.UnitySlot; BlenderSlot = $parsed.BlenderSlot
                TestExecutorPath = $parsed.TestExecutorPath; TestTimeoutSeconds = $parsed.TestTimeoutSeconds
                TestIdentity = $parsed.TestIdentity; ProjectRoot = $projectRoot
            }
            $invokeChain = {
                param($Ctx)
                $sampleStart = Get-OrchRecipeUtcNow
                $clock = [Diagnostics.Stopwatch]::StartNew()
                $chainRun = Invoke-OrchRecipeChain -Catalog $Ctx.Catalog -Chain $Ctx.Chain -LabRoot $Ctx.LabRoot -StateRoot $Ctx.StateRoot `
                    -Slot $Ctx.Slot -UnitySlot $Ctx.UnitySlot -BlenderSlot $Ctx.BlenderSlot `
                    -TestExecutorPath $Ctx.TestExecutorPath -TestTimeoutSeconds $Ctx.TestTimeoutSeconds `
                    -TestIdentity $Ctx.TestIdentity -ProjectArtifactRoot $Ctx.ProjectRoot
                $clock.Stop()
                $stepRows = @()
                foreach ($step in @($chainRun.Manifest.steps)) {
                    $stepRows += [pscustomobject]@{ Alias = [string]$step.alias; Recipe = [string]$step.recipe; WallMs = [int]$step.wallMs; Status = [string]$step.status }
                }
                return [pscustomobject]@{
                    WallMs = [int]$clock.ElapsedMilliseconds; Status = [string]$chainRun.Manifest.status; ExitCode = [int]$chainRun.ExitCode
                    StartedUtc = $sampleStart; EndedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow)); Steps = @($stepRows); Result = $chainRun
                }
            }
            $batch = Invoke-OrchRecipeBenchRepeat -Repeat $repeat -Invoker $invokeChain -Context $ctx
            $samples = @($batch.Samples)
            $last = $samples[$samples.Count - 1]
            $repeatSamples = if ($repeat -ge 1) { $repeat } else { 1 }
            Write-OrchRecipeBenchQuiet $stateRoot ([string]$chain.id) 'chain' ([string]$chain.title) $repeatSamples $samples
            $manifest = $last.Result.Manifest
            $manifest['bench'] = [ordered]@{
                warmup = ($null -ne $batch.Warmup); samples = $samples.Count; repeat = $repeat
                p50Ms = [double]$batch.Stats.P50; p95Ms = [double]$batch.Stats.P95
                minMs = [double]$batch.Stats.Min; maxMs = [double]$batch.Stats.Max
            }
            if ($parsed.Json) {
                [Console]::Out.WriteLine(($manifest | ConvertTo-Json -Depth 12))
            } else {
                [Console]::Out.WriteLine(('chain={0} status={1} exit={2} totalMs={3} runDir={4}' -f $manifest.chain, $manifest.status, $last.ExitCode, $manifest.totalMs, $manifest.runDir))
                foreach ($step in @($manifest.steps)) {
                    [Console]::Out.WriteLine(('step {0} recipe={1} status={2} wallMs={3}' -f $step.alias, $step.recipe, $step.status, $step.wallMs))
                }
                [Console]::Out.WriteLine(('baseline: used={0} sourceRun={1}' -f $manifest.baseline.used, $manifest.baseline.sourceRun))
                if ($repeat -ge 1) {
                    $b = $manifest.bench
                    [Console]::Out.WriteLine(('repeat: warmup=1 samples={0} p50={1}ms p95={2}ms min={3}ms max={4}ms' -f $b.samples, $b.p50Ms, $b.p95Ms, $b.minMs, $b.maxMs))
                }
                [Console]::Out.WriteLine(('manifest: ' + $last.Result.ManifestPath))
            }
            return (Get-OrchRecipeWorstExitCode $samples)
        }

        if (-not $parsed.Recipe) { throw "$mode needs -Recipe" }
        $recipe = Get-OrchRecipeById $catalog $parsed.Recipe
        $parameters = Resolve-OrchRecipeParameters -Recipe $recipe -Params $parsed.Params
        $stateRoot = $null
        if ($mode -eq 'Run') {
            $stateRoot = Resolve-OrchRecipeStateRoot $parsed.StateRoot $labRoot
            if ($parsed.TestExecutorPath -or $parsed.TestTimeoutSeconds -gt 0 -or $parsed.TestIdentity -ne 'normal' -or $parsed.TestProjectArtifactRoot) {
                Assert-OrchRecipeTestSeam $stateRoot
            }
        } elseif ($parsed.TestExecutorPath -or $parsed.TestTimeoutSeconds -gt 0 -or $parsed.TestIdentity -ne 'normal' -or $parsed.TestProjectArtifactRoot) {
            throw 'test seams are only valid for Run'
        } elseif (-not [string]::IsNullOrWhiteSpace($parsed.StateRoot)) {
            $stateRoot = Resolve-OrchRecipeStateRoot $parsed.StateRoot $labRoot
        }

        if ($mode -eq 'Plan') {
            if ($parsed.Chain) { throw 'Plan does not take -Chain' }
            if ($parsed.Repeat -gt 0) { throw 'Plan does not take -Repeat' }
            $adapter = Get-OrchRecipeAdapterPath
            $exe = $null
            if ([string]$recipe.operation -eq 'offline-lab') {
                try { $exe = Resolve-OrchRecipeOfflineLabExecutable -TestExecutorPath $null -StateRoot $stateRoot } catch { $exe = $null }
            } elseif ([string]$recipe.operation -eq 'player-drive') {
                try { $exe = Resolve-OrchRecipePlayerDriveExecutable -TestExecutorPath $null -StateRoot $stateRoot } catch { $exe = $null }
            } else {
                try { $exe = Resolve-OrchRecipeExecutable -Recipe $recipe -TestExecutorPath $null -StateRoot $stateRoot } catch { $exe = $null }
            }
            $input = $null
            if ([string]$recipe.kind -eq 'blender') {
                $input = Resolve-OrchRecipeFbxInput -InputDir ([string]$parameters['inputDir']) -LabRoot $labRoot -MaxFiles 200
            }
            $plan = New-OrchRecipePlan -Catalog $catalog -Recipe $recipe -Parameters $parameters -LabRoot $labRoot `
                -RunDir $null -StateRoot $stateRoot -Slot $parsed.Slot -ExecutablePath $exe -AdapterPath $adapter -InputInfo $input `
                -ProjectArtifactRoot 'A:\Zombera'
            [Console]::Out.WriteLine(($plan | ConvertTo-Json -Depth 12))
            return 0
        }

        $projectRoot = Resolve-OrchRecipeProjectArtifactRoot -TestRoot $parsed.TestProjectArtifactRoot -StateRoot $stateRoot
        $repeat = $parsed.Repeat
        $ctx = @{
            Catalog = $catalog; Recipe = $recipe; Parameters = $parameters; LabRoot = $labRoot; StateRoot = $stateRoot
            Slot = $parsed.Slot; TestExecutorPath = $parsed.TestExecutorPath; TestTimeoutSeconds = $parsed.TestTimeoutSeconds
            TestIdentity = $parsed.TestIdentity; ProjectRoot = $projectRoot
        }
        $invokeRun = {
            param($Ctx)
            $sampleStart = Get-OrchRecipeUtcNow
            $clock = [Diagnostics.Stopwatch]::StartNew()
            $run = Invoke-OrchRecipeRun -Catalog $Ctx.Catalog -Recipe $Ctx.Recipe -Parameters $Ctx.Parameters -LabRoot $Ctx.LabRoot `
                -StateRoot $Ctx.StateRoot -Slot $Ctx.Slot -TestExecutorPath $Ctx.TestExecutorPath `
                -TestTimeoutSeconds $Ctx.TestTimeoutSeconds -TestIdentity $Ctx.TestIdentity `
                -ProjectArtifactRoot $Ctx.ProjectRoot
            $clock.Stop()
            $stepRows = @([pscustomobject]@{ Alias = 'recipe'; Recipe = [string]$Ctx.Recipe.id; WallMs = [int]$clock.ElapsedMilliseconds; Status = [string]$run.Result.status })
            return [pscustomobject]@{
                WallMs = [int]$clock.ElapsedMilliseconds; Status = [string]$run.Result.status; ExitCode = [int]$run.ExitCode
                StartedUtc = $sampleStart; EndedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow)); Steps = @($stepRows); Result = $run
            }
        }
        $batch = Invoke-OrchRecipeBenchRepeat -Repeat $repeat -Invoker $invokeRun -Context $ctx
        $samples = @($batch.Samples)
        $last = $samples[$samples.Count - 1]
        $repeatSamples = if ($repeat -ge 1) { $repeat } else { 1 }
        Write-OrchRecipeBenchQuiet $stateRoot ([string]$recipe.id) 'recipe' ([string]$recipe.title) $repeatSamples $samples
        $runResult = $last.Result.Result
        if ($repeat -ge 1) {
            $runResult['bench'] = [ordered]@{
                warmup = ($null -ne $batch.Warmup); samples = $samples.Count; repeat = $repeat
                p50Ms = [double]$batch.Stats.P50; p95Ms = [double]$batch.Stats.P95
                minMs = [double]$batch.Stats.Min; maxMs = [double]$batch.Stats.Max
            }
        }
        if ($parsed.Json) {
            [Console]::Out.WriteLine(($runResult | ConvertTo-Json -Depth 12))
        } else {
            $r = $runResult
            [Console]::Out.WriteLine(('recipe={0} status={1} error={2} exit={3} timedOut={4}' -f $r.recipe, $r.status, $r.errorCode, $r.processExit, $r.timedOut))
            [Console]::Out.WriteLine(('durations: totalMs={0} processMs={1} validationMs={2}' -f $r.durationMs, $r.processDurationMs, $r.validationDurationMs))
            [Console]::Out.WriteLine(('artifacts: runDir={0} plan={1} result={2}' -f $r.artifacts.runDir, $r.artifacts.plan, $r.artifacts.result))
            foreach ($c in @($r.checks)) { [Console]::Out.WriteLine(('check {0} {1} {2}' -f $c.name, $(if ($c.ok) { 'ok' } else { 'FAIL' }), $c.detail)) }
            if ($repeat -ge 1) {
                $b = $runResult.bench
                [Console]::Out.WriteLine(('repeat: warmup=1 samples={0} p50={1}ms p95={2}ms min={3}ms max={4}ms' -f $b.samples, $b.p50Ms, $b.p95Ms, $b.minMs, $b.maxMs))
            }
        }
        return (Get-OrchRecipeWorstExitCode $samples)
    } catch {
        [Console]::Error.WriteLine("orch-recipe: $($_.Exception.Message)")
        return 3
    }
}

$code = Invoke-OrchRecipeEntry $RawArgs
exit $code
