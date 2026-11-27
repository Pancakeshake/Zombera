namespace ZomberaOrchHub.Services;

/// <summary>
/// Static system dependency graph, weighted task phrase rules, stop words,
/// and cycle-specific verified core file maps across all 9 Game Systems &amp; 17 Dev Cycles.
/// </summary>
public sealed partial class PromptContextService
{
    private sealed record SystemGraphMeta(
        string[] CoreFiles,
        string[] PreferredRoots,
        string[] DependsOn,
        string[] DependedOnBy,
        PromptConflictDto[] StaticConflicts,
        string DefaultTargetId,
        string TargetReason);

    private static readonly (string SystemId, string CycleId, int Weight, string Pattern)[] PhraseRules =
    [
        // Orchestrator & Tooling
        ("orch-dev", "orch-hub-dev", 104, @"\borch\s*lab\b|\borch\s*hub\b|\borch[a-z]+\.ps1\b|\busage/index\.html\b|\bgrand\s*orchestrator\b|\bworkflow\s*playground\b|\bprompt\s*(builder|button|modal)\b|\bdev(elopment)?\s*cycles?\b|\btop\s*bar\b|\bleft\s*(rail|sidebar)\b|\bsidebar\b|\bcontrol\s*cent(re|er)\b|\borch-dev\b|\bplayground\b|\bzomberaorchhub\b|\b(dark|light)\s*mode\b|\btheme\s*toggle\b|\bannotator\b|\bbug\s*button\b|\busage\s*(page|tab)\b|\bhub\s*ui\b|\blink\s*pc\b|\bpc\s*2\b|\bdeepseek\s*bridge\b|\bremoteagent"),

        // Game Sim & Playtest QA (dedicated system!)
        ("gamesim", "game-sim-parity", 100, @"\bgame[-\s]*sim\b|\bgame-identical\b|\bsimcore\b|\bparity\s*gates?\b|\bfly-around\b|\b3d\s*(webgl|sim)\b|\bwebgl\b|\bpedestrians?\b|\bworldsim\b|\bmulti-lod\b|\bzrm1\b"),
        ("gamesim", "unity-playtest-qa", 96, @"\bplaytest\b|\bplayerspawner\b|\bworld\.unity\s*boot\b|\bboot\s*loads\b|\bpink\b.*\b(unity|material|shader)\b|\b(unity|material|shader)\b.*\bpink\b|\beverything\s+is\s+pink\b|\burp\s*(shader|material)\b|\bfail(s|ed)?\s+to\s+spawn\s+player\b"),

        // World Gen, Roads & Terrain (Offline World Lab parent includes Road QA + traffic probe!)
        ("world", "unity-world-build", 96, @"\bfull[-\s]*world\s*build\b|\bworld_gen\b|\bworldpipelinefullrun\b|\bvalidateandpublish\b|\bbuild\s*(the\s*)?(whole\s*)?world\s*in\s*unity\b|\bcitypipeline\b|\bworld\s*builder\s*(editor|stage|pipeline)\b"),
        ("world", "offline-world-lab", 94, @"\bwb-par\b|\bwb-opt\b|\boffline\s*world\b|\bworld\s*builder\b|\bcityphases\b|\bscene\.json\b|\bterrain\.bin\b|\broadmeshbuilder\w*\b|\broadjunction\w*\b|\broad[-\s]*(audit|probe|qa|regression|mesh|faults?|junctions?|geometry|seam|slope|network|spline)\b|\bdrivability\b|\btraffic\s*(probe|jam|deadlock|cars?)\b|\bfloating\s*roads?\b|\bburied\s*roads?\b|\bsteep\s*grades?\b|\bintersections?\b.*\bstuck\b|\bcars?\b.*\bstuck\b|\bterrain\b|\bheightmap\b|\bhighway\b|\briver\b|\bcoast(al|line)?\b|\bcliff\s*gaps?\b|\bhouse-on-road\b|\bnavmesh\b|\bkerb\b|\bcurb\b|\bsidewalks?\b"),

        // UI, HUD, Audio & Atmosphere
        ("ui-audio", "ui-hud-creator", 98, @"\bcharacter\s*creator\b|\bworldhud(controller)?\b|\bbuild\s*menu\b|\bpause\s*menu\b|\bsettings\s*(menu|ui|panel|slider|screen)\b|\bmenu\s*settings\b|\bresolution\s*changes?\b|\bdialogue\s*(window|ui|box|panel)\b|\bnpc\s*dialogue\b|\bhotbar\b|\bmain\s*menu\b|\bminimap\b|\bhud\b|\b08_ui\b|\bhair\s*color\s*slider\b|\bconfirm\s*button\b|\binventory\s*ui\b"),
        ("ui-audio", "audio-atmosphere", 98, @"\baudio\w*\b|\bsfx\w*\b|\bfmod\b|\bgunshot\b|\bgroan\b|\bsound\s*effects?\b|\benviro\w*\b|\bweather\b|\brain\s*particles?\b|\batmosphere\b|\bskybox\b"),

        // Survival, Base Building & Save
        ("survival", "base-building", 96, @"\bbase\s*build(ing)?\b|\bbasemanager\b|\belectricity\b|\bpower\s*grid\b|\bgenerator\b.*\b(power|turret|electric)|\bturrets?\b|\bbarricades?\b|\bfortif\w*\b|\b07_building\b|\bplacing\s*walls?\b"),
        ("survival", "inventory-crafting-save", 96, @"\binventory\w*\b|\bbackpack\b|\bcraft(ing|able)?\b|\bbandages?\b|\bloot(ing|able|manager)?\b|\bcontainer\s*loot\b|\bfarming\b|\bcrops?\b|\bsave\s*system\b|\bsavemanager\b|\bsave\s*and\s*load\b|\bsaving\s*and\s*loading\b|\breloading\s*a\s*saved\b|\bsaveprovider\b|\b06_inventory\b|\b09_savesystem\b"),

        // RTS Squads, Zombies & Combat
        ("combat", "rts-combat-ai", 96, @"\brts\b|\bsquad\w*\b|\bcommandmanager\b|\bzombiecontroller\b|\bnavmeshagent\b|\battack-move\b|\bhordes?\b|\bfactions?\b|\bdiplomacy\b|\braiders?\b|\ballied\s*survivors?\b|\bstealth\b|\bcombat\s*(encounter|ai|resolver)\b|\bzombies?\b.*\b(clip|attack|spawn|stuck|ai|detect)\b"),
        ("combat", "anim-weapons", 96, @"\bual\b|\bclip\s*baker\b|\bexportweaponstoinbox\b|\bweapon\w*\s*(export|fbx|inbox)\b|\b(katana|sword\s*swing|baseball\s*bat|fire\s*axe)\b|\bmelee\s*(combo|anim|swing)\b|\banim(ation|s)?\b.*\buma\b|\buma_baked\b|\bzombie_baked\b"),

        // Modular Building Generator (Unity Main Tool)
        ("buildings", "house-generator", 95, @"\bmodular\s*(building|house)\s*(generator|tool)?\b|\b(modular|suburban)\s*houses?\b|\bhouse\s*(generator|prefabs?|layout|interiors?|chunks?)\b|\bbuilding\s*(generator|viewer|layout|interiors?|cutaway)\b|\broof\s*correction\b|\b(fire\s*station|gun\s*store|hardware\s*store|gas\s*station|hospital|clinic|church)\s*(program|building|roof|interior|layout)\b|\b(multi|two|2)[-\s]*(floor|story|storey)\b|\bsecond\s*floor\b|\bstairs?\b|\bdoorways?\b|\binterior\s*cutaway\b|\bhouse-kit\b"),

        // Characters, Garments & UMA (Unity UMA & Item Pipeline vs Fitting Blender + Quad Remesher vs Retopo)
        ("characters", "uma-item-pipeline", 98, @"\bitem\s*pipeline\b|\bitempipeline(window|batch|discovery)?\b|\bitemscatalog(buildtool)?\b|\bumacontent\b|\bumaexport\b|\bumacivilianbaker\b|\bclothingprefab(andwrapper)?\b|\buma\s*(clothing\s*wrapper|wardrobe\s*recipe|item\s*pipeline|outfit\s*pool)\b|\bplayeroutfitpool\b|\bbakedbodyoutfit\b"),
        ("characters", "garment-fit", 94, @"\bquad\s*remesher\b|\bfitting\s*blenders?\b|\bgarment(s)?\b|\bshirt\s*shell\b|\bcomplete-asset\b|\bclothes-fit\b|\bwardrobe\b|\boutfit\b|\b(hoodie|t-?shirt|shirt|jacket|pants|jeans|shorts|dress|skirt|coat|vest|sleeves?|trousers?|sweater|clothes|clothing)\b"),
        ("characters", "character-retopo", 94, @"\bretopo\b|\bnurse\b|\bzombie\s*(rig|mesh|arms?|bones?)\b|\bauto-?rig(g?ing|ged)?\b|\buma_(male|female)\b|\barmature\b|\bexport_uma\b|\bblack\s*(atlas|seams?)\b|\bhumanoid\s*rig\b"),

        // Props, Kits & Vehicles
        ("props", "prop-bakery", 92, @"\bprop\s*(bak(e|ery)|conversion|catalog|lod|budget)\b|\bbaked\s+\w+\s+props?\b|\brun_convert\b|\bcgaxis\b|\barch-viz\b|\b1000[-\s]*tri\b|\blod\s*budget\b|\b(sofa|couch|fridge|dining\s*table|chair|furniture|streetlamp)\b"),
        ("props", "blender-kits", 90, @"\bblender\s*kits?\b|\bfence[-\s]*kit\b|\bwall[-\s]*rail\b|\barch[-\s]*kit\b|\briprap\b|\bterrain_tile_kit\b"),
        ("props", "vehicle-pipeline", 98, @"\bvehicle(s)?\b|\b\w*car\w*_lod\d\b|\bpolicecar\w*\b|\bstylized.*vehicle\b|\bmilitary.*(vehicle|truck)\b|\btrafficcarvisual\b|\brun_car_pipeline\b|\bcar\s*(pack|wheels?|pipeline)\b|\b(police\s*car|truck|sedan|suv|ambulance|pickup|motorbike|harley)\b|\bwheel\s*(align|pivot|sink)\w*\b")
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "from", "that", "this", "want", "debug", "help", "need", "please",
        "look", "issue", "problem", "broken", "working", "work", "make", "change", "update", "check",
        "into", "onto", "just", "fix", "add", "lab", "test", "page", "view", "screen", "button", "modal",
        "system", "cycle", "prompt", "context", "code", "file", "files", "our", "can", "you", "new",
        "round", "second", "first", "third", "story", "floor", "mode", "dark", "light", "bake", "table",
        "arms", "sticking", "poking", "near", "around", "blocked", "missing", "wrong", "switch", "does",
        "header", "through", "under", "after", "convert", "import", "getting", "stuck", "inside", "pieces",
        "drops", "below", "when", "right", "over", "above", "behind", "between", "stop", "stops", "cannot"
    };

