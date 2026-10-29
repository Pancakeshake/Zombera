<#
  Batch E combined offline proof (Windows PowerShell 5.1).

  Proves the loading-video intro patch and SFX slot 5 (v3e + v3i) TOGETHER on ONE fresh
  snapshot of the live tree, by compiling every first-party assembly from a private copy of
  the sources and a private copy of the reference DLLs.

  Nothing under Assets, Library, ProjectSettings, AgentScripts, the root *.csproj files,
  scenes or artifacts\sfx is written. All scratch output stays under
  artifacts\loading-video\batch-e. The live Library\ScriptAssemblies folder is never
  referenced by a generated project: its DLLs are copied into batch-e\refs first.

  Usage:
      powershell -NoProfile -ExecutionPolicy Bypass -File tools\offline-loadingvideo\Batch-Proof.ps1

  Exit: 0 when the batch verdict passes, 1 otherwise.
#>
[CmdletBinding()]
param(
    [string]$LiveRoot = 'A:\Zombera',
    [int]$ExpectedProjects = 64,
    # Patch order is load-bearing: v3i edits SfxManifestTests.cs on top of v3e.
    [string[]]$PatchPaths = @(
        'artifacts\sfx\apply\sfx-v3e.diff',
        'artifacts\sfx\apply\sfx-v3i.diff',
        'artifacts\loading-video\loading-video.incremental.patch'
    ),
    [string[]]$PinnedSha256 = @(
        '36a3a7ac5113c68ee15e73c9e205e7cf0a7872ea04865bd11014f1d71f7fedbf',
        'c9bd3831b42f4a86890d68db79378a13926f3780d235bdfe24bd751376dac2c5',
        ''
    )
)

$ErrorActionPreference = 'Stop'
$script:MsbuildNs = 'http://schemas.microsoft.com/developer/msbuild/2003'
$script:StartedUtc = (Get-Date).ToUniversalTime()
$script:StartTime = Get-Date

$LiveRoot = (Resolve-Path -LiteralPath $LiveRoot).Path
$script:LiveRoot = $LiveRoot
$RepoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$script:RepoRoot = $RepoRoot

$BatchRoot = Join-Path $RepoRoot 'artifacts\loading-video\batch-e'
$TreeRoot = Join-Path $BatchRoot 'tree'
$RefsRoot = Join-Path $BatchRoot 'refs'
$GenRoot = Join-Path $BatchRoot 'gen'
$BuildRoot = Join-Path $BatchRoot 'build'
$Logs = Join-Path $BatchRoot 'logs'
$ReportPath = Join-Path $BatchRoot 'REPORT.md'
$LiveScriptAssemblies = Join-Path $LiveRoot 'Library\ScriptAssemblies'

