# OrchRecipeChain.ps1 - fixed chain catalogue validation, planning and gated chain runs.
# A chain only names catalogue recipes and bounded parameters. The exact template form
# '${alias.output}' is the only interpolation; it resolves to a file inside the chain run dir.
# No chain field can supply an executable, script, argv or arbitrary output path.

function Get-OrchRecipeChainsPath {
    return (Join-Path $PSScriptRoot 'recipes\chains.json')
}

function Assert-OrchRecipeChainKeys {
    param($Object, [string[]] $Allowed, [string] $Where)
    if ($null -eq $Object) { throw "$Where must be an object" }
    foreach ($name in @($Object.PSObject.Properties.Name)) {
        if ($Allowed -notcontains $name) { throw "$Where has an unknown field: $name" }
    }
}

function Get-OrchRecipeDeclaredOutputs {
    param($Recipe)
    $result = New-Object System.Collections.ArrayList
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $lists = @()
    foreach ($field in @('outputs', 'runOutputs', 'declaredOutputs', 'outputContract', 'outputContracts')) {
        $prop = $Recipe.PSObject.Properties[$field]
        if ($null -ne $prop) { $lists += ,$prop.Value }
    }
    foreach ($value in $lists) {
        $items = @()
        if ($null -eq $value) { continue }
        if ($value -is [System.Collections.IDictionary]) {
            foreach ($key in @($value.Keys)) {
                $def = $value[$key]
                $rel = $null
                if ($def -is [string]) { $rel = [string]$def }
                elseif ($null -ne $def -and $null -ne $def.PSObject.Properties['path']) { $rel = [string]$def.path }
                $items += [pscustomobject]@{ name = [string]$key; path = $rel }
            }
        } elseif ($value -is [string]) {
            $items = @($value)
        } elseif ($value -is [pscustomobject]) {
            $known = @('name', 'path', 'file', 'relativePath', 'kind')
            $hasKnown = $false
            foreach ($knownName in $known) { if ($null -ne $value.PSObject.Properties[$knownName]) { $hasKnown = $true } }
            if (-not $hasKnown) {
                foreach ($prop in $value.PSObject.Properties) {
                    $def = $prop.Value
                    $rel = $null
                    if ($def -is [string]) { $rel = [string]$def }
                    elseif ($null -ne $def -and $null -ne $def.PSObject.Properties['path']) { $rel = [string]$def.path }
                    $items += [pscustomobject]@{ name = [string]$prop.Name; path = $rel }
                }
            } else { $items = @($value) }
        } else { $items = @($value) }
        foreach ($item in @($items)) {
            if ($null -eq $item) { continue }
            $name = ''; $rel = $null
            if ($item -is [string]) {
                $text = [string]$item
                if ($text -match '[\\/]' -or $text -match '\.[A-Za-z0-9]{1,8}$') {
                    $rel = $text
                    $name = [IO.Path]::GetExtension($text).TrimStart('.')
                } else { $name = $text }
            } elseif ($item -is [System.Collections.IDictionary]) {
                if ($item.Contains('name')) { $name = [string]$item['name'] }
                foreach ($key in @('path', 'file', 'relativePath')) { if ($item.Contains($key)) { $rel = [string]$item[$key]; break } }
                if ([string]::IsNullOrWhiteSpace($name) -and -not [string]::IsNullOrWhiteSpace($rel)) { $name = [IO.Path]::GetExtension($rel).TrimStart('.') }
            } else {
                Assert-OrchRecipeChainKeys $item @('name', 'path', 'file', 'relativePath', 'kind') "recipe $($Recipe.id) output"
                foreach ($key in @('path', 'file', 'relativePath')) {
                    if ($null -ne $item.PSObject.Properties[$key]) { $rel = [string]$item.$key; break }
                }
                if ($null -ne $item.PSObject.Properties['name']) { $name = [string]$item.name }
                if ([string]::IsNullOrWhiteSpace($name) -and -not [string]::IsNullOrWhiteSpace($rel)) { $name = [IO.Path]::GetExtension($rel).TrimStart('.') }
            }
            if ([string]::IsNullOrWhiteSpace($name) -or $name -notmatch '^[A-Za-z][A-Za-z0-9_-]{0,31}$') { throw "recipe $($Recipe.id) has an invalid output name" }
            if (-not [string]::IsNullOrWhiteSpace($rel)) {
                if ($rel -match '^[A-Za-z]:' -or $rel -match '(^|[\\/])\.\.([\\/]|$)' -or $rel.StartsWith('\') -or $rel.StartsWith('/')) {
                    throw "recipe $($Recipe.id) output $name must be a relative path inside its run dir"
                }
            }
            if (-not $seen.Add($name)) { throw "recipe $($Recipe.id) repeats output: $name" }
            [void]$result.Add([pscustomobject]@{ Name = $name; Path = $rel })
        }
    }
    return @($result)
}

function Get-OrchRecipePolicyOutputs {
    param($Recipe)
    $rows = New-Object System.Collections.ArrayList
    foreach ($output in @($Recipe.projectOutputs)) {
        if ($null -eq $output -or [string]::IsNullOrWhiteSpace([string]$output.path)) { continue }
        $name = [IO.Path]::GetExtension([string]$output.path).TrimStart('.')
        if ([string]::IsNullOrWhiteSpace($name)) { continue }
        [void]$rows.Add([pscustomobject]@{ Name = $name; Path = $null; ProjectPath = [string]$output.path })
    }
    return @($rows)
}

function Read-OrchRecipeChains {
    param([string] $Path, $Catalog)
    if ([string]::IsNullOrWhiteSpace($Path)) { $Path = Get-OrchRecipeChainsPath }
    if (-not [IO.File]::Exists($Path)) { throw "chain catalogue not found: $Path" }
    if ($null -eq $Catalog) { $Catalog = Read-OrchRecipeCatalog }
    elseif ($Catalog -is [string]) { $Catalog = Read-OrchRecipeCatalog $Catalog }
    try { $doc = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) | ConvertFrom-Json }
    catch { throw 'chain catalogue is not valid JSON' }
    Assert-OrchRecipeChainKeys $doc @('schema', 'version', 'chains') 'chain catalogue'
    if ([string]$doc.schema -cne 'orch.recipe.chains/1') { throw 'chain catalogue schema mismatch' }
    if ([string]$doc.version -cne 'chains-v1') { throw 'chain catalogue version mismatch' }
    $chains = @($doc.chains)
    if ($chains.Count -gt 32) { throw 'chain catalogue has more than 32 chains' }
    $chainIds = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($chain in $chains) {
        Assert-OrchRecipeChainKeys $chain @('id', 'title', 'steps') 'chain'
        $id = [string]$chain.id
        if ($id -notmatch '^[a-z][a-z0-9.-]{1,63}$') { throw "chain has an invalid id: $id" }
        if (-not $chainIds.Add($id)) { throw "chain catalogue repeats chain: $id" }
        if ([string]::IsNullOrWhiteSpace([string]$chain.title) -or ([string]$chain.title).Length -gt 160) { throw "chain $id has no bounded title" }
        $steps = @($chain.steps)
        if ($steps.Count -lt 1 -or $steps.Count -gt 12) { throw "chain $id must have 1..12 steps" }
        $aliases = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
        $declaredByAlias = @{}
        $previous = New-Object System.Collections.ArrayList
        foreach ($step in $steps) {
            Assert-OrchRecipeChainKeys $step @('recipe', 'params', 'as', 'onFail') "chain $id step"
            $recipeId = [string]$step.recipe
            $alias = [string]$step.as
            if ($alias -notmatch '^[A-Za-z][A-Za-z0-9_-]{0,31}$') { throw "chain $id step has an invalid alias: $alias" }
            if (-not $aliases.Add($alias)) { throw "chain $id repeats step alias: $alias" }
            if ($alias -eq 'baseline') { throw "chain $id uses reserved alias: baseline" }
            if ([string]$step.onFail -notin @('stop', 'continue')) { throw "chain $id step $alias has an invalid onFail" }
            $recipe = $null
            try { $recipe = Get-OrchRecipeById $Catalog $recipeId }
            catch { throw "chain $id references unknown recipe: $recipeId" }
            $params = $step.params
            if ($null -eq $params) { $params = [ordered]@{} }
            if ($params -is [System.Collections.IDictionary]) { $params = [pscustomobject]$params }
            if ($params -isnot [pscustomobject]) { throw "chain $id step $alias params must be an object" }
            $declared = @{}
            foreach ($output in @(Get-OrchRecipeDeclaredOutputs $recipe)) { $declared[[string]$output.Name] = [string]$output.Path }
            if ($declared.Count -eq 0) {
                foreach ($output in @(Get-OrchRecipePolicyOutputs $recipe)) { if ($output.Name) { $declared[[string]$output.Name] = $null } }
            }
            $declaredByAlias[$alias] = $declared
            $probe = [ordered]@{}
            foreach ($name in @($params.PSObject.Properties.Name | Where-Object { $_ })) {
                $value = $params.$name
                $isTemplate = ($value -is [string]) -and $value.Contains('${')
                if ($isTemplate) {
                    if ($value -notmatch '^\$\{([A-Za-z][A-Za-z0-9_-]{0,31})\.([A-Za-z][A-Za-z0-9_-]{0,31})\}$') {
                        throw "chain $id step $alias param $name has an invalid template"
                    }
                    $refAlias = [string]$Matches[1]; $refOutput = [string]$Matches[2]
                    if ($refAlias -eq 'baseline') {
                        $found = $false
                        foreach ($prior in $previous) { if ($declaredByAlias[$prior].ContainsKey($refOutput)) { $found = $true } }
                        if (-not $found) { throw "chain $id step $alias references an unknown baseline output: $refOutput" }
                    } else {
                        if ($previous -notcontains $refAlias) { throw "chain $id step $alias has a forward or unknown reference: $refAlias" }
                        if (-not $declaredByAlias[$refAlias].ContainsKey($refOutput)) { throw "chain $id step $alias references an unknown output: $refAlias.$refOutput" }
                    }
                    $paramDef = $recipe.parameters.PSObject.Properties[$name]
                    if ($null -eq $paramDef -or [string]$paramDef.Value.type -ne 'string') { throw "chain $id step $alias cannot template non-string param: $name" }
                    $probe[$name] = 'C:\chain-run\placeholder.png'
                } else {
                    $probe[$name] = $value
                }
            }
            try { $null = Resolve-OrchRecipeParameters -Recipe $recipe -Params $probe }
            catch { throw "chain $id step $alias params do not pass recipe $recipeId bounds: $($_.Exception.Message)" }
            [void]$previous.Add($alias)
        }
    }
    return [pscustomobject]@{
        Schema = [string]$doc.schema
        Version = [string]$doc.version
        Chains = @($chains)
        ChainIds = @($chains | ForEach-Object { [string]$_.id })
    }
}