    private static string[] GetCycleCoreFiles(string sysId, string? cycleId) => (cycleId ?? "").ToLowerInvariant() switch
    {
        "offline-world-lab" => [
            "docs/world-builder-pipeline.md",
            "Assets/01_Game/02_World/CityPipeline/Roads/Scripts/RoadMeshBuilder.Geometry.cs",
            "Assets/01_Game/02_World/CityPipeline/Roads/Scripts/RoadJunctionGeometry.cs",
            "tools/orch-hub/src/ZomberaOrchHub.WorldSim/RoadAuditEngine.cs",
            "scripts/orch/Test-RoadRegressionPack.ps1"
        ],
        "unity-world-build" => [
            "docs/world-builder-pipeline.md",
            "Assets/Editor/CityPipeline/WorldPipelineFullRun.cs",
            "scripts/Run-UnityJob.ps1",
            "scripts/orch/recipes/asset-evals/world.cs",
            "Assets/00_Scenes/00_Game/World.unity"
        ],
        "game-sim-parity" => [
            "tools/offline-world/simhost/SimCore.csproj",
            "tools/orch-hub/src/ZomberaOrchHub.WorldSim/GameSimWorldHost.cs",
            "tools/orch-hub/src/ZomberaOrchHub.WorldSim/WorldSimEngine.cs",
            "tools/orch-hub/tests/ZomberaOrchHub.Tests/GameSimTests.cs"
        ],
        "unity-playtest-qa" => [
            "docs/unity-cli-setup.md",
            "Assets/01_Game/02_World/Bootstrap/PlayerSpawner.cs",
            "Assets/01_Game/02_World/Streaming/WorldManager.cs",
            "scripts/Run-UnityJob.ps1"
        ],
        "prop-bakery" => [
            "docs/agents/pipelines.md",
            "scripts/orch/recipes/assets.json",
            "scripts/blender/props/run_convert.py",
            "scripts/blender/props/prop_bake.py"
        ],
        "blender-kits" => [
            "docs/agents/pipelines.md",
            "scripts/blender/build_fence_kit.py",
            "scripts/blender/build_wall_rail_kit.py",
            "scripts/blender/riprap_kit.py"
        ],
        "vehicle-pipeline" => [
            "docs/agents/pipelines.md",
            "scripts/blender/run_car_pipeline.ps1",
            "scripts/blender/export_stylized_vehicles_glbs.py",
            "Assets/01_Game/02_World/Traffic/TrafficCarVisual.cs"
        ],
        "house-generator" => [
            "docs/agents/pipelines.md",
            "Assets/Editor/ModularSingleLevelHouseGeneratorTool.cs",
            "Assets/Editor/HouseRoofCorrection/Correct.cs",
            "scripts/orch/recipes/asset-evals/house.cs",
            "tools/orch-hub/src/ZomberaOrchHub.WorldSim/IndoorLayoutLibrary.cs",
            "tools/orch-hub/src/ZomberaOrchHub.Core/Services/BuildingLibraryService.cs"
        ],
        "uma-item-pipeline" => [
            "docs/agents/garment-export-findings.md",
            "Assets/Editor/UmaContent/ItemPipelineWindow.cs",
            "Assets/Editor/UmaContent/ItemPipelineBatch.cs",
            "Assets/Editor/ItemsCatalogBuildTool.cs",
            "Assets/Editor/UmaExport/UmaCivilianBaker.Assets.cs",
            "Assets/Editor/UmaZombies/PlayerOutfitPoolBuilder.cs"
        ],
        "garment-fit" => [
            "docs/agents/garment-export-findings.md",
            "scripts/complete-asset/pipeline.py",
            "scripts/complete-asset/garment_records.json",
            "scripts/blender/ExportShirtShellToBody.py"
        ],
        "character-retopo" => [
            "docs/zombie-retopo-pipeline.md",
            "docs/agents/retopo-findings.md",
            "scripts/blender/run_retopo_pipeline.ps1",
            "scripts/blender/export_uma_animated_glbs.py",
            "AgentScripts/CheckHumanoidRetopo.cs"
        ],
        "rts-combat-ai" => [
            "docs/zombie-hordes-design.md",
            "Assets/01_Game/01_Core/RTS/CommandManager.cs",
            "Assets/01_Game/03_Characters/Squad/SquadAutoEngage.cs",
            "Assets/01_Game/01_Core/Factions/FactionDefinitionRegistry.cs",
            "Assets/01_Game/05_Combat/Core/CombatResolver.cs"
        ],
        "anim-weapons" => [
            "docs/agents/animation-sources.md",
            "Assets/Editor/Animation/UalToUmaClipBaker.cs",
            "scripts/blender/ExportWeaponsToInbox.py",
            "artifacts/master-studio/bake-report.txt",
            "artifacts/uma-export/weapon-export.json"
        ],
        "base-building" => [
            "docs/build-system.md",
            "Assets/01_Game/07_Building/Management/BaseManager.cs",
            "Assets/01_Game/07_Building/Management/BuildingSaveRegistry.cs",
            "Assets/01_Game/07_Building/Placement/BuildPiece.cs"
        ],
        "inventory-crafting-save" => [
            "Assets/01_Game/06_Inventory/Management/InventoryManager.cs",
            "Assets/01_Game/06_Inventory/Management/LootManager.cs",
            "Assets/01_Game/02_World/SaveIntegration/SaveManager.cs",
            "Assets/01_Game/09_SaveSystem/Core/ISaveProvider.cs",
            "Assets/01_Game/02_World/Farming/CropPlotVisual.cs"
        ],
        "ui-hud-creator" => [
            "docs/Specs/character_creator_main_menu_restyle_plan.md",
            "Assets/01_Game/02_World/UI/HUD/WorldHUDController.cs",
            "docs/Specs/character_creation_phase0_audit.md"
        ],
        "audio-atmosphere" => [
            "Assets/01_Game/00_Framework/Audio/SfxBus.cs",
            "Assets/01_Game/00_Framework/Audio/SfxAmbientController.cs",
            "Assets/01_Game/02_World/Atmosphere/EnviroRainFixUtility.cs",
            "Assets/01_Game/02_World/Atmosphere/EnviroAudioSuppressionPolicy.cs"
        ],
        _ => GetSystemMeta(sysId).CoreFiles
    };

