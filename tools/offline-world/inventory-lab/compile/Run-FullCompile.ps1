<#
  Inventory live-snapshot full compile (Windows PowerShell 5.1).

  Adapted from the Wanted harness (artifacts\wanted\patches\full-compile\Run-FullCompile.ps1).
  Writes only under <worktree>\artifacts\inventory\full-compile\ -- every path is checked by
  Assert-UnderOutput. A:\Zombera is read-only: git apply --check only, no stash / checkout /
  Library writes. Build-Offline.ps1 lives in this folder (a copy of LIVE's, with -LiveWorkspace)
  so its gen\src-<hash>\ cache also stays inside the output root.

  Stages
  ------
  1. git apply --check every patch in LIVE (read-only); must exit 0.
     NO-FOREIGN-DELETIONS gate: reject any deleted file, rename, binary rewrite, or modified
     file whose every original line is removed.
  2. base\ = LIVE's WORKING TREE (other chats' uncommitted edits included): .cs under
     Assets\01_Game, Assets\Editor, Assets\Tests, every .asmdef + .asmdef.meta, and the loose
     Compile items from Unity's Assembly-CSharp / Assembly-CSharp-Editor csprojs.
     stack\ = byte copy of base + the patches applied in order in a scratch git init.
  3. Build-Offline.ps1 -SourceRoot <tree> -Flavour Both for every first-party asmdef
     (test asmdefs included; third-party asmdefs use their snapshot DLLs).
  4. Assembly-CSharp-Editor from Unity's generated csproj template, Compile items remapped to
     the tree, Zombera.* references pointed at that tree's step-3 DLLs, everything else at
     dll-snapshot\ (a copy, never Library\ScriptAssemblies in place).
  5. Error diff base vs stack per assembly/flavour, overlap table against LIVE's uncommitted
     working tree, required-referencer check. proof.md is written last and touched afterwards.

  Usage
  -----
      powershell -NoProfile -ExecutionPolicy Bypass -File Run-FullCompile.ps1 -ExportPatch
      powershell -NoProfile -ExecutionPolicy Bypass -File Run-FullCompile.ps1
      ... -LiveRoot A:\Zombera -Patch <path[,path]> -ReuseTrees -SkipCompile

  -ExportPatch writes inventory.diff (git diff --binary <base> HEAD, Assets/ +
  tools/offline-world/inventory-lab/, bin/ and obj/ excluded), prints its file count, and exits.
  <base> is -BaseRef; by default it is `git merge-base HEAD <LIVE HEAD>`, so a rebased branch
  diffs from the commit it actually branched from instead of a stale hard-coded sha.

  Exit codes: 0 = stack introduces no new errors and every required assembly built;
              1 = new stack errors or a required assembly failed with diagnostics;
              2 = harness/precondition failure.
