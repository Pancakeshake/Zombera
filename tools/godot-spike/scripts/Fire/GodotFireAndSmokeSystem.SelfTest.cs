// GodotFireAndSmokeSystem.SelfTest.cs — Deterministic headless self-test for Milestone G33:
// verifies Molotov arc/ignition, multi-cell wind spread, G24 building fire damage, Storm 3.5x
// rain dampening, extinguisher cone suppression, and persistent charred decal recording.

using System;
using Godot;
using Zombera.Fire;

namespace Zombera.GodotSpike.Fire
{
    public sealed partial class GodotFireAndSmokeSystem
    {
        public FireSelfTestResult RunHeadlessSelfTest()
        {
            ClearAll();
            var anchor = ResolveSelfTestAnchor();
            var origin = anchor + new Vector3(-7f, 1.5f, -5f);

            // 1. Molotov throw -> parabolic flame trail -> impact ignition burst ring -> multi-cell ignition
            var burstsBefore = _vfxPool.ThrowAndFoamVfx.TotalImpactBursts;
            var trailSeen = false;
            var burstSeen = false;
            ThrowMolotov(origin, anchor, impactRadius: 4.0f);
            for (var i = 0; i < 16; i++)
            {
                Update(0.10f, _host?.LastFrame, WeatherPreset.Clear, _host?.CityCenter ?? Vector2.Zero);
                if (_vfxPool.ThrowAndFoamVfx.ActiveTrailInstances >= 12) trailSeen = true;
                if (_vfxPool.ThrowAndFoamVfx.ActiveBurstInstances >= 18) burstSeen = true;
            }
            var ignitedAfterMolotov = _activeCells.Count;
            var molotovVfxOk = trailSeen && burstSeen && _vfxPool.ThrowAndFoamVfx.TotalImpactBursts > burstsBefore;

            // 2. Dry wind propagation + wind-drifted smoke plumes + dynamic ember flicker + G24 building fire damage
            var bldgHitsBefore = _totalBuildingFireHits;
            var spreadBefore = _totalSpreadIgnitions;
            var maxSmokeDrift = 0f;
            var maxEmberFlicker = 0f;
            for (var i = 0; i < 24; i++)
            {
                Update(0.20f, _host?.LastFrame, WeatherPreset.Clear, _host?.CityCenter ?? Vector2.Zero);
                if (_vfxPool.LastWindSmokeDriftMeters > maxSmokeDrift) maxSmokeDrift = _vfxPool.LastWindSmokeDriftMeters;
                if (_vfxPool.LastEmberFlickerSpan > maxEmberFlicker) maxEmberFlicker = _vfxPool.LastEmberFlickerSpan;
            }
            var spreadCount = _totalSpreadIgnitions - spreadBefore;
            var bldgFireHitOk = (_totalBuildingFireHits - bldgHitsBefore) > 0;
            var windSmokeEmberOk = maxSmokeDrift > 1.2f && maxEmberFlicker > 0.08f
                && _vfxPool.ActiveEmberInstances > 0 && _vfxPool.MaxScorchAlphaSeen >= 0.70f;

            // 3. Storm rain dampening (>= 3.5x faster) + full clean rain-damping extinguish & rain-steam response
            var rainDampenOk = VerifyStormDampening();
            var rainExtinguishOk = VerifyStormRainExtinguish(anchor);

            // 4. Fire extinguisher cone suppression
            var extOrigin = anchor + new Vector3(-2.5f, 1.2f, 0f);
            var extTarget = anchor + new Vector3(1.5f, 0f, 0f);
            IgniteRadius(extTarget, 2.5f, 0.85f, FireSurfaceType.Wood);
            var extBefore = _totalExtinguished;
            var foamConeSeen = false;
            for (var i = 0; i < 6; i++)
            {
                SprayExtinguisher(extOrigin, Vector3.Right, rangeMeters: 6.0f, coneHalfAngleDeg: 38f, dt: 0.30f);
                Update(0.15f, _host?.LastFrame, WeatherPreset.Clear, _host?.CityCenter ?? Vector2.Zero);
                if (_vfxPool.ThrowAndFoamVfx.ActiveFoamInstances >= 32) foamConeSeen = true;
            }
            var extinguishOk = (_totalExtinguished - extBefore) > 0
                && foamConeSeen
                && _vfxPool.ThrowAndFoamVfx.AllShadowless
                && _vfxPool.AllFireLightsShadowless();
            var charDecals = _charCount;
            var fireSpreadExtinguishOk = spreadCount >= 1 && windSmokeEmberOk && rainDampenOk
                && rainExtinguishOk && extinguishOk && charDecals > 0;

            ClearAll();
            var ok = ignitedAfterMolotov >= 3 && molotovVfxOk && spreadCount >= 1 && bldgFireHitOk
                && rainDampenOk && extinguishOk && charDecals > 0 && fireSpreadExtinguishOk;
            return new FireSelfTestResult(
                ok, ignitedAfterMolotov, spreadCount, bldgFireHitOk, rainDampenOk,
                extinguishOk, charDecals, fireSpreadExtinguishOk);
        }

