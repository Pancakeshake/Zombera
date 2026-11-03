#requires -Version 5.1
<#
    Asmdef-strict reference resolver for the offline SFX harness.

    Unity gives an assembly exactly the references its .asmdef lists (plus the engine/editor
    references every build gets). Run-All.ps1's hand-written csproj reference lists do not, which
    is why a missing asmdef reference (e.g. Zombera.Core on Zombera.Tests.Audio) stayed invisible.

    New-AsmdefStrictProjects parses the four audio .asmdef files from the stage/snapshot tree and
    generates one strict csproj per assembly under tools\offline-sfx\compile\asmdef\<slot>\:
      (a) each listed reference: a stage-built audio assembly when it is one of the four, else
          Library\ScriptAssemblies\<name>.dll, failing loudly when that DLL is absent;
      (b) precompiledReferences when overrideReferences=true;
      (c) the Unity engine (+ editor only for an editor assembly) and netstandard references;
      (d) UnityEditor DLLs only when includePlatforms is ["Editor"] or the asmdef sits in an
          Editor folder;
      (e) UnityEngine.TestRunner / UnityEditor.TestRunner when listed (they resolve like any other
          Library\ScriptAssemblies DLL).
    A "GUID:<guid>" reference is resolved through the referenced .asmdef.meta guid. Transitive
    references are never added - Unity does not add them either.

    Dot-sourced by Run-All.ps1. Invoke directly with -SelfTest to exercise GUID resolution.
#>
[CmdletBinding()]
param(
    [switch]$SelfTest,
    [string]$SelfTestRepoRoot = ''
)

$script:AudioAssemblyProjects = [ordered]@{
    'Zombera.Audio' = [pscustomobject]@{
        Slot = 'runtime'
        AssemblyName = 'Zombera.Audio'
        RootNamespace = 'Zombera.Audio'
        SourceFolder = 'Assets\01_Game\00_Framework\Audio'
        OutputFolder = 'runtime'
        ExtraCompile = @()
        IsTest = $false
    }
    'Zombera.Audio.Bridges' = [pscustomobject]@{
        Slot = 'bridges'
        AssemblyName = 'Zombera.Audio.Bridges'
        RootNamespace = 'Zombera.Audio'
        SourceFolder = 'Assets\01_Game\00_Framework\Audio\Bridges'
        OutputFolder = 'bridges'
        ExtraCompile = @()
        IsTest = $false
    }
    'Zombera.Editor.Audio' = [pscustomobject]@{
        Slot = 'editor'
        AssemblyName = 'Zombera.Editor.Audio'
        RootNamespace = 'Zombera.Editor.Audio'
        SourceFolder = 'Assets\Editor\Audio'
        OutputFolder = 'editor'
        ExtraCompile = @()
        IsTest = $false
    }
    'Zombera.Tests.Audio' = [pscustomobject]@{
        Slot = 'tests'
        AssemblyName = 'Zombera.Audio.Tests'
        RootNamespace = 'Zombera.Audio.Tests'
        SourceFolder = 'Assets\Tests\EditMode\Audio'
        OutputFolder = 'tests'
        ExtraCompile = @()
        IsTest = $true
    }
}

function Get-AsmdefIndex {
    param([Parameter(Mandatory)][string]$StageRoot)

    $byName = @{}
    $byGuid = @{}
    $roots = @(
        (Join-Path $StageRoot 'Assets'),
        (Join-Path $StageRoot 'Packages'),
        (Join-Path $StageRoot 'Library\PackageCache')
    )
    foreach ($root in $roots) {
        if (-not (Test-Path -LiteralPath $root)) { continue }
        foreach ($file in @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.asmdef' -ErrorAction SilentlyContinue)) {
            $json = $null
            try { $json = Get-Content -LiteralPath $file.FullName -Raw | ConvertFrom-Json } catch { continue }
            if (-not $json -or -not $json.name) { continue }
            $guid = ''
            $meta = $file.FullName + '.meta'
            if (Test-Path -LiteralPath $meta) {
                $match = [regex]::Match([System.IO.File]::ReadAllText($meta), '(?m)^guid:\s*([0-9a-fA-F]{32})')
                if ($match.Success) { $guid = $match.Groups[1].Value.ToLowerInvariant() }
            }
            $entry = [pscustomobject]@{ Name = [string]$json.name; Path = $file.FullName; Guid = $guid; Json = $json }
            if (-not $byName.ContainsKey($entry.Name)) { $byName[$entry.Name] = $entry }
            if ($guid -and -not $byGuid.ContainsKey($guid)) { $byGuid[$guid] = $entry.Name }
        }
    }
    return [pscustomobject]@{ ByName = $byName; ByGuid = $byGuid }
}

