# OrchChatTopicsPrompt.ps1 - prompt for the local chat-topic classifier (qwen2.5-coder:7b).
# Windows PowerShell 5.1 only. The canonical 15 seed labels are always emitted.
function New-OrchChatTopicPromptEx {
    param([string] $Title, [string] $Summary = '', [string[]] $Labels = @())

    $seed = @(
        [pscustomobject]@{ Label = 'HUD & icons'; Description = 'HUD, on-screen UI, icons, reticles, crosshairs, minimap and status bars.' }
        [pscustomobject]@{ Label = 'Inventory & storage'; Description = 'inventory, item stacks, containers, chests, storage and warehouse systems.' }
        [pscustomobject]@{ Label = 'Crafting, farming & trade'; Description = 'crafting recipes, farming, cooking, shops, merchants, money and trade.' }
        [pscustomobject]@{ Label = 'Combat & weapons'; Description = 'combat, melee and ranged weapons, shooting, damage, health and enemies.' }
        [pscustomobject]@{ Label = 'Characters, garments & UMA'; Description = 'characters, UMA avatars, body and face, clothing, garments and wardrobe.' }
        [pscustomobject]@{ Label = 'Animation & hands'; Description = 'animation, rigs, IK, hand poses and making animation work on hands.' }
        [pscustomobject]@{ Label = 'World gen, roads & terrain'; Description = 'world generation, maps, city layout, roads, terrain, biomes and street dressing.' }
        [pscustomobject]@{ Label = 'Buildings & base building'; Description = 'buildings, houses, interiors, base building, walls, construction and power systems.' }
        [pscustomobject]@{ Label = 'Vehicles & riding'; Description = 'cars, driving, vehicle handling, horses and riding.' }
        [pscustomobject]@{ Label = 'NPCs, factions & population'; Description = 'NPCs, dialogue, factions, crowds, population, jobs, pathing, mood, traits, perception and AI behaviour.' }
        [pscustomobject]@{ Label = 'Wildlife'; Description = 'wildlife, animals, livestock, creatures and hunting.' }
        [pscustomobject]@{ Label = 'VFX, sound & weather'; Description = 'VFX, particles, fire, sound effects, audio, weather, rain and storms.' }
        [pscustomobject]@{ Label = 'Saves, loading & performance'; Description = 'save files and save flush, loading screens, LODs, FPS, frame and load budgets, memory and optimization.' }
        [pscustomobject]@{ Label = 'Orchestration & tooling'; Description = 'the orchestrator, chat bridge and tooling, DeepSeek, fleet, Unity Queue, converters, asset pipelines, tests, audits and bug hunts.' }
        [pscustomobject]@{ Label = 'Other'; Description = 'the catch-all for plans, skill-system data or anything else that does not fit a feature label above.' }
    )
    $labelLines = @()
    foreach ($item in $seed) { $labelLines += ('- ' + [string]$item.Label + ': ' + [string]$item.Description) }

    $examples = @(
        [pscustomobject]@{ Title = 'HUD Icons'; Label = 'HUD & icons' }
        [pscustomobject]@{ Title = 'Inventory Storage'; Label = 'Inventory & storage' }
        [pscustomobject]@{ Title = 'Crafting System'; Label = 'Crafting, farming & trade' }
        [pscustomobject]@{ Title = 'Melee Weapons'; Label = 'Combat & weapons' }
        [pscustomobject]@{ Title = 'Garment Fitting'; Label = 'Characters, garments & UMA' }
        [pscustomobject]@{ Title = 'Hand-pose layer so every animation has working hands'; Label = 'Animation & hands' }
        [pscustomobject]@{ Title = 'Road Finish'; Label = 'World gen, roads & terrain' }
        [pscustomobject]@{ Title = 'Power system plan (plan only)'; Label = 'Buildings & base building' }
        [pscustomobject]@{ Title = 'Riding + horses'; Label = 'Vehicles & riding' }
        [pscustomobject]@{ Title = 'Stealth Perception'; Label = 'NPCs, factions & population' }
        [pscustomobject]@{ Title = 'Traffic Crowd'; Label = 'NPCs, factions & population' }
        [pscustomobject]@{ Title = 'Why does the live world have no crime witnesses?'; Label = 'NPCs, factions & population' }
        [pscustomobject]@{ Title = 'Squad Jobs'; Label = 'NPCs, factions & population' }
        [pscustomobject]@{ Title = 'NavMesh Pathing'; Label = 'NPCs, factions & population' }
        [pscustomobject]@{ Title = 'Wildlife + livestock from Animal pack deluxe'; Label = 'Wildlife' }
        [pscustomobject]@{ Title = 'Sound Effects'; Label = 'VFX, sound & weather' }
        [pscustomobject]@{ Title = 'Split the world load across frames'; Label = 'Saves, loading & performance' }
        [pscustomobject]@{ Title = 'LOD candidates for worst outdoor models'; Label = 'Saves, loading & performance' }
        [pscustomobject]@{ Title = 'Audit imported models with no LODs (read-only)'; Label = 'Saves, loading & performance' }
        [pscustomobject]@{ Title = 'Unity Queue'; Label = 'Orchestration & tooling' }
        [pscustomobject]@{ Title = 'Cg Axis Converter'; Label = 'Orchestration & tooling' }
        [pscustomobject]@{ Title = 'Bug hunt across game code (read-only)'; Label = 'Orchestration & tooling' }
        [pscustomobject]@{ Title = 'Test actions in the World Builder hub Tests tab'; Label = 'Orchestration & tooling' }
        [pscustomobject]@{ Title = 'Skills store and id registry (S0, S1)'; Label = 'Other' }
    )
    $exampleLines = @()
    foreach ($pair in $examples) { $exampleLines += ('- "' + [string]$pair.Title + '" -> ' + [string]$pair.Label) }

    $system = @(
        'You are a local classifier for a game-development chat sidebar. Read the chat title and summary facts, then assign exactly one topic.'
        ''
        'Seed labels, in canonical order:'
        ($labelLines -join "`n")
        ''
        'Real examples from this workspace (chat title -> label):'
        ($exampleLines -join "`n")
        ''
        'Disambiguation (apply before choosing):'
        '- NPCs: Stealth Perception, Traffic Crowd, Wanted Police, crime witnesses, prisoners, squads, NPC dialogue, pathing, mood/traits and perception are NPC AI, not Combat.'
        '- Saves: Split the world load across frames, loading screens, LOD candidates/audits, save flush, FPS and frame/load budgets. A bug is Saves only when it concerns save files, loading, LOD or performance; "world" alone is not world-gen.'
        '- Orchestration: Unity Queue, DeepSeek/fleet/bridge, converters such as Cg Axis Converter, prop/asset pipelines, test harnesses such as the World Builder Tests tab, audits and bug hunts.'
        '- Buildings: Power system, including plan-only chats, is Buildings & base building.'
        '- Animation: Hand-pose ... animation is Animation & hands.'
        '- Other: skill-system data or plans such as Skills store and id registry (S0, S1); the "store" there is not Inventory & storage.'
        ''
        'Rules:'
        '1. The topic MUST be copied exactly from the label list above. Do not rename, shorten, translate, reorder, or invent a label. Use Other only when no feature label fits.'
        '2. Gameplay feature words in the title decide the label; apply the Disambiguation block for overlaps. Base Building -> Buildings & base building; Hand-pose ... animation -> Animation & hands; Loading screen -> Saves, loading & performance; Fix DeepSeek bridge -> Orchestration & tooling; Stealth Perception -> NPCs, factions & population.'
        '3. A vague title still gets the closest seed label. Never leave the topic empty and never ask a question.'
        '4. related is 0-8 existing chat names in the same feature area, usually []. Use only names you are confident exist in this workspace; never invent a chat name.'
        '5. Reply with strict JSON only, exactly: {"topic":"...","related":[...]}. No markdown, no code fence, no explanation, no extra keys, and no text before or after the JSON.'
    ) -join "`n"

    $user = 'Title: ' + [string]$Title
    if (-not [string]::IsNullOrWhiteSpace($Summary)) { $user += "`nSummary facts:`n" + [string]$Summary }
    if ($user.Length -gt 2000) { $user = $user.Substring(0, 2000) }
    return [pscustomobject]@{ System = $system; User = $user; Text = ($system + "`n" + $user) }
}
