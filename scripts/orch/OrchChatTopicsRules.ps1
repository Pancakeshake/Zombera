# OrchChatTopicsRules.ps1 - pure keyword rules for chat topic labels.
# Windows PowerShell 5.1 only. No file, process, model, or network access.
# The public entry point is Get-OrchChatTopicRuleLabelEx.

$script:OrchChatTopicRuleLabels = @(
    'HUD & icons', 'Inventory & storage', 'Crafting, farming & trade', 'Combat & weapons', 'Characters, garments & UMA'
    'Animation & hands', 'World gen, roads & terrain', 'Buildings & base building', 'Vehicles & riding', 'NPCs, factions & population'
    'Wildlife', 'VFX, sound & weather', 'Saves, loading & performance', 'Orchestration & tooling', 'Other'
)

# Each token is a small regex fragment matched with word boundaries, plus a weight.
# Multiword fragments and distinctive domain words carry more weight than generic ones.
$script:OrchChatTopicRuleData = @(
    @{
        Label = 'HUD & icons'
        Words = @(
            @{ P = 'hud'; W = 6 }
            @{ P = 'icon(s)?'; W = 5 }
            @{ P = 'reticle'; W = 5 }
            @{ P = 'crosshair|cross hair'; W = 5 }
            @{ P = 'mini ?map'; W = 5 }
            @{ P = 'health bar'; W = 5 }
            @{ P = 'quest marker(s)?'; W = 5 }
            @{ P = 'widget(s)?'; W = 4 }
            @{ P = 'tooltip(s)?'; W = 4 }
            @{ P = 'overlay'; W = 3 }
            @{ P = 'compass'; W = 3 }
            @{ P = 'ui'; W = 3 }
        )
    }
    @{
        Label = 'Inventory & storage'
        Words = @(
            @{ P = 'inventory'; W = 6 }
            @{ P = 'storage'; W = 6 }
            @{ P = 'backpack(s)?'; W = 5 }
            @{ P = 'container(s)?'; W = 5 }
            @{ P = 'warehouse(s)?'; W = 5 }
            @{ P = 'hotbar(s)?'; W = 5 }
            @{ P = 'chest(s)?'; W = 4 }
            @{ P = 'loot'; W = 4 }
            @{ P = 'pickup(s)?'; W = 3 }
            @{ P = 'stash'; W = 3 }
            @{ P = 'stack(s|ing)?'; W = 3 }
            @{ P = 'item(s)?'; W = 2 }
        )
    }
    @{
        Label = 'Crafting, farming & trade'
        Words = @(
            @{ P = 'craft(s|ed|ing)?'; W = 6 }
            @{ P = 'trad(e|es|ed|ing|er|ers)'; W = 6 }
            @{ P = 'recipe(s)?'; W = 5 }
            @{ P = 'farm(s|ed|ing|er|ers)?'; W = 5 }
            @{ P = 'merchant(s)?'; W = 5 }
            @{ P = 'money'; W = 5 }
            @{ P = 'cook(ing|ed|s)?'; W = 4 }
            @{ P = 'shop(s)?'; W = 4 }
            @{ P = 'economy'; W = 4 }
            @{ P = 'currency'; W = 4 }
            @{ P = 'market(s)?'; W = 4 }
            @{ P = 'barter(ing)?'; W = 4 }
            @{ P = 'crop(s)?'; W = 4 }
            @{ P = 'harvest(ing)?'; W = 4 }
        )
    }
    @{
        Label = 'Combat & weapons'
        Words = @(
            @{ P = 'combat'; W = 6 }
            @{ P = 'weapon(s)?'; W = 6 }
            @{ P = 'melee'; W = 6 }
            @{ P = 'gun(s)?'; W = 5 }
            @{ P = 'firearm(s)?'; W = 5 }
            @{ P = 'shoot(s|ing)?'; W = 5 }
            @{ P = 'knockout|knock out'; W = 5 }
            @{ P = 'bleed(s|ing|out)?'; W = 5 }
            @{ P = 'sword(s)?'; W = 4 }
            @{ P = 'ammo|ammunition'; W = 4 }
            @{ P = 'damage(d|s|ing)?'; W = 4 }
            @{ P = 'attack(s|ed|ing)?'; W = 4 }
            @{ P = 'wound(s|ed|ing)?'; W = 4 }
            @{ P = 'armor|armour'; W = 4 }
            @{ P = 'bow(s)?'; W = 3 }
            @{ P = 'arrow(s)?'; W = 3 }
            @{ P = 'reload(ing)?'; W = 3 }
            @{ P = 'enemy|enemies'; W = 3 }
            @{ P = 'health'; W = 3 }
            @{ P = 'injur(y|ies|ed)'; W = 3 }
        )
    }
    @{
        Label = 'Characters, garments & UMA'
        Words = @(
            @{ P = 'uma'; W = 6 }
            @{ P = 'character(s)?'; W = 6 }
            @{ P = 'garment(s)?'; W = 6 }
            @{ P = 'cloth(ing|es)?'; W = 5 }
            @{ P = 'wardrobe'; W = 5 }
            @{ P = 'outfit(s)?'; W = 4 }
            @{ P = 'avatar(s)?'; W = 4 }
            @{ P = 'hair'; W = 4 }
            @{ P = 'blendshape(s)?'; W = 4 }
            @{ P = 'zombie(s)?'; W = 4 }
            @{ P = 'portrait(s)?'; W = 3 }
            @{ P = 'skin(ned)?'; W = 3 }
            @{ P = 'gender'; W = 3 }
            @{ P = 'anatomy'; W = 3 }
            @{ P = 'morph(s|ing)?'; W = 2 }
            @{ P = 'body|bodies'; W = 2 }
            @{ P = 'face(s)?'; W = 2 }
        )
    }
    @{
        Label = 'Animation & hands'
        Words = @(
            @{ P = 'hand pose'; W = 7 }
            @{ P = 'animat(e|ed|es|ing|ion|ions|or|ors)?'; W = 6 }
            @{ P = 'hand(s)?'; W = 5 }
            @{ P = 'blend tree'; W = 5 }
            @{ P = 'root motion'; W = 5 }
            @{ P = 'retarget(ing|ed|s)?'; W = 5 }
            @{ P = 'pose(s|d)?'; W = 4 }
            @{ P = 'rig(s|ged|ging)?'; W = 4 }
            @{ P = 'finger(s)?'; W = 4 }
            @{ P = 'mocap'; W = 4 }
            @{ P = 'keyframe(s)?'; W = 4 }
            @{ P = 'wrist(s)?'; W = 3 }
            @{ P = 'skeleton'; W = 3 }
            @{ P = 'grip'; W = 3 }
        )
    }
    @{
        Label = 'World gen, roads & terrain'
        Words = @(
            @{ P = 'world ?gen|worldgen'; W = 6 }
            @{ P = 'terrain'; W = 6 }
            @{ P = 'road(s)?'; W = 6 }
            @{ P = 'road network'; W = 7 }
            @{ P = 'landscape|landscaping'; W = 6 }
            @{ P = 'world lab'; W = 6 }
            @{ P = 'world map'; W = 7 }
            @{ P = 'street(s)?'; W = 5 }
            @{ P = 'city|cities'; W = 5 }
            @{ P = 'biome(s)?'; W = 5 }
            @{ P = 'height ?map(s)?'; W = 5 }
            @{ P = 'map(s|ping)?'; W = 4 }
            @{ P = 'chunk(s)?'; W = 4 }
            @{ P = 'layout(s)?'; W = 4 }
            @{ P = 'district(s)?'; W = 4 }
            @{ P = 'urban'; W = 4 }
            @{ P = 'splat ?map'; W = 4 }
            @{ P = 'zone(s|d|ing)?'; W = 3 }
        )
    }
    @{
        Label = 'Buildings & base building'
        Words = @(
            @{ P = 'base build(ing)?'; W = 7 }
            @{ P = 'building generator'; W = 7 }
            @{ P = 'build(s|ing)?'; W = 6 }
            @{ P = 'power system'; W = 6 }
            @{ P = 'house(s)?'; W = 5 }
            @{ P = 'interior(s)?'; W = 5 }
            @{ P = 'foundation(s)?'; W = 5 }
            @{ P = 'construction'; W = 5 }
            @{ P = 'power grid'; W = 5 }
            @{ P = 'wall(s)?'; W = 4 }
            @{ P = 'roof(s)?'; W = 4 }
            @{ P = 'electricity'; W = 4 }
            @{ P = 'modular'; W = 4 }
            @{ P = 'floor(s)?'; W = 3 }
            @{ P = 'door(s)?'; W = 3 }
            @{ P = 'blueprint(s)?'; W = 3 }
            @{ P = 'furniture'; W = 3 }
            @{ P = 'room(s)?'; W = 3 }
        )
    }
    @{
        Label = 'Vehicles & riding'
        Words = @(
            @{ P = 'vehicle(s)?'; W = 6 }
            @{ P = 'horse(s)?'; W = 6 }
            @{ P = 'rid(e|es|ing|er|ers)'; W = 6 }
            @{ P = 'car(s)?'; W = 5 }
            @{ P = 'driv(e|es|ed|ing|er|ers)'; W = 5 }
            @{ P = 'bike(s)?|bicycle(s)?|motorcycle(s)?'; W = 5 }
            @{ P = 'truck(s)?'; W = 4 }
            @{ P = 'saddle(s)?'; W = 4 }
            @{ P = 'cart(s)?'; W = 3 }
            @{ P = 'wheel(s)?'; W = 3 }
            @{ P = 'trailer(s)?'; W = 3 }
            @{ P = 'boat(s)?'; W = 3 }
            @{ P = 'sail(ing|ed)?'; W = 3 }
            @{ P = 'mount(s|ed|ing)?'; W = 2 }
        )
    }
    @{
        Label = 'NPCs, factions & population'
        Words = @(
            @{ P = 'npc(s)?'; W = 6 }
            @{ P = 'faction(s)?'; W = 6 }
            @{ P = 'population'; W = 6 }
            @{ P = 'police'; W = 6 }
            @{ P = 'prison(s)?'; W = 6 }
            @{ P = 'prisoner(s)?'; W = 6 }
            @{ P = 'navmesh'; W = 6 }
            @{ P = 'stealth'; W = 6 }
            @{ P = 'villager(s)?'; W = 5 }
            @{ P = 'civilian(s)?'; W = 5 }
            @{ P = 'traffic'; W = 5 }
            @{ P = 'crowd(s|ed|ing)?'; W = 5 }
            @{ P = 'wanted'; W = 5 }
            @{ P = 'crime(s)?'; W = 5 }
            @{ P = 'witness(es)?'; W = 5 }
            @{ P = 'bandit(s)?'; W = 5 }
            @{ P = 'raider(s)?'; W = 5 }
            @{ P = 'squad(s)?'; W = 5 }
            @{ P = 'perception'; W = 5 }
            @{ P = 'pathing|pathfind(ing)?'; W = 5 }
            @{ P = 'rimworld'; W = 5 }
            @{ P = 'pedestrian(s)?'; W = 4 }
            @{ P = 'citizen(s)?'; W = 4 }
            @{ P = 'warden(ing)?'; W = 4 }
            @{ P = 'guard(s)?'; W = 4 }
            @{ P = 'survivor(s)?'; W = 4 }
            @{ P = 'mood'; W = 4 }
            @{ P = 'trait(s)?'; W = 4 }
            @{ P = 'tired(ness)?'; W = 4 }
            @{ P = 'dialogue|dialog'; W = 4 }
            @{ P = 'detection'; W = 4 }
            @{ P = 'mental'; W = 3 }
            @{ P = 'awareness'; W = 3 }
            @{ P = 'job(s)?'; W = 2 }
            @{ P = 'spawn(s|ed|ing|er|ers)?'; W = 2 }
        )
    }
    @{
        Label = 'Wildlife'
        Words = @(
            @{ P = 'wildlife'; W = 7 }
            @{ P = 'animal(s)?'; W = 6 }
            @{ P = 'creature(s)?'; W = 6 }
            @{ P = 'livestock'; W = 6 }
            @{ P = 'fauna'; W = 5 }
            @{ P = 'predator(s)?'; W = 5 }
            @{ P = 'beast(s)?'; W = 4 }
            @{ P = 'prey'; W = 4 }
            @{ P = 'herd(s)?'; W = 4 }
            @{ P = 'flock(s)?'; W = 4 }
            @{ P = 'hunt(s|ed|ing|er|ers)?'; W = 4 }
            @{ P = 'fish(es|ing)?'; W = 3 }
            @{ P = 'bird(s)?'; W = 3 }
            @{ P = 'tam(e|ed|es|ing)'; W = 3 }
            @{ P = 'pet(s)?'; W = 3 }
        )
    }
    @{
        Label = 'VFX, sound & weather'
        Words = @(
            @{ P = 'vfx'; W = 8 }
            @{ P = 'visual effect(s)?'; W = 6 }
            @{ P = 'sound(s)?'; W = 6 }
            @{ P = 'audio'; W = 6 }
            @{ P = 'sfx'; W = 6 }
            @{ P = 'weather'; W = 6 }
            @{ P = 'particle(s)?'; W = 5 }
            @{ P = 'day ?night'; W = 5 }
            @{ P = 'shader(s)?'; W = 4 }
            @{ P = 'music'; W = 4 }
            @{ P = 'rain(y)?'; W = 4 }
            @{ P = 'storm(s|y)?'; W = 4 }
            @{ P = 'snow(y)?'; W = 4 }
            @{ P = 'fog(gy)?'; W = 4 }
            @{ P = 'lightning'; W = 4 }
            @{ P = 'smoke'; W = 4 }
            @{ P = 'footstep(s)?'; W = 4 }
            @{ P = 'ambien(ce|t)'; W = 4 }
            @{ P = 'effect(s)?'; W = 3 }
            @{ P = 'wind(y)?'; W = 3 }
            @{ P = 'fire'; W = 3 }
            @{ P = 'explosion(s)?'; W = 3 }
        )
    }
    @{
        Label = 'Saves, loading & performance'
        Words = @(
            @{ P = 'save(s|d|ing)?'; W = 6 }
            @{ P = 'loading screen'; W = 7 }
            @{ P = 'performance'; W = 6 }
            @{ P = 'fps'; W = 6 }
            @{ P = 'lod(s)?'; W = 6 }
            @{ P = 'load(s|ed|ing)?'; W = 5 }
            @{ P = 'optimi(z|s)(e|ed|es|ing|ation)'; W = 5 }
            @{ P = 'stutter(ing)?'; W = 5 }
            @{ P = 'hitch(es|ing)?'; W = 5 }
            @{ P = 'lag(gy|ging)?'; W = 4 }
            @{ P = 'memory'; W = 4 }
            @{ P = 'frame(s)?'; W = 4 }
            @{ P = 'flush(ed|es|ing)?'; W = 4 }
            @{ P = 'pop ?in'; W = 4 }
            @{ P = 'garbage collection|gc'; W = 3 }
            @{ P = 'import(s|ed|ing)?'; W = 3 }
            @{ P = 'model(s)?'; W = 2 }
        )
    }
    @{
        Label = 'Orchestration & tooling'
        Words = @(
            @{ P = 'orch'; W = 7 }
            @{ P = 'orchestrat(e|es|ed|ing|ion|ions|or|ors)'; W = 7 }
            @{ P = 'deepseek'; W = 7 }
            @{ P = 'bridge(s)?'; W = 6 }
            @{ P = 'convert(er|ers|ing|ed|s)?|conversion(s)?'; W = 6 }
            @{ P = 'cg ?axis'; W = 6 }
            @{ P = 'tests tab'; W = 6 }
            @{ P = 'offline tests'; W = 6 }
            @{ P = 'sidebar(s)?'; W = 5 }
            @{ P = 'queue(s|d|ing)?'; W = 5 }
            @{ P = 'unity'; W = 5 }
            @{ P = 'test(s|ed|ing)?'; W = 5 }
            @{ P = 'debug(ging|ged|s)?'; W = 5 }
            @{ P = 'dispatch(es|ed|ing)?'; W = 5 }
            @{ P = 'world builder'; W = 5 }
            @{ P = 'fleet(s)?'; W = 5 }
            @{ P = 'chat(s)?'; W = 4 }
            @{ P = 'tool(s|ing)?'; W = 4 }
            @{ P = 'workspace(s)?'; W = 4 }
            @{ P = 'pipeline(s)?'; W = 4 }
            @{ P = 'bug(s)?'; W = 4 }
            @{ P = 'game logic'; W = 4 }
            @{ P = 'prompt(s|ing)?'; W = 4 }
            @{ P = 'hang(s|ing)?'; W = 4 }
            @{ P = 'automat(e|es|ed|ing|ion)'; W = 4 }
            @{ P = 'read only'; W = 3 }
            @{ P = 'hub(s)?'; W = 3 }
            @{ P = 'exit(s|ed|ing)?'; W = 3 }
            @{ P = 'cli'; W = 3 }
            @{ P = 'script(s|ing|ed)?'; W = 3 }
            @{ P = 'agent(s)?'; W = 3 }
            @{ P = 'api'; W = 2 }
        )
    }
    @{
        Label = 'Other'
        Words = @()
    }
)