function Resolve-AsmdefRefName {
    param(
        [Parameter(Mandatory)][string]$Reference,
        [Parameter(Mandatory)]$Index
    )

    $value = $Reference.Trim()
    if ($value.StartsWith('GUID:', [StringComparison]::OrdinalIgnoreCase)) {
        $guid = $value.Substring(5).Trim().ToLowerInvariant()
        if (-not $Index.ByGuid.ContainsKey($guid)) {
            throw "asmdef reference '$Reference' has no matching .asmdef.meta guid in the stage tree"
        }
        return [string]$Index.ByGuid[$guid]
    }
    return $value
}

function Get-UnityReferenceFiles {
    param(
        [Parameter(Mandatory)][string]$UnityDataRoot,
        [Parameter(Mandatory)][bool]$IncludeEditor
    )

    $managed = Join-Path $UnityDataRoot 'Managed'
    $engineDir = Join-Path $managed 'UnityEngine'
    if (-not (Test-Path -LiteralPath $engineDir)) { throw "Unity managed folder missing: $engineDir" }

    $files = New-Object 'System.Collections.Generic.List[string]'
    # Do not add Managed\UnityEngine.dll: it re-declares every type the module DLLs define
    # (CS0433 against UnityEngine.CoreModule). Unity compiles against the modules.
    foreach ($file in @(Get-ChildItem -LiteralPath $engineDir -Filter 'UnityEngine.*.dll')) { $files.Add($file.FullName) }
    if ($IncludeEditor) {
        foreach ($file in @(Get-ChildItem -LiteralPath $engineDir -Filter 'UnityEditor.*.dll')) { $files.Add($file.FullName) }
        # Managed\UnityEditor.dll is a legacy facade that re-declares UnityEditor.CoreModule's types
        # (CS0433); the editor modules are the reference set Unity itself compiles against.
    }

    $netstandard = Join-Path $UnityDataRoot 'NetStandard\ref\2.1.0\netstandard.dll'
    if (Test-Path -LiteralPath $netstandard) { $files.Add($netstandard) }
    return @($files | Sort-Object -Unique)
}

function Resolve-PrecompiledReference {
    param(
        [Parameter(Mandatory)][string]$FileName,
        [Parameter(Mandatory)][string]$RepoRootPath
    )

    if ($FileName -ieq 'nunit.framework.dll') {
        # The test csproj restores NUnit from NuGet (NUnitLite 3.14 needs the 3.14 framework); the
        # Unity package cache carries a 3.5 custom build and must not be mixed with it. Use the same
        # netstandard2.0 asset NuGet resolves, so this is one reference, not two.
        $nuget = Join-Path $env:USERPROFILE '.nuget\packages\nunit'
        if (Test-Path -LiteralPath $nuget) {
            $versions = @(Get-ChildItem -LiteralPath $nuget -Directory |
                Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'lib\netstandard2.0\nunit.framework.dll') } |
                Sort-Object { try { [version]$_.Name } catch { [version]'0.0' } } -Descending)
            if ($versions.Count -gt 0) {
                return (Join-Path $versions[0].FullName 'lib\netstandard2.0\nunit.framework.dll')
            }
        }
    }

    throw ("precompiledReferences entry '$FileName' could not be resolved: no matching DLL in the NuGet cache" +
        " and no Library\ScriptAssemblies copy")
}

function Test-AsmdefIsEditor {
    param($Entry)

    $platforms = @($Entry.Json.includePlatforms)
    if ($platforms.Count -eq 1 -and [string]$platforms[0] -eq 'Editor') { return $true }
    return ($Entry.Path -match '[\\/]Editor[\\/]')
}

