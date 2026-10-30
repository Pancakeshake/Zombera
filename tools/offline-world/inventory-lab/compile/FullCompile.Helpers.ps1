<#
  Helpers for Run-FullCompile.ps1 (inventory live-snapshot proof). Windows PowerShell 5.1.

  Dot-sourced by Run-FullCompile.ps1 after that script has defined its $script: globals:
    Worktree, LiveRoot, OutputRoot, PatchBaseCommit, CompileTool, SnapshotDir, LogDir,
    BuildDir, BaseTree, StackTree, MsbuildNs, HarnessNotes, ApplyChecks, SourceRootRuns,
    PredefinedRuns, AsmdefRows, ExcludedAsmdefs, TreeStats, PatchRecords, ForeignViolations.

  Forked from the Wanted harness (artifacts\wanted\patches\full-compile\Run-FullCompile.ps1)
  and generalised for the inventory patch. Every generated file is asserted under OutputRoot.
#>

function Add-Note([string]$Message) {
    $script:HarnessNotes.Add($Message)
    Write-Host ('NOTE  ' + $Message)
}

function Resolve-FullPath([string]$Path) {
    return [System.IO.Path]::GetFullPath($Path).TrimEnd('\', '/')
}

function Assert-UnderOutput([string]$Path) {
    $full = Resolve-FullPath $Path
    $root = Resolve-FullPath $script:OutputRoot
    if (-not $full.StartsWith($root + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing to touch a path outside $root : $full"
    }
    return $full
}

function Remove-OutputTree([string]$Path) {
    $full = Assert-UnderOutput $Path
    if (Test-Path -LiteralPath $full) { Remove-Item -LiteralPath $full -Recurse -Force }
}

# A previous shell can hold an empty subdirectory open, which makes that one directory
# undeletable. Clear every file and every removable directory; an empty leftover directory is
# invisible to git and the compiler, so the rebuild is identical.
function Clear-OutputTree([string]$Path) {
    $full = Assert-UnderOutput $Path
    if (-not (Test-Path -LiteralPath $full)) { return }
    Get-ChildItem -LiteralPath $full -Recurse -Force -File -ErrorAction SilentlyContinue |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName -Force -ErrorAction SilentlyContinue }
    Get-ChildItem -LiteralPath $full -Recurse -Force -Directory -ErrorAction SilentlyContinue |
        Sort-Object { $_.FullName.Length } -Descending |
        ForEach-Object { Remove-Item -LiteralPath $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }
    $left = @(Get-ChildItem -LiteralPath $full -Recurse -Force -File -ErrorAction SilentlyContinue)
    if ($left.Count -gt 0) { throw "Could not clear $full : $($left.Count) file(s) remain (first: $($left[0].FullName))" }
}

function Get-FileSha256([string]$Path) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try { $bytes = $sha.ComputeHash([System.IO.File]::ReadAllBytes($Path)) }
    finally { $sha.Dispose() }
    return (-join ($bytes | ForEach-Object { $_.ToString('x2') }))
}

function Read-AsmdefInfo([string]$Path) {
    $doc = Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json
    $name = [string]$doc.name
    if (-not $name) { throw "asmdef has no name: $Path" }
    $references = @()
    if ($doc.PSObject.Properties['references']) { $references = @($doc.references | ForEach-Object { [string]$_ }) }
    $platforms = @()
    if ($doc.PSObject.Properties['includePlatforms']) { $platforms = @($doc.includePlatforms | ForEach-Object { [string]$_ }) }
    return [pscustomobject]@{ Name = $name; References = $references; Platforms = $platforms; Path = $Path }
}

