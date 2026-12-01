# Triage-UserRedPenInbox.ps1 — AI Multi-Lane Inbox Triage & Dispatcher for G25 Red-Pen QA issues.
# Scans artifacts/godot-factory/user-redpen-inbox/*/issue.json, auto-routes AUTO annotations to
# existing/new lanes, appends P0/P1/P2 tickets into backlog.json, and generates per-lane briefs.

param(
    [string]$InboxDir = "A:\Zombera\artifacts\godot-factory\user-redpen-inbox",
    [string]$BacklogPath = "A:\Zombera\artifacts\godot-factory\backlog.json",
    [switch]$IncludeTriaged,
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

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

    if ($joined -match '\b(road|shopfront|terrain|fog|lighting|carpark|tree|sky|water|building|sidewalk|floating|curb|asphalt)\b') {
        return 'lane-a-world-gfx'
    }
    if ($joined -match '\b(zombie|combat|interior|destruction|actor|weapon|ragdoll|animation|clipping|horse|npc|melee|gore)\b') {
        return 'lane-b-actors-combat-interiors'
    }
    if ($joined -match '\b(ui|hud|menu|minimap|compass|panel|font|button|creator|radio|perf|fps)\b') {
        return 'lane-c-ui-hud'
    }
    if ($joined -match '\b(start|scenario|car|house|town|wealth|spawn|vehicle|dog|k9|safehouse)\b') {
        return 'lane-f-game-starts'
    }

    $tagSlug = 'general'
    if ($Tags -and $Tags.Count -gt 0 -and -not [string]::IsNullOrWhiteSpace($Tags[0])) {
        $tagSlug = ($Tags[0].ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
    }
    if ([string]::IsNullOrWhiteSpace($tagSlug)) { $tagSlug = 'general' }
    return "new-lane-$tagSlug"
}

function Resolve-Priority {
    param([string]$Severity)
    switch (($Severity + '').ToUpperInvariant()) {
        'CRITICAL' { return 'P0' }
        'MAJOR'    { return 'P1' }
        default    { return 'P2' }
    }
}

$issueFiles = @()
if (Test-Path -LiteralPath $InboxDir) {
    $issueFiles = @(Get-ChildItem -LiteralPath $InboxDir -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -ne 'dispatches' } |
        ForEach-Object { Join-Path $_.FullName 'issue.json' } |
        Where-Object { Test-Path -LiteralPath $_ })
}

$laneBuckets = @{}
$newBacklogTickets = @()
$processedIssues = 0
$totalAnnotations = 0
$triagedFiles = @()

foreach ($jf in $issueFiles) {
    $doc = Get-Content -LiteralPath $jf -Raw | ConvertFrom-Json
    if ($null -eq $doc) { continue }
    $st = ([string]$doc.status).ToLowerInvariant()
    if (-not $IncludeTriaged -and $st -ne 'new') { continue }

    $folder = Split-Path -Parent $jf
    $annPng = Join-Path $folder ([string]$doc.annotatedImage)
    $rawPng = Join-Path $folder ([string]$doc.rawImage)
    $issueId = if ([string]::IsNullOrWhiteSpace($doc.issueId)) { Split-Path -Leaf $folder } else { [string]$doc.issueId }
    $ctx = $doc.worldContext

    $processedIssues++
    $anns = @($doc.annotations)
    foreach ($a in $anns) {
        $totalAnnotations++
        $tags = @($a.tags | ForEach-Object { [string]$_ })
        $note = [string]$a.note
        $sev = if ([string]::IsNullOrWhiteSpace($a.severity)) { 'MAJOR' } else { ([string]$a.severity).ToUpperInvariant() }
        $lane = Resolve-TargetLane -DeclaredLane ([string]$a.lane) -Tags $tags -Note $note
        $prio = Resolve-Priority -Severity $sev

        if (-not $laneBuckets.ContainsKey($lane)) { $laneBuckets[$lane] = @() }
        $entry = [ordered]@{
            ticketId = "USER-REDPEN-$issueId-$($a.id)"
            issueId = $issueId
            annotationId = [int]$a.id
            severity = $sev
            priority = $prio
            lane = $lane
            tags = $tags
            note = if ([string]::IsNullOrWhiteSpace($note)) { ($tags -join ', ') } else { $note }
            bbox = @($a.bbox)
            annotatedImage = $annPng
            rawImage = $rawPng
            worldContext = $ctx
        }
        $laneBuckets[$lane] += $entry

        $camStr = if ($ctx -and $ctx.cameraPos) { "($($ctx.cameraPos -join ','))" } else { '(0,0,0)' }
        $bldgStr = if ($ctx) { "#$($ctx.nearestBuildingIndex) ($($ctx.nearestBuildingUse), $($ctx.nearestBuildingDistM)m)" } else { 'n/a' }
        $newBacklogTickets += [ordered]@{
            id = $entry.ticketId
            priority = $prio
            lane = $lane
            status = 'queued'
            title = "User Red-Pen [$sev]: $($entry.note)"
            detail = "Issue $issueId #$($a.id) bbox=[$($entry.bbox -join ',')] tags=[$($tags -join ',')] cam=$camStr nearestBldg=$bldgStr img=$annPng"
        }
    }

    $triagedFiles += @{ Path = $jf; Doc = $doc }
}

