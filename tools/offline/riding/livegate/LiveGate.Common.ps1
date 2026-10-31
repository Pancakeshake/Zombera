<#
  Shared helpers for Run-LiveGate.ps1. Dot-sourced by the runner; every function reads
  the caller's script-scope state (ToolRoot, LiveRoot, OutRoot, GateChecks, ...).

  The compile mechanics are the ones proven by tools\offline-loadflow\framepace\r1\v2\Run-Gate.ps1:
  read Unity's generated csproj files as templates, rewrite every compile item to a mirror,
  reference only a private copy of Library\ScriptAssemblies, and build with the .NET SDK.
#>

$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'

# --- guardrails / io -------------------------------------------------------

function Assert-UnderToolRoot {
    param([string]$Path)

    $full = [System.IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($script:ToolFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to touch a path outside the livegate folder: $full"
    }
}

function Reset-UnderToolRoot {
    param([string]$Path)

    Assert-UnderToolRoot $Path
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Path | Out-Null
}

function Write-TextFile {
    param([string]$Path, [string]$Text)

    $parent = Split-Path -Parent $Path
    if ($parent) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    [System.IO.File]::WriteAllText($Path, $Text, (New-Object System.Text.UTF8Encoding($false)))
}

function Add-CheckResult {
    param([string]$Name, [bool]$Ok, [string]$Detail)

    $oneLine = ($Detail -replace "`r", ' ' -replace "`n", ' ').Trim()
    $state = if ($Ok) { 'PASS' } else { 'FAIL' }
    $line = '{0,-28} {1}  {2}' -f $Name, $state, $oneLine
    Write-Host $line
    Add-Content -LiteralPath $script:GateLog -Value $line -Encoding UTF8
    [void]$script:GateChecks.Add([pscustomobject]@{ Name = $Name; Ok = $Ok; Detail = $oneLine })
}

function Invoke-Capture {
    param(
        [string]$Exe,
        [string[]]$ArgList,
        [string]$LogPath,
        [string]$Header
    )

    # A native command's stderr becomes a terminating error when ErrorActionPreference is Stop,
    # so relax it for the call and read the real exit code afterwards.
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $Exe @ArgList 2>&1
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previous
    }
    $lines = @($output | ForEach-Object { [string]$_ })
    $text = "# $Header`n# exit=$exitCode`n" + ($lines -join "`n") + "`n"
    Write-TextFile $LogPath $text
    return [pscustomobject]@{ ExitCode = $exitCode; Lines = $lines }
}

function Get-DiffTouchedPaths {
    param([string]$DiffPath)

    $paths = New-Object System.Collections.ArrayList
    foreach ($line in [System.IO.File]::ReadAllLines($DiffPath)) {
        if (-not $line.StartsWith('+++ ')) { continue }
        $rel = $line.Substring(4).Trim()
        if ($rel -eq '/dev/null') { continue }
        $rel = $rel -replace '^b/', ''
        if (-not $paths.Contains($rel)) { [void]$paths.Add($rel) }
    }
    return @($paths)
}

function Get-AddedPaths {
    param([string]$DiffPath)

    # A block whose old side is /dev/null adds a file. Returned repo-relative paths.
    $added = New-Object System.Collections.ArrayList
    $newFile = $false
    foreach ($line in [System.IO.File]::ReadAllLines($DiffPath)) {
        if ($line.StartsWith('--- ')) {
            $newFile = ($line.Substring(4).Trim() -eq '/dev/null')
            continue
        }
        if ($line.StartsWith('+++ ') -and $newFile) {
            $rel = $line.Substring(4).Trim() -replace '^b/', ''
            if ($rel -ne '/dev/null' -and -not $added.Contains($rel)) { [void]$added.Add($rel) }
        }
    }
    return @($added)
}

# --- project inventory -----------------------------------------------------

