<#
  C3 adapter compile check (Windows PowerShell 5.1).

  Build-Offline.ps1 covers Zombera.Gameplay against a snapshot of the LIVE Zombera.Core, so it
  cannot see this branch's new Core types. This script builds the touched assemblies in dependency
  order from THIS worktree's sources:

      Zombera.Core -> Zombera.Gameplay -> Zombera.UI / Zombera.Save -> Zombera.Tests.Crafting

  It reuses Unity's own generated csproj as a template for TargetFramework / LangVersion /
  DefineConstants / warnings / engine references, exactly like tools/offline/compile/Build-Offline.ps1.
  Nothing is written into A:\Zombera; generated projects/output live under this folder.

  Usage:
      powershell -File tools\offline-crafting\Compile-Adapters.ps1
      powershell -File tools\offline-crafting\Compile-Adapters.ps1 -Worktree <path>

  Output: tools\offline-crafting\compile\out\<assembly>.log / .errors.txt
  Exit:   0 when every assembly built, 1 otherwise.
#>
[CmdletBinding()]
param(
    [string]$Worktree,
    [string]$LiveRoot = 'A:\Zombera',
    [string]$UnityManaged = 'C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\Managed\UnityEngine'
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Worktree)) { $Worktree = Join-Path $PSScriptRoot '..\..' }
$Worktree = (Resolve-Path -Path $Worktree).Path

# One build at a time inside this folder; Build-Offline has its own mutex and its own directories.
$compileMutex = New-Object System.Threading.Mutex($false, 'Global\ZomberaCraftingAdaptersCompile')
try { [void]$compileMutex.WaitOne([TimeSpan]::FromMinutes(20)) } catch [System.Threading.AbandonedMutexException] { }

$GenDir = Join-Path $PSScriptRoot 'compile\gen'
$OutRoot = Join-Path $PSScriptRoot 'compile\out'
$ScriptAssemblies = Join-Path $PSScriptRoot 'compile\script-assemblies-snapshot'

# Never hold the live editor's ScriptAssemblies open while Roslyn builds: use a private snapshot.
$LiveScriptAssemblies = Join-Path $LiveRoot 'Library\ScriptAssemblies'
$liveNewest = Get-ChildItem $LiveScriptAssemblies -Filter *.dll -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
$snapNewest = Get-ChildItem $ScriptAssemblies -Filter *.dll -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if ($liveNewest -and (-not $snapNewest -or $snapNewest.LastWriteTimeUtc -lt $liveNewest.LastWriteTimeUtc)) {
    New-Item -ItemType Directory -Force -Path $ScriptAssemblies | Out-Null
    Copy-Item (Join-Path $LiveScriptAssemblies '*.dll') $ScriptAssemblies -Force
    Write-Host "script-assemblies snapshot refreshed from $LiveScriptAssemblies"
}

# net461 reference pack: only so GetReferenceAssemblyPaths succeeds; NoStdLib=true uses Unity's facades.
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
    throw 'net461 reference assemblies not found in the NuGet cache (microsoft.netframework.referenceassemblies.net461).'
}