function Resolve-AsmdefNames([string]$LiveRootPath) {
    $guidMap = @{}
    $asmdefs = @(Get-ChildItem (Join-Path $LiveRootPath 'Assets') -Recurse -Filter *.asmdef -File)
    foreach ($asmdef in $asmdefs) {
        $meta = $asmdef.FullName + '.meta'
        if (-not (Test-Path -LiteralPath $meta)) { continue }
        $hit = Select-String -LiteralPath $meta -Pattern '^guid:\s*([0-9a-fA-F]+)' | Select-Object -First 1
        if ($hit) { $guidMap[$hit.Matches[0].Groups[1].Value.ToLowerInvariant()] = (Read-AsmdefInfo $asmdef.FullName).Name }
    }
    $rows = @()
    foreach ($asmdef in $asmdefs) {
        $info = Read-AsmdefInfo $asmdef.FullName
        $resolved = @()
        foreach ($reference in $info.References) {
            if ($reference.StartsWith('GUID:', [System.StringComparison]::OrdinalIgnoreCase)) {
                $guid = $reference.Substring(5).Trim().ToLowerInvariant()
                if ($guidMap.ContainsKey($guid)) { $resolved += $guidMap[$guid] }
                else { $resolved += ('UNRESOLVED:' + $guid) }
            } else { $resolved += $reference }
        }
        $rows += [pscustomobject]@{
            Name = $info.Name
            FullPath = $asmdef.FullName
            RelativePath = $asmdef.FullName.Substring($LiveRootPath.Length + 1)
            Dir = $asmdef.DirectoryName
            References = $resolved
            Platforms = $info.Platforms
        }
    }
    return $rows
}

function Copy-RelativeFile([string]$SourceRootPath, [string]$Relative, [string]$DestinationRoot) {
    $source = Join-Path $SourceRootPath $Relative
    if (-not (Test-Path -LiteralPath $source)) { throw "Source missing: $source" }
    $destination = Join-Path $DestinationRoot $Relative
    $parent = Split-Path $destination -Parent
    if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    Copy-Item -LiteralPath $source -Destination $destination -Force
}

function Get-CsprojCompileItems([string]$CsprojPath) {
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($CsprojPath)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)
    return @($doc.SelectNodes('//m:Compile', $ns) | ForEach-Object { $_.GetAttribute('Include').Replace('/', '\') })
}

function Get-CompileItemCount([string]$CsprojPath, [string]$Pattern) {
    if (-not (Test-Path -LiteralPath $CsprojPath)) { return -1 }
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($CsprojPath)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)
    $nodes = @($doc.SelectNodes('//m:Compile', $ns))
    return @($nodes | Where-Object { $_.GetAttribute('Include') -match $Pattern }).Count
}

# ---------------------------------------------------------------------------
# 1. Apply checks + no-foreign-deletions gate (read-only against LIVE)
# ---------------------------------------------------------------------------
function Invoke-ApplyChecks([string[]]$Patches) {
    New-Item -ItemType Directory -Force -Path $script:LogDir | Out-Null
    foreach ($patch in $Patches) {
        $name = [System.IO.Path]::GetFileNameWithoutExtension($patch)
        $oldPreference = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try { $output = & git -C $script:LiveRoot apply --check --whitespace=nowarn $patch 2>&1; $code = $LASTEXITCODE }
        finally { $ErrorActionPreference = $oldPreference }
        $log = Join-Path $script:LogDir ('apply-' + $name + '.txt')
        $text = @("git -C $($script:LiveRoot) apply --check --whitespace=nowarn $patch", "exit=$code", '') + @($output | ForEach-Object { [string]$_ })
        Set-Content -LiteralPath $log -Value $text -Encoding UTF8
        $script:ApplyChecks.Add([pscustomobject]@{ Name = $name; File = $patch; Exit = $code; Log = $log })
        Write-Host ("apply {0,-28} {1}" -f $name, $(if ($code -eq 0) { 'PASS' } else { "FAIL ($code)" }))
        if ($code -ne 0) { throw "git apply --check failed in LIVE for $patch (exit $code). See $log" }
    }
}

# Parse a unified diff: one record per file, with created/deleted/renamed/binary flags and the
# number of removed / added content lines. Enough to prove the patch only adds files or edits
# existing ones.
function Read-PatchRecords([string]$PatchPath) {
    $records = @()
    $current = $null
    foreach ($line in Get-Content -LiteralPath $PatchPath) {
        if ($line.StartsWith('diff --git ')) {
            if ($current) { $records += $current }
            $match = [regex]::Match($line, '^diff --git a/(.+) b/(.+)$')
            $path = if ($match.Success) { $match.Groups[2].Value } else { '' }
            $current = [pscustomobject]@{
                Path = $path; Created = $false; Deleted = $false; Renamed = $false
                Binary = $false; Removed = 0; Added = 0
            }
            continue
        }
        if (-not $current) { continue }
        if ($line.StartsWith('new file mode')) { $current.Created = $true; continue }
        if ($line.StartsWith('deleted file mode')) { $current.Deleted = $true; continue }
        if ($line.StartsWith('rename from') -or $line.StartsWith('rename to')) { $current.Renamed = $true; continue }
        if ($line.StartsWith('GIT binary patch')) { $current.Binary = $true; continue }
        if ($line.StartsWith('@@')) { continue }
        if ($line.StartsWith('--- ') -or $line.StartsWith('+++ ')) { continue }
        if ($line.StartsWith('+')) { $current.Added++ }
        elseif ($line.StartsWith('-')) { $current.Removed++ }
    }
    if ($current) { $records += $current }
    return $records
}

function Get-BaseLineCount([string]$Path) {
    $oldPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $lines = @(& git -C $script:Worktree show "$($script:PatchBaseCommit):$Path" 2>$null)
        $code = $LASTEXITCODE
    } finally { $ErrorActionPreference = $oldPreference }
    if ($code -ne 0) { return -1 }
    return $lines.Count
}

