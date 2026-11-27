# Run-T23aSuites.ps1 - run T23a suites in parallel, one suite-t23a-<name>.txt each.
# Windows PowerShell 5.1 only. No process is stopped by this runner.
[CmdletBinding()]
param(
    [string] $LabRoot = 'A:\ZomberaTemp\orch-lab-t23a',
    [int] $MaxParallel = 8,
    [string[]] $Only = @(),
    [switch] $Force
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$LabRoot = [IO.Path]::GetFullPath($LabRoot).TrimEnd('\')
$tests = Join-Path $LabRoot 'scripts\orch\tests'
$ps = Join-Path $PSHOME 'powershell.exe'
if ($MaxParallel -lt 1) { $MaxParallel = 1 }

$suites = @(Get-ChildItem -LiteralPath $tests -File -Filter 'Test-*.ps1' |
    Where-Object { $_.Name -ne 'Test-UnityGate.ps1' } | Sort-Object Name)
$deferred = @('Test-ClaudeOffLoop.ps1', 'Test-Fleet.ps1', 'Test-FleetLand.ps1', 'Test-Managers.ps1',
    'Test-Ollama.ps1', 'Test-Router.ps1', 'Test-Summary.ps1', 'Test-ThreadsCommon.ps1')
$suites = @($suites | Where-Object { $deferred -notcontains $_.Name })
if (@($Only).Count -gt 0) {
    $wanted = @($Only | ForEach-Object { [string]$_ })
    $suites = @($suites | Where-Object { $wanted -contains $_.BaseName -or $wanted -contains $_.Name })
}
$pending = @()
foreach ($s in $suites) {
    $name = $s.BaseName -replace '^Test-', ''
    $out = Join-Path $LabRoot ('suite-t23a-' + $name + '.txt')
    if (-not $Force -and [IO.File]::Exists($out)) {
        $tail = @(Get-Content -LiteralPath $out -Tail 1 -ErrorAction SilentlyContinue)
        if ($tail.Count -gt 0 -and [string]$tail[0] -match '^EXIT=') { continue }
    }
    $pending += $s
}
Write-Host "suites=$($suites.Count) pending=$($pending.Count) parallel=$MaxParallel"
for ($i = 0; $i -lt $pending.Count; $i += $MaxParallel) {
    $batch = @($pending[$i..([Math]::Min($i + $MaxParallel - 1, $pending.Count - 1))])
    $running = @()
    foreach ($s in $batch) {
        $name = $s.BaseName -replace '^Test-', ''
        $out = Join-Path $LabRoot ('suite-t23a-' + $name + '.txt')
        $err = Join-Path $LabRoot ('suite-t23a-' + $name + '.err.txt')
        foreach ($p in @($out, $err)) { if ([IO.File]::Exists($p)) { [IO.File]::Delete($p) } }
        $proc = Start-Process -FilePath $ps -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $s.FullName) `
            -WorkingDirectory $LabRoot -PassThru -WindowStyle Hidden -RedirectStandardOutput $out -RedirectStandardError $err
        $running += [pscustomobject]@{ Suite = $s; Name = $name; Proc = $proc; Out = $out; Err = $err }
        Write-Host "start $name pid=$($proc.Id)"
    }
    foreach ($r in $running) {
        $null = $r.Proc.WaitForExit()
        try { $r.Proc.Refresh() } catch { }
        $code = -1
        try { if ($r.Proc.HasExited) { $code = [int]$r.Proc.ExitCode } } catch { }
        $errText = ''
        try { if ([IO.File]::Exists($r.Err)) { $errText = [IO.File]::ReadAllText($r.Err, [Text.Encoding]::UTF8) } } catch { }
        if (-not [string]::IsNullOrWhiteSpace($errText)) {
            [IO.File]::AppendAllText($r.Out, "`r`n--- stderr ---`r`n" + $errText, (New-Object Text.UTF8Encoding($false)))
        }
        [IO.File]::AppendAllText($r.Out, ('EXIT=' + $code + "`r`n"), (New-Object Text.UTF8Encoding($false)))
        Write-Host "done $($r.Name) exit=$code"
    }
}
