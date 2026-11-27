# ReliabilityCommon.ps1 - shared lab-only fixture helpers. No provider, no network.
# Windows PowerShell 5.1 only.

function Get-ReliabilityPathKey {
    param([string] $Path)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Path.ToLowerInvariant())) }
    finally { $sha.Dispose() }
    return (([BitConverter]::ToString($bytes)).Replace('-', ''))
}

function Add-ReliabilityCounter {
    param([string] $Path)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $mutex = New-Object Threading.Mutex($false, ('Local\ReliabilityCounter_' + (Get-ReliabilityPathKey $Path).Substring(0, 40)))
    $got = $false
    try {
        try { $got = $mutex.WaitOne(15000) } catch [Threading.AbandonedMutexException] { $got = $true }
        if (-not $got) { throw 'fixture counter is busy' }
        $count = 0
        if ([IO.File]::Exists($Path)) { $null = [int]::TryParse(([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)).Trim(), [ref]$count) }
        $count++
        [IO.File]::WriteAllText($Path, [string]$count, (New-Object Text.UTF8Encoding($false)))
        return $count
    } finally {
        if ($got) { try { $null = $mutex.ReleaseMutex() } catch { } }
        $mutex.Dispose()
    }
}

function Get-ReliabilityCounter {
    param([string] $Path)
    if (-not [IO.File]::Exists($Path)) { return 0 }
    $count = 0
    $null = [int]::TryParse(([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)).Trim(), [ref]$count)
    return $count
}

function Write-ReliabilityJson {
    param([string] $Path, $Value)
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, ((ConvertTo-Json -InputObject $Value -Depth 8 -Compress) + "`n"), (New-Object Text.UTF8Encoding($false)))
}

function Wait-ReliabilityFile {
    param([string] $Path, [int] $Seconds = 10)
    $until = [DateTime]::UtcNow.AddSeconds($Seconds)
    while ([DateTime]::UtcNow -lt $until) {
        if ([IO.File]::Exists($Path)) { return $true }
        Start-Sleep -Milliseconds 50
    }
    return [IO.File]::Exists($Path)
}

function Set-ReliabilityFault {
    param([string] $Point)
    if ([string]::IsNullOrWhiteSpace($Point)) { Remove-Item -Path env:ORCH_TEST_RELIABILITY_FAULT -ErrorAction SilentlyContinue }
    else { $env:ORCH_TEST_RELIABILITY_FAULT = $Point }
    Remove-Item -Path env:ORCH_TEST_RELIABILITY_FAULT_MODE -ErrorAction SilentlyContinue
}
