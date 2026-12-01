// GodotWorldLootSystem.SelfTest.cs — Milestone G27 headless verification self-test &
// district/interior seeding helpers for GodotWorldLootSystem.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using Zombera.Economy;
using Zombera.Inventory;

namespace Zombera.GodotSpike
{
    public sealed record LootSelfTestResult(
        bool Ok, int Tables, int ContainersTested, int ItemsRolled,
        int CorpseGarments, bool TakeTransferOk, bool TheftOk, bool SaveRoundTripOk, bool VisualsOk = true)
    {
        public string FormatSmokeLine() =>
            $"[LootSystem] SelfTest={(Ok ? "PASS" : "FAIL")} Tables={Tables} Containers={ContainersTested} " +
            $"ItemsRolled={ItemsRolled} CorpseGarments={CorpseGarments} TakeTransferOk={TakeTransferOk} " +
            $"TheftOk={TheftOk} SaveRoundTripOk={SaveRoundTripOk} VisualsOk={VisualsOk}";
    }

    public sealed partial class GodotWorldLootSystem
    {
        public LootSelfTestResult RunHeadlessSelfTest()
        {
            var cat = new ItemCatalog(Array.Empty<ItemDef>());
            GodotLootTableCatalog.EnsureLootItemsRegistered(cat);
            var ids = new ItemInstanceIdAllocator(1000);
            var factory = new ItemFactory(cat, ids);
            var tables = GodotLootTableCatalog.BuildLootTableSet();

            var specs = new (string Id, ContainerKind Kind, string Room, string Arch)[]
            {
                ("st_market", ContainerKind.Pantry, "retail", "corner-shop"),
                ("st_pharmacy", ContainerKind.MedicineCabinet, "clinic", "clinic"),
                ("st_hardware", ContainerKind.Workbench, "workshop", "workshop"),
                ("st_office", ContainerKind.Desk, "office", "office"),
                ("st_home", ContainerKind.KitchenCupboard, "residential", "house-two-storey"),
                ("st_corpse", ContainerKind.Corpse, "corpse", "police")
            };

            var totalItems = 0;
            var allRolled = true;
            var corpseGarments = 0;
            for (var i = 0; i < specs.Length; i++)
            {
                var sp = specs[i];
                var c = new ItemContainer(sp.Id, ItemOwner.None, new WeightCapacity(() => 120f), ids, cat);
                var ctx = new LootRollContext(sp.Id, sp.Kind, sp.Room, "", sp.Arch, OutbreakStage.Outbreak, 2, 1337u);
                ContainerLootGenerator.Generate(c, in ctx, tables, factory, null);
                if (sp.Kind == ContainerKind.Corpse)
                {
                    var gIds = new List<string>(4);
                    CorpseLootPlanner.CopyGarmentDefIds(cat, GodotLootTableCatalog.BuildCorpseOutfit(true), c.Contents, gIds);
                    for (var g = 0; g < gIds.Count; g++)
                        if (c.TryAdd(factory.Create(gIds[g], 1), out _)) corpseGarments++;
                }
                if (c.Contents.Count == 0) allRolled = false;
                totalItems += c.Contents.Count;
            }

            // Prove TakeItem & TakeAll transfer into live GameSimWorldHost and empty the container.
            var testCorpse = SpawnCorpseLoot(999901, Vector3.Zero, isMilitary: true, ownerDeadOrTurned: true);
            EnsureGenerated(testCorpse);
            var preCount = testCorpse.Container.Contents.Count;
            var tookOne = preCount > 0 && TakeItem(testCorpse.Id, 0, out _);
            var tookRest = TakeAll(testCorpse.Id, out _);
            var takeTransferOk = preCount >= 2 && tookOne && tookRest >= 1 && testCorpse.Container.Contents.Count == 0;

            // Prove Tier-1 TheftRules + LootTheftRules across owned, abandoned, faction-owned, dead & live victims.
            var theftOk = !TheftRules.Decide(ItemOwner.Player, false).IsTheft
                && !TheftRules.Decide(ItemOwner.Household("house:7"), residentsAllDeadOrTurned: true).IsTheft
                && TheftRules.Decide(ItemOwner.Faction("traders"), false).IsTheft
                && !LootTheftRules.Decide(42, "", ownerDeadOrTurned: true).IsTheft
                && LootTheftRules.Decide(42, "", ownerDeadOrTurned: false).IsTheft;

            // Prove LootContainerSaveDataV1 JSON roundtrip preserves emptied AND partial containers without re-rolling.
            var testCrate = RegisterContainer(
                "st_roundtrip_crate", "SelfTest Crate", ContainerKind.Crate, "stockroom", "warehouse",
                new Vector3(4f, 0f, 4f), -1, ItemOwner.None, TheftDecision.NotTheft);
            EnsureGenerated(testCrate);
            if (testCrate.Container.Contents.Count > 1) TakeItem(testCrate.Id, 0, out _);
            var expectedRemaining = testCrate.Container.Contents.Count;

            var jsonOpts = new JsonSerializerOptions { IncludeFields = true };
            var serialized = JsonSerializer.Serialize(CaptureSaveData(), jsonOpts);
            var restoredList = JsonSerializer.Deserialize<List<LootContainerSaveDataV1>>(serialized, jsonOpts);
            testCrate.Container.TryAdd(_factory.Create("nails", 5), out _);
            testCorpse.Container.TryAdd(_factory.Create("canned_food", 2), out _);
            RestoreSaveData(restoredList);
            EnsureGenerated(testCorpse);
            var saveRoundTripOk = testCorpse.Container.Contents.Count == 0
                && testCrate.Container.Contents.Count == expectedRemaining && expectedRemaining > 0;

            // Prove grounded rarity rim shimmer + hinged lid-open state visual feedback on nearby containers.
            var visPos = new Vector3(4f, 0f, 4f);
            _visuals.Update(0.05f, visPos, _containers, openContainerId: null);
            var closedOk = _visuals.VisibleRimCount > 0 && _visuals.ShimmeringUnopenedCount > 0 && _visuals.GetLidAngleRad(testCrate.Id) < 0.10f;
            OpenContainerById(testCrate.Id);
            for (var s = 0; s < 10; s++) _visuals.Update(0.06f, visPos, _containers, _openContainerId);
            var lidOpenedOk = _visuals.GetLidAngleRad(testCrate.Id) > 0.90f
                && GodotLootContainerVisuals.ClassifyRarity(testCrate) == LootVisualRarity.Standard;
            CloseOpenContainer();
            var visualsOk = closedOk && lidOpenedOk;

            RemoveContainer(testCorpse.Id);
            RemoveContainer(testCrate.Id);

            var ok = allRolled && corpseGarments >= 2 && takeTransferOk && theftOk && saveRoundTripOk && visualsOk;
            return new LootSelfTestResult(ok, tables.Count, specs.Length, totalItems, corpseGarments, takeTransferOk, theftOk, saveRoundTripOk, visualsOk);
        }

