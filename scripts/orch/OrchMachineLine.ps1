# OrchMachineLine.ps1 - one line of machine load for `orch status`, so a chat sees the
# load before it starts a heavy run. Read-only; a value that cannot be read prints n/a.
function Get-OrchMachineLine {
    $inv = [Globalization.CultureInfo]::InvariantCulture
    $mem = 'n/a'; $cpu = 'n/a'
    try {
        $os = Get-CimInstance Win32_OperatingSystem -ErrorAction Stop
        $mem = ([double]$os.FreePhysicalMemory / 1MB).ToString('0.0', $inv) + '/' + ([double]$os.TotalVisibleMemorySize / 1MB).ToString('0.0', $inv) + 'GB'
        # The same counter as Get-OrchUsageResources: Win32_Processor.LoadPercentage is slow on this host.
        $row = Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'" -ErrorAction Stop
        $cpu = ([string][int]$row.PercentProcessorTime) + '%'
    } catch { }
    $parts = @("memFree=$mem", "cpu=$cpu")
    $procs = @(Get-Process -Name blender, dotnet, node, python, Unity -ErrorAction SilentlyContinue)
    foreach ($kind in 'blender', 'dotnet', 'node', 'python', 'unity') {
        $mine = @($procs | Where-Object { $_.ProcessName -eq $kind }); $bytes = 0.0
        foreach ($p in $mine) { $bytes += $p.PrivateMemorySize64 }
        $parts += $kind + '=' + $mine.Count + '/' + ($bytes / 1GB).ToString('0.0', $inv) + 'GB'
    }
    foreach ($d in 'A', 'C') {
        try { $parts += 'free' + $d + '=' + [int]((New-Object IO.DriveInfo $d).AvailableFreeSpace / 1GB) + 'GB' } catch { $parts += 'free' + $d + '=n/a' }
    }
    return 'machine: ' + ($parts -join ' ')
}