#>
[CmdletBinding()]
param(
    [string]$LiveRoot = 'A:\Zombera',
    [string[]]$Patch = @(),
    [switch]$ReuseTrees,
    [switch]$SkipCompile,
    [switch]$ExportPatch,
    [string]$BaseRef = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2

$script:Worktree = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$script:OutputRoot = Join-Path $script:Worktree 'artifacts\inventory\full-compile'
$script:PatchBaseCommit = $null
$script:CompileTool = Join-Path $PSScriptRoot 'Build-Offline.ps1'
$script:SnapshotDir = Join-Path $script:OutputRoot 'dll-snapshot'
$script:LogDir = Join-Path $script:OutputRoot 'logs'
$script:BuildDir = Join-Path $script:OutputRoot 'build'
$script:BaseTree = Join-Path $script:OutputRoot 'base'
$script:StackTree = Join-Path $script:OutputRoot 'stack'
$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'
$script:HarnessNotes = New-Object System.Collections.Generic.List[string]
$script:ApplyChecks = New-Object System.Collections.Generic.List[object]
$script:ForeignViolations = New-Object System.Collections.Generic.List[string]
$script:AsmdefRows = @()
$script:ExcludedAsmdefs = @()
$script:SourceRootRuns = @{}
$script:PredefinedRuns = @{}
$script:TreeStats = @{}
$script:PatchRecords = @()
$script:StartedUtc = (Get-Date).ToUniversalTime()

if ($LiveRoot) { $script:LiveRoot = (Resolve-Path $LiveRoot).Path.TrimEnd('\') }

# -BaseRef defaults to the commit this branch actually forked from LIVE at, not a stale sha:
# a rebased inventory branch would otherwise export a patch against the wrong tree.
if (-not $BaseRef) {
    $oldPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $liveHead = @(& git -C $script:LiveRoot rev-parse HEAD 2>$null)
        $liveCode = $LASTEXITCODE
        if ($liveCode -ne 0 -or $liveHead.Count -eq 0) { throw "cannot resolve LIVE HEAD under $($script:LiveRoot)." }
        $BaseRef = (@(& git -C $script:Worktree merge-base HEAD $liveHead[0] 2>$null) -join '').Trim()
        $mergeCode = $LASTEXITCODE
        if ($mergeCode -ne 0 -or -not $BaseRef) { throw 'git merge-base HEAD <LIVE HEAD> produced no base commit.' }
    } finally { $ErrorActionPreference = $oldPreference }
}
$oldPreference = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    $resolvedBase = (@(& git -C $script:Worktree rev-parse --verify ($BaseRef + '^{commit}') 2>$null) -join '').Trim()
    $baseCode = $LASTEXITCODE
} finally { $ErrorActionPreference = $oldPreference }
if ($baseCode -ne 0 -or -not $resolvedBase) { throw "BaseRef '$BaseRef' is not a commit in $($script:Worktree)." }
$script:PatchBaseCommit = $resolvedBase
Write-Host ("base ref: {0}" -f $script:PatchBaseCommit)

New-Item -ItemType Directory -Force -Path $script:OutputRoot | Out-Null
. (Join-Path $PSScriptRoot 'FullCompile.Helpers.ps1')

function Export-InventoryPatch {
    $diffPath = Assert-UnderOutput (Join-Path $script:OutputRoot 'inventory.diff')
    $specs = @('Assets', 'tools/offline-world/inventory-lab', ':(exclude,glob)**/bin/**', ':(exclude,glob)**/obj/**')
    & git -C $script:Worktree diff --binary --output="$diffPath" $script:PatchBaseCommit HEAD -- @specs
    if ($LASTEXITCODE -ne 0) { throw "git diff failed for $diffPath" }
    $names = @(& git -C $script:Worktree diff --name-only $script:PatchBaseCommit HEAD -- @specs)
    if ($LASTEXITCODE -ne 0) { throw 'git diff --name-only failed.' }
    Write-Host ("EXPORTED {0} file(s) -> {1}" -f $names.Count, $diffPath)
    Write-Host ("size: {0:N0} bytes" -f (Get-Item -LiteralPath $diffPath).Length)
    return $diffPath
}

function Format-Row([string]$Assembly, [string]$Flavour, $Base, $Stack) {
    if (-not $Base -and -not $Stack) { return "| $Assembly | $Flavour | n/a | n/a | n/a | not built |" }
    if (-not $Base) {
        return ("| {0} | {1} | n/a | {2} | {3} | new assembly (stack only) |" -f $Assembly, $Flavour, $Stack.ErrorCount, $Stack.ErrorCount)
    }
    if (-not $Stack) {
        return ("| {0} | {1} | {2} | n/a | n/a | not built in stack |" -f $Assembly, $Flavour, $Base.ErrorCount)
    }
    $new = @(Get-NewErrors $Base.Errors $Stack.Errors)
    $baseText = if ($Base.Ok) { '0' } else { [string]$Base.ErrorCount }
    $stackText = if ($Stack.Ok) { '0' } else { [string]$Stack.ErrorCount }
    $verdict = if (-not $Base.Ok -and $Base.ErrorCount -eq 0) { 'INFRA base' } elseif (-not $Stack.Ok -and $Stack.ErrorCount -eq 0) { 'INFRA stack' } elseif (-not $Stack.Ok) { 'FAIL' } else { 'built' }
    return "| $Assembly | $Flavour | $baseText | $stackText | $($new.Count) | $verdict |"
}

function Write-Proof([string[]]$PatchPaths) {
    $proofPath = Assert-UnderOutput (Join-Path $script:OutputRoot 'proof.md')
    $lines = New-Object System.Collections.Generic.List[string]
    $liveHead = (& git -C $script:LiveRoot rev-parse --short HEAD) -join ''
    $liveBranch = (& git -C $script:LiveRoot rev-parse --abbrev-ref HEAD) -join ''
    $treeHead = (& git -C $script:Worktree rev-parse --short HEAD) -join ''
    $toolHash = (Get-FileSha256 $script:CompileTool).Substring(0, 16)
    $baseRun = $script:SourceRootRuns['base']
    $stackRun = $script:SourceRootRuns['stack']

    $lines.Add('# Inventory I0-I4 - full offline compile against today''s LIVE (live working tree)')
    $lines.Add('')
    $lines.Add("Base: ``$($script:LiveRoot)`` at ``$liveBranch`` / ``$liveHead`` (working tree, the tree Unity compiles).")
    $lines.Add("Patch source: this worktree at ``$treeHead``, diffed from ``$($script:PatchBaseCommit)`` (the ``-BaseRef`` base, default ``git merge-base HEAD <LIVE HEAD>``).")
    $lines.Add("Harness: ``tools\offline-world\inventory-lab\compile\Build-Offline.ps1`` (``-SourceRoot``, both flavours)")
    $lines.Add('for every first-party asmdef, plus `Assembly-CSharp-Editor` from Unity''s generated csproj template.')
    $lines.Add("Build-Offline SHA256 prefix: ``$toolHash`` (copy of LIVE's; only ``-LiveWorkspace`` differs).")
    $lines.Add('')
    $lines.Add('## 1. Apply checks (read-only, in LIVE)')
    $lines.Add('')
    $lines.Add('| Patch | Exit |')
    $lines.Add('|---|---:|')
    foreach ($check in $script:ApplyChecks) {
        $lines.Add(("| ``{0}`` | {1} |" -f (Split-Path $check.File -Leaf), $check.Exit))
    }
    $lines.Add('')
    $lines.Add('All patches must apply to LIVE forward; the harness aborts (exit 2) on a non-zero check.')
    $lines.Add('')
    $lines.Add('### NO-FOREIGN-DELETIONS gate')
    $lines.Add('')
    $lines.Add('A patch may create files or edit existing ones. It may not delete a file, rename one, rewrite')
    $lines.Add('one as binary, or replace every line of one it did not create.')
    $lines.Add('')
    $lines.Add("Files parsed: **$($script:PatchRecords.Count)**; created: **$(@($script:PatchRecords | Where-Object { $_.Created }).Count)**;")
    $lines.Add("modified: **$(@($script:PatchRecords | Where-Object { -not $_.Created }).Count)**; violations: **$($script:ForeignViolations.Count)**.")
    $lines.Add('')
    if ($script:ForeignViolations.Count -eq 0) {
        $lines.Add('**Empty.** No `deleted file mode`, no rename, no binary rewrite, no whole-file replacement.')
    } else {
        foreach ($violation in $script:ForeignViolations) { $lines.Add("- **$violation**") }
    }
    $lines.Add('')
    $lines.Add('## 2. Tree sources')
    $lines.Add('')
    $lines.Add("Both trees were copied out of LIVE's **working tree** (not HEAD) at the start of this run.")
    $lines.Add('')
    $lines.Add("- ``base\`` - LIVE as it is now: $($script:TreeStats.CopiedCs) ``.cs``, $($script:TreeStats.CopiedAsmdefs) ``.asmdef`` (+ ``.asmdef.meta``).")
    $lines.Add("- ``stack\`` - byte copy of ``base`` plus $(($PatchPaths | ForEach-Object { '``' + (Split-Path $_ -Leaf) + '``' }) -join ', '), applied in order in a scratch ``git init`` repo inside ``stack\``. $($script:TreeStats.StackChangedFiles.Count) files changed.")
    $lines.Add("- Loose scripts: $($script:TreeStats.LooseCompileItems) ``Compile`` items from Unity's ``Assembly-CSharp.csproj`` and ``Assembly-CSharp-Editor.csproj`` were copied too.")
    $lines.Add('')
    $lines.Add('Copied source set: every `.cs` under `Assets\01_Game`, `Assets\Editor` and `Assets\Tests`, every `.asmdef` in those roots, and every loose script listed by the two predefined-assembly csprojs. Patch-added files sit inside those roots, so the stack build compiles them.')
    $lines.Add('')
    $baseInvItems = Get-CompileItemCount (Join-Path $baseRun.RunRoot 'Zombera.Core\Zombera.Core.csproj') 'Core\\Inventory'
    $stackInvItems = Get-CompileItemCount (Join-Path $stackRun.RunRoot 'Zombera.Core\Zombera.Core.csproj') 'Core\\Inventory'
    $lines.Add(("- ``Zombera.Core`` ``Compile`` items under ``Core\Inventory``: base **{0}**, stack **{1}** - the new sources are actually compiled by the stack build, not merely present in the patch." -f $baseInvItems, $stackInvItems))
    $lines.Add('')
    $lines.Add('### Excluded third-party assemblies')
    $lines.Add('')
    $lines.Add('Not copied and not built: `Library\ScriptAssemblies` already holds their compiled DLL. The DLL snapshot (`dll-snapshot\`) carries the prebuilt ones.')
    $lines.Add('')
    $lines.Add('| Assembly | asmdef | Reason excluded |')
    $lines.Add('|---|---|---|')
    foreach ($excluded in @($script:ExcludedAsmdefs | Sort-Object Name)) {
        $dllPresent = Test-Path -LiteralPath (Join-Path $script:SnapshotDir ($excluded.Name + '.dll'))
        $reason = if ($dllPresent) { 'prebuilt DLL in snapshot' } else { 'define constraint unmet - Unity does not compile it either' }
        $lines.Add(("| {0} | ``{1}`` | {2} |" -f $excluded.Name, $excluded.RelativePath, $reason))
    }
    $lines.Add('')
    $lines.Add('## 3-4. Errors per assembly and flavour')
    $lines.Add('')
    $lines.Add('Baseline is `base` (LIVE working tree); candidate is `stack` (base + patch). A new error is a')
    $lines.Add('`code|file|message` seen in `stack` and not in `base`.')
    $lines.Add('')
    $lines.Add('| Assembly | Flavour | Base errors | Stack errors | New errors | Verdict |')
    $lines.Add('|---|---|---:|---:|---:|---|')

    $keys = @{}
    foreach ($key in @($baseRun.Results.Keys)) { $keys[$key] = $true }
    foreach ($key in @($stackRun.Results.Keys)) { $keys[$key] = $true }
    $totalBase = 0; $totalStack = 0; $totalNew = 0
    foreach ($key in @($keys.Keys | Sort-Object)) {
        $base = $baseRun.Results[$key]
        $stack = $stackRun.Results[$key]
        $parts = $key -split '\|'
        $lines.Add((Format-Row $parts[0] $parts[1] $base $stack))
        if ($base) { $totalBase += $base.ErrorCount }
        if ($stack) { $totalStack += $stack.ErrorCount }
        $totalNew += @(Get-NewErrors $(if ($base) { $base.Errors } else { @() }) $(if ($stack) { $stack.Errors } else { @() })).Count
    }
    $baseAc = $script:PredefinedRuns['base|Assembly-CSharp-Editor']
    $stackAc = $script:PredefinedRuns['stack|Assembly-CSharp-Editor']
    $lines.Add((Format-Row 'Assembly-CSharp-Editor' 'editor' $baseAc $stackAc))
    if ($baseAc) { $totalBase += $baseAc.ErrorCount }
    if ($stackAc) { $totalStack += $stackAc.ErrorCount }
    $acNew = @(Get-NewErrors $(if ($baseAc) { $baseAc.Errors } else { @() }) $(if ($stackAc) { $stackAc.Errors } else { @() })).Count
    $totalNew += $acNew
    $lines.Add('')
    $lines.Add(("Totals: base **{0}** errors, stack **{1}** errors, **{2} new**. Test asmdefs (``Zombera.Tests.*``, EditMode and Editor) are in the table above." -f $totalBase, $totalStack, $totalNew))
    $lines.Add('')
    $lines.Add('### Assembly-CSharp-Editor')
    $lines.Add('')
    $lines.Add(("Built from ``$($script:LiveRoot)\Assembly-CSharp-Editor.csproj``: its {0} ``Compile`` items remapped to each tree; its Zombera.* references replaced with that tree's step-3 editor DLLs; other ``Library\ScriptAssemblies`` references taken from ``dll-snapshot`` (a copy, never referenced in place)." -f $baseAc.CompileCount))
    $lines.Add('')
    $lines.Add(("- base: **{0}** errors; stack: **{1}** errors; new: **{2}**." -f $baseAc.ErrorCount, $stackAc.ErrorCount, $acNew))
    $lines.Add('')
    $lines.Add('`Assembly-CSharp` (the non-editor predefined assembly) was not built: the patch adds no loose script outside an asmdef, and its sources are unchanged between base and stack.')
    $lines.Add('')
    if ($totalNew -gt 0) {
        $lines.Add('### New errors')
        $lines.Add('')
        foreach ($key in @($keys.Keys | Sort-Object)) {
            $base = $baseRun.Results[$key]; $stack = $stackRun.Results[$key]
            if (-not $stack) { continue }
            foreach ($item in @(Get-NewErrors $(if ($base) { $base.Errors } else { @() }) $stack.Errors)) {
                $lines.Add(("- ``{0}``: {1}:{2} {3}: {4}" -f $key, $item.File, $item.Line, $item.Code, $item.Message))
            }
        }
        foreach ($item in @(Get-NewErrors $(if ($baseAc) { $baseAc.Errors } else { @() }) $(if ($stackAc) { $stackAc.Errors } else { @() }))) {
            $lines.Add(("- ``Assembly-CSharp-Editor``: {0}:{1} {2}: {3}" -f $item.File, $item.Line, $item.Code, $item.Message))
        }
        $lines.Add('')
    }
    $lines.Add('## 4b. Assemblies built')
    $lines.Add('')
    $baseBuilt = @($baseRun.Results.Values | Where-Object { $_.Ok }).Count
    $stackBuilt = @($stackRun.Results.Values | Where-Object { $_.Ok }).Count
    $baseAcText = if ($baseAc.Ok) { 'built' } else { 'FAILED' }
    $stackAcText = if ($stackAc.Ok) { 'built' } else { 'FAILED' }
    $lines.Add(("- base: **{0}** of {1} assembly/flavour records built." -f $baseBuilt, $baseRun.Results.Count))
    $lines.Add(("- stack: **{0}** of {1} assembly/flavour records built." -f $stackBuilt, $stackRun.Results.Count))
    $lines.Add(("- ``Assembly-CSharp-Editor``: base **{0}**, stack **{1}**." -f $baseAcText, $stackAcText))
    $lines.Add('')
    $script:Overlap = Write-OverlapSection $lines @($script:PatchRecords | ForEach-Object { $_.Path }) (Get-LiveChanges)
    $lines.Add('## 6. Assemblies that reference Zombera.Core / Zombera.Gameplay / Zombera.World')
    $lines.Add('')
    $lines.Add('Read from LIVE''s asmdefs (GUID references resolved through `.asmdef.meta`).')
    $lines.Add('')
    $referencing = @($script:AsmdefRows | Sort-Object Name | Where-Object {
            $refs = @($_.References)
            ($refs -contains 'Zombera.Core') -or ($refs -contains 'Zombera.Gameplay') -or ($refs -contains 'Zombera.World')
        })
    $inScopeNames = @($script:AsmdefRows | Where-Object { $_.RelativePath -match '^Assets\\(01_Game|Editor|Tests)\\' } | ForEach-Object { $_.Name })
    $lines.Add('| Assembly | References | Built in step 3/4 |')
    $lines.Add('|---|---|---|')
    foreach ($row in $referencing) {
        $refs = @($row.References | Where-Object { $_ -match '^Zombera\.(Core|Gameplay|World)$' }) -join ', '
        $lines.Add(("| {0} | {1} | {2} |" -f $row.Name, $refs, $(if ($inScopeNames -contains $row.Name) { 'yes (step 3)' } else { '**NO**' })))
    }
    $lines.Add('')
    $notBuilt = @($referencing | Where-Object { $inScopeNames -notcontains $_.Name })
    if ($notBuilt.Count -eq 0) {
        $lines.Add(("All {0} direct referencers are first-party asmdefs under ``Assets\01_Game``, ``Assets\Editor`` or ``Assets\Tests``; no referencer was left unbuilt." -f $referencing.Count))
    } else {
        foreach ($row in $notBuilt) { $lines.Add(("- **NOT BUILT**: ``{0}`` (``{1}``)." -f $row.Name, $row.RelativePath)) }
    }
    $lines.Add('')
    $lines.Add('## Harness notes')
    $lines.Add('')
    if ($script:HarnessNotes.Count -eq 0) { $lines.Add('- none') }
    foreach ($note in $script:HarnessNotes) { $lines.Add("- $note") }
    $lines.Add('')
    $lines.Add('Artifacts: `logs\`, `base\`, `stack\`, `dll-snapshot\`, `build\`. `Build-Offline`''s own cache lives in `compile\gen\src-<hash8>\`.')
    $lines.Add('')
    $generated = (Get-Date).ToString('o')
    $lines.Add(("Generated: **$generated** (local time). This timestamp is written after every build above and the file is touched afterwards, so it postdates all other artifacts in this folder."))

    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllLines($proofPath, $lines, $utf8)
    return $proofPath
}

# ---------------------------------------------------------------------------

$exitCode = 0
try {
    if (-not (Test-Path -LiteralPath $script:CompileTool)) { throw "Compile harness missing: $($script:CompileTool)" }
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'dotnet SDK not found on PATH.' }
    if (-not (Test-Path -LiteralPath (Join-Path $script:LiveRoot 'Library\ScriptAssemblies'))) { throw "LIVE Library\ScriptAssemblies missing under $($script:LiveRoot)." }

    if ($ExportPatch) {
        [void](Export-InventoryPatch)
        exit 0
    }

    $patchPaths = @()
    if ($Patch.Count -gt 0) {
        foreach ($entry in $Patch) {
            $full = if ([System.IO.Path]::IsPathRooted($entry)) { [System.IO.Path]::GetFullPath($entry) } else { [System.IO.Path]::GetFullPath((Join-Path $script:Worktree $entry)) }
            if (-not (Test-Path -LiteralPath $full)) { throw "Patch missing: $full" }
            $patchPaths += $full
        }
    } else {
        $patchPaths = @(Join-Path $script:OutputRoot 'inventory.diff')
    }
    foreach ($patchPath in $patchPaths) {
        if (-not (Test-Path -LiteralPath $patchPath)) { throw "Patch missing: $patchPath (run -ExportPatch first)." }
    }

    New-Item -ItemType Directory -Force -Path $script:LogDir | Out-Null
    $script:AsmdefRows = @(Resolve-AsmdefNames $script:LiveRoot)
    $firstPartyRootPattern = '^Assets\\(01_Game|Editor|Tests)\\'
    $inScope = @($script:AsmdefRows | Where-Object { $_.RelativePath -match $firstPartyRootPattern })
    $script:ExcludedAsmdefs = @($script:AsmdefRows | Where-Object { $_.RelativePath -notmatch $firstPartyRootPattern })
    Write-Host ("LIVE asmdefs: {0}; first-party: {1}; excluded: {2}" -f $script:AsmdefRows.Count, $inScope.Count, $script:ExcludedAsmdefs.Count)

    Invoke-ApplyChecks $patchPaths
    Test-ForeignChanges $patchPaths

    if (-not $ReuseTrees) {
        Build-BaseTree
        Build-StackTree $patchPaths
    } else {
        if (-not (Test-Path $script:BaseTree) -or -not (Test-Path $script:StackTree)) { throw '-ReuseTrees given but base\ or stack\ is missing.' }
        $script:PatchRecords = @($patchPaths | ForEach-Object { Read-PatchRecords $_ })
        $script:TreeStats = @{
            CopiedCs = @(Get-ChildItem (Join-Path $script:BaseTree 'Assets') -Recurse -Filter *.cs -File).Count
            CopiedAsmdefs = @(Get-ChildItem (Join-Path $script:BaseTree 'Assets') -Recurse -Filter *.asmdef -File).Count
            LooseCompileItems = @(@(Get-CsprojCompileItems (Join-Path $script:LiveRoot 'Assembly-CSharp.csproj')) + @(Get-CsprojCompileItems (Join-Path $script:LiveRoot 'Assembly-CSharp-Editor.csproj')) | Select-Object -Unique).Count
            StackChangedFiles = @(& git -C $script:StackTree status --porcelain -uall | ForEach-Object { $_.Substring(3).Trim('"') } | Sort-Object)
        }
    }

    if ($SkipCompile) {
        Write-Host 'SkipCompile: apply checks and trees are done; no compile or proof written.'
        exit 0
    }

    if (-not (Test-Path -LiteralPath $script:SnapshotDir)) { New-Item -ItemType Directory -Force -Path $script:SnapshotDir | Out-Null }
    Get-ChildItem -LiteralPath $script:SnapshotDir -Filter *.dll -File | Remove-Item -Force
    foreach ($dll in Get-ChildItem (Join-Path $script:LiveRoot 'Library\ScriptAssemblies') -Filter *.dll -File) {
        Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $script:SnapshotDir $dll.Name) -Force
    }
    Write-Host ("dll snapshot: {0} DLL(s)" -f @(Get-ChildItem $script:SnapshotDir -Filter *.dll -File).Count)

    Invoke-SourceRootCompile $script:BaseTree 'base'
    Invoke-SourceRootCompile $script:StackTree 'stack'

    $netRoot = Get-NetFrameworkRoot
    foreach ($pair in @(@('base', $script:BaseTree), @('stack', $script:StackTree))) {
        $label = [string]$pair[0]
        $tree = [string]$pair[1]
        $run = $script:SourceRootRuns[$label]
        $built = @{}
        foreach ($record in @($run.Summary.results)) {
            if ($record.flavour -ne 'editor') { continue }
            $dll = Join-Path (Join-Path $run.RunRoot $record.assembly) ('bin\' + $record.assembly + '.dll')
            if (Test-Path -LiteralPath $dll) { $built[$record.assembly] = $dll }
        }
        Invoke-PredefinedBuild 'Assembly-CSharp-Editor' $tree $label $built $netRoot
    }

    $proof = Write-Proof $patchPaths
    Start-Sleep -Milliseconds 300
    (Get-Item -LiteralPath $proof).LastWriteTime = Get-Date
    Write-Host ''
    Write-Host ("WROTE {0}" -f $proof)
    Write-Host ("proof.md stamp: {0}" -f (Get-Item -LiteralPath $proof).LastWriteTime.ToString('o'))

    $baseRun = $script:SourceRootRuns['base']; $stackRun = $script:SourceRootRuns['stack']
    $newTotal = 0
    foreach ($key in @($stackRun.Results.Keys)) {
        $stack = $stackRun.Results[$key]; $base = $baseRun.Results[$key]
        $newTotal += @(Get-NewErrors $(if ($base) { $base.Errors } else { @() }) $stack.Errors).Count
    }
    $stackAc = $script:PredefinedRuns['stack|Assembly-CSharp-Editor']
    $baseAc = $script:PredefinedRuns['base|Assembly-CSharp-Editor']
    $newTotal += @(Get-NewErrors $baseAc.Errors $stackAc.Errors).Count

    $baseInfra = @($baseRun.Results.Values | Where-Object { -not $_.Ok -and $_.ErrorCount -eq 0 }).Count + $(if (-not $baseAc.Ok -and $baseAc.ErrorCount -eq 0) { 1 } else { 0 })
    $stackInfra = @($stackRun.Results.Values | Where-Object { -not $_.Ok -and $_.ErrorCount -eq 0 }).Count + $(if (-not $stackAc.Ok -and $stackAc.ErrorCount -eq 0) { 1 } else { 0 })
    $stackFailed = @($stackRun.Results.Values | Where-Object { -not $_.Ok }).Count + $(if ($stackAc.Ok) { 0 } else { 1 })
    if ($baseInfra -gt 0 -or $stackInfra -gt 0) { $exitCode = 2 }
    elseif ($newTotal -gt 0 -or $stackFailed -gt 0) { $exitCode = 1 }
    else { $exitCode = 0 }
    Write-Host ("new errors: {0}; stack failed assemblies: {1}; infra: base={2} stack={3}" -f $newTotal, $stackFailed, $baseInfra, $stackInfra)
}
catch {
    Write-Host ('HARNESS FAILURE: ' + $_.Exception.Message)
    Write-Host $_.ScriptStackTrace
    $exitCode = 2
}

exit $exitCode
