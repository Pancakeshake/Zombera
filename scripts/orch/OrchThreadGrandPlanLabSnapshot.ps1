# GrandPlan's bounded, immutable-per-turn source packet for its managed work lab.
# Copies only orchestrator guidance and PowerShell source; never Unity/game assets.

function Get-OrchGrandPlanSourceRepoRoot {
    param([string] $Root)
    if (Test-OrchUnderTestState $Root) {
        return [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..')).TrimEnd('\')
    }
    $configured = if ([string]::IsNullOrWhiteSpace($env:ORCH_REPO_ROOT)) { 'A:\Zombera' } else { [IO.Path]::GetFullPath($env:ORCH_REPO_ROOT).TrimEnd('\') }
    if (-not [string]::Equals($configured, 'A:\Zombera', [StringComparison]::OrdinalIgnoreCase)) {
        throw 'GrandPlan source root must be the configured project root A:\Zombera'
    }
    return $configured
}

function Assert-OrchGrandPlanSnapshotPath {
    param([string] $Path, [string] $Label)
    $full = [IO.Path]::GetFullPath($Path)
    $cursor = $full
    while (-not [string]::IsNullOrWhiteSpace($cursor)) {
        if ([IO.Directory]::Exists($cursor) -or [IO.File]::Exists($cursor)) {
            $item = Get-Item -LiteralPath $cursor -Force -ErrorAction Stop
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw ($Label + ' traverses a reparse point: ' + $cursor) }
        }
        $parent = [IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) { break }
        if ([string]::Equals($parent.FullName, $cursor, [StringComparison]::OrdinalIgnoreCase)) { break }
        $cursor = $parent.FullName
    }
    return $full.TrimEnd('\')
}

function Add-OrchGrandPlanSnapshotFile {
    param([string] $SourceRoot, [string] $SnapshotRoot, [string] $RelativePath, [Collections.Generic.List[string]] $MapLines)
    $source = Join-Path $SourceRoot $RelativePath
    $null = Assert-OrchGrandPlanSnapshotPath $source 'GrandPlan source file'
    if (-not [IO.File]::Exists($source)) { throw ('GrandPlan source packet missing required file: ' + $source) }
    $destination = Join-Path $SnapshotRoot $RelativePath
    $null = Assert-OrchGrandPlanSnapshotPath $destination 'GrandPlan snapshot destination'
    $parent = [IO.Path]::GetDirectoryName($destination)
    if (-not [IO.Directory]::Exists($parent)) { $null = [IO.Directory]::CreateDirectory($parent) }
    [IO.File]::Copy($source, $destination, $false)
    $MapLines.Add(($source + ' -> ' + $destination))
}

function New-OrchGrandPlanSourceSnapshot {
    param([string] $Root, [string] $Lab, [string] $IndexPath)
    $lab = [IO.Path]::GetFullPath($Lab).TrimEnd('\')
    if (Test-OrchUnderTestState $Root) {
        $expectedLab = [IO.Path]::GetFullPath((Join-Path $Root 'threads-labs\grandplan')).TrimEnd('\')
    } else { $expectedLab = 'A:\ZomberaTemp\threads\grandplan' }
    if (-not [string]::Equals($lab, $expectedLab, [StringComparison]::OrdinalIgnoreCase)) { throw 'GrandPlan work lab is outside its configured root' }
    $null = Assert-OrchGrandPlanSnapshotPath $lab 'GrandPlan work lab'
    $repoRoot = Assert-OrchGrandPlanSnapshotPath (Get-OrchGrandPlanSourceRepoRoot $Root) 'GrandPlan source root'
    if (-not [IO.Directory]::Exists($repoRoot)) { throw ('GrandPlan source repository is unavailable: ' + $repoRoot) }
    if (-not [IO.Directory]::Exists($lab)) { $null = [IO.Directory]::CreateDirectory($lab) }
    $snapshots = Join-Path $Lab 'source-snapshots'
    $null = Assert-OrchGrandPlanSnapshotPath $snapshots 'GrandPlan snapshot directory'
    if (-not [IO.Directory]::Exists($snapshots)) { $null = [IO.Directory]::CreateDirectory($snapshots) }
    $snapshot = Join-Path $snapshots ([guid]::NewGuid().ToString('N'))
    $null = Assert-OrchGrandPlanSnapshotPath $snapshot 'GrandPlan per-turn snapshot'
    $null = [IO.Directory]::CreateDirectory($snapshot)
    $mapLines = New-Object 'Collections.Generic.List[string]'
    $copied = New-Object 'Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    $orchDir = Join-Path $repoRoot 'scripts\orch'
    if (-not [IO.Directory]::Exists($orchDir)) { throw ('GrandPlan orchestrator source is unavailable: ' + $orchDir) }
    foreach ($file in @(Get-ChildItem -LiteralPath $orchDir -File -Filter '*.ps1' | Sort-Object Name)) {
        $relative = 'scripts\orch\' + $file.Name
        Add-OrchGrandPlanSnapshotFile $repoRoot $snapshot $relative $mapLines
        $null = $copied.Add($relative)
    }
    foreach ($file in @(Get-ChildItem -LiteralPath (Join-Path $repoRoot 'scripts\agents') -File -Filter '*.ps1' | Sort-Object Name)) {
        $relative = 'scripts\agents\' + $file.Name
        if ($copied.Add($relative)) { Add-OrchGrandPlanSnapshotFile $repoRoot $snapshot $relative $mapLines }
    }
    foreach ($relative in @(
        'AGENTS.md',
        'scripts\orch\handoff\RULES.md',
        'scripts\orch\ORCHESTRATOR-RULES.md',
        'prompts\ponytail.md'
    )) {
        if ($copied.Add($relative)) { Add-OrchGrandPlanSnapshotFile $repoRoot $snapshot $relative $mapLines }
    }
    foreach ($relative in @('docs\agent-bridge.md', 'docs\orchestration-cli-plan.md', 'docs\orch-switch-on.md', 'docs\orch-area-handoff.md')) {
        if ([IO.File]::Exists((Join-Path $repoRoot $relative))) {
            Add-OrchGrandPlanSnapshotFile $repoRoot $snapshot $relative $mapLines
        } else { $mapLines.Add((Join-Path $repoRoot $relative) + ' -> (optional guide not present)') }
    }
    $expectedIndex = [IO.Path]::GetFullPath((Join-Path $Root 'handoff\INDEX.md'))
    if (-not [string]::Equals([IO.Path]::GetFullPath($IndexPath), $expectedIndex, [StringComparison]::OrdinalIgnoreCase)) {
        throw 'GrandPlan handoff index path is outside STATE_ROOT'
    }
    $indexSource = Assert-OrchGrandPlanSnapshotPath $expectedIndex 'GrandPlan handoff source'
    $indexAvailable = [IO.File]::Exists($indexSource)
    $snapshotIndex = Join-Path $snapshot 'handoff\INDEX.md'
    if ($indexAvailable) {
        $null = Assert-OrchGrandPlanSnapshotPath $snapshotIndex 'GrandPlan handoff snapshot destination'
        $null = [IO.Directory]::CreateDirectory((Join-Path $snapshot 'handoff'))
        [IO.File]::Copy($indexSource, $snapshotIndex, $false)
        $mapLines.Add(($indexSource + ' -> ' + $snapshotIndex))
    } else {
        $mapLines.Add(($indexSource + ' -> (not present at task creation)'))
    }
    $mapPath = Join-Path $snapshot 'SOURCE-MAP.md'
    $mapText = @(
        '# GrandPlan source snapshot',
        ('CODE_REPO_ROOT: ' + $repoRoot),
        ('STATE_ROOT: ' + $Root),
        ('WORK_LAB: ' + $Lab),
        'The snapshot is a per-turn read-only context packet. Source files are copied from these absolute paths:',
        ''
    ) + @($mapLines)
    [IO.File]::WriteAllText($mapPath, (($mapText -join "`r`n") + "`r`n"), (New-Object Text.UTF8Encoding($false)))
    return [pscustomobject]@{
        repoRoot=$repoRoot; root=$snapshot; mapPath=$mapPath
        rulesPath=(Join-Path $snapshot 'scripts\orch\ORCHESTRATOR-RULES.md')
        carrierPath=(Join-Path $snapshot 'scripts\agents\Invoke-Codex.ps1')
        indexPath=$snapshotIndex; indexAvailable=$indexAvailable
    }
}
