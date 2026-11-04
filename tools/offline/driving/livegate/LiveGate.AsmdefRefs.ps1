<#
  asmdef reference additions for the patched build.

  Unity bakes an asmdef's references into the LIVE generated csproj, so a diff that adds a name to
  an asmdef's references array is invisible to the patched build. This file compares the base and
  patched mirrors and plans the extra generated-project references, plus the build-order edges.
  Only patched/negative flavours consume the plan; the base mirror is never changed.
#>

$script:AsmdefRefs = @{}
$script:ExtraRefs = @{}

function Write-GateLine {
    param([string]$Line)

    Write-Host $Line
    Add-Content -LiteralPath $script:GateLog -Value $Line -Encoding UTF8
}

function Get-AsmdefReferenceList {
    param([string]$Path)

    $json = Get-Content -Raw -LiteralPath $Path | ConvertFrom-Json
    if ($null -eq $json.references) { return @() }
    return @($json.references | ForEach-Object { [string]$_ })
}

function Resolve-AsmdefReferenceTarget {
    param([string]$Project, [string]$Reference)

    $playerName = $Reference + '.Player'
    $hasPlain = $script:Projects.ContainsKey($Reference)
    $hasPlayer = $script:Projects.ContainsKey($playerName)
    if ($Project -match '\.Player$' -and $hasPlayer) {
        return [pscustomobject]@{ Kind = 'project'; Id = $playerName }
    }
    if ($hasPlain) { return [pscustomobject]@{ Kind = 'project'; Id = $Reference } }
    if ($hasPlayer) { return [pscustomobject]@{ Kind = 'project'; Id = $playerName } }
    if ($script:SnapshotByName.ContainsKey($Reference)) {
        return [pscustomobject]@{ Kind = 'snapshot'; Id = $Reference }
    }
    return [pscustomobject]@{ Kind = 'missing'; Id = $Reference }
}

function Add-AsmdefReferencePlanEntry {
    param($Plan, [string]$Project, [string]$Reference)

    $target = Resolve-AsmdefReferenceTarget -Project $Project -Reference $Reference
    if ($target.Kind -eq 'missing') {
        [void]$Plan.Lines.Add("asmdef-refs  $Project += $Reference (no project or snapshot)")
        return
    }
    if ($target.Kind -eq 'snapshot') {
        if (-not $Plan.SnapshotRefs.ContainsKey($Project)) { $Plan.SnapshotRefs[$Project] = New-Object System.Collections.ArrayList }
        if ($Plan.SnapshotRefs[$Project].Contains($Reference)) { return }
        [void]$Plan.SnapshotRefs[$Project].Add($Reference)
        [void]$Plan.Lines.Add("asmdef-refs  $Project += $Reference")
        return
    }
    if ($target.Id -eq $Project) { return }
    if ($script:Projects[$target.Id].AssemblyName -eq $script:Projects[$Project].AssemblyName) { return }

    if (-not $Plan.ProjectRefs.ContainsKey($Project)) { $Plan.ProjectRefs[$Project] = New-Object System.Collections.ArrayList }
    if ($Plan.ProjectRefs[$Project].Contains($target.Id)) { return }

    [void]$Plan.ProjectRefs[$Project].Add($target.Id)
    if (-not $Plan.Edges.ContainsKey($Project)) { $Plan.Edges[$Project] = New-Object System.Collections.ArrayList }
    if (-not $Plan.Edges[$Project].Contains($target.Id)) { [void]$Plan.Edges[$Project].Add($target.Id) }
    [void]$Plan.Lines.Add("asmdef-refs  $Project += $($target.Id)")
}

function Get-AsmdefRefPlan {
    param([string]$BaseRoot, [string]$PatchedRoot)

    $plan = [pscustomobject]@{
        ProjectRefs = @{}
        SnapshotRefs = @{}
        Edges = @{}
        Lines = New-Object System.Collections.ArrayList
        Removed = New-Object System.Collections.ArrayList
    }

    foreach ($file in @(Get-ChildItem -LiteralPath (Join-Path $BaseRoot 'Assets') -Recurse -Filter *.asmdef -File)) {
        $rel = $file.FullName.Substring($BaseRoot.Length).TrimStart('\')
        $patchedFile = Join-Path $PatchedRoot $rel
        if (-not (Test-Path -LiteralPath $patchedFile)) { continue }

        $before = @(Get-AsmdefReferenceList $file.FullName)
        $after = @(Get-AsmdefReferenceList $patchedFile)
        $added = @($after | Where-Object { $before -notcontains $_ })
        $removed = @($before | Where-Object { $after -notcontains $_ })
        if ($added.Count -eq 0 -and $removed.Count -eq 0) { continue }

        $projects = @(Get-AsmdefOwnerProjects -SourceRoot $PatchedRoot -Directory (Split-Path -Parent $rel))
        if ($projects.Count -eq 0) {
            if ($added.Count -gt 0) { [void]$plan.Lines.Add("asmdef-refs  $rel += $($added -join ',') (no compiling project)") }
            continue
        }
        foreach ($project in $projects) {
            foreach ($reference in $added) {
                if ($reference -match '^GUID:') {
                    [void]$plan.Lines.Add("asmdef-refs  $project += $reference (guid reference)")
                    continue
                }
                Add-AsmdefReferencePlanEntry -Plan $plan -Project $project -Reference $reference
            }
            foreach ($reference in $removed) {
                [void]$plan.Removed.Add("asmdef-refs  $project -= $reference (kept)")
            }
        }
    }

    $refs = @{}
    foreach ($id in $plan.ProjectRefs.Keys) {
        $refs[$id] = @($plan.ProjectRefs[$id] | ForEach-Object { [pscustomobject]@{ Kind = 'project'; Id = $_ } })
    }
    foreach ($id in $plan.SnapshotRefs.Keys) {
        $existing = if ($refs.ContainsKey($id)) { @($refs[$id]) } else { @() }
        $refs[$id] = @($existing + @($plan.SnapshotRefs[$id] | ForEach-Object { [pscustomobject]@{ Kind = 'snapshot'; Id = $_ } }))
    }
    $plan | Add-Member -NotePropertyName Refs -NotePropertyValue $refs
    return $plan
}

function Write-AsmdefRefPlan {
    param($Plan)

    foreach ($line in @($Plan.Lines)) { Write-GateLine $line }
    foreach ($line in @($Plan.Removed)) { Write-GateLine $line }
}