function Get-OrchRecipeChainById {
    param($Chains, [string] $Id)
    foreach ($chain in @($Chains.Chains)) { if ([string]$chain.id -ceq $Id) { return $chain } }
    throw "unknown chain: $Id"
}

function New-OrchRecipeChainRunDirectory {
    param([string] $LabRoot)
    $lab = Resolve-OrchRecipeLabRoot $LabRoot
    $artifactRoot = New-OrchRecipeDirectory (Join-Path $lab 'artifacts') $lab
    $artifactRoot = New-OrchRecipeDirectory (Join-Path $artifactRoot 'orch-chains') $lab
    $runId = [guid]::NewGuid().ToString()
    $runDir = New-OrchRecipeDirectory (Join-Path $artifactRoot $runId) $lab
    return [pscustomobject]@{ RunId = $runId; ArtifactRoot = $artifactRoot; RunDir = $runDir; LabRoot = $lab }
}

function New-OrchRecipeChainStateDirectory {
    param([string] $Path, [string] $StateRoot)
    if ([string]::IsNullOrWhiteSpace($StateRoot)) { throw 'StateRoot is required' }
    if (-not (Test-OrchRecipeUnder $Path $StateRoot)) { throw 'chain state path leaves StateRoot' }
    if (-not [IO.Directory]::Exists($Path)) {
        Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($Path))
        [void][IO.Directory]::CreateDirectory($Path)
    }
    Assert-OrchRecipeNoReparse $Path
    return $Path
}