function New-StrictProjectXml {
    param(
        [Parameter(Mandatory)]$Plan,
        [Parameter(Mandatory)][string]$BuildRoot,
        [Parameter(Mandatory)][string]$CompileRoot
    )

    $meta = $Plan.Meta
    $outDir = Join-Path (Join-Path $BuildRoot 'strict') $meta.OutputFolder
    $compile = New-Object 'System.Collections.Generic.List[string]'
    $compile.Add((Join-Path (Join-Path $Plan.StageRoot $meta.SourceFolder) '*.cs'))
    foreach ($extra in @($Plan.ExtraCompile)) {
        if (-not [string]::IsNullOrWhiteSpace([string]$extra)) { $compile.Add([string]$extra) }
    }
    if ($meta.IsTest) { $compile.Add((Join-Path $CompileRoot 'tests\Runner.cs')) }

    $private = if ($meta.IsTest) { 'true' } else { 'false' }
    $sb = New-Object System.Text.StringBuilder
    [void]$sb.AppendLine('<Project Sdk="Microsoft.NET.Sdk">')
    [void]$sb.AppendLine()
    [void]$sb.AppendLine('  <!-- Generated by tools\offline-sfx\Asmdef-Strict.ps1 from ' + [System.Security.SecurityElement]::Escape($Plan.AsmdefPath) + ' -->')
    [void]$sb.AppendLine('  <PropertyGroup>')
    [void]$sb.AppendLine('    <TargetFramework>net10.0</TargetFramework>')
    [void]$sb.AppendLine('    <LangVersion>latest</LangVersion>')
    [void]$sb.AppendLine('    <Nullable>disable</Nullable>')
    [void]$sb.AppendLine('    <ImplicitUsings>disable</ImplicitUsings>')
    [void]$sb.AppendLine('    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>')
    [void]$sb.AppendLine('    <AssemblyName>' + [System.Security.SecurityElement]::Escape($meta.AssemblyName) + '</AssemblyName>')
    [void]$sb.AppendLine('    <RootNamespace>' + [System.Security.SecurityElement]::Escape($meta.RootNamespace) + '</RootNamespace>')
    [void]$sb.AppendLine('    <GenerateAssemblyInfo>false</GenerateAssemblyInfo>')
    [void]$sb.AppendLine('    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>')
    if ($meta.IsTest) {
        [void]$sb.AppendLine('    <OutputType>Exe</OutputType>')
    }
    [void]$sb.AppendLine('    <OutputPath>' + [System.Security.SecurityElement]::Escape($outDir) + '\</OutputPath>')
    [void]$sb.AppendLine('  </PropertyGroup>')
    [void]$sb.AppendLine()
    [void]$sb.AppendLine('  <ItemGroup>')
    foreach ($item in $compile) {
        [void]$sb.AppendLine('    <Compile Include="' + [System.Security.SecurityElement]::Escape($item) + '" />')
    }
    [void]$sb.AppendLine('  </ItemGroup>')

    if ($meta.IsTest) {
        [void]$sb.AppendLine()
        [void]$sb.AppendLine('  <ItemGroup>')
        [void]$sb.AppendLine('    <PackageReference Include="NUnit" Version="3.14.0" />')
        [void]$sb.AppendLine('    <PackageReference Include="NUnitLite" Version="3.14.0" />')
        [void]$sb.AppendLine('  </ItemGroup>')
    }

    if ($Plan.ProjectRefs.Count -gt 0) {
        [void]$sb.AppendLine()
        [void]$sb.AppendLine('  <ItemGroup>')
        foreach ($reference in $Plan.ProjectRefs) {
            [void]$sb.AppendLine('    <ProjectReference Include="' + [System.Security.SecurityElement]::Escape($reference) + '" />')
        }
        [void]$sb.AppendLine('  </ItemGroup>')
    }

    $refs = New-Object 'System.Collections.Generic.List[object]'
    foreach ($path in $Plan.ExternalRefs) { $refs.Add([pscustomobject]@{ Name = [System.IO.Path]::GetFileNameWithoutExtension($path); Path = $path }) }
    foreach ($path in $Plan.PrecompiledRefs) { $refs.Add([pscustomobject]@{ Name = [System.IO.Path]::GetFileNameWithoutExtension($path); Path = $path }) }
    foreach ($path in $Plan.EngineRefs) { $refs.Add([pscustomobject]@{ Name = [System.IO.Path]::GetFileNameWithoutExtension($path); Path = $path }) }

    if ($refs.Count -gt 0) {
        [void]$sb.AppendLine()
        [void]$sb.AppendLine('  <ItemGroup>')
        foreach ($reference in $refs) {
            [void]$sb.AppendLine('    <Reference Include="' + [System.Security.SecurityElement]::Escape($reference.Name) + '">')
            [void]$sb.AppendLine('      <HintPath>' + [System.Security.SecurityElement]::Escape($reference.Path) + '</HintPath>')
            [void]$sb.AppendLine('      <Private>' + $private + '</Private>')
            [void]$sb.AppendLine('    </Reference>')
        }
        [void]$sb.AppendLine('  </ItemGroup>')
    }

    [void]$sb.AppendLine()
    [void]$sb.AppendLine('</Project>')
    return $sb.ToString()
}

