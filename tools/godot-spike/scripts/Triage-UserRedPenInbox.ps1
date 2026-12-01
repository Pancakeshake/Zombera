# Triage-UserRedPenInbox.ps1 — AI Multi-Lane Inbox Triage, -MarkFixed Archiver & Summary Generator (G25 / EXP-044).
# Scans artifacts/godot-factory/user-redpen-inbox/*/issue.json (ignoring dispatches/ and _fixed/),
# routes AUTO annotations into backlog.json + per-lane briefs, archives resolved issues to _fixed/,
# and writes live inbox-summary.json on every non-DryRun run. Windows PowerShell 5.1 compatible.

param(
    [string]$InboxDir = "A:\Zombera\artifacts\godot-factory\user-redpen-inbox",
    [string]$BacklogPath = "A:\Zombera\artifacts\godot-factory\backlog.json",
    [string[]]$MarkFixed = @(),
    [string]$FixedCommit = "",
    [string]$FixedSummary = "",
    [string]$ProofImage = "",
    [switch]$SummaryOnly,
    [switch]$IncludeTriaged,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$nowUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')

function Get-JsonProp([psobject]$Obj, [string]$Name) {
    if ($null -eq $Obj) { return $null }
    foreach ($p in $Obj.PSObject.Properties) {
        if ($p.Name -ieq $Name) { return $p.Value }
    }
    return $null
}

function Set-JsonProp([psobject]$Obj, [string]$CanonicalName, [object]$Value) {
    if ($null -eq $Obj) { return }
    $dups = @($Obj.PSObject.Properties | Where-Object { $_.Name -ieq $CanonicalName -and $_.Name -cne $CanonicalName } | ForEach-Object { $_.Name })
    foreach ($d in $dups) { $Obj.PSObject.Properties.Remove($d) }
    $exact = $Obj.PSObject.Properties | Where-Object { $_.Name -ceq $CanonicalName } | Select-Object -First 1
    if ($null -ne $exact) { $exact.Value = $Value }
    else { Add-Member -InputObject $Obj -NotePropertyName $CanonicalName -NotePropertyValue $Value -Force }
}

function Write-JsonAtomic([string]$Path, [object]$Obj, [int]$Depth = 8) {
    $parent = Split-Path -Parent $Path
    if ($parent -and -not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $tmp = "$Path.tmp"
    [System.IO.File]::WriteAllText($tmp, ($Obj | ConvertTo-Json -Depth $Depth), $utf8NoBom)
    Move-Item -LiteralPath $tmp -Destination $Path -Force
}

function Resolve-TargetLane {
    param([string]$DeclaredLane, [string[]]$Tags, [string]$Note)
    $d = if ($null -ne $DeclaredLane) { $DeclaredLane.Trim() } else { 'AUTO' }
    if ($d -and $d -ne 'AUTO' -and $d -ne 'NEW_LANE') { return $d }

    $joined = ((@($Tags) -join ' ') + ' ' + $Note).ToLowerInvariant()
    if ($d -eq 'NEW_LANE') {
        $slug = 'custom'
        if ($Tags -and $Tags.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($Tags[0])) {
            $slug = ($Tags[0].ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
        }
        if ([string]::IsNullOrWhiteSpace($slug)) { $slug = 'custom' }
        return "new-lane-$slug"
    }

    if ($joined -match '\b(road|shopfront|terrain|fog|lighting|carpark|tree|sky|water|building|sidewalk|floating|curb|asphalt)\b') { return 'lane-a-world-gfx' }
    if ($joined -match '\b(zombie|combat|interior|destruction|actor|weapon|ragdoll|animation|clipping|horse|npc|melee|gore)\b') { return 'lane-b-actors-combat-interiors' }
    if ($joined -match '\b(ui|hud|menu|minimap|compass|panel|font|button|creator|radio|perf|fps)\b') { return 'lane-c-ui-hud' }
    if ($joined -match '\b(start|scenario|car|house|town|wealth|spawn|vehicle|dog|k9|safehouse)\b') { return 'lane-f-game-starts' }

    $tagSlug = 'general'
    if ($Tags -and $Tags.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($Tags[0])) {
        $tagSlug = ($Tags[0].ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
    }
    if ([string]::IsNullOrWhiteSpace($tagSlug)) { $tagSlug = 'general' }
    return "new-lane-$tagSlug"
}

function Resolve-Priority([string]$Severity) {
    switch (($Severity + '').ToUpperInvariant()) {
        'CRITICAL' { return 'P0' }
        'MAJOR'    { return 'P1' }
        default    { return 'P2' }
    }
}

function Build-SummaryEntry([string]$Folder, [psobject]$Doc) {
    $idRaw = [string](Get-JsonProp $Doc 'IssueId')
    $issueId = if ([string]::IsNullOrWhiteSpace($idRaw)) { Split-Path -Leaf $Folder } else { $idRaw }
    $stRaw = [string](Get-JsonProp $Doc 'Status')
    $st = if ([string]::IsNullOrWhiteSpace($stRaw)) { 'new' } else { $stRaw.Trim().ToLowerInvariant() }
    $created = [string](Get-JsonProp $Doc 'CreatedUtc')
    $annRel = [string](Get-JsonProp $Doc 'AnnotatedImage')
    $annPath = if (-not [string]::IsNullOrWhiteSpace($annRel)) { Join-Path $Folder $annRel } else { '' }
    $anns = @(Get-JsonProp $Doc 'Annotations')
    $bestSev = 'MINOR'; $bestRank = 2
    $tagList = New-Object System.Collections.ArrayList
    $notes = New-Object System.Collections.ArrayList
    foreach ($a in $anns) {
        if ($null -eq $a) { continue }
        $sv = ([string](Get-JsonProp $a 'Severity')).Trim().ToUpperInvariant()
        $rk = if ($sv -eq 'CRITICAL') { 0 } elseif ($sv -eq 'MAJOR') { 1 } else { 2 }
        if ($rk -lt $bestRank) { $bestRank = $rk; $bestSev = if ($sv) { $sv } else { 'MAJOR' } }
        foreach ($tg in @(Get-JsonProp $a 'Tags')) {
            $ts = [string]$tg
            if (-not [string]::IsNullOrWhiteSpace($ts) -and -not $tagList.Contains($ts)) { [void]$tagList.Add($ts) }
        }
        $nt = ([string](Get-JsonProp $a 'Note')).Trim()
        if (-not [string]::IsNullOrWhiteSpace($nt)) { [void]$notes.Add($nt) }
    }
    if ($anns.Count -eq 0) { $bestSev = 'MAJOR' }
    $fc = [string](Get-JsonProp $Doc 'FixedCommit'); $fu = [string](Get-JsonProp $Doc 'FixedUtc')
    $fs = [string](Get-JsonProp $Doc 'FixedSummary'); $pi = [string](Get-JsonProp $Doc 'ProofImage')
    return [ordered]@{
        issueId = $issueId; status = $st; createdUtc = $created; severity = $bestSev
        tags = @($tagList.ToArray()); note = ($notes.ToArray() -join ' | '); annotatedImage = $annPath
        fixedCommit = $fc; fixedUtc = $fu; fixedSummary = $fs; proofImage = $pi
    }
}

function Write-InboxSummary([string]$InboxRoot, [switch]$NoWrite) {
    $openList = New-Object System.Collections.ArrayList
    $fixedList = New-Object System.Collections.ArrayList
    $triagedCount = 0
    if (Test-Path -LiteralPath $InboxRoot) {
        $topDirs = @(Get-ChildItem -LiteralPath $InboxRoot -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ne 'dispatches' -and $_.Name -ne '_fixed' })
        foreach ($d in $topDirs) {
            $jf = Join-Path $d.FullName 'issue.json'
            if (-not (Test-Path -LiteralPath $jf -PathType Leaf)) { continue }
            $doc = [System.IO.File]::ReadAllText($jf) | ConvertFrom-Json
            if ($null -eq $doc) { continue }
            $entry = Build-SummaryEntry $d.FullName $doc
            if ($entry.status -eq 'fixed') { [void]$fixedList.Add($entry) }
            else {
                if ($entry.status -eq 'triaged') { $triagedCount++ }
                [void]$openList.Add($entry)
            }
        }
        $fixedRoot = Join-Path $InboxRoot '_fixed'
        if (Test-Path -LiteralPath $fixedRoot) {
            foreach ($d in @(Get-ChildItem -LiteralPath $fixedRoot -Directory -ErrorAction SilentlyContinue)) {
                $jf = Join-Path $d.FullName 'issue.json'
                if (-not (Test-Path -LiteralPath $jf -PathType Leaf)) { continue }
                $doc = [System.IO.File]::ReadAllText($jf) | ConvertFrom-Json
                if ($null -eq $doc) { continue }
                [void]$fixedList.Add((Build-SummaryEntry $d.FullName $doc))
            }
        }
    }
    $openSorted = @($openList.ToArray() | Sort-Object @{ Expression = { $_.createdUtc }; Descending = $true }, @{ Expression = { $_.issueId }; Descending = $true })
    $fixedSorted = @($fixedList.ToArray() | Sort-Object @{ Expression = { if ($_.fixedUtc) { $_.fixedUtc } else { $_.createdUtc } }; Descending = $true }, @{ Expression = { $_.issueId }; Descending = $true })
    $summary = [ordered]@{
        schema = 'zombera-user-redpen-summary/1'
        updatedUtc = $nowUtc
        openCount = $openSorted.Count
        triagedCount = $triagedCount
        fixedCount = $fixedSorted.Count
        open = $openSorted
        fixed = $fixedSorted
    }
    $sumPath = Join-Path $InboxRoot 'inbox-summary.json'
    if (-not $NoWrite) { Write-JsonAtomic $sumPath $summary 8 }
    return [pscustomobject]@{ Path = $sumPath; Summary = $summary }
}

$markIds = @($MarkFixed | ForEach-Object { ([string]$_) -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$markedFixed = New-Object System.Collections.ArrayList
$backlogMarkedFixed = 0
$processedIssues = 0; $totalAnnotations = 0; $backlogAdded = 0
$laneBuckets = @{}; $dispatchBriefs = @()

if ($markIds.Count -gt 0) {
    $fixedDir = Join-Path $InboxDir '_fixed'
    foreach ($fid in $markIds) {
        $srcDir = Join-Path $InboxDir $fid
        $arcDir = Join-Path $fixedDir $fid
        $inArchive = $false
        $targetDir = if (Test-Path -LiteralPath (Join-Path $srcDir 'issue.json') -PathType Leaf) { $srcDir }
            elseif (Test-Path -LiteralPath (Join-Path $arcDir 'issue.json') -PathType Leaf) { $inArchive = $true; $arcDir }
            else { throw "User Red-Pen issue '$fid' not found under $InboxDir or $fixedDir" }
        $jf = Join-Path $targetDir 'issue.json'
        $doc = [System.IO.File]::ReadAllText($jf) | ConvertFrom-Json
        Set-JsonProp $doc 'Status' 'fixed'
        Set-JsonProp $doc 'FixedUtc' $nowUtc
        Set-JsonProp $doc 'FixedCommit' $FixedCommit
        Set-JsonProp $doc 'FixedSummary' $FixedSummary
        if (-not [string]::IsNullOrWhiteSpace($ProofImage)) { Set-JsonProp $doc 'ProofImage' $ProofImage }
        if (-not $DryRun) {
            Write-JsonAtomic $jf $doc 8
            if (-not $inArchive) {
                if (-not (Test-Path -LiteralPath $fixedDir)) { New-Item -ItemType Directory -Force -Path $fixedDir | Out-Null }
                if (Test-Path -LiteralPath $arcDir) { Remove-Item -LiteralPath $arcDir -Recurse -Force }
                Move-Item -LiteralPath $srcDir -Destination $arcDir -Force
            }
        }
        [void]$markedFixed.Add($fid)
    }
    if (-not $DryRun -and (Test-Path -LiteralPath $BacklogPath -PathType Leaf)) {
        $blObj = [System.IO.File]::ReadAllText($BacklogPath) | ConvertFrom-Json
        if ($null -ne $blObj -and $null -ne $blObj.items) {
            foreach ($item in @($blObj.items)) {
                $itemId = [string](Get-JsonProp $item 'id')
                foreach ($fid in $markedFixed) {
                    if ($itemId -like "USER-REDPEN-$fid-*") {
                        Set-JsonProp $item 'status' 'fixed'
                        Set-JsonProp $item 'fixedCommit' $FixedCommit
                        Set-JsonProp $item 'fixedUtc' $nowUtc
                        Set-JsonProp $item 'fixedSummary' $FixedSummary
                        $backlogMarkedFixed++
                        break
                    }
                }
            }
            if ($backlogMarkedFixed -gt 0) {
                Set-JsonProp $blObj 'updatedUtc' $nowUtc
                Write-JsonAtomic $BacklogPath $blObj 8
            }
        }
    }
} elseif (-not $SummaryOnly) {
    $issueFiles = @()
    if (Test-Path -LiteralPath $InboxDir) {
        $issueFiles = @(Get-ChildItem -LiteralPath $InboxDir -Directory -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -ne 'dispatches' -and $_.Name -ne '_fixed' } |
            ForEach-Object { Join-Path $_.FullName 'issue.json' } |
            Where-Object { Test-Path -LiteralPath $_ -PathType Leaf })
    }
    $newBacklogTickets = @()
    $triagedFiles = @()

    foreach ($jf in $issueFiles) {
        $doc = [System.IO.File]::ReadAllText($jf) | ConvertFrom-Json
        if ($null -eq $doc) { continue }
        $st = ([string](Get-JsonProp $doc 'Status')).Trim().ToLowerInvariant()
        if ($st -eq 'fixed') { continue }
        if (-not $IncludeTriaged -and $st -ne 'new') { continue }

        $folder = Split-Path -Parent $jf
        $annPng = Join-Path $folder ([string](Get-JsonProp $doc 'AnnotatedImage'))
        $rawPng = Join-Path $folder ([string](Get-JsonProp $doc 'RawImage'))
        $idProp = [string](Get-JsonProp $doc 'IssueId')
        $issueId = if ([string]::IsNullOrWhiteSpace($idProp)) { Split-Path -Leaf $folder } else { $idProp }
        $ctx = Get-JsonProp $doc 'WorldContext'

        $processedIssues++
        foreach ($a in @(Get-JsonProp $doc 'Annotations')) {
            if ($null -eq $a) { continue }
            $totalAnnotations++
            $aId = [int](Get-JsonProp $a 'Id')
            $tags = @(Get-JsonProp $a 'Tags' | ForEach-Object { [string]$_ })
            $note = [string](Get-JsonProp $a 'Note')
            $sevRaw = [string](Get-JsonProp $a 'Severity')
            $sev = if ([string]::IsNullOrWhiteSpace($sevRaw)) { 'MAJOR' } else { $sevRaw.ToUpperInvariant() }
            $lane = Resolve-TargetLane -DeclaredLane ([string](Get-JsonProp $a 'Lane')) -Tags $tags -Note $note
            $prio = Resolve-Priority $sev

            if (-not $laneBuckets.ContainsKey($lane)) { $laneBuckets[$lane] = @() }
            $entry = [ordered]@{
                ticketId = "USER-REDPEN-$issueId-$aId"; issueId = $issueId; annotationId = $aId
                severity = $sev; priority = $prio; lane = $lane; tags = $tags
                note = if ([string]::IsNullOrWhiteSpace($note)) { ($tags -join ', ') } else { $note }
                bbox = @(Get-JsonProp $a 'Bbox'); annotatedImage = $annPng; rawImage = $rawPng; worldContext = $ctx
            }
            $laneBuckets[$lane] += $entry

            $camPos = Get-JsonProp $ctx 'CameraPos'
            $camStr = if ($camPos) { "($($camPos -join ','))" } else { '(0,0,0)' }
            $bldgStr = if ($ctx) { "#$(Get-JsonProp $ctx 'NearestBuildingIndex') ($(Get-JsonProp $ctx 'NearestBuildingUse'), $(Get-JsonProp $ctx 'NearestBuildingDistM')m)" } else { 'n/a' }
            $newBacklogTickets += [ordered]@{
                id = $entry.ticketId; priority = $prio; lane = $lane; status = 'queued'
                title = "User Red-Pen [$sev]: $($entry.note)"
                detail = "Issue $issueId #$aId bbox=[$($entry.bbox -join ',')] tags=[$($tags -join ',')] cam=$camStr nearestBldg=$bldgStr img=$annPng"
            }
        }
        $triagedFiles += @{ Path = $jf; Doc = $doc }
    }

    $dispatchDir = Join-Path $InboxDir 'dispatches'
    if (-not $DryRun -and $laneBuckets.Count -gt 0) {
        if (-not (Test-Path -LiteralPath $dispatchDir)) { New-Item -ItemType Directory -Force -Path $dispatchDir | Out-Null }
        foreach ($laneKey in ($laneBuckets.Keys | Sort-Object)) {
            $items = $laneBuckets[$laneKey]
            $briefPath = Join-Path $dispatchDir "$laneKey-brief.md"
            $lines = @("# User Red-Pen Dispatch Brief - $laneKey", "", "- **Generated (UTC):** $nowUtc", "- **Ticket Count:** $($items.Count)", "")
            foreach ($it in $items) {
                $annUrl = 'file:///' + ($it.annotatedImage -replace '\\', '/')
                $rawUrl = 'file:///' + ($it.rawImage -replace '\\', '/')
                $cam = if ($it.worldContext -and (Get-JsonProp $it.worldContext 'CameraPos')) { (Get-JsonProp $it.worldContext 'CameraPos') -join ', ' } else { 'n/a' }
                $plr = if ($it.worldContext -and (Get-JsonProp $it.worldContext 'PlayerPos')) { (Get-JsonProp $it.worldContext 'PlayerPos') -join ', ' } else { 'n/a' }
                $bldg = if ($it.worldContext) { "#$(Get-JsonProp $it.worldContext 'NearestBuildingIndex') ($(Get-JsonProp $it.worldContext 'NearestBuildingUse'), $(Get-JsonProp $it.worldContext 'NearestBuildingDistM')m)" } else { 'n/a' }
                $lines += "## [$($it.priority) / $($it.severity)] $($it.ticketId)"
                $lines += "- **Note:** $($it.note)"
                $lines += "- **Tags:** $($it.tags -join ', ')"
                $lines += "- **BBox (0..1000):** ``[$($it.bbox -join ',')]``"
                $lines += "- **3D Context:** Camera ``($cam)`` | Player ``($plr)`` | Nearest Building ``$bldg`` | Weather ``$(Get-JsonProp $it.worldContext 'Weather')`` | FPS ``$(Get-JsonProp $it.worldContext 'Fps')``"
                $lines += "- **Screenshots:** [annotated.png]($annUrl) | [raw.png]($rawUrl)"
                $lines += ""
            }
            [System.IO.File]::WriteAllText($briefPath, ($lines -join "`r`n"), $utf8NoBom)
            $dispatchBriefs += $briefPath
        }
    }

    if (-not $DryRun -and $newBacklogTickets.Count -gt 0) {
        $existingItems = @(); $schema = 'zombera-godot-backlog/1'
        if (Test-Path -LiteralPath $BacklogPath -PathType Leaf) {
            $blObj = [System.IO.File]::ReadAllText($BacklogPath) | ConvertFrom-Json
            if ($blObj.schema) { $schema = [string]$blObj.schema }
            if ($blObj.items) { $existingItems = @($blObj.items) }
        }
        $existingIds = @{}
        foreach ($ex in $existingItems) { if ($ex.id) { $existingIds[[string]$ex.id] = $true } }
        $merged = New-Object System.Collections.ArrayList
        foreach ($ex in $existingItems) { [void]$merged.Add($ex) }
        foreach ($nt in $newBacklogTickets) {
            if (-not $existingIds.ContainsKey($nt.id)) { [void]$merged.Add($nt); $backlogAdded++ }
        }
        Write-JsonAtomic $BacklogPath ([ordered]@{ schema = $schema; updatedUtc = $nowUtc; items = @($merged.ToArray()) }) 8
        foreach ($tf in $triagedFiles) {
            Set-JsonProp $tf.Doc 'Status' 'triaged'
            Write-JsonAtomic $tf.Path $tf.Doc 8
        }
    }
}

$sumRes = Write-InboxSummary $InboxDir -NoWrite:$DryRun
$routeCounts = [ordered]@{}
foreach ($k in ($laneBuckets.Keys | Sort-Object)) { $routeCounts[$k] = $laneBuckets[$k].Count }

[ordered]@{
    ok = $true; dryRun = [bool]$DryRun; summaryOnly = [bool]$SummaryOnly; inboxDir = $InboxDir
    processedIssues = $processedIssues; totalAnnotations = $totalAnnotations; backlogAdded = $backlogAdded
    markedFixed = @($markedFixed.ToArray()); backlogMarkedFixed = $backlogMarkedFixed
    openCount = $sumRes.Summary.openCount; triagedCount = $sumRes.Summary.triagedCount; fixedCount = $sumRes.Summary.fixedCount
    summaryPath = $sumRes.Path; routes = $routeCounts; dispatchBriefs = $dispatchBriefs
} | ConvertTo-Json -Depth 4 -Compress