function Get-OrchRecipeChainHistoryPath {
    param([string] $StateRoot)
    return (Join-Path $StateRoot 'usage\recipe-chain-history.json')
}

function Read-OrchRecipeChainHistory {
    param([string] $StateRoot)
    $path = Get-OrchRecipeChainHistoryPath $StateRoot
    if (-not [IO.File]::Exists($path)) { return @() }
    try {
        $info = Get-Item -LiteralPath $path -Force
        if ($info.Length -le 0 -or $info.Length -gt 262144) { return @() }
        $doc = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8) | ConvertFrom-Json
        if ([string]$doc.version -cne 'recipe-chain-history-v1') { return @() }
        return @($doc.entries | Select-Object -Last 100)
    } catch { return @() }
}

function Write-OrchRecipeChainHistory {
    param([string] $StateRoot, $Entry)
    $dir = New-OrchRecipeChainStateDirectory (Join-Path $StateRoot 'usage') $StateRoot
    $path = Join-Path $dir 'recipe-chain-history.json'
    $entries = @(Read-OrchRecipeChainHistory $StateRoot)
    $entries += @($Entry)
    if ($entries.Count -gt 100) { $entries = @($entries | Select-Object -Last 100) }
    $doc = [ordered]@{ version = 'recipe-chain-history-v1'; updatedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow)); entries = @($entries) }
    $text = $doc | ConvertTo-Json -Depth 8
    $tmp = Join-Path $dir ('.recipe-chain-history.' + [guid]::NewGuid().ToString('N') + '.tmp')
    $backup = $tmp + '.bak'
    try {
        [IO.File]::WriteAllText($tmp, $text, (New-Object Text.UTF8Encoding($false)))
        if ([IO.File]::Exists($path)) { [IO.File]::Replace($tmp, $path, $backup) } else { [IO.File]::Move($tmp, $path) }
    } finally {
        if ([IO.File]::Exists($tmp)) { [IO.File]::Delete($tmp) }
        if ([IO.File]::Exists($backup)) { [IO.File]::Delete($backup) }
    }
}


