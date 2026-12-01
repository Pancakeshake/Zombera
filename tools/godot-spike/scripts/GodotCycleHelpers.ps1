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
    $allUpToDate = $true
    $sha = [System.Security.Cryptography.IncrementalHash]::CreateHash([System.Security.Cryptography.HashAlgorithmName]::SHA256)
    try {
        foreach ($d in $deps) {
            $dllPath = Join-Path $Root $d.dll
            $srcDir = Join-Path $Root $d.dir
            if (-not (Test-Path -LiteralPath $dllPath) -or -not (Test-Path -LiteralPath $srcDir)) { $allDllsExist = $false; $allUpToDate = $false; continue }
            $dllUtc = [System.IO.File]::GetLastWriteTimeUtc($dllPath)
            $files = New-Object System.Collections.Generic.List[string]
            foreach ($f in [System.IO.Directory]::EnumerateFiles($srcDir, '*.cs', [System.IO.SearchOption]::AllDirectories)) {
                if ($f -like '*\obj\*' -or $f -like '*\bin\*') { continue }
                $files.Add($f)
            }
            foreach ($f in [System.IO.Directory]::EnumerateFiles($srcDir, '*.csproj', [System.IO.SearchOption]::TopDirectoryOnly)) { $files.Add($f) }
            $files.Sort([System.StringComparer]::OrdinalIgnoreCase)
            foreach ($f in $files) {
                if ([System.IO.File]::GetLastWriteTimeUtc($f) -gt $dllUtc) { $allUpToDate = $false }
                $nb = [System.Text.Encoding]::UTF8.GetBytes($f.Substring($Root.Length).ToLowerInvariant() + "`n")
                $sha.AppendData($nb)
                $fb = [System.IO.File]::ReadAllBytes($f)
                $sha.AppendData($fb)
            }
        }
        $hashHex = ([System.BitConverter]::ToString($sha.GetHashAndReset()) -replace '-', '').ToLowerInvariant()
        return [pscustomobject]@{ Ready = $allDllsExist; DllsUpToDate = ($allDllsExist -and $allUpToDate); Hash = $hashHex }
    } finally { $sha.Dispose() }
}

function Resolve-PrevGateRoundDir([string]$RoundDir, [string]$ExplicitPrevDir) {
    if (-not [string]::IsNullOrWhiteSpace($ExplicitPrevDir) -and (Test-Path -LiteralPath (Join-Path $ExplicitPrevDir 'critique.json'))) { return $ExplicitPrevDir }
    if ([string]::IsNullOrWhiteSpace($RoundDir)) { return '' }
    $leaf = Split-Path -Leaf $RoundDir; $parent = Split-Path -Parent $RoundDir
    if ([string]::IsNullOrWhiteSpace($parent) -or -not (Test-Path -LiteralPath $parent)) { return '' }
    $curN = if ($leaf -match '(\d+)$') { [int]$Matches[1] } else { [int]::MaxValue }
    $cand = @(Get-ChildItem -LiteralPath $parent -Directory -Filter 'gate-3-r*' -ErrorAction SilentlyContinue |
        ForEach-Object {
            if (Test-Path -LiteralPath (Join-Path $_.FullName 'critique.json') -PathType Leaf) {
                $n = if ($_.Name -match '(\d+)$') { [int]$Matches[1] } else { 0 }
                [pscustomobject]@{ N = $n; Name = $_.Name; Path = $_.FullName }
            }
        } | Where-Object { $_.Name -ne $leaf -and $_.N -lt $curN } | Sort-Object N -Descending | Select-Object -First 1)
    if ($cand.Count -gt 0) { return $cand[0].Path }
    return ''
}

