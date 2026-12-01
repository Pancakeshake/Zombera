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

        // R31-C4 02 #3: a real delivery van staged +8.5 m down-curb (into the right/foreground) from MARKET's
        // entrance, facing parallel to the curb, with a crate stack + 2 cones at its rear doors so the near-field
        // curbside reads as an active storefront loading bay. Doorway/steps stay clear; clear of 05's combat center.
        // R33-C4 02 #4: fill the vacant NEAR market bay (just right of MARKET's entrance steps) with one low
        // abandoned sedan so its silhouette breaks up the asphalt while leaving the doorway, travel lane and
        // 05's central duel clear. Its anchor suppresses the +8.5 m van in the same bay (no nose-to-tail clip).
        private void StageMarketNearBaySedan(
            float cx, float cz, float bayOut, Vector3 wRight, Vector3 wOut,
            float townX, float townZ, List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            const float nearCurb = 7.0f; // +5.5..8.0 m toward the lower-right foreground, inside the 3.3 m yellow bay
            float sx = cx + wOut.X * bayOut + wRight.X * nearCurb;
            float sz = cz + wOut.Z * bayOut + wRight.Z * nearCurb;
            float dtx = sx - townX, dtz = sz - townZ;
            if (dtx * dtx + dtz * dtz < 10f * 10f) return; // keep 05's central melee duel unobstructed
            if (HasAnchorWithin(vehicleAnchors, sx, sz, 6f) || InDriveway(sx, sz)) return;
            float roadY = SampleNearestRoadDeckY(sx, sz);
            PlaceCurbParkedSedan(sx, roadY, sz, wRight); // low sedan profile â never blocks the entrance or produce displays
            EmitTrafficCone(cx, roadY, cz, bayOut + 1.08f, nearCurb - 2.35f, wRight, wOut, buf); // orange cone at the rear bumper
            vehicleAnchors.Add(new Vector2(sx, sz));
        }

        private void StageMarketLoadingBay(

            float cx, float cz, float bayOut, Vector3 wRight, Vector3 wOut,
            float townX, float townZ, List<Vector2> vehicleAnchors, ShopfrontBuffers buf)
        {
            StageMarketNearBaySedan(cx, cz, bayOut, wRight, wOut, townX, townZ, vehicleAnchors, buf);
            const float downCurb = 8.5f; // +7..10 m down-curb from the entrance, keeping the through-lane clear
            float vanX = cx + wOut.X * bayOut + wRight.X * downCurb;
            float vanZ = cz + wOut.Z * bayOut + wRight.Z * downCurb;
            float dtx = vanX - townX, dtz = vanZ - townZ;
            if (dtx * dtx + dtz * dtz < 18f * 18f) return; // keep clear of 05's combat center
            if (HasAnchorWithin(vehicleAnchors, vanX, vanZ, 10f) || InDriveway(vanX, vanZ)) return;
            float roadY = SampleNearestRoadDeckY(vanX, vanZ);
            PlaceCurbDeliveryVan(vanX, roadY, vanZ, wRight);
            EmitSlattedCargoCluster(cx, roadY, cz, bayOut - 0.20f, downCurb - 2.6f, wRight, wOut, withTarp: false, buf);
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
                int proto = mesh == null ? -1 : AddProto(new ProtoMesh { Name = id, Mesh = mesh, VisibleM = 450f, BaseH = 2.0f });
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
                VisibleM = 450f,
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
