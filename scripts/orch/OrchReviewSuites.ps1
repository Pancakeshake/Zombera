# OrchReviewSuites.ps1 - the area's named suites, run inside its lab by the fixed verifier.
# Windows PowerShell 5.1 only.

function Get-OrchReviewSuiteList {
    param([string] $Lab, [string] $Root)
    $info = Read-OrchLabInfo $Lab
    $suites = @()
    foreach ($container in @($info)) {
        if ($null -eq $container) { continue }
        foreach ($field in @('suites', 'testSuites', 'tests')) {
            if (Test-OrchProp $container $field) { $suites += @($container.$field | ForEach-Object { [string]$_ }) }
        }
    }
    $files = @((Join-Path $Lab 'orch-suites.json'), (Join-Path $Root 'suites.json'), (Join-Path $Root 'fleet\suites.json'))
    foreach ($file in @($files)) {
        if (-not [IO.File]::Exists($file)) { continue }
        try {
            $raw = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file)) -ErrorAction Stop
            if ($null -eq $raw) { continue }
            $area = ''
            if ($null -ne $info) { $area = [string]$info.area }
            if ($file -match '(?i)orch-suites\.json$') {
                foreach ($field in @('suites', 'testSuites', 'tests')) {
                    if (Test-OrchProp $raw $field) { $suites += @($raw.$field | ForEach-Object { [string]$_ }) }
                }
            } elseif ($null -ne $raw.PSObject.Properties[$area]) {
                $value = $raw.$area
                if ($value -is [array]) { $suites += @($value | ForEach-Object { [string]$_ }) }
                elseif (Test-OrchProp $value 'suites') { $suites += @($value.suites | ForEach-Object { [string]$_ }) }
            }
        } catch { }
    }
    return @($suites | ForEach-Object { ([string]$_) -split '[,;]' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Test-OrchReviewSuites {
    param([string] $Lab, [string] $Root)
    $suites = @(Get-OrchReviewSuiteList $Lab $Root)
    $results = @()
    foreach ($name in @($suites | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })) {
        $full = $name
        if ([IO.Path]::IsPathRooted($full)) { $full = [IO.Path]::GetFullPath($full) }
        else {
            $tries = @(
                (Join-Path $Lab $full),
                (Join-Path $Lab ('scripts\orch\tests\' + $full)),
                (Join-Path $Lab ('tests\' + $full))
            )
            foreach ($t in @($tries)) {
                if ([IO.File]::Exists($t)) { $full = [IO.Path]::GetFullPath($t); break }
            }
            if (-not [IO.Path]::IsPathRooted($full)) { $full = [IO.Path]::GetFullPath((Join-Path $Lab $full)) }
        }
        if (-not (Test-OrchPathWithin $Lab $full) -or -not [IO.File]::Exists($full)) {
            $results += [pscustomobject]@{ suite = $name; ok = $false; exit = -1; detail = 'suite missing outside lab' }
            continue
        }
        $psi = New-Object System.Diagnostics.ProcessStartInfo
        $psi.FileName = Join-Path $PSHOME 'powershell.exe'
        $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $full) | ForEach-Object { ConvertTo-OrchProcessArg ([string]$_) }) -join ' '
        $psi.WorkingDirectory = $Lab
        $psi.UseShellExecute = $false
        $psi.CreateNoWindow = $true
        $psi.RedirectStandardInput = $true
        $psi.RedirectStandardOutput = $true
        $psi.RedirectStandardError = $true
        $p = New-Object System.Diagnostics.Process
        $p.StartInfo = $psi
        $startedAfter = Get-Date
        $null = $p.Start()
        $p.StandardInput.Close()
        $outTask = $p.StandardOutput.ReadToEndAsync()
        $errTask = $p.StandardError.ReadToEndAsync()
        $exited = $p.WaitForExit(180000)
        if (-not $exited) { Stop-OrchManagerProcessTree $p.Id -StartedAfter $startedAfter }
        $out = ''; $err = ''
        try { if ($outTask.Wait(3000)) { $out = $outTask.Result } } catch { }
        try { if ($errTask.Wait(3000)) { $err = $errTask.Result } } catch { }
        $code = -1
        if ($p.HasExited) { $code = [int]$p.ExitCode }
        $detail = $out
        if ([string]::IsNullOrWhiteSpace($detail)) { $detail = $err }
        if ($detail.Length -gt 500) { $detail = $detail.Substring(0, 500) + '...' }
        $results += [pscustomobject]@{ suite = $name; ok = ($exited -and $code -eq 0); exit = $code; detail = $detail }
    }
    return @($results)
}
