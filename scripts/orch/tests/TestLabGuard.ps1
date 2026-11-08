<#
.SYNOPSIS
    Shared first-line guard for orch test suites.
.DESCRIPTION
    Dot-source this file, then call Assert-OrchLabSuite before any other work.
    A suite may only run when its own folder is under A:\ZomberaTemp\orch-lab*.
    The guard inspects the path only: it never reads or writes a store, an
    environment variable, or any file.
#>

function Test-OrchLabSuitePath {
    [CmdletBinding()]
    [OutputType([bool])]
    param(
        [Parameter(Position = 0)]
        [string] $SuiteRoot = $PSScriptRoot
    )

    if ([string]::IsNullOrWhiteSpace($SuiteRoot)) { return $false }
    try {
        $full = [IO.Path]::GetFullPath($SuiteRoot)
    }
    catch {
        return $false
    }
    return [bool]($full -match '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*(\\|$)')
}

function Assert-OrchLabSuite {
    [CmdletBinding()]
    param(
        [Parameter(Position = 0)]
        [string] $SuiteRoot = $PSScriptRoot
    )

    if (Test-OrchLabSuitePath -SuiteRoot $SuiteRoot) { return }

    $full = $SuiteRoot
    try { $full = [IO.Path]::GetFullPath($SuiteRoot) } catch { }
    [Console]::Error.WriteLine(
        'refused: orch suites run only in a lab (A:\ZomberaTemp\orch-lab*); this checkout is ' + $full)
    exit 9
}

# PID-reuse-safe test tree stop. Delegates to the one helper, which rejects a reused
# root, never descends into a child older than its parent, and protects this process
# together with its real ancestors.
function Stop-OrchTestTree {
    param([int] $RootId, [datetime] $StartedAfter = [datetime]::MinValue)
    if ($RootId -le 0) { return @() }
    if (-not (Test-Path function:Stop-OrchProcessTree)) {
        . (Join-Path (Split-Path $PSScriptRoot -Parent) 'OrchProcessTree.ps1')
    }
    return @(Stop-OrchProcessTree -RootId $RootId -StartedAfter $StartedAfter)
}

# No top-level action: the calling suite must invoke Assert-OrchLabSuite first.