function Get-FirstPartyProjectIds {
    param([string]$LiveRoot)

    $ids = New-Object System.Collections.ArrayList
    foreach ($file in @(Get-ChildItem -LiteralPath $LiveRoot -Filter '*.csproj' -File |
            Where-Object { $_.BaseName -like 'Zombera.*' } | Sort-Object Name)) {
        [void]$ids.Add($file.BaseName)
    }
    foreach ($name in @('Assembly-CSharp', 'Assembly-CSharp-Editor', 'Assembly-CSharp.Player')) {
        if (Test-Path -LiteralPath (Join-Path $LiveRoot ($name + '.csproj'))) { [void]$ids.Add($name) }
    }
    return @($ids | Select-Object -Unique)
}

function Import-ProjectSet {
    param([string]$LiveRoot)

    $script:Projects = @{}
    foreach ($id in @(Get-FirstPartyProjectIds $LiveRoot)) {
        $path = Join-Path $LiveRoot ($id + '.csproj')
        if (-not (Test-Path -LiteralPath $path)) { throw "first-party project missing: $path" }

        $doc = New-Object System.Xml.XmlDocument
        $doc.Load($path)
        $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
        $ns.AddNamespace('m', $script:MsbuildNs)

        $asmNode = $doc.SelectSingleNode('//m:AssemblyName', $ns)
        $asmName = if ($asmNode) { $asmNode.InnerText.Trim() } else { $id }

        $compile = New-Object System.Collections.ArrayList
        foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) {
            $include = $node.GetAttribute('Include')
            if (-not [string]::IsNullOrWhiteSpace($include)) { [void]$compile.Add(($include -replace '/', '\')) }
        }

        $refs = New-Object System.Collections.ArrayList
        foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
            $refId = [System.IO.Path]::GetFileNameWithoutExtension((Split-Path -Leaf $node.GetAttribute('Include')))
            if (-not [string]::IsNullOrWhiteSpace($refId) -and $refId -ne $id) { [void]$refs.Add($refId) }
        }

        $script:Projects[$id] = [pscustomobject]@{
            Id = $id
            Path = $path
            AssemblyName = $asmName
            Compile = @($compile | Select-Object -Unique)
            Refs = @($refs | Select-Object -Unique)
        }
    }
}

function Build-DirectoryOwnerMap {
    # Directory -> every project that compiles a source in it. A folder can be shared by a build
    # variant (Zombera.Core and Zombera.Core.Player compile the same files), so a new file is added
    # to every owner of its nearest owned ancestor folder.
    $script:DirOwner = @{}
    foreach ($id in $script:Projects.Keys) {
        foreach ($include in $script:Projects[$id].Compile) {
            $dir = (Split-Path -Parent $include) -replace '/', '\'
            if ([string]::IsNullOrWhiteSpace($dir)) { continue }
            if (-not $script:DirOwner.ContainsKey($dir)) { $script:DirOwner[$dir] = New-Object System.Collections.ArrayList }
            if (-not $script:DirOwner[$dir].Contains($id)) { [void]$script:DirOwner[$dir].Add($id) }
        }
    }
}

function Get-OwnerProjects {
    param([string]$Directory)

    $dir = $Directory
    while (-not [string]::IsNullOrWhiteSpace($dir)) {
        if ($script:DirOwner.ContainsKey($dir)) { return @($script:DirOwner[$dir]) }
        $parent = Split-Path -Parent $dir
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $dir) { break }
        $dir = $parent
    }
    return @()
}

function Get-AsmdefOwnerProjects {
    param([string]$SourceRoot, [string]$Directory)

    $dir = $Directory
    while (-not [string]::IsNullOrWhiteSpace($dir)) {
        $asmdef = @(Get-ChildItem -LiteralPath (Join-Path $SourceRoot $dir) -Filter *.asmdef -File -ErrorAction SilentlyContinue) | Select-Object -First 1
        if ($asmdef) {
            $name = (Get-Content -LiteralPath $asmdef.FullName -Raw | ConvertFrom-Json).name
            return @(@($name, ($name + '.Player')) | Where-Object { $script:Projects.ContainsKey($_) })
        }
        $parent = Split-Path -Parent $dir
        if ([string]::IsNullOrEmpty($parent) -or $parent -eq $dir) { break }
        $dir = $parent
    }
    return @()
}