$script:OrchChatTopicRuleIndex = @{}
foreach ($rule in $script:OrchChatTopicRuleData) {
    $script:OrchChatTopicRuleIndex[([string]$rule.Label).ToLowerInvariant()] = $rule
}

function ConvertTo-OrchChatTopicRuleText {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $out = ([string]$Text).ToLowerInvariant()
    $out = [regex]::Replace($out, '[_-]', ' ')
    $out = [regex]::Replace($out, '[^\w\s&]', ' ')
    $out = [regex]::Replace($out, '\s+', ' ')
    return $out.Trim()
}

function Get-OrchChatTopicRuleLabelEx {
    param([string] $Title, [string] $Summary = '', [string[]] $Labels = @())
    $requested = @()
    foreach ($label in @($Labels)) {
        if ($null -eq $label) { continue }
        $text = ([string]$label).Trim()
        if ([string]::IsNullOrWhiteSpace($text)) { continue }
        if ($requested -notcontains $text) { $requested += $text }
    }
    if ($requested.Count -eq 0) { $requested = @($script:OrchChatTopicRuleLabels) }
    $allowed = @{}
    foreach ($label in $requested) { $allowed[$label.ToLowerInvariant()] = $label }

    $titleText = ConvertTo-OrchChatTopicRuleText $Title
    $summaryText = ConvertTo-OrchChatTopicRuleText $Summary
    $bestScore = 0
    $bestLabel = ''
    foreach ($rule in $script:OrchChatTopicRuleData) {
        $key = ([string]$rule.Label).ToLowerInvariant()
        if (-not $allowed.ContainsKey($key)) { continue }
        $score = 0
        foreach ($word in @($rule.Words)) {
            $pattern = '(?<![a-z0-9])' + [string]$word.P + '(?![a-z0-9])'
            $count = 0
            if ($titleText.Length -gt 0) { $count = [regex]::Matches($titleText, $pattern).Count }
            if ($count -gt 3) { $count = 3 }
            $score += $count * ([int]$word.W * 3)
            if ($summaryText.Length -gt 0) {
                $scount = [regex]::Matches($summaryText, $pattern).Count
                if ($scount -gt 3) { $scount = 3 }
                $score += $scount * [int]$word.W
            }
        }
        if ($score -gt $bestScore) { $bestScore = $score; $bestLabel = [string]$allowed[$key] }
    }
    if ($bestScore -le 0 -or [string]::IsNullOrWhiteSpace($bestLabel)) {
        if ($allowed.ContainsKey('other')) { return [string]$allowed['other'] }
        return 'Other'
    }
    return $bestLabel
}
