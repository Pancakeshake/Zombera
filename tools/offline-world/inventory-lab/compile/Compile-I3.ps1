<#
  I3 offline compile gate (Windows PowerShell 5.1).

  Reuses the approach of tools/offline/compile/Build-Offline.ps1 -- same Unity reference
  DLLs, same Unity-generated csproj templates, same net461 ref-pack trick, same assembly
  grouping -- but:
    * writes its generated projects/logs under artifacts/inventory/i3/compile (never tools/offline)
    * compiles Zombera.Core too; Stealth's shared files are added as extra COMPILE ITEMS only
      when they do not already live under this tree's own Core root (they do now)
    * adds the Zombera.Tests.Inventory assembly (asmdef target)

  Usage:
      powershell -File tools/offline-world/inventory-lab/compile/Compile-I3.ps1
      powershell -File tools/offline-world/inventory-lab/compile/Compile-I3.ps1 -Only Core,Gameplay
#>
[CmdletBinding()]
param(
    [string[]]$Only = @(),
    [string]$StealthCoreDir = '',
    [string]$ArtifactRoot = ''
)

$ErrorActionPreference = 'Stop'

$Worktree = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$LiveRoot = 'A:\Zombera'
$TreeCoreRoot = (Join-Path $Worktree 'Assets\01_Game\00_Framework\Core').TrimEnd('\')
if (-not $StealthCoreDir) { $StealthCoreDir = $TreeCoreRoot + '\' }
if (-not $ArtifactRoot) { $ArtifactRoot = Join-Path $Worktree 'artifacts\inventory\i3\compile' }
$ArtifactRoot = [System.IO.Path]::GetFullPath($ArtifactRoot)
$GenDir = Join-Path $ArtifactRoot 'gen'
$OutRoot = Join-Path $ArtifactRoot 'out'

$UnityManaged = 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\Managed\UnityEngine'
$ScriptAssemblies = Join-Path $LiveRoot 'Library\ScriptAssemblies'

$NetFrameworkRoot = $null
$candidates = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') -Directory -ErrorAction SilentlyContinue |
    Sort-Object Name -Descending
foreach ($candidate in $candidates) {
    $buildDir = Join-Path $candidate.FullName 'build'
    if (Test-Path (Join-Path $buildDir '.NETFramework\v4.6.1\mscorlib.dll')) {
        $NetFrameworkRoot = (Resolve-Path $buildDir).Path.TrimEnd('\') + '\'
        break
    }
}
if (-not $NetFrameworkRoot) {
    throw 'net461 reference assemblies not found in the NuGet cache.'
}

$ExtraCoreSources = @(
    (Join-Path $StealthCoreDir 'Skills\SkillProgressionCurve.cs'),
    (Join-Path $StealthCoreDir 'Random\IRandomSource.cs')
)
# The rebased tree now carries both files under its own Core root, where Get-SourceFiles already
# globs them. Adding them again would be a duplicate Compile item (CS2002) and double definitions.
$ExtraCoreSources = @($ExtraCoreSources | Where-Object {
    $full = [System.IO.Path]::GetFullPath($_)
    -not $full.StartsWith($TreeCoreRoot + '\', [System.StringComparison]::OrdinalIgnoreCase)
})
foreach ($extra in $ExtraCoreSources) {
    if (-not (Test-Path $extra)) { throw "Stealth source not found: $extra" }
}

$Targets = @(
    @{ Name = 'Zombera.Core';            Template = 'Zombera.Core.csproj';              Root = 'Assets\01_Game\00_Framework\Core'; Asmdef = $null;                  Extras = $ExtraCoreSources },
    @{ Name = 'Zombera.Gameplay';        Template = 'Zombera.Gameplay.csproj';          Root = 'Assets\01_Game';                   Asmdef = $null;                  Extras = @() },
    @{ Name = 'Zombera.Inventory.Save';  Template = 'Zombera.World.csproj';             Root = 'Assets\01_Game\06_Inventory\Save'; Asmdef = 'Zombera.Inventory.Save'; Extras = @() },
    @{ Name = 'Zombera.Editor';          Template = 'Zombera.Editor.csproj';            Root = 'Assets\Editor';                    Asmdef = 'Zombera.Editor';        Extras = @() },
    @{ Name = 'Zombera.Tests.Inventory';  Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\EditMode\Inventory'; Asmdef = 'Zombera.Tests.Inventory'; Extras = @() }
)

$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'

function Get-SourceFiles {
    param([string]$WorkspaceRoot, [string]$RelativeRoot)
    $absRoot = Join-Path $WorkspaceRoot $RelativeRoot
    if (-not (Test-Path $absRoot)) { return @() }
    $absRoot = (Resolve-Path $absRoot).Path
    $nestedRoots = @()
    foreach ($asmdef in Get-ChildItem $absRoot -Recurse -Filter *.asmdef -File) {
        $dir = $asmdef.DirectoryName.TrimEnd('\')
        if ($dir -ne $absRoot) { $nestedRoots += $dir }
    }
    $files = @()
    foreach ($file in Get-ChildItem $absRoot -Recurse -Filter *.cs -File) {
        $path = $file.FullName
        $owned = $false
        foreach ($dir in $nestedRoots) {
            if ($path.StartsWith($dir + '\', [System.StringComparison]::OrdinalIgnoreCase)) { $owned = $true; break }
        }
        if (-not $owned) { $files += $path }
    }
    return $files
}

function Set-ProjectProperty {
    param($Doc, $Ns, [string]$Name, [string]$Value)
    $xpath = "//m:PropertyGroup/m:$Name"
    $nodes = @($Doc.SelectNodes($xpath, $Ns))
    if ($nodes.Count -gt 0) {
        foreach ($node in $nodes) { $node.InnerText = $Value }
        return
    }
    $group = $Doc.SelectSingleNode('//m:PropertyGroup', $Ns)
    $element = $Doc.CreateElement($Name, $script:MsbuildNs)
    $element.InnerText = $Value
    [void]$group.AppendChild($element)
}

function Add-Reference {
    param($Doc, $ItemGroup, $Ns, [string]$Name, [string]$HintPath)
    if (-not (Test-Path $HintPath)) { throw "Reference '$Name' not found: $HintPath" }
    $existing = $Doc.SelectSingleNode("//m:Reference[@Include='$Name']", $Ns)
    if (-not $existing) {
        $existing = $Doc.CreateElement('Reference', $script:MsbuildNs)
        $existing.SetAttribute('Include', $Name)
        [void]$ItemGroup.AppendChild($existing)
    }
    $hp = $existing.SelectSingleNode('m:HintPath', $Ns)
    if (-not $hp) {
        $hp = $Doc.CreateElement('HintPath', $script:MsbuildNs)
        [void]$existing.AppendChild($hp)
    }
    $hp.InnerText = $HintPath
    $private = $existing.SelectSingleNode('m:Private', $Ns)
    if (-not $private) {
        $private = $Doc.CreateElement('Private', $script:MsbuildNs)
        [void]$existing.AppendChild($private)
    }
    $private.InnerText = 'False'
}

function New-OfflineProject {
    param([hashtable]$Target, [string[]]$Files, [hashtable]$BuiltDlls)
    $templatePath = Join-Path $LiveRoot $Target.Template
    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($templatePath)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    $projectName = $Target.Name
    $projectDir = Join-Path $GenDir $projectName
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null

    Set-ProjectProperty $doc $ns 'AssemblyName' $projectName
    Set-ProjectProperty $doc $ns 'RootNamespace' $projectName
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'LangVersion' '9.0'
    Set-ProjectProperty $doc $ns 'OutputPath' ((Join-Path (Join-Path $OutRoot $projectName) $projectName).TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) { $dependencyNames += $nameNode.InnerText }
        else { $dependencyNames += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
        [void]$node.ParentNode.RemoveChild($node)
    }

    foreach ($referenceNode in @($doc.SelectNodes('//m:Reference', $ns))) {
        $private = $referenceNode.SelectSingleNode('m:Private', $ns)
        if (-not $private) {
            $private = $doc.CreateElement('Private', $script:MsbuildNs)
            [void]$referenceNode.AppendChild($private)
        }
        $private.InnerText = 'False'
    }

    $importNode = $doc.SelectSingleNode('//m:Import', $ns)
    $newItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($newItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($newItems) }

    foreach ($dependency in $dependencyNames) {
        if ($dependency -eq $projectName) { continue }
        $hint = $null
        if ($BuiltDlls.ContainsKey($dependency)) { $hint = $BuiltDlls[$dependency] }
        elseif (Test-Path (Join-Path $ScriptAssemblies "$dependency.dll")) { $hint = Join-Path $ScriptAssemblies "$dependency.dll" }
        if ($hint) { Add-Reference $doc $newItems $ns $dependency $hint }
    }

    if ($Target.Asmdef) {
        $asmdefPath = Join-Path (Join-Path $Worktree $Target.Root) ($Target.Asmdef + '.asmdef')
        if (Test-Path $asmdefPath) {
            $asmdef = Get-Content -Raw $asmdefPath | ConvertFrom-Json
            foreach ($reference in $asmdef.references) {
                if ($reference -match '^(UnityEngine|UnityEditor)\.') { continue }
                $hint = $null
                if ($BuiltDlls.ContainsKey($reference)) { $hint = $BuiltDlls[$reference] }
                elseif (Test-Path (Join-Path $ScriptAssemblies "$reference.dll")) { $hint = Join-Path $ScriptAssemblies "$reference.dll" }
                if ($hint) { Add-Reference $doc $newItems $ns $reference $hint }
            }
        }
    }

    foreach ($builtName in $BuiltDlls.Keys) {
        if ($builtName -eq $projectName) { continue }
        Add-Reference $doc $newItems $ns $builtName $BuiltDlls[$builtName]
    }

    $compileItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    foreach ($file in $Files) {
        $compile = $doc.CreateElement('Compile', $script:MsbuildNs)
        $compile.SetAttribute('Include', $file)
        [void]$compileItems.AppendChild($compile)
    }
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($compileItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($compileItems) }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $ns)) {
        throw "Template $($Target.Template) has no Microsoft.CSharp.targets import."
    }

    $projectPath = Join-Path $projectDir ($projectName + '.csproj')
    $doc.Save($projectPath)
    return $projectPath
}

function Read-Diagnostics {
    param([string]$LogPath, [string]$WorkspaceRoot)
    $errors = @(); $warnings = @()
    if (-not (Test-Path $LogPath)) { return @{ Errors = $errors; Warnings = $warnings } }
    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $seen = @{}
    foreach ($line in Get-Content $LogPath) {
        $match = [regex]::Match($line, $pattern)
        if (-not $match.Success) { continue }
        $entry = [pscustomobject]@{
            Code = $match.Groups['code'].Value
            File = $match.Groups['file'].Value
            Line = [int]$match.Groups['line'].Value
            Message = $match.Groups['message'].Value.Trim()
        }
        $key = "$($entry.Code)|$($entry.File)|$($entry.Line)|$($entry.Message)"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        if ($match.Groups['kind'].Value -eq 'error') { $errors += $entry } else { $warnings += $entry }
    }
    return @{ Errors = $errors; Warnings = $warnings }
}

function Test-Ours([string]$path) {
    return $path -match '06_Inventory|03_Characters\\Core\\UnitInventory\.cs|00_Framework\\Core\\Inventory|00_Framework\\Core\\Props|Editor\\Props\\Placement\\HousePropTagStamper\.cs|Editor\\Props\\Placement\\RoomPropPlacementTool\.cs|Tests\\EditMode\\Inventory|inventory-lab'
}

New-Item -ItemType Directory -Force -Path $GenDir, $OutRoot | Out-Null
$built = @{}
$summary = @()

foreach ($target in $Targets) {
    if ($Only.Count -gt 0 -and $Only -notcontains $target.Name) { continue }

    $files = @(Get-SourceFiles $Worktree $target.Root)
    if ($target.Extras) { $files += $target.Extras }
    $outDir = Join-Path (Join-Path $OutRoot $target.Name) $target.Name
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    $projectPath = New-OfflineProject $target $files $built
    $logPath = Join-Path $outDir ($target.Name + '.log')
    Write-Host ("BUILD {0} ({1} file(s))" -f $target.Name, $files.Count)
    $output = & dotnet build $projectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $exitCode = $LASTEXITCODE
    $output | Set-Content -Path $logPath -Encoding UTF8

    $diag = Read-Diagnostics $logPath $Worktree
    $dllPath = Join-Path $outDir ($target.Name + '.dll')
    if ($exitCode -eq 0 -and (Test-Path $dllPath)) { $built[$target.Name] = $dllPath }

    $oursWarnings = @($diag.Warnings | Where-Object { Test-Ours $_.File })
    $summary += [pscustomobject]@{
        Name = $target.Name
        Ok = ($exitCode -eq 0)
        Errors = $diag.Errors.Count
        Warnings = $diag.Warnings.Count
        OursWarnings = $oursWarnings.Count
    }

    Write-Host ("  {0}: errors={1} warnings={2} ours-warnings={3}" -f $target.Name,
        $diag.Errors.Count, $diag.Warnings.Count, $oursWarnings.Count)
    foreach ($errorItem in $diag.Errors) {
        Write-Host ("  ERROR {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
    }
    foreach ($warning in $oursWarnings) {
        Write-Host ("  WARN  {0}:{1} {2}: {3}" -f $warning.File, $warning.Line, $warning.Code, $warning.Message)
    }
}

$failed = @($summary | Where-Object { -not $_.Ok })
Write-Host ''
Write-Host ("RESULT: {0} assembled, {1} failed" -f $summary.Count, $failed.Count)
if ($failed.Count -gt 0) { exit 1 }
exit 0
