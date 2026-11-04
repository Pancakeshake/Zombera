<#
  Generic offline "live gate": compile every first-party Unity project on a snapshot of the LIVE
  tree (base) and on that snapshot plus diffs (patched), comparing per-project error multisets.

  It NEVER writes under the live project except for the mirror it owns:
      <this folder>\mirror\{base,patched,negative,gen,build,dll-snapshot}
      <this folder>\out
  The diff is applied to the mirror copy, never to the live tree. The only git command against
  the live tree is `git -C <LiveRoot> apply --check` (check-only) plus `git apply --directory`
  into the mirror, which is inside this folder.

  Checks (one line each):
    1. apply-check <diff>   git apply --check of each diff, then of all diffs together
    2. compile-all          base vs patched, EVERY first-party csproj, 0 new errors
    3. negative-control     -NegativeFrom -> -NegativeTo adds >=1 error to -NegativeTarget
    4. lint-lines           every .cs touched by the diffs is < 500 lines in the patched mirror
    5. new-assemblies       every added asmdef is compiled from its asmdef (borrowed
                            Zombera.Tests.Skills.csproj template) and included in the totals

  Usage:
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline\driving\livegate\Run-LiveGate.ps1 `
        -Diffs artifacts\agent-bridge\vehicle-driving\apply\driving-p1p2.diff `
        -NegativeTarget Zombera.Gameplay `
        -NegativeFile Assets/01_Game/03_Characters/Stats/UnitStats.Activities.cs `
        -NegativeFrom "AddExperienceInternal(UnitStatKey.Driving, xp);" `
        -NegativeTo   "AddExperienceInternalX(UnitStatKey.Driving, xp);"

  Exit: 0 when every check passes, 1 otherwise.
#>
[CmdletBinding()]
param(
    [string]$LiveRoot = 'A:\Zombera',
    [string[]]$Diffs = @(),
    [string]$NegativeTarget,
    [string]$NegativeFile,
    [string]$NegativeFrom,
    [string]$NegativeTo
)

$ErrorActionPreference = 'Stop'
$script:GateWatch = [System.Diagnostics.Stopwatch]::StartNew()
$script:GateChecks = New-Object System.Collections.ArrayList
$script:MissingRefs = New-Object System.Collections.ArrayList
$script:MissingSources = New-Object System.Collections.ArrayList
$script:Projects = @{}
$script:ProjectAsmCache = @{}
$script:SnapshotByName = @{}

$ToolRoot = $PSScriptRoot
$script:ToolRoot = $ToolRoot
$script:ToolFull = [System.IO.Path]::GetFullPath($ToolRoot).TrimEnd('\') + '\'
$WorktreeRoot = (Resolve-Path -LiteralPath (Join-Path $ToolRoot '..\..\..\..\..')).Path
$LiveRoot = (Resolve-Path -LiteralPath $LiveRoot).Path.TrimEnd('\')
$script:LiveRoot = $LiveRoot
$script:LiveScriptAssemblies = Join-Path $LiveRoot 'Library\ScriptAssemblies'
$LiveHead = (& git -C $LiveRoot rev-parse HEAD 2>&1 | Select-Object -First 1)

$OutRoot = Join-Path $ToolRoot 'out'
$MirrorRoot = Join-Path $ToolRoot 'mirror'
$script:MirrorRoot = $MirrorRoot
$script:GenRoot = Join-Path $MirrorRoot 'gen'
$script:BuildRoot = Join-Path $MirrorRoot 'build'
$script:DllSnapshot = Join-Path $MirrorRoot 'dll-snapshot'
$BaseRoot = Join-Path $MirrorRoot 'base'
$PatchedRoot = Join-Path $MirrorRoot 'patched'
$NegativeRoot = Join-Path $MirrorRoot 'negative'

$DiffPaths = New-Object System.Collections.ArrayList
if (-not $Diffs -or $Diffs.Count -eq 0) { throw 'at least one -Diffs path is required' }
foreach ($diff in $Diffs) {
    $candidate = $diff
    if (-not [System.IO.Path]::IsPathRooted($candidate) -and -not (Test-Path -LiteralPath $candidate)) { $candidate = Join-Path $WorktreeRoot $diff }
    if (-not (Test-Path -LiteralPath $candidate)) { throw "diff not found: $diff" }
    [void]$DiffPaths.Add((Resolve-Path -LiteralPath $candidate).Path)
}
if ([string]::IsNullOrWhiteSpace($NegativeTarget) -or [string]::IsNullOrWhiteSpace($NegativeFile) -or [string]::IsNullOrWhiteSpace($NegativeFrom) -or [string]::IsNullOrWhiteSpace($NegativeTo)) {
    throw '-NegativeTarget, -NegativeFile, -NegativeFrom and -NegativeTo are all required'
}

# git apply --directory applies relative to the live repo root, so the mirror must sit under it.
$livePrefix = $LiveRoot.TrimEnd('\') + '\'
$patchedFull = [System.IO.Path]::GetFullPath($PatchedRoot)
if (-not $patchedFull.StartsWith($livePrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "livegate folder must be inside -LiveRoot for git apply --directory (mirror: $patchedFull)"
}
$PatchedRel = $patchedFull.Substring($livePrefix.Length).TrimStart('\') -replace '\\', '/'

. (Join-Path $ToolRoot 'LiveGate.Common.ps1')
. (Join-Path $ToolRoot 'LiveGate.Build.ps1')
. (Join-Path $ToolRoot 'LiveGate.Checks.ps1')
. (Join-Path $ToolRoot 'LiveGate.AsmdefRefs.ps1')

# --- setup ----------------------------------------------------------------

New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null
Get-ChildItem -LiteralPath $OutRoot -Force | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null
New-Item -ItemType Directory -Force -Path $MirrorRoot | Out-Null
foreach ($child in @($BaseRoot, $PatchedRoot, $NegativeRoot, $script:DllSnapshot, $script:GenRoot, $script:BuildRoot)) {
    Reset-UnderToolRoot $child
}
Write-TextFile (Join-Path $MirrorRoot '.gitignore') "*`n"