# EXP-055: Idempotently wire optional -PrevRoundDir delta-anchoring into Track A's serial Run-CodexGodotCritic.ps1
# so even worst-case serial fallback preserves R(N-1) score/defect anchoring (PrevRoundDirForwarded=True).
function Ensure-SerialCriticDeltaAnchor([string]$SerialCriticPath) {
    if ([string]::IsNullOrWhiteSpace($SerialCriticPath) -or -not (Test-Path -LiteralPath $SerialCriticPath -PathType Leaf)) { return $false }
    $raw = [System.IO.File]::ReadAllText($SerialCriticPath)
    if ($raw -match '\[string\]\$PrevRoundDir\b') { return $true }
    $norm = $raw.Replace("`r`n", "`n")
    $paramAnchor = if ($norm -match '\[string\]\$RoundDir\s*=\s*''''') { '(\[string\]\$RoundDir\s*=\s*'''')' }
        elseif ($norm -match '\[int\]\$Gate\s*=\s*\d+') { '(\[int\]\$Gate\s*=\s*\d+)' } else { '' }
    if ($paramAnchor -eq '' -or -not $norm.Contains('$prompt = @"')) { return $false }
    $norm = [regex]::Replace($norm, $paramAnchor, "`$1,`n    [string]`$`$PrevRoundDir = ''", 1)
    $deltaLoader = @'
$deltaBlock = ''; $deltaRule = ''
$prevDirEff = ''
if (-not [string]::IsNullOrWhiteSpace($PrevRoundDir) -and (Test-Path -LiteralPath (Join-Path $PrevRoundDir 'critique.json'))) {
    $prevDirEff = $PrevRoundDir
} else {
    $curLeaf = Split-Path -Leaf $roundDir; $curParent = Split-Path -Parent $roundDir
    $mPrev = [regex]::Match($curLeaf, '^(gate-3-r)(\d+)$')
    if ($mPrev.Success -and $curParent) {
        for ($pn = ([int]$mPrev.Groups[2].Value) - 1; $pn -ge 1; $pn--) {
            $cand = Join-Path $curParent ("$($mPrev.Groups[1].Value)$pn")
            if (Test-Path -LiteralPath (Join-Path $cand 'critique.json')) { $prevDirEff = $cand; break }
        }
    }
}
if ($prevDirEff -ne '') {
    try {
        $prevTag = Split-Path -Leaf $prevDirEff
        $pc = Get-Content -LiteralPath (Join-Path $prevDirEff 'critique.json') -Raw | ConvertFrom-Json
        $pDefs = @{}
        foreach ($df in @($pc.defects)) {
            if ($null -eq $df -or [string]::IsNullOrWhiteSpace($df.image)) { continue }
            $k = [string]$df.image
            if (-not $pDefs.ContainsKey($k)) { $pDefs[$k] = New-Object System.Collections.ArrayList }
            [void]$pDefs[$k].Add("[$(([string]$df.severity).ToUpperInvariant())] $($df.title)")
        }
        $dLines = New-Object System.Collections.ArrayList
        foreach ($ss in @($pc.shotScores)) {
            if ($null -eq $ss -or [string]::IsNullOrWhiteSpace($ss.image)) { continue }
            $k = [string]$ss.image
            $dt = if ($pDefs.ContainsKey($k)) { ($pDefs[$k].ToArray() -join '; ') } else { 'none listed' }
            [void]$dLines.Add("- ${k}: prevScore=$($ss.score)/100 | prior defects: $dt")
        }
        if ($dLines.Count -gt 0) {
            $deltaBlock = "`n## Prior Round Baseline ($prevTag)`n" + ($dLines -join "`n") + "`n"
            $deltaRule = "`n6. DELTA ANCHOR: Compare each shot directly against its prior round baseline above; keep score stable (within +/-2 pts) unless a listed defect visibly improved, was fixed, or visibly regressed, and mention prior defect status in your shot verdict."
        }
    } catch {}
}

$prompt = @"
'@.Replace("`r`n", "`n").TrimEnd("`n")
    $norm = $norm.Replace('$prompt = @"', $deltaLoader)
    $norm = $norm.Replace('overallScore >= $passScore.', 'overallScore >= $passScore.$deltaRule')
    $norm = $norm.Replace("`$manifest`n", "`$manifest`$deltaBlock`n")
    [System.IO.File]::WriteAllText($SerialCriticPath, $norm.Replace("`n", "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
    try { return (Get-Command -Name $SerialCriticPath).Parameters.ContainsKey('PrevRoundDir') } catch { return $false }
}

function Invoke-CriticFallback([string]$ParallelCritic, [string]$SerialCritic, [string]$QaOut, [int]$Gate, [string]$PrevRoundDir, [string]$CritiquePath) {
    $fbSw = [System.Diagnostics.Stopwatch]::StartNew()
    if (Test-Path -LiteralPath $ParallelCritic) {
        try {
            $pArgs = @{ RoundDir = $QaOut; Gate = $Gate; Workers = 2; TimeoutSeconds = 300; WorkerTimeoutSeconds = 120; MaxWorkerRetries = 1; LaunchStaggerMs = 1500 }
            if (-not [string]::IsNullOrWhiteSpace($PrevRoundDir)) { $pArgs.PrevRoundDir = $PrevRoundDir }
            Write-Host "[CRITIC_FALLBACK] Retrying delta-anchored synchronous batch critic (2w, timeout=300s, PrevRoundDir='$PrevRoundDir')..."
            & $ParallelCritic @pArgs | Out-Null
            if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $CritiquePath)) { $fbSw.Stop(); return [int]$fbSw.ElapsedMilliseconds }
        } catch { Write-Host "[CRITIC_FALLBACK_WARN] Sync 2w batch retry failed: $($_.Exception.Message)" }
    }
    if (Test-Path -LiteralPath $SerialCritic) {
        $null = Ensure-SerialCriticDeltaAnchor $SerialCritic
        $sArgs = @{ RoundDir = $QaOut; Gate = $Gate }
        if (-not [string]::IsNullOrWhiteSpace($PrevRoundDir)) {
            try {
                if ((Get-Command -Name $SerialCritic).Parameters.ContainsKey('PrevRoundDir')) { $sArgs.PrevRoundDir = $PrevRoundDir }
            } catch {}
        }
        Write-Host "[CRITIC_FALLBACK] Falling back to serial critic (PrevRoundDirForwarded=$($sArgs.ContainsKey('PrevRoundDir')))..."
        & $SerialCritic @sArgs | Out-Null
    }
    $fbSw.Stop()
    return [int]$fbSw.ElapsedMilliseconds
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

function Stop-ProcessTree([int]$RootId) {
    if ($RootId -le 0) { return }
    try {
        $children = @(Get-CimInstance Win32_Process -Filter "ParentProcessId = $RootId" -Property ProcessId -ErrorAction SilentlyContinue)
        foreach ($c in $children) {
            $cid = [int]$c.ProcessId
            if ($cid -gt 0 -and $cid -ne $RootId) { Stop-ProcessTree $cid }
        }
    } catch {}
    try { Stop-Process -Id $RootId -Force -ErrorAction SilentlyContinue } catch {}
}

function Stop-AsyncPsJob([object]$Job) {
    if ($null -eq $Job) { return }
    try { if ($null -ne $Job.Proc -and -not $Job.Proc.HasExited) { Stop-ProcessTree ([int]$Job.Proc.Id) } } catch {}
    try { if ($null -ne $Job.Proc) { $Job.Proc.Dispose() } } catch {}
}

function Read-SharedLogText([string]$Path) {
    if ([string]::IsNullOrWhiteSpace($Path) -or -not (Test-Path -LiteralPath $Path -PathType Leaf)) { return '' }
    $fs = $null; $sr = $null
    try {
        $fs = New-Object System.IO.FileStream($Path, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
        $sr = New-Object System.IO.StreamReader($fs, [System.Text.Encoding]::UTF8, $true)
        return $sr.ReadToEnd()
    } catch { return '' }
    finally {
        if ($null -ne $sr) { try { $sr.Dispose() } catch {} }
        if ($null -ne $fs) { try { $fs.Dispose() } catch {} }
    }
}

function Wait-GodotQaWithCrashFailFast(
    [System.Diagnostics.Process]$Proc,
    [string]$ErrLogPath,
    [string]$OutLogPath,
    [string]$QaOutDir,
    [int]$MaxTimeoutSeconds = 600,
    [int]$CrashGraceSeconds = 10,
    [int]$PollMs = 2000
) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $crashPattern = '(?m)(ERROR:\s*System\.[A-Za-z0-9_.]+Exception|Unhandled\s+[Ee]xception|System\.(?:IndexOutOfRange|NullReference|TypeInitialization|InvalidOperation|ArgumentOutOfRange)Exception|SCRIPT ERROR:[^\r\n]*Exception)'
    $crashFirstSeenUtc = $null
    $pngCountAtCrash = 0
    $crashSnippet = ''
    while (-not $Proc.HasExited) {
        if ($sw.Elapsed.TotalSeconds -ge $MaxTimeoutSeconds) {
            Stop-ProcessTree ([int]$Proc.Id)
            throw "QA suite timed out after ${MaxTimeoutSeconds}s"
        }
        $pngCount = 0
        if (-not [string]::IsNullOrWhiteSpace($QaOutDir) -and (Test-Path -LiteralPath $QaOutDir -PathType Container)) {
            $pngCount = @(Get-ChildItem -LiteralPath $QaOutDir -Filter '*.png' -File -ErrorAction SilentlyContinue | Where-Object { $_.Name -notlike '*-annotated.png' }).Count
        }
        $errTxt = Read-SharedLogText $ErrLogPath
        $outTxt = Read-SharedLogText $OutLogPath
        $combined = if ($errTxt.Length -gt 0 -and $outTxt.Length -gt 0) { "$errTxt`n$outTxt" } elseif ($errTxt.Length -gt 0) { $errTxt } else { $outTxt }
        $m = if ($combined.Length -gt 0) { [regex]::Match($combined, $crashPattern) } else { [System.Text.RegularExpressions.Match]::Empty }
        if ($m.Success) {
            if ($null -eq $crashFirstSeenUtc) {
                $crashFirstSeenUtc = [DateTime]::UtcNow
                $pngCountAtCrash = $pngCount
                $tailStart = [math]::Max(0, $m.Index)
                $snippetLines = @(($combined.Substring($tailStart) -split "`r?`n") | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 8)
                $crashSnippet = ($snippetLines -join ' | ')
                if ($crashSnippet.Length -gt 600) { $crashSnippet = $crashSnippet.Substring(0, 600) + '...' }
                Write-Host "[QA_CRASH_DETECTED] Fatal C# exception detected at $([int]$sw.Elapsed.TotalSeconds)s (pngs=$pngCount); failing fast in ${CrashGraceSeconds}s if capture stalls..."
            } elseif ($pngCount -le $pngCountAtCrash -and ([DateTime]::UtcNow - $crashFirstSeenUtc).TotalSeconds -ge $CrashGraceSeconds) {
                Stop-ProcessTree ([int]$Proc.Id)
                throw "[QA_CRASH_FAILFAST] Godot threw unhandled exception (pngs=$pngCount stalled >=${CrashGraceSeconds}s at t=$([int]$sw.Elapsed.TotalSeconds)s): $crashSnippet"
            }
        }
        [void]$Proc.WaitForExit($PollMs)
    }
    $sw.Stop()
    return [int]$sw.ElapsedMilliseconds
}

function Invoke-PostCriticSteps([string]$CritPath, [string]$QaDir, [string]$AnnScript, [string]$IngScript, [bool]$DoIngest, [string]$RunTag, [string]$WorkpackScript = '') {
    $aMs = 0; $score = $null; $wpPath = ''; $wpLines = 0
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
    if ([string]::IsNullOrWhiteSpace($WorkpackScript)) {
        $WorkpackScript = Join-Path (Split-Path -Parent $AnnScript) 'Build-GodotLaneAWorkpack.ps1'
    }
    if ((Test-Path -LiteralPath $CritPath) -and -not [string]::IsNullOrWhiteSpace($WorkpackScript) -and (Test-Path -LiteralPath $WorkpackScript)) {
        $wpTarget = Join-Path $QaDir 'lane-a-workpack.md'
        try {
            $wpRaw = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $WorkpackScript -RoundDir $QaDir -OutPath $wpTarget | Out-String).Trim()
            $wpIdx = $wpRaw.IndexOf('{')
            $wpObj = if ($wpIdx -ge 0) { $wpRaw.Substring($wpIdx) | ConvertFrom-Json } else { $null }
            if ($LASTEXITCODE -eq 0 -and $null -ne $wpObj -and $wpObj.ok -and (Test-Path -LiteralPath $wpTarget)) {
                $wpPath = $wpTarget; $wpLines = [int]$wpObj.lineCount
                Write-Host "[AUTO_WORKPACK] Built $wpTarget (lines=$wpLines defects=$($wpObj.defectCount) owners=$($wpObj.ownerFileCount) invFail=$($wpObj.invariantFailures))"
            }
        } catch {
            Write-Host "[AUTO_WORKPACK_WARN] Workpack build failed: $($_.Exception.Message)"
        }
    }
    return [pscustomobject]@{ AnnotateMs = $aMs; Score = $score; WorkpackPath = $wpPath; WorkpackLines = $wpLines }
}

