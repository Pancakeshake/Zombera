# OrchLabPaths.ps1 - one place to redirect every runtime default away from live.
# Windows PowerShell 5.1 only. Read-only helpers: no directory is created here.

function Get-OrchLiveRepoRoot {
    $override = $env:ORCH_REPO_ROOT
    if (-not [string]::IsNullOrWhiteSpace($override)) {
        try { return [IO.Path]::GetFullPath($override).TrimEnd('\') } catch { return $override.TrimEnd('\') }
    }
    return 'A:\Zombera'
}

function Test-OrchLabTestStatePath {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    try { $full = [IO.Path]::GetFullPath($Path) } catch { return $false }
    return ($full -match '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*\\test-state(\\|$)')
}

function Get-OrchBridgeRootPath {
    param([string] $Root = '')
    $override = $env:ORCH_BRIDGE_ROOT
    if (-not [string]::IsNullOrWhiteSpace($override)) {
        try { return [IO.Path]::GetFullPath($override).TrimEnd('\') } catch { return $override.TrimEnd('\') }
    }
    if (Test-OrchLabTestStatePath $Root) { return (Join-Path $Root 'bridge') }
    return (Join-Path (Get-OrchLiveRepoRoot) 'artifacts\agent-bridge')
}

function Get-OrchWorktreesRootPath {
    $override = $env:ORCH_WORKTREES_ROOT
    if (-not [string]::IsNullOrWhiteSpace($override)) {
        try { return [IO.Path]::GetFullPath($override).TrimEnd('\') } catch { return $override.TrimEnd('\') }
    }
    return (Join-Path (Get-OrchLiveRepoRoot) '.claude\worktrees')
}

function Get-OrchJobsRootPath {
    $override = $env:ORCH_JOBS_ROOT
    if (-not [string]::IsNullOrWhiteSpace($override)) {
        try { return [IO.Path]::GetFullPath($override).TrimEnd('\') } catch { return $override.TrimEnd('\') }
    }
    return (Join-Path (Get-OrchLiveRepoRoot) 'artifacts\jobs')
}

function Get-OrchHandoffRootPath {
    $override = $env:ORCH_HANDOFF_ROOT
    if (-not [string]::IsNullOrWhiteSpace($override)) {
        try { return [IO.Path]::GetFullPath($override).TrimEnd('\') } catch { return $override.TrimEnd('\') }
    }
    return (Join-Path (Get-OrchBridgeRootPath '') 'handoff')
}

function Get-OrchUsageBridgeRootsOverride {
    $value = $env:ORCH_USAGE_BRIDGE_ROOTS
    if ([string]::IsNullOrWhiteSpace($value)) { return @() }
    $list = @()
    foreach ($item in @($value -split ';')) {
        $t = ([string]$item).Trim()
        if ([string]::IsNullOrWhiteSpace($t)) { continue }
        try { $list += [IO.Path]::GetFullPath($t).TrimEnd('\') } catch { $list += $t }
    }
    return @($list)
}

function Get-OrchManagerSeedRoot {
    $override = $env:ORCH_MANAGER_SEED_ROOT
    if (-not [string]::IsNullOrWhiteSpace($override)) {
        try { return [IO.Path]::GetFullPath($override).TrimEnd('\') } catch { return $override.TrimEnd('\') }
    }
    return 'A:\ZomberaTemp\orch-manager-seed'
}