function New-AsmdefStrictProjects {
    <#
        Resolve every audio assembly's references from its own .asmdef and write a strict csproj
        for it. Returns one plan object per assembly (runtime, bridges, editor, tests).
    #>
    param(
        [Parameter(Mandatory)][string]$StageRoot,
        [Parameter(Mandatory)][string]$RepoRootPath,
        [Parameter(Mandatory)][string]$CompileRoot,
        [Parameter(Mandatory)][string]$BuildRoot,
        [Parameter(Mandatory)][string]$UnityDataRoot,
        [hashtable]$ExtraCompileByAssembly = @{}
    )

    $index = Get-AsmdefIndex -StageRoot $StageRoot
    $scriptAssemblies = Join-Path $RepoRootPath 'Library\ScriptAssemblies'
    $generatedRoot = Join-Path $CompileRoot 'asmdef'
    New-Item -ItemType Directory -Force -Path $generatedRoot | Out-Null

    $plans = @()
    foreach ($asmdefName in $script:AudioAssemblyProjects.Keys) {
        $meta = $script:AudioAssemblyProjects[$asmdefName]
        if (-not $index.ByName.ContainsKey($asmdefName)) {
            throw "asmdef-strict: $asmdefName.asmdef was not found under $StageRoot\Assets; every stage tree must carry all four audio asmdefs"
        }
        $entry = $index.ByName[$asmdefName]
        $isEditor = Test-AsmdefIsEditor -Entry $entry

        $projectNames = @()
        $externalRefs = @()
        foreach ($raw in @($entry.Json.references)) {
            if ([string]::IsNullOrWhiteSpace([string]$raw)) { continue }
            $name = Resolve-AsmdefRefName -Reference ([string]$raw) -Index $index
            if ($script:AudioAssemblyProjects.Contains($name)) {
                if ($name -eq $asmdefName) { throw "asmdef-strict: $asmdefName references itself" }
                $projectNames += $name
                continue
            }
            $dll = Join-Path $scriptAssemblies ($name + '.dll')
            if (-not (Test-Path -LiteralPath $dll)) {
                throw ("asmdef-strict: $asmdefName lists '$name', which is not one of the four audio assemblies," +
                    " and Library\ScriptAssemblies\$name.dll is missing")
            }
            $externalRefs += $dll
        }

        $precompiled = @()
        if ($entry.Json.overrideReferences -eq $true) {
            foreach ($raw in @($entry.Json.precompiledReferences)) {
                if ([string]::IsNullOrWhiteSpace([string]$raw)) { continue }
                $precompiled += Resolve-PrecompiledReference -FileName ([string]$raw).Trim() -RepoRootPath $RepoRootPath
            }
        }

        $slotDir = Join-Path $generatedRoot $meta.Slot
        New-Item -ItemType Directory -Force -Path $slotDir | Out-Null
        $plans += [pscustomobject]@{
            Name = $asmdefName
            Meta = $meta
            StageRoot = $StageRoot
            AsmdefPath = $entry.Path
            IsEditor = $isEditor
            ProjectNames = @($projectNames | Select-Object -Unique)
            ProjectPath = (Join-Path $slotDir ($meta.AssemblyName + '.strict.csproj'))
            ProjectRefs = @()
            ExternalRefs = @($externalRefs | Select-Object -Unique)
            PrecompiledRefs = @($precompiled | Select-Object -Unique)
            ExtraCompile = @($ExtraCompileByAssembly[$asmdefName] |
                Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) })
            EngineRefs = @(Get-UnityReferenceFiles -UnityDataRoot $UnityDataRoot -IncludeEditor $isEditor)
        }
    }

    $byName = @{}
    foreach ($plan in $plans) { $byName[$plan.Name] = $plan }
    foreach ($plan in $plans) {
        $plan.ProjectRefs = @($plan.ProjectNames | ForEach-Object { $byName[$_].ProjectPath })
        $xml = New-StrictProjectXml -Plan $plan -BuildRoot $BuildRoot -CompileRoot $CompileRoot
        [System.IO.File]::WriteAllText($plan.ProjectPath, $xml, (New-Object System.Text.UTF8Encoding($false)))
    }

    $resolvedPath = Join-Path (Join-Path $BuildRoot 'asmdef') 'resolved-references.txt'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $resolvedPath) | Out-Null
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $lines.Add('# asmdef-strict resolved references (stage root: ' + $StageRoot + ')')
    foreach ($plan in $plans) {
        $lines.Add(('[{0}] editor={1} asmdef={2}' -f $plan.Name, $plan.IsEditor, $plan.AsmdefPath))
        $lines.Add('  projectRefs=' + ($plan.ProjectNames -join ','))
        $lines.Add('  external=' + (($plan.ExternalRefs | ForEach-Object { [System.IO.Path]::GetFileName($_) }) -join ','))
        $lines.Add('  precompiled=' + (($plan.PrecompiledRefs | ForEach-Object { [System.IO.Path]::GetFileName($_) }) -join ','))
        $lines.Add('  engine=' + $plan.EngineRefs.Count + ' dlls' + $(if ($plan.IsEditor) { ' (incl. UnityEditor)' } else { '' }))
        $lines.Add('  project=' + $plan.ProjectPath)
    }
    [System.IO.File]::WriteAllLines($resolvedPath, $lines, (New-Object System.Text.UTF8Encoding($false)))
    return $plans
}

