<#
  Player-mode compile check for the grandplan worktree (Windows PowerShell 5.1).

  WHY: tools\offline\compile\Build-Offline.ps1 type-checks the changed assemblies with the
  EDITOR csproj (UNITY_EDITOR defined, UnityEngine editor reference set). A player build
  compiles the same runtime assemblies with the player define set and the player engine
  references, where UnityEditor.dll does not exist. That is a different compiler input and can
  fail where the editor build passes.

  WHAT: builds the four changed runtime assemblies -- Zombera.Gameplay, Zombera.AI,
  Zombera.World.City, Zombera.World -- plus the first-party assemblies they reference
  (Core, Save, UI, EasyBuildAdapter) so the whole chain is player-built rather than borrowed
  from the editor's Library\ScriptAssemblies. Each assembly is built twice:
      baseline = sources from git HEAD   (harness control: must be clean)
      ours     = sources from the worktree (the change under review)
  The template is Unity's generated <Assembly>.Player.csproj in A:\Zombera, read only, and
  supplies the player DefineConstants and the player reference set. Its <Compile> list is
  NOT used: measured stale (it lists 13 files that no longer exist and omits the 10 new ones),
  so the source set is derived from folder + asmdef ownership exactly like Build-Offline.ps1.

  USAGE (one command):
      powershell -File tools\offline\playercompile\Build-Player.ps1
      powershell -File tools\offline\playercompile\Build-Player.ps1 -Only ours
      powershell -File tools\offline\playercompile\Build-Player.ps1 -KeepBaseline

  OUTPUT: tools\offline\playercompile\out\<label>\<assembly>\<assembly>.log
                                                          .errors.txt
                                                          .warnings.txt
          tools\offline\playercompile\out\summary.json
          one verdict line per assembly per label on the console, then the ours-vs-baseline diff.
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'ours', 'baseline')]
    [string]$Only = 'all',
    [switch]$KeepBaseline
)

$ErrorActionPreference = 'Stop'

$Worktree = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..')).Path
$LiveRoot = 'A:\Zombera'
$GenDir = Join-Path $PSScriptRoot 'gen'
$BaselineDir = Join-Path $PSScriptRoot 'baseline'
$OutRoot = Join-Path $PSScriptRoot 'out'

# Unity compiled the player variants of every runtime assembly into this folder during the last
# real player build. Prefer them over Library\ScriptAssemblies (editor defines) for any
# dependency this harness does not rebuild itself.
$PlayerScriptAssemblies = Join-Path $LiveRoot 'Library\Bee\PlayerScriptAssemblies'
$script:DependencySources = @{}

# TargetFrameworkRootPath only: the SDK's MSBuild has no .NET Framework targeting pack.
# NoStdLib=true in the player csproj means the compiler still consumes Unity's
# unity-4.8-api mscorlib/System facades, exactly as Unity's own project does.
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

