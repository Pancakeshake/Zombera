// GodotStreetscapeDresser.Carpark.cs — Track A R24-A1 commercial car park:
// aligns the paved dark-asphalt lot flush with the commercial facade and street kerb, provides a
// generous maneuvering forecourt in front of 5 marked stalls with concrete wheel-stops and yellow
// keep-clear entry markings, and bridges cleanly OVER the raised sidewalk + green verge (+0.31 m)
// via a pole-clear 6.8 m dropped-kerb driveway with flared concrete apron wings and entry arrows.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private const float StallW = 2.70f, StallD = 4.40f, AisleW = 5.60f;
        private const float ApronSidePad = 1.05f;
        private const int StallsPerRow = 5;
        private const float DrivewayWidthM = 7.00f;
        private const float ApronCarMarginM = 0.80f;
        // RoadMeshStreamBuilder strip outside carriageway HalfWidth: curb (0.28) + verge (0.88) + sidewalk (1.45) = 2.61 m.
        private const float RoadCorridorOutsideAsphaltM = 2.61f;
        private const float ApronLiftM = 0.10f;
        private const float SidewalkOverpassLiftM = 0.385f; // clears ZomberaRoads sidewalk + verge (~0.31 m) cleanly
        private const float RoadShoulderLiftM = 0.215f;     // blends flush onto ZomberaRoads asphalt (~0.18..0.20 m)

        private WorldSimBuildingMeta _carparkBuilding;
        private float _carparkPullbackM; // matches BuildingKitAssigner forecourt pullback for deep >= 6 m reversing aisle
        private Vector2 _carparkOrigin;  // apron min corner (world XZ)
        private Vector2 _carparkAxisU;   // along stall rows (parallel to facade & road)
        private Vector2 _carparkAxisV;   // building -> road normal (unit, world)
        private float _carparkLenU, _carparkLenV;
        private float _carparkWalkInV;   // v at inner edge of roadside grey sidewalk
        private float _carparkKerbV;     // v at carriageway kerb face
        private float _carparkDriveEndV; // v reaching cleanly into the road shoulder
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
            SelectBuildingAlignedAxes(b, toRoad, out _carparkAxisU, out _carparkAxisV, out var halfV);

            // Match BuildingKitAssigner's deterministic forecourt pullback so the facade sits back and opens a >= 6 m reversing aisle.
            _carparkPullbackM = 0f;
            var useId = BuildingKitMatcher.UseIdOf(b.Use);
            if (BuildingKitAssigner.ComputeCommercialForecourtSetback(
                    b.X, b.Z, b.Width, b.Depth, b.YawRad, 1, useId, _scene, out _, out var pullbackM, out _))
                _carparkPullbackM = pullbackM;

            float startDist = (halfV - _carparkPullbackM) + 0.18f;
            float distToAsphalt = MathF.Max(startDist + 7.2f, toRoad.Dot(_carparkAxisV) - road.HalfWidth);
            float totalToAsphalt = distToAsphalt - startDist;
            float totalToWalkIn = MathF.Max(5.8f, totalToAsphalt - RoadCorridorOutsideAsphaltM);

            _carparkLenU = StallsPerRow * StallW + 2f * ApronSidePad;
            if (totalToWalkIn < 2f * StallD + AisleW)
            {
                _carparkSingleRow = true;
                _carparkLenV = Math.Clamp(totalToWalkIn + 0.12f, StallD + 2.4f, 12.2f);
            }
            else
            {
                _carparkSingleRow = false;
                _carparkLenV = 2f * StallD + AisleW + 1.0f;
            }

            _carparkWalkInV = MathF.Max(_carparkLenV - 0.12f, totalToWalkIn);
            _carparkKerbV = MathF.Max(_carparkWalkInV + 1.8f, totalToAsphalt - 0.15f);
            _carparkDriveEndV = totalToAsphalt + 1.10f;

            var start = new Vector2(b.X, b.Z) + _carparkAxisV * startDist;
            _carparkOrigin = start - _carparkAxisU * (_carparkLenU * 0.5f);
            _carparkBuilding = b;
            _hasCarpark = true;

            var driveMid = _carparkOrigin + _carparkAxisU * (_carparkLenU * 0.5f)
                         + _carparkAxisV * ((_carparkWalkInV + _carparkKerbV) * 0.5f);
            AddDriveway(driveMid.X, driveMid.Y);

            return ComputeCarparkWorldAabb(_carparkDriveEndV);
        }

        private static void SelectBuildingAlignedAxes(
            WorldSimBuildingMeta b, Vector2 toRoad, out Vector2 axisU, out Vector2 axisV, out float halfV)
        {
            float c = MathF.Cos(b.YawRad), s = MathF.Sin(b.YawRad);
            var localX = new Vector2(c, -s);
            var localZ = new Vector2(s, c);
            float dotX = toRoad.Dot(localX), dotZ = toRoad.Dot(localZ);
            if (MathF.Abs(dotX) >= MathF.Abs(dotZ))
            {
                axisV = dotX >= 0f ? localX : -localX;
                halfV = b.Width * 0.5f;
            }
            else
            {
                axisV = dotZ >= 0f ? localZ : -localZ;
                halfV = b.Depth * 0.5f;
            }
            if (axisV.LengthSquared() < 0.01f) axisV = new Vector2(0f, 1f);
            axisU = new Vector2(-axisV.Y, axisV.X);
        }

        private void RenderCommercialCarpark()
        {
            if (!_hasCarpark) return;
            CleanGrassParkedCarsNearCarpark();

            var lotMat = new StandardMaterial3D { AlbedoColor = new Color(0.20f, 0.20f, 0.22f), Roughness = 0.88f };
            var kerbMat = new StandardMaterial3D { AlbedoColor = new Color(0.68f, 0.66f, 0.63f), Roughness = 0.86f };

            // Terrain-conforming dark asphalt carpark apron flush with the commercial wall and sidewalk edge.
            AddConformedQuad("CarparkApron", 0f, _carparkLenU, 0f, _carparkLenV, 6, 5, ApronLiftM, lotMat);

            float driveCenterU = ChooseClearDrivewayCenterU();
            float dU0 = driveCenterU - DrivewayWidthM * 0.5f;
            float dU1 = driveCenterU + DrivewayWidthM * 0.5f;
            float dV0 = MathF.Max(StallD + 0.45f, _carparkLenV - 1.65f);
            float dV1 = ClampDrivewayToRoadShoulder(driveCenterU, _carparkDriveEndV);

            AddApronCurbs(dU0, dU1, kerbMat);
            if (dV1 > _carparkLenV + 0.6f)
            {
                const float asphaltFlare = 0.55f;
                AddRampedDrivewayMesh("CarparkDriveway", dU0, dU1, -asphaltFlare, asphaltFlare, dV0, dV1, dV0, dV1, 0f, lotMat);
                // Flared light-concrete dropped-kerb wings hugging the 6.8->7.9 m splayed entrance mouth.
                float flareV0 = _carparkWalkInV - 0.20f;
                float flareV1 = MathF.Min(dV1 - 0.15f, _carparkKerbV + 0.45f);
                AddRampedDrivewayMesh("CarparkDriveFlareL", dU0 - 0.44f, dU0, -(asphaltFlare + 0.46f), -asphaltFlare, flareV0, flareV1, dV0, dV1, 0.016f, kerbMat);
                AddRampedDrivewayMesh("CarparkDriveFlareR", dU1, dU1 + 0.44f, asphaltFlare, asphaltFlare + 0.46f, flareV0, flareV1, dV0, dV1, 0.016f, kerbMat);
            }

            var rotU = Mathf.Atan2(_carparkAxisU.X, _carparkAxisU.Y);
            AddBayStripesAndWheelStops(rotU, kerbMat);
            AddSingleArrowEntryMarkings(rotU, driveCenterU, dU0, dU1, dV1);
            RenderAdjacentCommercialApproach(kerbMat);
            int parked = ParkCars();
            GD.Print($"[CARPARK] singleRow={_carparkSingleRow} apron={_carparkLenU:F1}x{_carparkLenV:F1}m drive={dV1 - _carparkLenV:F1}m centerU={driveCenterU:F1} parked={parked}");
        }

        // Crisp single inbound arrow clearly inside the carpark maneuvering aisle (removes crowded outer street-edge arrow).
        private void AddSingleArrowEntryMarkings(float rotU, float driveCenterU, float dU0, float dU1, float dV1)
        {
            var whites = new List<Transform3D>();
            var yellows = new List<Transform3D>();
            float dV0 = MathF.Max(StallD + 0.45f, _carparkLenV - 1.65f);
            float rotIntoLot = Mathf.Atan2(-_carparkAxisV.X, -_carparkAxisV.Y);
            float aisleDepth = _carparkLenV - (StallD + 0.25f);

            // ONE centered white inbound arrow clearly inside the carpark lot's maneuvering aisle.
            float vAisleArrow = MathF.Min(_carparkLenV - 1.75f, StallD + MathF.Max(1.45f, aisleDepth * 0.56f));
            AppendArrow(whites, driveCenterU, vAisleArrow, ApronLiftM + 0.022f, rotIntoLot, 0.92f);

            if (_carparkSingleRow && aisleDepth >= 4.2f)
                AppendAisleGuideDashes(whites, rotU, StallD + 0.25f + aisleDepth * 0.48f, driveCenterU);

            float vThresh = MathF.Min(dV1 - 0.22f, _carparkKerbV + 0.25f);
            float threshLift = DrivewayLiftAt(vThresh, dV0, dV1) + 0.022f;
            for (var k = 0; k < 5; k++)
            {
                float u = Mathf.Lerp(dU0 + 0.55f, dU1 - 0.55f, k / 4f);
                var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * vThresh;
                whites.Add(new Transform3D(
                    new Basis(Vector3.Up, rotU) * Basis.FromScale(new Vector3(0.22f, 0.02f, 0.85f)),
                    new Vector3(p.X, _ground.Sample(p.X, p.Y) + threshLift, p.Y)));
            }

            float vHatch = _carparkLenV - 1.15f;
            AppendYellowHatch(yellows, 0.45f, MathF.Max(0.85f, dU0 - 0.35f), vHatch, rotU);
            AppendYellowHatch(yellows, MathF.Min(_carparkLenU - 0.85f, dU1 + 0.35f), _carparkLenU - 0.45f, vHatch, rotU);

            var whiteMat = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.95f, 0.93f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            var yellowMat = new StandardMaterial3D { AlbedoColor = new Color(0.93f, 0.74f, 0.14f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded };
            AddBoxMultiMesh("CarparkEntryArrow", whites, whiteMat, false);
            AddBoxMultiMesh("CarparkYellowMarkings", yellows, yellowMat, false);
        }

        private void AddApronCurbs(float dU0, float dU1, Material kerbMat)
        {
            const float curbW = 0.24f;
            const float curbLift = ApronLiftM + 0.032f;
            AddConformedQuad("CarparkCurbL", -curbW, 0.02f, 0f, _carparkLenV, 2, 4, curbLift, kerbMat);
            AddConformedQuad("CarparkCurbR", _carparkLenU - 0.02f, _carparkLenU + curbW, 0f, _carparkLenV, 2, 4, curbLift, kerbMat);
            if (dU0 > 0.6f)
                AddConformedQuad("CarparkCurbFrontL", 0f, dU0, _carparkLenV - 0.24f, _carparkLenV + 0.02f, 3, 2, curbLift, kerbMat);
            if (_carparkLenU - dU1 > 0.6f)
                AddConformedQuad("CarparkCurbFrontR", dU1, _carparkLenU, _carparkLenV - 0.24f, _carparkLenV + 0.02f, 3, 2, curbLift, kerbMat);
        }

        // Shift driveway entrance clear of any verge utility pole/lamp while keeping wires intact.
        private float ChooseClearDrivewayCenterU()
        {
            float minC = DrivewayWidthM * 0.5f + 0.35f;
            float maxC = _carparkLenU - DrivewayWidthM * 0.5f - 0.35f;
            float defC = _carparkLenU * 0.5f;
            if (minC >= maxC) return defC;

            float bestC = defC;
            float bestScore = ScoreDrivewayCenter(defC);
            if (bestScore <= 0.01f) return defC;
            for (var s = 0; s <= 12; s++)
            {
                float c = Mathf.Lerp(minC, maxC, s / 12f);
                float score = ScoreDrivewayCenter(c) + MathF.Abs(c - defC) * 0.02f;
                if (score >= bestScore) continue;
                bestScore = score;
                bestC = c;
            }
            return bestC;
        }

        private float ScoreDrivewayCenter(float centerU)
        {
            float uMin = centerU - DrivewayWidthM * 0.5f - 0.55f;
            float uMax = centerU + DrivewayWidthM * 0.5f + 0.55f;
            float vMin = _carparkWalkInV - 0.4f;
            float vMax = _carparkKerbV + 0.6f;
            float penalty = 0f;
            foreach (var cell in _cells.Values)
            {
                for (var i = 0; i < cell.Props.Count; i++)
                {
                    var p = cell.Props[i];
                    if (!IsVergeObstacleProto(p.Proto)) continue;
                    var rel = new Vector2(p.X, p.Z) - _carparkOrigin;
                    float u = rel.Dot(_carparkAxisU), v = rel.Dot(_carparkAxisV);
                    if (u >= uMin && u <= uMax && v >= vMin && v <= vMax)
                        penalty += 10f - MathF.Abs(u - centerU);
                }
            }
            return penalty;
        }

        private bool IsVergeObstacleProto(int protoIdx)
        {
            if (protoIdx < 0 || protoIdx >= _protos.Count) return false;
            var n = _protos[protoIdx].Name;
            return n.Contains("pole", StringComparison.OrdinalIgnoreCase)
                || n.Contains("lamp", StringComparison.OrdinalIgnoreCase)
                || n.Contains("hydrant", StringComparison.OrdinalIgnoreCase);
        }

        // Extend driveway cleanly into the outer road lane shoulder while staying >= 1.65 m clear of the road centerline.
        private float ClampDrivewayToRoadShoulder(float uCenter, float rawEndV)
        {
            float endV = rawEndV;
            for (var step = 0; step < 6 && endV > _carparkLenV + 0.6f; step++)
            {
                var farPt = _carparkOrigin + _carparkAxisU * uCenter + _carparkAxisV * endV;
                if (ResidentialPodiumGrader.FindNearestRoad(_scene, farPt.X, farPt.Y) is not { } fr) break;
                float minCenterDist = MathF.Max(1.65f, fr.HalfWidth - 1.15f);
                if (fr.Dist < minCenterDist) endV -= (minCenterDist - fr.Dist);
                else break;
            }
            return MathF.Max(_carparkLenV + 0.6f, endV);
        }

        private float DrivewayLiftAt(float v, float vStart, float vEnd)
        {
            if (v <= _carparkWalkInV)
            {
                float t = Math.Clamp((v - vStart) / MathF.Max(0.25f, _carparkWalkInV - vStart), 0f, 1f);
                return Mathf.Lerp(ApronLiftM + 0.016f, SidewalkOverpassLiftM, t * t * (3f - 2f * t));
            }
            if (v <= _carparkKerbV) return SidewalkOverpassLiftM;
            float td = Math.Clamp((v - _carparkKerbV) / MathF.Max(0.25f, vEnd - _carparkKerbV), 0f, 1f);
            return Mathf.Lerp(SidewalkOverpassLiftM, RoadShoulderLiftM, td);
        }

        private void AddRampedDrivewayMesh(
            string name, float u0, float u1, float flareLeft, float flareRight,
            float v0, float v1, float rampV0, float rampV1, float extraLift, Material mat)
        {
            const int segU = 4, segV = 8;
            var grid = new Vector3[segU + 1, segV + 1];
            float rampSpan = MathF.Max(0.25f, rampV1 - rampV0);
            for (var iv = 0; iv <= segV; iv++)
            {
                float v = Mathf.Lerp(v0, v1, iv / (float)segV);
                float ft = Math.Clamp((v - rampV0) / rampSpan, 0f, 1f);
                ft *= ft;
                float rowU0 = u0 + flareLeft * ft, rowU1 = u1 + flareRight * ft;
                float lift = DrivewayLiftAt(v, rampV0, rampV1) + extraLift;
                for (var iu = 0; iu <= segU; iu++)
                {
                    var p = _carparkOrigin + _carparkAxisU * Mathf.Lerp(rowU0, rowU1, iu / (float)segU) + _carparkAxisV * v;
                    grid[iu, iv] = new Vector3(p.X, _ground.Sample(p.X, p.Y) + lift, p.Y);
                }
            }
            CommitSurfaceGrid(name, grid, segU, segV, mat);
        }

        private void AddConformedQuad(
            string name, float u0, float u1, float v0, float v1, int segU, int segV, float yLift, Material mat)
        {
            var grid = new Vector3[segU + 1, segV + 1];
            for (var iu = 0; iu <= segU; iu++)
            {
                float u = Mathf.Lerp(u0, u1, iu / (float)segU);
                for (var iv = 0; iv <= segV; iv++)
                {
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * Mathf.Lerp(v0, v1, iv / (float)segV);
                    grid[iu, iv] = new Vector3(p.X, _ground.Sample(p.X, p.Y) + yLift, p.Y);
                }
            }
            CommitSurfaceGrid(name, grid, segU, segV, mat);
        }

        private void CommitSurfaceGrid(string name, Vector3[,] grid, int segU, int segV, Material mat)
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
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
                float v = side == 0 ? 0.22f + StallD * 0.5f : _carparkLenV - 0.22f - StallD * 0.5f;
                var yaw = side == 0 ? faceRow0 : faceRow1;
                for (var i = 0; i < StallsPerRow; i++)
                {
                    float u = ApronSidePad + (i + 0.5f) * StallW;
                    var p = _carparkOrigin + _carparkAxisU * u + _carparkAxisV * v;
                    if (!IsInsideCarparkApron(p.X, p.Y, ApronCarMarginM)) continue;
                    if (NearOtherBuilding(p.X, p.Y)) continue;
                    var id = ResolveVehicle(fleet[n % fleet.Length], p.X, p.Y);
                    if (id < 0) continue;
                    AddProp(id, p.X, _ground.Sample(p.X, p.Y) + ApronLiftM, p.Y, yaw, 1f, 1f, 1f);
                    n++;
                }
            }
            return n;
        }

        // Exact OBB clearance check (1.15 m wall pad) respecting the pulled-back facade of the featured carpark building.
        private bool NearOtherBuilding(float x, float z)
        {
            if (_scene?.Buildings == null) return false;
            foreach (var b in _scene.Buildings)
            {
                if (ReferenceEquals(b, _carparkBuilding) && _carparkPullbackM > 0.01f) continue;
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
