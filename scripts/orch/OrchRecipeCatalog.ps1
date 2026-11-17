# OrchRecipeCatalog.ps1 - fixed allowlisted recipe data, parameter validation and immutable plans.
# The catalog contains no executable, script, argument or code fields. Operations are mapped
# here to fixed argv; a catalog edit can only change ids, limits and parameter bounds.

$script:OrchRecipeIds = @(
    'unity.editor-version',
    'unity.harness-status',
    'unity.harness-selfcheck',
    'blender.fbx-audit',
    'unity.status',
    'unity.eval-ping',
    'unity.editor-state',
    'unity.compile-check',
    'unity.console-delta',
    'unity.editmode-tests',
    'unity.recompile',
    'unity.screenshot-camera',
    'unity.screenshot-sceneview',
    'blender.startup-ping',
    'unity.dev-build',
    'unity.playtest-baseline',
    'world.offline-lab',
    'tool.player-drive',
    'tool.image-diff'
)

# Kind/operation/validation are fixed in code. Outputs are simple relative file names; the
# catalog may only repeat them, never invent an output path. tool.image-diff has no process.
$script:OrchRecipeOperations = @{
    'unity.editor-version' = @{ Kind = 'unity'; Operation = 'editor-version'; Validation = 'unity.version'; Outputs = @() }
    'unity.harness-status' = @{ Kind = 'unity'; Operation = 'harness-status'; Validation = 'unity.harness-status'; Outputs = @() }
    'unity.harness-selfcheck' = @{ Kind = 'unity'; Operation = 'harness-selfcheck'; Validation = 'unity.harness-selfcheck'; Outputs = @() }
    'blender.fbx-audit' = @{ Kind = 'blender'; Operation = 'fbx-audit'; Validation = 'blender.fbx-audit'; Outputs = @() }
    'unity.status' = @{ Kind = 'unity'; Operation = 'status'; Validation = 'unity.status'; Outputs = @() }
    'unity.eval-ping' = @{ Kind = 'unity'; Operation = 'eval-ping'; Validation = 'unity.eval-ping'; Outputs = @() }
    'unity.editor-state' = @{ Kind = 'unity'; Operation = 'editor-state'; Validation = 'unity.editor-state'; Outputs = @() }
    'unity.compile-check' = @{ Kind = 'unity'; Operation = 'compile-check'; Validation = 'unity.compile-check'; Outputs = @() }
    'unity.console-delta' = @{
        Kind = 'unity'; Operation = 'console-delta'; Validation = 'unity.console-delta'
        Outputs = @(@{ Name = 'counts'; Path = 'console-delta.json' }, @{ Name = 'lines'; Path = 'console-delta.txt' })
    }
    'unity.editmode-tests' = @{
        Kind = 'unity'; Operation = 'editmode-tests'; Validation = 'unity.editmode-tests'
        Outputs = @(
            @{ Name = 'counts'; Path = 'editmode-tests.json' },
            @{ Name = 'lines'; Path = 'editmode-tests.txt' },
            @{ Name = 'evalBefore'; Path = 'eval-before.txt' },
            @{ Name = 'evalAfter'; Path = 'eval-after.txt' }
        )
    }
    'unity.recompile' = @{ Kind = 'unity'; Operation = 'recompile'; Validation = 'unity.recompile'; Outputs = @() }
    'unity.screenshot-camera' = @{ Kind = 'unity'; Operation = 'screenshot-camera'; Validation = 'unity.screenshot-camera'; Outputs = @(@{ Name = 'png'; Path = 'screenshot-camera.png' }) }
    'unity.screenshot-sceneview' = @{ Kind = 'unity'; Operation = 'screenshot-sceneview'; Validation = 'unity.screenshot-sceneview'; Outputs = @(@{ Name = 'png'; Path = 'screenshot-sceneview.png' }) }
    'blender.startup-ping' = @{ Kind = 'blender'; Operation = 'startup-ping'; Validation = 'blender.startup-ping'; Outputs = @() }
    'unity.dev-build' = @{
        Kind = 'unity'; Operation = 'dev-build'; Validation = 'unity.dev-build'
        Outputs = @(
            @{ Name = 'devBuild'; Path = 'dev-build.json' },
            @{ Name = 'lastBuild'; Path = 'last-build.txt' },
            @{ Name = 'lastBuildPrior'; Path = 'last-build-prior.txt' },
            @{ Name = 'lastJob'; Path = 'last-job.txt' },
            @{ Name = 'pipelineLog'; Path = 'editor-log-pipeline.txt' }
        )
    }
    'unity.playtest-baseline' = @{
        Kind = 'unity'; Operation = 'playtest-baseline'; Validation = 'unity.playtest-baseline'
        Outputs = @(
            @{ Name = 'playtest'; Path = 'playtest.json' },
            @{ Name = 'run'; Path = 'run.json' },
            @{ Name = 'lastJob'; Path = 'last-job.txt' },
            @{ Name = 'wait'; Path = 'wait-playtest.txt' }
        )
    }
    'world.offline-lab' = @{
        Kind = 'tool'; Operation = 'offline-lab'; Validation = 'tool.offline-lab'
        Outputs = @(
            @{ Name = 'offlineLab'; Path = 'offline-lab.json' },
            @{ Name = 'compile'; Path = 'compile.txt' },
            @{ Name = 'tests'; Path = 'tests.txt' }
        )
    }
    'tool.player-drive' = @{
        Kind = 'tool'; Operation = 'player-drive'; Validation = 'tool.player-drive'
        Outputs = @(
            @{ Name = 'playerDrive'; Path = 'player-drive.json' },
            @{ Name = 'commands'; Path = 'commands.txt' }
        )
    }
    'tool.image-diff' = @{
        Kind = 'tool'; Operation = 'image-diff'; Validation = 'tool.image-diff'
        Outputs = @(@{ Name = 'png'; Path = 'image-diff.png' }, @{ Name = 'counts'; Path = 'image-diff.json' })
    }
}