function Resolve-OrchRecipeChainParameters {
    param($Recipe, $Params, $Outputs)
    if ($null -eq $Params) { $Params = [pscustomobject]@{} }
    if ($Params -is [System.Collections.IDictionary]) { $Params = [pscustomobject]$Params }
    $resolved = [ordered]@{}
    foreach ($name in @($Params.PSObject.Properties.Name | Where-Object { $_ })) {
        $value = $Params.$name
        if ($value -is [string] -and $value.Contains('${')) {
            if ($value -notmatch '^\$\{([A-Za-z][A-Za-z0-9_-]{0,31})\.([A-Za-z][A-Za-z0-9_-]{0,31})\}$') {
                throw "invalid chain parameter template: $name"
            }
            $alias = [string]$Matches[1]; $output = [string]$Matches[2]
            if ($alias -eq 'baseline' -and -not $Outputs.ContainsKey('baseline')) {
                return [pscustomobject]@{ Ok = $false; MissingBaseline = $true; Parameters = $null }
            }
            if (-not $Outputs.ContainsKey($alias) -or -not $Outputs[$alias].ContainsKey($output)) {
                throw "chain reference did not resolve: $alias.$output"
            }
            $resolved[$name] = [string]$Outputs[$alias][$output]
        } else {
            $resolved[$name] = $value
        }
    }
    return [pscustomobject]@{ Ok = $true; MissingBaseline = $false; Parameters = $resolved }
}

function Get-OrchRecipeChainKinds {
    param($Catalog, $Chain)
    $kinds = New-Object System.Collections.ArrayList
    foreach ($step in @($Chain.steps)) {
        $recipe = Get-OrchRecipeById $Catalog ([string]$step.recipe)
        $kind = [string]$recipe.kind
        if ($kind -notin @('unity', 'blender')) { continue }
        if (-not $kinds.Contains($kind)) { [void]$kinds.Add($kind) }
    }
    return @($kinds)
}

