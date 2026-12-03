// GodotLivingStreetscapeSystem.PropClusters.cs — Real 3D Orch Prop & Urban Pack exterior
// dressing (MultiMesh-batched, Y=0 grounded, tight-AABB distance-culled, strictly road-,
// driveway-, and building-clearance guarded) plus batched architectural street furniture
// (fire hydrants, mailboxes, bus stop shelters, park benches & porch furniture).
// Strict compliance: CastShadow = Off, .SrgbToLinear() inline on every SetInstanceColor call.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotLivingStreetscapeSystem
    {
        private static readonly string[] DumpsterGlbs = { "road_props/sm_skip.glb" };
        private static readonly string[] TrashCanGlbs = { "road_props/sm_trashcanbase.glb", "road_props/sm_trashbinbase.glb" };
        private static readonly string[] TrashBinGlbs = { "road_props/sm_trashbinbase.glb", "road_props/sm_trashcanbase.glb" };
        private static readonly string[] RoadblockGlbs = { "road_props/sm_roadblock01.glb", "road_props/sm_roadblock02.glb" };
        private static readonly string[] BarrierAltGlbs = { "road_props/sm_roadblock02.glb", "road_props/sm_roadblock01.glb" };
        private static readonly string[] TrafficConeGlbs = { "road_props/sm_trafficcone.glb", "road_props/sm_trafficconestacked.glb" };
        private static readonly string[] UtilityBoxGlbs = { "nyc_buildings/sm_hvac_small.glb", "nyc_buildings/sm_ac_d.glb" };
        private static readonly string[] PropPackCrateGlbs = { "HandToolsPack/Crate_GameReady_LODs.glb" };
        private static readonly string[] WoodBoxGlbs = { "road_props/sm_woodboxbase.glb", "nyc_buildings/sm_cardboardboxes.glb" };
        private static readonly string[] AlleyBoxGlbs = { "nyc_buildings/sm_cardboardboxes.glb", "post_apoc/sm_pallets_storage.glb" };
        private static readonly string[] ContainerGlbs = { "containers/ship_container_orange.glb", "containers/ship_container_blue.glb", "containers/ship_container_red.glb" };
        private static readonly string[] FloodlightGlbs = { "post_apoc/sm_floodlight.glb" };
        private static readonly string[] FenceGlbs = { "post_apoc/sm_fence_modular_a.glb" };
        private static readonly string[] PoiShelterGlbs = { "post_apoc/sm_living_quarters_container_e.glb" };
        private static readonly string[] CampPropGlbs = { "post_apoc/sm_clothesline_a.glb", "road_props/sm_canister.glb" };
        private static readonly string[] TireStackGlbs = { "road_props/sm_tirestacked01.glb", "road_props/sm_tire.glb" };

        private static readonly Color ColHydrantRed = new(0.84f, 0.16f, 0.14f);
        private static readonly Color ColHydrantCap = new(0.88f, 0.88f, 0.86f);
        private static readonly Color ColMailboxBlue = new(0.16f, 0.34f, 0.62f);
        private static readonly Color ColMailboxPost = new(0.32f, 0.24f, 0.16f);
        private static readonly Color ColBusFrame = new(0.24f, 0.28f, 0.32f);
        private static readonly Color ColBusGlass = new(0.56f, 0.68f, 0.74f);
        private static readonly Color ColBenchWood = new(0.48f, 0.32f, 0.19f);
        private static readonly Color ColBenchIron = new(0.16f, 0.17f, 0.19f);

        private readonly struct PropSlot
        {
            public readonly Vector2 PrefXZ, PushDir;
            public readonly float YawRad;
            public PropSlot(Vector2 prefXZ, Vector2 pushDir, float yawRad) { PrefXZ = prefXZ; PushDir = pushDir; YawRad = yawRad; }
        }

        private void PopulateRealExteriorPropClusters()
        {
            RealPackPropInstances = 0;
            RealGlbBatchesCount = 0;
            StreetFurnitureCount = 0;
            if (_root == null) return;

            var slots = new List<PropSlot>(48);
            var placed = new List<(Vector2 Xz, float GroundY, float Yaw)>(48);

            CollectJunctionSlots(slots, 16, 8.2f, -8.2f, 1);
            EmitGlbPropBatch("urban-packs", RoadblockGlbs, "G55_RoadblocksGlb", slots, placed, 1.05f, 1.15f, 20f, 65f);

            CollectJunctionSlots(slots, 12, -8.5f, 8.5f, 2);
            EmitGlbPropBatch("urban-packs", BarrierAltGlbs, "G55_BarriersGlb", slots, placed, 1.02f, 1.15f, 20f, 65f);

            CollectSignSideSlots(slots, 26, 1.25f);
            EmitGlbPropBatch("urban-packs", TrafficConeGlbs, "G55_TrafficConesGlb", slots, placed, 0.72f, 0.38f, 24f, 50f);

            CollectBuildingSideSlots(slots, 16, sideAxis: true, padM: 2.0f);
            EmitGlbPropBatch("urban-packs", DumpsterGlbs, "G55_DumpstersGlb", slots, placed, 1.45f, 1.85f, 18f, 65f);

            CollectJunctionSlots(slots, 20, 7.6f, 7.6f, 1);
            EmitGlbPropBatch("urban-packs", TrashCanGlbs, "G55_TrashCansGlb", slots, placed, 1.05f, 0.55f, 22f, 50f);

            CollectPoiOffsetSlots(slots, 18, 2.2f, ParkWildernessPoiKind.CityParkBench, ParkWildernessPoiKind.PicnicShelter);
            EmitGlbPropBatch("urban-packs", TrashBinGlbs, "G55_ParkBinsGlb", slots, placed, 0.82f, 0.45f, 22f, 50f);

            CollectPoleAndWallUtilitySlots(slots, 20);
            EmitGlbPropBatch("urban-packs", UtilityBoxGlbs, "G55_UtilityBoxesGlb", slots, placed, 1.05f, 0.85f, 20f, 50f);

            CollectBuildingSideSlots(slots, 18, sideAxis: false, padM: 1.8f);
            EmitGlbPropBatch("prop-packs", PropPackCrateGlbs, "G55_PropPackCratesGlb", slots, placed, 0.68f, 0.60f, 20f, 50f);

            CollectPoiOffsetSlots(slots, 16, 2.0f, ParkWildernessPoiKind.PicnicShelter, ParkWildernessPoiKind.CampsiteClearing);
            EmitGlbPropBatch("urban-packs", WoodBoxGlbs, "G55_WoodCratesGlb", slots, placed, 0.64f, 0.58f, 20f, 50f);

            CollectBuildingSideSlots(slots, 16, sideAxis: true, padM: 1.5f);
            EmitGlbPropBatch("urban-packs", AlleyBoxGlbs, "G55_AlleyClutterGlb", slots, placed, 0.86f, 0.85f, 20f, 50f);

            CollectJunctionSlots(slots, 10, 16.5f, 14.5f, 2);
            EmitGlbPropBatch("urban-packs", ContainerGlbs, "G55_ShipContainersGlb", slots, placed, 2.55f, 3.25f, 16f, 65f);

            CollectPoiAndJunctionLandmarkSlots(slots, 10);
            EmitGlbPropBatch("urban-packs", FloodlightGlbs, "G55_FloodlightsGlb", slots, placed, 5.20f, 1.35f, 18f, 65f);

            CollectPoiOffsetSlots(slots, 16, 3.4f, ParkWildernessPoiKind.RangerWatchtower, ParkWildernessPoiKind.CampsiteClearing);
            EmitGlbPropBatch("urban-packs", FenceGlbs, "G55_PerimeterFencesGlb", slots, placed, 1.30f, 0.85f, 22f, 65f);

            CollectPoiOffsetSlots(slots, 8, 4.5f, ParkWildernessPoiKind.RangerWatchtower, ParkWildernessPoiKind.PicnicShelter);
            EmitGlbPropBatch("urban-packs", PoiShelterGlbs, "G55_PoiSheltersGlb", slots, placed, 2.60f, 2.95f, 16f, 65f);

            CollectPoiOffsetSlots(slots, 14, 2.6f, ParkWildernessPoiKind.CampsiteClearing, ParkWildernessPoiKind.FootpathTrail);
            EmitGlbPropBatch("urban-packs", CampPropGlbs, "G55_CampDressingGlb", slots, placed, 1.55f, 0.95f, 22f, 50f);

            CollectJunctionSlots(slots, 12, -10.5f, -9.5f, 2);
            EmitGlbPropBatch("urban-packs", TireStackGlbs, "G55_TireStacksGlb", slots, placed, 0.80f, 0.65f, 22f, 50f);

            PopulateStreetFurnitureAccents();
        }

        private int EmitGlbPropBatch(
            string packSubdir, string[] relCandidates, string batchName,
            List<PropSlot> slots, List<(Vector2 Xz, float GroundY, float Yaw)> resolved,
            float targetHeightM, float clearRadiusM, float maxSlopeDeg, float visRangeM)
        {
            resolved.Clear();
            if (slots.Count == 0) return 0;

            var asset = GodotPackGlbCache.TryLoadFirstExisting(packSubdir, relCandidates, _host?.AssetPaths);
            if (!asset.HasValue) return 0;

            for (var i = 0; i < slots.Count; i++)
            {
                var s = slots[i];
                if (!TryPlaceGroundedItem(s.PrefXZ, s.PushDir, clearRadiusM, maxSlopeDeg, out var xz, out var gy))
                    continue;
                resolved.Add((xz, gy, s.YawRad));
            }
            if (resolved.Count == 0) return 0;

            var mm = GodotPackGlbCache.CreateGroundedBatch(_root, batchName, asset.Value, resolved.Count, false, visRangeM, out var inst);
            var scale = GodotPackGlbCache.ComputeUniformHeightScale(asset.Value.Bounds, targetHeightM);
            for (var i = 0; i < resolved.Count; i++)
            {
                var p = resolved[i];
                var xf = new Transform3D(Basis.FromEuler(new Vector3(0f, p.Yaw, 0f)) * Basis.FromScale(scale),
                    new Vector3(p.Xz.X, p.GroundY, p.Xz.Y));
                mm.SetInstanceTransform(i, xf);
            }
            GodotPackGlbCache.FinalizeGroundedBatch(mm, inst, asset.Value.Bounds, resolved.Count, visRangeM);
            if (inst != null && GodotObject.IsInstanceValid(inst))
            {
                inst.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                inst.VisibilityRangeEnd = visRangeM;
                inst.VisibilityRangeEndMargin = MathF.Min(6f, visRangeM * 0.10f);
                inst.Visible = resolved.Count > 0;
            }
            RealGlbBatchesCount++;
            RealPackPropInstances += resolved.Count;
            return resolved.Count;
        }

        private void PopulateStreetFurnitureAccents()
        {
            const int maxParts = 260;
            const float furnitureCullM = 50f;
            var mm = CreateBatchedPool("StreetFurnitureAccents", maxParts, 0.66f, false, out var inst, null, furnitureCullM);
            var idx = 0;
            EmitFireHydrants(mm, ref idx, maxParts);
            EmitMailboxes(mm, ref idx, maxParts);
            if (!GodotWorldSceneData.TryGetLiveData(_host?.WorldScene,out var world) || world.TransitStops.Count == 0)
                EmitBusStopShelters(mm, ref idx, maxParts);
            EmitPorchAndParkBenches(mm, ref idx, maxParts);
            GodotPackGlbCache.FinalizeGroundedBatch(mm, inst, new Aabb(new Vector3(-0.5f, -0.5f, -0.5f), Vector3.One), idx, furnitureCullM);
            if (inst != null && GodotObject.IsInstanceValid(inst))
            {
                inst.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                inst.Visible = idx > 0;
            }
        }

        private void EmitFireHydrants(MultiMesh mm, ref int idx, int cap)
        {
            var bodyScale = Basis.FromScale(new Vector3(0.26f, 0.72f, 0.26f));
            var capScale = Basis.FromScale(new Vector3(0.32f, 0.14f, 0.32f));
            var nozzleScale = Basis.FromScale(new Vector3(0.42f, 0.12f, 0.12f));
            for (var i = 0; i < _signals.Count && i < 16 && idx + 3 <= cap; i++)
            {
                var j = _signals[i];
                var pref = j.PosXZ + new Vector2(-7.8f, 7.8f);
                if (!TryPlaceGroundedItem(pref, new Vector2(-1f, 1f), 0.35f, 24f, out var xz, out var gy)) continue;
                mm.SetInstanceTransform(idx, new Transform3D(bodyScale, new Vector3(xz.X, gy + 0.36f, xz.Y)));
                mm.SetInstanceColor(idx++, ColHydrantRed.SrgbToLinear());
                mm.SetInstanceTransform(idx, new Transform3D(capScale, new Vector3(xz.X, gy + 0.76f, xz.Y)));
                mm.SetInstanceColor(idx++, ColHydrantCap.SrgbToLinear());
                mm.SetInstanceTransform(idx, new Transform3D(nozzleScale, new Vector3(xz.X, gy + 0.54f, xz.Y)));
                mm.SetInstanceColor(idx++, ColHydrantRed.SrgbToLinear());
                StreetFurnitureCount++;
            }
        }

        private void EmitMailboxes(MultiMesh mm, ref int idx, int cap)
        {
            var bldgs = _host?.WorldScene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return;
            var center = _host?.CityCenter ?? Vector2.Zero;
            var count = 0;
            for (var i = 0; i < bldgs.Count && count < 18 && idx + 2 <= cap; i++)
            {
                var b = bldgs[i];
                if ((b.X - center.X) * (b.X - center.X) + (b.Z - center.Y) * (b.Z - center.Y) > 260f * 260f) continue;
                var fwd = new Vector2(MathF.Sin(b.YawRad), MathF.Cos(b.YawRad));
                var pref = new Vector2(b.X, b.Z) + fwd * (b.Depth * 0.5f + 2.2f);
                if (!TryPlaceGroundedItem(pref, fwd, 0.35f, 24f, out var xz, out var gy)) continue;
                var rot = Basis.FromEuler(new Vector3(0f, b.YawRad, 0f));
                mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(0.09f, 1.05f, 0.09f)), new Vector3(xz.X, gy + 0.52f, xz.Y)));
                mm.SetInstanceColor(idx++, ColMailboxPost.SrgbToLinear());
                mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(0.28f, 0.24f, 0.46f)), new Vector3(xz.X, gy + 1.12f, xz.Y)));
                mm.SetInstanceColor(idx++, ColMailboxBlue.SrgbToLinear());
                count++;
                StreetFurnitureCount++;
            }
        }

        private void EmitBusStopShelters(MultiMesh mm, ref int idx, int cap)
        {
            var placedCount = 0;
            for (var r = 0; r < _urbanRoads.Count && placedCount < 8 && idx + 5 <= cap; r++)
            {
                var poly = _urbanRoads[r];
                if (poly.WidthM < 7.5f || poly.Points.Length < 2) continue;
                var a = poly.Points[0]; var b = poly.Points[1];
                var seg = b - a; var len = seg.Length();
                if (len < 16f) continue;
                var dir = seg / len; var right = new Vector2(-dir.Y, dir.X);
                var halfW = Math.Clamp(poly.WidthM * 0.5f, 3.8f, 8.0f);
                var pref = a + dir * (len * 0.45f) + right * (halfW + 2.4f);
                if (!TryPlaceGroundedItem(pref, right, 1.55f, 16f, out var xz, out var gy)) continue;

                var yaw = MathF.Atan2(-right.X, -right.Y);
                var rot = Basis.FromEuler(new Vector3(0f, yaw, 0f));
                var o = new Vector3(xz.X, gy, xz.Y);
                mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(3.10f, 0.12f, 1.45f)), o + new Vector3(0f, 2.38f, 0f)));
                mm.SetInstanceColor(idx++, ColBusFrame.SrgbToLinear());
                mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(3.00f, 2.10f, 0.08f)), o + rot * new Vector3(0f, 1.15f, -0.66f)));
                mm.SetInstanceColor(idx++, ColBusGlass.SrgbToLinear());
                mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(0.10f, 2.35f, 0.10f)), o + rot * new Vector3(-1.44f, 1.18f, 0.55f)));
                mm.SetInstanceColor(idx++, ColBusFrame.SrgbToLinear());
                mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(0.10f, 2.35f, 0.10f)), o + rot * new Vector3(1.44f, 1.18f, 0.55f)));
                mm.SetInstanceColor(idx++, ColBusFrame.SrgbToLinear());
                mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(2.20f, 0.10f, 0.44f)), o + rot * new Vector3(0f, 0.48f, -0.32f)));
                mm.SetInstanceColor(idx++, ColBenchWood.SrgbToLinear());
                placedCount++;
                StreetFurnitureCount++;
            }
        }

        private void EmitPorchAndParkBenches(MultiMesh mm, ref int idx, int cap)
        {
            for (var i = 0; i < _pois.Count && i < 14 && idx + 4 <= cap; i++)
            {
                var p = _pois[i];
                if (p.PoiKind != ParkWildernessPoiKind.CityParkBench && p.PoiKind != ParkWildernessPoiKind.PicnicShelter) continue;
                var push = new Vector2(MathF.Cos(p.YawRad), MathF.Sin(p.YawRad));
                if (TryPlaceGroundedItem(p.PosXZ + push * 2.1f, push, 0.95f, 20f, out var xz, out var gy))
                    EmitSingleBench(mm, ref idx, xz, gy, p.YawRad);
            }
            EmitResidentialPorchBenches(mm, ref idx, cap);
        }

        private void EmitResidentialPorchBenches(MultiMesh mm, ref int idx, int cap)
        {
            var bldgs = _host?.WorldScene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return;
            var center = _host?.CityCenter ?? Vector2.Zero;
            var placed = 0;
            for (var i = 0; i < bldgs.Count && placed < 12 && idx + 4 <= cap; i += 2)
            {
                var b = bldgs[i];
                if ((b.X - center.X) * (b.X - center.X) + (b.Z - center.Y) * (b.Z - center.Y) > 250f * 250f) continue;
                var fwd = new Vector2(MathF.Sin(b.YawRad), MathF.Cos(b.YawRad));
                var pref = new Vector2(b.X, b.Z) + fwd * (b.Depth * 0.5f + 1.45f);
                if (!TryPlaceGroundedItem(pref, fwd, 0.85f, 20f, out var xz, out var gy)) continue;
                EmitSingleBench(mm, ref idx, xz, gy, b.YawRad);
                placed++;
            }
        }

        private void EmitSingleBench(MultiMesh mm, ref int idx, Vector2 xz, float gy, float yawRad)
        {
            var rot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            var o = new Vector3(xz.X, gy, xz.Y);
            mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(1.65f, 0.08f, 0.48f)), o + new Vector3(0f, 0.46f, 0f)));
            mm.SetInstanceColor(idx++, ColBenchWood.SrgbToLinear());
            mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(1.65f, 0.36f, 0.07f)), o + rot * new Vector3(0f, 0.72f, -0.22f)));
            mm.SetInstanceColor(idx++, ColBenchWood.SrgbToLinear());
            mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(0.08f, 0.46f, 0.44f)), o + rot * new Vector3(-0.68f, 0.23f, 0f)));
            mm.SetInstanceColor(idx++, ColBenchIron.SrgbToLinear());
            mm.SetInstanceTransform(idx, new Transform3D(rot * Basis.FromScale(new Vector3(0.08f, 0.46f, 0.44f)), o + rot * new Vector3(0.68f, 0.23f, 0f)));
            mm.SetInstanceColor(idx++, ColBenchIron.SrgbToLinear());
            StreetFurnitureCount++;
        }

        private void CollectJunctionSlots(List<PropSlot> dst, int maxCount, float offX, float offZ, int stride)
        {
            dst.Clear();
            var step = Math.Max(1, stride);
            for (var i = 0; i < _signals.Count && dst.Count < maxCount; i += step)
            {
                var j = _signals[i];
                var sx = (dst.Count & 1) == 0 ? offX : -offX;
                var sz = (dst.Count & 2) == 0 ? offZ : -offZ;
                var dir = new Vector2(sx, sz).Normalized();
                dst.Add(new PropSlot(j.PosXZ + new Vector2(sx, sz), dir, (dst.Count & 1) == 0 ? 0f : MathF.PI * 0.5f));
            }
        }

        private void CollectSignSideSlots(List<PropSlot> dst, int maxCount, float lateralM)
        {
            dst.Clear();
            if (_signs.Count == 0) return;
            var step = Math.Max(1, _signs.Count / Math.Max(1, maxCount));
            for (var i = 0; i < _signs.Count && dst.Count < maxCount; i += step)
            {
                var s = _signs[i];
                var push = new Vector2(MathF.Cos(s.YawRad), MathF.Sin(s.YawRad));
                dst.Add(new PropSlot(s.PosXZ + push * lateralM, push, s.YawRad));
            }
        }

        private void CollectPoleAndWallUtilitySlots(List<PropSlot> dst, int maxCount)
        {
            dst.Clear();
            var step = Math.Max(1, _utilityPoles.Count / Math.Max(1, maxCount));
            for (var i = 0; i < _utilityPoles.Count && dst.Count < maxCount; i += step)
            {
                var p = _utilityPoles[i];
                var push = new Vector2(((i & 1) == 0 ? 1f : -1f), ((i & 2) == 0 ? 1f : -1f)).Normalized();
                dst.Add(new PropSlot(new Vector2(p.X, p.Z) + push * 1.35f, push, i * 0.7f));
            }
        }

        private void CollectBuildingSideSlots(List<PropSlot> dst, int maxCount, bool sideAxis, float padM)
        {
            dst.Clear();
            var bldgs = _host?.WorldScene?.Buildings;
            if (bldgs == null || bldgs.Count == 0) return;
            var center = _host?.CityCenter ?? Vector2.Zero;
            var maxR2 = 280f * 280f;
            for (var i = 0; i < bldgs.Count && dst.Count < maxCount; i++)
            {
                var b = bldgs[i];
                var dx = b.X - center.X; var dz = b.Z - center.Y;
                if (dx * dx + dz * dz > maxR2) continue;
                var axis = sideAxis
                    ? new Vector2(MathF.Cos(b.YawRad), -MathF.Sin(b.YawRad))
                    : new Vector2(MathF.Sin(b.YawRad), MathF.Cos(b.YawRad));
                var extent = (sideAxis ? b.Width : b.Depth) * 0.5f + padM;
                dst.Add(new PropSlot(new Vector2(b.X, b.Z) + axis * extent, axis, b.YawRad));
            }
        }

        private void CollectPoiOffsetSlots(
            List<PropSlot> dst, int maxCount, float distM,
            ParkWildernessPoiKind kindA, ParkWildernessPoiKind kindB)
        {
            dst.Clear();
            for (var i = 0; i < _pois.Count && dst.Count < maxCount; i++)
            {
                var p = _pois[i];
                if (p.PoiKind != kindA && p.PoiKind != kindB) continue;
                var push = new Vector2(MathF.Cos(p.YawRad + 0.6f), MathF.Sin(p.YawRad + 0.6f));
                dst.Add(new PropSlot(p.PosXZ + push * distM, push, p.YawRad));
            }
        }

        private void CollectPoiAndJunctionLandmarkSlots(List<PropSlot> dst, int maxCount)
        {
            dst.Clear();
            for (var i = 0; i < _pois.Count && dst.Count < maxCount / 2; i++)
            {
                var p = _pois[i];
                if (p.PoiKind != ParkWildernessPoiKind.RangerWatchtower) continue;
                var push = new Vector2(MathF.Cos(p.YawRad), MathF.Sin(p.YawRad));
                dst.Add(new PropSlot(p.PosXZ + push * 3.8f, push, p.YawRad));
            }
            for (var i = 0; i < _signals.Count && dst.Count < maxCount; i += 2)
            {
                var j = _signals[i];
                var push = new Vector2(-1f, -1f).Normalized();
                dst.Add(new PropSlot(j.PosXZ + push * 11.5f, push, 0.5f * i));
            }
        }
    }
}
