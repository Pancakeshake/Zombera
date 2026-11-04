<#
  Cheap preflight checks for Run-LiveGate.ps1. Dot-sourced with the other gate scripts.
#>

function Invoke-ApplyChecks {
    param([string[]]$DiffPaths, [string]$LiveRoot, [string]$OutRoot)

    $applyOk = $true
    for ($i = 0; $i -lt $DiffPaths.Count; $i++) {
        $diffPath = $DiffPaths[$i]
        $name = Split-Path -Leaf $diffPath
        $log = Join-Path $OutRoot ('apply-check-' + ($name -replace '\.diff$', '') + '.log')
        try {
            $check = Invoke-Capture 'git' @('-C', $LiveRoot, 'apply', '--check', '--', $diffPath) $log "git apply --check $diffPath"
            $ok = ($check.ExitCode -eq 0)
            Add-CheckResult "apply-check $name" $ok ("exit={0}" -f $check.ExitCode)
            if (-not $ok) { $applyOk = $false }
        } catch {
            Write-TextFile $log ("# apply-check exception`n" + $_.Exception.Message + "`n")
            Add-CheckResult "apply-check $name" $false $_.Exception.Message
            $applyOk = $false
        }
    }

    $allLog = Join-Path $OutRoot 'apply-check-all.log'
    try {
        $allArgs = @('-C', $LiveRoot, 'apply', '--check', '--') + @($DiffPaths)
        $all = Invoke-Capture 'git' $allArgs $allLog ('git apply --check ' + (@($DiffPaths | ForEach-Object { Split-Path -Leaf $_ }) -join ' '))
        Add-CheckResult 'apply-check all' ($all.ExitCode -eq 0) ("exit={0} diffs={1}" -f $all.ExitCode, $DiffPaths.Count)
        if ($all.ExitCode -ne 0) { $applyOk = $false }
    } catch {
        Write-TextFile $allLog ("# apply-check all exception`n" + $_.Exception.Message + "`n")
        Add-CheckResult 'apply-check all' $false $_.Exception.Message
        $applyOk = $false
    }
    return $applyOk
}
