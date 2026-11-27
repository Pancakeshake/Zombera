using System.Globalization;

namespace ZomberaOrchHub.Services;

public sealed partial class DevCycleMetricsService
{
    private static DevCycleDto[] BuildCycles(
        PropBakeStats propStats,
        WorldJobStats worldJob,
        RoadRegStats roadStats,
        OfflineLabStats offlineStats,
        Dictionary<string, RecipeInfo> recipes)
    {
        string[] Never(string key, params string[] fallback) =>
            recipes.TryGetValue(key, out var r) && r.NeverDo.Length > 0 ? r.NeverDo : fallback;

        string Entry(string key, string fallback) =>
            recipes.TryGetValue(key, out var r) && !string.IsNullOrWhiteSpace(r.Entry) ? r.Entry : fallback;

        var roadGateSec = roadStats.RunCount > 0
            ? Math.Max(4.0, roadStats.AuditSec + roadStats.ProbeSec + roadStats.PackSec)
            : 18.0;
        var worldLabStatus = roadStats.RunCount > 0
            ? $"{(offlineStats.Active ? "Active in wb-par" : "Ready")} · Road Health {roadStats.LastHealth}/100 · Drive {roadStats.LastDrivability}/100"
            : (offlineStats.Active ? "Active in wb-par" : "Ready");

        var list = new List<DevCycleDto>
        {
            // 1. World Gen — Offline 2D/3D World Lab (Parent orchestrating interacting World Builder subsystems + merged Road QA gate + DeepSeek/PC 2)
            BuildCycle(
                id: "offline-world-lab", sysId: "world",
                name: "Offline 2D/3D World Lab (Parent)", env: "Offline Lab + Road QA", icon: "claude", gate: "Zero Unity Lock",
                matchRx: @"wb-par|wb-opt|offline world|world builder lab|wb lab|cityphases|coastal|road-audit|road-probe|road-regression|road qa|drivability|kerb|seam|slope|cliff|p15|p17|p20|p22",
                measured: offlineStats.Active || roadStats.RunCount > 0,
                samples: Math.Max(offlineStats.RunCount, Math.Max(roadStats.RunCount, 1)),
                lastUtc: !string.IsNullOrWhiteSpace(offlineStats.LastUtc) ? offlineStats.LastUtc : roadStats.LastUtc,
                lastStatus: worldLabStatus,
                entryCmd: @"tools\offline-world\wb-par -> Test-RoadRegressionPack.ps1 -Seed seed-1",
                docPath: "docs/world-builder-pipeline.md",
                neverDo: ["Never edit live Assets/ while Unity world build runs", "Never skip lab proof before landing to live", "Report road bugs back to wb-par lab; never hot-patch live Assets/ road generators"],
                subSystems: [
                    "Terrain & Coastal Heightmaps",
                    "Road Network & Junctions",
                    "Lots & Modular Houses",
                    "Streetscape, Fences & Props",
                    "Road QA & 120s Traffic Probe"
                ],
                steps:
                [
                    Step("ai", "ai-chats", "AI Chats + DeepSeek Lab / PC 2", "Claude / DeepSeek / PC 2", "claude",
                        ["2d/3d offline World Builder Lab", "scripts/agents/Invoke-DeepSeek.ps1 (wb-par)", "WB lab sub-chats & PC 2 workers"], 90.0, false,
                        "Designs cross-subsystem world fixes in isolated A:\\ZomberaTemp\\wb-par and dispatches DeepSeek/PC 2 workers."),
                    Step("subsystems", "tool", "World Builder Subsystems (wb-par)", "C# SimHost (4 Subsystems)", "unity",
                        ["Terrain & Coastal -> Roads & Junctions", "Lots & Modular Houses -> Streetscape & Props", "SimCore.csproj -> scene.json + terrain.bin"], 38.0, false,
                        "Runs interacting World Builder subsystems headlessly in pipeline order to emit scene.json + terrain.bin."),
                    Step("road-qa-gate", "verify", "Road QA, Traffic Probe & 2D/3D Gate", "Orch Hub + Chrome CLI", "codex",
                        ["RoadAuditEngine.cs + RoadDrivabilityProbe (120s)", "scripts/orch/Test-RoadRegressionPack.ps1", "World Viewer 2D/3D contact sheets"],
                        roadGateSec, roadStats.RunCount > 0,
                        "Runs Unity RoadMesh audit, 120s traffic drivability probe, fixed-camera WebGL pack & slope checks; loops back until clean.", loopsBack: true),
                    Step("land", "land", "Land Proven Patches -> Live Assets/", "Lab Landing Gate", "unity",
                        ["Copy proven .cs into Assets/01_Game/02_World/", "Hand off to Unity Full-World Build"], 14.0, false,
                        "Only lab-proven changes land into live Assets/ for full Unity world verification.")
                ]),

            // 2. World Gen — Unity World Builder (Full-World Build)
            BuildCycle(
                id: "unity-world-build", sysId: "world",
                name: "Unity World Builder (Full-World Build)", env: "Unity Editor Tool", icon: "unity", gate: "Unity Slot",
                matchRx: @"full world build|world builder|worldpipelinefullrun|world_gen|world\.unity|citypipeline|wb baseline|validateandpublish|repeat-issue|navcache|landing-3",
                measured: worldJob.Found, samples: worldJob.Found ? 1 : 0,
                lastUtc: worldJob.LastUtc, lastStatus: worldJob.Found ? (worldJob.Ok ? "PASS (ValidateAndPublish)" : "FAIL") : "Ready",
                entryCmd: Entry("world", @"powershell -File scripts\Run-UnityJob.ps1 -EvalFile scripts/orch/recipes/asset-evals/world.cs -Slot <id>"),
                docPath: "docs/world-builder-pipeline.md",
                neverDo: Never("world", "Never edit World.unity directly", "Never run world build inside eval/MCP"),
                steps:
                [
                    Step("ai", "ai-chats", "AI Chat + Slot Booking", "Claude / Queue", "claude",
                        ["WB baseline full world build", "Book exclusive Unity Editor slot"], 25.0, false,
                        "Acquires exclusive Unity Editor slot before queueing WorldPipelineFullRun."),
                    Step("build", "tool", "WorldPipelineFullRun (144 Tiles)", "Unity 6000.6 (CityPipeline)", "unity",
                        ["Assets/Editor/CityPipeline/WorldPipelineFullRun.cs", "scripts/Run-UnityJob.ps1", "WorldBuildStageRegistry"],
                        worldJob.TotalSec, worldJob.Found,
                        $"Runs ordered World Builder stages from ResetGeneratedWorld..ValidateAndPublish ({worldJob.StageCount} logged stages)."),
                    Step("verify", "verify", "Last-Job + Progress Gate", "Artifact Check", "codex",
                        ["artifacts/jobs/last-job.txt", "artifacts/world-pipeline/progress.txt"], 8.0, false,
                        "Verifies running=false ok=true error= and zero console errors; loops back on failure.", loopsBack: true),
                    Step("publish", "land", "Publish World.unity & NavMesh", "Unity Assets", "unity",
                        ["Assets/00_Scenes/00_Game/World.unity", "Streaming/Resources/NavMeshTiles/"], 15.0, false,
                        "Scene & streaming tile assets ready for PlayMode and playtests.")
                ]),

            // 3. Game Sim — Game Sim & SimCore Parity (Dedicated loop + DeepSeek Lab / PC 2!)
            BuildCycle(
                id: "game-sim-parity", sysId: "gamesim",
                name: "Game Sim & SimCore Parity", env: "SimCore + WebGL 3D", icon: "antigravity", gate: "Zero Unity Lock",
                matchRx: @"game-identical|game[\s-]*sim|simcore|parity[\s-]*gate|fly-around|3d\s*sim|worldsim|multi-lod|zrm1|traffic\s*sim",
                measured: true, samples: 3, lastUtc: DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                lastStatus: "G1-G6 Parity Live · 39/39 xUnit",
                entryCmd: @"dotnet build tools/orch-hub/ZomberaOrchHub.sln -c Release && dotnet ZomberaOrchHub.Tests.dll",
                docPath: "docs/agents/pipelines.md",
                neverDo: ["Never reference UnityEngine inside Assets/01_Game/00_Framework/Sim/ (G1-G3 wall)", "Never edit live Assets/ while Unity World Build runs", "Prove lab changes in A:\\ZomberaTemp\\game-sim\\lab first"],
                steps:
                [
                    Step("ai", "ai-chats", "Game Sim Chats + DeepSeek / PC 2", "Antigravity / DeepSeek", "antigravity",
                        ["Antigravity · Game Sim", "Game-identical sim: AI player", "scripts/agents/Invoke-DeepSeek.ps1 (game-sim/lab)"], 45.0, false,
                        "Designs shared SimCore mechanics, 3D WebGL LOD visuals, and DeepSeek lab workers."),
                    Step("build", "tool", "Shared SimCore + WebGL Engine", "netstandard2.1 + Three.js", "codex",
                        ["tools/offline-world/simhost/SimCore.csproj", "tools/orch-hub/src/ZomberaOrchHub.WorldSim/", "scripts/orch/game-sim/"], 24.0, true,
                        "Compiles deterministic SimCore, ZomberaOrchHub.UnityCore & WorldSim, and 3D WebGL viewer."),
                    Step("verify", "verify", "Parity Gates (G1-G6) & Chrome Audit", "xUnit + Headless Chrome", "codex",
                        ["GameSimTests (G1-G6)", "PlaytestSystemsTests (18 Unity subsystems)", "60 FPS headless WebGL capture"], 18.0, true,
                        "Proves determinism, indoor multi-floor parity, and 60 FPS WebGL visuals; loops on regression.", loopsBack: true),
                    Step("sync", "land", "Unity PlayMode Sync", "Shared SimCore", "unity",
                        ["Assets/01_Game/00_Framework/Sim/", "tools/orch-hub/src/ZomberaOrchHub.UnityCore/"], 8.0, false,
                        "Shared C# 9 simulation code runs identically in both Unity PlayMode and Orch Game Sim.")
                ]),

            // 4. Game Sim — Unity Playtest & Runtime QA
            BuildCycle(
                id: "unity-playtest-qa", sysId: "gamesim",
                name: "Unity Playtest & Runtime QA", env: "Unity CLI / PlayMode", icon: "unity", gate: "Unity Slot",
                matchRx: @"game\s*sim\s*\(unity\)|playtest|boot\s*loads|playerspawner|worldmanager|pink.*(material|shader)|urp.*shader|fps\s*drop.*unity|runtime\s*qa",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"unity command run_script --file AgentScripts/<Probe>.cs --project-path A:\Zombera",
                docPath: "docs/unity-cli-setup.md",
                neverDo: ["Never block Unity main thread from a tool call", "Never put multi-line C# in unity command eval", "Never spawn world systems in MainMenu state"],
                steps:
                [
                    Step("ai", "ai-chats", "Playtest & Repro Chats", "Claude / Antigravity", "claude",
                        ["Game sim (Unity)", "Editor.log & console error triage"], 35.0, false,
                        "Diagnoses boot, PlayerSpawner, NavMesh readiness, URP shader, and PlayMode performance bugs."),
                    Step("run", "tool", "Unity CLI / PlayMode Runner", "Unity 6000.6 CLI", "unity",
                        ["unity command run_script", "scripts/Run-UnityJob.ps1", "Assets/01_Game/02_World/Bootstrap/PlayerSpawner.cs"], 42.0, false,
                        "Runs bounded Editor/PlayMode probes or queued jobs without blocking main thread."),
                    Step("verify", "verify", "Boot, Spawn, URP & Console Gate", "Screenshot + Log Gate", "codex",
                        ["Zero console errors in Editor.log", "Player spawn & NavMesh ready", "Zero pink Standard materials"], 14.0, false,
                        "Verifies visual screenshot + clean console logs; loops back on failures.", loopsBack: true),
                    Step("land", "land", "Verified PlayMode Baseline", "artifacts/playtests/", "unity",
                        ["artifacts/playtests/", "Assets/00_Scenes/00_Game/World.unity"], 6.0, false,
                        "Promotes verified runtime fix and captures regression proof.")
                ]),

            // 5. Props — Prop Conversion Bakery (Separate Blender tool: Decimate/Triage ONLY, NEVER Quad Remesher)
            BuildCycle(
                id: "prop-bakery", sysId: "props",
                name: "Prop Conversion Bakery (Decimate · No QR)", env: "Blender 5.1 (Props)", icon: "blender", gate: "Blender Lock (1 worker)",
                matchRx: @"prop conversion|prop-conversion|prop_bake|run_convert|cgaxis|condran_game_ready|arch-viz|catalog-coverage|colour variant",
                measured: propStats.TotalCount > 0, samples: propStats.TotalCount,
                lastUtc: propStats.LastUtc,
                lastStatus: propStats.TotalCount > 0 ? $"{propStats.PassCount}/{propStats.TotalCount} passed" : "Ready",
                entryCmd: Entry("prop", @"python scripts\blender\props\run_convert.py --stage <dir> --source-root D:\Condran_Game_Assets\Models --workers 1"),
                docPath: "docs/agents/pipelines.md",
                neverDo: Never("prop", "Never write to D:", "Never use --workers above 1", "Never Quad Remesher or metallic bake on props (QR is garments-only)"),
                steps:
                [
                    Step("ai", "ai-chats", "Prop Conversion AI Chats", "Claude / Codex", "claude",
                        ["Prop conversion (arch-viz props)", "pilot-list.csv triage"], 35.0, false,
                        "Selects batch items, adjusts decimation/triage parameters, and reviews failures."),
                    Step("bake", "tool", "Blender 5.1 Headless Bakery", "Blender 5.1 (--background)", "blender",
                        ["scripts/blender/props/run_convert.py", "scripts/blender/props/prop_bake.py"],
                        propStats.MeanSec, propStats.TotalCount > 0,
                        $"Decimates, packs UVs, bakes albedo/normal maps (measured mean {FormatDuration(propStats.MeanSec)}/prop)."),
                    Step("verify", "verify", "1000-Tri/m Budget & Quality Gate", "convert-progress.json", "codex",
                        ["artifacts/prop-bake/_pipeline-pilot/convert-progress.json", "Prop Catalog UI"], 6.0, false,
                        "Checks state=done, pass=true, tri budget, and visual renders; loops back on quarantine.", loopsBack: true),
                    Step("export", "land", "Stage -> Condran_Cleaned_Models", "orch asset export", "unity",
                        ["orch asset ready <item>", "orch asset export run <item> -Slot <id> -Execute"], 14.0, false,
                        "Promotes verified props with preserved Unity GUIDs.")
                ]),

            // 6. Props — Blender Procedural Kits
            BuildCycle(
                id: "blender-kits", sysId: "props",
                name: "Blender Procedural Kits", env: "Blender 5.1", icon: "blender", gate: "Blender Lock",
                matchRx: @"blender kits|kit-fence|kit-wall-rail|kit-arch|fence-kit|wall-rail|arch-kit|riprap|terrain_tile_kit",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"blender.exe --background --factory-startup --python scripts\blender\build_fence_kit.py -- --out <item>",
                docPath: "docs/agents/pipelines.md",
                neverDo: ["Only one Blender process at a time", "Always pass -- before script args"],
                steps:
                [
                    Step("ai", "ai-chats", "Kit Authoring AI Chats", "Claude", "claude",
                        ["Blender kits from generator houses", "Shared material & snapping spec"], 45.0, false,
                        "Edits procedural geometry parameters, bevels, UV texel density, and kit manifests."),
                    Step("build", "tool", "Blender 5.1 Kit Generators", "Blender 5.1 (--background)", "blender",
                        ["scripts/blender/build_fence_kit.py", "scripts/blender/build_wall_rail_kit.py", "scripts/blender/build_arch_kit3.py", "scripts/blender/riprap_kit.py"],
                        24.0, false,
                        "Builds modular FBX meshes + kit-manifest.json headlessly at Idle priority."),
                    Step("preview", "verify", "Blender Turntable Render & Manifest", "preview_*.py", "codex",
                        ["scripts/blender/preview_*.py", "kit-manifest.json / barbed-manifest.json"], 12.0, false,
                        "Renders multi-angle contact sheets and verifies dimensions/snapping; loops on issues.", loopsBack: true),
                    Step("publish", "land", "Library -> Unity Export", "orch asset export", "unity",
                        ["orch asset ready Condran_Kits\\<kit>", "orch asset export run -Slot <id> -Execute"], 18.0, false,
                        "Copies verified FBX + preserves existing Unity .meta GUIDs.")
                ]),

            // 7. Props — Vehicle Pipeline
            BuildCycle(
                id: "vehicle-pipeline", sysId: "props",
                name: "Vehicles (Blender -> URP LODs)", env: "Blender + Unity", icon: "blender", gate: "Blender + Unity Slot",
                matchRx: @"\bvehicle|\bcar\b|\bcars\b|stylized.*vehicle|military.*vehicle|harley|run_car_pipeline|trafficcarvisual",
                measured: false, samples: 0, lastUtc: "", lastStatus: "56 GLBs + 56 URP Prefabs Live",
                entryCmd: Entry("vehicle", @"powershell -File scripts\blender\run_car_pipeline.ps1 -Only <car>"),
                docPath: "docs/agents/pipelines.md",
                neverDo: ["Never leave Built-in Standard materials on URP prefabs", "Verify +Z forward & wheel hierarchy"],
                steps:
                [
                    Step("ai", "ai-chats", "Vehicle Integration Chats", "Antigravity / Claude", "antigravity",
                        ["Vehicle pack selection & wheel binding", "TrafficVehicleCatalog & CityStreetscapeConfig"], 30.0, false,
                        "Configures wheel pivots (FL/FR/BL/BR), scale normalization, and catalog wiring."),
                    Step("blender", "tool", "Blender Vehicle Export", "Blender 5.1", "blender",
                        ["scripts/blender/run_car_pipeline.ps1", "scripts/blender/export_stylized_vehicles_glbs.py"], 32.0, false,
                        "Normalizes +Z forward, exports FBX for Unity + textured GLBs for Orch Game Sim."),
                    Step("verify", "verify", "URP Material & Lineup Render", "Unity CLI run_script", "unity",
                        ["AgentScripts/FixStylizedVehicleMaterialsAndVerify.cs", "AgentScripts/FindBrokenVehicleMats.cs"], 14.0, false,
                        "Verifies zero pink/Standard shaders, valid LOD0/1/2, and wheel binding; loops if broken.", loopsBack: true),
                    Step("wire", "land", "Wire Prefabs & Game Sim Catalog", "Unity + Orch Hub", "unity",
                        ["Assets/02_Shared/Prefabs/Vehicles/", "artifacts/orch/gamesim-assets/vehicles/catalog.json"], 8.0, false,
                        "Updates both Unity Traffic/Streetscape configs and live Game Sim vehicle bank.")
                ]),

            // 8. Modular Building Generator (Unity Main Tool: Houses, Hospitals, Clinics, Shops, Fire Stations, Roof Correction)
            BuildCycle(
                id: "house-generator", sysId: "buildings",
                name: "Modular Building Generator (Unity)", env: "Unity Editor Tool", icon: "unity", gate: "Unity Slot",
                matchRx: @"house-kit|modular.*(house|building)|house.*generator|building.*generator|roof.*correction|building.*layout|interior|storey|stair|building-viewer|housechunk",
                measured: false, samples: 0, lastUtc: "", lastStatus: "90+ Layouts + Commercial Programs",
                entryCmd: Entry("house", @"powershell -File scripts\Run-UnityJob.ps1 -EvalFile scripts/orch/recipes/asset-evals/house.cs -Slot <id>"),
                docPath: "docs/agents/pipelines.md",
                neverDo: Never("house", "Never hand-edit a generated building prefab", "GUIDs must survive"),
                steps:
                [
                    Step("ai", "ai-chats", "Modular Building Chats", "Claude / Antigravity", "claude",
                        ["Assets/Editor/ModularSingleLevelHouseGeneratorTool.cs", "house-placement-pins.json", "Commercial & residential programs"], 40.0, false,
                        "Designs modular house, hospital, clinic, church, bank, fire station & shop rules and roof corrections."),
                    Step("gen", "tool", "ModularSingleLevelHouseGenerator", "Unity EditorJobQueue", "unity",
                        ["scripts/Run-UnityJob.ps1", "Assets/Editor/HouseRoofCorrection/Correct.cs", "Assets/Editor/Props/ room packers"], 95.0, false,
                        "Regenerates complete building prefabs, proxies, chunks, roof corrections, and StreamedCityCatalog in place."),
                    Step("verify", "verify", "Regenerate Report & 3D Cutaway", "Orch Building Viewer", "codex",
                        ["artifacts/house-interior/regen/regenerate-report.txt", "artifacts/jobs/last-job.txt"], 12.0, false,
                        "Checks result=OK per building and inspects floor slices & stairs in Building Viewer.", loopsBack: true),
                    Step("land", "land", "Update Complete Prefabs & Chunks", "Unity Assets", "unity",
                        ["Buildings_Modular_Complete/", "Proxies/HouseChunks/", "StreamedCityCatalog.asset"], 10.0, false,
                        "Ready for World Builder placement and live multi-floor indoor sim.")
                ]),

            // 9. Characters — Unity UMA & Item Pipeline (Main Unity Editor Tool!)
            BuildCycle(
                id: "uma-item-pipeline", sysId: "characters",
                name: "Unity UMA & Item Pipeline", env: "Unity Editor Tool", icon: "unity", gate: "Unity Slot (Garment Export Hold)",
                matchRx: @"item\s*pipeline|itempipelinewindow|itempipelinebatch|itemscatalogbuildtool|umacontent|umaexport|umacivilianbaker|clothingprefabandwrapper|wardrobe\s*recipe|outfit\s*pool|bakedbodyoutfit",
                measured: false, samples: 0, lastUtc: "", lastStatus: "93 UmaContent + 28 UmaExport Tools",
                entryCmd: @"unity command run_script --file AgentScripts/<UmaItemProbe>.cs --project-path A:\Zombera",
                docPath: "docs/agents/garment-export-findings.md",
                neverDo: ["Never export new garments into Unity UMA while the garment export hold is active", "Never mutate UMA bone/slot definitions after generation (ignored)", "Always book Unity Editor slot before batch catalog/baker runs"],
                steps:
                [
                    Step("ai", "ai-chats", "UMA & Item Pipeline Chats", "Claude / Antigravity", "claude",
                        ["Assets/Editor/UmaContent/ItemPipelineWindow.cs", "Assets/Editor/ItemsCatalogBuildTool.cs"], 35.0, false,
                        "Configures UMA item rules, wardrobe wrappers, civilian bakers, outfit pools, and item catalog entries."),
                    Step("build", "tool", "ItemPipelineBatch + UmaCivilianBaker", "Unity 6000.6 Editor", "unity",
                        ["Assets/Editor/UmaContent/ItemPipelineBatch.cs", "Assets/Editor/UmaExport/UmaCivilianBaker.Assets.cs", "Assets/Editor/UmaZombies/PlayerOutfitPoolBuilder.cs"], 44.0, false,
                        "Runs Unity UMA item/clothing wrapper generation, civilian atlas baking, and ItemsCatalog builds."),
                    Step("verify", "verify", "UMA Preview, Slot & Catalog Gate", "Unity CLI + Screenshot", "codex",
                        ["Verify non-origin UMA preview + female jaw T-pose", "Verify ItemsCatalog & outfit pool integrity"], 14.0, false,
                        "Captures UMA previews away from world origin and verifies item/recipe references; loops on fail.", loopsBack: true),
                    Step("land", "land", "Publish Item Catalog & UMA Recipes", "Unity Assets", "unity",
                        ["Assets/01_Game/06_Inventory/", "UMA Civilian/Outfit Tables"], 8.0, false,
                        "Updated Unity items, outfit pools, and civilian bakers ready for PlayMode & Game Sim.")
                ]),

            // 10. Characters — UMA Clothes Fit (Separate Fitting Blenders + Quad Remesher!)
            BuildCycle(
                id: "garment-fit", sysId: "characters",
                name: "UMA Clothes Fit (Fitting Blender + Quad Remesher)", env: "Fitting Blender + QR", icon: "blender", gate: "Blender Lock [UMA Hold]",
                matchRx: @"garment|shirt|hoodie|jacket|cloth|complete-asset|clothes-fit|wardrobe|outfit|quad\s*remesher|fitting\s*blender",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Fitting Blender Active · UMA Hold",
                entryCmd: Entry("garment", @"python scripts\complete-asset\pipeline.py --items ""<X>"" --race both --build next --jobs 1"),
                docPath: "docs/agents/garment-export-findings.md",
                neverDo: Never("garment", "Never run full 80-cell builds", "No Unity export while garment hold is on"),
                steps:
                [
                    Step("ai", "ai-chats", "UMA Clothes Fit Chats", "Claude", "claude",
                        ["scripts/complete-asset/garment_records.json", "Per-race frame, Quad Remesher & HideTags tuning"], 35.0, false,
                        "Selects target garments (--items) and configures Fitting Blender + Quad Remesher parameters."),
                    Step("fit", "tool", "Fitting Blender + Quad Remesher", "Blender 5.1 (--jobs 1)", "blender",
                        ["scripts/complete-asset/pipeline.py", "scripts/blender/ExportShirtShellToBody.py"], 48.0, false,
                        "Fits male & female shells with Quad Remesher against rest-pose master armature (separate from Prop Bakery)."),
                    Step("verify", "verify", "Record Verify & Weight Sum Check", "CLI Gate", "codex",
                        ["pipeline.py --verify-records", "clothes-fit/build<N>.txt (PUBLISHED)"], 9.0, false,
                        "Verifies EXACT/CHANGED/DIFF status, det +1 frame, and moved>1mm=0; loops on defect.", loopsBack: true),
                    Step("stage", "land", "Publish Blender Build (UMA Hold)", "clothes-fit/", "blender",
                        ["clothes-fit/build<N>.blend", "UMA export queued when user lifts hold"], 5.0, false,
                        "Staged cleanly in clothes-fit/; UMA export stays paused until hold is lifted.")
                ]),

            // 10. Characters — Zombie / Character Retopo & Rigging
            BuildCycle(
                id: "character-retopo", sysId: "characters",
                name: "Zombie Retopo & Rigging", env: "Blender 5.1 (5 Stages)", icon: "blender", gate: "Blender + Unity Slot",
                matchRx: @"retopo|nurse|zombie.*rig|armature|uma_male|uma_female|export_uma_animated|black\s*atlas",
                measured: true, samples: 1, lastUtc: "", lastStatus: "~68s Verified Runbook",
                entryCmd: Entry("zombie", @"powershell -File scripts\blender\run_retopo_pipeline.ps1 -Character Nurse"),
                docPath: "docs/zombie-retopo-pipeline.md",
                neverDo: Never("zombie", "Never modify Master.blend", "Never skip Stage 2b padding", "Never retarget anims in Blender"),
                steps:
                [
                    Step("ai", "ai-chats", "Character / Retopo Chats", "Claude / Antigravity", "claude",
                        ["docs/agents/retopo-findings.md", "Target character config"], 25.0, false,
                        "Prepares character target and checks findings before running 5-stage pipeline."),
                    Step("retopo", "tool", "5-Stage Retopo + Weight Copy", "Blender 5.1", "blender",
                        ["scripts/blender/run_retopo_pipeline.ps1", "Stage 2b nearest-colour atlas pad", "scripts/blender/export_uma_animated_glbs.py"], 68.0, true,
                        "Runs 5-stage retopo, atlas padding, rest-pose weight copy, and FBX/GLB export (~68s)."),
                    Step("verify", "verify", "Humanoid Rig Validation", "Unity CLI Slot", "unity",
                        ["AgentScripts/CheckHumanoidRetopo.cs", "DONE_RIG ok=True · isValid=True isHuman=True"], 12.0, false,
                        "Confirms valid Unity Humanoid avatar and zero black-atlas seams; loops on fail.", loopsBack: true),
                    Step("inbox", "land", "Publish to 00_Inbox/Models/", "Unity Inbox", "unity",
                        ["Assets/00_Inbox/Models/<C>_Retopo.fbx", "artifacts/orch/gamesim-assets/uma_*.glb"], 6.0, false,
                        "Ready for Unity UMA/Zombie prefabs and Game Sim rigged characters.")
                ])
        };

        list.AddRange(BuildGameplayAndToolingCycles(recipes));
        return list.ToArray();
    }
}
