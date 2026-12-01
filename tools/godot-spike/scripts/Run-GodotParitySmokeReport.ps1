<#
.SYNOPSIS
  100% Headless Zero-GPU Parity Smoke Scoreboard Runner (EXP-046).
  Optionally builds ZomberaGodotSpike.csproj (fast --no-dependencies when Tier-1 DLLs are up-to-date),
  runs Godot 4.7.2 --headless -- --smoke-test, parses every [Subsystem] SelfTest=PASS/FAIL line and
  [SMOKE_OK], and writes structured JSON to artifacts/godot-factory/parity-smoke-report.json.
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [string]$Worktree = 'A:\ZomberaTemp\wt-godot-g9',
    [string]$OutPath = 'A:\Zombera\artifacts\godot-factory\parity-smoke-report.json',
    [switch]$SkipBuild,
    [int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
$totalSw = [System.Diagnostics.Stopwatch]::StartNew()
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$spike = if (Test-Path -LiteralPath (Join-Path $Worktree 'tools\godot-spike')) { Join-Path $Worktree 'tools\godot-spike' } else { $Worktree }
$csproj = Join-Path $spike 'ZomberaGodotSpike.csproj'
if (-not (Test-Path -LiteralPath $csproj -PathType Leaf)) { throw "ZomberaGodotSpike.csproj not found: $csproj" }

$godot = Join-Path $env:LOCALAPPDATA 'Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
if (-not (Test-Path -LiteralPath $godot -PathType Leaf)) { throw "Godot console exe not found: $godot" }

$helpersPath = Join-Path $PSScriptRoot 'GodotCycleHelpers.ps1'
if (Test-Path -LiteralPath $helpersPath -PathType Leaf) { . $helpersPath }

$branch = ([string](& git -C $Worktree rev-parse --abbrev-ref HEAD 2>$null | Select-Object -First 1)).Trim()
$commitSha = ([string](& git -C $Worktree rev-parse --short HEAD 2>$null | Select-Object -First 1)).Trim()

$buildMs = 0; $noDepsBuild = $false
if (-not $SkipBuild) {
    $bSw = [System.Diagnostics.Stopwatch]::StartNew()
    if (Get-Command Get-UpstreamLibsState -ErrorAction SilentlyContinue) {
        $noDepsBuild = [bool](Get-UpstreamLibsState $Worktree).DllsUpToDate
    }
    $bArgs = @('build', $csproj, '-c', 'Debug', '--no-restore', '-m', '-p:BuildInParallel=true', '-p:UseSharedCompilation=true', '--verbosity', 'minimal')
    if ($noDepsBuild) { $bArgs += '--no-dependencies' }
    $bOut = & dotnet @bArgs 2>&1; $bExit = $LASTEXITCODE
    if ($bExit -ne 0 -and $noDepsBuild) {
        $noDepsBuild = $false
        $bOut = & dotnet build $csproj -c Debug --no-restore -m -p:BuildInParallel=true -p:UseSharedCompilation=true --verbosity minimal 2>&1
        $bExit = $LASTEXITCODE
    }
    if ($bExit -ne 0 -and (($bOut -join "`n") -match 'NETSDK1004|project\.assets\.json|NuGet|restore')) {
        $noDepsBuild = $false
        $bOut = & dotnet build $csproj -c Debug -m -p:BuildInParallel=true -p:UseSharedCompilation=true --verbosity minimal 2>&1
        $bExit = $LASTEXITCODE
    }
    $bSw.Stop(); $buildMs = [int]$bSw.ElapsedMilliseconds
    if ($bExit -ne 0) { throw "dotnet build failed (exit=$bExit): $(($bOut | Select-Object -Last 10) -join ' | ')" }
}

$smokeSw = [System.Diagnostics.Stopwatch]::StartNew()
$psi = New-Object System.Diagnostics.ProcessStartInfo
$psi.FileName = $godot
$psi.Arguments = "--headless --path `"$spike`" -- --smoke-test --bridge-port 0"
$psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
$psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
$psi.StandardOutputEncoding = $utf8NoBom; $psi.StandardErrorEncoding = $utf8NoBom
$proc = New-Object System.Diagnostics.Process; $proc.StartInfo = $psi
[void]$proc.Start()
$outTask = $proc.StandardOutput.ReadToEndAsync()
$errTask = $proc.StandardError.ReadToEndAsync()
$timedOut = -not $proc.WaitForExit($TimeoutSeconds * 1000)
if ($timedOut) {
    try { $proc.Kill() } catch {}
    try { [void]$proc.WaitForExit(2000) } catch {}
}
$smokeSw.Stop(); $smokeMs = [int]$smokeSw.ElapsedMilliseconds
$exitCode = if ($timedOut) { 124 } else { [int]$proc.ExitCode }
$stdoutTxt = ''; $stderrTxt = ''
try { $stdoutTxt = $outTask.GetAwaiter().GetResult() } catch {}
try { $stderrTxt = $errTask.GetAwaiter().GetResult() } catch {}
try { $proc.Dispose() } catch {}
$stderrBytes = $utf8NoBom.GetByteCount($stderrTxt)

$subsystems = New-Object System.Collections.ArrayList
$passedCount = 0; $failedCount = 0; $smokeOkLine = ''
$rxSelf = [regex]'^\[([A-Za-z0-9_]+)\]\s+SelfTest=(PASS|FAIL)\s*(.*)$'
foreach ($rawLine in ($stdoutTxt -split "`r?`n")) {
    $line = $rawLine.Trim()
    if ($line -eq '') { continue }
    $m = $rxSelf.Match($line)
    if ($m.Success) {
        $st = $m.Groups[2].Value
        if ($st -eq 'PASS') { $passedCount++ } else { $failedCount++ }
        [void]$subsystems.Add([ordered]@{ name = $m.Groups[1].Value; status = $st; summary = $m.Groups[3].Value.Trim() })
    } elseif ($line.StartsWith('[SMOKE_OK]')) {
        $smokeOkLine = $line
    }
}

$totalSw.Stop()
$ok = ($exitCode -eq 0 -and -not $timedOut -and $failedCount -eq 0 -and $smokeOkLine -ne '')
$report = [ordered]@{
    schema = 'zombera-godot-parity-smoke-report/1'
    generatedUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    worktree = $Worktree; branch = $branch; commitSha = $commitSha
    ok = $ok; exitCode = $exitCode; timedOut = $timedOut; stderrBytes = $stderrBytes
    skipBuild = [bool]$SkipBuild; noDepsBuild = $noDepsBuild
    buildMs = $buildMs; smokeMs = $smokeMs; elapsedMs = [int]$totalSw.ElapsedMilliseconds
    passedCount = $passedCount; failedCount = $failedCount; smokeOkLine = $smokeOkLine
    subsystems = @($subsystems.ToArray())
}

$outParent = Split-Path -Parent $OutPath
if ($outParent -and -not (Test-Path -LiteralPath $outParent)) { New-Item -ItemType Directory -Force -Path $outParent | Out-Null }
$tmpOut = "$OutPath.tmp"
[System.IO.File]::WriteAllText($tmpOut, ($report | ConvertTo-Json -Depth 6), $utf8NoBom)
Move-Item -LiteralPath $tmpOut -Destination $OutPath -Force

[ordered]@{
    ok = $ok; outPath = $OutPath; worktree = $Worktree; commitSha = $commitSha
    exitCode = $exitCode; stderrBytes = $stderrBytes; buildMs = $buildMs; noDepsBuild = $noDepsBuild
    smokeMs = $smokeMs; elapsedMs = [int]$totalSw.ElapsedMilliseconds
    passedCount = $passedCount; failedCount = $failedCount; smokeOkLine = $smokeOkLine
} | ConvertTo-Json -Compress
if (-not $ok) { exit $(if ($exitCode -ne 0) { $exitCode } else { 1 }) }
