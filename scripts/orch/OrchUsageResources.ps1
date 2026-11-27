# OrchUsageResources.ps1 - one read-only system sample per page write.
# Every unmeasurable value is n/a with the reason; no value here is simulated.

function Get-OrchUsageNvidiaSmiPath {
    param([string] $Root)
    if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_HIDE_NVIDIA_SMI') -eq '1') { return '' }
    $cmd = Get-Command 'nvidia-smi' -ErrorAction SilentlyContinue
    if ($null -ne $cmd -and -not [string]::IsNullOrWhiteSpace([string]$cmd.Source)) { return [string]$cmd.Source }
    foreach ($p in @('C:\Windows\System32\nvidia-smi.exe', 'C:\Program Files\NVIDIA Corporation\NVSMI\nvidia-smi.exe')) {
        if ([IO.File]::Exists($p)) { return $p }
    }
    return ''
}

function Get-OrchUsageResources {
    param([string] $Root, $Now)
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $result = [ordered]@{
        cpu = $null; cpuText = 'n/a: no CPU counter'
        ramUsedGb = $null; ramTotalGb = $null; ramText = 'n/a: no memory counter'
        gpu = $null; vramUsedMb = $null; vramTotalMb = $null; gpuText = 'n/a: no nvidia-smi'
        vramText = 'n/a: no nvidia-smi'; nvidiaSmi = $false; nvidiaNote = 'no nvidia-smi'
        editorHeld = $false; editorText = 'editor: free'; editorSlots = '0 / 1'
        blenderCount = 0; blenderText = '0 running (limit 1)'
        freeAGb = $null; freeAText = 'n/a: A: not ready'
        sampleMs = 0
    }
    try {
        # Win32_Processor.LoadPercentage costs over a second to load on this host; the
        # formatted perf class answers the same _Total percentage in about a third.
        $cpuRow = Get-CimInstance -ClassName Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'" -ErrorAction SilentlyContinue
        if ($null -ne $cpuRow -and $null -ne $cpuRow.PercentProcessorTime) {
            $result.cpu = [math]::Round([double]$cpuRow.PercentProcessorTime, 0)
            $result.cpuText = ([string][int]$result.cpu) + '%'
        }
    } catch { }
    try {
        $os = Get-CimInstance Win32_OperatingSystem -ErrorAction SilentlyContinue
        if ($null -ne $os) {
            $totalKb = [double]$os.TotalVisibleMemorySize
            $freeKb = [double]$os.FreePhysicalMemory
            if ($totalKb -gt 0) {
                $result.ramTotalGb = [math]::Round($totalKb / 1048576.0, 1)
                $result.ramUsedGb = [math]::Round(($totalKb - $freeKb) / 1048576.0, 1)
                $result.ramText = ($result.ramUsedGb.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + ' / ' +
                    $result.ramTotalGb.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + ' GB')
            }
        }
    } catch { }
    $smi = Get-OrchUsageNvidiaSmiPath $Root
    if ([string]::IsNullOrWhiteSpace($smi)) {
        $result.nvidiaNote = 'no nvidia-smi'
    } else {
        try {
            $rows = @(& $smi '--query-gpu=utilization.gpu,memory.used,memory.total' '--format=csv,noheader,nounits' 2>$null)
            $first = $null
            foreach ($row in $rows) {
                if (-not [string]::IsNullOrWhiteSpace([string]$row)) { $first = [string]$row; break }
            }
            if ($null -eq $first) {
                $result.nvidiaNote = 'nvidia-smi returned no rows'
                $result.gpuText = 'n/a: nvidia-smi returned no rows'
                $result.vramText = 'n/a: nvidia-smi returned no rows'
            } else {
                $parts = @($first -split ',')
                $gpu = 0.0; $vUsed = 0.0; $vTotal = 0.0
                $okGpu = $parts.Count -ge 3 -and [double]::TryParse($parts[0].Trim(), [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$gpu)
                $okUsed = $parts.Count -ge 3 -and [double]::TryParse($parts[1].Trim(), [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$vUsed)
                $okTotal = $parts.Count -ge 3 -and [double]::TryParse($parts[2].Trim(), [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$vTotal)
                if ($okGpu -and $okUsed -and $okTotal) {
                    $result.nvidiaSmi = $true; $result.nvidiaNote = 'nvidia-smi'
                    $result.gpu = [int]$gpu; $result.gpuText = ([string][int]$gpu) + '%'
                    $result.vramUsedMb = [int]$vUsed; $result.vramTotalMb = [int]$vTotal
                    $result.vramText = ([string][int]$vUsed) + ' / ' + ([string][int]$vTotal) + ' MB'
                } else {
                    $result.nvidiaNote = 'nvidia-smi output not understood'
                    $result.gpuText = 'n/a: nvidia-smi output not understood'
                    $result.vramText = 'n/a: nvidia-smi output not understood'
                }
            }
        } catch {
            $result.nvidiaNote = 'nvidia-smi failed'
            $result.gpuText = 'n/a: nvidia-smi failed'
            $result.vramText = 'n/a: nvidia-smi failed'
        }
    }
    if ($null -ne $Now -and $null -ne $Now.editor -and $null -ne $Now.editor.holder) {
        $h = $Now.editor.holder
        $result.editorHeld = $true; $result.editorSlots = '1 / 1'
        $what = [string]$h.booking
        if ([string]::IsNullOrWhiteSpace($what)) { $what = [string]$h.owner }
        $result.editorText = 'editor: held by ' + $what
    }
    try {
        if ((Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_HIDE_BLENDER') -eq '1') {
            # Deterministic offline tests: a user's real Blender must not change the fixture.
            $result.blenderCount = 0
        } else {
            $blender = @(Get-Process -Name blender -ErrorAction SilentlyContinue)
            $result.blenderCount = @($blender).Count
        }
        $result.blenderText = ([string]$result.blenderCount) + ' running (limit 1)'
    } catch { $result.blenderText = 'n/a: Blender query failed' }
    try {
        $drive = New-Object IO.DriveInfo('A')
        if ($drive.IsReady) {
            $result.freeAGb = [math]::Round([double]$drive.AvailableFreeSpace / 1073741824.0, 1)
            $result.freeAText = $result.freeAGb.ToString('0.0', [Globalization.CultureInfo]::InvariantCulture) + ' GB free'
        }
    } catch { }
    $clock.Stop()
    $result.sampleMs = [math]::Round($clock.Elapsed.TotalMilliseconds, 0)
    return $result
}
