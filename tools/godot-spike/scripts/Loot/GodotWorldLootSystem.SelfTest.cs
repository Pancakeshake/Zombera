// GodotWorldLootSystem.SelfTest.cs — Milestone G27 / L17 headless verification self-test &
// district/interior seeding helpers for GodotWorldLootSystem (proves <=2.6m context range,
// outdoor vs indoor containment, priority take-all, and district-authentic loot tables).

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
        int CorpseGarments, bool TakeTransferOk, bool TheftOk, bool SaveRoundTripOk,
        bool VisualsOk = true, bool LootContextRangeOk = true,
        bool RoomScopedAreaLootOk = true, bool ScavengingTimerScalingOk = true, bool ContextMenuOptionsOk = true)
    {
        public string FormatSmokeLine() =>
            $"[LootSystem] SelfTest={(Ok ? "PASS" : "FAIL")} Tables={Tables} Containers={ContainersTested} " +
            $"ItemsRolled={ItemsRolled} CorpseGarments={CorpseGarments} TakeTransferOk={TakeTransferOk} " +
            $"TheftOk={TheftOk} SaveRoundTripOk={SaveRoundTripOk} VisualsOk={VisualsOk} LootContextRangeOk={LootContextRangeOk} " +
            $"RoomScopedAreaLootOk={RoomScopedAreaLootOk} ScavengingTimerScalingOk={ScavengingTimerScalingOk} ContextMenuOptionsOk={ContextMenuOptionsOk}";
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

            var (allRolled, totalItems, corpseGarments, specsCount) = VerifyCoreLootTables(cat, ids, factory, tables);
            var (takeTransferOk, testCorpse) = VerifyTakeAndQuickTransfer();
            var theftOk = VerifyTheftRules();
            var (saveRoundTripOk, visualsOk, testCrate) = VerifySaveRoundTripAndVisuals(testCorpse);
            var lootContextRangeOk = VerifyContextRangePriorityAndDistrictLoot(cat, ids, factory, tables);
            var roomScopedAreaLootOk = VerifyRoomScopedAreaLoot(factory);
            var scavengingTimerScalingOk = VerifyScavengingTimerScaling();
            var contextMenuOptionsOk = VerifyContextMenuOptions();

            RemoveContainer(testCorpse.Id);
            RemoveContainer(testCrate.Id);

            var ok = allRolled && corpseGarments >= 2 && takeTransferOk && theftOk
                && saveRoundTripOk && visualsOk && lootContextRangeOk
                && roomScopedAreaLootOk && scavengingTimerScalingOk && contextMenuOptionsOk;
            return new LootSelfTestResult(
                ok, tables.Count, specsCount, totalItems, corpseGarments,
                takeTransferOk, theftOk, saveRoundTripOk, visualsOk, lootContextRangeOk,
                roomScopedAreaLootOk, scavengingTimerScalingOk, contextMenuOptionsOk);
        }

        private static (bool AllRolled, int TotalItems, int CorpseGarments, int SpecsCount) VerifyCoreLootTables(
            ItemCatalog cat, ItemInstanceIdAllocator ids, ItemFactory factory, LootTableSet tables)
        {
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
            return (allRolled, totalItems, corpseGarments, specs.Length);
        }

        private (bool Ok, WorldLootContainer Corpse) VerifyTakeAndQuickTransfer()
        {
            var testCorpse = SpawnCorpseLoot(999901, Vector3.Zero, isMilitary: true, ownerDeadOrTurned: true);
            EnsureGenerated(testCorpse);
            var preCount = testCorpse.Container.Contents.Count;
            var tookOne = preCount > 0 && TakeItem(testCorpse.Id, 0, out _);
            var tookRest = QuickTransferAll(testCorpse.Id, out _);
            var ok = preCount >= 2 && tookOne && tookRest >= 1
                && testCorpse.Container.Contents.Count == 0 && OpenContainer == null;
            return (ok, testCorpse);
        }

        private static bool VerifyTheftRules() =>
            !TheftRules.Decide(ItemOwner.Player, false).IsTheft
            && !TheftRules.Decide(ItemOwner.Household("house:7"), residentsAllDeadOrTurned: true).IsTheft
            && TheftRules.Decide(ItemOwner.Faction("traders"), false).IsTheft
            && !LootTheftRules.Decide(42, "", ownerDeadOrTurned: true).IsTheft
            && LootTheftRules.Decide(42, "", ownerDeadOrTurned: false).IsTheft;

        private (bool SaveOk, bool VisualsOk, WorldLootContainer Crate) VerifySaveRoundTripAndVisuals(WorldLootContainer testCorpse)
        {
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
            var saveOk = testCorpse.Container.Contents.Count == 0
                && testCrate.Container.Contents.Count == expectedRemaining && expectedRemaining > 0;

            var visPos = new Vector3(4f, 0f, 4f);
            _visuals.Update(0.05f, visPos, _containers, openContainerId: null, playerBuildingIndex: -1);
            var closedOk = _visuals.VisibleRimCount > 0 && _visuals.ShimmeringUnopenedCount > 0
                && _visuals.GetLidAngleRad(testCrate.Id) < 0.10f;
            OpenContainerById(testCrate.Id);
            for (var s = 0; s < 10; s++) _visuals.Update(0.06f, visPos, _containers, _openContainerId, playerBuildingIndex: -1);
            var lidOpenedOk = _visuals.GetLidAngleRad(testCrate.Id) > 0.90f
                && GodotLootContainerVisuals.ClassifyRarity(testCrate) == LootVisualRarity.Standard;
            CloseOpenContainer();
            var visualsOk = _host == null || (closedOk && lidOpenedOk);
            return (saveOk, visualsOk, testCrate);
        }

        private bool VerifyContextRangePriorityAndDistrictLoot(
            ItemCatalog cat, ItemInstanceIdAllocator ids, ItemFactory factory, LootTableSet tables)
        {
            var anchor = new Vector3(9500f, 0f, 9500f);
            var cFar = RegisterContainer("st_ctx_far", "Far Crate", ContainerKind.Crate, "stockroom", "warehouse",
                anchor + new Vector3(2.85f, 0f, 0f), -1, ItemOwner.None, TheftDecision.NotTheft);
            var cIndoor = RegisterContainer("st_ctx_indoor", "Indoor Pharmacy", ContainerKind.MedicineCabinet, "clinic", "clinic",
                anchor + new Vector3(1.2f, 0f, 0f), 42, ItemOwner.None, TheftDecision.NotTheft);
            var cEmptyNear = RegisterContainer("st_ctx_empty", "Empty Box", ContainerKind.Crate, "stockroom", "warehouse",
                anchor + new Vector3(0.7f, 0f, 0f), -1, ItemOwner.None, TheftDecision.NotTheft);
            cEmptyNear.LootGenerated = true; // empty container closer than full crate
            var cFullNear = RegisterContainer("st_ctx_full", "Fresh Crate", ContainerKind.Crate, "stockroom", "warehouse",
                anchor + new Vector3(2.1f, 0f, 0f), -1, ItemOwner.None, TheftDecision.NotTheft);
            cFullNear.LootGenerated = true;
            cFullNear.Container.TryAdd(factory.Create("med_bandage", 1), out _);

            var farRejected = !IsContainerContextReachable(cFar, anchor, 5.0f, playerBuildingIndex: -1, includeEmpty: true);
            var indoorBlockedOutside = !IsContainerContextReachable(cIndoor, anchor, DefaultInteractRadiusM, playerBuildingIndex: -1, includeEmpty: false);
            var indoorAllowedInside = IsContainerContextReachable(cIndoor, anchor, DefaultInteractRadiusM, playerBuildingIndex: 42, includeEmpty: false);
            var priorityPickedNonEmpty = FindNearestContextContainer(anchor, DefaultInteractRadiusM, playerBuildingIndex: -1, includeEmpty: false)?.Id == cFullNear.Id;

            QuickTransferAll(cFullNear.Id, out _);
            var emptiedNoLongerPrompted = FindNearestContextContainer(anchor, DefaultInteractRadiusM, playerBuildingIndex: -1, includeEmpty: false) == null;

            RemoveContainer(cFar.Id);
            RemoveContainer(cIndoor.Id);
            RemoveContainer(cEmptyNear.Id);
            RemoveContainer(cFullNear.Id);

            // District-authentic classification & roll verification
            var hospSpec = GodotLootTableCatalog.ClassifyBuildingFallback("hospital");
            var gunSpec = GodotLootTableCatalog.ClassifyBuildingFallback("gun_store");
            var mktSpec = GodotLootTableCatalog.ClassifyBuildingFallback("supermarket");
            var hwSpec = GodotLootTableCatalog.ClassifyBuildingFallback("hardware_store");
            var houseSpec = GodotLootTableCatalog.ClassifyBuildingFallback("residential");
            var districtSpecsOk = hospSpec.Kind == ContainerKind.MedicineCabinet
                && gunSpec.Kind == ContainerKind.Locker
                && mktSpec.Kind == ContainerKind.Pantry
                && hwSpec.Kind == ContainerKind.Workbench
                && houseSpec.Kind == ContainerKind.KitchenCupboard;

            var hospHasMed = RollDistrictHasTag(cat, ids, factory, tables, hospSpec, "st_d_hosp", "medical");
            var gunHasArms = RollDistrictHasTag(cat, ids, factory, tables, gunSpec, "st_d_gun", "ammo", "firearm");
            var mktHasFood = RollDistrictHasTag(cat, ids, factory, tables, mktSpec, "st_d_mkt", "grocery", "food");
            var hwHasTools = RollDistrictHasTag(cat, ids, factory, tables, hwSpec, "st_d_hw", "tool", "hardware");

            return farRejected && indoorBlockedOutside && indoorAllowedInside
                && priorityPickedNonEmpty && emptiedNoLongerPrompted
                && districtSpecsOk && hospHasMed && gunHasArms && mktHasFood && hwHasTools;
        }

        private bool VerifyRoomScopedAreaLoot(ItemFactory factory)
        {
            var prevOverride = SameRoomPredicateOverride;
            var roomA1 = RegisterContainer("st_area_a1", "Kitchen Cupboard", ContainerKind.KitchenCupboard, "kitchen", "house-two-storey",
                new Vector3(9601.0f, 0f, 9600.0f), 77, ItemOwner.None, TheftDecision.NotTheft);
            var roomA2 = RegisterContainer("st_area_a2", "Pantry Shelf", ContainerKind.Pantry, "kitchen", "house-two-storey",
                new Vector3(9602.5f, 0f, 9600.5f), 77, ItemOwner.None, TheftDecision.NotTheft);
            var roomB1 = RegisterContainer("st_area_b1", "Bedroom Dresser", ContainerKind.Crate, "bedroom", "house-two-storey",
                new Vector3(9604.6f, 0f, 9600.0f), 77, ItemOwner.None, TheftDecision.NotTheft);

            roomA1.LootGenerated = true; roomA1.Container.TryAdd(factory.Create("med_bandage", 1), out _);
            roomA2.LootGenerated = true; roomA2.Container.TryAdd(factory.Create("canned_food", 2), out _);
            roomB1.LootGenerated = true; roomB1.Container.TryAdd(factory.Create("med_bandage", 1), out _);

            try
            {
                // Solid partition wall at X = 9604.0 separates Room A (X < 9604) from Room B (X >= 9604).
                SameRoomPredicateOverride = (ax, _, bx, _) => (ax < 9604.0f) == (bx < 9604.0f);
                var playerRoomA = new Vector3(9603.4f, 0f, 9600.0f);

                var nearest = FindNearestContextContainer(playerRoomA, DefaultInteractRadiusM, playerBuildingIndex: 77, includeEmpty: false);
                var crossWallBlocked = nearest != null && nearest.Id != roomB1.Id;

                var collected = new List<WorldLootContainer>(4);
                var count = CollectRoomAreaLootContainers(playerRoomA, collected, playerBuildingIndexOverride: 77, includeEmpty: false);
                var hasA1 = false; var hasA2 = false; var hasB1 = false;
                for (var i = 0; i < collected.Count; i++)
                {
                    if (collected[i].Id == roomA1.Id) hasA1 = true;
                    if (collected[i].Id == roomA2.Id) hasA2 = true;
                    if (collected[i].Id == roomB1.Id) hasB1 = true;
                }

                var session = OpenAreaLootSession(collected, playerRoomA, scavengingLevel: 12);
                var sessionCountOk = session != null && session.Containers.Count == 2 && session.Items.Count == 2;
                var taken = TakeAllFromAreaLoot(out _);
                var roomBIntact = roomB1.Container.Contents.Count == 1;
                var roomAEmptied = roomA1.Container.Contents.Count == 0 && roomA2.Container.Contents.Count == 0;
                return crossWallBlocked && count == 2 && hasA1 && hasA2 && !hasB1
                    && sessionCountOk && taken == 2 && roomAEmptied && roomBIntact;
            }
            finally
            {
                SameRoomPredicateOverride = prevOverride;
                CloseAreaLootSession();
                RemoveContainer(roomA1.Id);
                RemoveContainer(roomA2.Id);
                RemoveContainer(roomB1.Id);
            }
        }

        private static bool VerifyScavengingTimerScaling()
        {
            var tLv1 = ComputeAreaLootDurationSec(3, 1);
            var tLv10 = ComputeAreaLootDurationSec(3, 10);
            var tLv40 = ComputeAreaLootDurationSec(3, 40);
            var tLv50 = ComputeAreaLootDurationSec(3, 50);
            var tSingleLv1 = ComputeAreaLootDurationSec(1, 1);
            var tSingleLv40 = ComputeAreaLootDurationSec(1, 40);
            var tClampedMax = ComputeAreaLootDurationSec(40, 1);
            return tLv40 < tLv10 && tLv10 < tLv1 && tLv50 < tLv40
                && tSingleLv40 < tSingleLv1 && tSingleLv40 >= 0.65f && tClampedMax <= 8.5f;
        }

        private static bool VerifyContextMenuOptions()
        {
            var opts = new List<InteractableActionOption>(4);

            var winIntact = new InteractableTarget { Kind = InteractableKind.Window, WindowState = EnterableWindowState.Intact };
            GodotInteractableContextSystem.BuildOptionsForTarget(in winIntact, 1, 4, true, opts);
            var winIntactOk = HasOption(opts, InteractableActionId.WindowToggleOpen, "Open")
                && HasOption(opts, InteractableActionId.WindowBreak, "Break")
                && HasOption(opts, InteractableActionId.WindowBarricade, "Barricade");

            var winOpen = new InteractableTarget { Kind = InteractableKind.Window, WindowState = EnterableWindowState.Open };
            GodotInteractableContextSystem.BuildOptionsForTarget(in winOpen, 1, 4, true, opts);
            var winOpenOk = HasOption(opts, InteractableActionId.WindowToggleOpen, "Close")
                && HasOption(opts, InteractableActionId.WindowClimbThrough, "Climb");

            var doorClosed = new InteractableTarget { Kind = InteractableKind.Door, DoorIsOpen = false, DoorState = EnterableDoorState.Closed };
            GodotInteractableContextSystem.BuildOptionsForTarget(in doorClosed, 1, 4, true, opts);
            var doorClosedOk = HasOption(opts, InteractableActionId.DoorToggleOpen, "Open")
                && HasOption(opts, InteractableActionId.DoorToggleLock, "Lock")
                && HasOption(opts, InteractableActionId.DoorBarricade, "Barricade");

            var doorOpen = new InteractableTarget { Kind = InteractableKind.Door, DoorIsInterior = true, DoorIsOpen = true };
            GodotInteractableContextSystem.BuildOptionsForTarget(in doorOpen, 1, 4, true, opts);
            var doorOpenOk = HasOption(opts, InteractableActionId.DoorToggleOpen, "Close");

            var container = new InteractableTarget { Kind = InteractableKind.LootContainer, DisplayName = "Kitchen Cupboard" };
            GodotInteractableContextSystem.BuildOptionsForTarget(in container, 3, 4, true, opts);
            var containerOk = HasOption(opts, InteractableActionId.LootSingle, "Loot Kitchen Cupboard")
                && HasOption(opts, InteractableActionId.LootAreaRoom, "Area Loot Room");

            return winIntactOk && winOpenOk && doorClosedOk && doorOpenOk && containerOk;
        }

        private static bool HasOption(List<InteractableActionOption> opts, InteractableActionId id, string labelContains)
        {
            for (var i = 0; i < opts.Count; i++)
                if (opts[i].ActionId == id && opts[i].Label.Contains(labelContains, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        private static bool RollDistrictHasTag(
            ItemCatalog cat, ItemInstanceIdAllocator ids, ItemFactory factory, LootTableSet tables,
            LootContainerSpec spec, string id, params string[] expectedTags)
        {
            var c = new ItemContainer(id, ItemOwner.None, new WeightCapacity(() => 120f), ids, cat);
            var ctx = new LootRollContext(id, spec.Kind, spec.RoomType, "", spec.ArchetypeKey, OutbreakStage.Outbreak, 2, 4242u);
            ContainerLootGenerator.Generate(c, in ctx, tables, factory, null);
            for (var i = 0; i < c.Contents.Count; i++)
            {
                if (!cat.TryGet(c.Contents[i].DefId, out var def)) continue;
                for (var t = 0; t < expectedTags.Length; t++)
                    if (def.HasTag(expectedTags[t])) return true;
            }
            return false;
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