# Build order matters: every dependency is built before its consumer, so the consumer
# compiles against a player-built DLL rather than the editor's ScriptAssemblies copy.
# Role=dependency assemblies are unchanged by the work; they are built only so the chain
# is honest, and a dependency failure falls back to ScriptAssemblies so the downstream
# assembly can still be compared.
$Targets = @(
    @{ Name = 'Zombera.Core';              Root = 'Assets\01_Game\00_Framework\Core';                    Role = 'dependency' },
    @{ Name = 'Zombera.Gameplay';          Root = 'Assets\01_Game';                                       Role = 'target' },
    @{ Name = 'Zombera.AI';                Root = 'Assets\01_Game\00_Framework\AI';                       Role = 'target' },
    @{ Name = 'Zombera.Save';              Root = 'Assets\01_Game\09_SaveSystem';                         Role = 'dependency' },
    @{ Name = 'Zombera.UI';                Root = 'Assets\01_Game\08_UI';                                 Role = 'dependency' },
    @{ Name = 'Zombera.EasyBuildAdapter';  Root = 'Assets\01_Game\02_World\Integration\EasyBuildAdapter'; Role = 'dependency' },
    @{ Name = 'Zombera.World.City';        Root = 'Assets\01_Game\02_World\CityPipeline';                 Role = 'target' },
    @{ Name = 'Zombera.World';             Root = 'Assets\01_Game\02_World';                              Role = 'target' }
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

function Resolve-DependencyName {
    param([string]$Include)
    $name = [System.IO.Path]::GetFileNameWithoutExtension($Include)
    if ($name.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
        $name = $name.Substring(0, $name.Length - '.Player'.Length)
    }
    return $name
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

    # Type-checking only: do not copy ~250 reference DLLs into each output folder.
    $private = $existing.SelectSingleNode('m:Private', $Ns)
    if (-not $private) {
        $private = $Doc.CreateElement('Private', $script:MsbuildNs)
        [void]$existing.AppendChild($private)
    }
    $private.InnerText = 'False'
}

function Resolve-AssemblyHint {
    param([string]$Name, [hashtable]$BuiltDlls)

    if ($BuiltDlls.ContainsKey($Name)) {
        # A name in $BuiltDlls may itself be a borrowed fallback (an assembly that failed to
        # build), so classify by where the DLL actually came from.
        $hint = $BuiltDlls[$Name]
        if ($hint.StartsWith($OutRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            return @{ Hint = $hint; Source = 'built' }
        }
        if ($hint.IndexOf('PlayerScriptAssemblies', [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            return @{ Hint = $hint; Source = 'player (borrowed)' }
        }
        return @{ Hint = $hint; Source = 'editor (borrowed)' }
    }
    $player = Join-Path $PlayerScriptAssemblies ($Name + '.dll')
    if (Test-Path $player) { return @{ Hint = $player; Source = 'player' } }
    $editor = Join-Path $LiveRoot ('Library\ScriptAssemblies\' + $Name + '.dll')
    if (Test-Path $editor) { return @{ Hint = $editor; Source = 'editor' } }
    return @{ Hint = $null; Source = $null }
}

function New-PlayerProject {
    param(
        [hashtable]$Target,
        [string]$Label,
        [string]$WorkspaceRoot,
        [string[]]$Files,
        [hashtable]$BuiltDlls
    )

    $templatePath = Join-Path $LiveRoot ($Target.Name + '.Player.csproj')
    if (-not (Test-Path $templatePath)) { throw "Player csproj not found: $templatePath" }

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

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    # ProjectReferences point at sibling .Player.csproj files, which are templates with
    # their own (stale) compile lists. Resolve them to DLLs instead and delete the nodes.
    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $dependencyNames += (Resolve-DependencyName $node.Include)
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

    $unresolved = @()
    foreach ($dependency in $dependencyNames) {
        if ($dependency -eq $projectName) { continue }
        $resolved = Resolve-AssemblyHint $dependency $BuiltDlls
        if ($resolved.Hint) {
            Add-Reference $doc $newItems $ns $dependency $resolved.Hint
            $script:DependencySources["$Label/$dependency"] = $resolved.Source
        } else {
            $unresolved += $dependency
        }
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
        throw "Template $templatePath has no Microsoft.CSharp.targets import."
    }

    $projectPath = Join-Path $projectDir ($projectName + '.csproj')
    $doc.Save($projectPath)

    return [pscustomobject]@{
        ProjectPath = $projectPath
        DependencyNames = $dependencyNames
        Unresolved = $unresolved
    }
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

    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Za-z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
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
    param($ErrorItem)
    return "$($ErrorItem.Code)|$($ErrorItem.File)|$($ErrorItem.Message)"
}

function Invoke-AssemblyBuild {
    param([hashtable]$Target, [string]$Label, [string]$WorkspaceRoot, [hashtable]$BuiltDlls, [hashtable]$Fallback)

    $files = Get-SourceFiles $WorkspaceRoot $Target.Root
    $outDir = Join-Path (Join-Path $OutRoot $Label) $Target.Name
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    if ($files.Count -eq 0) {
        return [pscustomobject]@{
            Name = $Target.Name; Label = $Label; Role = $Target.Role; Skipped = $true; Ok = $true
            FileCount = 0; ErrorCount = 0; CompilerWarningCount = 0; Errors = @(); Warnings = @()
            Log = $null; FallbackDeps = @(); UsesFallback = $false
        }
    }

    $project = New-PlayerProject $Target $Label $WorkspaceRoot $files $BuiltDlls
    $logPath = Join-Path $outDir ($Target.Name + '.log')
    $output = & dotnet build $project.ProjectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $exitCode = $LASTEXITCODE
    $output | Set-Content -Path $logPath -Encoding UTF8

    $diag = Read-Diagnostics $logPath $WorkspaceRoot
    $dllPath = Join-Path $outDir ($Target.Name + '.dll')
    $ok = ($exitCode -eq 0 -and (Test-Path $dllPath))

    $fallbackDeps = @()
    foreach ($dep in $project.DependencyNames) {
        if ($Fallback.ContainsKey($dep)) { $fallbackDeps += $dep }
    }

    if ($ok) {
        $BuiltDlls[$Target.Name] = $dllPath
    } else {
        # Keep the chain buildable so downstream diagnostics still mean something.
        $resolved = Resolve-AssemblyHint $Target.Name @{}
        if ($resolved.Hint) {
            $BuiltDlls[$Target.Name] = $resolved.Hint
            $Fallback[$Target.Name] = $resolved.Source
        }
    }

    Write-DiagnosticFile (Join-Path $outDir ($Target.Name + '.errors.txt')) $diag.Errors
    Write-DiagnosticFile (Join-Path $outDir ($Target.Name + '.warnings.txt')) $diag.Warnings

    $compilerWarnings = @($diag.Warnings | Where-Object { $_.Code -like 'CS*' })

    return [pscustomobject]@{
        Name = $Target.Name; Label = $Label; Role = $Target.Role; Skipped = $false; Ok = $ok
        FileCount = $files.Count
        ErrorCount = $diag.Errors.Count
        CompilerWarningCount = $compilerWarnings.Count
        Errors = $diag.Errors
        Warnings = $compilerWarnings
        Log = $logPath
        FallbackDeps = $fallbackDeps
        UsesFallback = ($fallbackDeps.Count -gt 0)
        Unresolved = $project.Unresolved
    }
}

function Invoke-Label {
    param([string]$Label, [string]$WorkspaceRoot)

    $results = @()
    $built = @{}
    $fallback = @{}
    foreach ($target in $Targets) {
        $result = Invoke-AssemblyBuild $target $Label $WorkspaceRoot $built $fallback
        $results += $result
        if ($result.Skipped) {
            Write-Host ("{0,-8} {1,-24} n/a (no sources at HEAD)" -f $Label.ToUpper(), $target.Name)
            continue
        }
        $verdict = if ($result.Ok) { 'OK' } else { ('FAIL (' + $result.ErrorCount + ' error(s))') }
        $suffix = ''
        if ($result.UsesFallback) { $suffix += ' [dep borrowed: ' + ($result.FallbackDeps -join ',') + ']' }
        if ($fallback.ContainsKey($result.Name)) { $suffix += ' [DLL from ' + $fallback[$result.Name] + ' assemblies]' }
        if ($result.Unresolved.Count -gt 0) { $suffix += ' [unresolved: ' + ($result.Unresolved -join ',') + ']' }
        Write-Host ("{0,-8} {1,-24} {2,-22} files={3} cswarn={4}{5}" -f `
            $Label.ToUpper(), $result.Name, $verdict, $result.FileCount, $result.CompilerWarningCount, $suffix)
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

    $archive = Join-Path $BaselineDir 'baseline.tar'
    $specs = @(':(glob)Assets/01_Game/**/*.cs', ':(glob)Assets/01_Game/**/*.asmdef')
    $archiveArgs = @('-C', $Worktree, 'archive', '--format=tar', '-o', $archive, 'HEAD', '--') + $specs
    Invoke-Git $archiveArgs | Out-Null
    if ($script:LastGitExit -ne 0 -or -not (Test-Path $archive)) {
        throw 'git archive HEAD failed for the baseline.'
    }
    # Git's MSYS tar shadows the Windows bsdtar on PATH and cannot read an "A:\..." path.
    $tar = Join-Path $env:SystemRoot 'System32\tar.exe'
    if (-not (Test-Path $tar)) { $tar = 'tar' }
    & $tar -xf $archive -C $BaselineDir
    if ($LASTEXITCODE -ne 0) { throw 'tar extraction of the baseline archive failed.' }
    Remove-Item -Force $archive
    Set-Content -Path (Join-Path $BaselineDir '.prepared') -Value (Get-Date -Format o) -Encoding UTF8
}

function Invoke-Git {
    # Git writes CRLF-normalisation warnings to stderr; under $ErrorActionPreference='Stop'
    # PowerShell 5.1 turns those into terminating NativeCommandErrors. safecrlf=false
    # silences them and the preference is relaxed for the call as a second guard.
    param([string[]]$Arguments)

    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & git -c core.safecrlf=false @Arguments 2>$null
        $script:LastGitExit = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previous
    }
    return @($output | Where-Object { $_ -is [string] })
}

function Get-ChangedSourceFiles {
    param([string]$WorkspaceRoot)

    $paths = @()
    $paths += Invoke-Git @('-C', $WorkspaceRoot, 'diff', '--name-only', 'HEAD')
    foreach ($line in (Invoke-Git @('-C', $WorkspaceRoot, 'status', '--porcelain'))) {
        if ($line -match '^\?\?\s+(.+)$') { $paths += $Matches[1] }
        elseif ($line -match '^[ MARC][MARC]\s+(.+)$') { $paths += $Matches[1] }
    }
    return @($paths | Where-Object { $_ -like '*.cs' } | Sort-Object -Unique)
}

# ---------------------------------------------------------------------------

New-Item -ItemType Directory -Force -Path $GenDir | Out-Null
New-Item -ItemType Directory -Force -Path $OutRoot | Out-Null

$baselineResults = @()
$oursResults = @()

if ($Only -eq 'all' -or $Only -eq 'baseline') {
    Update-Baseline
    Write-Host ('baseline sources: ' + $BaselineDir)
    $baselineResults = Invoke-Label 'baseline' $BaselineDir
}

if ($Only -eq 'all' -or $Only -eq 'ours') {
    $oursResults = Invoke-Label 'ours' $Worktree
}

# Coverage: every changed runtime .cs must be inside the compile set of exactly one built
# assembly, otherwise the harness is silent about the change.
$changed = Get-ChangedSourceFiles $Worktree
$coverage = @()
foreach ($relative in $changed) {
    $normalized = $relative.Replace('/', '\')
    $entry = [pscustomobject]@{ File = $normalized; Assembly = $null }
    foreach ($target in $Targets) {
        $prefix = (Join-Path $Worktree $target.Root).TrimEnd('\') + '\'
        $abs = Join-Path $Worktree $normalized
        if (-not $abs.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { continue }
        $owned = $true
        $otherAsmdefs = Get-ChildItem (Join-Path $Worktree $target.Root) -Recurse -Filter *.asmdef -File |
            Where-Object { $_.DirectoryName.TrimEnd('\') -ne (Join-Path $Worktree $target.Root).TrimEnd('\') }
        foreach ($asmdef in $otherAsmdefs) {
            if ($abs.StartsWith($asmdef.DirectoryName.TrimEnd('\') + '\', [System.StringComparison]::OrdinalIgnoreCase)) { $owned = $false; break }
        }
        if ($owned) { $entry.Assembly = $target.Name; break }
    }
    $coverage += $entry
}

$summary = [pscustomobject]@{
    GeneratedAt       = (Get-Date -Format o)
    Worktree          = $Worktree
    BaselineSource    = (Join-Path $BaselineDir 'Assets')
    Baseline          = @($baselineResults | ForEach-Object {
        [pscustomobject]@{ Name = $_.Name; Role = $_.Role; Ok = $_.Ok; Files = $_.FileCount; Errors = $_.ErrorCount; CompilerWarnings = $_.CompilerWarningCount }
    })
    Ours              = @($oursResults | ForEach-Object {
        [pscustomobject]@{ Name = $_.Name; Role = $_.Role; Ok = $_.Ok; Files = $_.FileCount; Errors = $_.ErrorCount; CompilerWarnings = $_.CompilerWarningCount }
    })
    Coverage          = $coverage
    OursOnlyErrors    = @()
    OursOnlyWarnings  = @()
    BaselineOnlyErrors = @()
    CompilerWarnings  = @()
}

if ($baselineResults.Count -gt 0 -and $oursResults.Count -gt 0) {
    $baselineErrorKeys = @{}
    foreach ($result in $baselineResults) {
        foreach ($errorItem in $result.Errors) { $baselineErrorKeys[(Get-ErrorKey $errorItem)] = $true }
    }

    $newErrors = @()
    $knownErrors = @()
    foreach ($result in $oursResults) {
        foreach ($errorItem in $result.Errors) {
            if ($baselineErrorKeys.ContainsKey((Get-ErrorKey $errorItem))) { $knownErrors += $errorItem }
            else { $newErrors += $errorItem }
        }
    }

    $oursErrorKeys = @{}
    foreach ($result in $oursResults) {
        foreach ($errorItem in $result.Errors) { $oursErrorKeys[(Get-ErrorKey $errorItem)] = $true }
    }
    $baselineOnly = @()
    foreach ($result in $baselineResults) {
        foreach ($errorItem in $result.Errors) {
            if (-not $oursErrorKeys.ContainsKey((Get-ErrorKey $errorItem))) { $baselineOnly += $errorItem }
        }
    }

    $baselineWarningKeys = @{}
    foreach ($result in $baselineResults) {
        foreach ($warningItem in $result.Warnings) { $baselineWarningKeys[(Get-ErrorKey $warningItem)] = $true }
    }
    $newWarnings = @()
    foreach ($result in $oursResults) {
        foreach ($warningItem in $result.Warnings) {
            if (-not $baselineWarningKeys.ContainsKey((Get-ErrorKey $warningItem))) { $newWarnings += $warningItem }
        }
    }

    $summary.OursOnlyErrors = $newErrors
    $summary.BaselineOnlyErrors = $baselineOnly
    $summary.OursOnlyWarnings = $newWarnings
    $summary.CompilerWarnings = @($oursResults | ForEach-Object { $_.Warnings })

    Write-Host ''
    Write-Host ("ours-only errors: {0}   also-in-baseline errors: {1}   baseline-only errors: {2}" -f `
        $newErrors.Count, $knownErrors.Count, $baselineOnly.Count)
    foreach ($errorItem in $newErrors) {
        Write-Host ("  ERROR {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
    }
    foreach ($errorItem in $baselineOnly) {
        Write-Host ("  BASELINE-ONLY {0}:{1} {2}: {3}" -f $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message)
    }

    Write-Host ("ours-only compiler warnings: {0}" -f $newWarnings.Count)
    foreach ($warningItem in $newWarnings) {
        Write-Host ("  WARN {0}:{1} {2}: {3}" -f $warningItem.File, $warningItem.Line, $warningItem.Code, $warningItem.Message)
    }

    $baselineDirty = @($baselineResults | Where-Object { -not $_.Ok -and -not $_.Skipped })
    if ($baselineDirty.Count -gt 0) {
        Write-Host ''
        Write-Host 'HARNESS CONTROL FAILED: the baseline (git HEAD) did not build clean for:'
        foreach ($result in $baselineDirty) { Write-Host ("  {0} ({1} error(s))" -f $result.Name, $result.ErrorCount) }
    }
}

Write-Host ''
Write-Host 'coverage of changed .cs files:'
foreach ($entry in $coverage) {
    $where = if ($entry.Assembly) { $entry.Assembly } else { 'NOT IN A BUILT ASSEMBLY' }
    Write-Host ("  {0,-28} {1}" -f $where, $entry.File)
}

Write-Host ''
Write-Host 'dependency assembly sources (built = compiled here from worktree/HEAD sources;'
Write-Host 'player = Library\Bee\PlayerScriptAssemblies from Unity'"'"'s last player build;'
Write-Host 'editor = Library\ScriptAssemblies, editor defines):'
$DependencyReport = @()
foreach ($key in ($script:DependencySources.Keys | Sort-Object)) {
    Write-Host ("  {0,-42} {1}" -f $key, $script:DependencySources[$key])
    $DependencyReport += [pscustomobject]@{ Key = $key; Source = $script:DependencySources[$key] }
}

$summaryPath = Join-Path $OutRoot 'summary.json'
$summary | Add-Member -NotePropertyName DependencySources -NotePropertyValue $DependencyReport
$summary | ConvertTo-Json -Depth 6 | Set-Content -Path $summaryPath -Encoding UTF8
Write-Host ''
Write-Host ('summary: ' + $summaryPath)