# String parameters are additionally constrained here, in code, so a catalog edit cannot
# loosen them. The catalog still declares a matching maxLength.
$script:OrchRecipeStringPatterns = @{
    'unity.editmode-tests|filter' = '^[A-Za-z0-9_.]{1,120}$'
    'unity.editmode-tests|filterType' = '^(testName|assembly|category)$'
    'unity.screenshot-camera|camera' = '^[A-Za-z0-9 _.\-]{1,80}$'
}

function Get-OrchRecipeCatalogPath {
    return (Join-Path $PSScriptRoot 'recipes\catalog.json')
}

function Get-OrchRecipeOutputContract {
    param([string] $Id)
    if (-not $script:OrchRecipeOperations.ContainsKey($Id)) { throw "unknown recipe output contract: $Id" }
    $rows = New-Object System.Collections.ArrayList
    foreach ($row in @($script:OrchRecipeOperations[$Id].Outputs)) {
        [void]$rows.Add([pscustomobject]@{ Name = [string]$row.Name; Path = [string]$row.Path })
    }
    return @($rows)
}

function Assert-OrchRecipeObjectKeys {
    param($Object, [string[]] $Allowed, [string] $Where)
    if ($null -eq $Object) { throw "$Where must be an object" }
    foreach ($name in @($Object.PSObject.Properties.Name)) {
        if ($Allowed -notcontains $name) { throw "$Where has an unknown field: $name" }
    }
}

function Assert-OrchRecipeInt {
    param($Value, [string] $Where, [int] $Min, [int] $Max)
    $parsed = 0
    $ok = ($Value -is [int] -or $Value -is [long]) -and [int]::TryParse([string]$Value, [ref]$parsed)
    if (-not $ok -or $parsed -lt $Min -or $parsed -gt $Max) {
        throw "$Where must be an integer in $Min..$Max"
    }
    return $parsed
}

