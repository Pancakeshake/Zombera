# ReliabilityFakeProvider.ps1 - a real child process used only as a launch counter.
# It never calls a model or a network service. Windows PowerShell 5.1 only.
param(
    [Parameter(Mandatory=$true)][string] $CounterPath,
    [string] $MarkerPath = '',
    [string] $HoldPath = ''
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ReliabilityCommon.ps1')
if (-not [string]::IsNullOrWhiteSpace($MarkerPath)) {
    $dir = [IO.Path]::GetDirectoryName($MarkerPath)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($MarkerPath, [string]$PID, (New-Object Text.UTF8Encoding($false)))
}
if (-not [string]::IsNullOrWhiteSpace($HoldPath)) { $null = Wait-ReliabilityFile -Path $HoldPath -Seconds 15 }
$null = Add-ReliabilityCounter -Path $CounterPath
