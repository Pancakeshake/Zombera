// GodotKitBuildingStreamer.Cutaway.cs — O(1) (< 0.5 ms) single-building roof cutaway swap
// (hides/restores only the affected building's kit/shell, plinth & roof-detail MultiMesh slots in place
// with ZERO full-pool rebuilds on enter/exit, preserving Guard #48 owner-scoped restore).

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
        private static readonly Transform3D HiddenTransform = new(Basis.FromScale(Vector3.Zero), new Vector3(0f, -10000f, 0f));

        private readonly record struct HiddenSlot(MultiMesh Mm, int Slot, Transform3D Orig);

        private readonly Dictionary<int, Mesh> _cutMeshes = new();
        private readonly Dictionary<int, int> _sceneToRec = new(64);
        private readonly List<HiddenSlot> _hiddenSlots = new(16);

        private int _cutMaxFloor = int.MaxValue;
        private MultiMesh _primaryHiddenMm;
        private List<int> _primaryHiddenList;
        private int _primaryHiddenSlot = -1;
        private int _primaryHiddenCount = -1;
        private int _primaryHiddenRec = -1;

        // sceneBuildingIndex indexes LoadedWorldSimScene.Buildings; maxVisibleFloor < 0 / int.MaxValue or negative index restores.
        // Restoring a specific building index is owner-scoped so closing building B never clobbers building A's active cutaway.
        public void SetRoofCutaway(LoadedWorldSimScene scene, int sceneBuildingIndex, int maxVisibleFloor)
        {
            var hasBuilding = scene?.Buildings != null && sceneBuildingIndex >= 0 && sceneBuildingIndex < scene.Buildings.Count;
            var restore = maxVisibleFloor < 0 || maxVisibleFloor == int.MaxValue || !hasBuilding;
            if (restore)
            {
                if (hasBuilding && _cutIndex >= 0 && FindRecordCached(scene, sceneBuildingIndex) != _cutIndex) return;
                if (_cutIndex < 0 && _cutNode == null) return;
                ClearCutawayNode();
                _cutIndex = -1;
                _cutMaxFloor = int.MaxValue;
                if (_lightsOn) _entryLights.Update(_entryLightFocus, _cutIndex, true);
                if (!TryRestoreHiddenO1() && _lastFocus.X < 1e30f) Update(_lastFocus, force: true);
                return;
            }

            var targetIdx = FindRecordCached(scene, sceneBuildingIndex);
            if (targetIdx == _cutIndex && _cutNode != null && _cutMaxFloor == maxVisibleFloor) return;
            if (targetIdx == _cutIndex && targetIdx >= 0)
            {
                ClearCutawayNode();
                _cutMaxFloor = maxVisibleFloor;
                if (_assign[targetIdx].Kit >= 0) ShowCut(targetIdx, maxVisibleFloor);
                return;
            }

            ClearCutawayNode();
            var prevHadCut = _cutIndex >= 0;
            var prevRestoredO1 = !prevHadCut || TryRestoreHiddenO1();
            _cutIndex = targetIdx;
            if (_lightsOn) _entryLights.Update(_entryLightFocus, _cutIndex, true);
            _cutMaxFloor = maxVisibleFloor;

            if (!prevRestoredO1 && _lastFocus.X < 1e30f) Update(_lastFocus, force: true);
            else if (_cutIndex >= 0) HideBuildingO1(_cutIndex);

            if (_cutIndex >= 0 && _assign[_cutIndex].Kit >= 0) ShowCut(_cutIndex, maxVisibleFloor);
        }

        // G24 destructible-buildings hook: hide/show a static kit building when a proxy takes it over or is cleared.
        public void SetProxyExcluded(int buildingIndex, bool excluded)
        {
            if (!(excluded ? _proxyExcluded.Add(buildingIndex) : _proxyExcluded.Remove(buildingIndex))) return;
            ClearHiddenCache();
            if (_lastFocus.X < 1e30f) Update(_lastFocus, force: true);
        }

        internal MeshInstance3D CutawayForBuilding(int building)
        {
            return _cutIndex >= 0 && FindRecordCached(_scene, building) == _cutIndex ? _cutNode : null;
        }

        private void ClearCutawayNode()
        {
            if (_cutNode != null) SetDecayCutaway(_cutIndex, 100000f, false);
            if (_cutNode == null) return;
            SetWindowCutaway(_cutIndex, 100000f, false);
            _root.RemoveChild(_cutNode);
            _cutNode.QueueFree();
            _cutNode = null;
        }

        private void HideBuildingO1(int recIdx)
        {
            ClearHiddenCache();
            if (!TryLocatePrimaryPool(recIdx, out var mm, out var list, out var slot, out var plinthSlot)) return;

            var orig = mm.GetInstanceTransform(slot);
            _primaryHiddenMm = mm;
            _primaryHiddenList = list;
            _primaryHiddenSlot = slot;
            _primaryHiddenCount = list.Count;
            _primaryHiddenRec = recIdx;
            _hiddenSlots.Add(new HiddenSlot(mm, slot, orig));
            mm.SetInstanceTransform(slot, HiddenTransform);

            if (_plinthPool?.Multimesh is { } pmm && plinthSlot >= 0 && plinthSlot < pmm.InstanceCount)
            {
                _hiddenSlots.Add(new HiddenSlot(pmm, plinthSlot, pmm.GetInstanceTransform(plinthSlot)));
                pmm.SetInstanceTransform(plinthSlot, HiddenTransform);
            }
            HideRoofDetailsForBuilding(recIdx);
        }

        private bool TryLocatePrimaryPool(int recIdx, out MultiMesh mm, out List<int> list, out int slot, out int plinthSlot)
        {
            mm = null; list = null; slot = -1; plinthSlot = -1;
            var kit = _assign[recIdx].Kit;
            if ((uint)kit < (uint)_perKit.Length && TryLocateKitTier(recIdx, out mm, out list, out slot))
            {
                int offset = 0;
                for (int k = 0; k < kit; k++) offset += _perKit[k].Count;
                plinthSlot = offset + _perKit[kit].IndexOf(recIdx);
                return true;
            }
            if (_shellPool?.Multimesh is { } smm)
            {
                var idx = _shell.IndexOf(recIdx);
                if (idx >= 0 && idx < smm.InstanceCount)
                {
                    var offset = 0;
                    for (var k = 0; k < _perKit.Length; k++) offset += _perKit[k].Count;
                    mm = smm; list = _shell; slot = idx; plinthSlot = offset + idx;
                    return true;
                }
            }
            return false;
        }

        private void HideRoofDetailsForBuilding(int recIdx)
        {
            AssignedFootprint(recIdx, out var cx, out var cz, out var hw, out var hd, out var yaw);
            float floorY = _assign[recIdx].FloorY, cos = MathF.Cos(yaw), sin = MathF.Sin(yaw);
            float reach = MathF.Sqrt(hw * hw + hd * hd) + 3.8f, reach2 = reach * reach;
            HideRoofPoolMatches(_penthousePool, _penthouseBoxes, recIdx, cx, cz, hw, hd, cos, sin, floorY, reach2);
            HideRoofPoolMatches(_hvacPool, _hvacBoxes, recIdx, cx, cz, hw, hd, cos, sin, floorY, reach2);
            HideRoofPoolMatches(_skylightPool, _skylightBoxes, recIdx, cx, cz, hw, hd, cos, sin, floorY, reach2);
            HideRoofPoolMatches(_pitchedRoofPool, _pitchedPrisms, recIdx, cx, cz, hw, hd, cos, sin, floorY, reach2);
            HideRoofPoolMatches(_monopitchPool, _monopitchPrisms, recIdx, cx, cz, hw, hd, cos, sin, floorY, reach2);
        }

        private void HideRoofPoolMatches(
            MultiMeshInstance3D pool, List<BuildingPartInstance> boxes, int recIdx,
            float cx, float cz, float hw, float hd, float cos, float sin, float floorY, float reach2)
        {
            if (pool?.Multimesh is not { } mm || boxes == null || boxes.Count == 0) return;
            var limit = Math.Min(boxes.Count, mm.InstanceCount);
            for (var i = 0; i < limit; i++)
            {
                var pos = boxes[i].Xform.Origin;
                float dx = pos.X - cx, dz = pos.Z - cz;
                if (dx * dx + dz * dz > reach2 || pos.Y < floorY - 1.2f) continue;
                float lx = dx * cos - dz * sin, lz = dx * sin + dz * cos;
                var inCore = MathF.Abs(lx) <= hw + 0.65f && MathF.Abs(lz) <= hd + 0.65f;
                var inAccessory = !inCore && MathF.Abs(lx) <= hw + 3.8f && MathF.Abs(lz) <= hd + 2.2f && IsClosestBuilding(recIdx, pos.X, pos.Z, dx * dx + dz * dz);
                if (!inCore && !inAccessory) continue;
                _hiddenSlots.Add(new HiddenSlot(mm, i, boxes[i].Xform));
                mm.SetInstanceTransform(i, HiddenTransform);
            }
        }

        private bool IsClosestBuilding(int selfIdx, float px, float pz, float selfDist2)
        {
            int gx = (int)MathF.Floor(px / SpatialGridCellM), gz = (int)MathF.Floor(pz / SpatialGridCellM);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (!_bldgGrid.TryGetValue(GridKey(gx + dx, gz + dz), out var bucket)) continue;
                for (var k = 0; k < bucket.Count; k++)
                {
                    var j = bucket[k];
                    if (j == selfIdx || _suppressed[j]) continue;
                    AssignedFootprint(j, out var bx, out var bz, out _, out _, out _);
                    float d2 = (px - bx) * (px - bx) + (pz - bz) * (pz - bz);
                    if (d2 < selfDist2) return false;
                }
            }
            return true;
        }

        private bool TryRestoreHiddenO1()
        {
            if (_primaryHiddenMm == null || _primaryHiddenList == null || _primaryHiddenSlot < 0)
            {
                ClearHiddenCache();
                return false;
            }
            var valid = GodotObject.IsInstanceValid(_primaryHiddenMm)
                && _primaryHiddenList.Count == _primaryHiddenCount
                && _primaryHiddenSlot < _primaryHiddenList.Count
                && _primaryHiddenList[_primaryHiddenSlot] == _primaryHiddenRec
                && _primaryHiddenSlot < _primaryHiddenMm.InstanceCount
                && _primaryHiddenMm.GetInstanceTransform(_primaryHiddenSlot).Origin.Y < -5000f;
            if (!valid) { ClearHiddenCache(); return false; }

            for (var i = 0; i < _hiddenSlots.Count; i++)
            {
                var h = _hiddenSlots[i];
                if (GodotObject.IsInstanceValid(h.Mm) && h.Slot < h.Mm.InstanceCount && h.Mm.GetInstanceTransform(h.Slot).Origin.Y < -5000f)
                    h.Mm.SetInstanceTransform(h.Slot, h.Orig);
            }
            ClearHiddenCache();
            return true;
        }

        private void ClearHiddenCache()
        {
            _hiddenSlots.Clear();
            _primaryHiddenMm = null;
            _primaryHiddenList = null;
            _primaryHiddenSlot = -1;
            _primaryHiddenCount = -1;
            _primaryHiddenRec = -1;
        }

        private void ShowCut(int i, int maxVisibleFloor)
        {
            var kitIdx = _assign[i].Kit;
            var fullMesh = _lib.Full(kitIdx);
            if (fullMesh == null) return;
            _lib.GroundFloors.TryGetValue(_lib.Entries[kitIdx].Name, out var floorPlan);
            var upper = floorPlan?.GetUpperFloor(maxVisibleFloor);
            var xform = KitTransform(i);
            var sy = MathF.Max(0.20f, xform.Basis.Scale.Y);
            var legacyLevel = floorPlan == null ? Math.Clamp(maxVisibleFloor, 0, Math.Max(1, _recs[i].Floors) - 1) : 0;
            var cutMesh = upper == null && legacyLevel == 0 ? GetGroundFloorCutawayMesh(kitIdx, fullMesh) : fullMesh;

            _cutNode = new MeshInstance3D { Name = "Cutaway", Mesh = cutMesh, MaterialOverride = _mat, Transform = xform };
            _root.AddChild(_cutNode);
            var tint = BuildingKitMatcher.ResolveWallTint(_assign[i].Tint);
            _cutNode.SetInstanceShaderParameter("tint_override", new Vector3(tint.R, tint.G, tint.B));
            _cutNode.SetInstanceShaderParameter("lot_condition_override", ConditionBand(_scene.Seed, i) / 31f);
            // Clamp clip_y strictly below any low 2.50..3.00 m street-side awning overhang even on small-sy kits.
            var cutH = MathF.Max(0.76f, MathF.Min(CutawayWaistHeightM, sy * 2.40f));
            var legacyStorey = Math.Clamp(_recs[i].H / Math.Max(1, _recs[i].Floors), 2.6f, MathF.Max(2.6f, FloorHeightM * sy));
            var clip = xform.Origin.Y + (upper?.BaseY * sy ?? legacyLevel * legacyStorey) + cutH;
            _cutNode.SetInstanceShaderParameter("clip_y", clip);
            SetWindowCutaway(i, clip, true);
            SetDecayCutaway(i, clip, true);
        }

        // Strip all triangles starting >= 2.60 m model space (3.00..3.50 m street-side canopy roofs & upper floor slabs)
        // while keeping 100% of ground-floor slabs, walls, windows & doors intact for InteriorDresser & clip_y.
        private Mesh GetGroundFloorCutawayMesh(int kitIdx, Mesh src)
        {
            if (_cutMeshes.TryGetValue(kitIdx, out var cached)) return cached;
            return _cutMeshes[kitIdx] = BuildGroundFloorCutawayMesh(src);
        }

        internal static Mesh BuildGroundFloorCutawayMesh(Mesh src)
        {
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

            arrays[(int)Mesh.ArrayType.Index] = kept.ToArray();
            var dst = new ArrayMesh();
            dst.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            if (KitGroundFloor.ByMesh.TryGetValue(src, out var floor)) KitGroundFloor.ByMesh.Add(dst, floor);
            return dst;
        }

        private int FindRecordCached(LoadedWorldSimScene scene, int sceneBuildingIndex)
        {
            if (_sceneToRec.TryGetValue(sceneBuildingIndex, out var cached)) return cached;
            var b = scene.Buildings[sceneBuildingIndex];
            var found = FindRecord(b.X, b.Z);
            _sceneToRec[sceneBuildingIndex] = found;
            return found;
        }

        private int FindRecord(float x, float z)
        {
            var best = -1;
            var bestD = 400f; // within 20 m
            int gx = (int)MathF.Floor(x / SpatialGridCellM), gz = (int)MathF.Floor(z / SpatialGridCellM);
            for (var dx = -1; dx <= 1; dx++)
            for (var dz = -1; dz <= 1; dz++)
            {
                if (!_bldgGrid.TryGetValue(GridKey(gx + dx, gz + dz), out var bucket)) continue;
                for (var k = 0; k < bucket.Count; k++)
                {
                    var i = bucket[k];
                    float ex = _recs[i].Cx - x, ez = _recs[i].Cz - z, d = ex * ex + ez * ez;
                    if (d < bestD) { bestD = d; best = i; }
                }
            }
            if (best >= 0) return best;
            for (var i = 0; i < _recs.Length; i++)
            {
                float ex = _recs[i].Cx - x, ez = _recs[i].Cz - z, d = ex * ex + ez * ez;
                if (d < bestD) { bestD = d; best = i; }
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
