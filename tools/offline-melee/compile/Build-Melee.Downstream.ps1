<#
  Downstream assembly coverage for Build-Melee.ps1 -Downstream (Windows PowerShell 5.1).

  Dot-sourced by Build-Melee.ps1. It adds NOTHING to a run without -Downstream.

  WHY: the Unity Queue needs the offline compile to include every assembly that consumes what the
  melee stages touch. Zombera.Core / Zombera.Gameplay / Zombera.AI are only the first three. Every
  LIVE .asmdef whose `references` names one of them (by name or by `GUID:` -> .meta guid) is a
  downstream consumer, and every test asmdef under Assets\Tests is one of those consumers. A test
  call site that references a patched type only compiles against the patched DLL, so downstream
  assemblies MUST be compiled after the three owners, in dependency order.

  Discovery is a direct-reference rule (not transitive): an asmdef that only references
  Zombera.World does not list Core/Gameplay/AI and is not part of this set. Ordering still respects
  downstream -> downstream references so a consumer is built after its producer.

  Each downstream assembly is built under two labels:
      baseline -- LIVE as-is
      fixed    -- LIVE + p0/p1/p2 sources (Build-Melee.ps1's existing substitution)
  Test/editor assemblies use the editor flavour only; runtime assemblies use BOTH the editor and
  player flavours, because Unity Editor compiles the editor flavour (which carries *.Editor.cs /
  UNITY_EDITOR code) while a player build uses the other. Building a runtime assembly only in player
  flavour makes an editor consumer see false "does not contain a definition" errors for those
  editor-only members. NEW errors are fixed errors whose code + file + message is absent from the
  same assembly's baseline errors (line-insensitive, deduplicated across flavours).
#>

$script:DownstreamTargetAssemblies = @('Zombera.Core', 'Zombera.Gameplay', 'Zombera.AI')

# The 13 test asmdefs the Unity Queue expects offline-melee to cover. Used only for the report's
# coverage section; a missing one is explained, not fabricated.
$script:ExpectedTestAssemblies = @(
    'Zombera.Tests.Audio',
    'Zombera.Tests.DirectControl',
    'Zombera.Tests.Environment',
    'Zombera.Tests.Environment.Weather',
    'Zombera.Tests.Interaction',
    'Zombera.Tests.Outbreak',
    'Zombera.Tests.Population',
    'Zombera.Tests.Social',
    'Zombera.Tests.Social.Host',
    'Zombera.Tests.WorldStart',
    'Zombera.Tests.BathroomLayout',
    'Zombera.Tests.BiomeCoverage',
    'Zombera.Tests.WorldSessionLoad'
)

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

function Test-IsTestAssembly {
    param([pscustomobject]$Entry)
    if ($Entry.Relative -like 'Assets\Tests\*') { return $true }
    if ($Entry.Name -like 'Zombera.Tests*') { return $true }
    foreach ($option in @($Entry.Optional)) {
        if ($option -eq 'TestAssemblies') { return $true }
    }
    return $false
}

function Test-IsEditorAssembly {
    param([pscustomobject]$Entry)
    if ($Entry.Relative -like 'Assets\Editor\*') { return $true }
    if ($Entry.Name -like '*.Editor') { return $true }
    $platforms = @($Entry.IncludePlatforms)
    if ($platforms.Count -gt 0) {
        $nonEditor = @($platforms | Where-Object { $_ -ne 'Editor' })
        if ($nonEditor.Count -eq 0) { return $true }
    }
    return $false
}

# Editor flavour for every assembly (the Unity Editor compiles this one), plus player flavour for
# runtime assemblies whose LIVE <Name>.Player.csproj exists. Editor-only source (*.Editor.cs /
# UNITY_EDITOR) lives only in the editor flavour, so an editor consumer MUST reference that flavour -
# building runtime assemblies in player flavour alone produced false CS0117 errors in Zombera.Editor.
function Get-DownstreamFlavours {
    param([string]$Name, [bool]$IsTest, [bool]$IsEditor)
    if ($IsTest -or $IsEditor) { return @('editor') }
    $flavours = @('editor')
    if (Get-ProjectTemplate $Name 'player') { $flavours += 'player' }
    return $flavours
}

function Get-DownstreamSpecs {
    $entries = @()
    $guidMap = @{}
    $assetsRoot = Join-Path $LiveRoot 'Assets'
    foreach ($file in @(Get-ChildItem $assetsRoot -Recurse -Filter *.asmdef -File -ErrorAction SilentlyContinue)) {
        $full = $file.FullName
        # Packages / Library are not searched, and a nested-copy guard keeps the rule explicit.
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

        $references = @()
        if ($json.PSObject.Properties['references'] -and $json.references) {
            $references = @($json.references | ForEach-Object { [string]$_ })
        }
        $optional = @()
        if ($json.PSObject.Properties['optionalUnityReferences'] -and $json.optionalUnityReferences) {
            $optional = @($json.optionalUnityReferences | ForEach-Object { [string]$_ })
        }
        $platforms = @()
        if ($json.PSObject.Properties['includePlatforms'] -and $json.includePlatforms) {
            $platforms = @($json.includePlatforms | ForEach-Object { [string]$_ })
        }

        $entries += [pscustomobject]@{
            Name = [string]$json.name
            FullPath = $full
            Relative = $full.Substring($LiveRoot.Length).TrimStart('\')
            Guid = $guid
            References = $references
            Optional = $optional
            IncludePlatforms = $platforms
        }
    }

    $specs = @()
    foreach ($entry in $entries) {
        if ($script:DownstreamTargetAssemblies -contains $entry.Name) { continue }

        $direct = @()
        $resolved = @()
        $isThirdParty = $entry.Relative -like 'Assets\03_ThirdParty\*'
        foreach ($reference in $entry.References) {
            if (-not $reference) { continue }
            $name = Resolve-AsmdefReference $reference $guidMap
            if (-not $name) {
                # Third-party GUIDs resolve against packages outside Assets; only a first-party
                # unresolved reference can hide a Zombera consumer, so only that is worth a warning.
                if (-not $isThirdParty) { Write-HarnessWarning ("{0}: unresolved asmdef reference '{1}'." -f $entry.Name, $reference) }
                continue
            }
            if ($resolved -notcontains $name) { $resolved += $name }
            if (($script:DownstreamTargetAssemblies -contains $name) -and ($direct -notcontains $name)) { $direct += $name }
        }
        if ($direct.Count -eq 0) { continue }

        $isTest = Test-IsTestAssembly $entry
        $isEditor = Test-IsEditorAssembly $entry
        $flavours = @(Get-DownstreamFlavours $entry.Name $isTest $isEditor)
        $editorTemplate = Get-ProjectTemplate $entry.Name 'editor'
        $specs += [pscustomobject]@{
            Name = $entry.Name
            AsmdefRelative = $entry.Relative
            Guid = $entry.Guid
            DirectRefs = $direct
            ResolvedRefs = $resolved
            IsTest = $isTest
            IsEditor = $isEditor
            Kind = $(if ($isTest) { 'Test' } elseif ($isEditor) { 'Editor' } else { 'Runtime' })
            Flavours = $flavours
            TemplatePath = $editorTemplate
            Dependencies = @()
            Order = 0
        }
    }

    $names = @{}
    foreach ($spec in $specs) { $names[$spec.Name] = $true }
    foreach ($spec in $specs) {
        $spec.Dependencies = @($spec.ResolvedRefs | Where-Object { $names.ContainsKey($_) -and $_ -ne $spec.Name })
    }

    # Kahn's algorithm; ties sorted by name so two runs produce the same order.
    $pending = @{}
    foreach ($spec in $specs) { $pending[$spec.Name] = $spec }
    $ordered = @()
    $done = @{}
    while ($pending.Count -gt 0) {
        $ready = @($pending.Values | Where-Object {
            $blockers = @($_.Dependencies | Where-Object { -not $done.ContainsKey($_) })
            $blockers.Count -eq 0
        } | Sort-Object Name)
        if ($ready.Count -eq 0) {
            Write-HarnessWarning ('asmdef dependency cycle among: ' + ((@($pending.Keys) | Sort-Object) -join ', '))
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
    return $ordered
}

function Invoke-DownstreamBuilds {
    param(
        [string]$Label,
        [object[]]$Specs,
        [string[]]$ChangedFiles,
        [hashtable]$ChangedByName,
        [object[]]$AdditionalFiles,
        [hashtable]$BuiltDlls,
        [hashtable]$RefIndex,
        [string]$EditorScriptFile,
        [hashtable]$AllResults
    )

    foreach ($spec in $Specs) {
        if (-not $spec.TemplatePath) { continue }
        foreach ($flavour in @($spec.Flavours)) {
            $result = Invoke-AssemblyBuild $spec $Label $flavour $ChangedFiles $ChangedByName $AdditionalFiles $BuiltDlls $RefIndex $EditorScriptFile
            $AllResults["$Label|$($spec.Name)|$flavour"] = $result
            $display = '{0,-8} {1,-40} {2}' -f $Label.ToUpper(), ($spec.Name + ' [' + $spec.Kind + '/' + $flavour + ']'), $(if ($result.Ok) { 'OK (' + $result.Seconds.ToString('N1') + 's)' } else { 'FAIL (' + $result.ErrorCount + ' error(s), ' + $result.Seconds.ToString('N1') + 's)' })
            Write-Host $display
        }
    }
}

function Compare-DownstreamResults {
    param([object[]]$Specs, [hashtable]$AllResults)

    $rows = @()
    foreach ($spec in $Specs) {
        $gap = (-not $spec.TemplatePath)
        $baselineTotal = 0
        $fixedTotal = 0
        $newErrors = @()
        $newKeys = @{}
        $builtFlavours = @()
        $missingFlavours = @()

        if (-not $gap) {
            foreach ($flavour in @($spec.Flavours)) {
                $baseline = $null
                if ($AllResults.ContainsKey("baseline|$($spec.Name)|$flavour")) { $baseline = $AllResults["baseline|$($spec.Name)|$flavour"] }
                $fixed = $null
                if ($AllResults.ContainsKey("fixed|$($spec.Name)|$flavour")) { $fixed = $AllResults["fixed|$($spec.Name)|$flavour"] }
                if (-not $fixed) { $missingFlavours += $flavour; continue }

                $builtFlavours += $flavour
                $baselineKeys = @{}
                if ($baseline -and -not $baseline.Skipped) {
                    $baselineTotal += $baseline.ErrorCount
                    foreach ($errorItem in $baseline.Errors) {
                        $baselineKeys["$($errorItem.Code)|$($errorItem.File)|$($errorItem.Message)"] = $true
                    }
                }
                $fixedTotal += $fixed.ErrorCount
                foreach ($errorItem in $fixed.Errors) {
                    $key = "$($errorItem.Code)|$($errorItem.File)|$($errorItem.Message)"
                    if (-not $baselineKeys.ContainsKey($key) -and -not $newKeys.ContainsKey($key)) {
                        $newKeys[$key] = $true
                        $newErrors += $errorItem
                    }
                }
            }
        }

        $rows += [pscustomobject]@{
            Name = $spec.Name
            Kind = $spec.Kind
            IsTest = $spec.IsTest
            Flavours = $(if ($builtFlavours.Count -gt 0) { $builtFlavours -join '+' } else { '-' })
            MissingFlavours = @($missingFlavours)
            Order = $spec.Order
            Gap = $gap
            Baseline = $(if ($gap) { 'NO TEMPLATE' } elseif ($builtFlavours.Count -gt 0) { $baselineTotal } else { 'n/a' })
            Fixed = $(if ($gap) { 'NO TEMPLATE' } elseif ($builtFlavours.Count -gt 0) { $fixedTotal } else { 'n/a' })
            New = $(if ($gap) { 'NO TEMPLATE' } elseif ($builtFlavours.Count -gt 0) { $newErrors.Count } else { 'n/a' })
            NewErrorItems = $newErrors
            NewErrorCount = $newErrors.Count
        }
    }
    return $rows
}

function Write-DownstreamReport {
    param(
        [object[]]$Specs,
        [object[]]$Rows,
        [datetime]$StartedAt,
        [datetime]$FinishedAt
    )

    $outPath = Join-Path (Join-Path $WtRoot ('artifacts\melee\' + $Stage)) 'compile-downstream.md'
    $outDir = Split-Path $outPath -Parent
    if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Force -Path $outDir | Out-Null }

    $gaps = @($Rows | Where-Object { $_.Gap })
    $built = @($Rows | Where-Object { -not $_.Gap })
    $testCount = @($built | Where-Object { $_.IsTest }).Count
    $newTotal = 0
    foreach ($row in $Rows) { $newTotal += $row.NewErrorCount }

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# Melee ' + $Stage.ToUpper() + ' offline compile - downstream assemblies')
    $lines.Add('')
    $lines.Add(('- Run start: **{0}**' -f $StartedAt.ToString('yyyy-MM-dd HH:mm:ss')))
    $lines.Add(('- Run end: **{0}**' -f $FinishedAt.ToString('yyyy-MM-dd HH:mm:ss')))
    $lines.Add(('- Duration: **{0:N1}s**' -f ($FinishedAt - $StartedAt).TotalSeconds))
    $lines.Add(('- LIVE template root: `{0}`' -f $LiveRoot))
    $lines.Add(('- Discovered downstream assemblies: **{0}** (built **{1}**, of which **{2}** test assemblies)' -f $Specs.Count, $built.Count, $testCount))
    $lines.Add(('- Total NEW errors: **{0}**' -f $newTotal))
    $lines.Add(('- Matching rule: error code + file + message, line-insensitive, per assembly.'))
    $lines.Add('')

    $lines.Add('## Assemblies')
    $lines.Add('')
    $lines.Add('Runtime assemblies are compiled in both flavours (editor and player) and their error counts are summed; test/editor assemblies are editor-only. NEW errors are deduplicated across flavours.')
    $lines.Add('')
    $lines.Add('| Assembly | Kind | Test? | Flavours | Baseline errors | Fixed errors | NEW errors |')
    $lines.Add('|---|---|:--:|---|---:|---:|---:|')
    foreach ($row in @($Rows | Sort-Object Order)) {
        $lines.Add(('| {0} | {1} | {2} | {3} | {4} | {5} | {6} |' -f $row.Name, $row.Kind, $(if ($row.IsTest) { 'yes' } else { 'no' }), $row.Flavours, $row.Baseline, $row.Fixed, $row.New))
    }
    $lines.Add('')

    $lines.Add('## NO TEMPLATE gaps')
    $lines.Add('')
    if ($gaps.Count -eq 0) {
        $lines.Add('None: every discovered downstream assembly has its LIVE repo-root `<Name>.csproj` (or `<Name>.Player.csproj`) template.')
    }
    else {
        foreach ($gap in $gaps) {
            $lines.Add(('- **{0}** ({1}) - LIVE has no `{0}.csproj`; this assembly was NOT compiled. Coverage gap.' -f $gap.Name, $gap.Kind))
        }
    }
    $lines.Add('')
    $missingFlavourRows = @($Rows | Where-Object { -not $_.Gap -and @($_.MissingFlavours).Count -gt 0 })
    if ($missingFlavourRows.Count -gt 0) {
        $lines.Add('### Flavour template gaps (assembly still compiled)')
        $lines.Add('')
        foreach ($row in $missingFlavourRows) {
            $lines.Add(('- **{0}** - no template for: {1}; that flavour was skipped.' -f $row.Name, (@($row.MissingFlavours) -join ', ')))
        }
        $lines.Add('')
    }

    $lines.Add('## NEW errors (full text)')
    $lines.Add('')
    if ($newTotal -eq 0) {
        $lines.Add('None. Every error present in the fixed build is also present in the baseline build of the same assembly.')
    }
    else {
        foreach ($row in @($Rows | Sort-Object Order)) {
            foreach ($errorItem in $row.NewErrorItems) {
                $lines.Add(('- `{0}` - `{1}:{2}` {3}: {4}' -f $row.Name, $errorItem.File, $errorItem.Line, $errorItem.Code, $errorItem.Message))
            }
        }
    }
    $lines.Add('')

    $lines.Add('## Build order')
    $lines.Add('')
    $lines.Add('Downstream -> downstream references are ordered producer-first; the three owner assemblies (Zombera.Core, Zombera.Gameplay, Zombera.AI) were already built by Build-Melee.ps1.')
    $lines.Add('')
    foreach ($spec in @($Specs | Sort-Object Order)) {
        $deps = @($spec.Dependencies)
        $depText = $(if ($deps.Count -eq 0) { '-' } else { $deps -join ', ' })
        $lines.Add(('{0}. `{1}` - direct: {2}; downstream deps: {3}; flavours: {4}; asmdef: `{5}`' -f ($spec.Order + 1), $spec.Name, ($spec.DirectRefs -join ', '), $depText, (@($spec.Flavours) -join '+'), $spec.AsmdefRelative))
    }
    $lines.Add('')

    $lines.Add('## Expected test asmdef coverage')
    $lines.Add('')
    $lines.Add('| Expected test assembly | Discovered? | Note |')
    $lines.Add('|---|:--:|---|')
    $discoveredNames = @{}
    foreach ($spec in $Specs) { $discoveredNames[$spec.Name] = $true }
    foreach ($expected in $script:ExpectedTestAssemblies) {
        if ($discoveredNames.ContainsKey($expected)) {
            $lines.Add(('| {0} | yes | references Zombera.Core/Gameplay/AI directly |' -f $expected))
        }
        else {
            $lines.Add(('| {0} | **no** | its LIVE `.asmdef` does not list Zombera.Core, Zombera.Gameplay or Zombera.AI in `references` (direct-reference rule), so it is outside the downstream set |' -f $expected))
        }
    }
    $lines.Add('')

    if ($script:Warnings.Count -gt 0) {
        $lines.Add('## Harness warnings')
        $lines.Add('')
        foreach ($warning in $script:Warnings) { $lines.Add('- ' + $warning) }
        $lines.Add('')
    }

    [System.IO.File]::WriteAllText($outPath, (($lines -join "`r`n") + "`r`n"), (New-Object System.Text.UTF8Encoding($false)))
    return $outPath
}