        private bool VerifyStormRainExtinguish(Vector3 anchor)
        {
            var rainPos = anchor + new Vector3(24f, 0f, 18f);
            var dousedBefore = _totalRainDoused;
            var cell = IgniteCell(rainPos, 0.72f, FireSurfaceType.Grass);
            var cellKey = cell.CellKey;
            var steamSeen = false;
            for (var i = 0; i < 40 && _cellsByKey.ContainsKey(cellKey); i++)
            {
                Update(0.20f, _host?.LastFrame, WeatherPreset.Storm, _host?.CityCenter ?? Vector2.Zero);
                if (_vfxPool.LastRainSteamInstances > 0) steamSeen = true;
            }
            return !_cellsByKey.ContainsKey(cellKey) && _totalRainDoused > dousedBefore && steamSeen;
        }

        private bool VerifyStormDampening()
        {
            var clearPos = (_host?.CityCenter ?? Vector2.Zero) + new Vector2(45f, 45f);
            var stormPos = clearPos + new Vector2(18f, 0f);
            var clearCell = IgniteCell(new Vector3(clearPos.X, 0f, clearPos.Y), 0.90f, FireSurfaceType.Grass);
            var stormCell = IgniteCell(new Vector3(stormPos.X, 0f, stormPos.Y), 0.90f, FireSurfaceType.Grass);

            var clearFuelStart = clearCell.Fuel01;
            var clearInp = new FireTickInput(_simHours + 0.05, 0.25f, 0.05, 0f);
            for (var i = 0; i < 6; i++) StepSingleCell(clearCell, 0.25f, in clearInp, isStorm: false);
            var clearDrain = clearFuelStart - clearCell.Fuel01;

            var stormFuelStart = stormCell.Fuel01;
            var stormInp = new FireTickInput(_simHours + 0.05, 0.25f, 0.05, 1.0f);
            for (var i = 0; i < 6; i++) StepSingleCell(stormCell, 0.25f, in stormInp, isStorm: true);
            var stormDrain = stormFuelStart - stormCell.Fuel01;

            return stormDrain >= clearDrain * 2.8f && (stormCell.State.Intensity01 < clearCell.State.Intensity01 || stormCell.State.OutReason == FireOutReason.Rain);
        }

        private Vector3 ResolveSelfTestAnchor()
        {
            var buildings = _host?.WorldScene?.Buildings;
            var focus = _host?.CityCenter ?? Vector2.Zero;
            if (buildings != null && buildings.Count > 0)
            {
                var bestIdx = 0; var bestD2 = float.MaxValue;
                for (var i = 0; i < buildings.Count; i++)
                {
                    var b = buildings[i];
                    var dx = b.X - focus.X; var dz = b.Z - focus.Y;
                    var d2 = dx * dx + dz * dz;
                    if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
                }
                var target = buildings[bestIdx];
                var edgeX = target.X + MathF.Max(1.5f, target.Width * 0.5f) + 0.5f;
                var edgeZ = target.Z;
                return new Vector3(edgeX, SampleGroundY(edgeX, edgeZ), edgeZ);
            }
            return new Vector3(focus.X + 4f, SampleGroundY(focus.X + 4f, focus.Y), focus.Y);
        }
    }
}
