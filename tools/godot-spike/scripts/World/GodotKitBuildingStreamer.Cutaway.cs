// GodotKitBuildingStreamer.Cutaway.cs — roof cutaway (pulls one building out of its pool and shows the full
// interior mesh clipped above a floor) and the unit shell box used for distant buildings.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private const float FloorHeightM = 3.1f;
        private const float CutawayWaistHeightM = 1.28f; // cleanly above desks/counters (~1.1 m), opens all right-hand tiled rooms
        private const float GroundFloorMaxModelY = 2.60f; // strips 3.00..3.50 m street-side canopies & upper slabs cleanly
        private readonly Dictionary<int, ArrayMesh> _cutMeshes = new();
        private int _cutMaxFloor = int.MaxValue;

        // sceneBuildingIndex indexes LoadedWorldSimScene.Buildings; maxVisibleFloor < 0 / int.MaxValue or negative index restores.
        // Restoring a specific building index is owner-scoped so closing building B never clobbers building A's active cutaway.
        public void SetRoofCutaway(LoadedWorldSimScene scene, int sceneBuildingIndex, int maxVisibleFloor)
        {
            var hasBuilding = scene?.Buildings != null && sceneBuildingIndex >= 0 && sceneBuildingIndex < scene.Buildings.Count;
            var restore = maxVisibleFloor < 0 || maxVisibleFloor == int.MaxValue || !hasBuilding;
            if (restore)
            {
                if (hasBuilding && _cutIndex >= 0)
                {
                    var ownerIdx = FindRecord(scene.Buildings[sceneBuildingIndex].X, scene.Buildings[sceneBuildingIndex].Z);
                    if (ownerIdx != _cutIndex) return;
                }
                if (_cutIndex < 0 && _cutNode == null) return;
                _cutNode?.QueueFree();
                _cutNode = null;
                _cutIndex = -1;
                _cutMaxFloor = int.MaxValue;
                Update(_lastFocus, force: true);
                return;
            }

            var targetIdx = FindRecord(scene.Buildings[sceneBuildingIndex].X, scene.Buildings[sceneBuildingIndex].Z);
            if (targetIdx == _cutIndex && _cutNode != null && _cutMaxFloor == maxVisibleFloor) return;
            _cutNode?.QueueFree();
            _cutNode = null;
            _cutIndex = targetIdx;
            _cutMaxFloor = maxVisibleFloor;
            if (_cutIndex >= 0 && _assign[_cutIndex].Kit >= 0) ShowCut(_cutIndex, maxVisibleFloor);
            Update(_lastFocus, force: true);
        }

        // G24 destructible-buildings hook: hide/show a static kit building when a proxy takes it over or is cleared.
        public void SetProxyExcluded(int buildingIndex, bool excluded)
        {
            if (!(excluded ? _proxyExcluded.Add(buildingIndex) : _proxyExcluded.Remove(buildingIndex))) return;
            Update(_lastFocus, force: true);
        }

        private void ShowCut(int i, int maxVisibleFloor)
        {
            var kitIdx = _assign[i].Kit;
            var fullMesh = _lib.Full(kitIdx);
            if (fullMesh == null) return;
            var floors = Math.Max(1, _recs[i].Floors);
            var visibleFloor = Math.Clamp(maxVisibleFloor, 0, floors - 1);
            var xform = KitTransform(i);
            var sy = MathF.Max(0.20f, xform.Basis.Scale.Y);
            var storey = MathF.Max(2.6f, MathF.Min(FloorHeightM * sy, _recs[i].H / floors));
            var cutMesh = visibleFloor == 0 ? GetGroundFloorCutawayMesh(kitIdx, fullMesh) : fullMesh;

            _cutNode = new MeshInstance3D { Name = "Cutaway", Mesh = cutMesh, MaterialOverride = _mat, Transform = xform };
            _root.AddChild(_cutNode);
            var tint = BuildingKitMatcher.ResolveWallTint(_assign[i].Tint);
            _cutNode.SetInstanceShaderParameter("tint_override", new Vector3(tint.R, tint.G, tint.B));
            // Clamp clip_y strictly below any low 2.50..3.00 m street-side awning overhang even on small-sy kits.
            var cutH = MathF.Max(0.76f, MathF.Min(CutawayWaistHeightM, sy * 2.40f));
            var clip = _assign[i].FloorY + visibleFloor * storey + cutH;
            _cutNode.SetInstanceShaderParameter("clip_y", clip);
        }

        // Strip all triangles starting >= 2.60 m model space (3.00..3.50 m street-side canopy roofs & upper floor slabs)
        // while keeping 100% of ground-floor slabs, walls, windows & doors intact for InteriorDresser & clip_y.
        private Mesh GetGroundFloorCutawayMesh(int kitIdx, Mesh src)
        {
            if (_cutMeshes.TryGetValue(kitIdx, out var cached)) return cached;
            if (src.GetSurfaceCount() <= 0) return src;
            var arrays = src.SurfaceGetArrays(0);
            if (arrays == null || arrays.Count <= (int)Mesh.ArrayType.Index) return src;
            var verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var idx = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            if (verts == null || idx == null || idx.Length < 3) return src;

            var kept = new List<int>(idx.Length);
            for (var t = 0; t + 2 < idx.Length; t += 3)
            {
                int a = idx[t], b = idx[t + 1], c = idx[t + 2];
                float minY = MathF.Min(verts[a].Y, MathF.Min(verts[b].Y, verts[c].Y));
                if (minY >= GroundFloorMaxModelY) continue;
                kept.Add(a); kept.Add(b); kept.Add(c);
            }
            if (kept.Count == 0 || kept.Count == idx.Length) return src;

            var filtered = new Godot.Collections.Array();
            filtered.Resize((int)Mesh.ArrayType.Max);
            filtered[(int)Mesh.ArrayType.Vertex] = verts;
            filtered[(int)Mesh.ArrayType.Normal] = arrays[(int)Mesh.ArrayType.Normal];
            filtered[(int)Mesh.ArrayType.Color] = arrays[(int)Mesh.ArrayType.Color];
            filtered[(int)Mesh.ArrayType.TexUV] = arrays[(int)Mesh.ArrayType.TexUV];
            filtered[(int)Mesh.ArrayType.Index] = kept.ToArray();
            var dst = new ArrayMesh();
            dst.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, filtered);
            _cutMeshes[kitIdx] = dst;
            return dst;
        }

        private int FindRecord(float x, float z)
        {
            var best = -1;
            var bestD = 400f; // within 20 m
            for (var i = 0; i < _recs.Length; i++)
            {
                float dx = _recs[i].Cx - x, dz = _recs[i].Cz - z;
                var d = dx * dx + dz * dz;
                if (d >= bestD) continue;
                bestD = d;
                best = i;
            }
            return best;
        }

        // Unit box with base at y=0: walls are tintable (COLOR.a = 1), the roof cap is a dark slate.
        private static ArrayMesh BuildShellBox()
        {
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            var wall = new Color(0.62f, 0.60f, 0.55f).SrgbToLinear();
            var roof = new Color(0.24f, 0.25f, 0.27f).SrgbToLinear();
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Right);
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Left);
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Back);
            AddFace(st, new Color(wall.R, wall.G, wall.B, 1f), Vector3.Forward);
            AddFace(st, new Color(roof.R, roof.G, roof.B, 0f), Vector3.Up);
            return st.Commit();
        }

        private static void AddFace(SurfaceTool st, Color c, Vector3 n)
        {
            var u = MathF.Abs(n.Y) > 0.5f ? Vector3.Right : Vector3.Up;
            var v = n.Cross(u);
            var center = new Vector3(n.X * 0.5f, 0.5f + n.Y * 0.5f, n.Z * 0.5f);
            Vector3 P(float a, float b) => center + u * (a * 0.5f) + v * (b * 0.5f);
            var quad = new[] { P(-1, -1), P(1, 1), P(1, -1), P(-1, -1), P(-1, 1), P(1, 1) }; // clockwise = Godot front face
            st.SetColor(c);
            st.SetUV(new Vector2(0.88f, 0f));
            st.SetNormal(n);
            foreach (var p in quad) st.AddVertex(p);
        }
    }
}