function Read-OrchRecipeCatalog {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { $Path = Get-OrchRecipeCatalogPath }
    if (-not [IO.File]::Exists($Path)) { throw "recipe catalog not found: $Path" }
    try { $doc = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) | ConvertFrom-Json }
    catch { throw 'recipe catalog is not valid JSON' }
    Assert-OrchRecipeObjectKeys $doc @('schema', 'version', 'projectPath', 'recipes') 'catalog'
    if ([string]$doc.schema -cne 'orch.recipe.catalog/1') { throw 'catalog schema mismatch' }
    if ([int]$doc.version -ne 1) { throw 'catalog version mismatch' }
    if ([string]$doc.projectPath -cne 'A:\Zombera') { throw 'catalog projectPath must be exactly A:\Zombera' }
    $recipes = @($doc.recipes)
    if ($recipes.Count -ne $script:OrchRecipeIds.Count) { throw 'catalog must contain exactly the allowlisted recipes' }

    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($recipe in $recipes) {
        Assert-OrchRecipeObjectKeys $recipe @('id', 'title', 'kind', 'operation', 'validation', 'parameters', 'projectOutputs', 'outputs', 'limits') 'recipe'
        $id = [string]$recipe.id
        if ($script:OrchRecipeIds -notcontains $id) { throw "catalog has an unknown recipe: $id" }
        if (-not $seen.Add($id)) { throw "catalog repeats recipe: $id" }
        $expected = $script:OrchRecipeOperations[$id]
        if ([string]$recipe.kind -cne $expected.Kind) { throw "recipe $id has the wrong kind" }
        if ([string]$recipe.operation -cne $expected.Operation) { throw "recipe $id has the wrong operation" }
        if ([string]$recipe.validation -cne $expected.Validation) { throw "recipe $id has the wrong validation" }
        if ([string]::IsNullOrWhiteSpace([string]$recipe.title)) { throw "recipe $id has no title" }

        $outputs = @($recipe.projectOutputs)
        if ($id -eq 'unity.harness-selfcheck') {
            if ($outputs.Count -ne 1) { throw 'selfcheck must declare exactly its one known project artifact' }
            Assert-OrchRecipeObjectKeys $outputs[0] @('path', 'kind') 'selfcheck projectOutput'
            if ([string]$outputs[0].path -cne 'A:\Zombera\artifacts\playtest\selfcheck.txt') { throw 'selfcheck projectOutput path is not the known project artifact' }
            if ([string]$outputs[0].kind -cne 'known-project-artifact') { throw 'selfcheck projectOutput kind is not known-project-artifact' }
        } elseif ($outputs.Count -ne 0) {
            throw "recipe $id must not declare project outputs"
        }

        # Declared run-directory outputs must match the fixed code contract exactly.
        $declaredOutputs = @()
        if ($null -ne $recipe.PSObject.Properties['outputs']) {
            $declaredOutputs = @($recipe.outputs)
        }
        $expectedOutputs = @(Get-OrchRecipeOutputContract $id)
        if ($declaredOutputs.Count -ne $expectedOutputs.Count) {
            throw "recipe $id must declare exactly its fixed output contract"
        }
        for ($oi = 0; $oi -lt $declaredOutputs.Count; $oi++) {
            $declared = $declaredOutputs[$oi]
            Assert-OrchRecipeObjectKeys $declared @('name', 'path') "recipe $id output"
            if ([string]$declared.name -cne [string]$expectedOutputs[$oi].Name) { throw "recipe $id has the wrong output name" }
            if ([string]$declared.path -cne [string]$expectedOutputs[$oi].Path) { throw "recipe $id has the wrong output path" }
            if ([string]$declared.path -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$') { throw "recipe $id output path is not a simple relative file name" }
        }

        Assert-OrchRecipeObjectKeys $recipe.limits @('timeoutSeconds', 'maxStdoutBytes', 'maxStderrBytes') "recipe $id limits"
        $null = Assert-OrchRecipeInt $recipe.limits.timeoutSeconds "recipe $id timeoutSeconds" 1 3600
        $null = Assert-OrchRecipeInt $recipe.limits.maxStdoutBytes "recipe $id maxStdoutBytes" 1024 2097152
        $null = Assert-OrchRecipeInt $recipe.limits.maxStderrBytes "recipe $id maxStderrBytes" 1024 2097152

        foreach ($paramName in @($recipe.parameters.PSObject.Properties.Name | Where-Object { $_ })) {
            $def = $recipe.parameters.$paramName
            Assert-OrchRecipeObjectKeys $def @('type', 'required', 'min', 'max', 'maxLength') "recipe $id parameter $paramName"
            $type = [string]$def.type
            if ($type -notin @('string', 'int')) { throw "recipe $id parameter $paramName has an unsupported type" }
            if ($def.required -isnot [bool]) { throw "recipe $id parameter $paramName required must be a boolean" }
            if ($type -eq 'int') {
                $null = Assert-OrchRecipeInt $def.min "recipe $id parameter $paramName min" 0 2147483647
                $null = Assert-OrchRecipeInt $def.max "recipe $id parameter $paramName max" 0 2147483647
                if ([int]$def.min -gt [int]$def.max) { throw "recipe $id parameter $paramName has min above max" }
            } else {
                $null = Assert-OrchRecipeInt $def.maxLength "recipe $id parameter $paramName maxLength" 1 4096
            }
        }
    }
    foreach ($id in $script:OrchRecipeIds) {
        if (-not $seen.Contains($id)) { throw "catalog is missing recipe: $id" }
    }
    return [pscustomobject]@{
        Schema = [string]$doc.schema
        Version = [int]$doc.version
        ProjectPath = [string]$doc.projectPath
        Recipes = @($recipes)
    }
}