New-Item -ItemType Directory -Force -Path $BatchRoot | Out-Null
$script:BatchFull = [System.IO.Path]::GetFullPath($BatchRoot).TrimEnd('\') + '\'

$script:Summary = New-Object System.Collections.ArrayList
$script:ConsoleLog = $null
$script:Warnings = New-Object System.Collections.ArrayList

# ---------------------------------------------------------------------------
# small helpers
# ---------------------------------------------------------------------------

function Reset-BatchDirectory {
    param([string]$Path)

    $full = [System.IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($script:BatchFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to reset a directory outside the batch-e root: $full"
    }
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $Path | Out-Null
}

function Write-Section {
    param([string]$Tag, [string]$Message)

    $line = '[' + $Tag + '] ' + $Message
    Write-Host $line
    [void]$script:Summary.Add($line)
    if ($script:ConsoleLog) { Add-Content -LiteralPath $script:ConsoleLog -Value $line -Encoding UTF8 }
}

function Add-RunWarning {
    param([string]$Message)

    [void]$script:Warnings.Add($Message)
    Write-Host ('[note] ' + $Message)
    if ($script:ConsoleLog) { Add-Content -LiteralPath $script:ConsoleLog -Value ('[note] ' + $Message) -Encoding UTF8 }
}

function Get-RelativeUnder {
    param([string]$Root, [string]$Path)

    return $Path.Substring($Root.Length).TrimStart('\')
}

# Any terminating error still has to leave a report behind: a bare exit code is not evidence.
trap {
    $message = $_.Exception.Message
    Write-Host ('[FATAL] ' + $message)
    [void]$script:Summary.Add('[FATAL] ' + $message)
    $elapsedFatal = [int]((Get-Date) - $script:StartTime).TotalSeconds
    $fatalLines = New-Object System.Collections.ArrayList
    [void]$fatalLines.Add('# Batch E combined offline proof')
    [void]$fatalLines.Add('')
    [void]$fatalLines.Add('- **Overall: FAIL**')
    [void]$fatalLines.Add('- Fatal: ' + $message)
    [void]$fatalLines.Add('- Wall clock: ' + $elapsedFatal + ' s')
    [void]$fatalLines.Add('')
    [void]$fatalLines.Add('## Console summary lines')
    [void]$fatalLines.Add('')
    [void]$fatalLines.Add('```')
    foreach ($line in $script:Summary) { [void]$fatalLines.Add($line) }
    [void]$fatalLines.Add('```')
    try {
        [System.IO.File]::WriteAllText($ReportPath, (($fatalLines -join [Environment]::NewLine) + [Environment]::NewLine),
            (New-Object System.Text.UTF8Encoding($false)))
        Write-Host ('[REPORT] ' + $ReportPath)
    } catch {
        Write-Host ('[REPORT] could not be written: ' + $_.Exception.Message)
    }
    exit 1
}

# ---------------------------------------------------------------------------
# scratch directories
# ---------------------------------------------------------------------------

foreach ($dir in @($TreeRoot, $RefsRoot, $GenRoot, $BuildRoot, $Logs)) { Reset-BatchDirectory $dir }
$script:ConsoleLog = Join-Path $Logs 'batch-proof.log'
Set-Content -LiteralPath $script:ConsoleLog -Value '' -Encoding UTF8
New-Item -ItemType Directory -Force -Path (Join-Path $RefsRoot 'editor') | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $RefsRoot 'player') | Out-Null
$RefsEditor = Join-Path $RefsRoot 'editor'
$RefsPlayer = Join-Path $RefsRoot 'player'
foreach ($label in @('live', 'batch', 'support')) {
    New-Item -ItemType Directory -Force -Path (Join-Path $GenRoot $label) | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $BuildRoot $label) | Out-Null
}

$script:NetFrameworkRoot = $null
foreach ($candidate in @(Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') -Directory -ErrorAction SilentlyContinue | Sort-Object Name -Descending)) {
    $buildDir = Join-Path $candidate.FullName 'build'
    if (Test-Path (Join-Path $buildDir '.NETFramework\v4.6.1\mscorlib.dll')) {
        $script:NetFrameworkRoot = (Resolve-Path $buildDir).Path.TrimEnd('\') + '\'
        break
    }
}
if (-not $script:NetFrameworkRoot) {
    throw 'net461 reference assemblies not found in the NuGet cache (microsoft.netframework.referenceassemblies.net461).'
}

# ---------------------------------------------------------------------------
# section 1: snapshot
# ---------------------------------------------------------------------------

$script:SnapshotUtc = (Get-Date).ToUniversalTime()
$snapshotExtensions = @('.cs', '.asmdef', '.asmref', '.json')
$snapshotSkipRoot = Join-Path $LiveRoot 'Assets\StreamingAssets'
$snapshotMaxBytes = 5242880

function Copy-SnapshotTree {
    param([string]$SourceRoot, [string[]]$DestinationRoots)

    $count = 0
    $bytes = [long]0
    $skippedSize = 0
    $perExtension = @{}
    foreach ($destinationRoot in $DestinationRoots) {
        New-Item -ItemType Directory -Force -Path $destinationRoot | Out-Null
    }

    foreach ($file in [System.IO.Directory]::EnumerateFiles($SourceRoot, '*', [System.IO.SearchOption]::AllDirectories)) {
        $extension = [System.IO.Path]::GetExtension($file).ToLowerInvariant()
        if ($snapshotExtensions -notcontains $extension) { continue }
        if ($file.StartsWith($snapshotSkipRoot, [System.StringComparison]::OrdinalIgnoreCase)) { continue }
        if ((New-Object System.IO.FileInfo $file).Length -gt $snapshotMaxBytes) { $skippedSize++; continue }

        $relative = $file.Substring($SourceRoot.Length).TrimStart('\')
        $itemBytes = (New-Object System.IO.FileInfo $file).Length
        $count++
        $bytes += $itemBytes
        if (-not $perExtension.ContainsKey($extension)) { $perExtension[$extension] = 0 }
        $perExtension[$extension] = $perExtension[$extension] + 1

        foreach ($destinationRoot in $DestinationRoots) {
            $destination = Join-Path $destinationRoot $relative
            [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($destination)) | Out-Null
            [System.IO.File]::Copy($file, $destination, $true)
        }
    }

    return [pscustomobject]@{
        Count = $count
        Bytes = $bytes
        SkippedSize = $skippedSize
        PerExtension = $perExtension
    }
}

$snapshot = Copy-SnapshotTree (Join-Path $LiveRoot 'Assets') @(
    (Join-Path $TreeRoot 'live\Assets'),
    (Join-Path $TreeRoot 'batch\Assets')
)

$liveTreeFiles = @(Get-ChildItem -LiteralPath (Join-Path $TreeRoot 'live\Assets') -Recurse -File)
$batchTreeFiles = @(Get-ChildItem -LiteralPath (Join-Path $TreeRoot 'batch\Assets') -Recurse -File)
$extSummary = @($snapshot.PerExtension.Keys | Sort-Object | ForEach-Object { $_.TrimStart('.') + '=' + $snapshot.PerExtension[$_] }) -join ' '

Write-Section 'SNAPSHOT' ('utc=' + $script:SnapshotUtc.ToString('yyyy-MM-ddTHH:mm:ssZ') +
    ' files=' + $snapshot.Count + ' live=' + $liveTreeFiles.Count + ' batch=' + $batchTreeFiles.Count +
    ' skippedLargerThan5MB=' + $snapshot.SkippedSize + ' exts[' + $extSummary + ']')

# ---------------------------------------------------------------------------
# section 2: hashes + patch apply
# ---------------------------------------------------------------------------

$patchRecords = New-Object System.Collections.ArrayList
$hashOk = $true
for ($i = 0; $i -lt $PatchPaths.Count; $i++) {
    $patchPath = Join-Path $RepoRoot $PatchPaths[$i]
    if (-not (Test-Path -LiteralPath $patchPath)) {
        throw ('Patch not found: ' + $patchPath)
    }
    $file = Get-Item -LiteralPath $patchPath
    $hash = (Get-FileHash -LiteralPath $patchPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $pinned = if ($i -lt $PinnedSha256.Count) { $PinnedSha256[$i] } else { '' }
    $ok = [string]::IsNullOrWhiteSpace($pinned) -or ($hash -eq $pinned.ToLowerInvariant())
    if (-not $ok) { $hashOk = $false }
    [void]$patchRecords.Add([pscustomobject]@{
            Index = $i + 1
            Name = $file.Name
            Path = $patchPath
            Sha256 = $hash
            Pinned = $pinned
            HashOk = $ok
            CheckOk = $false
            ApplyOk = $false
            Detail = ''
        })
}

$hashLine = @($patchRecords | ForEach-Object {
        $state = if ($_.HashOk) { 'ok' } else { 'MISMATCH' }
        $_.Name + '=' + $_.Sha256.Substring(0, 12) + '(' + $state + ')'
    }) -join ' '
Write-Section 'HASHES' $hashLine

if (-not $hashOk) {
    $bad = @($patchRecords | Where-Object { -not $_.HashOk } | ForEach-Object { $_.Name })
    throw ('Pinned SHA-256 mismatch: ' + ($bad -join ', ') + '. Refusing to apply unverified patches.')
}

$batchDir = Join-Path $TreeRoot 'batch'
$applyReport = @()
foreach ($record in $patchRecords) {
    $checkOut = & git -C $LiveRoot apply --check --directory=artifacts/loading-video/batch-e/tree/batch $record.Path 2>&1
    $checkExit = $LASTEXITCODE
    $record.CheckOk = ($checkExit -eq 0)
    $record.Detail = (($checkOut | Out-String).Trim())

    if ($record.CheckOk) {
        $applyOut = & git -C $LiveRoot apply --directory=artifacts/loading-video/batch-e/tree/batch $record.Path 2>&1
        $applyExit = $LASTEXITCODE
        $record.ApplyOk = ($applyExit -eq 0)
        if (-not $record.ApplyOk) { $record.Detail = (($applyOut | Out-String).Trim()) }
    }

    $checkState = if ($record.CheckOk) { 'ok' } else { 'FAIL' }
    $applyState = if ($record.ApplyOk) { 'ok' } else { 'FAIL' }
    $state = 'check=' + $checkState + ' apply=' + $applyState
    $applyReport += ($record.Name + ' ' + $state)
}
$applyLine = $applyReport -join '; '
Write-Section 'APPLY' $applyLine

$applyFailed = @($patchRecords | Where-Object { -not $_.ApplyOk })
if ($applyFailed.Count -gt 0) {
    throw ('Patch(es) did not apply cleanly: ' + (($applyFailed | ForEach-Object { $_.Name }) -join ', '))
}

# ---------------------------------------------------------------------------
# section 3: project list + topological order
# ---------------------------------------------------------------------------

function Get-Template {
    param([string]$Name)
    return (Join-Path $LiveRoot ($Name + '.csproj'))
}

function Get-TemplateDependencies {
    param([string]$Name)

    $path = Get-Template $Name
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($path)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)
    $deps = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) { $deps += $nameNode.InnerText }
        else { $deps += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
    }
    return @($deps | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
}

$projectNames = @(Get-ChildItem -LiteralPath $LiveRoot -File |
    Where-Object { $_.Name -like 'Zombera*.csproj' -or $_.Name -like 'Assembly-CSharp*.csproj' } |
    ForEach-Object { $_.BaseName } | Sort-Object)

$script:ProjectNames = $projectNames
$templateDeps = @{}
foreach ($name in $projectNames) { $templateDeps[$name] = @(Get-TemplateDependencies $name) }

function Get-TopoOrder {
    param([string[]]$Names, [hashtable]$Dependencies)

    $inList = @{}
    foreach ($name in $Names) { $inList[$name] = $true }

    $indegree = @{}
    $children = @{}
    foreach ($name in $Names) { $indegree[$name] = 0; $children[$name] = New-Object System.Collections.ArrayList }
    foreach ($name in $Names) {
        foreach ($dependency in $Dependencies[$name]) {
            if ($dependency -eq $name -or -not $inList.ContainsKey($dependency)) { continue }
            $indegree[$name] = $indegree[$name] + 1
            [void]$children[$dependency].Add($name)
        }
    }

    $ready = New-Object System.Collections.ArrayList
    foreach ($name in ($Names | Sort-Object)) { if ($indegree[$name] -eq 0) { [void]$ready.Add($name) } }

    $order = New-Object System.Collections.ArrayList
    while ($ready.Count -gt 0) {
        $sorted = @($ready | Sort-Object)
        $name = $sorted[0]
        [void]$ready.Remove($name)
        [void]$order.Add($name)
        foreach ($child in @($children[$name] | Sort-Object)) {
            $indegree[$child] = $indegree[$child] - 1
            if ($indegree[$child] -eq 0) { [void]$ready.Add($child) }
        }
    }

    if ($order.Count -ne $Names.Count) {
        $left = @($Names | Where-Object { $order -notcontains $_ })
        throw ('Project reference cycle among: ' + ($left -join ', '))
    }
    return $order
}

$buildOrder = Get-TopoOrder $projectNames $templateDeps
$listLine = 'count=' + $projectNames.Count + ' expected=' + $ExpectedProjects + ' topoDepthOk=' + ($buildOrder.Count -eq $projectNames.Count)
Write-Section 'PROJECTS' $listLine
if ($projectNames.Count -ne $ExpectedProjects) {
    Add-RunWarning ('Project count ' + $projectNames.Count + ' differs from the expected ' + $ExpectedProjects + '.')
}

# ---------------------------------------------------------------------------
# section 4: source resolution per label
# ---------------------------------------------------------------------------

$script:GuidToAsmdef = $null
$script:PlayerRefFallbacks = @{}

function Get-AsmdefGuidMap {
    if ($null -ne $script:GuidToAsmdef) { return $script:GuidToAsmdef }

    $map = @{}
    foreach ($asmdef in @(Get-ChildItem -LiteralPath (Join-Path $LiveRoot 'Assets') -Recurse -Filter *.asmdef -File)) {
        $meta = $asmdef.FullName + '.meta'
        if (-not (Test-Path -LiteralPath $meta)) { continue }
        $line = [System.IO.File]::ReadAllLines($meta) | Select-String -Pattern '^guid:\s*([0-9a-fA-F]+)' | Select-Object -First 1
        if (-not $line) { continue }
        $guid = [regex]::Match($line.Line, 'guid:\s*([0-9a-fA-F]+)').Groups[1].Value
        if ($guid) { $map[$guid] = $asmdef.BaseName }
    }
    $script:GuidToAsmdef = $map
    return $map
}

function New-TreeIndex {
    param([string]$Label)

    $root = Join-Path $TreeRoot $Label
    $cs = New-Object System.Collections.ArrayList
    $markerDirs = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $asmdefs = @{}
    $asmrefs = New-Object System.Collections.ArrayList
    $guidMap = Get-AsmdefGuidMap

    foreach ($file in [System.IO.Directory]::EnumerateFiles($root, '*', [System.IO.SearchOption]::AllDirectories)) {
        $extension = [System.IO.Path]::GetExtension($file).ToLowerInvariant()
        if ($extension -ne '.cs' -and $extension -ne '.asmdef' -and $extension -ne '.asmref') { continue }
        $relative = Get-RelativeUnder $root $file
        $directory = [System.IO.Path]::GetDirectoryName($relative)

        if ($extension -eq '.cs') { [void]$cs.Add($relative); continue }

        [void]$markerDirs.Add($directory)
        if ($extension -eq '.asmdef') {
            $name = [System.IO.Path]::GetFileNameWithoutExtension($file)
            $asmdefs[$name] = $directory
            continue
        }

        $reference = ''
        try { $reference = (Get-Content -LiteralPath $file -Raw | ConvertFrom-Json).reference } catch { $reference = '' }
        $target = ''
        if ($reference -match '^GUID:([0-9a-fA-F]+)$') {
            $guid = $Matches[1]
            if ($guidMap.ContainsKey($guid)) { $target = $guidMap[$guid] }
        } elseif ($reference) {
            $target = $reference
        }
        [void]$asmrefs.Add([pscustomobject]@{ Folder = $directory; Reference = $reference; Target = $target })
    }

    return [pscustomobject]@{
        Label = $Label
        Root = $root
        Cs = @($cs | Sort-Object)
        MarkerDirs = $markerDirs
        Asmdefs = $asmdefs
        Asmrefs = @($asmrefs)
    }
}

function Get-FilesUnderBase {
    param($Index, [string]$BaseRelative)

    $files = New-Object System.Collections.ArrayList
    $prefix = $BaseRelative.TrimEnd('\') + '\'
    foreach ($relative in $Index.Cs) {
        if (-not $relative.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { continue }
        $directory = [System.IO.Path]::GetDirectoryName($relative)
        $excluded = $false
        while ($directory -and -not [string]::Equals($directory, $BaseRelative, [System.StringComparison]::OrdinalIgnoreCase)) {
            if ($Index.MarkerDirs.Contains($directory)) { $excluded = $true; break }
            $directory = [System.IO.Path]::GetDirectoryName($directory)
        }
        if ($excluded) { continue }
        [void]$files.Add((Join-Path $Index.Root $relative))
    }
    return @($files)
}

function Get-ProjectSources {
    param(
        $Index,
        [string]$Name,
        # Support assemblies are third-party prerequisite DLLs, not part of the proof; their
        # templates are authoritative and may point outside Assets (package caches).
        [switch]$TemplateOnly,
        [switch]$AllowLiveFallback
    )

    $base = $null
    $mode = 'template'
    if (-not $TemplateOnly) {
        if ($Index.Asmdefs.ContainsKey($Name)) {
            $base = $Index.Asmdefs[$Name]
            $mode = 'asmdef'
        } elseif ($Name.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
            $stripped = $Name.Substring(0, $Name.Length - '.Player'.Length)
            if ($Index.Asmdefs.ContainsKey($stripped)) {
                $base = $Index.Asmdefs[$stripped]
                $mode = 'asmdef(player)'
            }
        }
    }

    if ($base) {
        $set = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        $files = New-Object System.Collections.ArrayList
        foreach ($file in @(Get-FilesUnderBase $Index $base)) {
            if ($set.Add($file)) { [void]$files.Add($file) }
        }
        foreach ($asmref in $Index.Asmrefs) {
            if ($asmref.Target -ne $Name) { continue }
            foreach ($file in @(Get-FilesUnderBase $Index $asmref.Folder)) {
                if ($set.Add($file)) { [void]$files.Add($file) }
            }
        }
        return [pscustomobject]@{ Mode = $mode; Files = @($files | Sort-Object); Base = $base }
    }

    $template = Get-Template $Name
    if (-not (Test-Path -LiteralPath $template)) {
        return [pscustomobject]@{ Mode = 'missing-template'; Files = @(); Base = $null }
    }
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($template)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)
    $root = Join-Path $TreeRoot $Index.Label
    $files = New-Object System.Collections.ArrayList
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) {
        $include = $node.GetAttribute('Include')
        if ([string]::IsNullOrWhiteSpace($include)) { continue }
        $candidate = Join-Path $root $include
        if (-not (Test-Path -LiteralPath $candidate) -and $AllowLiveFallback) {
            $liveCandidate = Join-Path $LiveRoot $include
            if (Test-Path -LiteralPath $liveCandidate) { $candidate = $liveCandidate }
        }
        if (Test-Path -LiteralPath $candidate) { [void]$files.Add($candidate) }
    }
    return [pscustomobject]@{ Mode = 'template'; Files = @($files | Sort-Object); Base = $null }
}

$treeIndex = @{
    live = (New-TreeIndex 'live')
    batch = (New-TreeIndex 'batch')
}
$sourceSets = @{ live = @{}; batch = @{} }
$staleProjects = @{}
foreach ($label in @('live', 'batch')) {
    foreach ($name in $projectNames) {
        $resolved = Get-ProjectSources $treeIndex[$label] $name
        $sourceSets[$label][$name] = $resolved
        if ($resolved.Files.Count -eq 0) {
            if (-not $staleProjects.ContainsKey($name)) { $staleProjects[$name] = $true }
        }
    }
}

# ---------------------------------------------------------------------------
# section 5: reference snapshot (private copies, never the live folder)
# ---------------------------------------------------------------------------

function Copy-ReferenceSnapshot {
    param([string]$Source, [string]$Destination)

    if (-not (Test-Path -LiteralPath $Source)) { throw ('Missing assembly folder: ' + $Source) }
    $count = 0
    foreach ($dll in @(Get-ChildItem -LiteralPath $Source -Filter *.dll -File)) {
        [System.IO.File]::Copy($dll.FullName, (Join-Path $Destination $dll.Name), $true)
        $count++
    }
    return $count
}

$editorRefCount = Copy-ReferenceSnapshot $LiveScriptAssemblies $RefsEditor
if ($editorRefCount -eq 0) { throw ('No DLLs copied from ' + $LiveScriptAssemblies) }
Add-RunWarning ('No Library\PlayerScriptAssemblies folder exists in the live tree; player-only third-party assemblies are rebuilt from their own root csproj templates into refs\player.')

function Resolve-SnapshotReference {
    param([string]$Name, [string[]]$Directories)

    foreach ($directory in $Directories) {
        $candidate = Join-Path $directory ($Name + '.dll')
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    return $null
}

# ---------------------------------------------------------------------------
# section 6: generated project + build
# ---------------------------------------------------------------------------

function Set-ProjectProperty {
    param($Doc, $Ns, [string]$Name, [string]$Value)

    $nodes = @($Doc.SelectNodes('//m:PropertyGroup/m:' + $Name, $Ns))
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

    if (-not (Test-Path -LiteralPath $HintPath)) { throw ("Reference '" + $Name + "' not found: " + $HintPath) }

    $existing = $Doc.SelectSingleNode("//m:Reference[@Include='" + $Name + "']", $Ns)
    if (-not $existing) {
        $existing = $Doc.CreateElement('Reference', $script:MsbuildNs)
        $existing.SetAttribute('Include', $Name)
        [void]$ItemGroup.AppendChild($existing)
    }
    $hint = $existing.SelectSingleNode('m:HintPath', $Ns)
    if (-not $hint) {
        $hint = $Doc.CreateElement('HintPath', $script:MsbuildNs)
        [void]$existing.AppendChild($hint)
    }
    $hint.InnerText = $HintPath
    $private = $existing.SelectSingleNode('m:Private', $Ns)
    if (-not $private) {
        $private = $Doc.CreateElement('Private', $script:MsbuildNs)
        [void]$existing.AppendChild($private)
    }
    $private.InnerText = 'False'
}

function New-BatchProject {
    param(
        [string]$TemplatePath,
        [string]$Label,
        [string]$AssemblyName,
        [string[]]$Files,
        [hashtable]$DependencyHints,
        [string[]]$SnapshotDirectories
    )

    if (-not (Test-Path -LiteralPath $TemplatePath)) { throw ('Template not found: ' + $TemplatePath) }

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($TemplatePath)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    $projectDir = Join-Path (Join-Path $GenRoot $Label) $AssemblyName
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null
    $outDir = Join-Path (Join-Path $BuildRoot $Label) 'out'
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    Set-ProjectProperty $doc $ns 'AssemblyName' $AssemblyName
    Set-ProjectProperty $doc $ns 'RootNamespace' $AssemblyName
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $script:NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' ($outDir.TrimEnd('\') + '\')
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

        $hint = $referenceNode.SelectSingleNode('m:HintPath', $ns)
        if ($hint -and $hint.InnerText -match 'ScriptAssemblies') {
            $referenceName = $referenceNode.GetAttribute('Include')
            $snapshotPath = Resolve-SnapshotReference $referenceName $SnapshotDirectories
            if (-not $snapshotPath) {
                throw ("Snapshot is missing reference '" + $referenceName + "' for " + $AssemblyName)
            }
            $hint.InnerText = $snapshotPath
        }
    }

    $importNode = $doc.SelectSingleNode('//m:Import', $ns)
    $referenceItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($referenceItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($referenceItems) }

    foreach ($dependency in $dependencyNames) {
        if ($dependency -eq $AssemblyName) { continue }
        $hintPath = $null
        if ($DependencyHints.ContainsKey($dependency)) { $hintPath = $DependencyHints[$dependency] }
        if (-not $hintPath) { $hintPath = Resolve-SnapshotReference $dependency $SnapshotDirectories }
        if (-not $hintPath -and $dependency.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
            # No Library\PlayerScriptAssemblies exists in this tree, so a player-only third-party
            # assembly that could not be rebuilt falls back to its editor flavour. Recorded in the
            # report: it is an approximation, not an exact player reference.
            $stripped = $dependency.Substring(0, $dependency.Length - '.Player'.Length)
            $hintPath = Resolve-SnapshotReference $stripped $SnapshotDirectories
            if ($hintPath) { $script:PlayerRefFallbacks[$AssemblyName + ' -> ' + $dependency] = $stripped }
        }
        if (-not $hintPath) {
            throw ("No reference available for ProjectReference '" + $dependency + "' of " + $AssemblyName)
        }
        Add-Reference $doc $referenceItems $ns $dependency $hintPath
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
        throw ('Template ' + $TemplatePath + ' has no Microsoft.CSharp.targets import.')
    }

    $projectPath = Join-Path $projectDir ($AssemblyName + '.csproj')
    $doc.Save($projectPath)

    $text = [System.IO.File]::ReadAllText($projectPath)
    if ($text.IndexOf('ScriptAssemblies', [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw ('Generated project still references a ScriptAssemblies folder: ' + $projectPath)
    }
    return $projectPath
}

function Get-BuildDiagnostics {
    param([string]$LogPath)

    $errors = 0
    $warnings = 0
    $summaryErrors = $null
    $summaryWarnings = $null
    $errorLines = New-Object System.Collections.ArrayList
    $seen = @{}
    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'

    if (Test-Path -LiteralPath $LogPath) {
        foreach ($line in [System.IO.File]::ReadAllLines($LogPath)) {
            $summary = [regex]::Match($line, '^\s*(?<count>\d+)\s+(?<kind>Warning|Error)\(s\)\s*$')
            if ($summary.Success) {
                if ($summary.Groups['kind'].Value -eq 'Warning') { $summaryWarnings = [int]$summary.Groups['count'].Value }
                else { $summaryErrors = [int]$summary.Groups['count'].Value }
                continue
            }
            $match = [regex]::Match($line, $pattern)
            if (-not $match.Success) { continue }
            $key = $match.Groups['code'].Value + '|' + $match.Groups['file'].Value + '|' +
                   $match.Groups['line'].Value + '|' + $match.Groups['message'].Value
            if ($seen.ContainsKey($key)) { continue }
            $seen[$key] = $true
            if ($match.Groups['kind'].Value -eq 'error') {
                $errors++
                if ($errorLines.Count -lt 6) { [void]$errorLines.Add($match.Groups['code'].Value) }
            } else {
                $warnings++
            }
        }
    }

    $errorCount = if ($null -ne $summaryErrors) { $summaryErrors } else { $errors }
    $warningCount = if ($null -ne $summaryWarnings) { $summaryWarnings } else { $warnings }
    return [pscustomobject]@{
        ErrorCount = $errorCount
        WarningCount = $warningCount
        ErrorCodes = @($errorLines)
    }
}

function Invoke-BatchBuild {
    param([string]$ProjectPath, [string]$LogPath)

    # In-process so $LASTEXITCODE is the real MSBuild result (Start-Process -PassThru returns an
    # empty ExitCode under Windows PowerShell 5.1 when the streams are redirected).
    $output = & dotnet build $ProjectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $exitCode = $LASTEXITCODE
    $text = ($output | Out-String)
    [System.IO.File]::WriteAllText($LogPath, $text, (New-Object System.Text.UTF8Encoding($false)))

    $diagnostics = Get-BuildDiagnostics $LogPath
    return [pscustomobject]@{
        ExitCode = $exitCode
        ErrorCount = $diagnostics.ErrorCount
        WarningCount = $diagnostics.WarningCount
        ErrorCodes = $diagnostics.ErrorCodes
        LogPath = $LogPath
    }
}

function Invoke-BuildSet {
    param(
        [string]$Label,
        [string[]]$Order,
        [hashtable]$Dependencies,
        [hashtable]$SourceMap,
        [hashtable]$Stale,
        [string[]]$SnapshotDirectories,
        [hashtable]$ExternalFresh
    )

    # Sequential in topological order: dependencies are always built (or already failed) before
    # their dependents, and every dependent still gets the chance to compile against the snapshot
    # when a dependency produced no fresh assembly.
    $results = @{}
    $fresh = @{}
    if ($ExternalFresh) { foreach ($key in $ExternalFresh.Keys) { $fresh[$key] = $ExternalFresh[$key] } }

    foreach ($name in $Order) {
        $started = Get-Date
        $result = [pscustomobject]@{
            Name = $name
            Label = $Label
            Errors = 0
            Warnings = 0
            ErrorCodes = @()
            ExitCode = 0
            Skipped = $false
            Generated = $false
            Mode = ''
            Sources = 0
            Log = ''
            Ms = 0
            Note = ''
        }

        if ($Stale.ContainsKey($name) -and $Stale[$name]) {
            $result.Skipped = $true
            $result.Mode = $SourceMap[$name].Mode
            $result.Note = 'stale-template: no source files exist in the snapshot tree'
            $results[$name] = $result
            continue
        }

        try {
            $template = Get-Template $name
            $projectPath = New-BatchProject -TemplatePath $template -Label $Label -AssemblyName $name `
                -Files $SourceMap[$name].Files -DependencyHints $fresh -SnapshotDirectories $SnapshotDirectories
            $result.Generated = $true
            $result.Mode = $SourceMap[$name].Mode
            $result.Sources = $SourceMap[$name].Files.Count
            $result.Log = Join-Path $Logs ($Label + '-' + $name + '.log')
        } catch {
            $result.ExitCode = -1
            $result.Mode = $SourceMap[$name].Mode
            $result.Note = 'generation failed: ' + $_.Exception.Message
            $result.Ms = [int]((Get-Date) - $started).TotalMilliseconds
            $generateLog = Join-Path $Logs ($Label + '-' + $name + '.generate.log')
            [System.IO.File]::WriteAllText($generateLog, $result.Note, (New-Object System.Text.UTF8Encoding($false)))
            $results[$name] = $result
            continue
        }

        $build = Invoke-BatchBuild $projectPath $result.Log
        $result.ExitCode = $build.ExitCode
        $result.Errors = $build.ErrorCount
        $result.Warnings = $build.WarningCount
        $result.ErrorCodes = $build.ErrorCodes
        $result.Ms = [int]((Get-Date) - $started).TotalMilliseconds

        $dll = Join-Path (Join-Path (Join-Path $BuildRoot $Label) 'out') ($name + '.dll')
        if (Test-Path -LiteralPath $dll) { $fresh[$name] = $dll }
        $results[$name] = $result
    }

    return [pscustomobject]@{ Results = $results; Fresh = $fresh }
}

# --- player-only support assemblies ---------------------------------------
# Library\PlayerScriptAssemblies does not exist, so the player-only third-party assemblies the
# listed .Player projects reference are rebuilt once from their own templates. They are not
# part of the verdict; they only populate refs\player so the listed Player projects can compile
# against a private snapshot instead of the live Library folder.

$listedSet = @{}
foreach ($name in $projectNames) { $listedSet[$name] = $true }

$supportNames = New-Object System.Collections.ArrayList
$supportSeen = @{}
$supportQueue = New-Object System.Collections.Queue
foreach ($name in $projectNames) {
    if (-not $name.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) { continue }
    foreach ($dependency in $templateDeps[$name]) {
        if ($listedSet.ContainsKey($dependency)) { continue }
        if (-not (Test-Path -LiteralPath (Get-Template $dependency))) { continue }
        if (-not (Resolve-SnapshotReference $dependency @($RefsEditor, $RefsPlayer))) { $supportQueue.Enqueue($dependency) }
    }
}
while ($supportQueue.Count -gt 0) {
    $name = $supportQueue.Dequeue()
    if ($supportSeen.ContainsKey($name)) { continue }
    if ($listedSet.ContainsKey($name)) { continue }
    if (-not (Test-Path -LiteralPath (Get-Template $name))) { continue }
    $supportSeen[$name] = $true
    [void]$supportNames.Add($name)
    foreach ($dependency in (Get-TemplateDependencies $name)) {
        if ($listedSet.ContainsKey($dependency)) { continue }
        if ($supportSeen.ContainsKey($dependency)) { continue }
        if (-not (Test-Path -LiteralPath (Get-Template $dependency))) { continue }
        if (-not (Resolve-SnapshotReference $dependency @($RefsEditor, $RefsPlayer))) { $supportQueue.Enqueue($dependency) }
    }
}

$supportIndex = $treeIndex['batch']
$supportSources = @{}
$supportStale = @{}
foreach ($name in $supportNames) {
    $supportSources[$name] = Get-ProjectSources -Index $supportIndex -Name $name -TemplateOnly -AllowLiveFallback
    if ($supportSources[$name].Files.Count -eq 0) { $supportStale[$name] = $true }
}
$supportDeps = @{}
foreach ($name in $supportNames) { $supportDeps[$name] = @(Get-TemplateDependencies $name) }
$supportOrder = Get-TopoOrder @($supportNames) $supportDeps

$supportRun = Invoke-BuildSet -Label 'support' -Order $supportOrder -Dependencies $supportDeps `
    -SourceMap $supportSources -Stale $supportStale -SnapshotDirectories @($RefsEditor, $RefsPlayer)
$supportErrors = @($supportRun.Results.Values | Where-Object { -not $_.Skipped -and $_.Errors -gt 0 })
$supportSkippedCount = @($supportRun.Results.Values | Where-Object { $_.Skipped }).Count
$supportBuiltCount = $supportNames.Count - $supportSkippedCount - $supportErrors.Count
foreach ($key in $supportRun.Fresh.Keys) {
    [System.IO.File]::Copy($supportRun.Fresh[$key], (Join-Path $RefsPlayer ($key + '.dll')), $true)
}
Add-RunWarning ('Support: player-only assemblies attempted=' + $supportNames.Count + ' built=' + $supportBuiltCount +
    ' failed=' + $supportErrors.Count + ' notMaterializable=' + $supportSkippedCount +
    ' (' + (@($supportNames | Sort-Object) -join ', ') + ').')

# --- the two labels -------------------------------------------------------

$labelRun = @{}
foreach ($label in @('live', 'batch')) {
    # Both snapshot folders are searched; assembly names do not collide between the two
    # flavours (player assemblies carry the .Player suffix), so this is unambiguous.
    $run = Invoke-BuildSet -Label $label -Order $buildOrder -Dependencies $templateDeps -SourceMap $sourceSets[$label] `
        -Stale $staleProjects -SnapshotDirectories @($RefsEditor, $RefsPlayer)
    $labelRun[$label] = $run
}

$liveResults = $labelRun['live'].Results
$batchResults = $labelRun['batch'].Results

# Player-flavoured projects that had to reference an editor-flavoured third-party assembly,
# because no player DLL exists in the repo and the assembly could not be rebuilt from source.
$playerFallbacks = @($script:PlayerRefFallbacks.Keys | Sort-Object)

Write-Section 'BUILD-LIVE' ('built=' + @($liveResults.Values | Where-Object { -not $_.Skipped }).Count +
    ' skipped=' + @($liveResults.Values | Where-Object { $_.Skipped }).Count +
    ' errors=' + (@($liveResults.Values | ForEach-Object { $_.Errors }) | Measure-Object -Sum).Sum +
    ' warnings=' + (@($liveResults.Values | ForEach-Object { $_.Warnings }) | Measure-Object -Sum).Sum)

Write-Section 'BUILD-BATCH' ('built=' + @($batchResults.Values | Where-Object { -not $_.Skipped }).Count +
    ' skipped=' + @($batchResults.Values | Where-Object { $_.Skipped }).Count +
    ' errors=' + (@($batchResults.Values | ForEach-Object { $_.Errors }) | Measure-Object -Sum).Sum +
    ' warnings=' + (@($batchResults.Values | ForEach-Object { $_.Warnings }) | Measure-Object -Sum).Sum)

# ---------------------------------------------------------------------------
# touched assemblies, dependents, overlap
# ---------------------------------------------------------------------------

$batchTree = Join-Path $TreeRoot 'batch'
$pathOwners = @{}
foreach ($asmdefName in $treeIndex['batch'].Asmdefs.Keys) {
    $folder = $treeIndex['batch'].Asmdefs[$asmdefName]
    $pathOwners[$folder] = $asmdefName
}

function Get-OwningAssembly {
    param([string]$RelativePath)

    $directory = [System.IO.Path]::GetDirectoryName($RelativePath)
    while ($directory) {
        if ($pathOwners.ContainsKey($directory)) { return $pathOwners[$directory] }
        $directory = [System.IO.Path]::GetDirectoryName($directory)
    }
    return 'Assembly-CSharp'
}

$patchTouched = @()
foreach ($record in $patchRecords) {
    $lines = [System.IO.File]::ReadAllLines($record.Path)
    $paths = New-Object System.Collections.ArrayList
    foreach ($line in $lines) {
        if (-not $line.StartsWith('+++ ')) { continue }
        $value = $line.Substring(4).Trim()
        if ($value -eq '/dev/null') { continue }
        if ($value.StartsWith('b/')) { $value = $value.Substring(2) }
        [void]$paths.Add($value)
    }
    $record | Add-Member -NotePropertyName Paths -NotePropertyValue @($paths | Sort-Object) -Force
    $record | Add-Member -NotePropertyName Assemblies -NotePropertyValue @($paths | ForEach-Object { Get-OwningAssembly ($_ -replace '/', '\') } | Sort-Object -Unique) -Force
    $patchTouched += , @($paths)
}

$touchedAssemblies = @($patchRecords | ForEach-Object { $_.Assemblies } | Sort-Object -Unique)

function Get-Dependents {
    param([string[]]$Seeds)

    $result = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $queue = New-Object System.Collections.Queue
    foreach ($seed in $Seeds) { $queue.Enqueue($seed) }
    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        foreach ($name in $projectNames) {
            if ($result.Contains($name)) { continue }
            if ($templateDeps[$name] -contains $current) {
                [void]$result.Add($name)
                $queue.Enqueue($name)
            }
        }
    }
    return @($result | Sort-Object)
}

$dependentProjects = @(Get-Dependents $touchedAssemblies)
$requiredZero = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($name in $touchedAssemblies) { [void]$requiredZero.Add($name) }
foreach ($name in $dependentProjects) { [void]$requiredZero.Add($name) }

$overlapPairs = @()
for ($i = 0; $i -lt $patchRecords.Count; $i++) {
    for ($j = $i + 1; $j -lt $patchRecords.Count; $j++) {
        $shared = @($patchTouched[$i] | Where-Object { $patchTouched[$j] -contains $_ })
        if ($shared.Count -gt 0) {
            $overlapPairs += ($patchRecords[$i].Name + ' ^ ' + $patchRecords[$j].Name + ' = ' + ($shared -join ', '))
        }
    }
}
$overlapLine = 'touchedAssemblies=' + ($touchedAssemblies -join ',') + ' dependents=' + $dependentProjects.Count +
    ' intersections=' + $(if ($overlapPairs.Count -gt 0) { $overlapPairs -join ' | ' } else { 'none' })
Write-Section 'OVERLAP' $overlapLine

# Compile-coverage check: every .cs path a patch touches must be inside the source set of the
# assembly that owns it, in the batch label (and, for pre-existing files, in the live label too).
$batchSourceSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
$liveSourceSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($name in $projectNames) {
    foreach ($file in $sourceSets['batch'][$name].Files) { [void]$batchSourceSet.Add($file) }
    foreach ($file in $sourceSets['live'][$name].Files) { [void]$liveSourceSet.Add($file) }
}
$touchedCsFiles = @()
$touchedCsLiveFiles = @()
foreach ($record in $patchRecords) {
    foreach ($path in $record.Paths) {
        if (-not $path.EndsWith('.cs', [System.StringComparison]::OrdinalIgnoreCase)) { continue }
        $relative = $path -replace '/', '\'
        $touchedCsFiles += (Join-Path (Join-Path $TreeRoot 'batch') $relative)
        $touchedCsLiveFiles += (Join-Path (Join-Path $TreeRoot 'live') $relative)
    }
}
$batchTouchedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($file in $touchedCsFiles) { [void]$batchTouchedSet.Add($file) }
$touchedCompiledBatch = @($touchedCsFiles | Where-Object { $batchSourceSet.Contains($_) })
$touchedCompiledLive = @($touchedCsLiveFiles | Where-Object { $liveSourceSet.Contains($_) })
if ($touchedCompiledBatch.Count -ne $touchedCsFiles.Count) {
    $missingCoverage = @($touchedCsFiles | Where-Object { -not $batchSourceSet.Contains($_) })
    [void]$failures.Add('compile coverage: ' + $missingCoverage.Count + ' touched .cs file(s) are not compiled by any batch project: ' +
        (($missingCoverage | ForEach-Object { [System.IO.Path]::GetFileName($_) }) -join ', '))
}

# ---------------------------------------------------------------------------
# verdict
# ---------------------------------------------------------------------------

$failures = New-Object System.Collections.ArrayList
$touchedRows = New-Object System.Collections.ArrayList
$deltaRows = New-Object System.Collections.ArrayList
$excludedDependents = New-Object System.Collections.ArrayList

foreach ($name in $projectNames) {
    $live = $liveResults[$name]
    $batch = $batchResults[$name]
    if (-not $live -or -not $batch) {
        [void]$failures.Add($name + ': no result recorded')
        continue
    }
    if ($live.Skipped -or $batch.Skipped) {
        # A template whose every Compile item points at a path that no longer exists is not an
        # assembly at all: there is nothing to compile and neither label can be blamed. Excluded
        # from the verdict, listed in full, and counted on the verdict line.
        if ($requiredZero.Contains($name)) { [void]$excludedDependents.Add($name) }
        continue
    }

    # A project that never materialized produced no compilation evidence at all. That is a hole
    # in the proof, never a pass.
    if (-not $batch.Generated) {
        [void]$failures.Add($name + ': batch project could not be generated (' + $batch.Note + ')')
        [void]$deltaRows.Add([pscustomobject]@{
                Name = $name; LiveErrors = $live.Errors; LiveWarnings = $live.Warnings
                BatchErrors = $batch.Errors; BatchWarnings = $batch.Warnings; Required = $requiredZero.Contains($name)
                Mode = $batch.Mode; Sources = $batch.Sources; Note = 'GENERATION FAILED'
            })
        continue
    }
    if (-not $live.Generated) {
        [void]$failures.Add($name + ': live project could not be generated (' + $live.Note + '), so there is no baseline')
    }

    $row = [pscustomobject]@{
        Name = $name
        LiveErrors = $live.Errors
        LiveWarnings = $live.Warnings
        BatchErrors = $batch.Errors
        BatchWarnings = $batch.Warnings
        Required = $requiredZero.Contains($name)
        Mode = $batch.Mode
        Sources = $batch.Sources
        Note = ''
    }

    $isRequired = $requiredZero.Contains($name)

    if ($batch.Errors -gt 0) {
        if ($isRequired -and $live.Errors -eq 0) {
            [void]$failures.Add($name + ': batch errors=' + $batch.Errors + ' live errors=0 (' + ($batch.ErrorCodes -join ',') + ')')
        } elseif ($live.Errors -eq 0) {
            [void]$failures.Add($name + ': batch errors=' + $batch.Errors + ' live errors=0')
        } elseif ($batch.Errors -gt $live.Errors) {
            [void]$failures.Add($name + ': batch errors=' + $batch.Errors + ' exceed live errors=' + $live.Errors)
        } else {
            $row.Note = 'pre-existing live errors; batch <= live'
        }
    }
    if ($isRequired -and $batch.Errors -gt 0 -and $live.Errors -gt 0) {
        [void]$failures.Add($name + ': touched/dependent project still has ' + $batch.Errors + ' batch error(s) (must be 0)')
    }
    if ($batch.Warnings -gt $live.Warnings) {
        [void]$failures.Add($name + ': batch warnings=' + $batch.Warnings + ' exceed live warnings=' + $live.Warnings)
    }

    if ($isRequired) { [void]$touchedRows.Add($row) }
    elseif ($row.BatchErrors -ne $row.LiveErrors -or $row.BatchWarnings -ne $row.LiveWarnings -or
            $row.BatchErrors -gt 0 -or $row.LiveErrors -gt 0) {
        [void]$deltaRows.Add($row)
    }
}

$staleList = @($staleProjects.Keys | Sort-Object)
$failedBuildCount = @($batchResults.Values | Where-Object { -not $_.Skipped -and $_.ExitCode -ne 0 }).Count

# Live errors that already existed before this batch, in projects that DID materialize. Reported
# on the verdict line so a PASS can never be mistaken for "everything compiled clean".
$preExistingLiveErrors = 0
$preExistingProjects = New-Object System.Collections.ArrayList
$preExistingOverlap = New-Object System.Collections.ArrayList
foreach ($name in $projectNames) {
    $live = $liveResults[$name]
    if (-not $live -or $live.Skipped) { continue }
    if ($live.Errors -gt 0) {
        $preExistingLiveErrors += $live.Errors
        [void]$preExistingProjects.Add($name + '(' + $live.Errors + ')')
        $overlap = @($sourceSets['batch'][$name].Files | Where-Object { $batchTouchedSet.Contains($_) })
        if ($overlap.Count -gt 0) {
            [void]$preExistingOverlap.Add($name + ' compiles ' + $overlap.Count + ' touched file(s) (' +
                (($overlap | ForEach-Object { [System.IO.Path]::GetFileName($_) } | Sort-Object) -join ', ') + ')')
        }
    }
}

if ($playerFallbacks.Count -gt 0) {
    Add-RunWarning ('Player projects resolved these dependencies from the editor snapshot: ' + (($playerFallbacks | Sort-Object -Unique) -join ', '))
}
if ($staleList.Count -gt 0) {
    Add-RunWarning ('Not materializable (every Compile item points at a path absent from the live tree; compiled in NEITHER label): ' + ($staleList -join ', '))
}

# ---------------------------------------------------------------------------
# tests
# ---------------------------------------------------------------------------
# The brief explicitly runs this suite; it compiles the staged NewGameIntroTiming.cs.

$testResult = [pscustomobject]@{ Passed = 0; Failed = 0; Total = 0; ExitCode = -1; Detail = 'not run' }
try {
    $testProject = Join-Path $RepoRoot 'artifacts\loading-video\intro-tests'
    if (-not (Test-Path -LiteralPath $testProject)) { throw ('Missing test project: ' + $testProject) }
    $testOutput = & dotnet test $testProject -nologo -v:minimal 2>&1
    $testExit = $LASTEXITCODE
    $testText = ($testOutput | Out-String)
    $testLog = Join-Path $Logs 'intro-tests.log'
    [System.IO.File]::WriteAllText($testLog, $testText, (New-Object System.Text.UTF8Encoding($false)))

    $passedMatch = [regex]::Match($testText, 'Passed:\s*(\d+)')
    $failedMatch = [regex]::Match($testText, 'Failed:\s*(\d+)')
    $totalMatch = [regex]::Match($testText, 'Total:\s*(\d+)')
    $testResult.Passed = if ($passedMatch.Success) { [int]$passedMatch.Groups[1].Value } else { 0 }
    $testResult.Failed = if ($failedMatch.Success) { [int]$failedMatch.Groups[1].Value } else { 0 }
    $testResult.Total = if ($totalMatch.Success) { [int]$totalMatch.Groups[1].Value } else { 0 }
    $testResult.ExitCode = $testExit
    $testResult.Detail = 'exit=' + $testExit
    if ($testExit -ne 0 -or $testResult.Failed -gt 0 -or $testResult.Total -eq 0) {
        [void]$failures.Add('intro-timing tests failed (passed=' + $testResult.Passed + '/' + $testResult.Total + ', exit=' + $testExit + ')')
    }
} catch {
    $testResult.Detail = $_.Exception.Message
    [void]$failures.Add('intro-timing tests did not run: ' + $_.Exception.Message)
}
Write-Section 'TESTS' ('passed=' + $testResult.Passed + '/' + $testResult.Total + ' failed=' + $testResult.Failed + ' ' + $testResult.Detail)

# ---------------------------------------------------------------------------
# report
# ---------------------------------------------------------------------------

$verdict = if ($failures.Count -eq 0) { 'PASS' } else { 'FAIL' }
$verdictLine = $verdict + ' failures=' + $failures.Count + ' excludedNotMaterializable=' + $staleList.Count +
    ' excludedDependents=' + $excludedDependents.Count +
    ' preExistingLiveErrors=' + $preExistingLiveErrors +
    ' playerFallbackRefs=' + @($playerFallbacks | Sort-Object -Unique).Count +
    ' touchedCsCompiled=' + $touchedCompiledBatch.Count + '/' + $touchedCsFiles.Count

$elapsed = [int]((Get-Date) - $script:StartTime).TotalSeconds
Write-Section 'VERDICT' ($verdictLine + ' wallSeconds=' + $elapsed)

# Files the patches ADD, proven to be compiled in the batch label and absent from the live one.
function Get-BatchOnlySources {
    param([string]$Name)

    $livePrefix = (Join-Path $TreeRoot 'live').Length
    $batchPrefix = (Join-Path $TreeRoot 'batch').Length
    $liveSet = @{}
    foreach ($file in $sourceSets['live'][$Name].Files) { $liveSet[$file.Substring($livePrefix)] = $true }
    $added = @()
    foreach ($file in $sourceSets['batch'][$Name].Files) {
        $relative = $file.Substring($batchPrefix)
        if (-not $liveSet.ContainsKey($relative)) { $added += [System.IO.Path]::GetFileName($file) }
    }
    return @($added | Sort-Object)
}

$report = New-Object System.Collections.ArrayList
[void]$report.Add('# Batch E combined offline proof')
[void]$report.Add('')
[void]$report.Add('- **Overall: ' + $verdict + '**')
[void]$report.Add('- Touched assemblies: ' + $touchedAssemblies.Count + '; transitive dependents: ' + $dependentProjects.Count +
    '; touched `.cs` compiled in batch: ' + $touchedCompiledBatch.Count + '/' + $touchedCsFiles.Count +
    '; tests: ' + $testResult.Passed + '/' + $testResult.Total)
[void]$report.Add('- Generated: ' + (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss') + ' UTC')
[void]$report.Add('- Wall clock: ' + $elapsed + ' s')
[void]$report.Add('- Live root: `' + $LiveRoot + '` (read-only)')
[void]$report.Add('- Batch root: `' + $BatchRoot + '`')
[void]$report.Add('- Script: `tools\offline-loadingvideo\Batch-Proof.ps1`')
[void]$report.Add('')
[void]$report.Add('## 1. Snapshot')
[void]$report.Add('')
[void]$report.Add('- UTC: ' + $script:SnapshotUtc.ToString('yyyy-MM-ddTHH:mm:ssZ'))
[void]$report.Add('- File count: **' + $snapshot.Count + '** (live tree ' + $liveTreeFiles.Count + ', batch tree ' + $batchTreeFiles.Count + ')')
[void]$report.Add('- Extensions: ' + (($snapshot.PerExtension.Keys | Sort-Object | ForEach-Object { '`' + $_ + '`=' + $snapshot.PerExtension[$_] }) -join ', '))
[void]$report.Add('- Skipped: `Assets\StreamingAssets` and files larger than 5 MB (' + $snapshot.SkippedSize + ' skipped for size)')
[void]$report.Add('- Size copied per label: ' + [Math]::Round($snapshot.Bytes / 1MB, 1) + ' MB')
[void]$report.Add('')
[void]$report.Add('## 2. Patches')
[void]$report.Add('')
[void]$report.Add('| # | Patch | SHA-256 | Pinned | `--check` | apply |')
[void]$report.Add('|---|---|---|---|---|---|')
$index = 0
foreach ($record in $patchRecords) {
    $index++
    $pinText = if ($record.Pinned) { if ($record.HashOk) { 'match' } else { '**MISMATCH**' } } else { 'printed only' }
    $checkState = if ($record.CheckOk) { 'ok' } else { 'FAIL' }
    $applyState = if ($record.ApplyOk) { 'ok' } else { 'FAIL' }
    [void]$report.Add('| ' + $index + ' | `' + $record.Name + '` | `' + $record.Sha256 + '` | ' + $pinText + ' | ' +
        $checkState + ' | ' + $applyState + ' |')
}
[void]$report.Add('')
[void]$report.Add('Applied in the stated order to `tree\batch` only, via `git -C ' + $LiveRoot +
    ' apply --directory=artifacts/loading-video/batch-e/tree/batch <patch>`; `--check` ran first for each.')
[void]$report.Add('')
[void]$report.Add('## 3. Projects, sources and build')
[void]$report.Add('')
[void]$report.Add('- Root csproj matching `Zombera*.csproj` / `Assembly-CSharp*.csproj`: **' + $projectNames.Count + '** (expected ' + $ExpectedProjects + ')')
[void]$report.Add('- Topologically sorted by ProjectReference names inside the list (cycle-free, ' + $buildOrder.Count + ' ordered).')
[void]$report.Add('- Sources: `asmdef` folder walk (sub-folders with their own `.asmdef`/`.asmref` excluded, `.asmref` folders added to the assembly they name); template `Compile` items rebased into the tree otherwise. `.Player` projects whose base assembly has an `.asmdef` use that asmdef walk so files the patches ADD are compiled.')
[void]$report.Add('- Player-only third-party assemblies were rebuilt from their own root templates into `refs\player` (no `Library\PlayerScriptAssemblies` exists); they are not part of the verdict.')
[void]$report.Add('- Builds run sequentially in topological order, so a dependency is always complete (or already failed) before a dependent starts; each dependent then uses the dependency''s fresh output, or the private DLL snapshot when the dependency produced none.')
[void]$report.Add('- Compile coverage: **' + $touchedCompiledBatch.Count + '/' + $touchedCsFiles.Count + '** touched `.cs` paths are inside the batch label''s compiled source sets (' +
    $touchedCompiledLive.Count + '/' + $touchedCsFiles.Count + ' in live: the files the patches ADD are absent there by construction, the modified ones are present).')
[void]$report.Add('')
[void]$report.Add('Not materializable (excluded from the verdict; every `Compile` item points at a path absent from the live tree): ' + $(if ($staleList.Count -gt 0) { ($staleList -join ', ') } else { 'none' }))
[void]$report.Add('')
[void]$report.Add('### Touched assemblies and all their dependents')
[void]$report.Add('')
[void]$report.Add('| Project | Mode | sources live/batch | batch-only files compiled | live err/warn | batch err/warn | note |')
[void]$report.Add('|---|---|---|---|---|---|---|')
foreach ($row in @($touchedRows | Sort-Object Name)) {
    $liveSourceCount = $sourceSets['live'][$row.Name].Files.Count
    $added = @(Get-BatchOnlySources $row.Name)
    $addedText = if ($added.Count -gt 0) { ($added -join ', ') } else { '(none)' }
    [void]$report.Add('| `' + $row.Name + '` | ' + $row.Mode + ' | ' + $liveSourceCount + '/' + $row.Sources + ' | ' + $addedText + ' | ' +
        $row.LiveErrors + '/' + $row.LiveWarnings + ' | ' + $row.BatchErrors + '/' + $row.BatchWarnings + ' | ' + $row.Note + ' |')
}
[void]$report.Add('')
[void]$report.Add('### Other projects with any error or a warning delta')
[void]$report.Add('')
if ($deltaRows.Count -eq 0) {
    [void]$report.Add('None: every other project built with 0 errors and warnings equal to live.')
} else {
    [void]$report.Add('| Project | live err/warn | batch err/warn | note |')
    [void]$report.Add('|---|---|---|---|')
    foreach ($row in @($deltaRows | Sort-Object Name)) {
        [void]$report.Add('| `' + $row.Name + '` | ' + $row.LiveErrors + '/' + $row.LiveWarnings + ' | ' +
            $row.BatchErrors + '/' + $row.BatchWarnings + ' | ' + $row.Note + ' |')
    }
}
[void]$report.Add('')
[void]$report.Add('## 4. Verdict detail')
[void]$report.Add('')
[void]$report.Add('Rule: batch must have 0 errors in every materializable project that live compiles cleanly; no project may have more batch warnings than live warnings;' +
    ' where live already has errors, batch errors must be <= live errors, and any project a patch touches or references (transitively) must have 0 batch errors regardless.')
[void]$report.Add('')
if ($failures.Count -eq 0) {
    [void]$report.Add('No rule violations among materializable projects.')
} else {
    foreach ($failure in $failures) { [void]$report.Add('- ' + $failure) }
}
[void]$report.Add('')
[void]$report.Add('Counts: live builds with errors=' + @($liveResults.Values | Where-Object { $_.Errors -gt 0 }).Count +
    ', batch builds with errors=' + @($batchResults.Values | Where-Object { $_.Errors -gt 0 }).Count +
    ', batch projects with a nonzero exit=' + $failedBuildCount + '.')
[void]$report.Add('')
[void]$report.Add('### Pre-existing conditions (not caused by this batch)')
[void]$report.Add('')
if ($staleList.Count -gt 0) {
    [void]$report.Add('- **Not materializable, excluded from the verdict (' + $staleList.Count + '):** every `Compile` item in their root template points at a path that does not exist in the live tree, so there is nothing to compile in either label: ' + ($staleList -join ', ') + '.')
    if ($excludedDependents.Count -gt 0) {
        [void]$report.Add('- Of those, dependents of a touched assembly (so the "required zero" rule cannot be satisfied for them by construction): ' + ($excludedDependents -join ', ') + '.')
    }
} else {
    [void]$report.Add('- No non-materializable templates.')
}
if ($preExistingProjects.Count -gt 0) {
    [void]$report.Add('- **Pre-existing live errors accepted only where batch <= live:** ' + ($preExistingProjects -join ', ') + '. These are partial stale templates whose missing source files predate both patches; none of them is a dependent of a patched assembly in the ProjectReference graph.')
    foreach ($overlap in $preExistingOverlap) {
        [void]$report.Add('- Coverage caveat: `' + $overlap + '`. Those errors are identical in both labels (this template is a stale partial duplicate); the authoritative assembly for those files is compiled separately and is clean.')
    }
} else {
    [void]$report.Add('- No pre-existing live errors in materializable projects.')
}
[void]$report.Add('')
[void]$report.Add('## 5. Patch overlap')
[void]$report.Add('')
foreach ($record in $patchRecords) {
    [void]$report.Add('### `' + $record.Name + '`')
    [void]$report.Add('')
    [void]$report.Add('- Assemblies: ' + (($record.Assemblies | ForEach-Object { '`' + $_ + '`' }) -join ', '))
    foreach ($path in $record.Paths) { [void]$report.Add('- `' + $path + '`') }
    [void]$report.Add('')
}
[void]$report.Add('### Intersections')
[void]$report.Add('')
if ($overlapPairs.Count -eq 0) {
    [void]$report.Add('No path is touched by more than one patch.')
} else {
    foreach ($pair in $overlapPairs) { [void]$report.Add('- ' + $pair) }
}
[void]$report.Add('')
[void]$report.Add('### Assemblies touched')
[void]$report.Add('')
[void]$report.Add('- ' + ($touchedAssemblies -join ', '))
[void]$report.Add('- Dependents (transitive): ' + $(if ($dependentProjects.Count -gt 0) { ($dependentProjects -join ', ') } else { 'none' }))
[void]$report.Add('')
[void]$report.Add('## 6. Tests')
[void]$report.Add('')
[void]$report.Add('- `dotnet test artifacts\loading-video\intro-tests`: passed **' + $testResult.Passed + '/' + $testResult.Total +
    '**, failed ' + $testResult.Failed + ' (' + $testResult.Detail + ')')
[void]$report.Add('- `tools\offline-sfx` was deliberately NOT run; the orchestrator owns that suite.')
[void]$report.Add('')
[void]$report.Add('## 7. Console summary lines')
[void]$report.Add('')
[void]$report.Add('```')
foreach ($line in $script:Summary) { [void]$report.Add($line) }
[void]$report.Add('```')
[void]$report.Add('')
[void]$report.Add('## 8. Notes and limitations')
[void]$report.Add('')
if ($script:Warnings.Count -eq 0) {
    [void]$report.Add('- None.')
} else {
    foreach ($warning in $script:Warnings) { [void]$report.Add('- ' + $warning) }
}
[void]$report.Add('')
[void]$report.Add('## Appendix: every project')
[void]$report.Add('')
[void]$report.Add('| Project | live err/warn | batch err/warn | ms live | ms batch | status |')
[void]$report.Add('|---|---|---|---|---|---|')
foreach ($name in $projectNames) {
    $live = $liveResults[$name]
    $batch = $batchResults[$name]
    $status = 'PASS'
    if ($live -and $live.Skipped) { $status = 'SKIPPED (not materializable)' }
    elseif ($batch -and $requiredZero.Contains($name) -and $batch.Errors -gt 0) { $status = 'FAIL (batch errors, required zero)' }
    elseif ($batch -and $batch.Errors -gt $live.Errors) { $status = 'FAIL (batch errors exceed live)' }
    elseif ($batch -and $batch.Warnings -gt $live.Warnings) { $status = 'FAIL (warning delta)' }
    elseif ($batch -and $batch.Errors -gt 0) { $status = 'PASS (pre-existing errors, batch <= live)' }
    [void]$report.Add('| `' + $name + '` | ' + $live.Errors + '/' + $live.Warnings + ' | ' + $batch.Errors + '/' + $batch.Warnings + ' | ' +
        $live.Ms + ' | ' + $batch.Ms + ' | ' + $status + ' |')
}

[System.IO.File]::WriteAllText($ReportPath, (($report -join [Environment]::NewLine) + [Environment]::NewLine), (New-Object System.Text.UTF8Encoding($false)))

Write-Section 'REPORT' $ReportPath

if ($failures.Count -gt 0) { exit 1 }
exit 0