$script:GateLog = Join-Path $OutRoot 'gate.log'
Write-TextFile $script:GateLog "# driving livegate`n# live HEAD: $LiveHead`n# diffs: $($DiffPaths -join ', ')`n"

# --- check 1: apply-check --------------------------------------------------

$applyOk = Invoke-ApplyChecks -DiffPaths $DiffPaths -LiveRoot $LiveRoot -OutRoot $OutRoot

# --- project inventory ----------------------------------------------------

$mirrorOk = $true
$mirrorError = ''
$newAsmdefs = @()
$extrasPatched = @{}
$extrasNegative = @{}
$baseSet = @{}
$baseCount = 0
$patchCount = 0
$externalCount = 0
$mirrorDetail = ''
$snapshotOk = $true
$snapshotDetail = ''
$snapshotTime = ''

# --- mirror trees ---------------------------------------------------------

try {
    if (-not $mirrorOk) { throw $mirrorError }

    # Snapshot the live count before the copy: the live tree is not frozen while the gate runs.
    $liveCountBefore = @(Get-ChildItem -LiteralPath (Join-Path $LiveRoot 'Assets') -Recurse -Filter *.cs -File).Count
    Copy-FilteredTree (Join-Path $LiveRoot 'Assets') (Join-Path $BaseRoot 'Assets')
    Copy-RootProjects $LiveRoot $BaseRoot
    # Re-read the project set from the snapshot: every build reads these templates, never the live ones.
    Import-ProjectSet $BaseRoot
    Build-DirectoryOwnerMap
    Sort-ProjectOrder

    # A few templates compile a source outside Assets (a package adapter). Mirror it too.
    $external = New-Object System.Collections.ArrayList
    foreach ($id in $script:Projects.Keys) {
        foreach ($include in $script:Projects[$id].Compile) {
            if ($include -notmatch '^Assets\\') { [void]$external.Add($include) }
        }
    }
    $external = @($external | Select-Object -Unique)
    $externalCount = $external.Count
    foreach ($rel in $external) {
        $src = Join-Path $LiveRoot $rel
        if (-not (Test-Path -LiteralPath $src)) {
            [void]$script:MissingSources.Add("missing template source: $rel")
            continue
        }
        $dst = Join-Path $BaseRoot $rel
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dst) | Out-Null
        Copy-Item -LiteralPath $src -Destination $dst -Force
    }
    Copy-FilteredTree $BaseRoot $PatchedRoot

    $baseCount = @(Get-ChildItem -LiteralPath (Join-Path $BaseRoot 'Assets') -Recurse -Filter *.cs -File).Count
    $patchCount = @(Get-ChildItem -LiteralPath (Join-Path $PatchedRoot 'Assets') -Recurse -Filter *.cs -File).Count
    if ($baseCount -eq 0 -or $baseCount -lt $liveCountBefore) { throw "base mirror is short: snapshot=$liveCountBefore base=$baseCount" }
    if ($patchCount -lt $baseCount) { throw "patched mirror lost sources: base=$baseCount patched=$patchCount" }

    # Apply in order, against the mirror only.
    foreach ($diffPath in $DiffPaths) {
        $log = Join-Path $OutRoot ('mirror-apply-' + (Split-Path -Leaf $diffPath) + '.log')
        $apply = Invoke-Capture 'git' @('-C', $LiveRoot, 'apply', '--whitespace=nowarn', '--unsafe-paths', ("--directory=" + $PatchedRel), $diffPath) `
            $log ("git apply $diffPath -> mirror\patched")
        if ($apply.ExitCode -ne 0) { throw "applying $diffPath to mirror\patched failed (exit $($apply.ExitCode))" }
    }

    $touched = New-Object System.Collections.ArrayList
    foreach ($diffPath in $DiffPaths) {
        foreach ($rel in @(Get-DiffTouchedPaths $diffPath)) {
            if (-not $touched.Contains($rel)) { [void]$touched.Add($rel) }
            $target = Join-Path $PatchedRoot ($rel -replace '/', '\')
            if (-not (Test-Path -LiteralPath $target)) { throw "patched mirror is missing diff path: $rel" }
        }
    }

    Copy-FilteredTree $PatchedRoot $NegativeRoot

    $newAsmdefs = @(Get-NewAsmdefs -BaseRoot $BaseRoot -PatchedRoot $PatchedRoot)
    $newAsmdefDirs = @($newAsmdefs | ForEach-Object { $_.Dir })
    $baseSet = Get-CsRelSet $BaseRoot
    $extrasPatched = Get-ExtraCompile -SourceRoot $PatchedRoot -BaseSet $baseSet -NewAsmdefDirs $newAsmdefDirs

    # Unity bakes asmdef references into the LIVE csproj, so add the diff's new references here.
    $asmdefPlan = Get-AsmdefRefPlan -BaseRoot $BaseRoot -PatchedRoot $PatchedRoot
    $script:AsmdefRefs = $asmdefPlan.Refs
    $script:ExtraRefs = $asmdefPlan.Edges
    Sort-ProjectOrder
    Write-AsmdefRefPlan $asmdefPlan

    # Negative control: the same patched mirror with one deliberate break.
    $negPath = Join-Path $NegativeRoot ($NegativeFile -replace '/', '\')
    if (-not (Test-Path -LiteralPath $negPath)) { throw "negative-control file is missing from the patched mirror: $NegativeFile" }
    $negText = [System.IO.File]::ReadAllText($negPath)
    $occurrences = ([regex]::Matches($negText, [regex]::Escape($NegativeFrom))).Count
    if ($occurrences -ne 1) { throw "negative-control expected exactly one '$NegativeFrom' in $NegativeFile (found $occurrences)" }
    $broken = $negText.Replace($NegativeFrom, $NegativeTo)
    if ($broken -eq $negText) { throw 'negative-control break did not change the mirror file' }
    Write-TextFile $negPath $broken
    $extrasNegative = Get-ExtraCompile -SourceRoot $NegativeRoot -BaseSet $baseSet -NewAsmdefDirs $newAsmdefDirs

    $extraSummary = @()
    foreach ($flavour in @('patched', 'negative')) {
        $map = if ($flavour -eq 'patched') { $extrasPatched } else { $extrasNegative }
        foreach ($owner in $map.Keys) { $extraSummary += "$flavour/$owner=$($map[$owner].Count)" }
    }
    $addedNames = @($newAsmdefs | ForEach-Object { $_.Name })
    $mirrorDetail = "base=$baseCount patched=$patchCount external=$externalCount new-sources=$($extraSummary -join ',') new-asmdefs=$($addedNames -join ',')"
} catch {
    $mirrorOk = $false
    $mirrorError = $_.Exception.Message
    Write-TextFile (Join-Path $OutRoot 'mirror.log') ("# mirror failure`n" + $_.Exception.Message + "`n")
}

# --- DLL snapshot (never compile against live ScriptAssemblies) -------------

try {
    $saOut = Join-Path $script:DllSnapshot 'sa'
    New-Item -ItemType Directory -Force -Path $saOut | Out-Null
    $dlls = @(Get-ChildItem -LiteralPath $script:LiveScriptAssemblies -Filter *.dll -File)
    foreach ($dll in $dlls) { Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $saOut $dll.Name) -Force }
    foreach ($dll in @(Get-ChildItem -LiteralPath $saOut -Filter *.dll -File)) {
        $script:SnapshotByName[$dll.BaseName] = $dll.FullName
    }
    if ($dlls.Count -eq 0) { throw "no DLLs under $($script:LiveScriptAssemblies)" }
    $snapshotTime = Get-Date -Format 'yyyy-MM-dd HH:mm:ss'
    $snapshotDetail = "$($dlls.Count) DLLs at $snapshotTime"
} catch {
    $snapshotOk = $false
    $snapshotDetail = $_.Exception.Message
}

$netCandidates = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') `
    -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending
$script:NetFrameworkRoot = $null
foreach ($candidate in $netCandidates) {
    $buildDir = Join-Path $candidate.FullName 'build'
    if (Test-Path (Join-Path $buildDir '.NETFramework\v4.6.1\mscorlib.dll')) {
        $script:NetFrameworkRoot = (Resolve-Path $buildDir).Path.TrimEnd('\') + '\'
        break
    }
}

# --- check 2: compile-all (+ the new assemblies) ---------------------------

$compileLog = Join-Path $OutRoot 'compile-all.log'
$compileOk = $false
$compileDetail = ''
$negativeOk = $false
$negativeDetail = ''
$newAsmdefOk = $false
$newAsmdefDetail = ''
$script:BaseResults = @{}
$script:PatchedResults = @{}
$script:NewResults = @{}

try {
    if (-not $mirrorOk) { throw "mirror setup failed: $mirrorError" }
    if (-not $snapshotOk) { throw "DLL snapshot failed: $snapshotDetail" }
    if (-not $script:NetFrameworkRoot) { throw 'net461 reference assemblies not found in the NuGet cache' }
    if ($script:Order.Count -ne $script:Projects.Count) { throw "project order incomplete: $($script:Order.Count)/$($script:Projects.Count)" }

    $summary = New-Object System.Collections.ArrayList
    [void]$summary.Add('# compile-all')
    [void]$summary.Add("# mirror: $mirrorDetail")
    [void]$summary.Add("# snapshot: $snapshotDetail")
    [void]$summary.Add("# live projects: $($script:Order.Count)  new asmdefs: $($newAsmdefs.Count)")
    [void]$summary.Add("# order: $($script:Order -join ' -> ')")
    foreach ($m in @($script:MissingSources | Select-Object -Unique)) { [void]$summary.Add("# missing source: $m") }
    foreach ($m in @($script:MissingRefs | Select-Object -Unique)) { [void]$summary.Add("# missing reference: $m") }
    [void]$summary.Add('')

    foreach ($flavour in @('base', 'patched')) {
        $sourceRoot = if ($flavour -eq 'base') { $BaseRoot } else { $PatchedRoot }
        Write-Host "  compile $flavour ..."
        foreach ($id in $script:Order) {
            $extras = @()
            if ($flavour -eq 'patched' -and $extrasPatched.ContainsKey($id)) { $extras = @($extrasPatched[$id]) }
            $gen = New-GateProject -Id $id -Flavour $flavour -SourceRoot $sourceRoot -DependencyFlavour $flavour -Extras $extras
            $log = Join-Path (Join-Path $OutRoot ('compile\' + $flavour)) ($id + '.log')
            $result = Get-BuildResult -ProjectPath $gen.Path -LogPath $log -FlavourRoot $sourceRoot
            $result | Add-Member -NotePropertyName Dll -NotePropertyValue $gen.Dll -Force
            $result | Add-Member -NotePropertyName Sources -NotePropertyValue $gen.Sources -Force
            if ($flavour -eq 'base') { $script:BaseResults[$id] = $result }
            else { $script:PatchedResults[$id] = $result }
        }
    }

    # New assemblies: no live csproj, compiled from their asmdef with the Skills test template.
    $patchedAsmDlls = @{}
    # Non-Player variants first: when two projects share an AssemblyName, prefer the plain one.
    foreach ($id in @($script:Order | Sort-Object { $_ -match '\.Player$' })) {
        $asm = $script:Projects[$id].AssemblyName
        $dll = $script:PatchedResults[$id].Dll
        if (-not $patchedAsmDlls.ContainsKey($asm) -and (Test-Path -LiteralPath $dll)) { $patchedAsmDlls[$asm] = $dll }
    }
    $templatePath = Join-Path $BaseRoot 'Zombera.Tests.Skills.csproj'
    if ($newAsmdefs.Count -gt 0 -and -not (Test-Path -LiteralPath $templatePath)) {
        throw "borrowed test template missing: $templatePath"
    }
    foreach ($asmdef in @($newAsmdefs)) {
        $sources = @(Get-AsmdefSources -SourceRoot $PatchedRoot -RelDir $asmdef.Dir)
        $gen = New-AsmdefProject -Name $asmdef.Name -TemplatePath $templatePath -Flavour 'patched' -Sources $sources `
            -AsmdefReferences $asmdef.References -BuiltDlls $patchedAsmDlls
        $log = Join-Path (Join-Path $OutRoot 'compile\patched') ($asmdef.Name + '.log')
        $result = Get-BuildResult -ProjectPath $gen.Path -LogPath $log -FlavourRoot $PatchedRoot
        $result | Add-Member -NotePropertyName Dll -NotePropertyValue $gen.Dll -Force
        $result | Add-Member -NotePropertyName Sources -NotePropertyValue $gen.Sources -Force
        $script:NewResults[$asmdef.Name] = $result
    }

    $totalProjects = $script:Order.Count + $newAsmdefs.Count
    $passCount = 0
    $newErrorTotal = 0
    $baseErrorTotal = 0
    $unparsed = New-Object System.Collections.ArrayList
    $failedPairs = New-Object System.Collections.ArrayList

    foreach ($id in $script:Order) {
        $before = $script:BaseResults[$id]
        $after = $script:PatchedResults[$id]
        $cmp = Compare-Multisets -Base $before.Errors -Patched $after.Errors
        $baseErrorTotal += $before.Errors.Count
        $newErrorTotal += $cmp.New
        $thisOk = $cmp.Equal
        if ($before.ExitCode -ne 0 -and $before.Errors.Count -eq 0) { $thisOk = $false; [void]$unparsed.Add("$id base") }
        if ($after.ExitCode -ne 0 -and $after.Errors.Count -eq 0) { $thisOk = $false; [void]$unparsed.Add("$id patched") }
        if ($thisOk) { $passCount++ }
        if ($before.ExitCode -ne 0 -and $after.ExitCode -ne 0) { [void]$failedPairs.Add($id) }
        $line = ('{0,-72} base e{1,-4} x{2,-4} patched e{3,-4} x{4,-4} new={5} removed={6} {7}' -f `
            $id, $before.Errors.Count, $before.ExitCode, $after.Errors.Count, $after.ExitCode, $cmp.New, $cmp.Removed,
            $(if ($thisOk) { 'OK' } else { 'FAIL' }))
        Write-Host $line
        [void]$summary.Add($line)
        if (-not $cmp.Equal) {
            $b = @{}; $p = @{}
            foreach ($k in $before.Errors) { if ($b.ContainsKey($k)) { $b[$k]++ } else { $b[$k] = 1 } }
            foreach ($k in $after.Errors) { if ($p.ContainsKey($k)) { $p[$k]++ } else { $p[$k] = 1 } }
            foreach ($k in $p.Keys) { $d = $p[$k] - [int]$b[$k]; if ($d -gt 0) { [void]$summary.Add("  +$d $k") } }
            foreach ($k in $b.Keys) { $d = $b[$k] - [int]$p[$k]; if ($d -gt 0) { [void]$summary.Add("  -$d $k") } }
        }
    }

    foreach ($asmdef in @($newAsmdefs)) {
        $after = $script:NewResults[$asmdef.Name]
        $newErrorTotal += $after.Errors.Count
        $thisOk = ($after.Errors.Count -eq 0)
        if ($after.ExitCode -ne 0 -and $after.Errors.Count -eq 0) { $thisOk = $false; [void]$unparsed.Add("$($asmdef.Name) patched") }
        if ($thisOk) { $passCount++ }
        $line = ('{0,-72} base n/a          patched e{1,-4} x{2,-4} new={3} removed=0 {4}' -f `
            $asmdef.Name, $after.Errors.Count, $after.ExitCode, $after.Errors.Count, $(if ($thisOk) { 'OK' } else { 'FAIL' }))
        Write-Host $line
        [void]$summary.Add($line)
        foreach ($k in $after.Errors) { [void]$summary.Add("  +$k") }
    }

    $compileOk = ($passCount -eq $totalProjects) -and ($unparsed.Count -eq 0)
    $compileDetail = "{0}/{1} projects, {2} new errors (base errors total {3})" -f $passCount, $totalProjects, $newErrorTotal, $baseErrorTotal
    if ($unparsed.Count -gt 0) { $compileDetail += '; unparsed build failures: ' + ($unparsed -join ',') }
    if ($failedPairs.Count -gt 0) { $compileDetail += '; pre-existing failures: ' + ($failedPairs -join ',') }
    [void]$summary.Add('')
    [void]$summary.Add("RESULT: $(if ($compileOk) { 'PASS' } else { 'FAIL' }) $compileDetail")
    Write-TextFile $compileLog (($summary -join "`n") + "`n")
    Add-CheckResult 'compile-all' $compileOk $compileDetail
    # --- check 5 (part 2): the added asmdefs compiled cleanly -----------------
    $failedNew = @($script:NewResults.Values | Where-Object { $_.Errors.Count -gt 0 })
    $newAsmdefOk = ($failedNew.Count -eq 0) -and ($script:NewResults.Count -eq $newAsmdefs.Count)
    $addedText = if ($newAsmdefs.Count -gt 0) { (@($newAsmdefs | ForEach-Object { $_.Name }) -join ',') } else { 'none' }
    $newAsmdefErrors = 0
    foreach ($r in $failedNew) { $newAsmdefErrors += $r.Errors.Count }
    $newAsmdefDetail = "added=$addedText compiled=$($script:NewResults.Count)/$($newAsmdefs.Count) errors=$newAsmdefErrors"
    if ($newAsmdefs.Count -gt 0) { $newAsmdefDetail += ' asmdefs=' + (@($newAsmdefs | ForEach-Object { $_.Rel }) -join ',') }
    Write-TextFile (Join-Path $OutRoot 'new-assemblies.log') ("# new-assemblies`n# $newAsmdefDetail`n")
    Add-CheckResult 'new-assemblies' $newAsmdefOk $newAsmdefDetail
    # --- check 3: negative-control -------------------------------------------
    $negId = @($script:Projects.Keys | Where-Object {
        $script:Projects[$_].AssemblyName -eq $NegativeTarget -and $_ -notmatch '\.Player$' } | Sort-Object) | Select-Object -First 1
    if (-not $negId) { $negId = @($script:Projects.Keys | Where-Object {
        $script:Projects[$_].AssemblyName -eq $NegativeTarget } | Sort-Object) | Select-Object -First 1 }
    if (-not $negId) { throw "negative-control target assembly not found in the first-party set: $NegativeTarget" }
    if (-not $script:PatchedResults.ContainsKey($negId)) { throw "patched build result for $negId is missing" }

    $negExtras = @()
    if ($extrasNegative.ContainsKey($negId)) { $negExtras = @($extrasNegative[$negId]) }
    $negGen = New-GateProject -Id $negId -Flavour 'negative' -SourceRoot $NegativeRoot -DependencyFlavour 'patched' -Extras $negExtras
    $negLog = Join-Path (Join-Path $OutRoot 'compile\negative') ($negId + '.log')
    $negResult = Get-BuildResult -ProjectPath $negGen.Path -LogPath $negLog -FlavourRoot $NegativeRoot
    $patchedTarget = $script:PatchedResults[$negId]
    $negCmp = Compare-Multisets -Base $patchedTarget.Errors -Patched $negResult.Errors
    $breakToken = ([regex]::Match($NegativeTo, '[A-Za-z_][A-Za-z0-9_]*')).Value
    $breakHits = @($negResult.Errors | Where-Object { $breakToken -and $_.Contains($breakToken) })
    $negativeOk = ($negResult.ExitCode -ne 0) -and ($negCmp.New -ge 1)
    $negativeDetail = "$NegativeTarget exit=$($negResult.ExitCode) new-errors=$($negCmp.New) patched-errors=$($patchedTarget.Errors.Count) break-hits=$($breakHits.Count)"
    $negLines = New-Object System.Collections.ArrayList
    [void]$negLines.Add('# negative-control')
    [void]$negLines.Add("# $negativeDetail")
    [void]$negLines.Add("# replacement: $NegativeFrom -> $NegativeTo")
    [void]$negLines.Add("# file: $NegativeFile")
    [void]$negLines.Add('')
    foreach ($k in $negResult.Errors) { [void]$negLines.Add("NEW: $k") }
    Write-TextFile (Join-Path $OutRoot 'negative-control.log') (($negLines -join "`n") + "`n")
    Add-CheckResult 'negative-control' $negativeOk $negativeDetail
} catch {
    $message = $_.Exception.Message
    if (-not (@($script:GateChecks | Where-Object { $_.Name -eq 'compile-all' }).Count -gt 0)) {
        Write-TextFile $compileLog ("# compile-all exception`n" + $message + "`n")
        Add-CheckResult 'compile-all' $false $message
    }
    if (-not (@($script:GateChecks | Where-Object { $_.Name -eq 'negative-control' }).Count -gt 0)) {
        Write-TextFile (Join-Path $OutRoot 'negative-control.log') ("# negative-control exception`n" + $message + "`n")
        Add-CheckResult 'negative-control' $false $message
    }
    if (-not (@($script:GateChecks | Where-Object { $_.Name -eq 'new-assemblies' }).Count -gt 0)) {
        Add-CheckResult 'new-assemblies' $false $message
    }
}

# --- check 4: lint-lines ---------------------------------------------------

$touchedCs = New-Object System.Collections.ArrayList
foreach ($diffPath in $DiffPaths) {
    foreach ($rel in @(Get-DiffTouchedPaths $diffPath)) {
        if ($rel -match '\.cs$' -and -not $touchedCs.Contains($rel)) { [void]$touchedCs.Add($rel) }
    }
}
if (-not $mirrorOk) {
    Add-CheckResult 'lint-lines' $false ("mirror unavailable: " + $mirrorError)
} else {
    $over = New-Object System.Collections.ArrayList
    $lintLines = New-Object System.Collections.ArrayList
    [void]$lintLines.Add('# lint-lines (patched mirror, limit 500)')
    $maxRel = ''
    $maxCount = 0
    foreach ($rel in $touchedCs) {
        $file = Join-Path $PatchedRoot ($rel -replace '/', '\')
        if (-not (Test-Path -LiteralPath $file)) {
            [void]$over.Add("$rel missing")
            [void]$lintLines.Add("MISSING $rel")
            continue
        }
        $count = @([System.IO.File]::ReadAllLines($file)).Count
        if ($count -gt $maxCount) { $maxCount = $count; $maxRel = $rel }
        $mark = if ($count -lt 500) { 'OK  ' } else { 'FAIL' }
        [void]$lintLines.Add(('{0} {1} lines={2}' -f $mark, $rel, $count))
        if ($count -ge 500) { [void]$over.Add("$rel=$count") }
    }
    Write-TextFile (Join-Path $OutRoot 'lint-lines.log') (($lintLines -join "`n") + "`n")
    $lintOk = ($over.Count -eq 0)
    $maxLeaf = if ($maxRel) { Split-Path -Leaf $maxRel } else { 'n/a' }
    Add-CheckResult 'lint-lines' $lintOk ("files={0} over=500:{1} max={2}:{3}" -f $touchedCs.Count, $over.Count, $maxLeaf, $maxCount)
}

# Ensure the new-assemblies check has a line even when compile aborted early.
if (-not (@($script:GateChecks | Where-Object { $_.Name -eq 'new-assemblies' }).Count -gt 0)) {
    $addedText = if ($newAsmdefs.Count -gt 0) { (@($newAsmdefs | ForEach-Object { $_.Name }) -join ',') } else { 'none' }
    $why = if ($mirrorOk) { 'compile did not reach the added asmdefs' } else { "mirror unavailable: $mirrorError" }
    Add-CheckResult 'new-assemblies' $false "added=$addedText compiled=0/$($newAsmdefs.Count) ($why)"
}

# --- summary --------------------------------------------------------------

$failed = @($script:GateChecks | Where-Object { -not $_.Ok })
$seconds = [math]::Round($script:GateWatch.Elapsed.TotalSeconds, 1)
$exitCode = if ($failed.Count -gt 0) { 1 } else { 0 }
$finalLine = 'gate head={0} snapshot={1} seconds={2} exit={3} failed-checks={4}' -f `
    $LiveHead, $snapshotTime, $seconds, $exitCode, $failed.Count
Write-Host $finalLine
Add-Content -LiteralPath $script:GateLog -Value ("# failed checks: " + $failed.Count) -Encoding UTF8
Add-Content -LiteralPath $script:GateLog -Value ("# " + $finalLine) -Encoding UTF8
exit $exitCode