function Get-GpuContenders() {
    $watchList = @('stremio-shell', 'stremio-shell-ng', 'stremio-runtime', 'stremio', 'obs64', 'obs32', 'ffmpeg', 'blender', 'unity', 'vlc', 'mpv')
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

function Get-GodotHostHardwareWarnings() {
    $warns = New-Object System.Collections.ArrayList
    $amdProfile = ''; $afmfOn = $false; $gpuWorkload = ''; $minFreqMhz = $null; $ramMhz = $null
    $raPath = Join-Path $env:LOCALAPPDATA 'AMD\CN\Analytics\RadeonAnalytics.JSON'
    if (-not [string]::IsNullOrWhiteSpace($raPath) -and (Test-Path -LiteralPath $raPath -PathType Leaf)) {
        try {
            $ra = [System.IO.File]::ReadAllText($raPath) | ConvertFrom-Json
            $gmCards = @($ra.GameManager)
            $primaryGm = @($gmCards | Where-Object { [string]$_.VideocardID -match '6800|6900|7800|7900|9070' } | Select-Object -First 1)
            if ($primaryGm.Count -eq 0 -and $gmCards.Count -gt 0) { $primaryGm = @($gmCards[0]) }
            if ($primaryGm.Count -gt 0) {
                $gp = @($primaryGm[0].Profiles | Where-Object { $_.ProfileName -eq 'GlobalProfile' } | Select-Object -First 1)
                if ($gp.Count -gt 0 -and $null -ne $gp[0].Features) {
                    $ft = $gp[0].Features
                    $pProf = $ft.PSObject.Properties['GamerProfile']; if ($pProf) { $amdProfile = (@($pProf.Value.Value) -join ',') }
                    $pAfmf = $ft.PSObject.Properties['Radeon Frame Generation']
                    if ($pAfmf -and (@($pAfmf.Value.Value) -contains 'On')) {
                        $afmfOn = $true
                        [void]$warns.Add('AMD Fluid Motion Frames (Radeon Frame Generation=On) active globally; disable for Godot to prevent 22.5ms static-shot stalls.')
                    }
                    $pWl = $ft.PSObject.Properties['GPU Workload']
                    if ($pWl) {
                        $gpuWorkload = (@($pWl.Value.Value) -join ',')
                        if (@($pWl.Value.Value) -contains 'Compute') {
                            [void]$warns.Add('AMD GPU Workload is set to Compute instead of Graphics.')
                        }
                    }
                }
            }
            $wmCards = @($ra.Wattman)
            $primaryWm = @($wmCards | Where-Object { [string]$_.VideocardID -match '6800|6900|7800|7900|9070' } | Select-Object -First 1)
            if ($primaryWm.Count -eq 0 -and $wmCards.Count -gt 0) { $primaryWm = @($wmCards[0]) }
            if ($primaryWm.Count -gt 0) {
                $wp = @($primaryWm[0].Profiles | Where-Object { $_.ProfileName -eq 'GlobalProfile' } | Select-Object -First 1)
                if ($wp.Count -gt 0 -and $null -ne $wp[0].Features -and $null -ne $wp[0].Features.PSObject.Properties['GPU_CLOCK_MINFREQ']) {
                    $mfRaw = @($wp[0].Features.GPU_CLOCK_MINFREQ.Value | Select-Object -First 1)
                    $mfInt = 0
                    if ($mfRaw.Count -gt 0 -and [int]::TryParse([string]$mfRaw[0], [ref]$mfInt) -and $mfInt -gt 0) {
                        $minFreqMhz = $mfInt
                        if ($mfInt -le 800) {
                            [void]$warns.Add("AMD GPU_CLOCK_MINFREQ=${mfInt}MHz (<=800MHz allows 3x DPM downclocking to ~22.5ms during QA settle).")
                        }
                    }
                }
            }
        } catch {}
    }
    try {
        $dimms = @(Get-CimInstance Win32_PhysicalMemory -Property ConfiguredClockSpeed,Speed -ErrorAction Stop)
        $speeds = @($dimms | ForEach-Object { if ($_.ConfiguredClockSpeed -gt 0) { [int]$_.ConfiguredClockSpeed } elseif ($_.Speed -gt 0) { [int]$_.Speed } } | Where-Object { $_ -gt 0 })
        if ($speeds.Count -gt 0) {
            $ramMhz = [int](($speeds | Measure-Object -Minimum).Minimum)
            if ($ramMhz -le 2400) {
                [void]$warns.Add("System RAM running at ${ramMhz}MHz (<=2400MHz JEDEC; re-enable XMP/DOCP + ReBAR in BIOS).")
            }
        }
    } catch {}
    return [ordered]@{
        count = $warns.Count; warnings = @($warns.ToArray())
        amdProfile = $amdProfile; afmfOn = $afmfOn; gpuWorkload = $gpuWorkload
        gpuMinFreqMhz = $minFreqMhz; ramMhz = $ramMhz
    }
}
