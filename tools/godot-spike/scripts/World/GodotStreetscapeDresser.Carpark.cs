// GodotStreetscapeDresser.Carpark.cs — critic DEFECT #3: a real commercial car park.
// Lays one dark-asphalt apron on the street side of the featured commercial building, paints white
// bay stripes + a maneuvering aisle, culls trees in its footprint (PlanCommercialCarpark feeds the
// tree skip in .Load.cs), and parks cars in the marked stalls by reusing ResolveVehicle + AddProp.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private const float StallW = 2.6f, StallD = 5.0f, AisleW = 6.0f;
        private const int StallsPerRow = 5;
        private const float BaySetback = 2.0f; // gap from building wall to first stalls

        private Vector2 _carparkOrigin;  // apron min corner (world XZ)
        private Vector2 _carparkAxisU;   // along the stall rows (unit, world)
        private Vector2 _carparkAxisV;   // building -> road (unit, world)
        private float _carparkLenU, _carparkLenV;
        private float _carparkDriveLen;
        private bool _hasCarpark;

        // Picks the featured commercial building and the street it faces, then sizes an axis-rect apron
        // between the building wall and that street. Returns the world-AABB footprint for tree culling.
        private Rect2 PlanCommercialCarpark()
        {
            var b = FindCommercialBuilding();
            if (b == null) return new Rect2();
            var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
            if (near == null) return new Rect2();
            var road = near.Value;

            // V points from the building toward the nearest road, snapped to the dominant world axis so
            // the apron, stripes and AABB tree-cull all stay axis-aligned.
            // shortcut: world-axis apron, upgrade to building-yaw-aligned if a shot shows a skewed slab.
            var toRoad = new Vector2(road.X - b.X, road.Z - b.Z);
            _carparkAxisV = Math.Abs(toRoad.X) >= Math.Abs(toRoad.Y)
                ? new Vector2(Math.Sign(toRoad.X), 0f)
                : new Vector2(0f, Math.Sign(toRoad.Y));
            if (_carparkAxisV == Vector2.Zero) _carparkAxisV = new Vector2(1f, 0f);
            _carparkAxisU = new Vector2(-_carparkAxisV.Y, _carparkAxisV.X);

            _carparkLenU = StallsPerRow * StallW;              // row length
            _carparkLenV = BaySetback + 2f * StallD + AisleW;  // two stall rows + aisle
            var half = Math.Max(b.Width, b.Depth) * 0.5f;
            // Start just outside the building wall on the road side.
            // Keep lot paving/stripe paint behind the outer road curb: pull the whole lot back along V
            // (apron, stripes and bays all derive from start) if its street edge would cross the curb.
            // Leave a paved driveway apron/aisle between the stalls and the travel lane (R15 shot 03 #1).
            var curb = road.HalfWidth + 7.7f; // pull the whole lot ~4.5m back off the road for a driveway verge + maneuvering lane
            var overshoot = Mathf.Max(0f, (half + 1f + _carparkLenV) - (toRoad.Dot(_carparkAxisV) - curb));
            float minOffset = half + 0.6f; // never let overshoot pull the lot inside the footprint (R16 shot 03 cars buried)
            var start = new Vector2(b.X, b.Z) + _carparkAxisV * Mathf.Max(minOffset, half + 1.0f - overshoot);
            _carparkOrigin = start - _carparkAxisU * (_carparkLenU * 0.5f);
            _hasCarpark = true;
            _carparkDriveLen = Mathf.Max(0f,
                toRoad.Dot(_carparkAxisV) - road.HalfWidth - Mathf.Max(minOffset, half + 1.0f - overshoot) - _carparkLenV - 2.2f); // stop short of the road edge stripe

            // Four corners -> world AABB for the tree cull.
            var c0 = _carparkOrigin;
            var c1 = _carparkOrigin + _carparkAxisU * _carparkLenU;
            var c2 = c1 + _carparkAxisV * _carparkLenV;
            var c3 = _carparkOrigin + _carparkAxisV * _carparkLenV;
            var minX = Math.Min(Math.Min(c0.X, c1.X), Math.Min(c2.X, c3.X));
            var minZ = Math.Min(Math.Min(c0.Y, c1.Y), Math.Min(c2.Y, c3.Y));
            var maxX = Math.Max(Math.Max(c0.X, c1.X), Math.Max(c2.X, c3.X));
            var maxZ = Math.Max(Math.Max(c0.Y, c1.Y), Math.Max(c2.Y, c3.Y));
            return new Rect2(minX, minZ, maxX - minX, maxZ - minZ);
        }

        private void RenderCommercialCarpark()
        {
            if (!_hasCarpark) return;
            var cx = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f) + _carparkAxisV * (_carparkLenV * 0.5f);
            var gy = _ground.Sample(cx.X, cx.Y) + 0.02f; // sit the slab just above terrain to avoid z-fight
            var rot = Mathf.Atan2(_carparkAxisU.X, _carparkAxisU.Y); // Y-rotation of the +X axis to U

            // PlaneMesh.Size.X runs along V (building->road), Size.Y along U (stall rows) for this rot; pass (V,U).
            AddApronSlab(cx, new Vector2(_carparkLenV, _carparkLenU), gy, rot);
            if (_carparkDriveLen > 0.5f) // bridge lot-edge to the near road curb only, never across the road
            {
                // Roads curve: clip the driveway far edge against the nearest road AT the edge, not the building's road.
                var cutEnd = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f) + _carparkAxisV * (_carparkLenV + _carparkDriveLen);
                if (ResidentialPodiumGrader.FindNearestRoad(_scene, cutEnd.X, cutEnd.Y) is { } fr && fr.Dist < fr.HalfWidth + 0.6f)
                    _carparkDriveLen -= fr.HalfWidth + 0.6f - fr.Dist;
                if (_carparkDriveLen >= 0.6f)
                {
                    var driveMid = _carparkLenV + _carparkDriveLen * 0.5f;
                    var cut = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f) + _carparkAxisV * driveMid;
                    AddApronSlab(cut, new Vector2(_carparkDriveLen, 5.0f), _ground.Sample(cut.X, cut.Y) + 0.015f, rot); // runs along V, no lane overhang
                }
            }
            AddBayStripes(gy + 0.01f, rot);
            ParkCars(gy);
        }

        private void AddApronSlab(Vector2 center, Vector2 size, float y, float rotY)
        {
            var mesh = new PlaneMesh { Size = size };
            mesh.Material = new StandardMaterial3D { AlbedoColor = new Color(0.07f, 0.07f, 0.08f), Roughness = 0.9f };
            var mi = new MeshInstance3D { Name = "CarparkApron", Mesh = mesh };
            mi.Transform = new Transform3D(new Basis(Vector3.Up, rotY), new Vector3(center.X, y, center.Y));
            _root.AddChild(mi);
        }

        // One white-box MultiMesh for every painted line: each stall divider + a center aisle lane line.
        private void AddBayStripes(float y, float rotY)
        {
            var lines = new List<Vector3>();   // stripe center (world)
            var lens = new List<float>();      // stripe length along U
            for (var side = 0; side < 2; side++)
            {
                var v = BaySetback - 2.6f + (side == 0 ? StallD * 0.5f : _carparkLenV - BaySetback - StallD * 0.5f);
                for (var i = 0; i <= StallsPerRow; i++)
                {
                    var u = i * StallW;
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * v;
                    lines.Add(new Vector3(p.X, y, p.Y));
                    lens.Add(StallD);
                }
            }
            // Aisle centre line down the middle, running along U.
            var ac = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f) + _carparkAxisV * (_carparkLenV * 0.5f);
            lines.Add(new Vector3(ac.X, y, ac.Y));
            lens.Add(_carparkLenU);

            var box = new BoxMesh { Size = new Vector3(0.12f, 0.02f, 1f) };
            box.Material = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.9f, 0.88f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = box, InstanceCount = lines.Count };
            var buf = new float[lines.Count * 12];
            for (var i = 0; i < lines.Count; i++)
            {
                var isAisle = i == lines.Count - 1;
                var basis = new Basis(Vector3.Up, isAisle ? rotY : rotY + Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(1f, 1f, lens[i]));
                WriteRow(buf, i * 12, basis, lines[i]);
            }
            mm.Buffer = buf;
            _root.AddChild(new MultiMeshInstance3D { Name = "CarparkStripes", Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        // Parks one car per stall by reusing the vehicle loader (ResolveVehicle) and prop batching (AddProp).
        private void ParkCars(float y)
        {
            string[] fleet = { "Sedan", "Jeep", "Ute" }; // ResolveVehicle keys off these substrings
            var faceRow0 = Mathf.Atan2(_carparkAxisV.X, _carparkAxisV.Y);   // nose toward aisle
            var faceRow1 = faceRow0 + Mathf.Pi;
            var n = 0;
            for (var side = 0; side < 2; side++)
            {
                var v = BaySetback - 2.6f + (side == 0 ? StallD * 0.5f : _carparkLenV - BaySetback - StallD * 0.5f);
                var yaw = side == 0 ? faceRow0 : faceRow1;
            var rowMid = _carparkOrigin + _carparkAxisU * (StallsPerRow * 0.5f * StallW) + _carparkAxisV * v;
            if (ResidentialPodiumGrader.FindNearestRoad(_scene, rowMid.X, rowMid.Y) is { } rd && rd.Dist < rd.HalfWidth + 3.0f) continue;
                for (var i = 0; i < StallsPerRow; i++)
                {
                    var u = (i + 0.5f) * StallW;
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * v;
                    if (NearOtherBuilding(p.X, p.Y)) continue; // never park in a planted gap/alley behind a building
                    var id = ResolveVehicle(fleet[n % fleet.Length], p.X, p.Y);
                    if (id < 0) continue;
                    AddProp(id, p.X, y, p.Y, yaw, 1f, 1f, 1f);
                    n++;
                }
            }
        }

        // Reject a stall whose car would sit within 1.8 m of any building wall (circle approx of the footprint).
        private bool NearOtherBuilding(float x, float z)
        {
            if (_scene?.Buildings == null) return false;
            foreach (var b in _scene.Buildings)
            {
                float r = 0.5f * Mathf.Max(b.Width, b.Depth) + 1.8f;
                float dx = b.X - x, dz = b.Z - z;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        // Same building the 03 carpark shot frames: GodotQaShotPlan.FindCommercial, bounded to 450m of the city focus.
        private WorldSimBuildingMeta FindCommercialBuilding()
        {
            var buildings = _scene?.Buildings;
            if (buildings == null || buildings.Count == 0) return null;
            int i = GodotQaShotPlan.FindCommercial(buildings, _focus, 450f);
            return i < 0 ? null : buildings[i];
        }
    }
}