function Test-ForeignChanges([string[]]$Patches) {
    $script:ForeignViolations = New-Object System.Collections.Generic.List[string]
    $script:PatchRecords = @()
    foreach ($patch in $Patches) {
        foreach ($record in @(Read-PatchRecords $patch)) {
            $script:PatchRecords += $record
            if ($record.Created) { continue }
            if ($record.Deleted) { $script:ForeignViolations.Add("deleted file: $($record.Path)"); continue }
            if ($record.Renamed) { $script:ForeignViolations.Add("renamed file: $($record.Path)"); continue }
            if ($record.Binary) { $script:ForeignViolations.Add("whole-file binary rewrite: $($record.Path)"); continue }
            $oldCount = Get-BaseLineCount $record.Path
            if ($oldCount -gt 0 -and $record.Removed -ge $oldCount -and $record.Added -gt 0) {
                $script:ForeignViolations.Add("whole-file replacement: $($record.Path) ($($record.Removed)/$oldCount old lines removed)")
            }
        }
    }
    Write-Host ("foreign deletions / whole-file replacements: {0}" -f $script:ForeignViolations.Count)
    foreach ($violation in $script:ForeignViolations) { Write-Host ('  VIOLATION ' + $violation) }
    if ($script:ForeignViolations.Count -gt 0) { throw 'Patch modifies/deletes a file it did not create (NO-FOREIGN-DELETIONS gate).' }
}

