// GodotWalkableSurfaceSampler.cs — Zero-GC 4 m XZ spatial hash grid over the rendered
// RoadNetwork/ZomberaRoads mesh triangles plus road-marking MultiMesh paint strips
// (RoadEdgeFogLines, CarparkStripes, CarparkYellowMarkings, CarparkEntryArrow) and raised
// walkable sidewalk slabs (RoadCurbsAndGutters, ShopSidewalk) with exact 2D height sampling.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWalkableSurfaceSampler
    {
        private const float InvCellSize = 0.25f;
        private const float BaryEps = -1e-4f;
        private const float PaintGridPad = 1.05f;
        private const float SidewalkGridPad = 0.56f;
        private const float MaxPaintHalfHeight = 0.08f;
        private const float MinSidewalkHalfSpan = 0.32f; // >= 0.64 m full width & length (excludes poles/rails/copings)
        private const float MaxSidewalkHalfHeight = 3.00f; // <= 6.00 m full height (includes tall retaining banks & sloped bulb-outs)

        private static readonly float[] NudgeRadii = { 1.55f, 2.45f, 3.40f };
        private static readonly float[] NudgeAngleOffsets = { 0f, 0.7854f, -0.7854f, 1.5708f, -1.5708f, 2.3562f, -2.3562f, 3.1416f };

        private struct RoadTri { public float Ax, Ay, Az, Bx, By, Bz, Cx, Cy, Cz; }
        private struct PaintStrip { public float Cx, Cy, Cz, Ux, Uz, Vx, Vz, HalfW, HalfL, SlopeU, SlopeV; public bool IsSidewalk; }
        public readonly struct ParkedVehicleObb
        {
            public readonly float Cx, Cz, FwdX, FwdZ, RightX, RightZ, HalfW, HalfL, MaxR;
            public readonly bool IsVan, IsDynamicTraffic;
            public ParkedVehicleObb(float cx, float cz, float fx, float fz, float rx, float rz, float hw, float hl, bool isVan, bool isDynamicTraffic = false)
            { Cx = cx; Cz = cz; FwdX = fx; FwdZ = fz; RightX = rx; RightZ = rz; HalfW = hw; HalfL = hl; MaxR = MathF.Sqrt(hw * hw + hl * hl) + 0.5f; IsVan = isVan; IsDynamicTraffic = isDynamicTraffic; }
        }

        private readonly List<RoadTri> _tris = new(4096);
        private readonly Dictionary<long, List<int>> _grid = new(2048);
        private readonly List<PaintStrip> _paintStrips = new(3072);
        private readonly Dictionary<long, List<int>> _paintGrid = new(1536);
        private readonly List<MultiMeshInstance3D> _paintNodes = new(8);
        private readonly List<MultiMeshInstance3D> _vehicleNodes = new(16);
        private readonly List<ParkedVehicleObb> _vehicleObbs = new(64);

        private MeshInstance3D _roadNode;
        private Rid _cachedMeshRid;
        private int _cachedSurfaceCount = -1, _scanThrottle, _paintScanThrottle, _vehScanTick;
        private ulong _cachedPaintSig, _cachedVehSig;
        private bool _hasFogLines, _hasSidewalks;
        private Aabb _cachedAabb;
        private Transform3D _cachedXform;
        private Func<float, float, float> _modifiedTerrainSampler;
        private ZomberaMain _hostMain;

        public int IndexedTriangleCount => _tris.Count + _paintStrips.Count;

        public void SetModifiedTerrainSampler(Func<float, float, float> sampler) => SetModifiedTerrainSampler(sampler, null);

        public float SampleModifiedHeight(WorldTerrainSampler terrain, float x, float z) =>
            _modifiedTerrainSampler != null ? _modifiedTerrainSampler(x, z) : (terrain != null ? terrain.Sample(x, z) : 0f);

        public void SyncFromRoot(Node3D worldRoot)
        {
            if (worldRoot == null) return;
            _hostMain ??= worldRoot as ZomberaMain;
            SyncRenderedTerrain(worldRoot);
            SyncWalkableAprons(worldRoot);
            SyncBuildingLotPads(worldRoot);
            SyncRoadMesh(worldRoot);
            SyncPaintNodes(worldRoot);
            SyncVehicleObbs(worldRoot);
        }

        public float SampleGroundY(WorldTerrainSampler terrain, float x, float z)
        {
            if (TryGetEntryAccessY(x, z, true, out var rampY) || TryGetOpenBayFloor(x,z,out rampY)) return rampY;
            var roadY = SampleRoadOnlyY(terrain, x, z);
            if (TrySampleStripTopY(x, z, 0.08f, roadY - 0.05f, roadY + 0.08f, sidewalksOnly: false, out var py) && py + 0.010f > roadY)
                return py + 0.010f;
            return roadY;
        }

        public float SampleActorGroundY(WorldTerrainSampler terrain, float x, float z)
        {
            if (TryGetEntryAccessY(x, z, false, out var entryY)) return entryY;
            var roadY = SampleRoadOnlyY(terrain, x, z);
            var bestY = roadY;
            if (TrySampleStripTopY(x, z, 0.42f, roadY - 0.06f, roadY + 0.55f, sidewalksOnly: false, out var py) && py + 0.014f > bestY)
                bestY = py + 0.014f;
            if (TrySampleStripTopY(x, z, 0.46f, roadY - 0.15f, roadY + 3.60f, sidewalksOnly: true, out var sy) && sy + 0.020f > bestY)
                bestY = sy + 0.020f;
            if (TrySampleApronTopY(x, z, roadY - 0.15f, roadY + MaxExteriorStepUpM, out var ay) && ay + 0.015f > bestY)
                bestY = ay + 0.015f;
            if (_hostMain?.Subsystems?.InteriorSystem is GodotInteriorDresser d && d.TryGetActiveInteriorFloorY(x, z, out var iy) && iy > bestY)
                bestY = iy;
            else if (_hostMain?.EnterableBuildings != null && _hostMain.EnterableBuildings.TryGetActiveBuildingFloorY(x, z, out var by) && by > bestY)
                bestY = by;
            return bestY;
        }

        public bool TryNudgeOffElevatedPaint(
            WorldTerrainSampler terrain, IReadOnlyList<WorldSimBuildingMeta> buildings,
            Vector2[] occupied, int occupiedCount, ref float wx, ref float wz,
            float focusX, float focusZ, float minFocusRadius, float elevatedThreshold = 0.025f)
        {
            if (_paintStrips.Count == 0) return false;
            var roadY = SampleRoadOnlyY(terrain, wx, wz);
            if (!TrySampleStripTopY(wx, wz, 0.95f, roadY + elevatedThreshold, roadY + 0.65f, sidewalksOnly: false, out _)) return false;

            var toFx = focusX - wx; var toFz = focusZ - wz;
            var baseAng = toFx * toFx + toFz * toFz > 1e-4f ? MathF.Atan2(toFz, toFx) : 0f;
            for (var rIdx = 0; rIdx < NudgeRadii.Length; rIdx++)
            {
                var dist = NudgeRadii[rIdx];
                for (var aIdx = 0; aIdx < NudgeAngleOffsets.Length; aIdx++)
                {
                    var ang = baseAng + NudgeAngleOffsets[aIdx];
                    var cx = wx + MathF.Cos(ang) * dist;
                    var cz = wz + MathF.Sin(ang) * dist;
                    if (!IsClearPaintCandidate(terrain, buildings, occupied, occupiedCount, cx, cz, focusX, focusZ, minFocusRadius)) continue;
                    wx = cx; wz = cz;
                    return true;
                }
            }
            return false;
        }

        private void SyncRoadMesh(Node3D worldRoot)
        {
            if (_roadNode == null || !GodotObject.IsInstanceValid(_roadNode) || _roadNode.Mesh == null)
            {
                if (_scanThrottle++ % 15 != 0 && _roadNode == null && _scanThrottle > 2) return;
                _roadNode = FindRoadMeshNode(worldRoot);
                if (_roadNode == null || _roadNode.Mesh == null) return;
            }

            var mesh = _roadNode.Mesh;
            var rid = mesh.GetRid(); var surfCount = mesh.GetSurfaceCount();
            var aabb = mesh.GetAabb(); var xform = _roadNode.GlobalTransform;
            if (rid == _cachedMeshRid && surfCount == _cachedSurfaceCount && aabb == _cachedAabb && xform == _cachedXform) return;

            _cachedMeshRid = rid; _cachedSurfaceCount = surfCount; _cachedAabb = aabb; _cachedXform = xform;
            RebuildSpatialGrid(mesh, xform, surfCount);
        }

        private void SyncPaintNodes(Node3D worldRoot)
        {
            var needScan = !_hasFogLines || !_hasSidewalks || _paintNodes.Count == 0 || HasInvalidNode(_paintNodes);
            if (needScan)
            {
                var tick = _paintScanThrottle++;
                var stride = 10;
                if (tick > 2 && tick % stride != 0) return;
                _paintNodes.Clear();
                _hasFogLines = false; _hasSidewalks = false;
                CollectMatchingMultiMeshes(worldRoot, _paintNodes, vehicles: false);
                for (var i = 0; i < _paintNodes.Count; i++)
                {
                    var n = _paintNodes[i].Name.ToString();
                    if (n.Equals("RoadEdgeFogLines", StringComparison.OrdinalIgnoreCase)) _hasFogLines = true;
                    if (IsWalkableSidewalkNodeName(n)) _hasSidewalks = true;
                }
            }

            var sig = ComputeMultiMeshSignature(_paintNodes);
            if (sig == _cachedPaintSig) return;
            _cachedPaintSig = sig;
            RebuildPaintGrid();
        }

        private static bool HasInvalidNode(List<MultiMeshInstance3D> nodes)
        {
            for (var i = 0; i < nodes.Count; i++)
                if (!GodotObject.IsInstanceValid(nodes[i]) || nodes[i].Multimesh == null) return true;
            return false;
        }

        private static ulong ComputeMultiMeshSignature(List<MultiMeshInstance3D> nodes)
        {
            var h = 14695981039346656037UL ^ (ulong)nodes.Count;
            for (var i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i]; var mm = node.Multimesh; var o = node.GlobalTransform.Origin;
                h = (h ^ mm.GetRid().Id) * 1099511628211UL;
                h = (h ^ (ulong)(uint)mm.InstanceCount) * 1099511628211UL;
                h = (h ^ (ulong)(uint)(mm.VisibleInstanceCount + 2)) * 1099511628211UL;
                h = (h ^ (ulong)(uint)BitConverter.SingleToInt32Bits(o.X + o.Y * 3.1f + o.Z * 7.3f)) * 1099511628211UL;
            }
            return h;
        }

        private float SampleRoadOnlyY(WorldTerrainSampler terrain, float x, float z)
        {
            var hitRoad = TrySampleRoadTriangleY(x, z, out var roadTriY);
            var baseY = SampleEffectiveTerrainY(terrain, x, z, allowLotPadFallback: !hitRoad);
            float ground = hitRoad && roadTriY > baseY ? roadTriY : baseY;
            return (_hostMain?.Subsystems?.WorldBuilder as ZomberaSceneBuilder)?.SceneData?.WithStreetDecks(x,z,ground) ?? ground;
        }

        private bool TrySampleStripTopY(float x, float z, float pad, float minY, float maxY, bool sidewalksOnly, out float bestY)
        {
            bestY = float.NegativeInfinity;
            if (_paintStrips.Count == 0) return false;
            if (!_paintGrid.TryGetValue(PackCell((int)MathF.Floor(x * InvCellSize), (int)MathF.Floor(z * InvCellSize)), out var cell)) return false;

            var found = false;
            for (var i = 0; i < cell.Count; i++)
            {
                var s = _paintStrips[cell[i]];
                if (s.IsSidewalk != sidewalksOnly) continue;
                var dx = x - s.Cx; var dz = z - s.Cz;
                var du = dx * s.Ux + dz * s.Uz;
                if (MathF.Abs(du) > s.HalfW + pad) continue;
                var dv = dx * s.Vx + dz * s.Vz;
                if (MathF.Abs(dv) > s.HalfL + pad) continue;
                var y = s.Cy + Math.Clamp(du, -s.HalfW, s.HalfW) * s.SlopeU + Math.Clamp(dv, -s.HalfL, s.HalfL) * s.SlopeV;
                if (y < minY || y > maxY || y <= bestY) continue;
                bestY = y; found = true;
            }
            return found;
        }

        private bool IsClearPaintCandidate(
            WorldTerrainSampler terrain, IReadOnlyList<WorldSimBuildingMeta> buildings,
            Vector2[] occupied, int occupiedCount, float cx, float cz, float focusX, float focusZ, float minFocusRadius)
        {
            if (minFocusRadius > 0f && (cx - focusX) * (cx - focusX) + (cz - focusZ) * (cz - focusZ) < minFocusRadius * minFocusRadius) return false;
            if (IsInsideAnyBuilding(buildings, cx, cz, 1.9f)) return false;
            if (IsNearOccupied(occupied, occupiedCount, cx, cz, 1.85f)) return false;
            var candRoadY = SampleRoadOnlyY(terrain, cx, cz);
            return !TrySampleStripTopY(cx, cz, 0.95f, candRoadY - 0.15f, candRoadY + 0.65f, sidewalksOnly: false, out _);
        }

        private void RebuildPaintGrid()
        {
            _paintStrips.Clear();
            foreach (var kv in _paintGrid) kv.Value.Clear();
            for (var i = 0; i < _paintNodes.Count; i++) IndexPaintMultiMesh(_paintNodes[i]);
        }

        private void IndexPaintMultiMesh(MultiMeshInstance3D node)
        {
            var mm = node.Multimesh;
            if (mm == null || mm.InstanceCount <= 0) return;
            var isSidewalk = IsWalkableSidewalkNodeName(node.Name.ToString());
            var count = mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
            var nodeXform = node.GlobalTransform;
            var isId = nodeXform == Transform3D.Identity;
            for (var i = 0; i < count; i++)
            {
                var xf = isId ? mm.GetInstanceTransform(i) : nodeXform * mm.GetInstanceTransform(i);
                TryIndexSurfaceBox(in xf, isSidewalk);
            }
        }

        private void TryIndexSurfaceBox(in Transform3D xf, bool isSidewalk)
        {
            var hy = xf.Basis.Y * 0.5f;
            var hyLenSq = hy.LengthSquared();
            if (isSidewalk)
            {
                if (hyLenSq < 1e-6f || hyLenSq > MaxSidewalkHalfHeight * MaxSidewalkHalfHeight) return;
                if (MathF.Abs(hy.Y) < MathF.Sqrt(hyLenSq) * 0.85f) return;
            }
            else if (hyLenSq > MaxPaintHalfHeight * MaxPaintHalfHeight) return;

            var hx = xf.Basis.X * 0.5f;
            var hz = xf.Basis.Z * 0.5f;
            var w = MathF.Sqrt(hx.X * hx.X + hx.Z * hx.Z);
            var l = MathF.Sqrt(hz.X * hz.X + hz.Z * hz.Z);
            if (isSidewalk)
            {
                var minS = MathF.Min(w, l);
                var maxS = MathF.Max(w, l);
                var isCurbStrip = minS >= 0.175f && minS <= 0.215f && maxS >= 0.70f;
                if (minS < MinSidewalkHalfSpan && !isCurbStrip) return;
            }
            else if (w < 1e-3f || l < 1e-3f) return;

            var top = xf.Origin + (hy.Y >= 0f ? hy : -hy);
            var idx = _paintStrips.Count;
            _paintStrips.Add(new PaintStrip
            {
                Cx = top.X, Cy = top.Y, Cz = top.Z,
                Ux = hx.X / w, Uz = hx.Z / w, Vx = hz.X / l, Vz = hz.Z / l,
                HalfW = w, HalfL = l, SlopeU = hx.Y / w, SlopeV = hz.Y / l,
                IsSidewalk = isSidewalk
            });

            var gridPad = isSidewalk ? SidewalkGridPad : PaintGridPad;
            var ex = MathF.Abs(hx.X) + MathF.Abs(hz.X) + gridPad;
            var ez = MathF.Abs(hx.Z) + MathF.Abs(hz.Z) + gridPad;
            var minX = (int)MathF.Floor((top.X - ex) * InvCellSize);
            var maxX = (int)MathF.Floor((top.X + ex) * InvCellSize);
            var minZ = (int)MathF.Floor((top.Z - ez) * InvCellSize);
            var maxZ = (int)MathF.Floor((top.Z + ez) * InvCellSize);
            for (var cx = minX; cx <= maxX; cx++)
                for (var cz = minZ; cz <= maxZ; cz++)
                {
                    var key = PackCell(cx, cz);
                    if (!_paintGrid.TryGetValue(key, out var list)) { list = new List<int>(8); _paintGrid[key] = list; }
                    list.Add(idx);
                }
        }

        private void RebuildSpatialGrid(Mesh mesh, Transform3D xform, int surfCount)
        {
            _tris.Clear();
            foreach (var kv in _grid) kv.Value.Clear();
            var isId = xform == Transform3D.Identity;
            for (var s = 0; s < surfCount; s++)
            {
                if (mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = mesh.SurfaceGetArrays(s);
                if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) continue;
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts == null || verts.Length < 3) continue;
                var idx = arr.Count > (int)Mesh.ArrayType.Index ? arr[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
                var hasIdx = idx != null && idx.Length >= 3;
                var triCount = hasIdx ? idx.Length / 3 : verts.Length / 3;
                for (var t = 0; t < triCount; t++)
                {
                    var i0 = hasIdx ? idx[t * 3] : t * 3;
                    var i1 = hasIdx ? idx[t * 3 + 1] : t * 3 + 1;
                    var i2 = hasIdx ? idx[t * 3 + 2] : t * 3 + 2;
                    if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                    IndexTriangle(isId ? verts[i0] : xform * verts[i0], isId ? verts[i1] : xform * verts[i1], isId ? verts[i2] : xform * verts[i2]);
                }
            }
        }

        private void IndexTriangle(Vector3 a, Vector3 b, Vector3 c)
        {
            if (MathF.Abs((b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z)) < 1e-4f) return;
            var triIdx = _tris.Count;
            _tris.Add(new RoadTri { Ax = a.X, Ay = a.Y, Az = a.Z, Bx = b.X, By = b.Y, Bz = b.Z, Cx = c.X, Cy = c.Y, Cz = c.Z });

            var minX = (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)) * InvCellSize);
            var maxX = (int)MathF.Floor(MathF.Max(a.X, MathF.Max(b.X, c.X)) * InvCellSize);
            var minZ = (int)MathF.Floor(MathF.Min(a.Z, MathF.Min(b.Z, c.Z)) * InvCellSize);
            var maxZ = (int)MathF.Floor(MathF.Max(a.Z, MathF.Max(b.Z, c.Z)) * InvCellSize);
            for (var cx = minX; cx <= maxX; cx++)
                for (var cz = minZ; cz <= maxZ; cz++)
                {
                    var key = PackCell(cx, cz);
                    if (!_grid.TryGetValue(key, out var list)) { list = new List<int>(8); _grid[key] = list; }
                    list.Add(triIdx);
                }
        }

        private static bool TryEvalBarycentricY(in RoadTri t, float px, float pz, out float y)
        {
            var v0x = t.Cx - t.Ax; var v0z = t.Cz - t.Az;
            var v1x = t.Bx - t.Ax; var v1z = t.Bz - t.Az;
            var v2x = px - t.Ax; var v2z = pz - t.Az;
            var denom = v0x * v1z - v1x * v0z;
            if (MathF.Abs(denom) < 1e-6f) { y = 0f; return false; }
            var inv = 1f / denom;
            var u = (v2x * v1z - v1x * v2z) * inv;
            var v = (v0x * v2z - v2x * v0z) * inv;
            var w = 1f - u - v;
            if (u < BaryEps || v < BaryEps || w < BaryEps) { y = 0f; return false; }
            y = w * t.Ay + v * t.By + u * t.Cy;
            return true;
        }

        private static bool IsInsideAnyBuilding(IReadOnlyList<WorldSimBuildingMeta> buildings, float x, float z, float padM)
        {
            if (buildings == null) return false;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i]; var dx = x - b.X; var dz = z - b.Z; var c = MathF.Cos(b.YawRad); var s = MathF.Sin(b.YawRad);
                if (MathF.Abs(dx * c - dz * s) < MathF.Max(2.5f, b.Width * 0.5f) + padM && MathF.Abs(dx * s + dz * c) < MathF.Max(2.5f, b.Depth * 0.5f) + padM) return true;
            }
            return false;
        }

        private static bool IsNearOccupied(Vector2[] occupied, int count, float x, float z, float minSep)
        {
            if (occupied == null || count <= 0) return false;
            var sepSq = minSep * minSep;
            for (var i = 0; i < count; i++) { var dx = x - occupied[i].X; var dz = z - occupied[i].Y; if (dx * dx + dz * dz < sepSq) return true; }
            return false;
        }

        private static void CollectMatchingMultiMeshes(Node node, List<MultiMeshInstance3D> dst, bool vehicles)
        {
            if (node is MultiMeshInstance3D mmi && mmi.Multimesh != null)
            {
                var n = mmi.Name.ToString();
                if (vehicles ? IsParkedVehicleNodeName(n) : (IsRoadPaintNodeName(n) || IsWalkableSidewalkNodeName(n))) dst.Add(mmi);
            }
            for (var i = 0; i < node.GetChildCount(); i++) CollectMatchingMultiMeshes(node.GetChild(i), dst, vehicles);
        }

        private static bool IsWalkableSidewalkNodeName(string n) =>
            n.Equals("RoadCurbsAndGutters", StringComparison.OrdinalIgnoreCase) || n.Equals("ShopSidewalk", StringComparison.OrdinalIgnoreCase)
            || n.Equals("ShopPlinth", StringComparison.OrdinalIgnoreCase) || n.Equals("ShopStep", StringComparison.OrdinalIgnoreCase)
            || (n.Contains("Sidewalk", StringComparison.OrdinalIgnoreCase) && !n.Contains("Prop", StringComparison.OrdinalIgnoreCase));

        private static bool IsRoadPaintNodeName(string n) =>
            n.Equals("RoadEdgeFogLines", StringComparison.OrdinalIgnoreCase) || n.Equals("CarparkStripes", StringComparison.OrdinalIgnoreCase)
            || n.Equals("CarparkYellowMarkings", StringComparison.OrdinalIgnoreCase) || n.Equals("CarparkEntryArrow", StringComparison.OrdinalIgnoreCase)
            || n.Contains("FogLine", StringComparison.OrdinalIgnoreCase) || n.Contains("RoadPaint", StringComparison.OrdinalIgnoreCase)
            || n.Contains("RoadMarking", StringComparison.OrdinalIgnoreCase);

        private static MeshInstance3D FindRoadMeshNode(Node node)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null)
            {
                var n = mi.Name.ToString();
                if (n.Equals("RoadNetwork", StringComparison.OrdinalIgnoreCase) || n.Equals("ZomberaRoads", StringComparison.OrdinalIgnoreCase)
                    || (n.Contains("Road", StringComparison.OrdinalIgnoreCase) && !n.Contains("Sign", StringComparison.OrdinalIgnoreCase) && !n.Contains("Prop", StringComparison.OrdinalIgnoreCase)))
                    return mi;
            }
            for (var i = 0; i < node.GetChildCount(); i++) { var found = FindRoadMeshNode(node.GetChild(i)); if (found != null) return found; }
            return null;
        }

        public bool ResolveParkedVehiclePushout(ref float wx, ref float wz) => ResolveParkedVehiclePushoutCore(ref wx, ref wz, false);
        public bool ResolveStaticParkedVehiclePushout(ref float wx, ref float wz) => ResolveParkedVehiclePushoutCore(ref wx, ref wz, true);
        private bool ResolveParkedVehiclePushoutCore(ref float wx, ref float wz, bool skipDynamic)
        {
            if (_vehicleObbs.Count == 0) return false;
            var moved = false;
            for (var pass = 0; pass < 2; pass++)
            {
                var hitAny = false;
                for (var i = 0; i < _vehicleObbs.Count; i++)
                {
                    var v = _vehicleObbs[i]; if (skipDynamic && v.IsDynamicTraffic) continue;
                    var dx = wx - v.Cx; var dz = wz - v.Cz;
                    if (MathF.Abs(dx) > v.MaxR || MathF.Abs(dz) > v.MaxR) continue;
                    var du = dx * v.RightX + dz * v.RightZ; var dv = dx * v.FwdX + dz * v.FwdZ;
                    if (MathF.Abs(du) >= v.HalfW || MathF.Abs(dv) >= v.HalfL) continue;
                    var penU = v.HalfW - MathF.Abs(du); var penV = v.HalfL - MathF.Abs(dv);
                    if (penU <= penV) { var p = (du >= 0f ? 1f : -1f) * (penU + 0.35f); wx += v.RightX * p; wz += v.RightZ * p; }
                    else { var p = (dv >= 0f ? 1f : -1f) * (penV + 0.35f); wx += v.FwdX * p; wz += v.FwdZ * p; }
                    hitAny = true; moved = true;
                }
                if (!hitAny) break;
            }
            return moved;
        }

        public bool TryFindNearestParkedVehicle(float x, float z, float maxDistM, bool preferVan, out ParkedVehicleObb best)
        {
            best = default;
            var found = false; var foundVan = false; var bestD2 = maxDistM * maxDistM;
            for (var i = 0; i < _vehicleObbs.Count; i++)
            {
                var v = _vehicleObbs[i]; var d2 = (v.Cx - x) * (v.Cx - x) + (v.Cz - z) * (v.Cz - z);
                if (d2 > maxDistM * maxDistM) continue;
                if (preferVan && v.IsVan && !foundVan) { best = v; bestD2 = d2; foundVan = true; found = true; continue; }
                if (preferVan && foundVan && !v.IsVan) continue;
                if (d2 < bestD2) { best = v; bestD2 = d2; found = true; }
            }
            return found;
        }

        private void SyncVehicleObbs(Node3D worldRoot)
        {
            if (_vehicleNodes.Count == 0 || HasInvalidNode(_vehicleNodes) || (_vehScanTick++ % 6 == 0))
            { _vehicleNodes.Clear(); CollectMatchingMultiMeshes(worldRoot, _vehicleNodes, vehicles: true); }
            var sig = ComputeMultiMeshSignature(_vehicleNodes);
            if (sig == _cachedVehSig) return;
            _cachedVehSig = sig; _vehicleObbs.Clear();
            for (var n = 0; n < _vehicleNodes.Count; n++) IndexVehicleMultiMesh(_vehicleNodes[n]);
        }

        private void IndexVehicleMultiMesh(MultiMeshInstance3D node)
        {
            var mm = node.Multimesh;
            if (mm == null || mm.InstanceCount <= 0) return;
            var count = mm.VisibleInstanceCount >= 0 ? Math.Min(mm.VisibleInstanceCount, mm.InstanceCount) : mm.InstanceCount;
            var aabb = mm.Mesh != null ? mm.Mesh.GetAabb() : new Aabb(new Vector3(-1f, 0f, -2.4f), new Vector3(2f, 1.6f, 4.8f));
            var nodeName = node.Name.ToString();
            var mc = aabb.GetCenter(); var isVan = nodeName.Contains("microbus", StringComparison.OrdinalIgnoreCase);
            var isDyn = nodeName.StartsWith("VehPool_", StringComparison.OrdinalIgnoreCase);
            var nXf = node.GlobalTransform; var isId = nXf == Transform3D.Identity;
            for (var i = 0; i < count; i++)
            {
                var xf = isId ? mm.GetInstanceTransform(i) : nXf * mm.GetInstanceTransform(i);
                var sx = MathF.Sqrt(xf.Basis.X.X * xf.Basis.X.X + xf.Basis.X.Z * xf.Basis.X.Z);
                var sz = MathF.Sqrt(xf.Basis.Z.X * xf.Basis.Z.X + xf.Basis.Z.Z * xf.Basis.Z.Z);
                if (sx < 0.05f || sz < 0.05f) continue;
                var cx = xf.Origin.X + xf.Basis.X.X * mc.X + xf.Basis.Z.X * mc.Z;
                var cz = xf.Origin.Z + xf.Basis.X.Z * mc.X + xf.Basis.Z.Z * mc.Z;
                _vehicleObbs.Add(new ParkedVehicleObb(cx, cz, xf.Basis.Z.X / sz, xf.Basis.Z.Z / sz, xf.Basis.X.X / sx, xf.Basis.X.Z / sx,
                    MathF.Max(1.55f, aabb.Size.X * sx * 0.5f + 0.35f), MathF.Max(3.05f, aabb.Size.Z * sz * 0.5f + 0.35f), isVan, isDyn));
            }
        }

        private static bool IsParkedVehicleNodeName(string n) =>
            n.StartsWith("svp_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("VehPool_", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("fallback_curb_", StringComparison.OrdinalIgnoreCase) || n.StartsWith("mil_", StringComparison.OrdinalIgnoreCase);

        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;
    }
}
