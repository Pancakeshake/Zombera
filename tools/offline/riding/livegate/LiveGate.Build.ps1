<#
  Build/project-generation helpers for Run-LiveGate.ps1. Dot-sourced alongside
  LiveGate.Common.ps1; every function reads the caller's script-scope state.
#>

# --- generated projects ----------------------------------------------------

function Resolve-LivePath {
    param([string]$Path)

    if ([string]::IsNullOrWhiteSpace($Path)) { return $Path }
    $p = $Path.Trim()
    if ($p -notmatch '^[A-Za-z]:\\' -and -not $p.StartsWith('\\')) { $p = Join-Path $script:LiveRoot $p }
    if ($p -match '^(?<root>[A-Za-z]:\\.*?\\Zombera)\\') {
        $p = Join-Path $script:LiveRoot $p.Substring($Matches['root'].Length + 1)
    }
    return $p
}

function Get-ReferenceTarget {
    param([string]$Path)

    $resolved = Resolve-LivePath $Path
    if (-not (Test-Path -LiteralPath $resolved)) { return $null }
    $full = (Resolve-Path -LiteralPath $resolved).Path

    if ($full.StartsWith($script:LiveScriptAssemblies, [System.StringComparison]::OrdinalIgnoreCase)) {
        $candidate = Join-Path (Join-Path $script:DllSnapshot 'sa') ([System.IO.Path]::GetFileName($full))
        if (Test-Path -LiteralPath $candidate) { return $candidate }
        return $null
    }
    return $full
}

