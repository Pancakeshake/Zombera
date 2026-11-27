#requires -Version 5.1
<#
    Compile-checks the MERGED SpecialityPlayProbe file
    (artifacts\combat-specialities\slot\deploy\SpecialityPlayProbe.cs) against the editor refs, in the
    same shape as the AddSwingSpeedParam.cs check: the generated Assembly-CSharp-Editor csproj supplies
    the Unity references and #defines, and Unity's own Roslyn does the compile. Only the merged probe is
    compiled, not the 500+ editor sources. Run tools\offline-specialities\Merge-Probe.ps1 first.

    The two assemblies this worktree changes (Zombera.Core and Zombera.Gameplay) are substituted with
    the DLLs the offline specialities build just produced, so UnitStatCatalog.HasBase / UnitStats.
    GetEffectiveLevel resolve against THIS tree rather than LIVE's Library/ScriptAssemblies.

    Writes only under tools\offline-specialities\probe\.
#>
[CmdletBinding()]
param(
    [string]$Probe = 'artifacts\combat-specialities\slot\deploy\SpecialityPlayProbe.cs',
    [string]$Project = 'Assembly-CSharp-Editor.csproj'
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = (Resolve-Path (Join-Path $here '..\..')).Path
# The generated *proj files exist only at the LIVE project root; this worktree has none.
$projPath = Join-Path $root $Project
if (-not (Test-Path $projPath)) { $projPath = Join-Path 'A:\Zombera' $Project }
$probePath = Join-Path $root $Probe
if (-not (Test-Path $projPath)) { throw "no such project: $projPath" }
if (-not (Test-Path $probePath)) { throw "no such probe: $probePath" }

$csc = 'C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Data\DotNetSdk\sdk\8.0.318\Roslyn\bincore\csc.dll'
if (-not (Test-Path $csc)) { throw "no bundled Roslyn at $csc" }

[xml]$xml = Get-Content $projPath -Raw
$ns = New-Object System.Xml.XmlNamespaceManager($xml.NameTable)
$ns.AddNamespace('m', 'http://schemas.microsoft.com/developer/msbuild/2003')
$dir = Split-Path $projPath -Parent

function Resolve-Item([string]$value) {
    if ([System.IO.Path]::IsPathRooted($value)) { $value } else { Join-Path $dir $value }
}

# Prefer the worktree's freshly built Core/Gameplay over LIVE's stale ScriptAssemblies.
$fresh = @{}
$freshRoot = Join-Path $here 'compile\gen\fixed'
foreach ($name in @('Zombera.Core', 'Zombera.Gameplay')) {
    $all = @(Get-ChildItem $freshRoot -Recurse -Filter ($name + '.dll') -File -ErrorAction SilentlyContinue)
    $dll = @($all | Where-Object { $_.FullName -notmatch '\.Player\\' } | Sort-Object LastWriteTime -Descending) | Select-Object -First 1
    if (-not $dll) { $dll = @($all | Sort-Object LastWriteTime -Descending) | Select-Object -First 1 }
    if ($dll) { $fresh[$name] = $dll.FullName }
}
if ($fresh.Count -eq 0) { throw "no fresh Zombera.Core/Gameplay under $freshRoot; run Compile.ps1 first" }

$defines = @()
foreach ($node in $xml.SelectNodes('//m:DefineConstants', $ns)) {
    if ($node.InnerText) { $defines += ($node.InnerText -split ';' | Where-Object { $_ -and $_.Trim() }) }
}

$outDir = Join-Path $here 'probe'
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$out = Join-Path $outDir 'SpecialityPlayProbe.dll'
$rsp = Join-Path $outDir 'SpecialityPlayProbe.rsp'

$lines = New-Object System.Collections.Generic.List[string]
$lines.Add('-target:library')
$lines.Add('-langversion:9.0')
$lines.Add('-nologo')
$lines.Add('-unsafe+')
if ($defines.Count) { $lines.Add('-define:' + (($defines | Select-Object -Unique) -join ';')) }
$lines.Add("-out:`"$out`"")

$refs = 0
$added = @{}
foreach ($node in $xml.SelectNodes('//m:Reference', $ns)) {
    $hint = $node.SelectSingleNode('m:HintPath', $ns)
    if (-not $hint) { continue }
    $resolved = Resolve-Item $hint.InnerText.Trim()
    $name = [System.IO.Path]::GetFileNameWithoutExtension($resolved)
    if ($fresh.ContainsKey($name)) { continue }
    if ($added.ContainsKey($resolved)) { continue }
    $added[$resolved] = $true
    $lines.Add('-r:"' + $resolved + '"')
    $refs++
}

$assemblies = Join-Path $dir 'Library\ScriptAssemblies'
foreach ($node in $xml.SelectNodes('//m:ProjectReference', $ns)) {
    $include = $node.GetAttribute('Include')
    if (-not $include) { continue }
    $name = [System.IO.Path]::GetFileNameWithoutExtension($include)
    if ($fresh.ContainsKey($name)) { continue }
    $dll = Join-Path $assemblies ($name + '.dll')
    if (-not (Test-Path $dll)) { Write-Warning "project reference has no compiled dll: $name"; continue }
    if ($added.ContainsKey($dll)) { continue }
    $added[$dll] = $true
    $lines.Add('-r:"' + $dll + '"')
    $refs++
}

foreach ($name in $fresh.Keys) {
    $lines.Add('-r:"' + $fresh[$name] + '"')
    $refs++
}

# PlayTestHarness lives in Zombera.World.City.Editor, which Assembly-CSharp-Editor does not
# ProjectReference even though run_script sees it at runtime.
foreach ($extra in @('Zombera.World.City.Editor')) {
    $dll = Join-Path $assemblies ($extra + '.dll')
    if (-not (Test-Path $dll)) { Write-Warning "missing editor reference: $extra"; continue }
    if ($added.ContainsKey($dll)) { continue }
    $added[$dll] = $true
    $lines.Add('-r:"' + $dll + '"')
    $refs++
}

$lines.Add('"' + $probePath + '"')
Set-Content -Path $rsp -Value $lines

Write-Host ("[probe] {0} refs={1} fresh={2}" -f $Probe, $refs, ($fresh.Keys -join ','))
$output = & dotnet $csc "@$rsp" 2>&1
$errors = @($output | Select-String -Pattern 'error CS')
foreach ($line in $output) { Write-Host $line }
Write-Host ("[probe] sources=1 errors={0}" -f $errors.Count)
if ($errors.Count -gt 0) { exit 1 }
Write-Host ("[probe] OK -> {0}" -f $out)
exit 0