        private void SeedRoadsideAndDistrictContainers()
        {
            var center = _host?.CityCenter ?? Vector2.Zero;
            var terrain = _host?.WorldScene?.Terrain;
            var y0 = terrain?.Sample(center.X + 2.2f, center.Y + 1.4f) ?? 0f;
            RegisterContainer(
                "world:alley_crate_01", "Roadside Supply Crate", ContainerKind.Crate, "stockroom", "warehouse",
                new Vector3(center.X + 2.2f, y0, center.Y + 1.4f), -1, ItemOwner.None, TheftDecision.NotTheft);

            var y1 = terrain?.Sample(center.X - 4.5f, center.Y + 3.2f) ?? 0f;
            RegisterContainer(
                "world:clinic_locker_01", "Emergency First-Aid Cache", ContainerKind.MedicineCabinet, "clinic", "clinic",
                new Vector3(center.X - 4.5f, y1, center.Y + 3.2f), -1, ItemOwner.None, TheftDecision.NotTheft);

            var y2 = terrain?.Sample(center.X + 5.8f, center.Y - 3.6f) ?? 0f;
            var shopOwner = ItemOwner.Faction("traders");
            RegisterContainer(
                "world:trader_crate_01", "Trader Supply Locker", ContainerKind.Pantry, "retail", "corner-shop",
                new Vector3(center.X + 5.8f, y2, center.Y - 3.6f), -1, shopOwner, TheftRules.Decide(shopOwner, false));

            var bldgs = _host?.WorldScene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return;
            var seeded = 0;
            for (var i = 0; i < bldgs.Count && seeded < 16; i++)
            {
                var b = bldgs[i];
                var dx = b.X - center.X; var dz = b.Z - center.Y;
                if (dx * dx + dz * dz > 140f * 140f) continue;
                var spec = GodotLootTableCatalog.ClassifyBuildingFallback(b.Use);
                var by = terrain?.Sample(b.X, b.Z) ?? 0f;
                var (owner, theft) = EvaluateBuildingOwnership(i, spec.IsShopOwned);
                RegisterContainer(
                    $"bldg:{i}:main_cache", spec.DisplayName, spec.Kind, spec.RoomType, spec.ArchetypeKey,
                    new Vector3(b.X, by, b.Z), i, owner, theft);
                seeded++;
            }
        }
    }
}
