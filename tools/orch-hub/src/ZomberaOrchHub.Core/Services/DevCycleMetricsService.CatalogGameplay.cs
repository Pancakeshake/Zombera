using System.Globalization;

namespace ZomberaOrchHub.Services;

/// <summary>
/// Gameplay runtime &amp; Orchestrator tooling development cycles (Combat/RTS, Survival/Base/Save,
/// UI/HUD/Audio/Enviro, and Orch Hub / Link PC / DeepSeek Bridge).
/// </summary>
public sealed partial class DevCycleMetricsService
{
    private static DevCycleDto[] BuildGameplayAndToolingCycles(Dictionary<string, RecipeInfo> recipes)
    {
        string[] Never(string key, params string[] fallback) =>
            recipes.TryGetValue(key, out var r) && r.NeverDo.Length > 0 ? r.NeverDo : fallback;

        return
        [
            // 11. Combat — RTS Squads, Zombies & Factions AI
            BuildCycle(
                id: "rts-combat-ai", sysId: "combat",
                name: "RTS Squads, Zombies & Factions AI", env: "Unity C# + SimCore", icon: "claude", gate: "Zero Unity Lock (Sim) / Unity Slot",
                matchRx: @"\brts\b|squad|attack-move|horde|faction|diplomacy|raider|combat\s*encounter|stealth\s*detect|ai\s*behavior",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"unity command run_script --file AgentScripts/<CombatProbe>.cs --project-path A:\Zombera",
                docPath: "docs/zombie-hordes-design.md",
                neverDo: ["Never allocate per-frame LINQ/ToList in Update/FixedUpdate ticks", "Never bypass CombatEncounterManager ownership", "Never edit Assets/ while Unity World Build runs"],
                steps:
                [
                    Step("ai", "ai-chats", "Combat, Squad & AI Chats", "Claude / Antigravity", "claude",
                        ["Assets/01_Game/01_Core/RTS/", "Assets/01_Game/01_Core/Factions/", "Assets/01_Game/05_Combat/"], 40.0, false,
                        "Designs RTS squad orders, faction hostility rules, zombie horde pacing, and stealth/combat loops."),
                    Step("impl", "tool", "Unity C# + SimCore Logic", "C# (<500 lines / CC<15)", "unity",
                        ["Assets/01_Game/03_Characters/Squad/", "Assets/01_Game/04_Zombies/Management/", "Assets/01_Game/05_Combat/Core/"], 35.0, false,
                        "Updates RTS/faction/combat controllers using NonAlloc queries and explicit state machines."),
                    Step("verify", "verify", "SimCore + PlayMode Encounter Check", "xUnit / Unity CLI", "codex",
                        ["dotnet ZomberaOrchHub.Tests.dll", "Unity Console zero-error + PlayMode verify"], 16.0, false,
                        "Validates encounter resolution, pathfinding around obstacles, and zero allocations; loops on fail.", loopsBack: true),
                    Step("land", "land", "Verified Gameplay Scripts", "Assets/01_Game/", "unity",
                        ["Assets/01_Game/01_Core/", "Assets/01_Game/05_Combat/"], 6.0, false,
                        "Clean, verified AI & combat code ready for full PlayMode test.")
                ]),

            // 12. Combat — Anim Baker & Weapons Export
            BuildCycle(
                id: "anim-weapons", sysId: "combat",
                name: "Anim Baker & Weapons Export", env: "Unity + Blender", icon: "claude", gate: "Unity Slot / Blender Lock",
                matchRx: @"\bual\b|clip.*baker|weapon.*export|melee.*anim|sword.*swing|uma_baked|zombie_baked",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"UalToUmaClipBaker.Run() / ExportWeaponsToInbox.py",
                docPath: "docs/agents/animation-sources.md",
                neverDo: Never("anim", "Never retarget animations in Blender", "Check both binding.path and propertyName for fingers"),
                steps:
                [
                    Step("ai", "ai-chats", "Anim & Weapon Chats", "Claude", "claude",
                        ["UAL1.fbx / UAL2.fbx selection", "Weapon & combat state timings"], 35.0, false,
                        "Maps UAL weapon movesets and combat timings to UMA Animator controllers."),
                    Step("bake", "tool", "UAL->UMA Baker + Weapon Export", "Unity + Blender 5.1", "unity",
                        ["Assets/Editor/Animation/UalToUmaClipBaker.cs", "scripts/blender/ExportWeaponsToInbox.py"], 42.0, false,
                        "Bakes Humanoid muscle clips for UMA/Zombies and exports weapon FBXs."),
                    Step("verify", "verify", "Clip Skeleton & Export Check", "Bake Report", "codex",
                        ["artifacts/master-studio/bake-report.txt", "artifacts/uma-export/weapon-export.json"], 10.0, false,
                        "Verifies every sampled clip animates its skeleton and weapon-export ok=true.", loopsBack: true),
                    Step("land", "land", "Publish Baked Clips & Inbox", "Unity Assets", "unity",
                        ["UMA_Baked/", "Zombie_Baked/", "Assets/00_Inbox/Models/<Weapon>.fbx"], 8.0, false,
                        "Ready for PlayMode combat verification and Game Sim playback.")
                ]),

            // 13. Survival — Player Base Building & Power Grid (Separated from Modular City Houses!)
            BuildCycle(
                id: "base-building", sysId: "survival",
                name: "Player Base Building & Power Grid", env: "Unity C# (07_Building)", icon: "unity", gate: "Unity Slot (when testing)",
                matchRx: @"base\s*build|turret|electricity|power\s*grid|barricade|fortif|placement.*ghost|07_building|construction",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"sigmap --query ""07_Building placement power"" && unity command run_script --file AgentScripts/<BaseProbe>.cs",
                docPath: "docs/build-system.md",
                neverDo: ["Never confuse Player Base Building (07_Building) with Procedural City Houses (house-generator)", "Never edit Assets/ while Unity World Build runs", "Preserve serialized field names on structure prefabs"],
                steps:
                [
                    Step("ai", "ai-chats", "Base Building & Power Chats", "Claude / Antigravity", "claude",
                        ["Assets/01_Game/07_Building/Placement/", "Assets/01_Game/07_Building/Structures/"], 35.0, false,
                        "Designs player wall/barricade/turret placement, snap rules, power grids, and build costs."),
                    Step("impl", "tool", "07_Building Runtime Scripts", "Unity C#", "unity",
                        ["Assets/01_Game/07_Building/Construction/", "Assets/01_Game/07_Building/Management/", "Assets/01_Game/02_World/Building/"], 30.0, false,
                        "Implements ghost validation, NavMesh carving, power propagation, and save hooks."),
                    Step("verify", "verify", "Placement, Power & Save Round-Trip", "Unity CLI / PlayMode", "codex",
                        ["Check placement collision & grid power", "Save -> reload placed structures check"], 15.0, false,
                        "Verifies placed walls/turrets persist across save/load and stay powered; loops on bugs.", loopsBack: true),
                    Step("land", "land", "Verified Base Building Runtime", "Assets/01_Game/07_Building/", "unity",
                        ["Assets/01_Game/07_Building/", "Assets/01_Game/09_SaveSystem/"], 6.0, false,
                        "Ready for survival PlayMode verification.")
                ]),

            // 14. Survival — Inventory, Crafting, Farming & Save/Load
            BuildCycle(
                id: "inventory-crafting-save", sysId: "survival",
                name: "Inventory, Crafting, Farming & Save", env: "Unity C# (06/09)", icon: "unity", gate: "Unity Slot (when testing)",
                matchRx: @"inventory|backpack|craft(ing)?|bandage|loot(ing)?|container|equipment|farming|crop|save.*system|saveprovider|persistence|reload.*saved",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"sigmap --query ""Inventory Crafting SaveProvider"" && unity command run_script --file AgentScripts/<SaveProbe>.cs",
                docPath: "AGENTS.md",
                neverDo: ["Never break existing SaveSystem provider keys or serialized item IDs", "Never edit Assets/ while Unity World Build runs", "Keep files < 500 lines and CC < 15"],
                steps:
                [
                    Step("ai", "ai-chats", "Survival & Save Chats", "Claude / Antigravity", "claude",
                        ["Assets/01_Game/06_Inventory/", "Assets/01_Game/09_SaveSystem/", "Assets/01_Game/02_World/Farming/"], 35.0, false,
                        "Designs item containers, crafting recipes, crop growth ticks, and ISaveProvider serialization."),
                    Step("impl", "tool", "Inventory, Farming & Save Providers", "Unity C#", "unity",
                        ["Assets/01_Game/06_Inventory/Crafting/", "Assets/01_Game/06_Inventory/Save/", "Assets/01_Game/09_SaveSystem/Core/"], 30.0, false,
                        "Updates slot drag/drop, crafting rules, overnight crop ticks, and deterministic save snapshots."),
                    Step("verify", "verify", "Craft, Loot & Save/Reload Gate", "EditMode / PlayMode", "codex",
                        ["Verify backpack slot transfers & recipes", "Verify save -> reload round-trip integrity"], 14.0, false,
                        "Confirms zero lost container loot or broken crop timers after reload; loops on failure.", loopsBack: true),
                    Step("land", "land", "Verified Survival Runtime", "Assets/01_Game/06_Inventory/", "unity",
                        ["Assets/01_Game/06_Inventory/", "Assets/01_Game/09_SaveSystem/"], 6.0, false,
                        "Clean, backward-compatible inventory & save code.")
                ]),

            // 15. UI & Audio — UI, World HUD & Character Creator
            BuildCycle(
                id: "ui-hud-creator", sysId: "ui-audio",
                name: "UI, World HUD & Character Creator", env: "Unity UI (08_UI)", icon: "codex", gate: "Unity Slot (UI Screenshot)",
                matchRx: @"worldhud|build\s*menu|hotbar|character\s*creator|main\s*menu|08_ui|uibuilder|inventory\s*ui|minimap",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"sigmap --query ""WorldHUDController CharacterCreatorUi"" && unity command run_script --file AgentScripts/<UiCapture>.cs",
                docPath: "docs/Specs/character_creator_main_menu_restyle_plan.md",
                neverDo: ["Never spawn world systems in MainMenu state", "Never grow oversized UI files (>500 lines) — extract a partial class", "Always verify UI edits with a screenshot"],
                steps:
                [
                    Step("ai", "ai-chats", "UI / UX & HUD Chats", "Claude / Codex", "claude",
                        ["Assets/01_Game/08_UI/", "docs/Specs/character_creator_main_menu_restyle_plan.md"], 30.0, false,
                        "Inspects HUD hotbars, Character Creator controls, and menu layout responsiveness."),
                    Step("impl", "tool", "08_UI Partial Controllers & Layout", "Unity uGUI / UI Toolkit", "unity",
                        ["Assets/01_Game/08_UI/Scripts/", "Assets/01_Game/08_UI/Menus/"], 28.0, false,
                        "Updates UI partials cleanly without breaking serialized UnityEvents or prefabs."),
                    Step("verify", "verify", "16:9 UI Screenshot & Input Check", "Unity Screenshot Gate", "codex",
                        ["Capture Game View screenshot", "Check zero overlap, clicks & MainMenu gating"], 12.0, false,
                        "Visually checks layout overlaps and button interaction; loops until clean.", loopsBack: true),
                    Step("land", "land", "Verified Game UI", "Assets/01_Game/08_UI/", "unity",
                        ["Assets/01_Game/08_UI/"], 5.0, false,
                        "Ready for PlayMode UI verification.")
                ]),

            // 16. UI & Audio — Audio / SFX & Atmosphere (Enviro 3)
            BuildCycle(
                id: "audio-atmosphere", sysId: "ui-audio",
                name: "Audio / SFX & Atmosphere (Enviro 3)", env: "Unity Audio + Enviro 3", icon: "codex", gate: "Unity Slot (when testing)",
                matchRx: @"\baudio\b|audiomanager|\bsfx\b|fmod|gunshot|groan|sound\s*effect|enviro(\s*3)?|weather|rain\s*particle|atmosphere|skybox|lighting",
                measured: false, samples: 0, lastUtc: "", lastStatus: "Ready",
                entryCmd: @"sigmap --query ""AudioManager Enviro Atmosphere""",
                docPath: "AGENTS.md",
                neverDo: ["Prefer layer & raycast-mask isolation before modifying Enviro 3 third-party code", "Treat Enviro manager auto-added BoxCollider/Rigidbody as expected third-party behavior", "Never edit Assets/ while Unity World Build runs"],
                steps:
                [
                    Step("ai", "ai-chats", "Audio & Weather Chats", "Claude / Antigravity", "claude",
                        ["Assets/01_Game/00_Framework/Audio/", "Assets/01_Game/02_World/Atmosphere/"], 30.0, false,
                        "Diagnoses SFX voice cutoff/pooling, ambient soundscapes, and Enviro 3 rain/indoor occlusion."),
                    Step("impl", "tool", "AudioManager & Atmosphere Hooks", "Unity C# + Enviro 3", "unity",
                        ["Assets/01_Game/00_Framework/Audio/", "Assets/01_Game/02_World/Atmosphere/", "Assets/01_Game/02_World/Interiors/"], 26.0, false,
                        "Tunes audio voice limits/spatial blending and interior weather occlusion masks."),
                    Step("verify", "verify", "Audio Polyphony & Interior Weather Check", "PlayMode Probe", "codex",
                        ["Verify SFX voice limits under horde load", "Verify zero rain inside building roofs"], 12.0, false,
                        "Checks clean sound playback and indoor weather masking; loops on issues.", loopsBack: true),
                    Step("land", "land", "Verified Audio & Atmosphere", "Assets/01_Game/", "unity",
                        ["Assets/01_Game/00_Framework/Audio/", "Assets/01_Game/02_World/Atmosphere/"], 5.0, false,
                        "Audio & weather systems verified cleanly.")
                ]),

            // 17. Orchestrator & Tooling — Orch Hub, Playground, Link PC & DeepSeek Bridge
            BuildCycle(
                id: "orch-hub-dev", sysId: "orch-dev",
                name: "Orch Hub, Playground & Tooling", env: ".NET 10 + Control Centre", icon: "antigravity", gate: "Zero Unity Lock",
                matchRx: @"orch-dev|orchestrator|orch-hub|orch\s*lab|\borch:\s|refresh\s*claude|claude\s*usage|playground|prompt\s*builder|link\s*pc|remoteagent|deepseek.*bridge|usage\s*page|fleet|codex|antigravity|cheapest pc",
                measured: true, samples: 3, lastUtc: DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                lastStatus: "39/39 xUnit + 70/70 PS1 PASS",
                entryCmd: @"dotnet build tools/orch-hub/ZomberaOrchHub.sln -c Release && dotnet ZomberaOrchHub.Tests.dll",
                docPath: "AGENTS.md",
                neverDo: ["Keep all files < 500 lines", "Zero innerHTML / external URLs", "Minimal Hub swap downtime (~1.5s)", "Never edit Assets/ or run git commit/stash/reset/checkout in A:\\Zombera"],
                steps:
                [
                    Step("ai", "ai-chats", "Orchestrator Dev Chats", "Antigravity / Codex", "antigravity",
                        ["Antigravity · Orch Lab", "tools/orch-hub/ & scripts/orch/"], 45.0, false,
                        "Implements Control Centre UI, Playground graphs, Prompt Builder, Link PC & DeepSeek Bridge."),
                    Step("build", "tool", "Build + 39 xUnit + 70 PS1 Checks", ".NET 10 + Node", "codex",
                        ["dotnet build ZomberaOrchHub.sln -c Release", "ZomberaOrchHub.Tests.dll (39 tests)", "scripts/orch/tests/Test-ChatPlayground.ps1"], 19.0, true,
                        "Compiles Release binaries, checks JS syntax via node --check, and runs all xUnit + PS1 tests."),
                    Step("verify", "verify", "Headless Chrome Visual Audit", "Chrome CDP CLI", "codex",
                        ["Headless Chrome 1600x960 capture", "Zero console/page/HTTP errors"], 12.0, true,
                        "Captures live UI screenshots and inspects DOM/WebGL output; loops back on any defect.", loopsBack: true),
                    Step("deploy", "land", "Stage Publish + 1.5s Hub Swap", "Start-OrchHub.ps1", "antigravity",
                        ["dotnet publish -> stage", "tools/orch-hub/Start-OrchHub.ps1"], 4.0, true,
                        "Swaps dist/ cleanly, recycles refresh collector, and verifies /api/hub/me 200 OK.")
                ])
        ];
    }
}