function Invoke-AsmdefStrictSelfTest {
    param([Parameter(Mandatory)][string]$RepoRootPath)

    $root = Join-Path $RepoRootPath 'artifacts\sfx\runs\asmdef-strict\selftest'
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
    $assets = Join-Path $root 'Assets'
    New-Item -ItemType Directory -Force -Path (Join-Path $assets 'A'), (Join-Path $assets 'B') | Out-Null
    $aGuid = '0123456789abcdef0123456789abcdef'
    $utf8 = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText((Join-Path $assets 'A\A.asmdef'), '{"name":"A","references":[]}', $utf8)
    [System.IO.File]::WriteAllText((Join-Path $assets 'A\A.asmdef.meta'), "fileFormatVersion: 2`nguid: $aGuid`n", $utf8)
    [System.IO.File]::WriteAllText((Join-Path $assets 'B\B.asmdef'),
        '{"name":"B","references":["GUID:' + $aGuid + '","Zombera.Core"],"overrideReferences":false}', $utf8)

    $index = Get-AsmdefIndex -StageRoot $root
    $fromGuid = Resolve-AsmdefRefName -Reference ('GUID:' + $aGuid) -Index $index
    if ($fromGuid -ne 'A') { throw "self-test: GUID reference resolved to '$fromGuid', expected 'A'" }
    $fromName = Resolve-AsmdefRefName -Reference 'Zombera.Core' -Index $index
    if ($fromName -ne 'Zombera.Core') { throw "self-test: name reference resolved to '$fromName'" }

    $threw = $false
    try { Resolve-AsmdefRefName -Reference 'GUID:ffffffffffffffffffffffffffffffff' -Index $index } catch { $threw = $true }
    if (-not $threw) { throw 'self-test: an unknown GUID did not fail loudly' }

    Write-Host ('ASMDEF SELF-TEST OK: GUID:' + $aGuid + ' -> A; unknown GUID rejected')
    return $true
}

if ($MyInvocation.InvocationName -eq '.') {
    # Dot-sourced by Run-All.ps1: only define functions.
}
elseif ($SelfTest) {
    if ([string]::IsNullOrWhiteSpace($SelfTestRepoRoot)) {
        $SelfTestRepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
    }
    Invoke-AsmdefStrictSelfTest -RepoRootPath $SelfTestRepoRoot | Out-Null
}