function Set-ProjectProperty {
    param($Doc, $Ns, [string]$Name, [string]$Value)

    $nodes = @($Doc.SelectNodes("//m:PropertyGroup/m:$Name", $Ns))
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

    if (-not (Test-Path -LiteralPath $HintPath)) { throw "Reference '$Name' not found: $HintPath" }

    $existing = $Doc.SelectSingleNode("//m:Reference[@Include='$Name']", $Ns)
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

function Set-ReferencesToSnapshot {
    param($Doc, $Ns, [string]$Id)

    foreach ($node in @($Doc.SelectNodes('//m:Reference', $Ns))) {
        $include = $node.GetAttribute('Include')
        $hint = $node.SelectSingleNode('m:HintPath', $Ns)
        $target = $null
        if ($hint -and -not [string]::IsNullOrWhiteSpace($hint.InnerText)) {
            $target = Get-ReferenceTarget $hint.InnerText
        }
        if (-not $target -and $script:SnapshotByName.ContainsKey($include)) {
            $target = $script:SnapshotByName[$include]
        }
        if (-not $target) {
            [void]$script:MissingRefs.Add("$Id : $include ($(if ($hint) { $hint.InnerText } else { 'no hint' }))")
            [void]$node.ParentNode.RemoveChild($node)
            continue
        }
        if (-not $hint) {
            $hint = $Doc.CreateElement('HintPath', $script:MsbuildNs)
            [void]$node.AppendChild($hint)
        }
        $hint.InnerText = $target
        $private = $node.SelectSingleNode('m:Private', $Ns)
        if (-not $private) {
            $private = $Doc.CreateElement('Private', $script:MsbuildNs)
            [void]$node.AppendChild($private)
        }
        $private.InnerText = 'False'
    }
}

function Add-GateExtraReference {
    param($Doc, $ItemGroup, $Ns, [string]$DependencyFlavour, $Reference)

    if ($Reference.Kind -eq 'snapshot') {
        if (-not $script:SnapshotByName.ContainsKey($Reference.Id)) { throw "asmdef reference '$($Reference.Id)' has no snapshot assembly" }
        Add-Reference $Doc $ItemGroup $Ns $Reference.Id $script:SnapshotByName[$Reference.Id]
        return
    }

    $depAsm = $script:Projects[$Reference.Id].AssemblyName
    $depDll = Join-Path (Join-Path (Join-Path $script:BuildRoot $DependencyFlavour) $Reference.Id) ($depAsm + '.dll')
    if (-not (Test-Path -LiteralPath $depDll)) {
        throw "asmdef reference '$($Reference.Id)' has not been built for $DependencyFlavour ($depDll)"
    }
    Add-Reference $Doc $ItemGroup $Ns $depAsm $depDll
}

function New-GateProject {
    param(
        [string]$Id,
        [string]$Flavour,
        [string]$SourceRoot,
        [string]$DependencyFlavour,
        [string[]]$Extras
    )

    $p = $script:Projects[$Id]
    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($p.Path)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    $projectDir = Join-Path (Join-Path $script:GenRoot $Flavour) $Id
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null
    $outDir = Join-Path (Join-Path $script:BuildRoot $Flavour) $Id
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    Set-ProjectProperty $doc $ns 'AssemblyName' $p.AssemblyName
    Set-ProjectProperty $doc $ns 'RootNamespace' $p.AssemblyName
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $script:NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' ($outDir.TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    $referencedIds = New-Object System.Collections.ArrayList
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) {
        $refId = [System.IO.Path]::GetFileNameWithoutExtension((Split-Path -Leaf $node.GetAttribute('Include')))
        if (-not [string]::IsNullOrWhiteSpace($refId) -and $refId -ne $Id) { [void]$referencedIds.Add($refId) }
        [void]$node.ParentNode.RemoveChild($node)
    }

    Set-ReferencesToSnapshot $doc $ns $Id

    $importNode = $doc.SelectSingleNode('//m:Import', $ns)
    $referenceItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($referenceItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($referenceItems) }

    foreach ($refId in $referencedIds) {
        if ($script:Projects.ContainsKey($refId)) {
            $depAsm = $script:Projects[$refId].AssemblyName
            $depDll = Join-Path (Join-Path (Join-Path $script:BuildRoot $DependencyFlavour) $refId) ($depAsm + '.dll')
            if (-not (Test-Path -LiteralPath $depDll)) {
                throw "dependency '$refId' has not been built for $DependencyFlavour ($depDll)"
            }
            Add-Reference $doc $referenceItems $ns $depAsm $depDll
        } else {
            $thirdName = Get-ThirdPartyAssemblyName $refId
            if ($script:SnapshotByName.ContainsKey($thirdName)) {
                Add-Reference $doc $referenceItems $ns $thirdName $script:SnapshotByName[$thirdName]
            } else {
                [void]$script:MissingRefs.Add("$Id : project-ref $refId (asm $thirdName, no snapshot)")
            }
        }
    }

    if ($Flavour -ne 'base' -and $script:AsmdefRefs.ContainsKey($Id)) {
        foreach ($reference in @($script:AsmdefRefs[$Id])) {
            Add-GateExtraReference $doc $referenceItems $ns $DependencyFlavour $reference
        }
    }

    $includeList = New-Object System.Collections.ArrayList
    foreach ($include in $p.Compile) { [void]$includeList.Add($include) }
    if ($Extras) {
        foreach ($extra in @($Extras)) {
            if (-not [string]::IsNullOrWhiteSpace($extra) -and -not $includeList.Contains($extra)) { [void]$includeList.Add($extra) }
        }
    }

    $compileItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    $added = 0
    foreach ($include in $includeList) {
        $source = Join-Path $SourceRoot $include
        if (-not (Test-Path -LiteralPath $source)) {
            [void]$script:MissingSources.Add("$Id : $include")
            continue
        }
        $compile = $doc.CreateElement('Compile', $script:MsbuildNs)
        $compile.SetAttribute('Include', $source)
        [void]$compileItems.AppendChild($compile)
        $added++
    }
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($compileItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($compileItems) }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $ns)) {
        throw "Template $($p.Path) has no Microsoft.CSharp.targets import."
    }

    $projectPath = Join-Path $projectDir ($p.AssemblyName + '.csproj')
    $doc.Save($projectPath)

    $projectText = [System.IO.File]::ReadAllText($projectPath)
    if ($projectText.IndexOf($script:LiveScriptAssemblies, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "Generated project still references the live ScriptAssemblies folder: $projectPath"
    }
    if ($projectText -match '<ProjectReference') {
        throw "Generated project still has a ProjectReference: $projectPath"
    }
    return [pscustomobject]@{ Path = $projectPath; Dll = (Join-Path $outDir ($p.AssemblyName + '.dll')); Sources = $added }
}

