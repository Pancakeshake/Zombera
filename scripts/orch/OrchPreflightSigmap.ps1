if (-not (Test-Path function:Get-OrchLiveRepoRoot) -and (Test-Path (Join-Path $PSScriptRoot 'OrchLabPaths.ps1'))) { . (Join-Path $PSScriptRoot 'OrchLabPaths.ps1') }
# OrchPreflightSigmap.ps1 - three advisory SIGMAP INFO lines for `orch preflight`.
# These lines never FAIL and never become a blocking WARN: the index is a hint, not
# a gate. Test overrides are honoured only below the lab test-state.
. (Join-Path $PSScriptRoot '..\agents\SigmapContext.ps1')

function Add-OrchPreflightSigmapIndexCheck {
    param($Checks, [string] $Repo)
    try {
        $index = Get-SigmapTestOverride 'ORCH_TEST_SIGMAP_INDEX'
        if (-not $index) { $index = Join-Path $Repo '.sigmap\context.md' }
        if (-not [IO.File]::Exists($index)) {
            Add-OrchPreflightCheck $Checks 'sigmap-index-age' 'INFO' "missing ($index)"
            return
        }
        if ($null -eq (Get-Command git -ErrorAction SilentlyContinue)) {
            Add-OrchPreflightCheck $Checks 'sigmap-index-age' 'INFO' 'unknown (git not found)'
            return
        }
        # The last commit that touched any .cs file is the rebuild point.
        $out = @(& git -C $Repo log -1 --format=%ct -- '*.cs' 2>$null)
        $code = [int]$LASTEXITCODE
        if ($code -ne 0 -or @($out).Count -eq 0) {
            Add-OrchPreflightCheck $Checks 'sigmap-index-age' 'INFO' 'unknown (no .cs commit)'
            return
        }
        $epoch = 0L
        if (-not [long]::TryParse(([string]$out[0]).Trim(), [ref]$epoch)) {
            Add-OrchPreflightCheck $Checks 'sigmap-index-age' 'INFO' 'unknown (bad commit time)'
            return
        }
        $commit = [datetimeoffset]::FromUnixTimeSeconds($epoch).UtcDateTime
        $indexTime = [datetime]::SpecifyKind([IO.File]::GetLastWriteTimeUtc($index), [DateTimeKind]::Utc)
        if ($indexTime -lt $commit) {
            $hours = ($commit - $indexTime).TotalHours
            $text = $hours.ToString('0.#', [Globalization.CultureInfo]::InvariantCulture)
            Add-OrchPreflightCheck $Checks 'sigmap-index-age' 'INFO' "stale by ${text}h"
        } else {
            Add-OrchPreflightCheck $Checks 'sigmap-index-age' 'INFO' 'fresh'
        }
    } catch {
        Add-OrchPreflightCheck $Checks 'sigmap-index-age' 'INFO' "unavailable ($($_.Exception.Message))"
    }
}

function Add-OrchPreflightSigmapPatchCheck {
    param($Checks)
    try {
        $extractor = Get-SigmapTestOverride 'ORCH_TEST_SIGMAP_EXTRACTOR'
        if (-not $extractor) { $extractor = Join-Path $env:APPDATA 'npm\node_modules\sigmap\src\extractors\csharp.js' }
        if (-not [IO.File]::Exists($extractor)) {
            Add-OrchPreflightCheck $Checks 'sigmap-partial-patch' 'INFO' 'MISSING (reapply, see AGENTS.md section 6)'
            return
        }
        # `npm i -g sigmap` silently reverts this local patch and coverage falls
        # from 95% to 65% (AGENTS.md section 6), so its presence is reported.
        $needle = '(?:(?:abstract|sealed|static|partial)\s+)*'
        $text = [IO.File]::ReadAllText($extractor, [Text.Encoding]::UTF8)
        if ($text.Contains($needle)) {
            Add-OrchPreflightCheck $Checks 'sigmap-partial-patch' 'INFO' 'present'
        } else {
            Add-OrchPreflightCheck $Checks 'sigmap-partial-patch' 'INFO' 'MISSING (reapply, see AGENTS.md section 6)'
        }
    } catch {
        Add-OrchPreflightCheck $Checks 'sigmap-partial-patch' 'INFO' 'MISSING (reapply, see AGENTS.md section 6)'
    }
}

function Add-OrchPreflightSigmapHealthCheck {
    param($Checks, [string] $Repo)
    try {
        $health = Get-SigmapHealth -Repo $Repo -TimeoutSec 20
        if ($health.ok) {
            Add-OrchPreflightCheck $Checks 'sigmap-health' 'INFO' "score=$($health.score)"
        } else {
            Add-OrchPreflightCheck $Checks 'sigmap-health' 'INFO' 'health unavailable'
        }
    } catch {
        Add-OrchPreflightCheck $Checks 'sigmap-health' 'INFO' 'health unavailable'
    }
}

function Add-OrchPreflightSigmapChecks {
    param($Checks, [string] $Repo)
    if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = Get-OrchLiveRepoRoot }
    Add-OrchPreflightSigmapIndexCheck $Checks $Repo
    Add-OrchPreflightSigmapPatchCheck $Checks
    Add-OrchPreflightSigmapHealthCheck $Checks $Repo
}
