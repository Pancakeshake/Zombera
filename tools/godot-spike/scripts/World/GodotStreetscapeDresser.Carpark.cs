// GodotStreetscapeDresser.Carpark.cs — Track A R23a production commercial car park:
// sizes the dark-asphalt apron strictly inside off-road space (single-row when shallow so zero
// asphalt or aisle stripe pokes into the road), lays a terrain-conforming 5.5 m paved driveway
// crossing the green grass verge flush to the kerb, removes stray grass-parked rear cars near
// the lot, and parks vehicles strictly inside marked asphalt stalls with >= 0.8 m margin.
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
        private const float DrivewayWidthM = 5.5f;
        private const float ApronCarMarginM = 0.85f;

        private WorldSimBuildingMeta _carparkBuilding;
        private Vector2 _carparkOrigin;  // apron min corner (world XZ)
        private Vector2 _carparkAxisU;   // along the stall rows (unit, world)
        private Vector2 _carparkAxisV;   // building -> road (unit, world)
        private float _carparkLenU, _carparkLenV;
        private float _carparkDriveLen;
        private bool _carparkSingleRow;
        private bool _hasCarpark;

        private Rect2 PlanCommercialCarpark()
        {
            var b = FindCommercialBuilding();
            if (b == null) return new Rect2();
            var near = ResidentialPodiumGrader.FindNearestRoad(_scene, b.X, b.Z);
            if (near == null) return new Rect2();
            var road = near.Value;

            var toRoad = new Vector2(road.X - b.X, road.Z - b.Z);
            _carparkAxisV = Math.Abs(toRoad.X) >= Math.Abs(toRoad.Y)
                ? new Vector2(Math.Sign(toRoad.X), 0f)
                : new Vector2(0f, Math.Sign(toRoad.Y));
            if (_carparkAxisV == Vector2.Zero) _carparkAxisV = new Vector2(1f, 0f);
            _carparkAxisU = new Vector2(-_carparkAxisV.Y, _carparkAxisV.X);

            // Exact half-extent of the rotated building along V so the apron starts flush outside the wall.
            float cosY = MathF.Cos(b.YawRad), sinY = MathF.Sin(b.YawRad);
            float halfV = 0.5f * (MathF.Abs(cosY * _carparkAxisV.X - sinY * _carparkAxisV.Y) * b.Width
                                + MathF.Abs(sinY * _carparkAxisV.X + cosY * _carparkAxisV.Y) * b.Depth);
            float startDist = halfV + 0.8f;
            float distToRoadKerb = MathF.Max(startDist + 7.0f, toRoad.Dot(_carparkAxisV) - road.HalfWidth);
            float totalGap = distToRoadKerb - startDist;

            // Leave >= 2.2 m for the green grass verge crossed by a dedicated paved driveway apron.
            const float vergePadM = 2.2f;
            float availLotV = MathF.Max(StallD + 1.8f, totalGap - vergePadM);
            _carparkLenU = StallsPerRow * StallW;

            if (availLotV < 2f * StallD + AisleW)
            {
                _carparkSingleRow = true;
                _carparkLenV = Math.Clamp(availLotV, StallD + 2.0f, StallD + 4.2f);
            }
            else
            {
                _carparkSingleRow = false;
                _carparkLenV = 2f * StallD + AisleW + 1.2f;
            }

            var start = new Vector2(b.X, b.Z) + _carparkAxisV * startDist;
            _carparkOrigin = start - _carparkAxisU * (_carparkLenU * 0.5f);
            _carparkDriveLen = MathF.Max(1.4f, totalGap - _carparkLenV + 0.15f);
            _carparkBuilding = b;
            _hasCarpark = true;

            // Register driveway corridor so LoadAll keeps fences clear of the commercial entry apron.
            var driveMid = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f) + _carparkAxisV * (_carparkLenV + _carparkDriveLen * 0.5f);
            AddDriveway(driveMid.X, driveMid.Y);

            return ComputeCarparkWorldAabb(_carparkLenV + _carparkDriveLen);
        }

        private void RenderCommercialCarpark()
        {
            if (!_hasCarpark) return;
            CleanGrassParkedCarsNearCarpark();

            var lotMat = new StandardMaterial3D { AlbedoColor = new Color(0.13f, 0.13f, 0.14f), Roughness = 0.90f };
            var kerbMat = new StandardMaterial3D { AlbedoColor = new Color(0.62f, 0.60f, 0.57f), Roughness = 0.88f };

            // Terrain-conforming dark asphalt carpark apron (never sinks under grass or pokes into the road).
            AddConformedQuad("CarparkApron", 0f, _carparkLenU, 0f, _carparkLenV, 6, 5, 0.07f, lotMat);

            // Clip driveway far edge cleanly onto the road kerb shoulder so zero green sliver interrupts entry.
            float driveLen = ClampDrivewayToKerb(_carparkDriveLen + 0.35f);
            if (driveLen >= 0.6f)
            {
                float dU0 = (_carparkLenU - DrivewayWidthM) * 0.5f;
                float dU1 = dU0 + DrivewayWidthM;
                float dV0 = _carparkLenV - 0.12f;
                float dV1 = _carparkLenV + driveLen;
                AddConformedQuad("CarparkDriveway", dU0, dU1, dV0, dV1, 4, 4, 0.18f, lotMat);
                // Crisp concrete dropped-kerb side edging framing the driveway crossing over the grass verge.
                AddConformedQuad("CarparkDriveKerbL", dU0 - 0.32f, dU0, dV0 + 0.10f, dV1 - 0.12f, 2, 4, 0.19f, kerbMat);
                AddConformedQuad("CarparkDriveKerbR", dU1, dU1 + 0.32f, dV0 + 0.10f, dV1 - 0.12f, 2, 4, 0.19f, kerbMat);
            }

            var rot = Mathf.Atan2(_carparkAxisU.X, _carparkAxisU.Y);
            AddBayStripes(rot);
            int parked = ParkCars();
            GD.Print($"[CARPARK] singleRow={_carparkSingleRow} apron={_carparkLenU:F1}x{_carparkLenV:F1}m drive={driveLen:F1}m parked={parked}");
        }

        private float ClampDrivewayToKerb(float rawLen)
        {
            var uMid = _carparkLenU * 0.5f;
            float len = rawLen;
            for (var step = 0; step < 6 && len > 0.6f; step++)
            {
                var farPt = _carparkOrigin + _carparkAxisU * uMid + _carparkAxisV * (_carparkLenV + len);
                if (ResidentialPodiumGrader.FindNearestRoad(_scene, farPt.X, farPt.Y) is { } fr && fr.Dist < fr.HalfWidth - 0.15f)
                    len -= (fr.HalfWidth - 0.15f - fr.Dist);
                else break;
            }
            return MathF.Max(0f, len);
        }

        private void AddConformedQuad(
            string name, float u0, float u1, float v0, float v1, int segU, int segV, float yLift, Material mat)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            var grid = new Vector3[segU + 1, segV + 1];
            for (var iu = 0; iu <= segU; iu++)
            {
                float u = Mathf.Lerp(u0, u1, iu / (float)segU);
                for (var iv = 0; iv <= segV; iv++)
                {
                    float v = Mathf.Lerp(v0, v1, iv / (float)segV);
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * v;
                    grid[iu, iv] = new Vector3(p.X, _ground.Sample(p.X, p.Y) + yLift, p.Y);
                }
            }
            for (var iu = 0; iu < segU; iu++)
            for (var iv = 0; iv < segV; iv++)
            {
                EmitUpTri(st, grid[iu, iv], grid[iu + 1, iv], grid[iu + 1, iv + 1]);
                EmitUpTri(st, grid[iu, iv], grid[iu + 1, iv + 1], grid[iu, iv + 1]);
            }
            var mesh = st.Commit();
            mesh.SurfaceSetMaterial(0, mat);
            _root.AddChild(new MeshInstance3D { Name = name, Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        private static void EmitUpTri(SurfaceTool st, Vector3 a, Vector3 b, Vector3 c)
        {
            var fn = (b - a).Cross(c - a);
            if (fn.Y > 0f) (b, c) = (c, b); // Godot front-face winding faces +Y
            st.SetNormal(Vector3.Up); st.AddVertex(a);
            st.SetNormal(Vector3.Up); st.AddVertex(b);
            st.SetNormal(Vector3.Up); st.AddVertex(c);
        }

        // White bay stripes strictly inside the asphalt apron; zero aisle line on single-row shallow lots.
        private void AddBayStripes(float rotY)
        {
            var lines = new List<Vector3>();
            var lens = new List<float>();
            var isAisleFlags = new List<bool>();
            int rowCount = _carparkSingleRow ? 1 : 2;
            for (var side = 0; side < rowCount; side++)
            {
                float v = side == 0 ? 0.45f + StallD * 0.5f : _carparkLenV - 0.45f - StallD * 0.5f;
                for (var i = 0; i <= StallsPerRow; i++)
                {
                    var p = _carparkOrigin + _carparkAxisU * (i * StallW) + _carparkAxisV * v;
                    lines.Add(new Vector3(p.X, _ground.Sample(p.X, p.Y) + 0.088f, p.Y));
                    lens.Add(StallD - 0.25f);
                    isAisleFlags.Add(false);
                }
            }
            if (!_carparkSingleRow)
            {
                var ac = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f) + _carparkAxisV * (_carparkLenV * 0.5f);
                lines.Add(new Vector3(ac.X, _ground.Sample(ac.X, ac.Y) + 0.088f, ac.Y));
                lens.Add(_carparkLenU - 0.6f);
                isAisleFlags.Add(true);
            }

            var box = new BoxMesh { Size = new Vector3(0.12f, 0.02f, 1f) };
            box.Material = new StandardMaterial3D { AlbedoColor = new Color(0.9f, 0.9f, 0.88f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = box, InstanceCount = lines.Count };
            var buf = new float[lines.Count * 12];
            for (var i = 0; i < lines.Count; i++)
            {
                var basis = new Basis(Vector3.Up, isAisleFlags[i] ? rotY : rotY + Mathf.Pi * 0.5f) * Basis.FromScale(new Vector3(1f, 1f, lens[i]));
                WriteRow(buf, i * 12, basis, lines[i]);
            }
            mm.Buffer = buf;
            _root.AddChild(new MultiMeshInstance3D { Name = "CarparkStripes", Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }

        // Remove any off-road grass/foliage-parked vehicles near the featured commercial lot (e.g. rear grass row).
        private void CleanGrassParkedCarsNearCarpark()
        {
            if (_carparkBuilding == null) return;
            float bx = _carparkBuilding.X, bz = _carparkBuilding.Z;
            const float clearRadiusSq = 68f * 68f;
            int removed = 0;
            foreach (var cell in _cells.Values)
            {
                for (var i = cell.Props.Count - 1; i >= 0; i--)
                {
                    var p = cell.Props[i];
                    if (!IsVehicleProto(p.Proto)) continue;
                    float dx = p.X - bx, dz = p.Z - bz;
                    if (dx * dx + dz * dz > clearRadiusSq) continue;
                    if (IsRoadsideCar(p.X, p.Z)) continue; // keep legitimate street-parked cars
                    if (IsInsideCarparkApron(p.X, p.Z, ApronCarMarginM)) continue;
                    cell.Props.RemoveAt(i);
                    PropCount--;
                    removed++;
                }
            }
            if (removed > 0)
            {
                Skip($"carpark-grass-cars:{removed}");
                GD.Print($"[CARPARK] removedOffRoadGrassCars={removed}");
            }
        }

        private bool IsRoadsideCar(float x, float z)
        {
            if (_fields != null) return _fields.RoadEdgeDist(x, z) <= 0.35f;
            return ResidentialPodiumGrader.FindNearestRoad(_scene, x, z) is { } r && r.Dist <= r.HalfWidth + 0.35f;
        }

        private bool IsVehicleProto(int protoIdx) =>
            protoIdx >= 0 && protoIdx < _protos.Count &&
            _protos[protoIdx].Name.StartsWith("svp_", StringComparison.OrdinalIgnoreCase);

        private bool IsInsideCarparkApron(float x, float z, float margin)
        {
            var rel = new Vector2(x, z) - _carparkOrigin;
            float u = rel.Dot(_carparkAxisU);
            float v = rel.Dot(_carparkAxisV);
            return u >= margin && u <= _carparkLenU - margin && v >= margin && v <= _carparkLenV - margin;
        }

        private int ParkCars()
        {
            string[] fleet = { "Sedan", "Jeep", "Ute" };
            var faceRow0 = Mathf.Atan2(_carparkAxisV.X, _carparkAxisV.Y);
            var faceRow1 = faceRow0 + Mathf.Pi;
            int rowCount = _carparkSingleRow ? 1 : 2;
            var n = 0;
            for (var side = 0; side < rowCount; side++)
            {
                float v = side == 0 ? 0.45f + StallD * 0.5f : _carparkLenV - 0.45f - StallD * 0.5f;
                var yaw = side == 0 ? faceRow0 : faceRow1;
                for (var i = 0; i < StallsPerRow; i++)
                {
                    float u = (i + 0.5f) * StallW;
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * v;
                    if (!IsInsideCarparkApron(p.X, p.Y, ApronCarMarginM)) continue;
                    if (NearOtherBuilding(p.X, p.Y)) continue;
                    var id = ResolveVehicle(fleet[n % fleet.Length], p.X, p.Y);
                    if (id < 0) continue;
                    AddProp(id, p.X, _ground.Sample(p.X, p.Y) + 0.07f, p.Y, yaw, 1f, 1f, 1f);
                    n++;
                }
            }
            return n;
        }

        // Exact OBB clearance check (1.15 m wall pad) so stalls never clip walls or get falsely rejected on long sides.
        private bool NearOtherBuilding(float x, float z)
        {
            if (_scene?.Buildings == null) return false;
            foreach (var b in _scene.Buildings)
            {
                float dx = x - b.X, dz = z - b.Z;
                float maxR = 0.5f * Mathf.Max(b.Width, b.Depth) + 2.0f;
                if (dx * dx + dz * dz > maxR * maxR) continue;
                float c = MathF.Cos(b.YawRad), s = MathF.Sin(b.YawRad);
                float lx = MathF.Abs(dx * c - dz * s);
                float lz = MathF.Abs(dx * s + dz * c);
                if (lx < b.Width * 0.5f + 1.15f && lz < b.Depth * 0.5f + 1.15f) return true;
            }
            return false;
        }

        private Rect2 ComputeCarparkWorldAabb(float lenV)
        {
            var c0 = _carparkOrigin;
            var c1 = _carparkOrigin + _carparkAxisU * _carparkLenU;
            var c2 = c1 + _carparkAxisV * lenV;
            var c3 = _carparkOrigin + _carparkAxisV * lenV;
            float minX = Math.Min(Math.Min(c0.X, c1.X), Math.Min(c2.X, c3.X));
            float minZ = Math.Min(Math.Min(c0.Y, c1.Y), Math.Min(c2.Y, c3.Y));
            float maxX = Math.Max(Math.Max(c0.X, c1.X), Math.Max(c2.X, c3.X));
            float maxZ = Math.Max(Math.Max(c0.Y, c1.Y), Math.Max(c2.Y, c3.Y));
            return new Rect2(minX, minZ, maxX - minX, maxZ - minZ);
        }

        private WorldSimBuildingMeta FindCommercialBuilding()
        {
            var buildings = _scene?.Buildings;
            if (buildings == null || buildings.Count == 0) return null;
            int i = GodotQaShotPlan.FindCommercial(buildings, _focus, 450f);
            return i < 0 ? null : buildings[i];
        }
    }
}