function New-AsmdefProject {
    param(
        [string]$Name,
        [string]$TemplatePath,
        [string]$Flavour,
        [string[]]$Sources,
        [string[]]$AsmdefReferences,
        [hashtable]$BuiltDlls
    )

    $doc = New-Object System.Xml.XmlDocument
    $doc.PreserveWhitespace = $true
    $doc.Load($TemplatePath)
    $ns = New-Object System.Xml.XmlNamespaceManager($doc.NameTable)
    $ns.AddNamespace('m', $script:MsbuildNs)

    $projectDir = Join-Path (Join-Path $script:GenRoot $Flavour) $Name
    New-Item -ItemType Directory -Force -Path $projectDir | Out-Null
    $outDir = Join-Path (Join-Path $script:BuildRoot $Flavour) $Name
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    Set-ProjectProperty $doc $ns 'AssemblyName' $Name
    Set-ProjectProperty $doc $ns 'RootNamespace' $Name
    Set-ProjectProperty $doc $ns 'TargetFrameworkVersion' 'v4.6.1'
    Set-ProjectProperty $doc $ns 'TargetFrameworkRootPath' $script:NetFrameworkRoot
    Set-ProjectProperty $doc $ns 'OutputPath' ($outDir.TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'IntermediateOutputPath' ((Join-Path $projectDir 'obj').TrimEnd('\') + '\')
    Set-ProjectProperty $doc $ns 'TreatWarningsAsErrors' 'False'

    foreach ($node in @($doc.SelectNodes('//m:Analyzer', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    foreach ($node in @($doc.SelectNodes('//m:Compile', $ns))) { [void]$node.ParentNode.RemoveChild($node) }
    foreach ($node in @($doc.SelectNodes('//m:ProjectReference', $ns))) { [void]$node.ParentNode.RemoveChild($node) }

    # The borrowed test csproj must not keep pointing at the live ScriptAssemblies folder.
    Set-ReferencesToSnapshot $doc $ns $Name

    $importNode = $doc.SelectSingleNode('//m:Import', $ns)
    $items = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($items, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($items) }

    foreach ($reference in @($AsmdefReferences)) {
        if ($reference -match '^(UnityEngine|UnityEditor)\.') { continue }
        $hint = $null
        if ($BuiltDlls.ContainsKey($reference) -and (Test-Path -LiteralPath $BuiltDlls[$reference])) {
            $hint = $BuiltDlls[$reference]
        } elseif ($script:SnapshotByName.ContainsKey($reference)) {
            $hint = $script:SnapshotByName[$reference]
        }
        if ($hint) { Add-Reference $doc $items $ns $reference $hint }
        else { [void]$script:MissingRefs.Add("$Name : asmdef-reference $reference (no built DLL or snapshot)") }
    }

    $compileItems = $doc.CreateElement('ItemGroup', $script:MsbuildNs)
    $added = 0
    foreach ($source in @($Sources)) {
        if (-not (Test-Path -LiteralPath $source)) {
            [void]$script:MissingSources.Add("$Name : $source")
            continue
        }
        $compile = $doc.CreateElement('Compile', $script:MsbuildNs)
        $compile.SetAttribute('Include', $source)
        [void]$compileItems.AppendChild($compile)
        $added++
    }
    if ($importNode) { [void]$doc.DocumentElement.InsertBefore($compileItems, $importNode) }
    else { [void]$doc.DocumentElement.AppendChild($compileItems) }

    if (-not $doc.SelectSingleNode('//m:Import[contains(@Project, "Microsoft.CSharp.targets")]', $ns)) {
        throw "Template $TemplatePath has no Microsoft.CSharp.targets import."
    }

    $projectPath = Join-Path $projectDir ($Name + '.csproj')
    $doc.Save($projectPath)

    $projectText = [System.IO.File]::ReadAllText($projectPath)
    if ($projectText.IndexOf($script:LiveScriptAssemblies, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "Generated project still references the live ScriptAssemblies folder: $projectPath"
    }
    if ($projectText -match '<ProjectReference') {
        throw "Generated project still has a ProjectReference: $projectPath"
    }
    return [pscustomobject]@{ Path = $projectPath; Dll = (Join-Path $outDir ($Name + '.dll')); Sources = $added }
}

# --- build + diagnostics ---------------------------------------------------

function Get-ErrorKeys {
    param([string]$LogPath, [string]$FlavourRoot)

    $keys = New-Object System.Collections.ArrayList
    $seen = @{}
    if (-not (Test-Path -LiteralPath $LogPath)) { return @() }
    $flavour = Split-Path -Leaf $FlavourRoot
    $flavourGen = Join-Path $script:GenRoot $flavour
    $flavourBuild = Join-Path $script:BuildRoot $flavour
    foreach ($line in [System.IO.File]::ReadAllLines($LogPath)) {
        if ($line -notmatch '\berror\b') { continue }
        if ($line -match '^\s*\d+\s+Error\(s\)\s*$') { continue }
        $text = $line
        $text = [regex]::Replace($text, [regex]::Escape($flavourGen), '<GEN>', 'IgnoreCase')
        $text = [regex]::Replace($text, [regex]::Escape($flavourBuild), '<BUILD>', 'IgnoreCase')
        $text = [regex]::Replace($text, [regex]::Escape($FlavourRoot), '<MIRROR>', 'IgnoreCase')
        $text = [regex]::Replace($text, [regex]::Escape($script:MirrorRoot), '<MIRROR>', 'IgnoreCase')
        # A pre-existing error whose line merely moved because a patch edited above it is not a NEW
        # error; compare diagnostics by file+code+message, not by source line.
        $text = [regex]::Replace($text, '\(\d+,\d+\):', '(L,C):')
        $text = $text.Trim()
        if ($seen.ContainsKey($text)) { continue }
        $seen[$text] = $true
        [void]$keys.Add($text)
    }
    return @($keys)
}

function Get-BuildResult {
    param([string]$ProjectPath, [string]$LogPath, [string]$FlavourRoot)

    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & dotnet build $ProjectPath -nologo -v:m -m:1 -p:Configuration=Debug -p:BuildProjectReferences=false -nodeReuse:false 2>&1
        $exitCode = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previous
    }
    $lines = @($output | ForEach-Object { [string]$_ })
    Write-TextFile $LogPath ("# dotnet build $ProjectPath`n# exit=$exitCode`n" + ($lines -join "`n") + "`n")
    $errors = @(Get-ErrorKeys $LogPath $FlavourRoot)
    return [pscustomobject]@{
        ExitCode = $exitCode
        Errors = $errors
        LogPath = $LogPath
    }
}

function Compare-Multisets {
    param([string[]]$Base, [string[]]$Patched)

    $b = @{}
    $p = @{}
    foreach ($k in $Base) { if ($b.ContainsKey($k)) { $b[$k]++ } else { $b[$k] = 1 } }
    foreach ($k in $Patched) { if ($p.ContainsKey($k)) { $p[$k]++ } else { $p[$k] = 1 } }
    $new = 0
    $removed = 0
    foreach ($k in $p.Keys) { $d = $p[$k] - [int]$b[$k]; if ($d -gt 0) { $new += $d } }
    foreach ($k in $b.Keys) { $d = $b[$k] - [int]$p[$k]; if ($d -gt 0) { $removed += $d } }
    return [pscustomobject]@{ New = $new; Removed = $removed; Equal = ($new -eq 0 -and $removed -eq 0) }
}