function Get-OrchRecipeById {
    param($Catalog, [string] $Id)
    foreach ($recipe in @($Catalog.Recipes)) {
        if ([string]$recipe.id -ceq $Id) {
            # Remembered only so the FBX-input resolver can tell a non-FBX Blender recipe apart
            # during Plan, before any process exists.
            $script:OrchRecipeLastResolved = $recipe
            return $recipe
        }
    }
    throw "unknown recipe: $Id"
}

function Resolve-OrchRecipeParameters {
    param($Recipe, $Params)
    if ($null -eq $Params) { $Params = @{} }
    $allowed = @($Recipe.parameters.PSObject.Properties.Name | Where-Object { $_ })
    foreach ($key in @($Params.Keys)) {
        if ($allowed -notcontains [string]$key) { throw "unknown parameter for $($Recipe.id): $key" }
    }
    $result = [ordered]@{}
    foreach ($name in $allowed) {
        $def = $Recipe.parameters.$name
        if (-not $Params.Contains($name)) {
            if ([bool]$def.required) { throw "missing required parameter for $($Recipe.id): $name" }
            continue
        }
        $value = $Params[$name]
        if ([string]$def.type -eq 'string') {
            $text = [string]$value
            if ([string]::IsNullOrWhiteSpace($text)) { throw "parameter $name must not be empty" }
            if (Test-OrchRecipeControlChars $text) { throw "parameter $name contains control characters" }
            if ($text.Length -gt [int]$def.maxLength) { throw "parameter $name is too long" }
            $patternKey = ([string]$Recipe.id) + '|' + $name
            if ($script:OrchRecipeStringPatterns.ContainsKey($patternKey)) {
                if (-not [regex]::IsMatch($text, [string]$script:OrchRecipeStringPatterns[$patternKey])) {
                    throw "parameter $name has an invalid format"
                }
            }
            $result[$name] = $text
        } else {
            $parsed = 0
            $style = [Globalization.NumberStyles]::Integer
            $culture = [Globalization.CultureInfo]::InvariantCulture
            if (-not [int]::TryParse([string]$value, $style, $culture, [ref]$parsed)) {
                throw "parameter $name must be an integer"
            }
            if ($parsed -lt [int]$def.min -or $parsed -gt [int]$def.max) {
                throw "parameter $name must be in $($def.min)..$($def.max)"
            }
            $result[$name] = [int]$parsed
        }
    }
    return $result
}

function Get-OrchRecipeArgv {
    param(
        $Catalog, $Recipe, $Parameters, [string] $AdapterPath, [string] $ReportPath,
        [string] $RunDir, [string] $ProjectRoot, [string] $LabRoot
    )
    $id = [string]$Recipe.id
    if ([string]$Recipe.kind -eq 'unity') {
        $project = [string]$Catalog.ProjectPath
        if ([string]$Recipe.operation -eq 'editor-version') {
            return @('command', 'eval', 'return UnityEngine.Application.unityVersion;', '--project-path', $project)
        }
        if ([string]$Recipe.operation -eq 'harness-status') {
            return @('command', 'zombera_playtest_status', '--project-path', $project)
        }
        if ([string]$Recipe.operation -eq 'harness-selfcheck') {
            return @('command', 'zombera_playtest_selfcheck', '--project-path', $project)
        }
        return @(Get-OrchRecipeOpsArgv -Catalog $Catalog -Recipe $Recipe -Parameters $Parameters -RunDir $RunDir -ProjectRoot $ProjectRoot -LabRoot $LabRoot)
    }
    if ([string]$Recipe.kind -eq 'blender') {
        if ([string]$Recipe.operation -eq 'fbx-audit') {
            if ([string]::IsNullOrWhiteSpace($ReportPath)) { $ReportPath = '<artifact-dir>\blender-audit.json' }
            $argv = New-Object System.Collections.ArrayList
            foreach ($a in @('--background', '--factory-startup', '--disable-autoexec', '--python', $AdapterPath, '--',
                    '--dir', [string]$Parameters['inputDir'], '--report', $ReportPath)) {
                [void]$argv.Add([string]$a)
            }
            if ($Parameters.Contains('expectedCount')) { [void]$argv.Add('--expected-count'); [void]$argv.Add([string]$Parameters['expectedCount']) }
            if ($Parameters.Contains('expectedFaces')) { [void]$argv.Add('--expected-faces'); [void]$argv.Add([string]$Parameters['expectedFaces']) }
            return @($argv)
        }
        return @(Get-OrchRecipeOpsArgv -Catalog $Catalog -Recipe $Recipe -Parameters $Parameters -RunDir $RunDir -ProjectRoot $ProjectRoot -LabRoot $LabRoot)
    }
    if ([string]$Recipe.kind -eq 'tool') {
        return @(Get-OrchRecipeOpsArgv -Catalog $Catalog -Recipe $Recipe -Parameters $Parameters -RunDir $RunDir -ProjectRoot $ProjectRoot -LabRoot $LabRoot)
    }
    throw "unsupported recipe kind: $($Recipe.kind)"
}

