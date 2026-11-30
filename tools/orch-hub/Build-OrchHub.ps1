# Build-OrchHub.ps1 - Builds, tests, and publishes ZomberaOrchHub.exe into tools\orch-hub\dist\.
param(
    [switch] $SelfContained,
    [switch] $SkipTests,
    [switch] $CreateDesktopShortcut
)
$ErrorActionPreference = 'Stop'
$hubRoot = $PSScriptRoot
$sln = Join-Path $hubRoot 'ZomberaOrchHub.sln'
$proj = Join-Path $hubRoot 'src\ZomberaOrchHub\ZomberaOrchHub.csproj'
$dist = Join-Path $hubRoot 'dist'

Write-Host '=== Restoring & Building ZomberaOrchHub ==='
dotnet build $sln -c Release
if ($LASTEXITCODE -ne 0) { throw "dotnet build failed ($LASTEXITCODE)" }

if (-not $SkipTests) {
    Write-Host '=== Running ZomberaOrchHub.Tests ==='
    $testDll = Join-Path $hubRoot 'tests\ZomberaOrchHub.Tests\bin\Release\net10.0\ZomberaOrchHub.Tests.dll'
    dotnet $testDll
    if ($LASTEXITCODE -ne 0) { throw "ZomberaOrchHub.Tests failed ($LASTEXITCODE)" }
}

Write-Host '=== Publishing ZomberaOrchHub.exe ==='
if (Test-Path -LiteralPath $dist) { Remove-Item -LiteralPath $dist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$sc = if ($SelfContained) { 'true' } else { 'false' }
# Standard directory publish keeps native WebView2Loader.dll & e_sqlite3.dll alongside ZomberaOrchHub.exe
# with full Assembly.Location support and zero %TEMP%\.net single-file extraction issues.
dotnet publish $proj -c Release -r win-x64 `
    -p:SelfContained=$sc -p:PublishSingleFile=false `
    -p:DebugType=None -p:DebugSymbols=false -o $dist
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
Get-ChildItem -LiteralPath $dist -Filter '*.xml' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue

$exe = Join-Path $dist 'ZomberaOrchHub.exe'
$fi = Get-Item -LiteralPath $exe
Write-Host ("PUBLISHED: {0} ({1:N0} bytes)" -f $exe, $fi.Length)

if ($CreateDesktopShortcut) {
    $desk = [Environment]::GetFolderPath('Desktop')
    $lnk = Join-Path $desk 'Zombera Orch Hub.lnk'
    $vbs = Join-Path $hubRoot 'Launch-OrchHub.vbs'
    $ws = New-Object -ComObject WScript.Shell
    $scObj = $ws.CreateShortcut($lnk)
    $scObj.TargetPath = (Join-Path $env:SystemRoot 'System32\wscript.exe')
    $scObj.Arguments = "`"$vbs`""
    $scObj.IconLocation = "$exe,0"
    $scObj.WorkingDirectory = 'A:\Zombera'
    $scObj.Description = 'Zombera Grand Orchestrator — LAN & Desktop Work Hub'
    $scObj.Save()
    Write-Host "SHORTCUT: $lnk (via signed dotnet.exe host)"
}
