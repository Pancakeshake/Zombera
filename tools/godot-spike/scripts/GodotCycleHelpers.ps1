<#
.SYNOPSIS
  Reusable helper functions for Run-GodotMarathonCycle.ps1 (EXP-033 modular split).
  Keeps Run-GodotMarathonCycle.ps1 strictly < 500 lines. Windows PowerShell 5.1 compatible.
#>

function Get-UpstreamLibsState([string]$Root) {
    $deps = @(
        @{ dir = 'tools\offline-world\simhost'; dll = 'tools\offline-world\simhost\bin\Debug\netstandard2.1\Zombera.Sim.dll' },
        @{ dir = 'tools\orch-hub\src\ZomberaOrchHub.UnityCore'; dll = 'tools\orch-hub\src\ZomberaOrchHub.UnityCore\bin\Debug\net10.0\ZomberaOrchHub.UnityCore.dll' },
        @{ dir = 'tools\orch-hub\src\ZomberaOrchHub.WorldSim'; dll = 'tools\orch-hub\src\ZomberaOrchHub.WorldSim\bin\Debug\net10.0\ZomberaOrchHub.WorldSim.dll' }
    )
    $allDllsExist = $true
    $sha = [System.Security.Cryptography.IncrementalHash]::CreateHash([System.Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        foreach ($d in $deps) {
            $dllPath = Join-Path $Root $d.dll
            $srcDir = Join-Path $Root $d.dir
            if (-not (Test-Path -LiteralPath $dllPath) -or -not (Test-Path -LiteralPath $srcDir)) { $allDllsExist = $false; continue }
            $files = New-Object System.Collections.Generic.List[string]
            foreach ($f in [System.IO.Directory]::EnumerateFiles($srcDir, '*.cs', [System.IO.SearchOption]::AllDirectories)) {
                if ($f -like '*\obj\*' -or $f -like '*\bin\*') { continue }
                $files.Add($f)
            }
            foreach ($f in [System.IO.Directory]::EnumerateFiles($srcDir, '*.csproj', [System.IO.SearchOption]::TopDirectoryOnly)) { $files.Add($f) }
            $files.Sort([System.StringComparer]::OrdinalIgnoreCase)
            foreach ($f in $files) {
                $nb = [System.Text.Encoding]::UTF8.GetBytes($f.Substring($Root.Length).ToLowerInvariant() + "`n")
                $sha.AppendData($nb)
                $fb = [System.IO.File]::ReadAllBytes($f)
                $sha.AppendData($fb)
            }
        }
        $hashHex = ([System.BitConverter]::ToString($sha.GetHashAndReset()) -replace '-', '').ToLowerInvariant()
        return [pscustomobject]@{ Ready = $allDllsExist; Hash = $hashHex }
    } finally { $sha.Dispose() }
}

function Quote-PsArg([string]$a) {
    if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }
    return $a
}

function Start-AsyncPsJob([string[]]$ScriptArgs) {
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $allArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $ScriptArgs
    $psi.Arguments = (($allArgs | ForEach-Object { Quote-PsArg $_ }) -join ' ')
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8; $psi.StandardErrorEncoding = $utf8
    $p = New-Object System.Diagnostics.Process; $p.StartInfo = $psi
    $jSw = [System.Diagnostics.Stopwatch]::StartNew()
    [void]$p.Start()
    return [pscustomobject]@{
        Proc = $p; Sw = $jSw; ElapsedMs = 0
        OutTask = $p.StandardOutput.ReadToEndAsync()
        ErrTask = $p.StandardError.ReadToEndAsync()
    }
}

function Stop-AsyncPsJob([object]$Job) {
    if ($null -eq $Job) { return }
    try { if ($null -ne $Job.Proc -and -not $Job.Proc.HasExited) { Stop-Process -Id $Job.Proc.Id -Force -ErrorAction SilentlyContinue } } catch {}
    try { if ($null -ne $Job.Proc) { $Job.Proc.Dispose() } } catch {}
}

function Invoke-PostCriticSteps([string]$CritPath, [string]$QaDir, [string]$AnnScript, [string]$IngScript, [bool]$DoIngest, [string]$RunTag) {
    $aMs = 0; $score = $null
    if ((Test-Path -LiteralPath $CritPath) -and (Test-Path -LiteralPath $AnnScript)) {
        $aSw = [System.Diagnostics.Stopwatch]::StartNew()
        & $AnnScript -RoundDir $QaDir | Out-Null
        $aSw.Stop(); $aMs = [int]$aSw.ElapsedMilliseconds
        $score = (Get-Content -LiteralPath $CritPath -Raw | ConvertFrom-Json).overallScore
    }
    if ($DoIngest -and (Test-Path -LiteralPath $CritPath) -and (Test-Path -LiteralPath $IngScript)) {
        $ingestOut = & $IngScript -CritiquePath $CritPath -RoundTag $RunTag
        Write-Host "[AUTO_INGEST] $($ingestOut -join ' ')"
    }
    return [pscustomobject]@{ AnnotateMs = $aMs; Score = $score }
}

function Get-GpuContenders() {
    $watchList = @('stremio-shell', 'stremio', 'obs64', 'ffmpeg', 'blender', 'unity', 'vlc', 'mpv')
    $found = New-Object System.Collections.ArrayList
    $stremio = $false
    foreach ($proc in @(Get-Process -ErrorAction SilentlyContinue)) {
        $pname = if ($null -ne $proc.ProcessName) { $proc.ProcessName.ToLowerInvariant() } else { '' }
        if ($watchList -contains $pname -and -not $found.Contains($proc.ProcessName)) {
            [void]$found.Add($proc.ProcessName)
            if ($pname -like 'stremio*') { $stremio = $true }
        }
    }
    $sorted = if ($found.Count -gt 0) { @($found.ToArray() | Sort-Object) } else { @() }
    return [pscustomobject]@{ Contenders = $sorted; StremioActive = $stremio }
}

function Parse-BootProfileFromLogs([string[]]$LogPaths) {
    foreach ($bpLog in $LogPaths) {
        if ([string]::IsNullOrWhiteSpace($bpLog) -or -not (Test-Path -LiteralPath $bpLog)) { continue }
        $bpLine = [System.IO.File]::ReadLines($bpLog) | Where-Object { $_ -match '\[BOOT_PROFILE\]' } | Select-Object -Last 1
        if ($bpLine) {
            $bp = [ordered]@{}
            foreach ($m in [regex]::Matches($bpLine, '([A-Za-z0-9_]+)=([^\s]+)')) {
                $k = $m.Groups[1].Value; $v = $m.Groups[2].Value; $num = 0L
                $bp[$k] = if ([long]::TryParse($v, [ref]$num)) { $num } else { $v }
            }
            if ($bp.Count -gt 0) { return $bp }
        }
    }
    return $null
}
