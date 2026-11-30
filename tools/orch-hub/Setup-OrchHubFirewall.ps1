# Setup-OrchHubFirewall.ps1 - Adds a Private-network-only inbound Windows Firewall rule
# for ZomberaOrchHub.exe (never opens Public Wi-Fi). Requires Administrator elevation.
param(
    [int] $HttpPort = 8790,
    [int] $HttpsPort = 8791,
    [switch] $IncludeHttps,
    [switch] $Remove
)
$ErrorActionPreference = 'Stop'

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole(
    [Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Host 'Requesting Administrator elevation to update Windows Firewall (Private profile only)...'
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-HttpPort', $HttpPort, '-HttpsPort', $HttpsPort)
    if ($IncludeHttps) { $argList += '-IncludeHttps' }
    if ($Remove) { $argList += '-Remove' }
    Start-Process powershell.exe -Verb RunAs -ArgumentList $argList -Wait
    exit 0
}

$ruleHttp = 'Zombera Orch Hub (LAN HTTP - Private Only)'
$ruleHttps = 'Zombera Orch Hub (LAN HTTPS - Private Only)'
$exePath = Join-Path $PSScriptRoot 'dist\ZomberaOrchHub.exe'

Get-NetFirewallRule -DisplayName $ruleHttp -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
Get-NetFirewallRule -DisplayName $ruleHttps -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue

if ($Remove) {
    Write-Host 'Removed Zombera Orch Hub firewall rules.'
    exit 0
}

$common = @{
    Direction = 'Inbound'
    Action    = 'Allow'
    Protocol  = 'TCP'
    Profile   = 'Private'
    Enabled   = 'True'
}
if (Test-Path -LiteralPath $exePath) { $common.Program = $exePath }

New-NetFirewallRule -DisplayName $ruleHttp -LocalPort $HttpPort @common | Out-Null
Write-Host "Allowed TCP $HttpPort on Private networks only ($ruleHttp)."

if ($IncludeHttps) {
    New-NetFirewallRule -DisplayName $ruleHttps -LocalPort $HttpsPort @common | Out-Null
    Write-Host "Allowed TCP $HttpsPort on Private networks only ($ruleHttps)."
}
