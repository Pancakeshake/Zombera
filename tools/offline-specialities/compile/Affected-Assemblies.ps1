#requires -Version 5.1
<#
    Affected-assembly discovery for Build-Specialities.ps1 (Windows PowerShell 5.1).
    Dot-sourced by Build-Specialities.ps1 before the fixed build.

    WHY: fast builds compile a hand-written subset and take every other assembly from a snapshot that
    predates the source. An assembly that consumes a changed owner (a test asmdef, Assembly-CSharp-Editor,
    Zombera.UI, Zombera.World.City ...) then compiles against a stale DLL and hides a real break. This
    file finds the full set instead of guessing it.

    Rule: an assembly is IN the set when it (a) owns one of our shipping .cs paths, or (b) references,
    transitively, an assembly that does. Owners come from the nearest .asmdef in THIS WORKTREE; the
    reference graph comes from its .asmdef `references` (name or GUID: -> .meta guid), plus the two
    predefined assemblies: Assembly-CSharp references every autoReferenced asmdef, and
    Assembly-CSharp-Editor references Assembly-CSharp as well. Tests under Assets\Tests, editor asmdefs
    under Assets\Editor and the predefined assemblies are therefore covered by construction.

    Third-party assemblies (Assets\03_ThirdParty, Assets\UMA, Assets\ai.meshy) are discovered as
    consumers but are NOT rebuilt: they stay snapshot DLLs, as the brief requires. A needed missing
    template is reported as a gap and fails the gate; it is never silently skipped.
#>