# ---------------------------------------------------------------------------
# 2. Tree construction
# ---------------------------------------------------------------------------
function Build-BaseTree {
    $live = (Resolve-Path $script:LiveRoot).Path.TrimEnd('\')
    Remove-OutputTree $script:BaseTree
    New-Item -ItemType Directory -Force -Path $script:BaseTree | Out-Null

    $firstPartyRoots = @('Assets\01_Game', 'Assets\Editor', 'Assets\Tests')
    $copied = New-Object System.Collections.Generic.List[string]
    $asmdefFiles = @()
    foreach ($root in $firstPartyRoots) {
        $abs = Join-Path $live $root
        if (-not (Test-Path -LiteralPath $abs)) { throw "First-party root missing: $abs" }
        $asmdefFiles += @(Get-ChildItem -LiteralPath $abs -Recurse -Filter *.asmdef -File)
        foreach ($file in @(Get-ChildItem -LiteralPath $abs -Recurse -File | Where-Object { $_.Extension -eq '.cs' })) {
            $relative = $file.FullName.Substring($live.Length + 1)
            # LIVE is a live working tree: another chat can delete a file between the listing and
            # the copy. Skip it with a note rather than aborting the proof.
            try { Copy-RelativeFile $live $relative $script:BaseTree }
            catch { Add-Note "base copy skipped '$relative': it vanished from LIVE during enumeration."; continue }
            $copied.Add($relative.ToLowerInvariant())
        }
    }

    # asmdef + its .meta only: the tree needs the definition, not Unity's import metadata for code.
    foreach ($asmdef in $asmdefFiles) {
        foreach ($leaf in @($asmdef.FullName, ($asmdef.FullName + '.meta'))) {
            if (-not (Test-Path -LiteralPath $leaf)) { continue }
            $relative = $leaf.Substring($live.Length + 1)
            Copy-RelativeFile $live $relative $script:BaseTree
        }
    }

    # Loose scripts compiled by Assembly-CSharp / Assembly-CSharp-Editor (no asmdef owns them).
    $loose = @()
    $loose += @(Get-CsprojCompileItems (Join-Path $live 'Assembly-CSharp.csproj'))
    $loose += @(Get-CsprojCompileItems (Join-Path $live 'Assembly-CSharp-Editor.csproj'))
    $loose = @($loose | Select-Object -Unique)
    foreach ($relative in $loose) {
        $source = Join-Path $live $relative
        if (-not (Test-Path -LiteralPath $source)) {
            Add-Note "loose Compile item skipped (stale in Unity's csproj, missing on disk): $relative"
            continue
        }
        if ($copied.Contains($relative.ToLowerInvariant())) { continue }
        Copy-RelativeFile $live $relative $script:BaseTree
        $copied.Add($relative.ToLowerInvariant())
    }

    $script:TreeStats = @{
        FirstPartyAsmdefs = $asmdefFiles.Count
        CopiedCs = @(Get-ChildItem (Join-Path $script:BaseTree 'Assets') -Recurse -Filter *.cs -File).Count
        CopiedAsmdefs = @(Get-ChildItem (Join-Path $script:BaseTree 'Assets') -Recurse -Filter *.asmdef -File).Count
        LooseCompileItems = $loose.Count
    }
    Write-Host ("tree base: {0} .cs, {1} asmdef, {2} loose Compile items" -f $script:TreeStats.CopiedCs, $script:TreeStats.CopiedAsmdefs, $script:TreeStats.LooseCompileItems)
}

function Build-StackTree([string[]]$Patches) {
    $stackExisted = Test-Path -LiteralPath $script:StackTree
    try { Remove-OutputTree $script:StackTree }
    catch {
        Add-Note ((Split-Path $script:StackTree -Leaf) + " delete blocked by a live handle (" + $_.Exception.Message + "); cleared its files instead. An empty leftover directory is git- and compiler-invisible.")
        Clear-OutputTree $script:StackTree
    }
    if ($stackExisted -and (Test-Path -LiteralPath $script:StackTree)) {
        foreach ($child in @(Get-ChildItem -LiteralPath $script:BaseTree -Force)) {
            Copy-Item -LiteralPath $child.FullName -Destination $script:StackTree -Recurse -Force
        }
    } else {
        Copy-Item -LiteralPath $script:BaseTree -Destination $script:StackTree -Recurse -Force
    }
    & git -C $script:StackTree -c core.autocrlf=false init --quiet
    if ($LASTEXITCODE -ne 0) { throw 'git init in stack tree failed.' }
    & git -C $script:StackTree -c core.autocrlf=false -c core.safecrlf=false -c user.name=offline-compile -c user.email=offline@local add -A
    if ($LASTEXITCODE -ne 0) { throw 'git add in stack tree failed.' }
    & git -C $script:StackTree -c core.autocrlf=false -c core.safecrlf=false -c user.name=offline-compile -c user.email=offline@local commit -m 'base (LIVE working tree)' --quiet
    if ($LASTEXITCODE -ne 0) { throw 'git commit in stack tree failed.' }
    foreach ($patch in $Patches) {
        $output = & git -C $script:StackTree -c core.autocrlf=false apply --check --whitespace=nowarn $patch 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Stack apply --check failed for $patch : $($output -join ' ')" }
        $output = & git -C $script:StackTree -c core.autocrlf=false apply --whitespace=nowarn $patch 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Stack apply failed for $patch : $($output -join ' ')" }
        Write-Host ("applied into stack: " + (Split-Path $patch -Leaf))
    }
    $changed = @(& git -C $script:StackTree status --porcelain -uall | ForEach-Object { $_.Substring(3).Trim('"') } | Sort-Object)
    $script:TreeStats.StackChangedFiles = $changed
    $expected = @($script:PatchRecords | ForEach-Object { $_.Path } | Select-Object -Unique).Count
    Write-Host ("stack changed files: {0} (patch paths: {1})" -f $changed.Count, $expected)
    foreach ($relative in $changed) { Write-Host ("  " + $relative) }
    if ($changed.Count -ne $expected) { throw "Expected $expected changed files in the stack tree, saw $($changed.Count)." }
}

# ---------------------------------------------------------------------------
# 3. Build-Offline.ps1 -SourceRoot
# ---------------------------------------------------------------------------
function Invoke-SourceRootCompile([string]$TreeRoot, [string]$Label) {
    $log = Join-Path $script:LogDir ('build-offline-' + $Label + '.log')
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $output = & powershell -NoProfile -ExecutionPolicy Bypass -File $script:CompileTool -SourceRoot $TreeRoot -Flavour Both -LiveWorkspace $script:LiveRoot 2>&1
    $code = $LASTEXITCODE
    $watch.Stop()
    $output | Set-Content -LiteralPath $log -Encoding UTF8

    $outLine = @($output | Where-Object { [string]$_ -match '^OUT=' } | Select-Object -Last 1)
    if ($outLine.Count -eq 0) { throw "Build-Offline produced no OUT= line for $Label. See $log" }
    $runRoot = ([string]$outLine[0]).Substring(4).Trim()
    $summaryPath = Join-Path $runRoot 'summary.json'
    if (-not (Test-Path -LiteralPath $summaryPath)) { throw "Build-Offline summary missing: $summaryPath" }
    $summary = Get-Content -LiteralPath $summaryPath -Raw | ConvertFrom-Json

    $results = @{}
    foreach ($record in @($summary.results)) {
        $errorsPath = Join-Path (Join-Path $runRoot 'out') ($record.assembly + $(if ($record.flavour -eq 'player') { '.Player' } else { '' }) + '.errors.txt')
        $errors = @()
        if (Test-Path -LiteralPath $errorsPath) {
            $errors = @(Get-Content -LiteralPath $errorsPath | Where-Object { $_.Trim() } | ForEach-Object {
                    if ($_ -match '^(?<file>.*?):(?<line>\d+)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*)$') {
                        [pscustomobject]@{ Code = $matches.code; File = $matches.file; Line = [int]$matches.line; Message = $matches.message.Trim() }
                    }
                })
        }
        $key = $record.assembly + '|' + $record.flavour
        $results[$key] = [pscustomobject]@{
            Assembly = $record.assembly; Flavour = $record.flavour; Ok = [bool]$record.ok; Skipped = [bool]$record.skipped
            ErrorCount = [int]$record.errors; WarningCount = [int]$record.warnings
            Errors = $errors; Log = $record.log; Seconds = [double]$record.seconds
        }
    }
    $script:SourceRootRuns[$Label] = [pscustomobject]@{
        Label = $Label; Tree = $TreeRoot; RunRoot = $runRoot; Summary = $summary
        Exit = $code; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1); Log = $log; Results = $results
    }
    $built = @($results.Values | Where-Object { $_.Ok }).Count
    Write-Host ("build-offline {0}: exit={1} records={2} built={3} in {4:N1}s" -f $Label, $code, $results.Count, $built, $watch.Elapsed.TotalSeconds)
}

