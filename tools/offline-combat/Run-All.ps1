<#
.SYNOPSIS
    One-command rerun of the offline combat lab: tests (Baseline + Current + F7 + Hits, plus the Bow suite),
    diff-completeness gates, applied-tree checks, and real-assembly compiles of the patched trees.

.DESCRIPTION
    No Unity. Exit 0 only when all of these hold:
      1. Run-Tests.ps1 -Variant All: Baseline reproduces (Oracle + F7 fail), Current/F7/Hits are clean.
      2. f7-applied check: its path set equals f7\targets.ps1 and every live target is byte-identical to
         f7\src (the forward check-diff gate is invalid now that f7.diff is applied).
      3. check-diff.ps1 on fix.diff against git HEAD: every Stage-1 product file matches fixed\src.
      4. check-diff.ps1 on hits.diff: every patched file matches hits\src byte-for-byte.
      4b. check-diff.ps1 on bow.diff: every patched file matches bow\src byte-for-byte, and bow.diff shares no
          file with hits.diff.
      4c. check-diff.ps1 on react.diff: every patched file matches react\src byte-for-byte, and react.diff shares
          no file with hits.diff or bow.diff.
      5. git apply --reverse --check: fix.diff and f7.diff are STILL APPLIED to the working tree. fix.diff is
         checked with the two files f7.diff supersedes excluded; f7's own reverse check covers their combined
         state (f7's context assumes Stage 1 is present).
      6. git apply --check hits.diff, bow.diff and react.diff: the forward patches still apply to the working tree.
      7. compile\Build-F7.ps1 / Build-Hits.ps1 / Build-Bow.ps1 / Build-React.ps1: the patched trees compile with
         0 counted errors and 0 new warnings. Pre-existing errors in untouched assemblies are printed separately
         and not counted. Build-React stages hits.diff first (it consumes the new reaction-hint API).
#>
$ErrorActionPreference = 'Continue'
$labDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $labDir '..\..')).Path
$f7Diff = Join-Path $repoRoot 'artifacts\offline-combat\f7.diff'
$fixDiff = Join-Path $repoRoot 'artifacts\offline-combat\fix.diff'
$hitsDiff = Join-Path $repoRoot 'artifacts\offline-combat\hits.diff'
$bowDiff = Join-Path $repoRoot 'artifacts\offline-combat\bow.diff'
$reactDiff = Join-Path $repoRoot 'artifacts\offline-combat\react.diff'

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'check-diff.ps1') `
    -DiffPath $fixDiff -SourceDir (Join-Path $labDir 'fixed\src') -Base head -SourceSet changed `
    -Exclude 'FixedEventDeps.cs'
$fixGateExit = $LASTEXITCODE

# f7.diff is ALREADY APPLIED, so its forward completeness gate cannot run. Prove the applied shape instead:
# the diff's path set is exactly f7\targets.ps1, and every live target is byte-identical to its f7\src copy.
# (The reverse check below then proves the patch text is the inverse of those same files.)
. (Join-Path $labDir 'diff-common.ps1')
. (Join-Path $labDir 'f7\targets.ps1')
$f7GateExit = 0
$f7DiffPaths = @((Get-DiffEntries $f7Diff) | ForEach-Object { $_.Path } | Sort-Object)
$f7Targets = @($TargetMap.Values | ForEach-Object { $_ -replace '\\', '/' } | Sort-Object)
$f7PathDelta = @(Compare-Object -ReferenceObject $f7Targets -DifferenceObject $f7DiffPaths)
if ($f7PathDelta.Count -gt 0) {
    $f7GateExit = 1
    foreach ($delta in $f7PathDelta) { Write-Host "f7-applied FAIL path $($delta.SideIndicator) $($delta.InputObject)" }
}
foreach ($leaf in $TargetMap.Keys) {
    $copy = Join-Path $labDir ('f7\src\' + $leaf)
    $live = Join-Path $repoRoot ($TargetMap[$leaf] -replace '/', '\')
    if (-not (Test-Path $live)) {
        Write-Host "f7-applied FAIL missing live target: $($TargetMap[$leaf])"
        $f7GateExit = 1
        continue
    }
    $copyHash = (Get-FileHash -Algorithm SHA256 -Path $copy).Hash
    $liveHash = (Get-FileHash -Algorithm SHA256 -Path $live).Hash
    if ($copyHash -ne $liveHash) {
        Write-Host "f7-applied FAIL byte mismatch: $leaf"
        $f7GateExit = 1
    }
}
if ($f7GateExit -eq 0) { Write-Host "f7-applied OK $($TargetMap.Count)/$($TargetMap.Count) (live tree == f7\src)" }

# Bow and hits must never claim the same product file; the brief makes that a stop condition.
$bowOverlapExit = 0
$bowDiffPaths = @((Get-DiffEntries $bowDiff) | ForEach-Object { $_.Path })
$hitsDiffPaths = @((Get-DiffEntries $hitsDiff) | ForEach-Object { $_.Path })
foreach ($path in $bowDiffPaths) {
    if ($hitsDiffPaths -contains $path) {
        $bowOverlapExit = 1
        Write-Host "bow/hits-overlap FAIL shared file: $path"
    }
}
if ($bowOverlapExit -eq 0) { Write-Host 'bow/hits-overlap OK 0 shared files' }

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'check-diff.ps1') `
    -DiffPath $hitsDiff -SourceDir (Join-Path $labDir 'hits\src') -Base worktree -SourceSet all `
    -TargetsFile (Join-Path $labDir 'hits\targets.ps1')
$hitsGateExit = $LASTEXITCODE

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'check-diff.ps1') `
    -DiffPath $bowDiff -SourceDir (Join-Path $labDir 'bow\src') -Base worktree -SourceSet all `
    -TargetsFile (Join-Path $labDir 'bow\targets.ps1')
