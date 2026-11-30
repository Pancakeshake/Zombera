using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using ZomberaOrchHub.WorldSim.Playtest;

namespace ZomberaOrchHub.Tests;

public sealed class PlaytestSystemsTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Assets")) && Directory.Exists(Path.Combine(dir.FullName, "tools")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return @"A:\Zombera";
    }

    private static Dictionary<string, JsonElement> Args(object anon)
    {
        var json = JsonSerializer.Serialize(anon);
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json) ?? new();
    }

    [Fact]
    public void UnityAssetCatalogLoader_ParsesRealUnityYamlAndJsonCatalogs()
    {
        var cat = UnityAssetCatalogLoader.Load(FindRepoRoot());
        Assert.NotNull(cat);
        Assert.True(cat.Snapshot.Summary.ItemCount >= 180, $"Expected >=180 items, got {cat.Snapshot.Summary.ItemCount}");
        Assert.True(cat.Snapshot.Summary.WeaponCount >= 14, $"Expected >=14 weapons, got {cat.Snapshot.Summary.WeaponCount}");
        Assert.True(cat.Snapshot.Summary.MeleeWeaponCount >= 6, $"Expected >=6 melee weapons, got {cat.Snapshot.Summary.MeleeWeaponCount}");
        Assert.True(cat.Snapshot.Summary.ArmorCount >= 50, $"Expected >=50 armors, got {cat.Snapshot.Summary.ArmorCount}");
        Assert.True(cat.Snapshot.Summary.RecipeCount >= 20, $"Expected >=20 recipes, got {cat.Snapshot.Summary.RecipeCount}");
        Assert.True(cat.Snapshot.Summary.BuildPieceCount >= 10, $"Expected >=10 build pieces, got {cat.Snapshot.Summary.BuildPieceCount}");
        Assert.True(cat.Snapshot.Summary.CropCount >= 1, $"Expected >=1 crops, got {cat.Snapshot.Summary.CropCount}");
        Assert.True(cat.Snapshot.Summary.FoodCount >= 5, $"Expected >=5 foods, got {cat.Snapshot.Summary.FoodCount}");
        Assert.True(cat.WeaponsByItemId.ContainsKey("weapon_glock"), "Expected real Glock weapon linked by GUID");
        Assert.True(cat.WeaponsByItemId.ContainsKey("weapon_fire_axe"), "Expected real Fire Axe weapon linked by GUID");
        Assert.NotNull(cat.WeaponsByItemId["weapon_fire_axe"].Melee);
    }

    [Fact]
    public void PlaytestHost_ExercisesAll18RealUnitySubsystemsEndToEnd()
    {
        var cat = UnityAssetCatalogLoader.Load(FindRepoRoot());
        var host = new PlaytestHost("seed-1", 1, cat);
        var targets = new List<PlaytestCombatTarget>
        {
            new() { Id = 1, X = 0f, Y = 0f, Z = 12f, Health = 80f, AgilityLevel = 5f }
        };
        void DamageTarget(int id, float dmg)
        {
            var t = targets.FirstOrDefault(x => x.Id == id);
            if (t != null) t.Health = MathF.Max(0f, t.Health - dmg);
        }
        void SpawnTarget(float x, float z) => targets.Add(new PlaytestCombatTarget { Id = targets.Count + 1, X = x, Z = z, Health = 80f });
        PlaytestActionResult Act(string action, object? a = null) =>
            host.ExecuteAction(new PlaytestActionRequest { Action = action, Args = a is null ? new() : Args(a) },
                0f, 0f, 0f, 0f, targets, DamageTarget, SpawnTarget);

        // 1-2. Inventory & Equipment
        Assert.True(Act("inventory.give", new { itemId = "weapon_shotgun", qty = 1 }).Ok);
        Assert.True(Act("inventory.equip", new { itemId = "weapon_shotgun" }).Ok);
        var invSnap = host.BuildSnapshot().Inventory;
        Assert.True(invSnap.UsedWeightKg > 0f);
        Assert.True(invSnap.NearbyLoot.Count > 0);
        Assert.True(Act("inventory.loot", new { instanceId = invSnap.NearbyLoot[0].InstanceId }).Ok);

        // 3-4. Firearms + Reload + Melee + Takedown + Skills
        var shot = Act("combat.fire");
        Assert.True(shot.Ok, shot.Summary);
        Assert.True(shot.State.Combat.ShotsFired >= 1);
        Assert.True(Act("combat.reload").Ok);
        for (var i = 0; i < 80; i++) host.StepFixedTick(i, 0.05f, 0.0005f, 8.5 + i * 0.0005, false);
        Assert.True(Act("combat.melee", new { heavy = true }).Ok);
        Assert.True(Act("combat.melee", new { heavy = false, takedown = true }).Ok);
        Assert.True(Act("combat.set_skill", new { skill = "Firearms", level = 65 }).Ok);

        // 5-7. Health, Needs, Crafting
        var hit = Act("health.damage", new { damage = 24, part = "LeftArm", kind = "ZombieBite" });
        Assert.True(hit.Ok);
        Assert.True(hit.State.Health.BleedRate > 0f || hit.State.Health.Hp < 100f);
        Assert.True(Act("health.heal", new { kind = "bandage" }).Ok);
        Assert.True(Act("needs.fast_forward", new { hours = 8, activity = "Work" }).Ok);
        var firstRecipe = cat.Recipes.All[0].Id;
        var craft = Act("craft.execute", new { recipeId = firstRecipe, autoGrant = true });
        Assert.True(craft.Ok, craft.Summary);
        Assert.True(craft.State.Crafting.CraftedCount >= 1);

        void AssertOk(string action, object? a = null)
        {
            var r = Act(action, a);
            Assert.True(r.Ok, $"{action} failed: {r.Summary}");
        }

        // 8-11. Building, Power, Farming, Butchery, Fire
        var firstPiece = Zombera.Building.BuildCatalog.All[0].Id;
        var placed = Act("build.place", new { pieceId = firstPiece, tier = 2, free = true });
        Assert.True(placed.Ok, placed.Summary);
        Assert.Single(placed.State.Base.PlacedPieces);
        AssertOk("power.add", new { kind = "lamp" });
        AssertOk("farm.plant", new { plotId = 2 });
        AssertOk("farm.water", new { plotId = 2 });
        AssertOk("farm.grow", new { hours = 240 });
        AssertOk("farm.harvest", new { plotId = 1 });
        AssertOk("farm.butcher");
        var fire = Act("fire.ignite", new { fuel = 3 });
        Assert.True(fire.Ok, fire.Summary);
        Assert.Single(fire.State.Base.Fires);
        AssertOk("fire.extinguish");

        // 12-18. Economy, Wanted, Prison, Driving, Riding, Landscaping, Factions, Perception, Social
        AssertOk("economy.buy", new { itemId = "med_bandage", qty = 1 });
        var crime = Act("wanted.commit", new { crime = "Assault" });
        Assert.True(crime.Ok, crime.Summary);
        Assert.True(crime.State.WorldMeta.WantedStars >= 1);
        AssertOk("prison.book", new { hours = 6 });
        AssertOk("prison.release");
        AssertOk("vehicle.hotwire");
        Assert.Equal("vehicle", host.BuildSnapshot().WorldMeta.ActiveCameraProfile);
        Assert.True(host.BuildSnapshot().WorldMeta.CameraProfileDistance > 15f);
        AssertOk("vehicle.crash", new { speed = 22 });
        AssertOk("vehicle.repair");
        AssertOk("vehicle.armour");
        AssertOk("vehicle.enter"); // exit vehicle back to foot
        AssertOk("riding.gallop");
        Assert.Equal("horse", host.BuildSnapshot().WorldMeta.ActiveCameraProfile);
        AssertOk("riding.lance");
        AssertOk("meta.landscape", new { volume = 10 });
        AssertOk("meta.faction", new { faction = "Civilians", delta = 10 });
        AssertOk("meta.perception_noise", new { radius = 45 });
        AssertOk("meta.social");

        // All 5 instant batch probes
        var suite = host.RunProbe(new PlaytestProbeRequest { Probe = "full_suite", Distance = 25, Shots = 80, Hours = 24 });
        Assert.True(suite.Ok, suite.Summary);
        Assert.Equal(5, suite.Metrics.Count);
    }

    [Fact]
    public async Task ServiceAndHttpEndpoints_CatalogPlaytestStateActionAndProbeWork()
    {
        var repo = FindRepoRoot();
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "playtest-svc-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = ZomberaOrchHub.Security.HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var viewer = new ZomberaOrchHub.Services.WorldViewerService(opts);
            var svc = new ZomberaOrchHub.Services.GameSimService(opts, viewer);

            var catJson = JsonSerializer.Serialize(svc.GetCatalogResponse(null, null, 60));
            Assert.Contains("\"weapons\"", catJson, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("\"buildPieces\"", catJson, StringComparison.OrdinalIgnoreCase);

            var (stCode, stBody) = svc.GetPlaytestState("seed-1");
            if (stCode == 200)
            {
                var (spawnCode, _) = svc.ExecutePlaytestAction("seed-1", new PlaytestActionRequest { Action = "combat.spawn_target", Args = Args(new { distance = 12 }) });
                Assert.Equal(200, spawnCode);
                var (fireCode, fireBody) = svc.ExecutePlaytestAction("seed-1", new PlaytestActionRequest { Action = "combat.fire" });
                Assert.Equal(200, fireCode);
                Assert.True(((PlaytestActionResult)fireBody).Ok);

                var (probeCode, probeBody) = svc.RunPlaytestProbe("seed-1", new PlaytestProbeRequest { Probe = "full_suite", Shots = 50, Distance = 20, Hours = 24 });
                Assert.Equal(200, probeCode);
                Assert.True(((PlaytestProbeResult)probeBody).Ok);
            }
        }
        finally
        {
            try { Directory.Delete(stateDir, true); } catch { }
        }

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var stateDir2 = Path.Combine(@"A:\ZomberaTemp\ps-temp", "playtest-http-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir2);
        try
        {
            var opts2 = ZomberaOrchHub.Security.HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir2);
            builder.Services.AddSingleton(opts2);
            builder.Services.AddSingleton<ZomberaOrchHub.Services.WorldViewerService>();
            builder.Services.AddSingleton<ZomberaOrchHub.Services.GameSimService>();
            var app = builder.Build();
            ZomberaOrchHub.Web.Endpoints.GameSimPlaytestEndpoints.Map(app);
            await app.StartAsync();
            try
            {
                using var client = app.GetTestClient();
                var catResp = await client.GetAsync("/api/game-sim/catalog?limit=15");
                Assert.Equal(HttpStatusCode.OK, catResp.StatusCode);
                var catBody = await catResp.Content.ReadAsStringAsync();
                Assert.Contains("\"weapons\"", catBody);
                var reloadResp = await client.PostAsync("/api/game-sim/catalog/reload", null);
                Assert.Equal(HttpStatusCode.OK, reloadResp.StatusCode);

                // Verify Unity UI art manifest + read-only sprite/font serving + path traversal rejection
                var artManifestResp = await client.GetAsync("/api/game-sim/unity-art/manifest");
                Assert.Equal(HttpStatusCode.OK, artManifestResp.StatusCode);
                var artBody = await artManifestResp.Content.ReadAsStringAsync();
                Assert.Contains("Tab_Squad_Selected", artBody);
                Assert.Contains("Btn_1x_Selected", artBody);
                Assert.Contains("Bar_Health_Fill", artBody);
                Assert.Contains("Card_Frame_Selected", artBody);
                Assert.Contains("Sun_Full", artBody);

                var pngResp = await client.GetAsync("/api/game-sim/unity-art/file/Assets/02_Shared/Art/UI/Topbar.png");
                Assert.Equal(HttpStatusCode.OK, pngResp.StatusCode);
                Assert.Equal("image/png", pngResp.Content.Headers.ContentType?.MediaType);
                var pngBytes = await pngResp.Content.ReadAsByteArrayAsync();
                Assert.True(pngBytes.Length > 1000 && pngBytes[0] == 0x89 && pngBytes[1] == 0x50);

                var badTrav = await client.GetAsync("/api/game-sim/unity-art/file/Assets/02_Shared/Art/UI/../../../AGENTS.md");
                Assert.Equal(HttpStatusCode.NotFound, badTrav.StatusCode);
                var badExt = await client.GetAsync("/api/game-sim/unity-art/file/Assets/01_Game/00_Framework/Core/Inventory/ItemDef.cs");
                Assert.Equal(HttpStatusCode.NotFound, badExt.StatusCode);

                // Verify Enviro 3 + MicroSplat read-only manifest and allowlisted texture serving
                var envManifestResp = await client.GetAsync("/api/game-sim/enviro-microsplat/manifest");
                Assert.Equal(HttpStatusCode.OK, envManifestResp.StatusCode);
                var envBody = await envManifestResp.Content.ReadAsStringAsync();
                Assert.Contains("Clear Sky", envBody);
                Assert.Contains("Storm", envBody);
                Assert.Contains("grassGreen", envBody);
                Assert.Contains("asphalt", envBody);

                var envTexResp = await client.GetAsync("/api/game-sim/enviro-microsplat/tex/Assets/01_Game/02_World/Terrain/Textures/clean_asphalt_diff_2k.jpg");
                Assert.Equal(HttpStatusCode.OK, envTexResp.StatusCode);
                Assert.Equal("image/jpeg", envTexResp.Content.Headers.ContentType?.MediaType);

                var envBad = await client.GetAsync("/api/game-sim/enviro-microsplat/tex/Assets/02_Shared/Textures/../../AGENTS.md");
                Assert.Equal(HttpStatusCode.NotFound, envBad.StatusCode);

                // Verify Unity Audio read-only manifest & safe .wav serving
                var audManifestResp = await client.GetAsync("/api/game-sim/audio/manifest");
                Assert.Equal(HttpStatusCode.OK, audManifestResp.StatusCode);
                var audBody = await audManifestResp.Content.ReadAsStringAsync();
                Assert.Contains("gun.pistol", audBody);
                Assert.Contains("amb.rain_heavy", audBody);
                Assert.Contains("build.place", audBody);

                var audBad = await client.GetAsync("/api/game-sim/audio/file/Assets/02_Shared/Audio/../../../AGENTS.md");
                Assert.Equal(HttpStatusCode.NotFound, audBad.StatusCode);
            }
            finally { await app.DisposeAsync(); }
        }
        finally { try { Directory.Delete(stateDir2, true); } catch { } }
    }

    [Fact]
    public void UnityEnvironmentCatalog_ParsesWorldEnvironmentProfileAndMicroSplatLayersReadOnly()
    {
        var repo = FindRepoRoot();
        var env = UnityEnvironmentCatalog.Load(repo);
        Assert.True(env.WeatherPresets.Count >= 6, $"Expected >= 6 Enviro weather presets, got {env.WeatherPresets.Count}");
        Assert.Contains(env.WeatherPresets, w => w.WeatherId == "Storm" && w.Rain01 >= 0.9f && w.Fog.VisibilityMeters <= 125f);
        Assert.Contains(env.WeatherPresets, w => w.WeatherId == "Foggy" && w.Fog.VisibilityMeters <= 65f);
        Assert.True(env.MicroSplatLayers.Count >= 10, $"Expected >= 10 MicroSplat terrain layers, got {env.MicroSplatLayers.Count}");
        Assert.True(env.EnviroTextures.ContainsKey("cirrus"));
        Assert.True(env.EnviroTextures.ContainsKey("flatClouds"));
        Assert.True(env.EnviroTextures.ContainsKey("stars"));
        Assert.True(env.BuildingTextures.Count >= 6, $"Expected >= 6 real Unity building textures, got {env.BuildingTextures.Count}");
        Assert.True(env.BuildingTextures.ContainsKey("woodFloor"));
        Assert.True(env.BuildingTextures.ContainsKey("tileFloor"));
        Assert.True(env.BuildingTextures.ContainsKey("plasterWall"));
    }

    [Fact]
    public void UnityUiArtCatalog_ParsesAllHudSpriteSheetsAndItemIconsReadOnly()
    {
        var repo = FindRepoRoot();
        var cat = UnityAssetCatalogLoader.Load(repo);
        var manifest = UnityUiArtCatalog.Load(repo, cat);

        Assert.Equal(16, manifest.Sheets["tabs"].Sprites.Count);
        Assert.Equal(8, manifest.Sheets["speed"].Sprites.Count);
        Assert.Equal(8, manifest.Sheets["dayNight"].Sprites.Count);
        Assert.Equal(4, manifest.Sheets["bars"].Sprites.Count);
        Assert.Equal(2, manifest.Sheets["barToggle"].Sprites.Count);
        Assert.Equal(2, manifest.Sheets["buildToggle"].Sprites.Count);
        Assert.Equal(16, manifest.Sheets["squadCard"].Sprites.Count);
        Assert.Equal(2, manifest.Sheets["toggles"].Sprites.Count);

        Assert.True(manifest.ItemIcons.Count >= 40, $"Expected >= 40 real item PNG icons, got {manifest.ItemIcons.Count}");
        Assert.True(manifest.BuildingIcons.Count >= 20, $"Expected >= 20 building PNG icons, got {manifest.BuildingIcons.Count}");
        Assert.True(manifest.Direct.ContainsKey("topbar"));
        Assert.True(manifest.Direct.ContainsKey("pauseMenu"));
        Assert.True(manifest.Direct.ContainsKey("settingsBg"));
    }

    [Fact]
    public void UnityAudioCatalog_LoadsSoundBanksAndExplicitBuildCoordsWork()
    {
        var repo = FindRepoRoot();
        var aud = UnityAudioCatalog.Load(repo);
        Assert.True(aud.BankCount >= 25, $"Expected >= 25 real Unity audio banks, got {aud.BankCount}");
        Assert.True(aud.TotalClips >= 40, $"Expected >= 40 real Unity audio clips, got {aud.TotalClips}");
        Assert.True(aud.Banks.ContainsKey("gun.pistol"));
        Assert.True(aud.Banks.ContainsKey("melee.swing"));
        Assert.True(aud.Banks.ContainsKey("thunder.strike"));
        var sampleClip = aud.Banks["gun.pistol"][0];
        Assert.True(UnityAudioCatalog.TryResolveSafeAudioPath(repo, sampleClip, out var full, out var mime));
        Assert.True(File.Exists(full));
        Assert.Equal("audio/wav", mime);
        Assert.False(UnityAudioCatalog.TryResolveSafeAudioPath(repo, "Assets/02_Shared/Audio/../../AGENTS.md", out _, out _));

        // Explicit 3D Build Ghost coordinates + yawDeg preservation
        var cat = UnityAssetCatalogLoader.Load(repo);
        var host = new PlaytestHost("seed-1", 42, cat);
        var placeRes = host.ExecuteAction(new PlaytestActionRequest
        {
            Action = "build.place",
            Args = Args(new { pieceId = "wall", tier = 2, x = 123.5f, y = 4.2f, z = -77.5f, yawDeg = 45f, free = true })
        }, 0, 0, 0, 0, Array.Empty<PlaytestCombatTarget>(), null, null);
        Assert.True(placeRes.Ok, placeRes.Summary);
        var placed = Assert.Single(placeRes.State.Base.PlacedPieces);
        Assert.Equal(123.5f, placed.X, 1);
        Assert.Equal(-77.5f, placed.Z, 1);
        Assert.Equal(45f, placed.YawDeg, 1);
    }

    [Fact]
    public void SharedBuildingLibrary_GeneratesEmptyShellLod2ForAllLibraryBuildings()
    {
        var repo = FindRepoRoot();
        var stateDir = Path.Combine(@"A:\ZomberaTemp\ps-temp", "shells-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(stateDir);
        try
        {
            var opts = ZomberaOrchHub.Security.HubOptions.LoadOrCreate(repoRootOverride: repo, stateRootOverride: stateDir);
            var viewer = new ZomberaOrchHub.Services.WorldViewerService(opts);
            var packer = new ZomberaOrchHub.Services.WorldScenePacker(opts, viewer);
            var cat = packer.GetBuildingShellCatalog();
            Assert.True(cat.Ok);
            Assert.Equal("shared-building-library", cat.Source);
            Assert.True(cat.Count >= 95, $"Expected >= 95 shared-library empty-shell LOD2 buildings, got {cat.Count}");

            var house = Assert.Single(cat.Shells, s => s.Name == "house-r1e");
            Assert.True(house.Tiers.Count >= 1 && house.Roofs.Count >= 1 && house.Width > 5 && house.Height > 4);
            var stepped = Assert.Single(cat.Shells, s => s.Name == "apartment-stepped");
            Assert.True(stepped.Tiers.Count >= 2, "Stepped apartment should keep multiple stepped silhouette tiers");
            var sky = Assert.Single(cat.Shells, s => s.Name == "skyscraper");
            Assert.True(sky.GlassFacade && sky.Storeys >= 20);
        }
        finally { try { Directory.Delete(stateDir, true); } catch { } }
    }
}