function Get-ThirdPartyAssemblyName {
    param([string]$RefId)

    if ($script:ProjectAsmCache.ContainsKey($RefId)) { return $script:ProjectAsmCache[$RefId] }
    $path = Join-Path $script:LiveRoot ($RefId + '.csproj')
    $name = $RefId
    if (Test-Path -LiteralPath $path) {
        $doc = New-Object System.Xml.XmlDocument
        $doc.Load($path)
        $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
        $ns.AddNamespace('m', $script:MsbuildNs)
        $node = $doc.SelectSingleNode('//m:AssemblyName', $ns)
        if ($node) { $name = $node.InnerText.Trim() }
    }
    $script:ProjectAsmCache[$RefId] = $name
    return $name
}

function Sort-ProjectOrder {
    $script:Order = New-Object System.Collections.ArrayList
    $script:VisitState = @{}
    foreach ($id in ($script:Projects.Keys | Sort-Object)) { Visit-Project $id }
}

function Visit-Project {
    param([string]$Id)

    $state = if ($script:VisitState.ContainsKey($Id)) { $script:VisitState[$Id] } else { '' }
    if ($state -eq 'done') { return }
    if ($state -eq 'visiting') { throw "first-party project reference cycle at $Id" }
    $script:VisitState[$Id] = 'visiting'
    foreach ($ref in $script:Projects[$Id].Refs) {
        if ($script:Projects.ContainsKey($ref)) { Visit-Project $ref }
    }
    if ($script:ExtraRefs.ContainsKey($Id)) {
        foreach ($ref in @($script:ExtraRefs[$Id])) {
            if ($script:Projects.ContainsKey($ref)) { Visit-Project $ref }
        }
    }
    $script:VisitState[$Id] = 'done'
    [void]$script:Order.Add($Id)
}

# --- mirror trees ----------------------------------------------------------

function Copy-FilteredTree {
    param([string]$Source, [string]$Destination)

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    $null = robocopy $Source $Destination *.cs *.asmdef *.asmref *.rsp *.csproj /S /NFL /NDL /NJH /NJS /NP /R:1 /W:1
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE): $Source -> $Destination" }
}

function Copy-RootProjects {
    param([string]$Source, [string]$Destination)

    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    foreach ($file in @(Get-ChildItem -LiteralPath $Source -Filter '*.csproj' -File)) {
        Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $Destination $file.Name) -Force
    }
}

