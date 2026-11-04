<#
.SYNOPSIS
    RN-11 flush measure: runs the whole chain for one arm (roads -> ring clip ->
    join -> captured product mesh main+stage-28 rebuild -> a-g -> joins.csv/SUMMARY.md).
.PARAMETER Name
    Arm name. HEAD / STACK are the controls; any name gets its own build tree.
.PARAMETER CityDll
    Zombera.World.City.dll for the arm.
.PARAMETER Sources
    A:\Zombera\Assets for HEAD, or an overlay tree laid over Assets.
.PARAMETER WorldDll
    Optional Zombera.World.dll (defaults to the base HEAD one).
.PARAMETER Out
    Output directory for joins.csv / SUMMARY.md.
.PARAMETER MeasureOnly
    Re-evaluate the stored captures for -Name without building roads, shims or captures.
#>
[CmdletBinding(DefaultParameterSetName='Build')]
param(
    [Parameter(Mandatory=$true, ParameterSetName='Build')]
    [Parameter(Mandatory=$true, ParameterSetName='MeasureOnly')]
    [string]$Name,
    [Parameter(Mandatory=$true, ParameterSetName='Build')]
    [string]$CityDll,
    [Parameter(Mandatory=$true, ParameterSetName='Build')]
    [string]$Sources,
    [Parameter(ParameterSetName='Build')]
    [string]$WorldDll = '',
    [Parameter(Mandatory=$true, ParameterSetName='Build')]
    [Parameter(Mandatory=$true, ParameterSetName='MeasureOnly')]
    [string]$Out,
    [Parameter(ParameterSetName='MeasureOnly')]
    [switch]$MeasureOnly
)
$ErrorActionPreference = 'Stop'
$tmp = 'A:\ZomberaTemp\flush'
$base = 'A:\Zombera\tools\offline-world\city-layout\bin\Debug\net10.0'
$fr = "$tmp\fakeroot"
$fl = 'A:\Zombera\.claude\worktrees\laughing-villani-0fb154\tools\offline-world\road-network\flush'
if (-not $MeasureOnly) {
    if (-not (Test-Path $CityDll)) { throw "CityDll missing: $CityDll" }
    if (-not (Test-Path $Sources)) { throw "Sources missing: $Sources" }
    if ($WorldDll -and -not (Test-Path $WorldDll)) { throw "WorldDll missing: $WorldDll" }
}

$cityHash = if (-not $MeasureOnly) { (Get-FileHash -Algorithm SHA256 -LiteralPath $CityDll).Hash } else { '' }
$worldHash = if ($MeasureOnly) { '' } elseif ($WorldDll) { (Get-FileHash -Algorithm SHA256 -LiteralPath $WorldDll).Hash } else { (Get-FileHash "$base\Zombera.World.dll" -Algorithm SHA256).Hash }
$srcHash = if ($MeasureOnly) { '' } else {
    $srcHash = (Get-ChildItem $Sources -Recurse -File -Filter *.cs | Sort-Object FullName | Get-FileHash -Algorithm SHA256 | ForEach-Object { $_.Hash }) -join ''
    [System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($srcHash))).Replace('-', '')
}
Write-Host "[flush] arm=$Name city=$cityHash world=$worldHash sources=$srcHash"

if (-not $MeasureOnly) {
New-Item -ItemType Directory -Force $tmp, $fr, "$tmp\roads-$Name", "$tmp\captures\$Name", $Out | Out-Null
foreach ($n in 'Assets', 'tools', 'artifacts') {
    if (-not (Test-Path "$fr\$n")) { New-Item -ItemType Junction -Path "$fr\$n" -Target "A:\Zombera\$n" | Out-Null }
}

# 1. Arm harness: base deps, arm City (and World) copied in.
$harness = "$tmp\harness-$Name"
if (Test-Path $harness) { Remove-Item $harness -Recurse -Force }
New-Item -ItemType Directory -Force $harness | Out-Null
Copy-Item "$base\*" $harness -Recurse -Force
Copy-Item $CityDll "$harness\Zombera.World.City.dll" -Force
if ($WorldDll) { Copy-Item $WorldDll "$harness\Zombera.World.dll" -Force }

# 2. Real generator + ring clip (real InterCityHighwayRingClip.Apply).
dotnet build "$tmp\genhost\GenHost.csproj" -c Release -p:DllDir=$harness -p:BaseOutputPath="$fr\genhost\bin-$Name\" -v q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'genhost build failed' }
$gout = "$fr\genhost\bin-$Name\Release\net10.0"
Copy-Item "$harness\*.dll" $gout -Force
foreach ($s in 1, 2, 3, 7, 42) { dotnet "$gout\GenHost.dll" $s "$tmp\roads-$Name\seed-$s.json" }
if ($LASTEXITCODE -ne 0) { throw 'genhost run failed' }

# 3. Shim from the arm's own sources and DLL, then capture main + stage-28 rebuild.
$shim = "$tmp\shim-$Name"
if (Test-Path $shim) { Remove-Item $shim -Recurse -Force }
New-Item -ItemType Directory -Force $shim | Out-Null
robocopy "$tmp\shim-HEAD" $shim /E /XD gen bin obj /NFL /NDL /NJH /NJS | Out-Null
$overlay = if ($Name -eq 'HEAD') { '' } else { $Sources }
$makeArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "$shim\Make-MeshShim.ps1")
if ($overlay) { $makeArgs += @('-Overlay', $overlay) }
& powershell @makeArgs | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'meshshim generate failed' }
$proj = Get-ChildItem $shim -Filter *.csproj | Select-Object -First 1
(Get-Content $proj.FullName -Raw).Replace('A:\ZomberaTemp\flush\harness-HEAD', $harness) | Set-Content $proj.FullName -NoNewline
dotnet build $proj.FullName -c Release -v q -nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'meshshim build failed' }
$env:FLUSH_ARM_DIR = $harness
$cap = "$shim\bin\Release\net10.0\MeshCaptureHost.dll"
foreach ($s in 1, 2, 3, 7, 42) {
    $t = "A:\Zombera\artifacts\offline-world\chain\seed-$s\landform-heights-post-tunnels.f32"
    dotnet $cap "$tmp\roads-$Name\seed-$s.json" "$tmp\captures\$Name\seed-$s.json" $t $s
    if ($LASTEXITCODE -ne 0) { throw "capture failed seed $s" }
}
}

# 4. Evaluate and summarise (also the whole of -MeasureOnly).
New-Item -ItemType Directory -Force $Out | Out-Null
if ($Name -notin 'HEAD','STACK') { $env:FLUSH_ALLENDS = '1' }
if ($Name -ne 'HEAD') { $env:FLUSH_HEADG = 'A:\Zombera\.claude\worktrees\laughing-villani-0fb154\artifacts\offline-world\road-network\flush\joins.csv' }
& python "$fl\measure.py" $Out $Name
if ($LASTEXITCODE -ne 0) { throw 'measure failed' }
& python "$fl\summarize.py" $Out
if ($LASTEXITCODE -ne 0) { throw 'summarize failed' }
& python "$fl\fixtures.py" | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'fixtures failed' }

if (-not $MeasureOnly) {
    @{ arm = $Name; cityDll = $CityDll; citySha256 = $cityHash; worldSha256 = $worldHash; sources = $Sources; sourcesSha256 = $srcHash } |
        ConvertTo-Json | Set-Content (Join-Path $Out 'run.json')
}
Write-Host "[flush] wrote $Out\joins.csv and SUMMARY.md"