function New-OrchRecipePlan {
    param(
        $Catalog, $Recipe, $Parameters, [string] $LabRoot, [string] $RunDir,
        [string] $StateRoot, [string] $Slot, [string] $ExecutablePath,
        [string] $AdapterPath, $InputInfo, [string] $ProjectArtifactRoot
    )
    $reportPath = $null
    $stdoutPath = $null; $stderrPath = $null; $resultPath = $null
    if (-not [string]::IsNullOrWhiteSpace($RunDir)) {
        $reportPath = Join-Path $RunDir 'blender-audit.json'
        $stdoutPath = Join-Path $RunDir 'stdout.txt'
        $stderrPath = Join-Path $RunDir 'stderr.txt'
        $resultPath = Join-Path $RunDir 'result.json'
    }
    $argv = @(Get-OrchRecipeArgv -Catalog $Catalog -Recipe $Recipe -Parameters $Parameters -AdapterPath $AdapterPath `
        -ReportPath $reportPath -RunDir $RunDir -ProjectRoot $ProjectArtifactRoot -LabRoot $LabRoot)
    $inputBlock = $null
    $notes = @()
    $op = [string]$Recipe.operation
    if ($op -eq 'fbx-audit') {
        if ($null -ne $InputInfo) {
            $inputBlock = [ordered]@{
                dir = [string]$InputInfo.Dir
                count = [int]$InputInfo.Count
                files = @($InputInfo.Files)
            }
        }
        $notes += 'Validation covers imported geometry, positive weight coverage, armature binding, UVs and a sampled base color.'
        $notes += 'It is not a full weight-sum, posed-animation or render validation.'
    } elseif ($op -eq 'harness-selfcheck') {
        $notes += 'SelfCheck also writes the known project artifact A:\Zombera\artifacts\playtest\selfcheck.txt; this runner snapshots it into the private run directory.'
    } elseif ($op -eq 'status') {
        $notes += 'Observation only: a status response is not proof that the editor is usable for work.'
    } elseif ($op -eq 'eval-ping') {
        $notes += 'Latency probe only: the result must be the literal 1.'
    } elseif ($op -eq 'editor-state') {
        $notes += 'Read-only editor state: isCompiling, isPlaying, isPaused and the dirty open-scene count.'
    } elseif ($op -eq 'compile-check') {
        $notes += 'Compile-only dry run: RecipeNoop.cs is compiled in memory and never loaded into the domain.'
    } elseif ($op -eq 'console-delta') {
        $notes += 'Reads console entries after the persisted cursor and writes only into the private run directory.'
    } elseif ($op -eq 'editmode-tests') {
        $notes += 'Calls Zombera.Editor.SceneDirtiness.ClearForTests before AND after the test run; no scene is ever saved.'
        $notes += 'The filter is required and bounded; the run must report passed/failed/skipped.'
    } elseif ($op -eq 'dev-build') {
        $notes += 'Never saves a scene; the build clears dirty flags in memory.'
        $notes += 'Do not edit a .cs file while the build runs (BuildPlayer then returns result=Unknown in ~1.5 s).'
    } elseif ($op -eq 'playtest-baseline') {
        $notes += 'Active scene must be Boot; the harness never saves a scene.'
        $notes += 'Compare runs only with equal settleSeconds, per frame, interleaved A/B; differences under ~1.5 s are noise (docs/agents/playtest-harness.md).'
    } elseif ($op -eq 'offline-lab') {
        $notes += 'Run-Tests.ps1 writes the shared tools\offline-world\tests\lib and TestResults; do not run while another chat runs that suite.'
    } elseif ($op -eq 'player-drive') {
        $notes += 'Launches artifacts\build\player via explorer; stops only the pid it launched and verified.'
    } elseif ($op -eq 'screenshot-camera' -or $op -eq 'screenshot-sceneview') {
        $notes += 'Renders with a temporary RenderTexture/Texture2D and writes only inside the private run directory.'
        $notes += 'The scene is never modified, saved or entered in play mode.'
    } elseif ($op -eq 'startup-ping') {
        $notes += 'Headless Blender startup probe only; no project file is opened and no autoexec runs.'
    } elseif ($op -eq 'image-diff') {
        $notes += 'No process and no slot: a pure System.Drawing pixel comparison in this process.'
        $notes += 'Inputs must be PNGs inside the lab; the diff PNG is written inside the private run directory.'
    } else {
        $notes += 'Observation only: a status response does not mean the harness passed.'
    }
    $declaredOutputs = @(Get-OrchRecipeOutputContract ([string]$Recipe.id))
    $resolvedOutputs = @()
    foreach ($decl in $declaredOutputs) {
        $outputPath = Resolve-OrchRecipeDeclaredOutputPath -Recipe $Recipe -Parameters $Parameters `
            -Name ([string]$decl.Name) -RunDir $RunDir -LabRoot $LabRoot
        $resolvedOutputs += [ordered]@{ name = [string]$decl.Name; path = $outputPath; defaultPath = [string]$decl.Path }
    }
    $evalBeforeArgv = $null; $evalAfterArgv = $null
    if ($op -eq 'editmode-tests') {
        $evalBeforeArgv = @(Get-OrchRecipeEvalClearArgv -Phase 'before editmode tests' -ProjectPath ([string]$Catalog.ProjectPath))
        $evalAfterArgv = @(Get-OrchRecipeEvalClearArgv -Phase 'after editmode tests' -ProjectPath ([string]$Catalog.ProjectPath))
    }
    $projectOutputs = @()
    foreach ($output in @($Recipe.projectOutputs)) {
        $outputPath = [string]$output.path
        if (-not [string]::IsNullOrWhiteSpace($ProjectArtifactRoot) -and $outputPath.StartsWith('A:\Zombera\', [StringComparison]::OrdinalIgnoreCase)) {
            $outputPath = Join-Path $ProjectArtifactRoot $outputPath.Substring('A:\Zombera\'.Length)
        }
        $projectOutputs += [ordered]@{ path = $outputPath; kind = [string]$output.kind }
    }
    $projectPath = $null
    if ([string]$Recipe.kind -eq 'unity') { $projectPath = [string]$Catalog.ProjectPath }
    $adapter = $null
    if ($op -eq 'fbx-audit') { $adapter = $AdapterPath }
    return [ordered]@{
        schema = 'orch.recipe.plan/1'
        status = 'planned'
        recipe = [string]$Recipe.id
        title = [string]$Recipe.title
        kind = [string]$Recipe.kind
        operation = [string]$Recipe.operation
        validation = [string]$Recipe.validation
        projectPath = $projectPath
        parameters = $Parameters
        labRoot = $LabRoot
        stateRoot = $StateRoot
        slot = $Slot
        artifactDir = $RunDir
        reportPath = $reportPath
        stdoutPath = $stdoutPath
        stderrPath = $stderrPath
        resultPath = $resultPath
        executable = $ExecutablePath
        adapter = $adapter
        argv = $argv
        evalBeforeArgv = $evalBeforeArgv
        evalAfterArgv = $evalAfterArgv
        projectArtifactRoot = $ProjectArtifactRoot
        projectOutputs = @($projectOutputs)
        outputs = @($resolvedOutputs)
        limits = [ordered]@{
            timeoutSeconds = [int]$Recipe.limits.timeoutSeconds
            maxStdoutBytes = [int]$Recipe.limits.maxStdoutBytes
            maxStderrBytes = [int]$Recipe.limits.maxStderrBytes
        }
        input = $inputBlock
        notes = @($notes)
        createdAtUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow))
    }
}

# The add-only operations live in OrchRecipeOps.ps1; load them when a caller has not.
if (-not (Test-Path function:Get-OrchRecipeOpsArgv)) {
    $opsPath = Join-Path $PSScriptRoot 'OrchRecipeOps.ps1'
    if ([IO.File]::Exists($opsPath)) { . $opsPath }
}