$Targets = @(
    @{ Name = 'Zombera.Core';          Template = 'Zombera.Core.csproj';               Root = 'Assets\01_Game\00_Framework\Core'; Asmdef = $null },
    @{ Name = 'Zombera.Gameplay';      Template = 'Zombera.Gameplay.csproj';           Root = 'Assets\01_Game';                   Asmdef = $null },
    @{ Name = 'Zombera.UI';            Template = 'Zombera.UI.csproj';                 Root = 'Assets\01_Game\08_UI';             Asmdef = $null },
    @{ Name = 'Zombera.Save';          Template = 'Zombera.Save.csproj';               Root = 'Assets\01_Game\09_SaveSystem';     Asmdef = $null },
    @{ Name = 'Zombera.Tests.Crafting'; Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\EditMode\Crafting'; Asmdef = 'Zombera.Tests.Crafting' }
)

$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'

function Get-SourceFiles {
    param([string]$WorkspaceRoot, [string]$RelativeRoot)

    $absRoot = Join-Path $WorkspaceRoot $RelativeRoot
    if (-not (Test-Path $absRoot)) { return @() }
    $absRoot = (Resolve-Path $absRoot).Path

    # Every nearer asmdef owns its folder, so this assembly does not compile it.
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
    param(
        [hashtable]$Target,
        [string]$WorkspaceRoot,
        [string[]]$Files,
        [hashtable]$BuiltDlls
    )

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
    Set-ProjectProperty $doc $ns 'OutputPath' ((Join-Path $OutRoot $projectName).TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) {
            $dependencyNames += $nameNode.InnerText
        } else {
            $dependencyNames += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include'))
        }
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
        $asmdefPath = Join-Path (Join-Path $WorkspaceRoot $Target.Root) ($Target.Asmdef + '.asmdef')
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

    $errors = @()
    if (-not (Test-Path $LogPath)) { return $errors }

    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $seen = @{}
    foreach ($line in Get-Content $LogPath) {
        $match = [regex]::Match($line, $pattern)
        if (-not $match.Success -or $match.Groups['kind'].Value -ne 'error') { continue }
        $file = $match.Groups['file'].Value
        if ($file.StartsWith($WorkspaceRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            $file = $file.Substring($WorkspaceRoot.Length).TrimStart('\', '/')
        }
        $entry = [pscustomobject]@{
            Code    = $match.Groups['code'].Value
            File    = $file
            Line    = [int]$match.Groups['line'].Value
            Message = $match.Groups['message'].Value.Trim()
        }
        $key = "$($entry.Code)|$($entry.File)|$($entry.Line)|$($entry.Message)"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $errors += $entry
    }
    return $errors
}

function Invoke-AssemblyBuild {
    param([hashtable]$Target, [hashtable]$BuiltDlls)

    $files = Get-SourceFiles $Worktree $Target.Root
    $outDir = Join-Path $OutRoot $Target.Name
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    if ($files.Count -eq 0) {
        return [pscustomobject]@{ Name = $Target.Name; Ok = $true; Skipped = $true; ErrorCount = 0; Errors = @() }
    }

    $projectPath = New-OfflineProject $Target $Worktree $files $BuiltDlls
    $logPath = Join-Path $outDir ($Target.Name + '.log')
    $output = & dotnet build $projectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $exitCode = $LASTEXITCODE
    $output | Set-Content -Path $logPath -Encoding UTF8

    $errors = @(Read-Diagnostics $logPath $Worktree)
    $dllPath = Join-Path $outDir ($Target.Name + '.dll')
    if ($exitCode -eq 0 -and (Test-Path $dllPath)) { $BuiltDlls[$Target.Name] = $dllPath }

    $errorLines = if ($errors.Count -eq 0) { '' } else { $errors | ForEach-Object { "$($_.File):$($_.Line) $($_.Code): $($_.Message)" } }
    Set-Content -Path (Join-Path $outDir ($Target.Name + '.errors.txt')) -Value $errorLines -Encoding UTF8

    return [pscustomobject]@{
        Name = $Target.Name
        Ok = ($exitCode -eq 0)
        Skipped = $false
        ErrorCount = $errors.Count
        Errors = $errors
        Log = $logPath
    }
}

# ---------------------------------------------------------------------------

New-Item -ItemType Directory -Force -Path $GenDir | Out-Null
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

$built = @{}
$results = @()
foreach ($target in $Targets) {
    $result = Invoke-AssemblyBuild $target $built
    $results += $result
    if ($result.Skipped) {
        Write-Host ("{0,-26} n/a (no sources)" -f $target.Name)
    } elseif ($result.Ok) {
        Write-Host ("{0,-26} OK" -f $target.Name)
    } else {
        Write-Host ("{0,-26} FAIL ({1} error(s))" -f $target.Name, $result.ErrorCount)
        foreach ($errorItem in $result.Errors) {
            Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
        }
    }
}

Write-Host ''
$failed = @($results | Where-Object { -not $_.Skipped -and -not $_.Ok })
if ($failed.Count -gt 0) {
    Write-Host ("compile FAIL: {0} assembly/assemblies did not build" -f $failed.Count) -ForegroundColor Red
    exit 1
}

Write-Host 'compile PASS: every adapter assembly built' -ForegroundColor Green
exit 0
