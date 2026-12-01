<#
.SYNOPSIS
  Automated 10-Lane Godot Marathon Fleet Merger & Worktree Syncer (EXP-048).
  Scans wt-godot-g6, g8, g9, g33, g34, g35, g36, g38, g39, g40, g41 under A:\ZomberaTemp,
  detects clean lanes with commits ahead of godot/agy-sim-gameplay, runs file-overlap pre-check,
  supports -DryRun JSON preview, merges clean branches one-by-one into wt-godot-agy (auto-aborting
  conflicts without halting remaining lanes), verifies via Check-GodotArchitectureGuardrails +
  dotnet build --no-dependencies + Run-GodotParitySmokeReport -SkipBuild, and optionally
  fast-forwards clean idle worktrees (-SyncWorktrees). Strictly ZERO-GPU, PS 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$WorktreesRoot = 'A:\ZomberaTemp',
    [string]$TargetWorktree = 'A:\ZomberaTemp\wt-godot-agy',
    [string]$TargetBranch = 'godot/agy-sim-gameplay',
    [string[]]$Lanes = @('wt-godot-g6','wt-godot-g8','wt-godot-g9','wt-godot-g33','wt-godot-g34','wt-godot-g35','wt-godot-g36','wt-godot-g38','wt-godot-g39','wt-godot-g40','wt-godot-g41'),
    [switch]$DryRun,
    [switch]$SyncWorktrees,
    [switch]$CheckoutTargetBranch,
    [switch]$SkipSmoke,
    [switch]$AlwaysVerify
)

$ErrorActionPreference = 'Stop'
$totalSw = [System.Diagnostics.Stopwatch]::StartNew()
$helpersPath = Join-Path $PSScriptRoot 'GodotCycleHelpers.ps1'
if (Test-Path -LiteralPath $helpersPath -PathType Leaf) { . $helpersPath }

function Invoke-GitFleet([string[]]$GitArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $fastArgs = @('-c', 'core.autocrlf=false', '-c', 'core.fscache=true') + $GitArgs
        $out = @(& git @fastArgs 2>&1 | ForEach-Object { [string]$_ })
        return [pscustomobject]@{ ExitCode = [int]$LASTEXITCODE; Lines = $out; Text = ($out -join "`n").Trim() }
    } finally { $ErrorActionPreference = $prev }
}

