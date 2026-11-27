# OrchPlaygroundData.ps1 - Server-side Playground data payload (highlights + system catalog).
# Embeds cached highlights.json (live /media/<hash> captures) and system classification rules
# into DATA.controlCentre.playground so the Chat Playground canvas renders immediately with
# zero extra round-trips and fuses live processes, Unity slot queue, and open decisions.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Read-OrchControlJsonFile)) { . (Join-Path $PSScriptRoot 'OrchControlSeeds.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundLiveSessions)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundSessions.ps1') }

function Get-OrchPlaygroundSystemCatalog {
    return @(
        [pscustomobject][ordered]@{ id = 'orch-dev';    label = 'Orchestrator Dev (Antigravity)'; icon = 'antigravity'; keywords = 'orch-dev|orchestrator-dev|orch-hub|zomberaorchhub|antigravity-chat' },
        [pscustomobject][ordered]@{ id = 'world';       label = 'World gen, roads & terrain'; icon = 'unity';    keywords = 'wb-par|wb-opt|worldbuilder|world_gen|cityphases|p15|p17|p22|world|seed|road|terrain|biome|highway|driveway|corner|lot|city|town|village|cliff|navmesh|river|lake|pad|kerb|seam|slope|cgaxis' },
        [pscustomobject][ordered]@{ id = 'props';       label = 'Prop conversion & assets';   icon = 'blender';  keywords = 'prop-conversion|condran_game_ready|game_ready|catalog-coverage|prop|asset|lod|bush|sofa|furniture|mesh|retopo|fbx|blender|export|convert|wrecked|car|catalog|foliage|texture|material|uv' },
        [pscustomobject][ordered]@{ id = 'buildings';   label = 'Buildings & base building';  icon = 'unity';    keywords = 'house-kit|building|house|warehouse|substation|apartment|hospital|floor|roof|wall|ramp|step|door|kit|base|foundation|layout|interior' },
        [pscustomobject][ordered]@{ id = 'characters';  label = 'Characters, garments & UMA'; icon = 'blender';  keywords = 'character|garment|shirt|cloth|uma|zombie|nurse|rig|armature|wardrobe|hair|ponytail|body|face|skin' },
        [pscustomobject][ordered]@{ id = 'gameplay';    label = 'Combat, stealth & AI';       icon = 'claude';   keywords = 'combat|stealth|weapon|gun|melee|npc|faction|zombie|ai|wildlife|vehicle|inventory|craft|hud|icon|vfx|audio|weather' },
        [pscustomobject][ordered]@{ id = 'testing';     label = 'Testing, audits & perf';     icon = 'codex';    keywords = 'test|editmode|playtest|bench|audit|soak|perf|diagnostic|check|parity|regression|fps|memory' },
        [pscustomobject][ordered]@{ id = 'orch';        label = 'Orchestration & tooling';    icon = 'antigravity'; keywords = 'orch|fleet|bridge|grandplan|playground|slot|chat|sidebar|deepseek|codex|antigravity|claude|disk|transcript|usage' }
    )
}

function Get-OrchPlaygroundHighlights {
    param([string] $Root, [int] $Limit = 24)
    if ([string]::IsNullOrWhiteSpace($Root)) { return @() }
    $path = Join-Path (Join-Path $Root 'usage') 'highlights.json'
    $raw = Read-OrchControlJsonFile -Path $path -MaxBytes 524288
    if ($null -eq $raw) { return @() }
    $items = @()
    if ($null -ne $raw.PSObject.Properties['highlights']) { $items = @($raw.highlights) }
    elseif ($null -ne $raw.PSObject.Properties['items']) { $items = @($raw.items) }
    $out = @()
    foreach ($it in @($items | Select-Object -First $Limit)) {
        if ($null -eq $it) { continue }
        $imgs = @()
        if ($null -ne $it.PSObject.Properties['images']) {
            foreach ($im in @($it.images)) {
                if ($null -eq $im) { continue }
                $imgId = [string]$im.id
                if ($imgId -notmatch '^[a-f0-9]{64}$') { continue }
                $imgs += [pscustomobject][ordered]@{
                    id = $imgId
                    alt = [string]$im.alt
                    caption = [string]$im.caption
                }
            }
        }
        $out += [pscustomobject][ordered]@{
            id = [string]$it.id
            utc = [string]$it.utc
            thread = [string]$it.thread
            sentence = [string]$it.sentence
            images = @($imgs)
        }
    }
    return @($out)
}

function Get-OrchPlaygroundData {
    param([string] $Root)
    $highlights = @(Get-OrchPlaygroundHighlights -Root $Root -Limit 24)
    $sessions = @(Get-OrchPlaygroundLiveSessions -MaxSessions 8 -MaxAgeMinutes 45)
    return [ordered]@{
        systems        = @(Get-OrchPlaygroundSystemCatalog)
        highlights     = @($highlights)
        sessions       = @($sessions)
        highlightCount = $highlights.Count
        captureCount   = @($highlights | Where-Object { @($_.images).Count -gt 0 }).Count
    }
}