# ---------------------------------------------------------------------------
# 4. Assembly-CSharp-Editor from Unity's template
# ---------------------------------------------------------------------------
function Get-NetFrameworkRoot {
    $candidates = Get-ChildItem (Join-Path $env:USERPROFILE '.nuget\packages\microsoft.netframework.referenceassemblies.net461') -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending
    foreach ($candidate in $candidates) {
        $buildDir = Join-Path $candidate.FullName 'build'
        if (Test-Path (Join-Path $buildDir '.NETFramework\v4.6.1\mscorlib.dll')) { return (Resolve-Path $buildDir).Path.TrimEnd('\') + '\' }
    }
    throw 'net461 reference assemblies not found in the NuGet cache.'
}

function Set-ProjectProperty {
    param($Doc, $Ns, [string]$Name, [string]$Value)
    $nodes = @($Doc.SelectNodes("//m:PropertyGroup/m:$Name", $Ns))
    if ($nodes.Count -gt 0) { foreach ($node in $nodes) { $node.InnerText = $Value }; return }
    $group = $Doc.SelectSingleNode('//m:PropertyGroup', $Ns)
    if (-not $group) { throw "Template has no PropertyGroup to hold $Name." }
    $element = $Doc.CreateElement($Name, $script:MsbuildNs)
    $element.InnerText = $Value
    [void]$group.AppendChild($element)
}

function Add-ReferenceHint {
    param($Doc, $ItemGroup, $Ns, [string]$Name, [string]$HintPath)
    if (-not (Test-Path -LiteralPath $HintPath)) { throw "Reference '$Name' not found: $HintPath" }
    $existing = $Doc.SelectSingleNode("//m:Reference[@Include='$Name']", $Ns)
    if (-not $existing) {
        $existing = $Doc.CreateElement('Reference', $script:MsbuildNs)
        $existing.SetAttribute('Include', $Name)
        [void]$ItemGroup.AppendChild($existing)
    }
    $hp = $existing.SelectSingleNode('m:HintPath', $Ns)
    if (-not $hp) { $hp = $Doc.CreateElement('HintPath', $script:MsbuildNs); [void]$existing.AppendChild($hp) }
    $hp.InnerText = $HintPath
    $private = $existing.SelectSingleNode('m:Private', $Ns)
    if (-not $private) { $private = $Doc.CreateElement('Private', $script:MsbuildNs); [void]$existing.AppendChild($private) }
    $private.InnerText = 'False'
}

function New-PredefinedProject {
    param([string]$AssemblyName, [string]$TemplatePath, [string]$TreeRoot, [string]$OutDir, [hashtable]$BuiltDlls, [string]$NetFrameworkRoot)

    $projectName = $AssemblyName
    $projectDir = Join-Path $OutDir $projectName
    if (Test-Path -LiteralPath $projectDir) { Remove-Item -LiteralPath $projectDir -Recurse -Force }
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($TemplatePath)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    Set-ProjectProperty $doc $ns 'AssemblyName' $AssemblyName
    Set-ProjectProperty $doc $ns 'RootNamespace' $AssemblyName
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' ((Join-Path $projectDir 'bin').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'BaseIntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'
    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $dependencyNames = @()
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $nameNode = $node.SelectSingleNode('m:Name', $ns)
        if ($nameNode) { $dependencyNames += $nameNode.InnerText }
        else { $dependencyNames += [System.IO.Path]::GetFileNameWithoutExtension($node.GetAttribute('Include')) }
        [void]$node.ParentNode.RemoveChild($node)
    }

    $newItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    $importNode = $doc.SelectSingleNode('//m:Import', $ns)
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($newItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($newItems) }

    foreach ($dependency in $dependencyNames) {
        if ($dependency -eq $projectName) { continue }
        $lookup = $dependency -replace '\.Player$', ''
        $hint = $null
        if ($BuiltDlls.ContainsKey($lookup)) { $hint = $BuiltDlls[$lookup] }
        elseif (Test-Path -LiteralPath (Join-Path $script:SnapshotDir ($lookup + '.dll'))) { $hint = Join-Path $script:SnapshotDir ($lookup + '.dll') }
        if (-not $hint) { throw "No tree-built or snapshot DLL for dependency '$dependency' ($projectName)." }
        Add-ReferenceHint $doc $newItems $ns $lookup $hint
    }

    foreach ($referenceNode in @($doc.SelectNodes('//m:Reference', $ns))) {
        $private = $referenceNode.SelectSingleNode('m:Private', $ns)
        if (-not $private) { $private = $doc.CreateElement('Private', $script:MsbuildNs); [void]$referenceNode.AppendChild($private) }
        $private.InnerText = 'False'
        $hp = $referenceNode.SelectSingleNode('m:HintPath', $ns)
        if ($hp -and $hp.InnerText.IndexOf('\Library\ScriptAssemblies\', [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
            $leaf = [System.IO.Path]::GetFileName($hp.InnerText)
            $leafName = [System.IO.Path]::GetFileNameWithoutExtension($leaf)
            if ($BuiltDlls.ContainsKey($leafName)) { $hp.InnerText = $BuiltDlls[$leafName] }
            else {
                $snapshot = Join-Path $script:SnapshotDir $leaf
                if (-not (Test-Path -LiteralPath $snapshot)) { throw "Snapshot is missing '$leaf' (referenced by $projectName)." }
                $hp.InnerText = $snapshot
            }
        }
    }

    foreach ($treeAssembly in @($BuiltDlls.Keys | Sort-Object)) {
        if ($treeAssembly -like 'Zombera.Tests.*') { continue }
        Add-ReferenceHint $doc $newItems $ns $treeAssembly $BuiltDlls[$treeAssembly]
    }

    $compileItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) {
        $relative = $node.GetAttribute('Include').Replace('/', '\')
        $treePath = Join-Path $TreeRoot $relative
        if (-not (Test-Path -LiteralPath $treePath)) {
            Add-Note "predefined $($projectName) dropped stale Compile item missing from the tree: $relative"
            [void]$node.ParentNode.RemoveChild($node)
            continue
        }
        $node.SetAttribute('Include', (Resolve-Path -LiteralPath $treePath).Path)
        [void]$node.ParentNode.RemoveChild($node)
        [void]$compileItems.AppendChild($node)
    }
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($compileItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($compileItems) }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $ns)) {
        throw "Template $TemplatePath has no Microsoft.CSharp.targets import."
    }
    $projectPath = Join-Path $projectDir ($projectName + '.csproj')
    $doc.Save($projectPath)
    return $projectPath
}

