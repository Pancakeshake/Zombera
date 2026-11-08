# OrchQualityChurn.ps1 - read-only churn / rework proxy from git log --numstat.
# rework-rate is the share of changed lines in files that a later commit changed
# again within 48 hours. revert-commits counts subjects containing "revert".

if (-not (Get-Command Invoke-OrchQualityGit -ErrorAction SilentlyContinue)) {
    . (Join-Path $PSScriptRoot 'OrchQualityCode.ps1')
}

function Get-OrchQualityReworkLines {
    param($Events, $Budget)
    $reworked = [double]0
    $partial = $false
    foreach ($key in @($Events.Keys)) {
        if (Test-OrchQualityBudgetExhausted $Budget) { $partial = $true; break }
        $list = @($Events[$key] | Sort-Object -Property time)
        for ($i = 0; $i -lt $list.Count - 1; $i++) {
            $gap = ($list[$i + 1].time - $list[$i].time).TotalHours
            if ($gap -ge 0 -and $gap -le 48) { $reworked += $list[$i].lines }
        }
    }
    return [pscustomobject]@{ lines = $reworked; partial = $partial }
}

function Get-OrchQualityChurnScan {
    param([string] $RepoRoot, [string] $BaseRev = '', $Budget = $null)
    $range = 'HEAD'
    if (-not [string]::IsNullOrWhiteSpace($BaseRev)) { $range = $BaseRev + '..HEAD' }
    $text = Invoke-OrchQualityGit $RepoRoot @('-c', 'core.pager=cat', 'log', '--numstat', '--format=@@ORCH@@%H%x1f%cI%x1f%s', $range)
    if ($null -eq $text) {
        return [pscustomobject]@{ partial = $true; reworkRate = $null; revertCommits = $null; commits = 0; changedLines = 0 }
    }

    $partial = $false
    $events = @{}
    $total = [double]0
    $reverts = 0
    $commits = 0
    $currentTime = $null
    foreach ($raw in ($text -split "`n")) {
        if (Test-OrchQualityBudgetExhausted $Budget) { $partial = $true; break }
        $line = $raw.TrimEnd("`r")
        if ($line.StartsWith('@@ORCH@@')) {
            $commits++
            $parts = $line.Substring(8).Split([char]0x1f)
            $currentTime = $null
            if ($parts.Count -ge 3) {
                $stamp = [DateTimeOffset]::MinValue
                if ([DateTimeOffset]::TryParse($parts[1], [ref]$stamp)) { $currentTime = $stamp }
                if ($parts[2] -match '(?i)revert') { $reverts++ }
            }
            continue
        }
        if ($null -eq $currentTime) { continue }
        $match = [regex]::Match($line, '^(\d+|-)\t(\d+|-)\t(.+)$')
        if (-not $match.Success) { continue }
        if ($match.Groups[1].Value -eq '-' -or $match.Groups[2].Value -eq '-') { continue }
        $changed = [int]$match.Groups[1].Value + [int]$match.Groups[2].Value
        if ($changed -le 0) { continue }
        $path = $match.Groups[3].Value
        if (-not $events.ContainsKey($path)) { $events[$path] = New-Object System.Collections.ArrayList }
        [void]$events[$path].Add([pscustomobject]@{ time = $currentTime; lines = $changed })
        $total += $changed
    }

    $rework = Get-OrchQualityReworkLines $events $Budget
    if ($rework.partial) { $partial = $true }
    $rate = $null
    if ($total -gt 0) { $rate = [math]::Round(($rework.lines / $total) * 100.0, 2) }
    return [pscustomobject]@{
        partial = $partial
        reworkRate = $rate
        revertCommits = $reverts
        commits = $commits
        changedLines = [int]$total
        reworkedLines = [int]$rework.lines
    }
}
