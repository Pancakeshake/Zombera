// GodotWalkableSurfaceSampler.Ground.cs — Exact zero-GC sampling of rendered graded terrain tiles
// (TerrainAndWater/Terrain_{gx}_{gz}, ZomberaTerrain), building lot-pad/porch terrace aprons,
// walkable entry slabs (CutawayConcreteApron, CutawayEntryLanding, Porch*), and optional
// non-roof physics raycast queries (fixes Issue #15 Box 2 player sinking on sloped house yards).

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWalkableSurfaceSampler
    {
        private const float TileLookupSizeM = 256f;
        private const float InvTileLookupSizeM = 1f / TileLookupSizeM;
        private const float MaxExteriorStepUpM = 1.85f;
        private const float LotPadStemM = 0.62f;
        private const float LotPadApronM = 18f;
        private const float LotCellM = 48f;
        private const float InvLotCellM = 1f / LotCellM;
        private const float ApronPadM = 0.25f;

        private sealed class TerrainTileGrid
        {
            public float OriginX, OriginZ, Step, InvStep, MaxX, MaxZ;
            public int N;
            public bool IsGradedTile;
            public float[] Heights;
        }

        private readonly struct BuildingLotPad
        {
            public readonly float Cx, Cz, Hw, Hd, Cos, Sin, PadY;
            public BuildingLotPad(float cx, float cz, float hw, float hd, float yaw, float padY)
            {
                Cx = cx; Cz = cz; Hw = hw; Hd = hd;
                Cos = MathF.Cos(yaw); Sin = MathF.Sin(yaw); PadY = padY;
            }
        }

        private readonly Dictionary<ulong, TerrainTileGrid> _terrainByRid = new(128);
        private readonly Dictionary<long, TerrainTileGrid> _terrainTileLookup = new(128);
        private readonly List<TerrainTileGrid> _fallbackTerrainTiles = new(4);
        private readonly List<PaintStrip> _apronStrips = new(16);
        private readonly List<MeshInstance3D> _apronNodes = new(16);
        private readonly List<BuildingLotPad> _lotPads = new(256);
        private readonly Dictionary<long, List<int>> _lotGrid = new(128);
        private readonly PhysicsRayQueryParameters3D _walkRayParams = new()
        {
            CollisionMask = 1, CollideWithAreas = false, CollideWithBodies = true
        };

        private Node3D _terrainRoot;
        private World3D _cachedWorld3D;
        private IReadOnlyList<WorldSimBuildingMeta> _cachedBuildingsRef;
        private int _cachedTerrainChildCount = -1, _terrainScanTick, _apronScanTick;
        private ulong _cachedApronSig;

        internal event Action<Rect2> TerrainTileIndexed;

        public int IndexedTerrainTileCount => _terrainByRid.Count;

        public float SampleWalkableGroundY(WorldTerrainSampler terrain, float x, float z, bool allowPhysicsRaycast = false)
        {
            var bestY = SampleActorGroundY(terrain, x, z);
            if (!allowPhysicsRaycast || _cachedWorld3D == null) return bestY;
            var space = _cachedWorld3D.DirectSpaceState;
            if (space != null && TrySamplePhysicsWalkableY(space, x, z, bestY, out var physY) && physY > bestY)
                return physY;
            return bestY;
        }

        public bool TrySamplePhysicsWalkableY(
            PhysicsDirectSpaceState3D space, float x, float z, float referenceGroundY,
            out float hitY, float maxStepAboveGround = MaxExteriorStepUpM)
        {
            hitY = referenceGroundY;
            if (space == null) return false;
            _walkRayParams.From = new Vector3(x, referenceGroundY + 4.0f, z);
            _walkRayParams.To = new Vector3(x, referenceGroundY - 2.0f, z);
            var hit = space.IntersectRay(_walkRayParams);
            if (hit == null || hit.Count == 0) return false;
            if (!hit.TryGetValue("position", out var posVar) || !hit.TryGetValue("normal", out var normVar)) return false;

            var pos = posVar.AsVector3();
            var norm = normVar.AsVector3();
            if (norm.Y < 0.70f) return false;
            if (pos.Y < referenceGroundY - 0.35f || pos.Y > referenceGroundY + maxStepAboveGround) return false;
            if (hit.TryGetValue("collider", out var colVar) && colVar.AsGodotObject() is Node colNode
                && !IsWalkablePhysicsColliderName(colNode.Name.ToString()))
                return false;

            hitY = pos.Y;
            return true;
        }

        private bool TrySampleRoadTriangleY(float x, float z, out float bestY)
        {
            bestY = float.NegativeInfinity;
            if (_tris.Count == 0) return false;
            if (!_grid.TryGetValue(PackCell((int)MathF.Floor(x * InvCellSize), (int)MathF.Floor(z * InvCellSize)), out var cell)) return false;
            var found = false;
            for (var i = 0; i < cell.Count; i++)
            {
                var t = _tris[cell[i]];
                if (TryEvalBarycentricY(in t, x, z, out var y) && y > bestY) { bestY = y; found = true; }
            }
            return found;
        }

        internal GodotWorldSceneData CrossingData => (_hostMain?.Subsystems?.WorldBuilder as ZomberaSceneBuilder)?.SceneData;
        private Func<float, float, (float Height, float Delta)> _walkableTerrainEdits;

        internal void SetModifiedTerrainSampler(Func<float, float, float> height,
            Func<float, float, (float Height, float Delta)> edits)
        {
            _modifiedTerrainSampler = height;
            _walkableTerrainEdits = edits;
        }

        private float SampleEffectiveTerrainY(WorldTerrainSampler terrain, float x, float z, bool allowLotPadFallback)
        {
            var rawY = terrain != null ? terrain.Sample(x, z) : 0f;
            float modifiedY, sculptDelta;
            if (_walkableTerrainEdits != null)
                (modifiedY, sculptDelta) = _walkableTerrainEdits(x, z);
            else
            {
                modifiedY = _modifiedTerrainSampler?.Invoke(x, z) ?? rawY;
                sculptDelta = modifiedY - rawY;
            }

            if (TrySampleRenderedTerrainY(x, z, out var tileY, out var isGraded))
            {
                if (isGraded || !allowLotPadFallback) return tileY + sculptDelta;
                var lotY = TrySampleLotPadApronY(x, z, rawY, out var gradedPadY) ? gradedPadY : tileY;
                return MathF.Max(tileY, lotY) + sculptDelta;
            }

            if (allowLotPadFallback && TrySampleLotPadApronY(x, z, rawY, out var fallbackPadY))
                return MathF.Max(modifiedY, fallbackPadY + sculptDelta);
            return modifiedY;
        }

        private void SyncRenderedTerrain(Node3D worldRoot)
        {
            if (worldRoot.IsInsideTree()) _cachedWorld3D = worldRoot.GetWorld3D();
            if (_terrainRoot == null || !GodotObject.IsInstanceValid(_terrainRoot))
            {
                if (_terrainScanTick++ % 10 != 0 && _terrainScanTick > 2) return;
                _terrainRoot = FindNamedNode3D(worldRoot, "TerrainAndWater") ?? FindNamedNode3D(worldRoot, "ZomberaTerrain");
                _cachedTerrainChildCount = -1;
                if (_terrainRoot == null) return;
            }

            if (_terrainRoot is MeshInstance3D singleTile)
            {
                IndexTerrainMeshIfNew(singleTile, isGraded: false);
                return;
            }

            var childCount = _terrainRoot.GetChildCount();
            if (childCount == _cachedTerrainChildCount && (_terrainScanTick++ % 15 != 0)) return;
            _cachedTerrainChildCount = childCount;

            for (var i = 0; i < childCount; i++)
            {
                if (_terrainRoot.GetChild(i) is not MeshInstance3D mi || mi.Mesh == null) continue;
                var name = mi.Name.ToString();
                if (!name.StartsWith("Terrain_", StringComparison.OrdinalIgnoreCase)) continue;
                IndexTerrainMeshIfNew(mi, isGraded: true);
            }
        }

        private void IndexTerrainMeshIfNew(MeshInstance3D mi, bool isGraded)
        {
            var mesh = mi.Mesh;
            if (mesh == null || mesh.GetSurfaceCount() <= 0) return;
            var ridId = mesh.GetRid().Id;
            if (_terrainByRid.ContainsKey(ridId)) return;

            var tile = BuildTerrainTileGrid(mesh, mi.GlobalTransform, isGraded);
            if (tile == null) return;
            _terrainByRid[ridId] = tile;

            var spanX = tile.MaxX - tile.OriginX;
            var spanZ = tile.MaxZ - tile.OriginZ;
            if (isGraded && MathF.Abs(spanX - TileLookupSizeM) < 1f && MathF.Abs(spanZ - TileLookupSizeM) < 1f)
            {
                var gx = (int)MathF.Round(tile.OriginX * InvTileLookupSizeM);
                var gz = (int)MathF.Round(tile.OriginZ * InvTileLookupSizeM);
                _terrainTileLookup[PackCell(gx, gz)] = tile;
            }
            else
            {
                _fallbackTerrainTiles.Add(tile);
            }
            TerrainTileIndexed?.Invoke(new Rect2(tile.OriginX, tile.OriginZ, spanX, spanZ));
        }

        private static TerrainTileGrid BuildTerrainTileGrid(Mesh mesh, Transform3D xform, bool isGraded)
        {
            var arr = mesh.SurfaceGetArrays(0);
            if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) return null;
            var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (verts == null || verts.Length < 9) return null;

            var isId = xform == Transform3D.Identity;
            var v0 = isId ? verts[0] : xform * verts[0];
            var v1 = isId ? verts[1] : xform * verts[1];
            var step = v1.X - v0.X;
            if (step < 0.5f || step > 16f || MathF.Abs(v1.Z - v0.Z) > 0.05f) return null;

            var n = 2;
            var prevX = v1.X;
            while (n < verts.Length && n <= 513)
            {
                var vn = isId ? verts[n] : xform * verts[n];
                if (MathF.Abs(vn.Z - v0.Z) > 0.05f || vn.X <= prevX) break;
                prevX = vn.X;
                n++;
            }
            if (n < 3 || verts.Length < n * n) return null;

            var row1 = isId ? verts[n] : xform * verts[n];
            if (MathF.Abs((row1.Z - v0.Z) - step) > 0.10f) return null;

            var heights = new float[n * n];
            for (var k = 0; k < heights.Length; k++)
                heights[k] = isId ? verts[k].Y : (xform * verts[k]).Y;

            var span = (n - 1) * step;
            return new TerrainTileGrid
            {
                OriginX = v0.X, OriginZ = v0.Z, Step = step, InvStep = 1f / step,
                MaxX = v0.X + span, MaxZ = v0.Z + span, N = n, IsGradedTile = isGraded, Heights = heights
            };
        }

        internal bool TrySampleRenderedTerrainY(float x, float z, out float y, out bool isGraded)
        {
            if (_terrainTileLookup.Count > 0)
            {
                var gx = (int)MathF.Floor(x * InvTileLookupSizeM);
                var gz = (int)MathF.Floor(z * InvTileLookupSizeM);
                if (_terrainTileLookup.TryGetValue(PackCell(gx, gz), out var tile) && TryEvalTileTriangleY(tile, x, z, out y))
                {
                    isGraded = tile.IsGradedTile;
                    return true;
                }
            }
            for (var i = 0; i < _fallbackTerrainTiles.Count; i++)
            {
                var tile = _fallbackTerrainTiles[i];
                if (TryEvalTileTriangleY(tile, x, z, out y))
                {
                    isGraded = tile.IsGradedTile;
                    return true;
                }
            }
            y = 0f; isGraded = false;
            return false;
        }

        private static bool TryEvalTileTriangleY(TerrainTileGrid t, float x, float z, out float y)
        {
            if (x < t.OriginX || x > t.MaxX || z < t.OriginZ || z > t.MaxZ) { y = 0f; return false; }
            var u = (x - t.OriginX) * t.InvStep;
            var v = (z - t.OriginZ) * t.InvStep;
            var gx = Math.Clamp((int)MathF.Floor(u), 0, t.N - 2);
            var gz = Math.Clamp((int)MathF.Floor(v), 0, t.N - 2);
            var fx = Math.Clamp(u - gx, 0f, 1f);
            var fz = Math.Clamp(v - gz, 0f, 1f);

            var i0 = gz * t.N + gx;
            var h00 = t.Heights[i0];
            var h10 = t.Heights[i0 + 1];
            var h01 = t.Heights[i0 + t.N];
            var h11 = t.Heights[i0 + t.N + 1];
            // Matches GodotTerrainAndWaterBuilder.Meshes.cs & ZomberaSceneBuilder.cs exact diagonal split.
            y = fx + fz <= 1f
                ? h00 + fx * (h10 - h00) + fz * (h01 - h00)
                : h11 + (1f - fx) * (h01 - h11) + (1f - fz) * (h10 - h11);
            return true;
        }

        private void SyncWalkableAprons(Node3D worldRoot)
        {
            var tick = _apronScanTick++;
            if (tick > 2 && tick % 12 != 0 && _apronNodes.Count > 0 && !HasInvalidMeshNode(_apronNodes))
            {
                RebuildApronStripsIfChanged();
                return;
            }
            _apronNodes.Clear();
            CollectWalkableApronMeshes(worldRoot, _apronNodes);
            RebuildApronStripsIfChanged();
        }

        private void RebuildApronStripsIfChanged()
        {
            var sig = 14695981039346656037UL ^ (ulong)_apronNodes.Count;
            for (var i = 0; i < _apronNodes.Count; i++)
            {
                var n = _apronNodes[i];
                if (!n.IsVisibleInTree() || n.Mesh == null) continue;
                var o = n.GlobalTransform.Origin;
                sig = (sig ^ n.Mesh.GetRid().Id) * 1099511628211UL;
                sig = (sig ^ (ulong)(uint)BitConverter.SingleToInt32Bits(o.X + o.Y * 3.7f + o.Z * 11.3f)) * 1099511628211UL;
            }
            if (sig == _cachedApronSig) return;
            _cachedApronSig = sig;
            _apronStrips.Clear();

            for (var i = 0; i < _apronNodes.Count; i++)
            {
                var n = _apronNodes[i];
                if (!n.IsVisibleInTree() || n.Mesh == null) continue;
                var aabb = n.Mesh.GetAabb();
                var xf = n.GlobalTransform;
                var size = aabb.Size;
                if (size.X < 0.35f || size.Z < 0.35f || size.Y > 3.5f) continue;
                var scaledBasis = new Basis(xf.Basis.X * size.X, xf.Basis.Y * size.Y, xf.Basis.Z * size.Z);
                var center = xf * aabb.GetCenter();
                AddApronBox(new Transform3D(scaledBasis, center));
            }
        }

        private void AddApronBox(in Transform3D xf)
        {
            var hy = xf.Basis.Y * 0.5f;
            var hyLenSq = hy.LengthSquared();
            if (hyLenSq < 1e-6f || MathF.Abs(hy.Y) < MathF.Sqrt(hyLenSq) * 0.85f) return;
            var hx = xf.Basis.X * 0.5f;
            var hz = xf.Basis.Z * 0.5f;
            var w = MathF.Sqrt(hx.X * hx.X + hx.Z * hx.Z);
            var l = MathF.Sqrt(hz.X * hz.X + hz.Z * hz.Z);
            if (w < 0.25f || l < 0.25f) return;
            var top = xf.Origin + (hy.Y >= 0f ? hy : -hy);
            _apronStrips.Add(new PaintStrip
            {
                Cx = top.X, Cy = top.Y, Cz = top.Z,
                Ux = hx.X / w, Uz = hx.Z / w, Vx = hz.X / l, Vz = hz.Z / l,
                HalfW = w, HalfL = l, SlopeU = hx.Y / w, SlopeV = hz.Y / l, IsSidewalk = true
            });
        }

        private bool TrySampleApronTopY(float x, float z, float minY, float maxY, out float bestY)
        {
            bestY = float.NegativeInfinity;
            var found = false;
            for (var i = 0; i < _apronStrips.Count; i++)
            {
                var s = _apronStrips[i];
                var dx = x - s.Cx; var dz = z - s.Cz;
                var du = dx * s.Ux + dz * s.Uz;
                if (MathF.Abs(du) > s.HalfW + ApronPadM) continue;
                var dv = dx * s.Vx + dz * s.Vz;
                if (MathF.Abs(dv) > s.HalfL + ApronPadM) continue;
                var y = s.Cy + Math.Clamp(du, -s.HalfW, s.HalfW) * s.SlopeU + Math.Clamp(dv, -s.HalfL, s.HalfL) * s.SlopeV;
                if (y < minY || y > maxY || y <= bestY) continue;
                bestY = y; found = true;
            }
            return found;
        }

        private void SyncBuildingLotPads(Node3D worldRoot)
        {
            var scene = (worldRoot as ZomberaMain)?.WorldScene;
            if (scene?.Buildings == null || scene.Terrain == null || ReferenceEquals(scene.Buildings, _cachedBuildingsRef)) return;
            _cachedBuildingsRef = scene.Buildings;
            _lotPads.Clear();
            _lotGrid.Clear();
            var t = scene.Terrain;
            for (var i = 0; i < scene.Buildings.Count; i++)
            {
                var b = scene.Buildings[i];
                var hw = MathF.Max(1.5f, b.Width * 0.5f);
                var hd = MathF.Max(1.5f, b.Depth * 0.5f);
                var c = MathF.Cos(b.YawRad); var s = MathF.Sin(b.YawRad);
                var topY = MathF.Max(t.Sample(b.X, b.Z), SampleFootprintMaxY(t, b.X, b.Z, hw, hd, c, s));
                var idx = _lotPads.Count;
                _lotPads.Add(new BuildingLotPad(b.X, b.Z, hw, hd, b.YawRad, topY - LotPadStemM));
                var key = PackCell((int)MathF.Floor(b.X * InvLotCellM), (int)MathF.Floor(b.Z * InvLotCellM));
                if (!_lotGrid.TryGetValue(key, out var list)) _lotGrid[key] = list = new List<int>(4);
                list.Add(idx);
            }
        }

        private bool TrySampleLotPadApronY(float x, float z, float rawY, out float gradedY)
        {
            gradedY = rawY;
            if (_lotPads.Count == 0) return false;
            var bestT = 0f; var bestPad = rawY;
            var cx = (int)MathF.Floor(x * InvLotCellM);
            var cz = (int)MathF.Floor(z * InvLotCellM);
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                if (!_lotGrid.TryGetValue(PackCell(cx + dx, cz + dz), out var list)) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    var lot = _lotPads[list[i]];
                    var t = EvalLotInfluence(x, z, in lot);
                    if (t > bestT) { bestT = t; bestPad = lot.PadY; }
                }
            }
            if (bestT <= 0f) return false;
            gradedY = MathF.Min(rawY + MaxExteriorStepUpM, rawY + (bestPad - rawY) * bestT);
            return true;
        }

        private static float EvalLotInfluence(float x, float z, in BuildingLotPad lot)
        {
            var rx = x - lot.Cx; var rz = z - lot.Cz;
            var lx = MathF.Abs(lot.Cos * rx - lot.Sin * rz) - lot.Hw;
            var lz = MathF.Abs(lot.Sin * rx + lot.Cos * rz) - lot.Hd;
            if (lx <= 0f && lz <= 0f) return 1f;
            var ox = MathF.Max(lx, 0f); var oz = MathF.Max(lz, 0f);
            var d = MathF.Sqrt(ox * ox + oz * oz);
            if (d >= LotPadApronM) return 0f;
            var u = 1f - d / LotPadApronM;
            return u * u * (3f - 2f * u);
        }

        private static float SampleFootprintMaxY(WorldTerrainSampler t, float cx, float cz, float hw, float hd, float c, float s)
        {
            var y0 = t.Sample(cx + c * hw - s * hd, cz + s * hw + c * hd);
            var y1 = t.Sample(cx - c * hw - s * hd, cz - s * hw + c * hd);
            var y2 = t.Sample(cx + c * hw + s * hd, cz + s * hw - c * hd);
            var y3 = t.Sample(cx - c * hw + s * hd, cz - s * hw - c * hd);
            return MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3));
        }

        private static bool HasInvalidMeshNode(List<MeshInstance3D> nodes)
        {
            for (var i = 0; i < nodes.Count; i++)
                if (!GodotObject.IsInstanceValid(nodes[i])) return true;
            return false;
        }

        private static Node3D FindNamedNode3D(Node root, string targetName)
        {
            if (root is Node3D n3 && n3.Name.ToString().Equals(targetName, StringComparison.OrdinalIgnoreCase)) return n3;
            for (var i = 0; i < root.GetChildCount(); i++)
            {
                var found = FindNamedNode3D(root.GetChild(i), targetName);
                if (found != null) return found;
            }
            return null;
        }

        private static void CollectWalkableApronMeshes(Node node, List<MeshInstance3D> dst)
        {
            if (node is MeshInstance3D mi && mi.Mesh != null && IsWalkableApronNodeName(mi.Name.ToString())) dst.Add(mi);
            for (var i = 0; i < node.GetChildCount(); i++) CollectWalkableApronMeshes(node.GetChild(i), dst);
        }

        private static bool IsWalkableApronNodeName(string n) =>
            n.Equals("CutawayConcreteApron", StringComparison.OrdinalIgnoreCase)
            || n.Equals("CutawayEntryLanding", StringComparison.OrdinalIgnoreCase)
            || n.Equals("CutawayEntryCurb", StringComparison.OrdinalIgnoreCase)
            || (n.Contains("Porch", StringComparison.OrdinalIgnoreCase) && !n.Contains("Roof", StringComparison.OrdinalIgnoreCase) && !n.Contains("Post", StringComparison.OrdinalIgnoreCase))
            || n.StartsWith("EntryStep", StringComparison.OrdinalIgnoreCase)
            || n.StartsWith("HouseStep", StringComparison.OrdinalIgnoreCase);

        private static bool IsWalkablePhysicsColliderName(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            if (n.StartsWith("BldgCol", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Roof", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Wall", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Barricade", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Sandbag", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Stake", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Tree", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Fence", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Veh", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Car", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Zombie", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Player", StringComparison.OrdinalIgnoreCase))
                return false;
            return n.Contains("Terrain", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Floor", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Stair", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Porch", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Apron", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Sidewalk", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Walkable", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Landing", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Deck", StringComparison.OrdinalIgnoreCase);
        }
    }
}
