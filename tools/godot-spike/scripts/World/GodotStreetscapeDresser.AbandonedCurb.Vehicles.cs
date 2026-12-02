// GodotStreetscapeDresser.AbandonedCurb.Vehicles.cs — R29-C4 curbside vehicle placement using real
// gamesim GLBs (svp_microbus1..5.glb for delivery vans, svp_sedan1..5.glb for parked sedans) via
// AddProp streaming pools, with a sculpted CylinderMesh-wheeled ArrayMesh fallback when GLBs are absent.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        // Angle only the first avenue van ~25 deg toward the curb so it reads as one interrupted mid-delivery
        // (its pallet/crates + orange cones complete the scene); every later van parks straight along the bay.
        private bool _avenueDeliveryStaged;

        private Vector3 FirstVanAngledAxis(Vector3 wRight, Vector3 wOut)
        {
            if (_avenueDeliveryStaged) return wRight;
            _avenueDeliveryStaged = true;
            return (wRight - wOut * 0.46f).Normalized();
        }

        // R45-C2 01 #2: the Main Diagonal Shopping Avenue still read as unused in R44 — d<=130 m avenues plus a
        // per-polyline spacing tracker that reset at every short 20-35 m junction segment left the upper/mid avenue
        // empty. Collect EVERY wide-avenue segment within 220 m of town, sort SW->NE along the diagonal axis, and walk
        // with ONE shared cumulative spacing tracker so 7 irregular sunlit curb clusters span the whole avenue. Every
        // station stays >= 30 m off town center so 02's MARKET/CAFE close-ups & 05's duel stay clear (no van by MARKET).
        private bool _avenueOverviewStaged;
        private int _avenueOverviewDeliveries;

        private void StageMainAvenueOverviewClusters(float townX, float townZ, List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            _avenueOverviewStaged = true;
            if (_scene?.Polylines == null) return;
            var stations = new List<(float axis, Vector2 mid, Vector2 dir, float hw, Zombera.World.Roads.RoadPolyline road)>();
            foreach (var road in _scene.Polylines)
            {
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2) continue;
                float hw = road.widthMeters > 0f ? road.widthMeters * 0.5f : 0f;
                if (hw >= 6.0f) CollectAvenueStations(road, hw, townX, townZ, stations);
            }
            stations.Sort((a, b) => a.axis.CompareTo(b.axis)); // SW -> NE along the Main Diagonal
            WalkAvenueStations(stations, vehicleAnchors, buf);
        }

        private static void CollectAvenueStations(
            Zombera.World.Roads.RoadPolyline road, float hw, float townX, float townZ,
            List<(float axis, Vector2 mid, Vector2 dir, float hw, Zombera.World.Roads.RoadPolyline road)> stations)
        {
            var pts = road.pointsXZ;
            float accum = 10f; // walk cumulative arc length so 4-6 m resampled segments AND long straights both emit stations
            for (int i = 1; i < pts.Count; i++)
            {
                float ax = pts[i - 1].x, az = pts[i - 1].y, sx = pts[i].x - ax, sz = pts[i].y - az;
                float segLen = MathF.Sqrt(sx * sx + sz * sz);
                if (segLen < 0.25f) continue;
                var dir = new Vector2(sx / segLen, sz / segLen);
                float pos = MathF.Max(0f, 10f - accum);
                while (pos <= segLen)
                {
                    float mx = ax + dir.X * pos, mz = az + dir.Y * pos;
                    float dtx = mx - townX, dtz = mz - townZ, d2 = dtx * dtx + dtz * dtz;
                    if (d2 >= 28f * 28f && d2 <= 240f * 240f) // >= 28 m clears MARKET/CAFE close-ups & 05's duel
                        stations.Add(((mx + mz) * 0.70710678f, new Vector2(mx, mz), dir, hw, road));
                    pos += 10f;
                }
                accum = (accum + segLen) % 10f;
            }
        }

        private void WalkAvenueStations(
            List<(float axis, Vector2 mid, Vector2 dir, float hw, Zombera.World.Roads.RoadPolyline road)> stations,
            List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            int placed = 0;
            var lastMid = Vector2.Zero;
            bool have = false;
            foreach (var st in stations)
            {
                if (placed >= 12) break;
                float spacing = 19f + Hash2(st.mid.X, st.mid.Y) * 9f; // irregular gaps leave clear open space between clusters
                if (have && (st.mid - lastMid).Length() < spacing) continue;
                if (IsInsideIntersectingRoad(st.road, st.mid.X, st.mid.Y)) continue; // skip intersections
                bool delivery = _avenueOverviewDeliveries < 2 && (placed % 4) == 2; // 2 delivery stops spread down the avenue
                int side = (placed & 1) == 0 ? 1 : -1; // alternate curbs so both sides of the avenue fill
                bool ok = delivery ? EmitAvenueDeliveryStop(st.mid, st.dir, st.hw, vehicleAnchors, buf)
                                   : EmitAvenueCarRow(st.mid, st.dir, st.hw, side, vehicleAnchors);
                if (!ok) continue;
                placed++; lastMid = st.mid; have = true;
            }
        }

        private bool EmitAvenueCarRow(Vector2 mid, Vector2 dir, float hw, int side, List<Vector2> vehicleAnchors)
        {
            // R42-C2: fill BOTH curbs at every stop so the sunlit SE curb never reads vacant from 320 m;
            // 'side' only picks which curb also gets the angled outer-lane car so the groups still stagger.
            int got = EmitCurbSpur(mid, dir, hw, 1, side == 1, vehicleAnchors);
            got += EmitCurbSpur(mid, dir, hw, -1, side == -1, vehicleAnchors);
            return got > 0;
        }

        private int EmitCurbSpur(Vector2 mid, Vector2 dir, float hw, int side, bool angledTail, List<Vector2> vehicleAnchors)
        {
            var n = new Vector2(-dir.Y * side, dir.X * side); // chosen curb normal
            float curb = hw - 1.4f; // 0.2 m further off the NW wall so SE-curb cars clear the building shadow at 320 m
            var fwd = new Vector3(dir.X, 0f, dir.Y);
            int count = angledTail ? 4 : 3; // 3-4 cars per curb -> ~6-7 per stop reads as a crisp evacuation cluster from overhead
            int got = 0;
            for (int k = 0; k < count; k++)
            {
                bool angled = angledTail && k == count - 1; // last car pulled into the parking lane, nosed out
                float lane = angled ? hw - 2.6f : curb; // angled tail pulled well into the sunlit outer lane
                float along = (k - (count - 1) * 0.5f) * 5.8f + (Hash2(mid.X + k, mid.Y + side) - 0.5f) * 0.8f;
                float px = mid.X + n.X * lane + dir.X * along;
                float pz = mid.Y + n.Y * lane + dir.Y * along;
                if (HasAnchorWithin(vehicleAnchors, px, pz, 5.2f) || InDriveway(px, pz)) continue;
                if (_fields != null && _fields.InsideBuilding(px, pz, 1.8f)) continue;
                float roadY = SampleNearestRoadDeckY(px, pz);
                var yaw = angled ? new Vector3(dir.X - n.X * 0.4f, 0f, dir.Y - n.Y * 0.4f) : fwd;
                if (((k + (side > 0 ? 0 : 1)) & 1) == 0) PlaceCurbParkedSedan(px, roadY, pz, yaw); // bright svp_sedan variants
                else PlaceCurbDeliveryVan(px, roadY, pz, yaw);                                     // bright svp_microbus variants
                vehicleAnchors.Add(new Vector2(px, pz));
                got++;
            }
            return got;
        }

        private bool EmitAvenueDeliveryStop(Vector2 mid, Vector2 dir, float hw, List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            var n = new Vector2(-dir.Y, dir.X);
            float curb = hw - 1.2f;
            float vx = mid.X + n.X * curb, vz = mid.Y + n.Y * curb;
            if (HasAnchorWithin(vehicleAnchors, vx, vz, 7.5f) || InDriveway(vx, vz)) return false;
            if (_fields != null && _fields.InsideBuilding(vx, vz, 1.8f)) return false;
            var r = new Vector3(dir.X, 0f, dir.Y);
            var o = new Vector3(n.X, 0f, n.Y);
            float roadY = SampleNearestRoadDeckY(vx, vz);
            PlaceCurbDeliveryVan(vx, roadY, vz, (r - o * 0.42f).Normalized()); // lead van ~25 deg angled toward the curb
            vehicleAnchors.Add(new Vector2(vx, vz));
            TryStageTrailingDeliveryVan(vx, vz, dir, r, o, vehicleAnchors); // second van one length back, angled the other way
            _avenueOverviewDeliveries++;
            EmitSlattedCargoCluster(vx, roadY, vz, 0.10f, -2.5f, r, o, withTarp: false, buf); // spilled wooden pallet + crates
            EmitTrafficCone(vx, roadY, vz, -0.40f, -3.3f, r, o, buf);
            EmitTrafficCone(vx, roadY, vz, -1.05f, -3.0f, r, o, buf);
            EmitTrafficCone(vx, roadY, vz, 0.20f, -4.0f, r, o, buf);
            return true;
        }

        private void TryStageTrailingDeliveryVan(float vx, float vz, Vector2 dir, Vector3 r, Vector3 o, List<Vector2> vehicleAnchors)
        {
            float wx = vx - dir.X * 6.4f, wz = vz - dir.Y * 6.4f;
            if (HasAnchorWithin(vehicleAnchors, wx, wz, 5.0f) || InDriveway(wx, wz)) return;
            if (_fields != null && _fields.InsideBuilding(wx, wz, 1.8f)) return;
            PlaceCurbDeliveryVan(wx, SampleNearestRoadDeckY(wx, wz), wz, (r + o * 0.30f).Normalized());
            vehicleAnchors.Add(new Vector2(wx, wz));
        }

        private void PlaceCurbDeliveryVan(float x, float roadY, float z, Vector3 forwardAxis)
        {
            int proto = ResolveCurbVanProto(x, z);
            if (proto < 0) proto = GetOrCreateSculptedVehicleProto(isVan: true);
            float yaw = MathF.Atan2(forwardAxis.X, forwardAxis.Z);
            AddProp(proto, x, roadY, z, yaw, 1f, 1f, 1f);
        }

        private void PlaceCurbParkedSedan(float x, float roadY, float z, Vector3 forwardAxis)
        {
            int proto = ResolveCurbSedanProto(x, z);
            if (proto < 0) proto = GetOrCreateSculptedVehicleProto(isVan: false);
            float yaw = MathF.Atan2(forwardAxis.X, forwardAxis.Z);
            AddProp(proto, x, roadY, z, yaw, 1f, 1f, 1f);
        }

        private void TryStageOppositeBaySedan(
            float cx, float cz, float oppOut, Vector3 wRight, Vector3 wOut, float townX, float townZ,
            List<Vector2> vehicleAnchors)
        {
            float ox = cx + wOut.X * oppOut, oz = cz + wOut.Z * oppOut;
            float dtx = ox - townX, dtz = oz - townZ;
            if (dtx * dtx + dtz * dtz < 18f * 18f) return;
            if (HasAnchorWithin(vehicleAnchors, ox, oz, 13.5f) || InDriveway(ox, oz)) return;
            if (_fields != null && _fields.InsideBuilding(ox, oz, 1.8f)) return;
            float oppY = SampleNearestRoadDeckY(ox, oz);
            PlaceCurbParkedSedan(ox, oppY, oz, -wRight);
            vehicleAnchors.Add(new Vector2(ox, oz));
        }

        // R36-C2 02 #4: one readable delivery van squarely in MARKET's lower-right foreground bay (+wRight, right of
        // its central entrance steps), with spilled produce crates and a displaced red-handled metal handcart right
        // behind its loading rear. Held >= 7.5 m off the road centerline (like CAFE) so 05's central duel stays clear.
        private void StageMarketLoadingBay(
            float cx, float cz, float wallToRoadEdge, float roadHalfW, Vector3 wRight, Vector3 wOut,
            float townX, float townZ, List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            float maxOut = wallToRoadEdge + roadHalfW - 7.5f; // never within 7.5 m of the centerline (keeps 05 clear)
            float bayOut = MathF.Min(wallToRoadEdge + (roadHalfW >= 7.5f ? 1.72f : 1.32f), maxOut);
            if (bayOut < wallToRoadEdge + 1.2f) return; // road too narrow to seat the van clear of the duel lane
            // R45-C2 02 #3: a sleek lower-profile sedan parked well down-curb (+5.2 m) instead of a van keeps an unobstructed
            // curb->MARKET-door sightline and leaves ZERO repeated blue vans across 02/05 (CAFE keeps its single van).
            const float downCurb = 5.2f;
            float vanX = cx + wOut.X * bayOut + wRight.X * downCurb;
            float vanZ = cz + wOut.Z * bayOut + wRight.Z * downCurb;
            if (HasAnchorWithin(vehicleAnchors, vanX, vanZ, 10f) || InDriveway(vanX, vanZ)) return;
            if (_fields != null && _fields.InsideBuilding(vanX, vanZ, 1.8f)) return;
            float roadY = SampleNearestRoadDeckY(vanX, vanZ);
            PlaceCurbParkedSedan(vanX, roadY, vanZ, wRight);
            EmitSlattedCargoCluster(cx, roadY, cz, bayOut - 0.20f, downCurb - 2.3f, wRight, wOut, withTarp: false, buf);
            EmitShoppingCart(cx, roadY, cz, bayOut + 0.30f, downCurb - 2.3f, -0.55f, wRight, wOut, buf); // displaced red-handled metal handcart behind the rear bumper
            EmitTrafficCone(cx, roadY, cz, bayOut + 1.05f, downCurb - 3.3f, wRight, wOut, buf);
            EmitTrafficCone(cx, roadY, cz, bayOut + 1.05f, downCurb - 1.9f, wRight, wOut, buf);
            vehicleAnchors.Add(new Vector2(vanX, vanZ));
        }

        // R32-C4 02 #3: a real delivery van seated squarely in CAFE's own near-side curb bay — ~3.2 m out from
        // the curb face, parallel to the bay line, only ~2 m down-curb so it reads as "directly outside CAFE".
        // Held strictly >= 7.5 m off the road centerline (pulled in or skipped on narrow roads) so 05's central
        // melee duel and the through travel lane stay 100% clear. A tilted crate + 2 cones sit at the rear bumper.
        private void StageCafeCurbBay(
            float cx, float cz, float wallToRoadEdge, float roadHalfW, Vector3 wRight, Vector3 wOut,
            float townX, float townZ, List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            float maxOut = wallToRoadEdge + roadHalfW - 7.5f; // never within 7.5 m of the centerline (keeps 05 clear)
            float bayOut = MathF.Min(wallToRoadEdge + 3.2f, maxOut);
            if (bayOut < wallToRoadEdge + 1.2f) return; // road too narrow to seat the van clear of the duel lane
            const float downCurb = 2.0f; // barely down-curb so the van sits squarely outside CAFE's frontage
            float vanX = cx + wOut.X * bayOut + wRight.X * downCurb;
            float vanZ = cz + wOut.Z * bayOut + wRight.Z * downCurb;
            if (HasAnchorWithin(vehicleAnchors, vanX, vanZ, 10f) || InDriveway(vanX, vanZ)) return;
            if (_fields != null && _fields.InsideBuilding(vanX, vanZ, 1.8f)) return;
            float roadY = SampleNearestRoadDeckY(vanX, vanZ);
            PlaceCurbDeliveryVan(vanX, roadY, vanZ, wRight);
            EmitSlattedCrate(cx, roadY, cz, bayOut - 0.20f, downCurb - 2.6f, 0.62f, 0.54f, 0.58f, wRight, wOut, buf);
            EmitTrafficCone(cx, roadY, cz, bayOut + 1.05f, downCurb - 3.3f, wRight, wOut, buf);
            EmitTrafficCone(cx, roadY, cz, bayOut + 1.05f, downCurb - 1.9f, wRight, wOut, buf);
            vehicleAnchors.Add(new Vector2(vanX, vanZ));
        }

        private int ResolveCurbVanProto(float x, float z)
        {
            int start = (int)(Hash2(x, z) * 5f) % 5;
            for (int i = 0; i < 5; i++)
            {
                var id = "svp_microbus" + (1 + (start + i) % 5);
                if (_protoByKey.TryGetValue(id, out var cached))
                {
                    if (cached >= 0) return cached;
                    continue;
                }
                var mesh = LoadMergedGlb(Path.Combine(_vehiclesDir ?? "", id + ".glb"));
                int proto = mesh == null ? -1 : AddProto(new ProtoMesh { Name = id, Mesh = mesh, VisibleM = 650f, BaseH = 2.0f });
                _protoByKey[id] = proto;
                if (proto >= 0) return proto;
            }
            int jeep = ResolveVehicle("Jeep", x, z);
            return jeep >= 0 ? jeep : ResolveVehicle("Ute", x, z);
        }

        private int ResolveCurbSedanProto(float x, float z)
        {
            int sedan = ResolveVehicle("Sedan", x, z);
            return sedan >= 0 ? sedan : ResolveVehicle("Ute", x, z);
        }

        private int GetOrCreateSculptedVehicleProto(bool isVan)
        {
            string key = isVan ? "fallback_curb_microbus" : "fallback_curb_sedan";
            if (_protoByKey.TryGetValue(key, out var cached)) return cached;
            var mesh = isVan ? BuildSculptedVanMesh() : BuildSculptedSedanMesh();
            return _protoByKey[key] = AddProto(new ProtoMesh
            {
                Name = key,
                Mesh = mesh,
                VisibleM = 900f,
                BaseH = isVan ? 2.0f : 1.35f,
            });
        }

        // High-detail sculpted van fallback (+Z forward, wheels resting on Y=0) used only when vehicle GLBs are missing.
        private static ArrayMesh BuildSculptedVanMesh()
        {
            var mesh = new ArrayMesh();
            var bodyMat = MakeVehicleMat(new Color(0.84f, 0.83f, 0.79f), 0.42f, 0.18f);
            var glassMat = MakeVehicleMat(new Color(0.09f, 0.13f, 0.18f), 0.10f, 0.25f);
            var trimMat = MakeVehicleMat(new Color(0.18f, 0.20f, 0.23f), 0.78f, 0.15f);
            var tireMat = MakeVehicleMat(new Color(0.10f, 0.11f, 0.12f), 0.88f, 0.04f);
            var rimMat = MakeVehicleMat(new Color(0.72f, 0.75f, 0.78f), 0.28f, 0.72f);
            var lampMat = MakeVehicleMat(new Color(0.94f, 0.90f, 0.76f), 0.18f, 0.10f);
            var tailMat = MakeVehicleMat(new Color(0.78f, 0.18f, 0.14f), 0.22f, 0.08f);

            var body = new SurfaceTool(); body.Begin(Mesh.PrimitiveType.Triangles);
            AppendBox(body, new Vector3(1.98f, 0.72f, 4.46f), new Vector3(0f, 0.72f, -0.02f));
            AppendBox(body, new Vector3(1.88f, 0.96f, 3.62f), new Vector3(0f, 1.54f, -0.34f));
            AppendBox(body, new Vector3(1.76f, 0.14f, 3.44f), new Vector3(0f, 2.05f, -0.34f));
            AppendBox(body, new Vector3(1.84f, 0.42f, 0.92f), new Vector3(0f, 1.12f, 1.76f), pitchRad: 0.22f);
            CommitSurface(mesh, body, bodyMat);

            var glass = new SurfaceTool(); glass.Begin(Mesh.PrimitiveType.Triangles);
            AppendBox(glass, new Vector3(1.66f, 0.62f, 0.08f), new Vector3(0f, 1.54f, 1.48f), pitchRad: -0.26f);
            AppendBox(glass, new Vector3(1.92f, 0.56f, 1.02f), new Vector3(0f, 1.54f, 0.84f));
            AppendBox(glass, new Vector3(1.56f, 0.52f, 0.08f), new Vector3(0f, 1.54f, -2.16f));
            CommitSurface(mesh, glass, glassMat);

            var trim = new SurfaceTool(); trim.Begin(Mesh.PrimitiveType.Triangles);
            AppendBox(trim, new Vector3(2.04f, 0.22f, 0.22f), new Vector3(0f, 0.42f, 2.26f));
            AppendBox(trim, new Vector3(2.04f, 0.20f, 0.20f), new Vector3(0f, 0.40f, -2.26f));
            AppendBox(trim, new Vector3(1.06f, 0.28f, 0.10f), new Vector3(0f, 0.74f, 2.24f));
            for (int s = -1; s <= 1; s += 2)
            {
                AppendBox(trim, new Vector3(0.08f, 0.72f, 0.08f), new Vector3(s * 0.93f, 1.54f, 1.34f), pitchRad: -0.24f);
                AppendBox(trim, new Vector3(0.08f, 0.72f, 0.08f), new Vector3(s * 0.93f, 1.54f, 0.34f));
                AppendBox(trim, new Vector3(0.18f, 0.24f, 0.12f), new Vector3(s * 1.06f, 1.38f, 1.24f));
            }
            CommitSurface(mesh, trim, trimMat);

            AppendFourWheels(mesh, halfTrackX: 0.88f, frontZ: 1.46f, rearZ: -1.42f, radius: 0.35f, width: 0.26f, tireMat, rimMat);
            AppendLampPairs(mesh, halfX: 0.68f, frontZ: 2.24f, rearZ: -2.24f, y: 0.76f, lampMat, tailMat);
            return mesh;
        }

        // High-detail sculpted sedan fallback (+Z forward, wheels resting on Y=0) used only when vehicle GLBs are missing.
        private static ArrayMesh BuildSculptedSedanMesh()
        {
            var mesh = new ArrayMesh();
            var bodyMat = MakeVehicleMat(new Color(0.46f, 0.50f, 0.55f), 0.36f, 0.28f);
            var glassMat = MakeVehicleMat(new Color(0.08f, 0.12f, 0.17f), 0.08f, 0.28f);
            var trimMat = MakeVehicleMat(new Color(0.17f, 0.19f, 0.21f), 0.76f, 0.18f);
            var tireMat = MakeVehicleMat(new Color(0.10f, 0.11f, 0.12f), 0.88f, 0.04f);
            var rimMat = MakeVehicleMat(new Color(0.74f, 0.76f, 0.80f), 0.26f, 0.75f);
            var lampMat = MakeVehicleMat(new Color(0.94f, 0.90f, 0.76f), 0.18f, 0.10f);
            var tailMat = MakeVehicleMat(new Color(0.76f, 0.16f, 0.14f), 0.22f, 0.08f);

            var body = new SurfaceTool(); body.Begin(Mesh.PrimitiveType.Triangles);
            AppendBox(body, new Vector3(1.82f, 0.54f, 4.18f), new Vector3(0f, 0.56f, 0f));
            AppendBox(body, new Vector3(1.62f, 0.46f, 1.88f), new Vector3(0f, 1.06f, -0.14f));
            AppendBox(body, new Vector3(1.74f, 0.18f, 1.18f), new Vector3(0f, 0.84f, 1.38f), pitchRad: 0.10f);
            CommitSurface(mesh, body, bodyMat);

            var glass = new SurfaceTool(); glass.Begin(Mesh.PrimitiveType.Triangles);
            AppendBox(glass, new Vector3(1.50f, 0.46f, 0.07f), new Vector3(0f, 1.04f, 0.84f), pitchRad: -0.52f);
            AppendBox(glass, new Vector3(1.50f, 0.44f, 0.07f), new Vector3(0f, 1.04f, -1.12f), pitchRad: 0.48f);
            AppendBox(glass, new Vector3(1.66f, 0.36f, 1.66f), new Vector3(0f, 1.04f, -0.14f));
            CommitSurface(mesh, glass, glassMat);

            var trim = new SurfaceTool(); trim.Begin(Mesh.PrimitiveType.Triangles);
            AppendBox(trim, new Vector3(1.86f, 0.18f, 0.20f), new Vector3(0f, 0.36f, 2.12f));
            AppendBox(trim, new Vector3(1.86f, 0.18f, 0.20f), new Vector3(0f, 0.36f, -2.12f));
            AppendBox(trim, new Vector3(0.96f, 0.20f, 0.08f), new Vector3(0f, 0.58f, 2.10f));
            for (int s = -1; s <= 1; s += 2)
                AppendBox(trim, new Vector3(0.07f, 0.44f, 0.07f), new Vector3(s * 0.81f, 1.04f, -0.10f));
            CommitSurface(mesh, trim, trimMat);

            AppendFourWheels(mesh, halfTrackX: 0.82f, frontZ: 1.30f, rearZ: -1.30f, radius: 0.31f, width: 0.24f, tireMat, rimMat);
            AppendLampPairs(mesh, halfX: 0.62f, frontZ: 2.10f, rearZ: -2.10f, y: 0.62f, lampMat, tailMat);
            return mesh;
        }

        private static void AppendFourWheels(
            ArrayMesh mesh, float halfTrackX, float frontZ, float rearZ, float radius, float width,
            StandardMaterial3D tireMat, StandardMaterial3D rimMat)
        {
            var tireCyl = new CylinderMesh { TopRadius = radius, BottomRadius = radius, Height = width, RadialSegments = 14, Rings = 1 };
            var rimCyl = new CylinderMesh { TopRadius = radius * 0.58f, BottomRadius = radius * 0.58f, Height = width + 0.03f, RadialSegments = 12, Rings = 1 };
            var wheelRot = new Basis(Vector3.Forward, MathF.PI * 0.5f);

            var tires = new SurfaceTool(); tires.Begin(Mesh.PrimitiveType.Triangles);
            var rims = new SurfaceTool(); rims.Begin(Mesh.PrimitiveType.Triangles);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float wx = sx * halfTrackX;
                tires.AppendFrom(tireCyl, 0, new Transform3D(wheelRot, new Vector3(wx, radius, frontZ)));
                tires.AppendFrom(tireCyl, 0, new Transform3D(wheelRot, new Vector3(wx, radius, rearZ)));
                rims.AppendFrom(rimCyl, 0, new Transform3D(wheelRot, new Vector3(wx, radius, frontZ)));
                rims.AppendFrom(rimCyl, 0, new Transform3D(wheelRot, new Vector3(wx, radius, rearZ)));
            }
            CommitSurface(mesh, tires, tireMat);
            CommitSurface(mesh, rims, rimMat);
        }

        private static void AppendLampPairs(
            ArrayMesh mesh, float halfX, float frontZ, float rearZ, float y, StandardMaterial3D headMat, StandardMaterial3D tailMat)
        {
            var heads = new SurfaceTool(); heads.Begin(Mesh.PrimitiveType.Triangles);
            var tails = new SurfaceTool(); tails.Begin(Mesh.PrimitiveType.Triangles);
            for (int sx = -1; sx <= 1; sx += 2)
            {
                AppendBox(heads, new Vector3(0.30f, 0.14f, 0.08f), new Vector3(sx * halfX, y, frontZ));
                AppendBox(tails, new Vector3(0.32f, 0.14f, 0.08f), new Vector3(sx * halfX, y, rearZ));
            }
            CommitSurface(mesh, heads, headMat);
            CommitSurface(mesh, tails, tailMat);
        }

        private static void AppendBox(SurfaceTool st, Vector3 size, Vector3 pos, float pitchRad = 0f)
        {
            var box = new BoxMesh { Size = size };
            var basis = MathF.Abs(pitchRad) > 1e-4f ? new Basis(Vector3.Right, pitchRad) : Basis.Identity;
            st.AppendFrom(box, 0, new Transform3D(basis, pos));
        }

        private static void CommitSurface(ArrayMesh mesh, SurfaceTool st, StandardMaterial3D mat)
        {
            st.Commit(mesh);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, mat);
        }

        private static StandardMaterial3D MakeVehicleMat(Color albedo, float rough, float metal) =>
            new() { AlbedoColor = albedo, Roughness = rough, Metallic = metal };

        // Weathered-timber slatted wooden shipping crate (dark core + corner posts + horizontal rails).
        private static void EmitSlattedCrate(float cx, float y, float cz, float outM, float lat, float w, float h, float d, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var darkCore = new Color(0.28f, 0.21f, 0.14f);
            var pineA = new Color(0.68f, 0.55f, 0.37f);
            var pineB = new Color(0.54f, 0.42f, 0.27f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w - 0.06f, h - 0.04f, d - 0.06f, h * 0.5f, outM, lat), darkCore);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w, 0.08f, d, 0.04f, outM, lat), pineB);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w, 0.08f, d, h * 0.50f, outM, lat), pineA);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, w, 0.08f, d, h - 0.04f, outM, lat), pineB);
            for (int sx = -1; sx <= 1; sx += 2)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, h, d + 0.01f, h * 0.5f, outM, lat + sx * (w * 0.5f - 0.04f)), pineA);
        }

        private static void EmitSlattedCargoCluster(float cx, float y, float cz, float bayOut, float lat, Vector3 r, Vector3 o, bool withTarp, ShopfrontBuffers buf)
        {
            var palletWood = new Color(0.46f, 0.35f, 0.21f);
            for (int k = -1; k <= 1; k++)
                AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.24f, 0.07f, 0.14f, 0.035f, bayOut - 0.18f + k * 0.42f, lat), palletWood.Darkened(0.12f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.28f, 0.04f, 1.04f, 0.09f, bayOut - 0.18f, lat), palletWood);
            EmitSlattedCrate(cx, y + 0.11f, cz, bayOut - 0.30f, lat - 0.24f, 0.66f, 0.54f, 0.58f, r, o, buf);
            EmitSlattedCrate(cx, y + 0.11f, cz, bayOut + 0.12f, lat + 0.30f, 0.54f, 0.42f, 0.48f, r, o, buf);
            if (!withTarp) return;
            AddPropBox(buf, WallBox(cx, y + 0.65f, cz, r, o, 0.78f, 0.09f, 0.68f, 0.045f, bayOut - 0.26f, lat - 0.18f), new Color(0.32f, 0.37f, 0.34f));
            AddPropBox(buf, WallBox(cx, y + 0.44f, cz, r, o, 0.68f, 0.38f, 0.06f, 0.0f, bayOut + 0.07f, lat - 0.18f), new Color(0.25f, 0.30f, 0.28f));
        }

        private static void EmitTrafficCone(float cx, float y, float cz, float outM, float lat, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            var coneCol = new Color(0.84f, 0.36f, 0.10f);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.36f, 0.04f, 0.36f, 0.02f, outM, lat), new Color(0.11f, 0.12f, 0.13f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.22f, 0.20f, 0.22f, 0.14f, outM, lat), coneCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.15f, 0.20f, 0.15f, 0.34f, outM, lat), coneCol);
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.165f, 0.09f, 0.165f, 0.36f, outM, lat), new Color(0.92f, 0.92f, 0.90f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 0.08f, 0.18f, 0.08f, 0.53f, outM, lat), coneCol);
        }

        private static void EmitShoppingCart(float cx, float y, float cz, float outM, float lat, float yawRad, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float c = MathF.Cos(yawRad), s = MathF.Sin(yawRad);
            var rRot = r * c + o * s;
            var oRot = -r * s + o * c;
            float ax = cx + o.X * outM + r.X * lat, az = cz + o.Z * outM + r.Z * lat;
            var chrome = new Color(0.72f, 0.75f, 0.78f);
            var darkRail = new Color(0.24f, 0.26f, 0.29f);
            var wheel = new Color(0.11f, 0.12f, 0.13f);

            for (int lx = -1; lx <= 1; lx += 2)
                for (int lz = -1; lz <= 1; lz += 2)
                {
                    AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.10f, 0.10f, 0.06f, 0.05f, lz * 0.22f, lx * 0.34f), wheel);
                    AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.035f, 0.74f, 0.035f, 0.48f, lz * 0.24f, lx * 0.36f), chrome);
                }
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.74f, 0.035f, 0.48f, 0.16f, 0f, 0f), darkRail);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.76f, 0.04f, 0.50f, 0.46f, 0f, 0f), chrome);
            for (int lz = -1; lz <= 1; lz += 2)
                AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.76f, 0.04f, 0.035f, 0.84f, lz * 0.24f, 0f), chrome);
            for (int lx = -1; lx <= 1; lx += 2)
                AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.035f, 0.04f, 0.50f, 0.84f, 0f, lx * 0.37f), chrome);
            AddPropBox(buf, WallBox(ax, y, az, rRot, oRot, 0.055f, 0.06f, 0.52f, 0.94f, 0f, -0.40f), new Color(0.76f, 0.18f, 0.15f));
        }

        private static void EmitMarketCartCluster(float cx, float y, float cz, float wide, float cartOut, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            float baseLat = MathF.Min(wide * 0.34f, 2.85f);
            EmitShoppingCart(cx, y, cz, cartOut, baseLat, -0.26f, r, o, buf);
            EmitShoppingCart(cx, y, cz, cartOut - 0.14f, baseLat + 0.92f, 0.18f, r, o, buf);
            EmitShoppingCart(cx, y, cz, cartOut + 0.08f, -baseLat, 0.62f, r, o, buf);
            EmitSlattedCrate(cx, y, cz, cartOut - 0.28f, -baseLat - 0.92f, 0.64f, 0.44f, 0.48f, r, o, buf);
            EmitSlattedCrate(cx, y, cz, cartOut - 0.12f, baseLat - 0.92f, 0.54f, 0.38f, 0.44f, r, o, buf);
        }

        private static void EmitCurbDumpster(float cx, float y, float cz, float outM, float lat, Vector3 r, Vector3 o, ShopfrontBuffers buf)
        {
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.48f, 1.04f, 1.00f, 0.52f, outM, lat), new Color(0.16f, 0.28f, 0.21f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.54f, 0.10f, 1.06f, 1.08f, outM, lat), new Color(0.11f, 0.12f, 0.13f));
            AddPropBox(buf, WallBox(cx, y, cz, r, o, 1.52f, 0.12f, 1.04f, 0.42f, outM, lat), new Color(0.12f, 0.22f, 0.17f));
        }
    }
}
