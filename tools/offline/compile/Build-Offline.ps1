<#
  Offline compile check for the UMA-zombies worktree (Windows PowerShell 5.1).

  Builds, with the .NET SDK's Roslyn and Unity's own reference assemblies, the eight
  assemblies touched by the uncommitted work -- once from the worktree ("ours") and once
  from HEAD ("baseline"). Nothing is written into A:\Zombera: Unity's generated csproj
  files are only READ as templates for TargetFramework / LangVersion / DefineConstants /
  NoWarn / references.

  Every path is a parameter. -Worktree defaults to the worktree this script lives in
  ($PSScriptRoot\..\..\..), so the same file works in any checkout. -LiveRoot is the
  Unity build-input checkout whose *.csproj and Library\ScriptAssemblies are read.

  Usage:
      powershell -File tools\offline\compile\Build-Offline.ps1
      powershell -File tools\offline\compile\Build-Offline.ps1 -Only ours
      powershell -File tools\offline\compile\Build-Offline.ps1 -Only all -KeepBaseline

  Output: tools\offline\compile\out\<label>\<assembly>.log / .errors.txt / .warnings.txt
          and a one-line verdict per assembly on the console.
  Exit:   0 when every "ours" assembly built, 1 otherwise.
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'ours', 'baseline')]
    [string]$Only = 'all',
    [switch]$KeepBaseline,
    # Defaults are applied after binding: $PSScriptRoot is not set yet while an advanced
    # script's parameter defaults are evaluated (Windows PowerShell 5.1).
    [string]$Worktree,
    [string]$LiveRoot = 'A:\Zombera',
    [string]$UnityManaged = 'C:\Program Files\Unity\Hub\Editor\6000.6.11f1\Editor\Data\Managed\UnityEngine'
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($Worktree)) { $Worktree = Join-Path $PSScriptRoot '..\..\..' }
$Worktree = (Resolve-Path -Path $Worktree).Path

# One build at a time: gen/, baseline/ and out/ are shared, so parallel agents would corrupt each other.
# Never released explicitly - process exit abandons it, and the next waiter takes it via AbandonedMutexException.
$compileMutex = New-Object System.Threading.Mutex($false, 'Global\ZomberaUmaZombiesOfflineCompile')
try { [void]$compileMutex.WaitOne([TimeSpan]::FromMinutes(20)) } catch [System.Threading.AbandonedMutexException] { }
$GenDir = Join-Path $PSScriptRoot 'gen'
$BaselineDir = Join-Path $PSScriptRoot 'baseline'
$OutRoot = Join-Path $PSScriptRoot 'out'

# NEVER compile against the live editor's ScriptAssemblies: Roslyn holds the DLLs open for the whole build, and Unity's
# own recompile then fails with "Copying the file failed: being used by another process" in whichever chat holds the editor.
# Reference a private snapshot instead, refreshed only when it is missing or older than the live folder's newest DLL.
$LiveScriptAssemblies = Join-Path $LiveRoot 'Library\ScriptAssemblies'
$ScriptAssemblies = Join-Path $PSScriptRoot 'script-assemblies-snapshot'
$liveNewest = Get-ChildItem $LiveScriptAssemblies -Filter *.dll -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
$snapNewest = Get-ChildItem $ScriptAssemblies -Filter *.dll -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if ($liveNewest -and (-not $snapNewest -or $snapNewest.LastWriteTimeUtc -lt $liveNewest.LastWriteTimeUtc)) {
    New-Item -ItemType Directory -Force -Path $ScriptAssemblies | Out-Null
    Copy-Item (Join-Path $LiveScriptAssemblies '*.dll') $ScriptAssemblies -Force
    Write-Host "script-assemblies snapshot refreshed from $LiveScriptAssemblies"
}

# The SDK's own MSBuild has no .NET Framework targeting pack. The net461 reference pack
# (NuGet cache) is used only so GetReferenceAssemblyPaths succeeds; NoStdLib=true makes the
# compiler consume Unity's v4.8-API mscorlib/System facades exactly as Unity's csproj does.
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