$dispatchDir = Join-Path $InboxDir 'dispatches'
$dispatchBriefs = @()
if ($laneBuckets.Count -gt 0) {
    if (-not (Test-Path -LiteralPath $dispatchDir)) { New-Item -ItemType Directory -Force -Path $dispatchDir | Out-Null }
    foreach ($laneKey in ($laneBuckets.Keys | Sort-Object)) {
        $items = $laneBuckets[$laneKey]
        $briefPath = Join-Path $dispatchDir "$laneKey-brief.md"
        $lines = @(
            "# User Red-Pen Dispatch Brief — $laneKey",
            "",
            "- **Generated (UTC):** $([DateTime]::UtcNow.ToString('yyyy-MM-dd HH:mm:ssZ'))",
            "- **Ticket Count:** $($items.Count)",
            ""
        )
        foreach ($it in $items) {
            $annUrl = 'file:///' + ($it.annotatedImage -replace '\\', '/')
            $rawUrl = 'file:///' + ($it.rawImage -replace '\\', '/')
            $cam = if ($it.worldContext -and $it.worldContext.cameraPos) { $it.worldContext.cameraPos -join ', ' } else { 'n/a' }
            $plr = if ($it.worldContext -and $it.worldContext.playerPos) { $it.worldContext.playerPos -join ', ' } else { 'n/a' }
            $bldg = if ($it.worldContext) { "#$($it.worldContext.nearestBuildingIndex) ($($it.worldContext.nearestBuildingUse), $($it.worldContext.nearestBuildingDistM)m)" } else { 'n/a' }
            $lines += "## [$($it.priority) / $($it.severity)] $($it.ticketId)"
            $lines += "- **Note:** $($it.note)"
            $lines += "- **Tags:** $($it.tags -join ', ')"
            $lines += "- **BBox (0..1000):** ``[$($it.bbox -join ', ')]``"
            $lines += "- **3D Context:** Camera ``($cam)`` · Player ``($plr)`` · Nearest Building ``$bldg`` · Weather ``$($it.worldContext.weather)`` · FPS ``$($it.worldContext.fps)``"
            $lines += "- **Screenshots:** [annotated.png]($annUrl) · [raw.png]($rawUrl)"
            $lines += ""
        }
        Set-Content -LiteralPath $briefPath -Value ($lines -join "`r`n") -Encoding UTF8
        $dispatchBriefs += $briefPath
    }
}

$backlogAdded = 0
if (-not $DryRun -and $newBacklogTickets.Count -gt 0) {
    $blDir = Split-Path -Parent $BacklogPath
    if (-not (Test-Path -LiteralPath $blDir)) { New-Item -ItemType Directory -Force -Path $blDir | Out-Null }
    $existingItems = @()
    $schema = 'zombera-godot-backlog/1'
    if (Test-Path -LiteralPath $BacklogPath) {
        $blObj = Get-Content -LiteralPath $BacklogPath -Raw | ConvertFrom-Json
        if ($blObj.schema) { $schema = [string]$blObj.schema }
        if ($blObj.items) { $existingItems = @($blObj.items) }
    }
    $existingIds = @{}
    foreach ($ex in $existingItems) { if ($ex.id) { $existingIds[[string]$ex.id] = $true } }
    $merged = New-Object System.Collections.ArrayList
    foreach ($ex in $existingItems) { [void]$merged.Add($ex) }
    foreach ($nt in $newBacklogTickets) {
        if (-not $existingIds.ContainsKey($nt.id)) {
            [void]$merged.Add($nt)
            $backlogAdded++
        }
    }
    $outBacklog = [ordered]@{
        schema = $schema
        updatedUtc = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ')
        items = $merged
    }
    $tmp = "$BacklogPath.tmp"
    Set-Content -LiteralPath $tmp -Value ($outBacklog | ConvertTo-Json -Depth 8) -Encoding UTF8
    Move-Item -LiteralPath $tmp -Destination $BacklogPath -Force

    foreach ($tf in $triagedFiles) {
        $tf.Doc.status = 'triaged'
        Set-Content -LiteralPath $tf.Path -Value ($tf.Doc | ConvertTo-Json -Depth 8) -Encoding UTF8
    }
}

$routeCounts = [ordered]@{}
foreach ($k in ($laneBuckets.Keys | Sort-Object)) { $routeCounts[$k] = $laneBuckets[$k].Count }

$result = [ordered]@{
    ok = $true
    dryRun = [bool]$DryRun
    inboxDir = $InboxDir
    processedIssues = $processedIssues
    totalAnnotations = $totalAnnotations
    backlogAdded = $backlogAdded
    routes = $routeCounts
    dispatchBriefs = $dispatchBriefs
}
$result | ConvertTo-Json -Depth 4 -Compress