function Read-Diagnostics {
    param([string]$LogPath, [string]$TreeRoot)
    $errors = @()
    if (-not (Test-Path -LiteralPath $LogPath)) { return $errors }
    $pattern = '^(?<file>.*?)\((?<line>\d+),(?<col>\d+)\):\s+(?<kind>error|warning)\s+(?<code>[A-Z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $bare = '^(?<file>[^()]+?)\s*:\s*(?<kind>error|warning)\s+(?<code>[A-Za-z]+\d+):\s+(?<message>.*?)(?:\s+\[[^\]]*\])?$'
    $seen = @{}
    foreach ($line in Get-Content -LiteralPath $LogPath) {
        $match = [regex]::Match($line, $pattern)
        if (-not $match.Success) { $match = [regex]::Match($line, $bare) }
        if (-not $match.Success) { continue }
        if ($match.Groups['kind'].Value -ne 'error') { continue }
        $file = $match.Groups['file'].Value
        if ($file.StartsWith($TreeRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            $file = $file.Substring($TreeRoot.Length).TrimStart('\', '/')
        }
        $entry = [pscustomobject]@{ Code = $match.Groups['code'].Value; File = $file; Line = [int]$match.Groups['line'].Value; Message = $match.Groups['message'].Value.Trim() }
        $key = "$($entry.Code)|$($entry.File)|$($entry.Message)"
        if ($seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $errors += $entry
    }
    return $errors
}

function Invoke-PredefinedBuild {
    param([string]$AssemblyName, [string]$TreeRoot, [string]$Label, [hashtable]$BuiltDlls, [string]$NetFrameworkRoot)
    $template = Join-Path $script:LiveRoot ($AssemblyName + '.csproj')
    if (-not (Test-Path -LiteralPath $template)) { throw "Template missing: $template" }
    $outDir = Join-Path $script:BuildDir $Label
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $projectPath = New-PredefinedProject $AssemblyName $template $TreeRoot $outDir $BuiltDlls $NetFrameworkRoot

    $log = Join-Path $script:LogDir ('predefined-' + $Label + '-' + $AssemblyName + '.log')
    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $output = & dotnet build $projectPath -nologo -v:m -p:Configuration=Debug -p:BuildProjectReferences=false 2>&1
    $code = $LASTEXITCODE
    $watch.Stop()
    $output | Set-Content -LiteralPath $log -Encoding UTF8
    $errors = @(Read-Diagnostics $log $TreeRoot)
    $dll = Join-Path (Join-Path $outDir (Join-Path $AssemblyName 'bin')) ($AssemblyName + '.dll')
    $result = [pscustomobject]@{
        Assembly = $AssemblyName; Flavour = 'editor'; Label = $Label; Ok = ($code -eq 0 -and (Test-Path -LiteralPath $dll))
        ErrorCount = $errors.Count; Errors = $errors; Log = $log; Seconds = [math]::Round($watch.Elapsed.TotalSeconds, 1)
        CompileCount = @(Get-CsprojCompileItems $template).Count
    }
    Write-Host ("predefined {0}/{1}: exit={2} errors={3} in {4:N1}s" -f $Label, $AssemblyName, $code, $errors.Count, $watch.Elapsed.TotalSeconds)
    $script:PredefinedRuns[$Label + '|' + $AssemblyName] = $result
}

function Get-ErrorKey($Item) { return "$($Item.Code)|$($Item.File)|$($Item.Message)" }

function Get-NewErrors($Base, $Stack) {
    $baseKeys = @{}
    foreach ($item in @($Base)) { if ($item) { $baseKeys[(Get-ErrorKey $item)] = $true } }
    $new = @()
    $seen = @{}
    foreach ($item in @($Stack)) {
        if (-not $item) { continue }
        $key = Get-ErrorKey $item
        if ($baseKeys.ContainsKey($key) -or $seen.ContainsKey($key)) { continue }
        $seen[$key] = $true
        $new += $item
    }
    return $new
}

# ---------------------------------------------------------------------------
# 5. Live working-tree overlap
# ---------------------------------------------------------------------------
function Get-LiveChanges {
    $oldPreference = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $raw = @(& git -C $script:LiveRoot status --porcelain -uall 2>&1); $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $oldPreference }
    if ($code -ne 0) { throw 'git status failed in LIVE.' }
    $rows = @()
    foreach ($line in $raw) {
        $text = [string]$line
        if ($text.Length -lt 4) { continue }
        $status = $text.Substring(0, 2)
        $path = $text.Substring(3).Trim('"')
        if ($path -match ' -> ') { $path = ($path -split ' -> ')[-1].Trim('"') }
        $rows += [pscustomobject]@{ Status = $status.Trim(); Path = $path.Replace('/', '\') }
    }
    return $rows
}

function Write-OverlapSection($Lines, $PatchPaths, $LiveRows) {
    $patchSet = @{}
    $patchDirs = @{}
    foreach ($path in $PatchPaths) {
        $normal = $path.Replace('/', '\')
        $patchSet[$normal] = $true
        $dir = Split-Path $normal -Parent
        if ($dir) { $patchDirs[$dir] = $true }
    }

    $a = @($LiveRows | Where-Object { $patchSet.ContainsKey($_.Path) })
    $b = @($LiveRows | Where-Object { $d = Split-Path $_.Path -Parent; $d -and $patchDirs.ContainsKey($d) -and -not $patchSet.ContainsKey($_.Path) })
    $f = @($LiveRows | Where-Object { $_.Path -match 'Perception|Stealth|Interiors|Window|Door|Collider' })

    $Lines.Add('## 5. Overlap with LIVE''s uncommitted working tree')
    $Lines.Add('')
    $Lines.Add('LIVE''s working tree carries other chats'' uncommitted edits; the base tree is copied from it, so')
    $Lines.Add('any shared file is a real conflict risk. `git status --porcelain -uall` in LIVE produced')
    $Lines.Add("**$($LiveRows.Count)** path(s).")
    $Lines.Add('')
    $Lines.Add('### (a) Our patch paths vs uncommitted LIVE paths')
    $Lines.Add('')
    if ($a.Count -eq 0) {
        $Lines.Add('**0 overlaps.** No file touched by the patch is dirty in LIVE, so the patch applies to the')
        $Lines.Add(("working tree exactly as it applies to ``{0}``." -f $script:PatchBaseCommit))
    } else {
        $Lines.Add('| Path | LIVE status | Explanation |')
        $Lines.Add('|---|---|---|')
        foreach ($row in $a) { $Lines.Add(("| ``{0}`` | {1} | **UNEXPLAINED - must be resolved** |" -f $row.Path, $row.Status)) }
    }
    $Lines.Add('')
    $Lines.Add('### (b) Uncommitted LIVE files in the same directories as patch files (awareness)')
    $Lines.Add('')
    if ($b.Count -eq 0) {
        $Lines.Add(('No uncommitted LIVE file shares a directory with a patch file across {0} patch ' -f $PatchPaths.Count) + 'path(s).')
    } else {
        $Lines.Add('| Path | LIVE status |')
        $Lines.Add('|---|---|')
        foreach ($row in $b) { $Lines.Add(("| ``{0}`` | {1} |" -f $row.Path, $row.Status)) }
    }
    $Lines.Add('')
    $Lines.Add('### (c) Uncommitted LIVE files matching Perception|Stealth|Interiors|Window|Door|Collider')
    $Lines.Add('')
    $Lines.Add('Batch F owners (Stealth, House Interiors). Overlap = the path is also in our patch.')
    $Lines.Add('')
    if ($f.Count -eq 0) {
        $Lines.Add('None.')
    } else {
        $Lines.Add('| Path | LIVE status | Overlap |')
        $Lines.Add('|---|---|---|')
        foreach ($row in $f) {
            $yes = if ($patchSet.ContainsKey($row.Path)) { '**YES**' } else { 'no' }
            $Lines.Add(("| ``{0}`` | {1} | {2} |" -f $row.Path, $row.Status, $yes))
        }
    }
    $Lines.Add('')
    return [pscustomobject]@{ A = $a.Count; B = $b.Count; F = $f.Count; FOverlap = @($f | Where-Object { $patchSet.ContainsKey($_.Path) }).Count }
}
