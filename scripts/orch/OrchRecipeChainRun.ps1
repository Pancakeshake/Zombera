# OrchRecipeChainRun.ps1 - chain step execution, output linking and baseline snapshotting.
# Loaded after OrchRecipeChain.ps1. Every output path is proved inside the current chain run dir.

function Copy-OrchRecipeChainFile {
    param([string] $Source, [string] $Destination, [string] $LabRoot)
    if (-not [IO.File]::Exists($Source)) { throw "chain output source is missing: $Source" }
    $info = Get-Item -LiteralPath $Source -Force
    if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'chain output source is a link' }
    if ($info.Length -gt 67108864) { throw 'chain output source is too large' }
    Assert-OrchRecipeNoReparse ([IO.Path]::GetDirectoryName($Source))
    $parent = [IO.Path]::GetDirectoryName($Destination)
    $null = New-OrchRecipeDirectory $parent $LabRoot
    if (-not (Test-OrchRecipeUnder $Destination $LabRoot)) { throw 'chain output destination leaves the lab' }
    if ([IO.File]::Exists($Destination)) { throw "chain output destination exists: $Destination" }
    $bytes = [IO.File]::ReadAllBytes($Source)
    $fs = New-Object IO.FileStream($Destination, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try { $fs.Write($bytes, 0, $bytes.Length); $fs.Flush($true) }
    finally { $fs.Dispose() }
    return $Destination
}