$script:FirstPartyRoots = @('Assets\01_Game\', 'Assets\Editor\', 'Assets\Tests\', 'Assets\Scripts\', 'Assets\02_Shared\')
$script:ThirdPartyRoots = @('Assets\03_ThirdParty\', 'Assets\UMA\', 'Assets\ai.meshy\')

function Test-FirstPartyAssembly {
    param([string]$Relative)
    foreach ($root in $script:FirstPartyRoots) {
        if ($Relative.StartsWith($root, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

function Resolve-AsmdefReference {
    param([string]$Reference, [hashtable]$GuidMap)
    if (-not $Reference) { return $null }
    $text = $Reference.Trim()
    if ($text.StartsWith('GUID:', [System.StringComparison]::OrdinalIgnoreCase)) {
        $guid = $text.Substring(5).Trim().ToLowerInvariant()
        if ($GuidMap.ContainsKey($guid)) { return [string]$GuidMap[$guid] }
        return $null
    }
    if ($text.EndsWith('.asmdef', [System.StringComparison]::OrdinalIgnoreCase)) {
        return [System.IO.Path]::GetFileNameWithoutExtension($text)
    }
    return $text
}

# Every asmdef in this worktree (Tests and Editor included), with its resolved references.
function Get-LiveAssemblyGraph {
    param([string]$TreeRoot)

    $entries = @()
    $guidMap = @{}
    $assetsRoot = Join-Path $TreeRoot 'Assets'
    foreach ($file in @(Get-ChildItem $assetsRoot -Recurse -Filter *.asmdef -File -ErrorAction SilentlyContinue)) {
        $full = $file.FullName
        if ($full -match '\\Packages\\' -or $full -match '\\Library\\') { continue }
        try { $json = Get-Content $full -Raw | ConvertFrom-Json }
        catch { Write-HarnessWarning "asmdef unreadable (skipped): $full"; continue }
        if (-not $json.PSObject.Properties['name'] -or -not $json.name) { continue }

        $meta = $full + '.meta'
        $guid = $null
        if (Test-Path $meta) {
            $match = [regex]::Match((Get-Content $meta -Raw), 'guid:\s*([0-9a-fA-F]{32})')
            if ($match.Success) { $guid = $match.Groups[1].Value.ToLowerInvariant() }
        }
        if ($guid) { $guidMap[$guid] = [string]$json.name }

        $rawReferences = @()
        if ($json.PSObject.Properties['references'] -and $json.references) {
            $rawReferences = @($json.references | ForEach-Object { [string]$_ })
        }
        $platforms = @()
        if ($json.PSObject.Properties['includePlatforms'] -and $json.includePlatforms) {
            $platforms = @($json.includePlatforms | ForEach-Object { [string]$_ })
        }
        $auto = $true
        if ($json.PSObject.Properties['autoReferenced']) { $auto = [bool]$json.autoReferenced }
        $optional = @()
        if ($json.PSObject.Properties['optionalUnityReferences'] -and $json.optionalUnityReferences) {
            $optional = @($json.optionalUnityReferences | ForEach-Object { [string]$_ })
        }

        $relative = $full.Substring($TreeRoot.Length).TrimStart('\')
        $entries += [pscustomobject]@{
            Name = [string]$json.name
            Relative = $relative
            Guid = $guid
            RawReferences = $rawReferences
            IncludePlatforms = $platforms
            AutoReferenced = $auto
            Optional = $optional
            IsTest = (($optional -contains 'TestAssemblies') -or ($relative -like 'Assets\Tests\*'))
            IsEditor = (($relative -like 'Assets\Editor\*') -or ($json.name -like '*.Editor') -or
                        (@($platforms).Count -gt 0 -and @($platforms | Where-Object { $_ -ne 'Editor' }).Count -eq 0))
            IsFirstParty = (Test-FirstPartyAssembly $relative)
        }
    }

    # Resolve references now that every GUID is known.
    foreach ($entry in $entries) {
        $resolved = @()
        foreach ($reference in $entry.RawReferences) {
            $name = Resolve-AsmdefReference $reference $guidMap
            if (-not $name) {
                if ($entry.IsFirstParty) { Write-HarnessWarning ("{0}: unresolved asmdef reference '{1}'." -f $entry.Name, $reference) }
                continue
            }
            if ($resolved -notcontains $name) { $resolved += $name }
        }
        $entry | Add-Member -NotePropertyName References -NotePropertyValue $resolved
    }

    # Predefined assemblies are assembled from the autoReferenced set, exactly as Unity defines them.
    $autoNames = @($entries | Where-Object { $_.AutoReferenced } | ForEach-Object { $_.Name })
    $entries += [pscustomobject]@{
        Name = 'Assembly-CSharp'; Relative = '(predefined)'; Guid = $null
        RawReferences = @(); References = $autoNames; IncludePlatforms = @()
        AutoReferenced = $true; Optional = @(); IsTest = $false; IsEditor = $false; IsFirstParty = $true
    }
    $editorRefs = @('Assembly-CSharp') + $autoNames
    $entries += [pscustomobject]@{
        Name = 'Assembly-CSharp-Editor'; Relative = '(predefined)'; Guid = $null
        RawReferences = @(); References = $editorRefs; IncludePlatforms = @()
        AutoReferenced = $true; Optional = @(); IsTest = $false; IsEditor = $true; IsFirstParty = $true
    }
    return $entries
}

# Nearest owning asmdef / predefined assembly for a worktree-relative source path. A path whose file
# does not exist in the tree yet (a new file) still resolves through the real folder hierarchy.
function Get-OwnerAssembly {
    param([string]$RelativePath, [string]$TreeRoot)

    $dir = Split-Path (Join-Path $TreeRoot $RelativePath) -Parent
    while ($dir -and $dir.StartsWith($TreeRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        $asmdef = Get-ChildItem $dir -Filter *.asmdef -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($asmdef) { return (Get-Content $asmdef.FullName -Raw | ConvertFrom-Json).name }
        $parent = Split-Path $dir -Parent
        if ($parent -eq $dir) { break }
        $dir = $parent
    }
    return 'Assembly-CSharp'
}

# Our shipping .cs paths: the files this brief creates or changes, as worktree-relative paths.
function Get-ShippingPaths {
    param([string[]]$Paths)

    $normalized = @()
    foreach ($relative in @($Paths)) {
        if (-not $relative) { continue }
        $normalized += (($relative -replace '/', '\').Trim())
    }
    return $normalized
}

# Template paths for a LIVE assembly name: <Name>.csproj (editor) and <Name>.Player.csproj (player).
function Get-AssemblyTemplates {
    param([string]$Name, [string]$LiveRoot)
    $templates = @{}
    $editor = Join-Path $LiveRoot ($Name + '.csproj')
    if (Test-Path $editor) { $templates['editor'] = $editor }
    $player = Join-Path $LiveRoot ($Name + '.Player.csproj')
    if (Test-Path $player) { $templates['player'] = $player }
    return $templates
}

function Get-TemplateProjectReferences {
    param([string]$Path)
    if (-not $Path -or -not (Test-Path $Path)) { return @() }
    $doc = New-Object System.Xml.XmlDocument
    $doc.Load($Path)
    $names = @()
    foreach ($node in @($doc.SelectNodes("//*[local-name()='ProjectReference']"))) {
        $include = $node.GetAttribute('Include')
        if (-not $include) { continue }
        $leaf = [System.IO.Path]::GetFileNameWithoutExtension(($include -replace '/', '\'))
        if ($leaf.EndsWith('.Player', [System.StringComparison]::OrdinalIgnoreCase)) {
            $leaf = $leaf.Substring(0, $leaf.Length - '.Player'.Length)
        }
        if ($names -notcontains $leaf) { $names += $leaf }
    }
    return $names
}

function Get-AffectedBuildSpecs {
    param(
        [string]$TreeRoot,
        [string]$LiveRoot,
        [string[]]$ShippingPaths
    )

    $graph = @(Get-LiveAssemblyGraph $TreeRoot)
    $byName = @{}
    foreach ($entry in $graph) { $byName[$entry.Name] = $entry }

    # Reverse edges over the resolved reference graph (predefined assemblies included above).
    $reverse = @{}
    foreach ($entry in $graph) {
        foreach ($reference in @($entry.References)) {
            if (-not $reverse.ContainsKey($reference)) { $reverse[$reference] = @() }
            if ($reverse[$reference] -notcontains $entry.Name) { $reverse[$reference] += $entry.Name }
        }
    }

    $owners = @()
    foreach ($relative in $ShippingPaths) {
        $owner = Get-OwnerAssembly $relative $TreeRoot
        if ($owners -notcontains $owner) { $owners += $owner }
    }

    # Closure: everything that reaches an owner through a reference chain.
    $affected = New-Object System.Collections.Generic.HashSet[string]
    $queue = New-Object System.Collections.Generic.Queue[string]
    foreach ($owner in $owners) {
        if (-not $byName.ContainsKey($owner)) { Write-HarnessWarning "owner assembly '$owner' has no LIVE asmdef/template entry."; continue }
        [void]$affected.Add($owner)
        $queue.Enqueue($owner)
    }
    while ($queue.Count -gt 0) {
        $current = $queue.Dequeue()
        if (-not $reverse.ContainsKey($current)) { continue }
        foreach ($consumer in @($reverse[$current])) {
            if (-not $affected.Contains($consumer)) {
                [void]$affected.Add($consumer)
                $queue.Enqueue($consumer)
            }
        }
    }

    $specs = @()
    foreach ($name in @($affected | Sort-Object)) {
        $entry = $byName[$name]
        if (-not $entry) { continue }
        if (-not $entry.IsFirstParty) {
            Write-HarnessWarning ("affected third-party assembly '{0}' is left as a snapshot DLL (not rebuilt)." -f $name)
            continue
        }
        $templates = Get-AssemblyTemplates $name $LiveRoot
        $flavours = @()
        foreach ($flavour in @('editor', 'player')) {
            if ($templates.ContainsKey($flavour)) { $flavours += $flavour }
        }
        $dependencies = @()
        $templateForOrder = $(if ($templates.ContainsKey('editor')) { $templates['editor'] } elseif ($templates.ContainsKey('player')) { $templates['player'] } else { $null })
        foreach ($reference in @(Get-TemplateProjectReferences $templateForOrder)) {
            if ($reference -ne $name -and $affected.Contains($reference) -and $dependencies -notcontains $reference) { $dependencies += $reference }
        }
        foreach ($reference in @($entry.References)) {
            if ($reference -ne $name -and $affected.Contains($reference) -and $dependencies -notcontains $reference) { $dependencies += $reference }
        }

        $kind = 'Runtime'
        if ($entry.IsTest) { $kind = 'Test' } elseif ($entry.IsEditor) { $kind = 'Editor' }
        $specs += [pscustomobject]@{
            Name = $name
            Kind = $kind
            IsTest = $entry.IsTest
            IsEditor = $entry.IsEditor
            AsmdefRelative = $entry.Relative
            Templates = $templates
            Flavours = $flavours
            Dependencies = $dependencies
            MissingTemplate = ($flavours.Count -eq 0)
            Order = 0
        }
    }

    # Kahn's algorithm on the affected subgraph; ties by name for a stable build order.
    $pending = @{}
    foreach ($spec in $specs) { $pending[$spec.Name] = $spec }
    $ordered = @()
    $done = @{}
    while ($pending.Count -gt 0) {
        $ready = @($pending.Values | Where-Object {
            @($_.Dependencies | Where-Object { -not $done.ContainsKey($_) }).Count -eq 0
        } | Sort-Object Name)
        if ($ready.Count -eq 0) {
            Write-HarnessWarning ('affected asmdef dependency cycle among: ' + ((@($pending.Keys) | Sort-Object) -join ', '))
            $ready = @($pending.Values | Sort-Object Name)
        }
        foreach ($spec in $ready) {
            $ordered += $spec
            $done[$spec.Name] = $true
            $pending.Remove($spec.Name)
        }
    }
    $index = 0
    foreach ($spec in $ordered) { $spec.Order = $index; $index++ }

    return [pscustomobject]@{
        Owners = @($owners)
        Specs = $ordered
        Graph = $graph
        ReverseEdges = $reverse
    }
}
