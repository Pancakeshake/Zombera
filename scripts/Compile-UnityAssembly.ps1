# Compile-UnityAssembly.ps1
#
# Compile-check a Unity assembly WITHOUT the Unity Editor, using the Editor's own bundled Roslyn.
#
# WHY THIS EXISTS. The MCP bridge to Unity dies whenever the Editor restarts or a session expires, and it has taken
# down verification for a whole round more than once. Unity's generated .csproj cannot be built with `dotnet build`
# (it is the legacy ToolsVersion 4.0 format), but it already lists every source file, reference and #define the
# assembly needs - so this script turns it into a csc response file and runs the Editor's own compiler.
#
# CAVEAT, and it is the one that matters: THE CSPROJ CAN BE STALE. Unity regenerates these files on its own compile,
# so a source file added since the last successful Editor compile is NOT in the list and its types will read as
# missing. Pass -ExtraSource for those, or let the Editor refresh once. A "type not found" error for a file you just
# created is this, not a real defect.
#
# Usage:
#   pwsh -File scripts\Compile-UnityAssembly.ps1                                  # Zombera.World.City
#   pwsh -File scripts\Compile-UnityAssembly.ps1 -Project Zombera.World.City.Editor
#   pwsh -File scripts\Compile-UnityAssembly.ps1 -ExtraSource Assets\...\NewFile.cs

param(
    [string]$Project = 'Zombera.World.City.csproj',
    [string[]]$ExtraSource = @(),
    [string]$UnityEditorRoot = 'C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Data',

    # Replace a referenced assembly with one built from CURRENT source, as 'AssemblyName=path'. Unity's
    # Library/ScriptAssemblies holds the last DLL the EDITOR built, so without this a dependent assembly is checked
    # against stale code and every newly added member reads as missing. Build the dependency first, then pass its
    # artifacts\<name>.check.dll here.
    [string[]]$Substitute = @()
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$projPath = Join-Path $root $Project
if (-not (Test-Path $projPath)) { throw "no such project: $projPath" }

$csc = Join-Path $UnityEditorRoot 'DotNetSdk\sdk\8.0.318\Roslyn\bincore\csc.dll'
if (-not (Test-Path $csc)) { throw "no bundled Roslyn at $csc" }

[xml]$xml = Get-Content $projPath -Raw
$ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
$ns.AddNamespace('m', 'http://schemas.microsoft.com/developer/msbuild/2003')
$dir = Split-Path $projPath -Parent

function Resolve-Item([string]$value) {
    if ([System.IO.Path]::IsPathRooted($value)) { $value } else { Join-Path $dir $value }
}

# #defines are load-bearing: without them, every UNITY_EDITOR-guarded type reads as missing and the compile lies.
$defines = @()
foreach ($node in $xml.SelectNodes('//m:DefineConstants', $ns)) {
    if ($node.InnerText) {
        $defines += ($node.InnerText -split ';' | Where-Object { $_ -and $_.Trim() })
    }
}

$assemblies = Join-Path $dir 'Library\ScriptAssemblies'
$assemblyName = [System.IO.Path]::GetFileNameWithoutExtension($Project)
$rsp = Join-Path $root ('artifacts\' + $assemblyName + '.rsp')

# THE OUTPUT NAME IS THE ASSEMBLY IDENTITY, so it must match the csproj's own name. A dependent assembly compiled
# against this output resolves it by identity - build it as "<name>.check.dll" and every type in it reads as
# belonging to an assembly nobody referenced.
$outDir = Join-Path $root 'artifacts\check'
$out = Join-Path $outDir ($assemblyName + '.dll')
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
New-Item -ItemType Directory -Force -Path (Split-Path $rsp -Parent) | Out-Null

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('-target:library')
$lines.Add('-langversion:9.0')
$lines.Add('-nologo')
$lines.Add('-unsafe+')
if ($defines.Count) { $lines.Add('-define:' + (($defines | Select-Object -Unique) -join ';')) }
$lines.Add("-out:`"$out`"")

$sources = 0
foreach ($node in $xml.SelectNodes('//m:Compile', $ns)) {
    $include = $node.GetAttribute('Include')
    if (-not $include) { continue }
    $lines.Add('"' + (Resolve-Item $include) + '"')
    $sources++
}

$refs = 0
$replaced = 0
$skipNames = @{}
foreach ($entry in $Substitute) {
    $parts = $entry -split '=', 2
    if ($parts.Count -ne 2) { throw "bad -Substitute '$entry'; expected AssemblyName=path" }
    $skipNames[$parts[0].Trim()] = $parts[1].Trim()
}

foreach ($node in $xml.SelectNodes('//m:Reference', $ns)) {
    $hint = $node.SelectSingleNode('m:HintPath', $ns)
    if (-not $hint) { continue }
    $resolved = Resolve-Item $hint.InnerText.Trim()
    $name = [System.IO.Path]::GetFileNameWithoutExtension($resolved)
    if ($skipNames.ContainsKey($name)) { $replaced++; continue }
    $lines.Add('-r:"' + $resolved + '"')
    $refs++
}

# Sibling assemblies are ProjectReferences, whose compiled output lives in Library/ScriptAssemblies.
$missing = @()
foreach ($node in $xml.SelectNodes('//m:ProjectReference', $ns)) {
    $include = $node.GetAttribute('Include')
    if (-not $include) { continue }
    $name = [System.IO.Path]::GetFileNameWithoutExtension($include)
    if ($skipNames.ContainsKey($name)) { $replaced++; continue }
    $dll = Join-Path $assemblies ($name + '.dll')
    if (Test-Path $dll) { $lines.Add('-r:"' + $dll + '"'); $refs++ } else { $missing += $name }
}

foreach ($entry in $Substitute) {
    $parts = $entry -split '=', 2
    $path = Resolve-Item $parts[1].Trim()
    if (-not (Test-Path $path)) { throw "-Substitute target not found: $path (build the dependency first)" }
    $lines.Add('-r:"' + $path + '"')
    $refs++
}

if ($replaced -gt 0) { Write-Host "[compile] substituted $replaced stale reference(s)" }

foreach ($extra in $ExtraSource) {
    $full = Resolve-Item $extra
    if (Test-Path $full) { $lines.Add('"' + $full + '"'); $sources++ }
    else { Write-Warning "extra source not found: $full" }
}

Set-Content -Path $rsp -Value $lines

if ($missing.Count) { Write-Warning ('project references with no compiled dll: ' + ($missing -join ', ')) }

$output = & dotnet $csc "@$rsp" 2>&1
$errors = @($output | Select-String -Pattern 'error CS')
Write-Host "[compile] $Project sources=$sources refs=$refs defines=$($defines.Count) errors=$($errors.Count)"
foreach ($e in $errors) { Write-Host $e.Line }
if ($errors.Count -gt 0) { exit 1 }
Write-Host '[compile] OK'