function Get-OrchRecipeChainGate {
    param($Catalog, $Chain, [string] $StateRoot, [string] $Slot, [string] $UnitySlot, [string] $BlenderSlot)
    foreach ($kind in @(Get-OrchRecipeChainKinds $Catalog $Chain)) {
        $recipe = $null
        foreach ($step in @($Chain.steps)) {
            $candidate = Get-OrchRecipeById $Catalog ([string]$step.recipe)
            if ([string]$candidate.kind -eq $kind) { $recipe = $candidate; break }
        }
        $kindSlot = $Slot
        if ($kind -eq 'unity' -and -not [string]::IsNullOrWhiteSpace($UnitySlot)) { $kindSlot = $UnitySlot }
        if ($kind -eq 'blender' -and -not [string]::IsNullOrWhiteSpace($BlenderSlot)) { $kindSlot = $BlenderSlot }
        $decision = Get-OrchRecipeGateDecision -Recipe $recipe -StateRoot $StateRoot -Slot $kindSlot
        if (-not $decision.Ok) {
            return [pscustomobject]@{ Ok = $false; Kind = $kind; Rule = [string]$decision.Rule; Reason = [string]$decision.Reason; Gate = $decision.Gate }
        }
    }
    return [pscustomobject]@{ Ok = $true; Kind = ''; Rule = ''; Reason = ''; Gate = $null }
}


function New-OrchRecipeChainPlan {
    param($Catalog, $Chain, [string] $LabRoot, [string] $StateRoot, [string] $Slot, [string] $UnitySlot, [string] $BlenderSlot)
    $steps = New-Object System.Collections.ArrayList
    $outputs = @{}
    foreach ($step in @($Chain.steps)) {
        $recipe = Get-OrchRecipeById $Catalog ([string]$step.recipe)
        $placeholder = @{}
        foreach ($decl in @(Get-OrchRecipeDeclaredOutputs $recipe)) { $placeholder[[string]$decl.Name] = '<chain-run-dir>\steps\' + [string]$step.as + '\' + [string]$decl.Path }        $outputs[[string]$step.as] = $placeholder
        $resolved = Resolve-OrchRecipeChainParameters -Recipe $recipe -Params $step.params -Outputs $outputs
        $params = $step.params
        if ($resolved.Ok) { $params = $resolved.Parameters }
        [void]$steps.Add([ordered]@{
            alias = [string]$step.as; recipe = [string]$step.recipe; kind = [string]$recipe.kind
            onFail = [string]$step.onFail; parameters = $params; requiresBaseline = ([string]$step.params | ConvertTo-Json -Compress).Contains('${baseline.')
        })
    }
    return [ordered]@{
        schema = 'orch.recipe.chain-plan/1'; status = 'planned'; chain = [string]$Chain.id; title = [string]$Chain.title
        labRoot = $LabRoot; stateRoot = $StateRoot; slot = $Slot; unitySlot = $UnitySlot; blenderSlot = $BlenderSlot
        kinds = @(Get-OrchRecipeChainKinds $Catalog $Chain)
        baseline = 'previous-successful-run-of-this-chain'
        steps = @($steps)
        createdAtUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow))
    }
}

function Write-OrchRecipeChainManifest {
    param([string] $RunDir, $Manifest)
    $path = Join-Path $RunDir 'manifest.json'
    [IO.File]::WriteAllText($path, ($Manifest | ConvertTo-Json -Depth 12), (New-Object Text.UTF8Encoding($false)))
    return $path
}

function Get-OrchRecipeChainStatus {
    param([string[]] $Statuses)
    $all = @($Statuses)
    if ($all -contains 'blocked') { return 'blocked' }
    if ($all -contains 'timed-out') { return 'timed-out' }
    if ($all -contains 'failed') { return 'failed' }
    return 'passed'
}

function Get-OrchRecipeChainExitCode {
    param([string] $Status)
    switch ($Status) {
        'passed' { return 0 }
        'blocked' { return 6 }
        'timed-out' { return 124 }
        default { return 1 }
    }
}

# The run half lives in a sibling so both files stay under the 500-line limit.
if (-not (Get-Command Invoke-OrchRecipeChain -ErrorAction SilentlyContinue)) {
    . (Join-Path $PSScriptRoot 'OrchRecipeChainRun.ps1')
}

