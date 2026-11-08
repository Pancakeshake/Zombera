# OrchQualityTests.ps1 - optional orch test health for the quality snapshot.
# Off by default. When enabled, each scripts\orch\tests\Test-*.ps1 runs in its own
# child powershell with a per-file timeout. A test whose source mentions the live
# A:\Zombera path is skipped so the snapshot can never write into the live repo.

function Get-OrchQualityTestScan {
    param([string] $RepoRoot, [string] $StateRoot, [bool] $RunTests = $false, $Budget = $null)
    $result = [pscustomobject]@{
        ran = $false; pass = $null; fail = $null; wallSeconds = $null
        partial = $false; skipped = @()
    }
    if (-not $RunTests) { return $result }
    $result.ran = $true
    $result.pass = 0
    $result.fail = 0
    $result.wallSeconds = 0.0
    $testsDir = Join-Path $RepoRoot 'scripts\orch\tests'
    if (-not [IO.Directory]::Exists($testsDir)) { return $result }

    $skipped = New-Object System.Collections.Generic.List[string]
    $watcher = [Diagnostics.Stopwatch]::StartNew()
    foreach ($path in [IO.Directory]::GetFiles($testsDir, 'Test-*.ps1', [IO.SearchOption]::TopDirectoryOnly)) {
        if (Test-OrchQualityBudgetExhausted $Budget) { $result.partial = $true; break }
        $source = $null
        try { $source = [IO.File]::ReadAllText($path) } catch { $result.partial = $true; continue }
        if ($source -match 'A:\\Zombera') {
            $skipped.Add([IO.Path]::GetFileName($path))
            continue
        }
        $remaining = [int]([math]::Max(1, ([DateTime]$Budget.DeadlineUtc - [DateTime]::UtcNow).TotalSeconds))
        $timeoutSec = [math]::Min(60, $remaining)
        $started = [DateTime]::UtcNow
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = 'powershell'
        $psi.Arguments = '-NoProfile -ExecutionPolicy Bypass -File "' + $path + '"'
        $psi.WorkingDirectory = $RepoRoot
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $proc = New-Object Diagnostics.Process
        $proc.StartInfo = $psi
        $timedOut = $false
        try {
            $null = $proc.Start()
            $outTask = $proc.StandardOutput.ReadToEndAsync()
            $errTask = $proc.StandardError.ReadToEndAsync()
            if (-not $proc.WaitForExit($timeoutSec * 1000)) {
                $timedOut = $true
                try { $proc.Kill() } catch { }
            }
            $null = $outTask.Wait(2000)
            $null = $errTask.Wait(2000)
            $proc.WaitForExit(2000) | Out-Null
            if ($timedOut) { $result.fail++ }
            elseif ($proc.HasExited -and $proc.ExitCode -eq 0) { $result.pass++ }
            else { $result.fail++ }
        } catch {
            $result.fail++
            $result.partial = $true
        } finally {
            $result.wallSeconds += ([DateTime]::UtcNow - $started).TotalSeconds
            try { $proc.Dispose() } catch { }
        }
    }
    $watcher.Stop()
    $result.wallSeconds = [math]::Round($result.wallSeconds, 2)
    $result.skipped = $skipped.ToArray()
    return $result
}