function Copy-OrchRecipeStepTree {
    param([string] $Source, [string] $Destination, [string] $LabRoot)
    if (-not [IO.Directory]::Exists($Source)) { return }
    $files = @(Get-ChildItem -LiteralPath $Source -Recurse -File -Force -ErrorAction Stop)
    if ($files.Count -gt 256) { throw 'step run directory has too many files to link into the chain' }
    foreach ($file in $files) {
        if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'step run directory contains a link' }
        $relative = $file.FullName.Substring($Source.TrimEnd('\').Length).TrimStart('\')
        $dest = Join-Path $Destination $relative
        $null = Copy-OrchRecipeChainFile $file.FullName $dest $LabRoot
    }
}

function Resolve-OrchRecipeStepOutputs {
    param($Recipe, [string] $StepDir)
    $map = @{}
    $all = @(Get-ChildItem -LiteralPath $StepDir -Recurse -File -Force -ErrorAction Stop)
    foreach ($decl in @(Get-OrchRecipeDeclaredOutputs $Recipe)) {
        if (-not [string]::IsNullOrWhiteSpace([string]$decl.Path)) {
            $candidate = Join-Path $StepDir ([string]$decl.Path)
            if (([IO.File]::Exists($candidate)) -and (Test-OrchRecipeUnder $candidate $StepDir)) {
                $map[[string]$decl.Name] = $candidate
                continue
            }
        }
        $matches = @($all | Where-Object {
            ($_.Extension.TrimStart('.') -ieq [string]$decl.Name) -or ($_.BaseName -ieq [string]$decl.Name)
        })
        if ($matches.Count -eq 1) { $map[[string]$decl.Name] = $matches[0].FullName }
        elseif ($matches.Count -gt 1) { throw "recipe $($Recipe.id) output $($decl.Name) is ambiguous in the chain run dir" }
    }
    foreach ($policy in @(Get-OrchRecipePolicyOutputs $Recipe)) {
        if ($map.ContainsKey([string]$policy.Name)) { continue }
        $matches = @($all | Where-Object { $_.Extension.TrimStart('.') -ieq [string]$policy.Name })
        if ($matches.Count -eq 1) { $map[[string]$policy.Name] = $matches[0].FullName }
    }
    return $map
}


function Find-OrchRecipeChainBaseline {
    param([string] $StateRoot, [string] $ChainId, [string] $RunDir, [string] $LabRoot)
    $artifactRoot = Join-Path (Resolve-OrchRecipeLabRoot $LabRoot) 'artifacts\orch-chains'
    $history = @(Read-OrchRecipeChainHistory $StateRoot)
    for ($i = $history.Count - 1; $i -ge 0; $i--) {
        $entry = $history[$i]
        if ([string]$entry.chain -cne $ChainId -or [string]$entry.status -cne 'passed') { continue }
        $entryRun = [string]$entry.runDir
        if (-not (Test-OrchRecipeUnder $entryRun $artifactRoot)) { continue }
        $rows = $entry.outputs
        if ($null -eq $rows) { continue }
        $alias = $null
        foreach ($name in @($rows.PSObject.Properties.Name | Where-Object { $_ })) { if ($name -ne 'diff') { $alias = $name; break } }
        if ($null -eq $alias) { continue }
        $outputs = $rows.$alias
        foreach ($outputName in @($outputs.PSObject.Properties.Name | Where-Object { $_ })) {
            $relative = [string]$outputs.$outputName
            $source = Join-Path $entryRun $relative
            if (-not (Test-OrchRecipeUnder $source $entryRun) -or -not [IO.File]::Exists($source)) { continue }
            $destDir = New-OrchRecipeDirectory (Join-Path $RunDir 'baseline') $LabRoot
            $dest = Join-Path $destDir ('baseline.' + [IO.Path]::GetExtension($source).TrimStart('.'))
            $null = Copy-OrchRecipeChainFile $source $dest $LabRoot
            return [pscustomobject]@{ Used = $true; Alias = [string]$alias; SourceRun = $entryRun; Outputs = @{ $outputName = $dest } }
        }
    }
    return [pscustomobject]@{ Used = $false; Alias = ''; SourceRun = ''; Outputs = @{} }
}

function Invoke-OrchRecipeChainStep {
    param(
        $Catalog, $Recipe, $Parameters, [string] $LabRoot, [string] $StateRoot, [string] $Slot,
        [string] $TestExecutorPath, [int] $TestTimeoutSeconds, [string] $TestIdentity,
        [string] $ProjectArtifactRoot, [scriptblock] $TestStepInvoker, $StepInfo
    )
    $clock = [Diagnostics.Stopwatch]::StartNew()
    if ($null -ne $TestStepInvoker) {
        $raw = & $TestStepInvoker $StepInfo
        $clock.Stop()
        if ($null -eq $raw) { throw 'test step invoker returned nothing' }
        return [pscustomobject]@{
            Status = [string]$raw.Status; ExitCode = [int]$raw.ExitCode; WallMs = [int]$clock.ElapsedMilliseconds
            RunDir = [string]$raw.RunDir; Outputs = $raw.Outputs; ErrorCode = [string]$raw.ErrorCode
            Detail = [string]$raw.Detail; Result = $null
        }
    }
    $run = Invoke-OrchRecipeRun -Catalog $Catalog -Recipe $Recipe -Parameters $Parameters -LabRoot $LabRoot `
        -StateRoot $StateRoot -Slot $Slot -TestExecutorPath $TestExecutorPath `
        -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity -ProjectArtifactRoot $ProjectArtifactRoot
    $clock.Stop()
    $result = $run.Result
    return [pscustomobject]@{
        Status = [string]$result.status; ExitCode = [int]$run.ExitCode; WallMs = [int]$clock.ElapsedMilliseconds
        RunDir = [string]$result.artifacts.runDir; Outputs = $null; ErrorCode = [string]$result.errorCode
        Detail = ''; Result = $result
    }
}

function Complete-OrchRecipeChainStep {
    param($Recipe, $Step, [string] $StepDir, [string] $LabRoot, $Raw)
    $outputs = @{}
    if (-not [string]::IsNullOrWhiteSpace([string]$Raw.RunDir) -and [IO.Directory]::Exists([string]$Raw.RunDir)) {
        $sourceRun = [IO.Path]::GetFullPath([string]$Raw.RunDir).TrimEnd('\')
        $targetRun = [IO.Path]::GetFullPath($StepDir).TrimEnd('\')
        if (-not $sourceRun.Equals($targetRun, [StringComparison]::OrdinalIgnoreCase)) {
            Copy-OrchRecipeStepTree $sourceRun $StepDir $LabRoot
        }
    }
    if ($null -ne $Raw.Outputs) {
        $names = @()
        if ($Raw.Outputs -is [System.Collections.IDictionary]) { $names = @($Raw.Outputs.Keys | Where-Object { $_ }) }
        else { $names = @($Raw.Outputs.PSObject.Properties.Name | Where-Object { $_ }) }
        foreach ($name in $names) {
            $source = ''
            if ($Raw.Outputs -is [System.Collections.IDictionary]) { $source = [string]$Raw.Outputs[$name] } else { $source = [string]$Raw.Outputs.$name }
            if ((-not [IO.File]::Exists($source)) -or (-not (Test-OrchRecipeUnder $source $StepDir))) {
                throw "step output is outside the chain run dir: $name"
            }
            $outputs[[string]$name] = [IO.Path]::GetFullPath($source)
        }
    }
    $found = Resolve-OrchRecipeStepOutputs $Recipe $StepDir
    foreach ($name in @($found.Keys)) { $outputs[[string]$name] = [string]$found[$name] }
    $status = [string]$Raw.Status
    $errorCode = [string]$Raw.ErrorCode
    $detail = [string]$Raw.Detail
    foreach ($decl in @(Get-OrchRecipeDeclaredOutputs $Recipe)) {
        if (-not $outputs.ContainsKey([string]$decl.Name)) {
            $status = 'failed'; $errorCode = 'output-missing'; $detail = "missing declared output: $($decl.Name)"
        }
    }
    return [pscustomobject]@{ Status = $status; ErrorCode = $errorCode; Detail = $detail; Outputs = $outputs }
}


function Invoke-OrchRecipeChain {
    param(
        $Catalog, $Chain, [string] $LabRoot, [string] $StateRoot, [string] $Slot,
        [string] $UnitySlot, [string] $BlenderSlot, [string] $TestExecutorPath,
        [int] $TestTimeoutSeconds, [string] $TestIdentity, [string] $ProjectArtifactRoot,
        [scriptblock] $TestStepInvoker
    )
    if ([string]::IsNullOrWhiteSpace($StateRoot)) { throw 'StateRoot is required for a chain Run' }
    $startedUtc = Get-OrchRecipeUtcNow
    $totalClock = [Diagnostics.Stopwatch]::StartNew()
    $run = New-OrchRecipeChainRunDirectory $LabRoot
    $runDir = $run.RunDir
    $gate = Get-OrchRecipeChainGate $Catalog $Chain $StateRoot $Slot $UnitySlot $BlenderSlot
    if (-not $gate.Ok) {
        $steps = @()
        foreach ($step in @($Chain.steps)) {
            $steps += [ordered]@{ alias = [string]$step.as; recipe = [string]$step.recipe; status = 'not-run'; wallMs = 0; outputs = @{}; errorCode = 'gate' }
        }
        $totalClock.Stop()
        $manifest = [ordered]@{
            schema = 'orch.recipe.chain-manifest/1'; chain = [string]$Chain.id; title = [string]$Chain.title
            startedUtc = (Format-OrchRecipeUtc $startedUtc); endedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow))
            status = 'blocked'; runDir = $runDir; steps = @($steps); totalMs = [int]$totalClock.ElapsedMilliseconds
            gate = [ordered]@{ ok = $false; kind = [string]$gate.Kind; rule = [string]$gate.Rule; reason = [string]$gate.Reason }
            baseline = [ordered]@{ used = $false; sourceRun = '' }
        }
        $manifestPath = Write-OrchRecipeChainManifest $runDir $manifest
        return [pscustomobject]@{ Manifest = $manifest; ManifestPath = $manifestPath; RunDir = $runDir; ExitCode = 6 }
    }
    $baseline = Find-OrchRecipeChainBaseline $StateRoot ([string]$Chain.id) $runDir $LabRoot
    $outputs = @{}
    if ($baseline.Used) { $outputs['baseline'] = $baseline.Outputs }
    $records = New-Object System.Collections.ArrayList
    $stopped = $false
    $statuses = New-Object System.Collections.ArrayList
    foreach ($step in @($Chain.steps)) {
        $alias = [string]$step.as
        if ($stopped) {
            [void]$records.Add([ordered]@{ alias = $alias; recipe = [string]$step.recipe; status = 'not-run'; wallMs = 0; outputs = @{}; errorCode = 'skipped'; detail = 'previous step failed' })
            [void]$statuses.Add('not-run')
            continue
        }
        $recipe = Get-OrchRecipeById $Catalog ([string]$step.recipe)
        $resolved = $null
        try { $resolved = Resolve-OrchRecipeChainParameters -Recipe $recipe -Params $step.params -Outputs $outputs }
        catch {
            $detail = [string]$_.Exception.Message
            if ($detail.Length -gt 200) { $detail = $detail.Substring(0, 200) }
            [void]$records.Add([ordered]@{ alias = $alias; recipe = [string]$step.recipe; status = 'failed'; wallMs = 0; outputs = @{}; errorCode = 'output-reference'; detail = $detail })
            [void]$statuses.Add('failed')
            if ([string]$step.onFail -eq 'stop') { $stopped = $true }
            continue
        }
        if (-not $resolved.Ok -and $resolved.MissingBaseline) {
            [void]$records.Add([ordered]@{ alias = $alias; recipe = [string]$step.recipe; status = 'not-run'; wallMs = 0; outputs = @{}; errorCode = 'no-baseline'; detail = 'not-run: no baseline' })
            [void]$statuses.Add('not-run')
            continue
        }
        $kind = [string]$recipe.kind
        $kindSlot = $Slot
        if ($kind -eq 'unity' -and -not [string]::IsNullOrWhiteSpace($UnitySlot)) { $kindSlot = $UnitySlot }
        if ($kind -eq 'blender' -and -not [string]::IsNullOrWhiteSpace($BlenderSlot)) { $kindSlot = $BlenderSlot }
        $stepDir = New-OrchRecipeDirectory (Join-Path $runDir ('steps\' + $alias)) $LabRoot
        $stepInfo = [pscustomobject]@{ Alias = $alias; Recipe = [string]$step.recipe; Kind = $kind; Parameters = $resolved.Parameters; Slot = $kindSlot; RunDir = $stepDir }
        $raw = $null; $done = $null
        try {
            $raw = Invoke-OrchRecipeChainStep -Catalog $Catalog -Recipe $recipe -Parameters $resolved.Parameters `
                -LabRoot $LabRoot -StateRoot $StateRoot -Slot $kindSlot -TestExecutorPath $TestExecutorPath `
                -TestTimeoutSeconds $TestTimeoutSeconds -TestIdentity $TestIdentity -ProjectArtifactRoot $ProjectArtifactRoot `
                -TestStepInvoker $TestStepInvoker -StepInfo $stepInfo
            $done = Complete-OrchRecipeChainStep $recipe $step $stepDir $LabRoot $raw
        } catch {
            $detail = [string]$_.Exception.Message
            if ($detail.Length -gt 200) { $detail = $detail.Substring(0, 200) }
            $done = [pscustomobject]@{ Status = 'failed'; ErrorCode = 'step-error'; Detail = $detail; Outputs = @{} }
        }
        $stepStatus = [string]$done.Status
        [void]$statuses.Add($stepStatus)
        $record = [ordered]@{
            alias = $alias; recipe = [string]$step.recipe; status = $stepStatus
            wallMs = $(if ($null -ne $raw) { [int]$raw.WallMs } else { 0 })
            outputs = @{}; errorCode = [string]$done.ErrorCode; detail = [string]$done.Detail
        }
        foreach ($name in @($done.Outputs.Keys)) { $record.outputs[[string]$name] = [string]$done.Outputs[$name] }
        [void]$records.Add($record)
        if ($stepStatus -eq 'passed') { $outputs[$alias] = $done.Outputs }
        if ($stepStatus -notin @('passed', 'not-run') -and [string]$step.onFail -eq 'stop') { $stopped = $true }
    }
    $totalClock.Stop()
    $overall = Get-OrchRecipeChainStatus @($statuses)
    $manifest = [ordered]@{
        schema = 'orch.recipe.chain-manifest/1'; chain = [string]$Chain.id; title = [string]$Chain.title
        startedUtc = (Format-OrchRecipeUtc $startedUtc); endedUtc = (Format-OrchRecipeUtc (Get-OrchRecipeUtcNow))
        status = $overall; runDir = $runDir; steps = @($records); totalMs = [int]$totalClock.ElapsedMilliseconds
        gate = [ordered]@{ ok = $true; kind = ''; rule = ''; reason = '' }
        baseline = [ordered]@{ used = [bool]$baseline.Used; sourceRun = [string]$baseline.SourceRun }
    }
    $manifestPath = Write-OrchRecipeChainManifest $runDir $manifest
    if ($overall -eq 'passed') {
        $historyOutputs = @{}
        foreach ($record in $records) {
            if ([string]$record.status -ne 'passed') { continue }
            $row = @{}
            foreach ($name in @($record.outputs.Keys)) {
                $absolute = [string]$record.outputs[$name]
                $row[[string]$name] = $absolute.Substring($runDir.TrimEnd('\').Length).TrimStart('\')
            }
            $historyOutputs[[string]$record.alias] = $row
        }
        $entry = [ordered]@{
            chain = [string]$Chain.id; runDir = $runDir; startedUtc = (Format-OrchRecipeUtc $startedUtc)
            status = $overall; outputs = $historyOutputs
        }
        try { Write-OrchRecipeChainHistory $StateRoot $entry } catch { }
    }
    return [pscustomobject]@{
        Manifest = $manifest; ManifestPath = $manifestPath; RunDir = $runDir
        ExitCode = (Get-OrchRecipeChainExitCode $overall)
    }
}