function Get-CsRelSet {
    param([string]$Root)

    $set = @{}
    $assets = Join-Path $Root 'Assets'
    if (-not (Test-Path -LiteralPath $assets)) { return $set }
    foreach ($file in @(Get-ChildItem -LiteralPath $assets -Recurse -Filter *.cs -File)) {
        $rel = $file.FullName.Substring($Root.Length).TrimStart('\')
        $set[$rel.ToLowerInvariant()] = $true
    }
    return $set
}

function Get-NewAsmdefs {
    param([string]$BaseRoot, [string]$PatchedRoot)

    $added = New-Object System.Collections.ArrayList
    foreach ($file in @(Get-ChildItem -LiteralPath (Join-Path $PatchedRoot 'Assets') -Recurse -Filter *.asmdef -File)) {
        $rel = $file.FullName.Substring($PatchedRoot.Length).TrimStart('\')
        if (Test-Path -LiteralPath (Join-Path $BaseRoot $rel)) { continue }
        $name = [System.IO.Path]::GetFileNameWithoutExtension($file.Name)
        try { $json = Get-Content -Raw -LiteralPath $file.FullName | ConvertFrom-Json } catch { throw "new asmdef is not JSON: $rel" }
        if ($json.name) { $name = $json.name }
        [void]$added.Add([pscustomobject]@{
            Name = $name
            Rel = ($rel -replace '\\', '/')
            Dir = (Split-Path -Parent $rel)
            References = @($json.references)
        })
    }
    return @($added)
}

function Get-AsmdefSources {
    param([string]$SourceRoot, [string]$RelDir)

    $absRoot = Join-Path $SourceRoot $RelDir
    if (-not (Test-Path -LiteralPath $absRoot)) { return @() }
    $absRoot = (Resolve-Path -LiteralPath $absRoot).Path

    # A nearer asmdef owns its folder, so this assembly does not compile it.
    $nested = @()
    foreach ($asmdef in @(Get-ChildItem -LiteralPath $absRoot -Recurse -Filter *.asmdef -File)) {
        $dir = $asmdef.DirectoryName.TrimEnd('\')
        if ($dir -ne $absRoot.TrimEnd('\')) { $nested += $dir }
    }

    $files = New-Object System.Collections.ArrayList
    foreach ($file in @(Get-ChildItem -LiteralPath $absRoot -Recurse -Filter *.cs -File)) {
        $owned = $false
        foreach ($dir in $nested) {
            if ($file.FullName.StartsWith($dir + '\', [System.StringComparison]::OrdinalIgnoreCase)) { $owned = $true; break }
        }
        if (-not $owned) { [void]$files.Add($file.FullName) }
    }
    return @($files)
}

function Get-ExtraCompile {
    param(
        [string]$SourceRoot,
        [hashtable]$BaseSet,
        [string[]]$NewAsmdefDirs
    )

    $extras = @{}
    foreach ($file in @(Get-ChildItem -LiteralPath (Join-Path $SourceRoot 'Assets') -Recurse -Filter *.cs -File)) {
        $rel = $file.FullName.Substring($SourceRoot.Length).TrimStart('\')
        if ($BaseSet.ContainsKey($rel.ToLowerInvariant())) { continue }

        # Sources under an asmdef the diff adds are compiled by that asmdef's own project.
        $isNewAssemblySource = $false
        foreach ($dir in $NewAsmdefDirs) {
            if ($file.FullName.StartsWith((Join-Path $SourceRoot $dir) + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
                $isNewAssemblySource = $true
                break
            }
        }
        if ($isNewAssemblySource) { continue }

        $dir = Split-Path -Parent $rel
        $owners = if ($dir) { @(Get-OwnerProjects $dir) } else { @() }
        # A new folder whose ancestors hold no sources (02_World\Vehicles under 02_World) has no
        # owned ancestor; fall back to the nearest asmdef and its project plus the .Player variant.
        if ($owners.Count -eq 0 -and $dir) { $owners = @(Get-AsmdefOwnerProjects $SourceRoot $dir) }
        if ($owners.Count -eq 0) { throw "new source '$rel' has no owning project (no ancestor folder is in a live csproj)" }
        foreach ($owner in $owners) {
            if (-not $extras.ContainsKey($owner)) { $extras[$owner] = New-Object System.Collections.ArrayList }
            if (-not $extras[$owner].Contains($rel)) { [void]$extras[$owner].Add($rel) }
        }

        # Zombera.Runtime.Player is the aggregate player project: it already compiles CombatEncounterManager.cs,
        # whose encounter guard now names MountOccupancy. The new folder has no ancestor source in the live
        # project, so the owner walk above never reaches this aggregate and the type would read as missing.
        $runtimeAggregate = 'Zombera.Runtime.Player'
        $mountSource = 'Assets\01_Game\03_Characters\Riding\MountOccupancy.cs'
        if ($script:Projects.ContainsKey($runtimeAggregate) -and $rel -eq $mountSource) {
            if (-not $extras.ContainsKey($runtimeAggregate)) { $extras[$runtimeAggregate] = New-Object System.Collections.ArrayList }
            if (-not $extras[$runtimeAggregate].Contains($rel)) { [void]$extras[$runtimeAggregate].Add($rel) }
        }
    }

    return $extras
}