function Is-IgnorableBuildArtifact([string]$PorcelainLine) {
    if ([string]::IsNullOrWhiteSpace($PorcelainLine) -or $PorcelainLine.Length -lt 4) { return $false }
    if (-not $PorcelainLine.StartsWith('?? ')) { return $false }
    $rel = $PorcelainLine.Substring(3).Trim().Trim('"').Replace('\', '/')
    if ($rel -match '^tools/offline-world/simhost/(bin|obj)/?$' -or $rel -match '^tools/orch-hub/src/[^/]+/(bin|obj)/?$' -or $rel -match '^tools/godot-spike/(\.godot|bin|obj)/?$') {
        return $true
    }
    return $false
}

function Get-DirtyEntries([string]$RepoDir) {
    $st = Invoke-GitFleet @('-C', $RepoDir, 'status', '--porcelain')
    if ($st.ExitCode -ne 0) { return @("git status failed: $($st.Text)") }
    $dirty = New-Object System.Collections.ArrayList
    foreach ($ln in $st.Lines) {
        if ([string]::IsNullOrWhiteSpace($ln)) { continue }
        if (Is-IgnorableBuildArtifact $ln) { continue }
        [void]$dirty.Add($ln)
    }
    return @($dirty.ToArray())
}

if (-not (Test-Path -LiteralPath $TargetWorktree -PathType Container)) {
    throw "Target worktree not found: $TargetWorktree"
}
$targetBranchNow = (Invoke-GitFleet @('-C', $TargetWorktree, 'rev-parse', '--abbrev-ref', 'HEAD')).Text
$targetShaBefore = (Invoke-GitFleet @('-C', $TargetWorktree, 'rev-parse', '--short', $TargetBranch)).Text
$targetDirty = @(Get-DirtyEntries $TargetWorktree)
if ([string]::IsNullOrWhiteSpace($targetShaBefore)) {
    throw "Failed to resolve target branch '$TargetBranch' in $TargetWorktree"
}

# 1. Scan all fleet worktrees & collect ahead/behind, cleanliness, commits, and changed files
$laneReports = New-Object System.Collections.ArrayList
$fileOwners = @{}
foreach ($laneName in $Lanes) {
    $wtPath = Join-Path $WorktreesRoot $laneName
    if (-not (Test-Path -LiteralPath $wtPath -PathType Container)) {
        [void]$laneReports.Add([ordered]@{ lane = $laneName; path = $wtPath; exists = $false; status = 'missing' })
        continue
    }
    $branch = (Invoke-GitFleet @('-C', $wtPath, 'rev-parse', '--abbrev-ref', 'HEAD')).Text
    $sha = (Invoke-GitFleet @('-C', $wtPath, 'rev-parse', '--short', 'HEAD')).Text
    $dirtyEntries = @(Get-DirtyEntries $wtPath)
    $isDirty = ($dirtyEntries.Count -gt 0)
    $lr = Invoke-GitFleet @('-C', $wtPath, 'rev-list', '--left-right', '--count', "$TargetBranch...HEAD")
    $behind = 0; $ahead = 0
    if ($lr.ExitCode -eq 0 -and $lr.Text -match '^(\d+)\s+(\d+)$') {
        $behind = [int]$Matches[1]; $ahead = [int]$Matches[2]
    }
    $pendingCommits = @()
    $changedFiles = @()
    if ($ahead -gt 0) {
        $logRes = Invoke-GitFleet @('-C', $wtPath, 'log', '--oneline', "$TargetBranch..HEAD")
        if ($logRes.ExitCode -eq 0) { $pendingCommits = @($logRes.Lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) }
        $diffRes = Invoke-GitFleet @('-C', $wtPath, 'diff', '--name-only', "$TargetBranch...HEAD")
        if ($diffRes.ExitCode -eq 0) { $changedFiles = @($diffRes.Lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) }
        foreach ($cf in $changedFiles) {
            if (-not $fileOwners.ContainsKey($cf)) { $fileOwners[$cf] = New-Object System.Collections.ArrayList }
            [void]$fileOwners[$cf].Add($laneName)
        }
    }
    $state = if ($branch -eq 'HEAD' -or [string]::IsNullOrWhiteSpace($branch)) {
        'detached_head'
    } elseif ($ahead -gt 0 -and -not $isDirty) {
        'ready_to_merge'
    } elseif ($ahead -gt 0 -and $isDirty) {
        'dirty_ahead_skipped'
    } elseif ($behind -gt 0 -and -not $isDirty) {
        'idle_behind'
    } elseif ($isDirty) {
        'dirty_active'
    } else {
        'up_to_date'
    }
    [void]$laneReports.Add([ordered]@{
        lane = $laneName; path = $wtPath; exists = $true; branch = $branch; sha = $sha
        ahead = $ahead; behind = $behind; dirty = $isDirty; dirtyCount = $dirtyEntries.Count
        dirtySample = @($dirtyEntries | Select-Object -First 4)
        pendingCommits = $pendingCommits; changedFileCount = $changedFiles.Count; changedFiles = $changedFiles
        status = $state; mergeResult = 'none'; mergeDetail = ''
    })
}

# 2. Overlap pre-check across all lanes with commits ahead of target branch
$overlaps = New-Object System.Collections.ArrayList
foreach ($k in @($fileOwners.Keys | Sort-Object)) {
    $owners = @($fileOwners[$k].ToArray())
    if ($owners.Count -ge 2) {
        [void]$overlaps.Add([ordered]@{ file = $k; lanes = $owners })
    }
}

$readyLanes = @($laneReports | Where-Object { $_.status -eq 'ready_to_merge' })
$dirtySkipped = @($laneReports | Where-Object { $_.status -eq 'dirty_ahead_skipped' })
$mergedLanes = New-Object System.Collections.ArrayList
$conflictLanes = New-Object System.Collections.ArrayList
$syncedLanes = New-Object System.Collections.ArrayList
$guardrailsObj = $null; $buildObj = $null; $smokeObj = $null
$allOk = $true; $blockedReason = ''

# 3. Live Merge + Verify + Optional Sync (skipped completely in -DryRun)
if (-not $DryRun) {
    $needMerge = ($readyLanes.Count -gt 0)
    if ($needMerge) {
        if ($targetDirty.Count -gt 0) {
            $allOk = $false
            $blockedReason = "Target worktree $TargetWorktree has $($targetDirty.Count) dirty entry(s); refusing to merge."
        } elseif ($targetBranchNow -ne $TargetBranch) {
            if ($CheckoutTargetBranch) {
                $co = Invoke-GitFleet @('-C', $TargetWorktree, 'checkout', $TargetBranch)
                if ($co.ExitCode -ne 0) { $allOk = $false; $blockedReason = "Failed to checkout $TargetBranch in ${TargetWorktree}: $($co.Text)" }
                else { $targetBranchNow = $TargetBranch }
            } else {
                $allOk = $false
                $blockedReason = "Target worktree $TargetWorktree is on '$targetBranchNow' (expected '$TargetBranch'; Gate 3 may be active). Pass -CheckoutTargetBranch when idle."
            }
        }
    }

    if ($allOk -and $needMerge) {
        foreach ($lr in $readyLanes) {
            $mRes = Invoke-GitFleet @('-C', $TargetWorktree, 'merge', '--no-edit', $lr.branch)
            if ($mRes.ExitCode -eq 0) {
                $lr.mergeResult = 'merged'
                $lr.mergeDetail = (Invoke-GitFleet @('-C', $TargetWorktree, 'rev-parse', '--short', 'HEAD')).Text
                [void]$mergedLanes.Add($lr.lane)
            } else {
                $cFiles = @((Invoke-GitFleet @('-C', $TargetWorktree, 'diff', '--name-only', '--diff-filter=U')).Lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
                $null = Invoke-GitFleet @('-C', $TargetWorktree, 'merge', '--abort')
                $lr.mergeResult = 'conflict_aborted'
                $lr.mergeDetail = if ($cFiles.Count -gt 0) { "Conflicts: $($cFiles -join ', ')" } else { $mRes.Text }
                [void]$conflictLanes.Add($lr.lane)
            }
        }
    }

    # 4. Post-merge zero-GPU verification (Guardrails + dotnet build --no-dependencies + Headless Parity Smoke)
    $shouldVerify = ($allOk -and ($mergedLanes.Count -gt 0 -or $AlwaysVerify))
    if ($shouldVerify) {
        $spike = Join-Path $TargetWorktree 'tools\godot-spike'
        $guardScript = Join-Path $PSScriptRoot 'Check-GodotArchitectureGuardrails.ps1'
        if (Test-Path -LiteralPath $guardScript -PathType Leaf) {
            $gRaw = (& $guardScript -ProjectDir $spike | Out-String)
            $gIdx = $gRaw.IndexOf('{')
            $gParsed = if ($gIdx -ge 0) { $gRaw.Substring($gIdx) | ConvertFrom-Json } else { $null }
            $gPass = ($LASTEXITCODE -eq 0 -and $null -ne $gParsed -and [bool]$gParsed.Pass)
            $guardrailsObj = [ordered]@{ pass = $gPass; filesScanned = $(if ($gParsed) { [int]$gParsed.FilesScanned } else { 0 }); oversized = $(if ($gParsed) { @($gParsed.OversizedFiles) } else { @() }) }
            if (-not $gPass) { $allOk = $false }
        }

        $csproj = Join-Path $spike 'ZomberaGodotSpike.csproj'
        $bSw = [System.Diagnostics.Stopwatch]::StartNew()
        $noDeps = $false
        if (Get-Command Get-UpstreamLibsState -ErrorAction SilentlyContinue) {
            $noDeps = [bool](Get-UpstreamLibsState $TargetWorktree).DllsUpToDate
        }
        $bArgs = @('build', $csproj, '-c', 'Debug', '--no-restore', '-m', '-p:BuildInParallel=true', '-p:UseSharedCompilation=true', '-nologo', '-v', 'q')
        if ($noDeps) { $bArgs += '--no-dependencies' }
        $bOut = @(& dotnet @bArgs 2>&1 | ForEach-Object { [string]$_ }); $bExit = [int]$LASTEXITCODE
        if ($bExit -ne 0 -and $noDeps) {
            $noDeps = $false
            $bOut = @(& dotnet build $csproj -c Debug --no-restore -m -p:BuildInParallel=true -p:UseSharedCompilation=true -nologo -v q 2>&1 | ForEach-Object { [string]$_ }); $bExit = [int]$LASTEXITCODE
        }
        if ($bExit -ne 0 -and (($bOut -join "`n") -match 'NETSDK1004|project\.assets\.json|NuGet|restore')) {
            $noDeps = $false
            $bOut = @(& dotnet build $csproj -c Debug -m -p:BuildInParallel=true -p:UseSharedCompilation=true -nologo -v q 2>&1 | ForEach-Object { [string]$_ }); $bExit = [int]$LASTEXITCODE
        }
        $bSw.Stop()
        $buildObj = [ordered]@{ ok = ($bExit -eq 0); noDeps = $noDeps; buildMs = [int]$bSw.ElapsedMilliseconds; tail = @($bOut | Select-Object -Last 6) }
        if ($bExit -ne 0) { $allOk = $false }

        if ($allOk -and -not $SkipSmoke) {
            $smokeScript = Join-Path $PSScriptRoot 'Run-GodotParitySmokeReport.ps1'
            if (Test-Path -LiteralPath $smokeScript -PathType Leaf) {
                $sRaw = (& $smokeScript -Worktree $TargetWorktree -SkipBuild | Out-String)
                $sIdx = $sRaw.IndexOf('{')
                $sParsed = if ($sIdx -ge 0) { $sRaw.Substring($sIdx) | ConvertFrom-Json } else { $null }
                $sOk = ($LASTEXITCODE -eq 0 -and $null -ne $sParsed -and [bool]$sParsed.ok)
                $smokeObj = [ordered]@{
                    ok = $sOk
                    passed = $(if ($sParsed) { [int]$sParsed.passedCount } else { 0 })
                    total = $(if ($sParsed) { [int]$sParsed.totalCount } else { 0 })
                    smokeMs = $(if ($sParsed) { [int]$sParsed.smokeMs } else { 0 })
                }
                if (-not $sOk) { $allOk = $false }
            }
        }
    }

    # 5. Optional -SyncWorktrees: fast-forward every clean idle worktree to new TargetBranch HEAD
    if ($SyncWorktrees -and $allOk) {
        foreach ($lr in $laneReports) {
            if (-not $lr.exists -or $lr.dirty -or $lr.status -eq 'detached_head') { continue }
            $chk = Invoke-GitFleet @('-C', $lr.path, 'rev-list', '--left-right', '--count', "$TargetBranch...HEAD")
            $bCnt = 0; $aCnt = 0
            if ($chk.ExitCode -eq 0 -and $chk.Text -match '^(\d+)\s+(\d+)$') { $bCnt = [int]$Matches[1]; $aCnt = [int]$Matches[2] }
            if ($aCnt -eq 0 -and $bCnt -gt 0) {
                $ff = Invoke-GitFleet @('-C', $lr.path, 'merge', '--ff-only', $TargetBranch)
                if ($ff.ExitCode -eq 0) {
                    $lr.sha = (Invoke-GitFleet @('-C', $lr.path, 'rev-parse', '--short', 'HEAD')).Text
                    $lr.behind = 0; $lr.status = 'synced_ff'
                    [void]$syncedLanes.Add($lr.lane)
                }
            }
        }
    }
}

$targetShaAfter = (Invoke-GitFleet @('-C', $TargetWorktree, 'rev-parse', '--short', $TargetBranch)).Text
$totalSw.Stop()
$summary = [ordered]@{
    schema = 'zombera-godot-fleet-merge/1'
    ok = $allOk
    dryRun = [bool]$DryRun
    syncWorktrees = [bool]$SyncWorktrees
    targetWorktree = $TargetWorktree
    targetBranch = $TargetBranch
    targetBranchCheckedOut = $targetBranchNow
    targetDirtyCount = $targetDirty.Count
    targetShaBefore = $targetShaBefore
    targetShaAfter = $targetShaAfter
    blockedReason = $blockedReason
    lanesScanned = $laneReports.Count
    readyCount = $readyLanes.Count
    readyLanes = @($readyLanes | ForEach-Object { $_.lane })
    mergedCount = $mergedLanes.Count
    mergedLanes = @($mergedLanes.ToArray())
    conflictCount = $conflictLanes.Count
    conflictLanes = @($conflictLanes.ToArray())
    dirtySkippedLanes = @($dirtySkipped | ForEach-Object { $_.lane })
    syncedCount = $syncedLanes.Count
    syncedLanes = @($syncedLanes.ToArray())
    overlapCount = $overlaps.Count
    overlappingFiles = @($overlaps.ToArray())
    guardrails = $guardrailsObj
    build = $buildObj
    smoke = $smokeObj
    elapsedMs = [int]$totalSw.ElapsedMilliseconds
    lanes = @($laneReports.ToArray())
}
$summary | ConvertTo-Json -Depth 6 -Compress
if (-not $allOk) { exit 1 }
