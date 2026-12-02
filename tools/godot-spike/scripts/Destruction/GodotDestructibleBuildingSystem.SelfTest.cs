// GodotDestructibleBuildingSystem.SelfTest.cs — Deterministic headless self-test for G24 + Lane L16:
// verifies on-demand proxy swap, zombie door breach, collider disable, structural collapse,
// pooled dust/rubble scatter, distant eviction, save round-trip, and layered 1..4 wood/metal
// window/door barricade boarding damage tiers with pooled wood-splinter debris (BarricadeTiersOk).

using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotDestructibleBuildingSystem
    {
        public DestructionSelfTestResult RunHeadlessSelfTest()
        {
            var bldgs = _scene?.Buildings;
            var bootProxies = _activeProxies.Count;
            if (bldgs == null || bldgs.Count == 0)
                return new DestructionSelfTestResult(false, 0, bootProxies, false, false, false, false, 0, false, false, false);

            var targetIdx = FindNearestBuildingIndex(_host?.CityCenter ?? Vector2.Zero);
            var doorEv = DamageBuildingByIndex(targetIdx, StructuralPartKind.DoorEntry, 500f, BuildingDamageSource.ZombieMelee);
            var zombieBreached = doorEv.HasValue && doorEv.Value.PartBreached && _activeProxies.Count == 1;
            var colDisabled = _activeProxies.TryGetValue(targetIdx, out var proxy) && proxy.IsColliderDisabled(StructuralPartKind.DoorEntry);

            DamageBuildingByIndex(targetIdx, StructuralPartKind.WallNorth, 1500f, BuildingDamageSource.Explosive);
            DamageBuildingByIndex(targetIdx, StructuralPartKind.WallSouth, 1500f, BuildingDamageSource.Explosive);
            var collapseEv = DamageBuildingByIndex(targetIdx, StructuralPartKind.WallEast, 1500f, BuildingDamageSource.Explosive);
            var hasSt = _states.TryGetValue(targetIdx, out var st);
            var collapseOk = collapseEv.HasValue && collapseEv.Value.BuildingCollapsed
                && hasSt && st.IsFullyCollapsed && proxy.IsColliderDisabled(StructuralPartKind.Roof);

            for (var s = 0; s < 40; s++)
            {
                proxy.TickDebris(0.15f);
                _dustRubbleVfx.Update(0.08f);
            }
            var dustAndRubbleOk = _dustRubbleVfx.MaxDustRadiusSeen > 2.2f
                && _dustRubbleVfx.ActiveRubbleChunkCount >= 24
                && _dustRubbleVfx.SettledRubbleChunkCount >= 16;

            var farFocus = hasSt ? new Vector2(st.WorldX + 500f, st.WorldZ + 500f) : new Vector2(500f, 500f);
            var evicted = EvictDistantCollapsedProxies(farFocus, EvictDistanceSq);
            var evictOk = evicted == 1 && _activeProxies.Count == 0 && _rubbleIndices.Count == 1;

            var saved = CaptureSaveStates();
            ClearAllDestruction();
            RestoreSaveStates(saved);
            var saveOk = _states.TryGetValue(targetIdx, out var restored) && restored.IsFullyCollapsed && restored.CollapsedWallCount == 4;

            ClearAllDestruction();
            var barricadeTiersOk = VerifyBarricadeTiers(targetIdx);
            ClearAllDestruction();

            var ok = bootProxies == 0 && zombieBreached && colDisabled && collapseOk && evictOk
                && saveOk && dustAndRubbleOk && barricadeTiersOk;
            return new DestructionSelfTestResult(
                ok, bldgs.Count, bootProxies, zombieBreached, colDisabled, collapseOk,
                evictOk, 1, saveOk, dustAndRubbleOk, barricadeTiersOk);
        }

        private bool VerifyBarricadeTiers(int buildingIdx)
        {
            var woodId = BoardBuildingOpening(buildingIdx, BarricadeOpeningKind.WindowWest, 4, BarricadeMaterialKind.WoodPlank);
            var metalId = BoardBuildingOpening(buildingIdx, BarricadeOpeningKind.DoorEntry, 4, BarricadeMaterialKind.ReinforcedMetal);
            if (woodId < 0 || metalId < 0) return false;

            var initVisOk = _barricades.ActiveWoodPlankInstances == 4
                && _barricades.ActiveMetalPlankInstances == 4
                && _barricades.ActiveFastenerInstances >= 32
                && _barricades.AllVfxShadowless;
            var initStatusOk = _barricades.TryGetBarricadeStatus(woodId, out var initPlanks, out var initStage, out var initColDis, out _)
                && initPlanks == 4 && initStage == BarricadeDamageStage.Intact && !initColDis;

            // Step wood barricade through Chipped -> Splintered -> 3 -> 2 -> 1 -> 0 (Breached) via zombie siege blows.
            var chipRes = DamageBuildingBarricade(woodId, 18f, BuildingDamageSource.ZombieMelee);
            var splinterRes = DamageBuildingBarricade(woodId, 14f, BuildingDamageSource.ZombieMelee);
            var stagesOk = chipRes.RemainingPlanks == 4 && chipRes.OuterPlankStage == BarricadeDamageStage.Chipped && chipRes.SplintersSpawned >= 4
                && splinterRes.RemainingPlanks == 4 && splinterRes.OuterPlankStage == BarricadeDamageStage.Splintered && splinterRes.SplintersSpawned >= 6;

            var seenTier3 = false; var seenTier2 = false; var seenTier1 = false;
            var woodHitsToBreak = 2;
            var breachedWood = false;
            for (var i = 0; i < 16 && !breachedWood; i++)
            {
                var r = DamageBuildingBarricade(woodId, 20f, BuildingDamageSource.ZombieMelee);
                woodHitsToBreak++;
                if (r.RemainingPlanks == 3) seenTier3 = true;
                if (r.RemainingPlanks == 2) seenTier2 = true;
                if (r.RemainingPlanks == 1) seenTier1 = true;
                breachedWood = r.Breached;
            }
            var woodColOff = _barricades.TryGetBarricadeStatus(woodId, out var remWood, out _, out var woodDis, out _)
                && remWood == 0 && woodDis && _barricades.ActiveWoodPlankInstances == 0;

            // Verify metal barricade resists zombie melee much longer than wood before breaching.
            var metalHitsToBreak = 0;
            var breachedMetal = false;
            for (var i = 0; i < 40 && !breachedMetal; i++)
            {
                var r = DamageBuildingBarricade(metalId, 20f, BuildingDamageSource.ZombieMelee);
                metalHitsToBreak++;
                breachedMetal = r.Breached;
            }
            var metalTougherOk = breachedMetal && metalHitsToBreak > woodHitsToBreak * 2;

            // Tick pooled splinters & sawdust until debris settles cleanly.
            for (var s = 0; s < 36; s++)
            {
                _barricades.Update(0.08f);
                _dustRubbleVfx.Update(0.08f);
            }
            var splintersOk = _barricades.TotalSplintersSpawned >= 60
                && _barricades.ActiveSplinterCount >= 40
                && _barricades.SettledSplinterCount >= 24;

            return initVisOk && initStatusOk && stagesOk && seenTier3 && seenTier2 && seenTier1
                && breachedWood && woodColOff && metalTougherOk && splintersOk;
        }
    }
}