$bowGateExit = $LASTEXITCODE

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'check-diff.ps1') `
    -DiffPath $reactDiff -SourceDir (Join-Path $labDir 'react\src') -Base worktree -SourceSet all `
    -TargetsFile (Join-Path $labDir 'react\targets.ps1')
$reactGateExit = $LASTEXITCODE

# No product file may appear in two diffs.
$reactOverlapExit = 0
$reactDiffPaths = @((Get-DiffEntries $reactDiff) | ForEach-Object { $_.Path })
foreach ($path in $reactDiffPaths) {
    if ($hitsDiffPaths -contains $path -or $bowDiffPaths -contains $path) {
        $reactOverlapExit = 1
        Write-Host "react/other-overlap FAIL shared file: $path"
    }
}
if ($reactOverlapExit -eq 0) { Write-Host 'react/other-overlap OK 0 shared files' }

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'Run-Tests.ps1') -Variant All
$testsExit = $LASTEXITCODE

& git -C $repoRoot apply --reverse --check $f7Diff
$f7AppliedExit = $LASTEXITCODE

# f7.diff rewrites these two Stage-1 files, so their Stage-1 content is no longer the worktree text.
# f7's reverse check above proves those two files; this check proves the other seven.
& git -C $repoRoot apply --reverse --check `
    --exclude=Assets/01_Game/05_Combat/Management/CombatSwingCatalog.cs `
    --exclude=Assets/01_Game/05_Combat/Management/CombatEncounterManager.Resolution.cs $fixDiff
$fixAppliedExit = $LASTEXITCODE

& git -C $repoRoot apply --check $hitsDiff
$hitsForwardExit = $LASTEXITCODE

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'compile\Build-F7.ps1')
$compileExit = $LASTEXITCODE

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'compile\Build-Hits.ps1')
$hitsCompileExit = $LASTEXITCODE

& git -C $repoRoot apply --check $bowDiff
$bowForwardExit = $LASTEXITCODE

& git -C $repoRoot apply --check $reactDiff
$reactForwardExit = $LASTEXITCODE

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'compile\Build-Bow.ps1')
$bowCompileExit = $LASTEXITCODE

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $labDir 'compile\Build-React.ps1')
$reactCompileExit = $LASTEXITCODE

Write-Host ''
Write-Host ("RUN-ALL tests=$testsExit applied-f7=$f7AppliedExit applied-fix=$fixAppliedExit " +
    "apply-hits=$hitsForwardExit apply-bow=$bowForwardExit apply-react=$reactForwardExit " +
    "diff-fix=$fixGateExit diff-f7=$f7GateExit diff-hits=$hitsGateExit diff-bow=$bowGateExit diff-react=$reactGateExit " +
    "overlap-bow=$bowOverlapExit overlap-react=$reactOverlapExit " +
    "compile-f7=$compileExit compile-hits=$hitsCompileExit compile-bow=$bowCompileExit compile-react=$reactCompileExit")
if ($testsExit -ne 0 -or $f7AppliedExit -ne 0 -or $fixAppliedExit -ne 0 -or
    $hitsForwardExit -ne 0 -or $bowForwardExit -ne 0 -or $reactForwardExit -ne 0 -or $fixGateExit -ne 0 -or
    $f7GateExit -ne 0 -or $hitsGateExit -ne 0 -or $bowGateExit -ne 0 -or $reactGateExit -ne 0 -or
    $bowOverlapExit -ne 0 -or $reactOverlapExit -ne 0 -or
    $compileExit -ne 0 -or $hitsCompileExit -ne 0 -or $bowCompileExit -ne 0 -or $reactCompileExit -ne 0) { exit 1 }
exit 0