    private static SystemGraphMeta GetSystemMeta(string sysId) => sysId switch
    {
        "world" => new(
            CoreFiles: ["docs/world-builder-pipeline.md", "Assets/Editor/CityPipeline/WorldPipelineFullRun.cs", "Assets/01_Game/02_World/CityPipeline/Roads/Scripts/RoadMeshBuilder.Geometry.cs"],
            PreferredRoots: ["docs/", "Assets/Editor/CityPipeline/", "Assets/01_Game/02_World/CityPipeline/", "Assets/01_Game/02_World/Terrain/", "Assets/01_Game/02_World/RoadSource/", "scripts/orch/game-sim/", "tools/orch-hub/src/ZomberaOrchHub.WorldSim/"],
            DependsOn: ["Terrain & Biome Heightmaps", "Modular City Houses (StreamedCityCatalog)", "Blender Procedural Kits"],
            DependedOnBy: ["Streaming NavMesh Tiles", "Game Sim (scene.json + terrain.bin)", "Unity Full-World Build"],
            StaticConflicts:
            [
                new("lock", "warn", "Offline World Lab (wb-par)", "Prove road/world fixes in A:\\ZomberaTemp\\wb-par first; direct Assets/ edits get overwritten."),
                new("lock", "warn", "Unity Editor Slot", "Full-world builds need an exclusive Unity slot; never edit Assets/ while a build runs.")
            ],
            DefaultTargetId: "thread:grandplan",
            TargetReason: "World Builder lab & Unity world pipeline run under Claude / grandplan"),

        "gamesim" => new(
            CoreFiles: ["tools/offline-world/simhost/SimCore.csproj", "tools/orch-hub/src/ZomberaOrchHub.WorldSim/GameSimWorldHost.cs", "Assets/01_Game/02_World/Bootstrap/PlayerSpawner.cs"],
            PreferredRoots: ["tools/orch-hub/src/ZomberaOrchHub.WorldSim/", "tools/orch-hub/src/ZomberaOrchHub.UnityCore/", "scripts/orch/game-sim/", "Assets/01_Game/02_World/Bootstrap/", "Assets/01_Game/02_World/Streaming/"],
            DependsOn: ["World Builder (scene.json + terrain.bin)", "Shared SimCore (netstandard2.1 / C# 9, G1-G6)", "Vehicle & UMA GLB Banks"],
            DependedOnBy: ["Unity PlayMode Runtime", "Orch Hub Game Sim Tab", "Road QA Regression Pack"],
            StaticConflicts:
            [
                new("lock", "warn", "SimCore Compiler Wall (G1-G3)", "Assets/01_Game/00_Framework/Sim/ must stay pure C# 9 / netstandard2.1 with zero UnityEngine refs."),
                new("lock", "warn", "Assets/ Recompile", "Never edit Assets/ while a live Unity World Build runs.")
            ],
            DefaultTargetId: "antigravity:game-sim",
            TargetReason: "Game Sim, SimCore parity & playtest verification are owned by Antigravity · Game Sim"),

        "props" => new(
            CoreFiles: ["docs/agents/pipelines.md", "scripts/orch/recipes/assets.json", "scripts/blender/props/run_convert.py"],
            PreferredRoots: ["scripts/blender/", "docs/agents/", "tools/orch-hub/src/ZomberaOrchHub.Core/Services/Prop"],
            DependsOn: ["D:\\Condran_Game_Assets\\Models (read-only)", "A:\\Condran_Game_Assets\\_organise\\unity-source-map.tsv"],
            DependedOnBy: ["World Builder Streetscape", "Prop Catalog UI", "Game Sim Dressing & Vehicles"],
            StaticConflicts:
            [
                new("lock", "warn", "Blender 5.1 Lock", "1 Blender process max (--workers 1); conflicts with Garment Fit & Character Retopo."),
                new("hold", "warn", "Source Root Read-Only", "Never write to D:\\Condran_Game_Assets; never --publish without prop chat agreement.")
            ],
            DefaultTargetId: "thread:grandplan",
            TargetReason: "Prop bakery, Blender kits & vehicles run under Claude / Blender workers"),

        "buildings" => new(
            CoreFiles: ["docs/agents/pipelines.md", "Assets/Editor/ModularSingleLevelHouseGeneratorTool.cs", "Assets/Editor/HouseRoofCorrection/Correct.cs", "tools/orch-hub/src/ZomberaOrchHub.WorldSim/IndoorLayoutLibrary.cs"],
            PreferredRoots: ["Assets/Editor/ModularSingleLevelHouseGenerator", "Assets/Editor/HouseRoofCorrection/", "Assets/Editor/Props/", "tools/orch-hub/src/", "scripts/orch/recipes/", "docs/"],
            DependsOn: ["Building_Modular_Parts", "BuildingKitConfig.asset", "house-placement-pins.json"],
            DependedOnBy: ["World Builder City Placement", "Building Viewer", "Game Sim Multi-Floor Interiors"],
            StaticConflicts:
            [
                new("lock", "warn", "Unity Editor Slot", "Modular Building Generator uses EditorJobQueue; conflicts with World Builder runs."),
                new("policy", "warn", "Generated Prefabs Owned", "Never hand-edit generated building prefabs; GUIDs must survive.")
            ],
            DefaultTargetId: "thread:grandplan",
            TargetReason: "Modular Building Generator runs via Unity EditorJobQueue under Claude / grandplan"),

        "characters" => new(
            CoreFiles: ["docs/zombie-retopo-pipeline.md", "docs/agents/retopo-findings.md", "docs/agents/garment-export-findings.md", "Assets/Editor/UmaContent/ItemPipelineWindow.cs"],
            PreferredRoots: ["docs/", "Assets/Editor/UmaContent/", "Assets/Editor/UmaExport/", "Assets/Editor/UmaZombies/", "Assets/Editor/ItemsCatalog", "scripts/blender/", "scripts/complete-asset/"],
            DependsOn: ["Master.blend (read-only)", "scripts/complete-asset/garment_records.json", "UMA Male/Female Rigs"],
            DependedOnBy: ["UAL->UMA Clip Baker", "Zombie & Civilian Spawners", "Game Sim UMA GLBs"],
            StaticConflicts:
            [
                new("hold", "critical", "Garment UMA Unity Export ON HOLD", "Garments stay Blender-only (clothes-fit/) until the user lifts the UMA Unity export hold."),
                new("lock", "warn", "Blender 5.1 Lock", "1 Blender process max; Zombie Stage 1 currently requires GUI Blender.")
            ],
            DefaultTargetId: "thread:grandplan",
            TargetReason: "Blender character retopo & garment fit pipelines run via Claude workers"),

        "combat" => new(
            CoreFiles: ["docs/zombie-hordes-design.md", "Assets/01_Game/01_Core/RTS/CommandManager.cs", "Assets/01_Game/05_Combat/Core/CombatResolver.cs"],
            PreferredRoots: ["Assets/01_Game/01_Core/RTS/", "Assets/01_Game/01_Core/Factions/", "Assets/01_Game/03_Characters/Squad/", "Assets/01_Game/04_Zombies/", "Assets/01_Game/05_Combat/", "docs/"],
            DependsOn: ["Streaming NavMesh Tiles", "UMA Skeletons & Baked Clips", "CombatEncounterManager"],
            DependedOnBy: ["Unity PlayMode Combat", "Game Sim Outbreak & Squad Sim"],
            StaticConflicts:
            [
                new("lock", "warn", "Assets/ Recompile", "Never edit Assets/ while a live Unity World Build runs."),
                new("perf", "warn", "Hot-Path Tick Budget", "No per-frame LINQ/ToList/allocations in RTS, Squad, or Zombie Update ticks.")
            ],
            DefaultTargetId: "antigravity:game-sim",
            TargetReason: "RTS squads, zombies, combat AI & SimCore gameplay are owned by Antigravity · Game Sim"),

        "survival" => new(
            CoreFiles: ["docs/build-system.md", "Assets/01_Game/07_Building/Management/BaseManager.cs", "Assets/01_Game/06_Inventory/Management/InventoryManager.cs", "Assets/01_Game/02_World/SaveIntegration/SaveManager.cs"],
            PreferredRoots: ["Assets/01_Game/06_Inventory/", "Assets/01_Game/07_Building/", "Assets/01_Game/09_SaveSystem/", "Assets/01_Game/02_World/Farming/", "Assets/01_Game/02_World/SaveIntegration/"],
            DependsOn: ["WorldManager & GameState", "Streaming NavMesh Carving", "ISaveProvider / RuntimeSaveId"],
            DependedOnBy: ["WorldHUDController Build & Inventory UI", "Player Survival Loop", "Save/Load Persistence"],
            StaticConflicts:
            [
                new("lock", "warn", "Assets/ Recompile", "Never edit Assets/ while a live Unity World Build runs."),
                new("policy", "warn", "Save Compatibility", "Preserve serialized field names and ISaveProvider keys so existing saves stay valid.")
            ],
            DefaultTargetId: "thread:grandplan",
            TargetReason: "Unity survival runtime (06_Inventory, 07_Building, 09_SaveSystem) runs under Claude / grandplan"),

        "ui-audio" => new(
            CoreFiles: ["Assets/01_Game/02_World/UI/HUD/WorldHUDController.cs", "Assets/01_Game/00_Framework/Audio/SfxBus.cs", "Assets/01_Game/02_World/Atmosphere/EnviroRainFixUtility.cs"],
            PreferredRoots: ["Assets/01_Game/08_UI/", "Assets/01_Game/02_World/UI/", "Assets/Editor/SettingsUI/", "Assets/Editor/Menus/", "Assets/Editor/CharacterCreatorUI/", "Assets/01_Game/00_Framework/Audio/", "Assets/01_Game/02_World/Atmosphere/", "docs/Specs/"],
            DependsOn: ["GameManager.CurrentState (MainMenu vs Playing)", "Enviro 3 Weather", "Inventory & Base Building Events"],
            DependedOnBy: ["MainMenu & Character Creator", "In-Game HUD & Audio Feedback"],
            StaticConflicts:
            [
                new("policy", "warn", "MainMenu World Gating", "Never initialize or spawn world systems while GameState is MainMenu."),
                new("policy", "warn", "Enviro 3 Third-Party", "Prefer layer/raycast-mask isolation over modifying Enviro 3 third-party scripts.")
            ],
            DefaultTargetId: "thread:grandplan",
            TargetReason: "Unity UI/HUD, Character Creator, Audio & Enviro 3 run under Claude / grandplan"),

        _ => new(
            CoreFiles: ["tools/orch-hub/src/ZomberaOrchHub.Core/Web/HubServerFactory.cs", "tools/orch-hub/src/ZomberaOrchHub.Core/Services/DevCycleMetricsService.cs", "scripts/orch/OrchPlaygroundCyclesScript.ps1", "scripts/orch/OrchPlaygroundScript.ps1", "scripts/orch/OrchTopBarPromptScript.ps1", "scripts/orch/tests/Test-ChatPlayground.ps1"],
            PreferredRoots: ["tools/orch-hub/src/", "scripts/orch/OrchPlayground", "scripts/orch/OrchTopBar", "scripts/orch/OrchUsagePage", "scripts/orch/Start-RemoteAgent"],
            DependsOn: ["OrchFileCacheService", "DevCycleMetricsService", "ClaudeSessionReaderService", "SimCore.csproj"],
            DependedOnBy: ["Grand Orchestrator Desktop Hub", "Workflow Playground", "Prompt Builder & Link PC"],
            StaticConflicts:
            [
                new("downtime", "warn", "Orch Hub Swap", "Build + run tests first; keep dist/ swap ~1.5s so chat uploads don't drop."),
                new("git", "warn", "Live Repo Worktree", "Never edit Assets/ or run git commit/stash/reset/checkout in A:\\Zombera.")
            ],
            DefaultTargetId: "antigravity:orch-lab",
            TargetReason: "Grand Orchestrator Hub, Workflow Playground, Prompt Builder & Link PC are owned by Orch Lab")
    };
}