# Test asmdefs have no Unity csproj; they borrow an existing EditMode test csproj's
# engine/editor/nunit/TestRunner references and add their asmdef references by name.
$Targets = @(
    @{ Name = 'Zombera.Sim';             Template = 'Zombera.Sim.csproj';             Root = 'Assets\01_Game\00_Framework\Sim';       Asmdef = $null },
    @{ Name = 'Zombera.Core';            Template = 'Zombera.Core.csproj';            Root = 'Assets\01_Game\00_Framework\Core';      Asmdef = $null },
    @{ Name = 'Zombera.Gameplay';        Template = 'Zombera.Gameplay.csproj';        Root = 'Assets\01_Game';                       Asmdef = $null },
    @{ Name = 'Zombera.AI';              Template = 'Zombera.AI.csproj';              Root = 'Assets\01_Game\00_Framework\AI';       Asmdef = $null },
    @{ Name = 'Zombera.World.City';      Template = 'Zombera.World.City.csproj';      Root = 'Assets\01_Game\02_World\CityPipeline'; Asmdef = $null },
    @{ Name = 'Zombera.World';           Template = 'Zombera.World.csproj';           Root = 'Assets\01_Game\02_World';              Asmdef = $null },
    @{ Name = 'Zombera.World.City.Editor'; Template = 'Zombera.World.City.Editor.csproj'; Root = 'Assets\Editor\CityPipeline'; Asmdef = $null },
    @{ Name = 'Zombera.Editor';          Template = 'Zombera.Editor.csproj';          Root = 'Assets\Editor';                        Asmdef = $null },
    @{ Name = 'Zombera.Tests.Outbreak';  Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\EditMode\Outbreak';  Asmdef = 'Zombera.Tests.Outbreak' },
    @{ Name = 'Zombera.Tests.Traffic';   Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\EditMode\Traffic';   Asmdef = 'Zombera.Tests.Traffic' },
    @{ Name = 'Zombera.Tests.Save';      Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\EditMode\Save';      Asmdef = 'Zombera.Tests.Save' },
    @{ Name = 'Zombera.Tests.Skills';    Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\EditMode\Skills';    Asmdef = 'Zombera.Tests.Skills' },
    @{ Name = 'Zombera.Tests.Population'; Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\EditMode\Population'; Asmdef = 'Zombera.Tests.Population' },
    @{ Name = 'Zombera.Tests.WorldSessionLoad'; Template = 'Zombera.Tests.BathroomLayout.csproj'; Root = 'Assets\Tests\Editor\WorldSessionLoad'; Asmdef = 'Zombera.Tests.WorldSessionLoad' }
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

    # Existing Reference: retarget it (a freshly built dependency beats ScriptAssemblies).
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

    # Type-checking only: do not copy every reference DLL into each output folder.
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
        [string]$Label,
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
    $projectDir = Join-Path (Join-Path $GenDir $Label) $projectName
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null

    Set-ProjectProperty $doc $ns 'AssemblyName' $projectName
    Set-ProjectProperty $doc $ns 'RootNamespace' $projectName
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' ((Join-Path (Join-Path $OutRoot $Label) $projectName).TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'

    # The Unity source generators are not needed to type-check and may not load in the SDK Roslyn.
    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    # Remove the template's explicit compile list, old project references and old outputs.
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) {
            $dependencyNames += $nameNode.InnerText
        } else {
            $include = [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include'))
            $dependencyNames += $include
        }
        [void]$node.ParentNode.RemoveChild($node)
    }

    # Type-checking only: no reference needs to be copied next to the output.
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

    # asmdef references for the two new test assemblies (the borrowed test csproj only
    # carries engine/editor/nunit/TestRunner references and its own project references).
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

    # A target that was built earlier in this run must be consumed from this run, not
    # from the live editor's ScriptAssemblies snapshot.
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

function Convert-ToRelative {
    param([string]$Path, [string]$Root)
    if ($Path.StartsWith($Root, [System.StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($Root.Length).TrimStart('\', '/')
    }
    return $Path
}

function Read-Diagnostics {
    param([string]$LogPath, [string]$WorkspaceRoot)

    $errors = @()
    $warnings = @()
    if (-not (Test-Path $LogPath)) { return @{ Errors = $errors; Warnings = $warnings } }

    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $seen = @{}
    foreach ($line in Get-Content $LogPath) {
        $match = [regex]::Match($line, $pattern)
        if (-not $match.Success) { continue }
        $entry = [pscustomobject]@{
            Code    = $match.Groups['code'].Value
            File    = Convert-ToRelative $match.Groups['file'].Value $WorkspaceRoot
            Line    = [int]$match.Groups['line'].Value
            Message = $match.Groups['message'].Value.Trim()
        }
        # MSBuild prints each diagnostic inline and again in its summary; count it once.
        $key = "$($entry.Code)|$($entry.File)|$($entry.Line)|$($entry.Message)"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        if ($match.Groups['kind'].Value -eq 'error') { $errors += $entry } else { $warnings += $entry }
    }
    return @{ Errors = $errors; Warnings = $warnings }
}

function Write-DiagnosticFile {
    param([string]$Path, $Items)
    if ($Items.Count -eq 0) {
        Set-Content -Path $Path -Value '' -Encoding UTF8
        return
    }
    $lines = $Items | ForEach-Object { "$($_.File):$($_.Line) $($_.Code): $($_.Message)" }
    Set-Content -Path $Path -Value $lines -Encoding UTF8
}

function Get-ErrorKey {
    param($Error)
    return "$($Error.Code)|$($Error.File)|$($Error.Message)"
}

function Invoke-AssemblyBuild {
    param([hashtable]$Target, [string]$Label, [string]$WorkspaceRoot, [hashtable]$BuiltDlls)

    $files = Get-SourceFiles $WorkspaceRoot $Target.Root
    $outDir = Join-Path (Join-Path $OutRoot $Label) $Target.Name
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    if ($files.Count -eq 0) {
        return [pscustomobject]@{
            Name = $Target.Name; Label = $Label; Skipped = $true; Ok = $true
            ErrorCount = 0; Errors = @(); Warnings = @(); Log = $null
        }
    }

    $projectPath = New-OfflineProject $Target $Label $WorkspaceRoot $files $BuiltDlls
    $logPath = Join-Path $outDir ($Target.Name + '.log')
    $output = & dotnet build $projectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $exitCode = $LASTEXITCODE
    $output | Set-Content -Path $logPath -Encoding UTF8

    $diag = Read-Diagnostics $logPath $WorkspaceRoot
    $dllPath = Join-Path $outDir ($Target.Name + '.dll')
    if ($exitCode -eq 0 -and (Test-Path $dllPath)) { $BuiltDlls[$Target.Name] = $dllPath }

    Write-DiagnosticFile (Join-Path $outDir ($Target.Name + '.errors.txt')) $diag.Errors
    Write-DiagnosticFile (Join-Path $outDir ($Target.Name + '.warnings.txt')) $diag.Warnings

    return [pscustomobject]@{
        Name = $Target.Name; Label = $Label; Skipped = $false; Ok = ($exitCode -eq 0)
        ErrorCount = $diag.Errors.Count; Errors = $diag.Errors; Warnings = $diag.Warnings; Log = $logPath
    }
}

function Invoke-Label {
    param([string]$Label, [string]$WorkspaceRoot)

    $results = @()
    $built = @{}
    foreach ($target in $Targets) {
        $result = Invoke-AssemblyBuild $target $Label $WorkspaceRoot $built
        $results += $result
        if ($result.Skipped) {
            Write-Host ("{0,-8} {1,-24} n/a (no sources at HEAD)" -f $Label.ToUpper(), $target.Name)
        } elseif ($result.Ok) {
            Write-Host ("{0,-8} {1,-24} OK" -f $Label.ToUpper(), $target.Name)
        } else {
            Write-Host ("{0,-8} {1,-24} FAIL ({2} error(s))" -f $Label.ToUpper(), $target.Name, $result.ErrorCount)
        }
    }
    return $results
}

function Update-Baseline {
    if ($KeepBaseline -and (Test-Path (Join-Path $BaselineDir '.prepared'))) { return }

    if (Test-Path $BaselineDir) {
        $resolved = (Resolve-Path $BaselineDir).Path
        if ($resolved -ne $BaselineDir.TrimEnd('\')) { throw "Refusing to remove unexpected baseline path: $resolved" }
        Remove-Item -Recurse -Force $BaselineDir
    }
    New-Item -ItemType Directory -Force -Path $BaselineDir | Out-Null

    # Only sources and asmdefs are needed; archiving the whole folders pulls ~1.5 GB of assets.
    $archive = Join-Path $BaselineDir 'baseline.tar'
    $specs = @(
        ':(glob)Assets/01_Game/**/*.cs', ':(glob)Assets/01_Game/**/*.asmdef',
        ':(glob)Assets/Editor/**/*.cs', ':(glob)Assets/Editor/**/*.asmdef',
        ':(glob)Assets/Tests/**/*.cs', ':(glob)Assets/Tests/**/*.asmdef'
    )
    & git -C $Worktree archive --format=tar -o $archive HEAD -- $specs
    if ($LASTEXITCODE -ne 0) { throw 'git archive HEAD failed for the baseline.' }
    # Git's MSYS tar shadows the Windows bsdtar on PATH and cannot read an "A:\..." path.
    $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
    if (-not (Test-Path $tar)) { $tar = 'tar' }
    & $tar -xf $archive -C $BaselineDir
    if ($LASTEXITCODE -ne 0) { throw 'tar extraction of the baseline archive failed.' }
    Remove-Item -Force $archive
    Set-Content -Path (Join-Path $BaselineDir '.prepared') -Value (Get-Date -Format o) -Encoding UTF8
}

# ---------------------------------------------------------------------------

New-Item -ItemType Directory -Force -Path $GenDir | Out-Null
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

$baselineResults = @()
$oursResults = @()

if ($Only -eq 'all' -or $Only -eq 'baseline') {
    Update-Baseline
    $baselineResults = Invoke-Label 'baseline' $BaselineDir
}

if ($Only -eq 'all' -or $Only -eq 'ours') {
    $oursResults = Invoke-Label 'ours' $Worktree
}

if ($baselineResults.Count -gt 0 -and $oursResults.Count -gt 0) {
    $baselineKeys = @{}
    foreach ($result in $baselineResults) {
        foreach ($errorItem in $result.Errors) { $baselineKeys[(Get-ErrorKey $errorItem)] = $true }
    }

    $newErrors = @()
    $knownErrors = @()
    foreach ($result in $oursResults) {
        foreach ($errorItem in $result.Errors) {
            if ($baselineKeys.ContainsKey((Get-ErrorKey $errorItem))) { $knownErrors += $errorItem }
            else { $newErrors += $errorItem }
        }
    }

    Write-Host ''
    Write-Host ("ours-only errors: {0}   also-in-baseline errors: {1}" -f $newErrors.Count, $knownErrors.Count)

    if ($newErrors.Count -gt 0) {
        Write-Host '--- ours-only errors ---'
        foreach ($errorItem in $newErrors) {
            Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
        }
    }

    $baselineOnly = @()
    $oursKeys = @{}
    foreach ($result in $oursResults) {
        foreach ($errorItem in $result.Errors) { $oursKeys[(Get-ErrorKey $errorItem)] = $true }
    }
    foreach ($result in $baselineResults) {
        foreach ($errorItem in $result.Errors) {
            if (-not $oursKeys.ContainsKey((Get-ErrorKey $errorItem))) { $baselineOnly += $errorItem }
        }
    }
    if ($baselineOnly.Count -gt 0) {
        Write-Host ("baseline-only errors (fixed by the work, or harness): {0}" -f $baselineOnly.Count)
    }
} elseif ($oursResults.Count -gt 0) {
    $allErrors = @()
    foreach ($result in $oursResults) { $allErrors += $result.Errors }
    if ($allErrors.Count -gt 0) {
        Write-Host '--- ours errors (no baseline run) ---'
        foreach ($errorItem in $allErrors) {
            Write-Host ("  {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
        }
    }
}

# The harness verdict is about "ours": a baseline failure is information, not the result.
if ($Only -eq 'baseline') { exit 0 }

$oursFailed = @($oursResults | Where-Object { -not $_.Skipped -and -not $_.Ok })
if ($oursFailed.Count -gt 0) {
    Write-Host ''
    Write-Host ("compile FAIL: {0} assembly/assemblies did not build" -f $oursFailed.Count)
    exit 1
}

exit 0
