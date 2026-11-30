// GodotInteriorDresser.cs — Track D Walkable Interiors & Typed NPC Sockets renderer for Godot 4.7.2.
// Validates canonical v22 bindings (171 props, 11 typed NPC sockets across corner-shop, house-two-storey,
// clinic) at startup, triggers roof/shell cutaway strictly when the camera focuses inside a building's
// footprint (< 55 m), and renders ONLY the active building's grounded Floor-0 architectural slab,
// cut-down exterior/partition walls, doorway, furniture props, NPC sockets, and grounded occupants.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotInteriorDresser : IGodotInteriorSystem
    {
        private const float CutawayTriggerDistanceM = 55f;
        private const float FloorTopY = 0.28f;
        private const float WallCutHeight = 1.30f;
        private const int MaxRenderedProps = 128;
        private const int MaxRenderedRoomSlabs = 64;
        private const int MaxRenderedSockets = 32;
        private const int MaxRenderedOccupants = 16;

        private static readonly string[] CanonicalArchetypes = { "corner-shop", "house-two-storey", "clinic" };

        private readonly List<GodotResolvedInteriorProp> _catalogProps = new(256);
        private readonly List<GodotResolvedNpcSocket> _catalogSockets = new(32);
        private readonly List<GodotResolvedInteriorProp> _activeProps = new(96);
        private readonly List<GodotResolvedNpcSocket> _activeSockets = new(16);
        private readonly Dictionary<string, InteriorRectXZ[]> _roomRectBuffer = new(StringComparer.OrdinalIgnoreCase);

        private LoadedWorldSimScene _scene;
        private ZomberaAssetPaths _paths;
        private IGodotWorldBuilder _world;
        private GodotInteriorBindingsLoader _loader;
        private IndoorLayoutLibrary _layouts;

        private Node3D _interiorsRoot;
        private MultiMesh _propMesh;
        private MultiMesh _slabMesh;
        private MultiMesh _socketRingMesh;
        private MultiMesh _occupantMesh;
        private bool _occupantIsRealGlb;

        private bool _forceCutaway;
        private int _forcedMaxFloor;
        private int _hiddenBaselineIdx = -1;
        private Transform3D _savedWallXform;
        private Transform3D _savedRoofXform;

        public int ResolvedPropCount { get; private set; }
        public int ActiveSocketCount { get; private set; }
        public int ActiveCutawayBuildingIndex { get; private set; } = -1;

        public void Initialize(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, IGodotWorldBuilder world)
        {
            _scene = scene;
            _paths = paths;
            _world = world;
            _layouts = IndoorLayoutLibrary.Shared;
            _loader = GodotInteriorBindingsLoader.LoadFromFile(paths?.InteriorBindingsPath);

            _interiorsRoot = new Node3D { Name = "ZomberaWalkableInteriors", Visible = false };
            parent.AddChild(_interiorsRoot);

            BuildBatchedPools();
            ValidateCanonicalCatalog();
        }

        public void SetCutawayOverride(bool enabled, int maxVisibleFloor = 0)
        {
            _forceCutaway = enabled;
            _forcedMaxFloor = Math.Max(0, maxVisibleFloor);
        }

        public void Update(Vector2 focusXZ, float cameraDist, GameSimFrame frame, float dt)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0 || _world == null) return;

            var closestIdx = FindBuildingContainingFocus(focusXZ);
            var wantCutaway = (_forceCutaway || cameraDist < CutawayTriggerDistanceM) && closestIdx >= 0;
            if (!wantCutaway)
            {
                if (_interiorsRoot != null) _interiorsRoot.Visible = false;
                ClearCutawayIfActive();
                return;
            }

            if (_interiorsRoot != null) _interiorsRoot.Visible = true;
            if (closestIdx != ActiveCutawayBuildingIndex)
            {
                ClearCutawayIfActive();
                ActiveCutawayBuildingIndex = closestIdx;
                _world.SetBuildingRoofCutaway(closestIdx, _forcedMaxFloor);
                HideBaselineShellForCutaway(closestIdx);
                RenderActiveBuildingCutaway(closestIdx);
            }
        }

        private void BuildBatchedPools()
        {
            _propMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorFurnitureProps", MaxRenderedProps,
                new BoxMesh { Size = Vector3.One }, 0.62f, 0.08f, false);
            _slabMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorRoomFloorsAndWalls", MaxRenderedRoomSlabs,
                new BoxMesh { Size = Vector3.One }, 0.85f, 0.0f, false);
            _socketRingMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorNpcSockets", MaxRenderedSockets,
                new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.34f, Height = 0.04f }, 0.35f, 0.1f, true);
            var glbHumanoid = GodotGlbMeshExtractor.ExtractStaticHumanoidMesh(_paths?.PlayerGlbPath, 0, out _, out _, out _);
            _occupantIsRealGlb = glbHumanoid != null;
            Mesh occupantGeo = glbHumanoid ?? (Mesh)new CapsuleMesh { Radius = 0.24f, Height = 1.48f };
            _occupantMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorNpcOccupants", MaxRenderedOccupants,
                occupantGeo, 0.78f, 0.0f, false);
        }

        private void ValidateCanonicalCatalog()
        {
            _catalogProps.Clear();
            _catalogSockets.Clear();
            if (_loader == null || _loader.Blueprints.Count == 0) return;

            var focus = ComputeSceneFocus();
            var used = new HashSet<int>();
            var sampleIdx = -1;
            for (var a = 0; a < CanonicalArchetypes.Length; a++)
            {
                var arch = CanonicalArchetypes[a];
                if (!_loader.Blueprints.TryGetValue(arch, out var bp)) continue;
                var bIdx = PickBestBuildingForArchetype(arch, focus, used);
                if (bIdx >= 0) { used.Add(bIdx); if (sampleIdx < 0) sampleIdx = bIdx; }
                var meta = bIdx >= 0 && _scene?.Buildings != null ? _scene.Buildings[bIdx] : null;
                var origin = meta != null ? BuildingOrigin(meta) : new Vector3(focus.X, SampleTerrain(focus.X, focus.Y), focus.Y);
                var rects = BuildRoomRectsForBuilding(meta, bp.BuildingId, out var centerXZ, out var storeyH);
                _loader.ResolveBuilding(bp, bIdx, origin, meta?.YawRad ?? 0f, storeyH, rects, centerXZ, _catalogProps, _catalogSockets);
            }

            ResolvedPropCount = _catalogProps.Count;
            ActiveSocketCount = _catalogSockets.Count;
            if (sampleIdx >= 0 && _scene?.Buildings != null)
            {
                var b0 = _scene.Buildings[sampleIdx];
                GD.Print($"[Interiors] Props={ResolvedPropCount} Sockets={ActiveSocketCount} CityFocus=({focus.X:F1},{focus.Y:F1}) SampleBuildingXZ=({b0.X:F1},{b0.Z:F1})");
            }
        }

        private void RenderActiveBuildingCutaway(int buildingIdx)
        {
            _activeProps.Clear();
            _activeSockets.Clear();
            if (_loader == null || _scene?.Buildings == null || buildingIdx < 0 || buildingIdx >= _scene.Buildings.Count) return;

            var b = _scene.Buildings[buildingIdx];
            if (!_loader.TryResolveBlueprint(b.Use ?? b.Kind.ToString(), out var bp)) return;

            var w = Math.Clamp(b.Width, 9f, 20f);
            var d = Math.Clamp(b.Depth, 9f, 20f);
            var maxGroundY = SampleFootprintMaxTerrain(b.X, b.Z, w * 0.5f, d * 0.5f);
            var groundOrigin = new Vector3(b.X, maxGroundY, b.Z);
            var floorOrigin = groundOrigin + new Vector3(0f, FloorTopY, 0f);
            var rects = BuildRoomRectsForBuilding(b, bp.BuildingId, out var centerXZ, out var storeyH);
            _loader.ResolveBuilding(bp, buildingIdx, floorOrigin, b.YawRad, storeyH, rects, centerXZ, _activeProps, _activeSockets);

            BuildCutawayArchitecture(groundOrigin, b.YawRad, w, d, rects, centerXZ, bp.BuildingId);
            UploadActivePropsSocketsAndOccupants(groundOrigin, b.YawRad, w, d);
        }

        private float SampleFootprintMaxTerrain(float cx, float cz, float hw, float hd)
        {
            var y = SampleTerrain(cx, cz);
            y = MathF.Max(y, SampleTerrain(cx - hw, cz - hd));
            y = MathF.Max(y, SampleTerrain(cx + hw, cz - hd));
            y = MathF.Max(y, SampleTerrain(cx - hw, cz + hd));
            y = MathF.Max(y, SampleTerrain(cx + hw, cz + hd));
            return y;
        }

        private void BuildCutawayArchitecture(
            Vector3 groundOrigin, float yawRad, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var bRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var cursor = 0;

            // 1. Solid raised architectural foundation skirt (top at +FloorTopY, extends 1.2 m down to seal slopes).
            var slabCol = archetype == "clinic"
                ? new Color(0.84f, 0.87f, 0.89f)
                : (archetype == "corner-shop" ? new Color(0.76f, 0.74f, 0.69f) : new Color(0.64f, 0.52f, 0.39f));
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, FloorTopY - 0.60f, 0f), new Vector3(w + 0.2f, 1.20f, d + 0.2f), slabCol);

            // 2. Room floor accent tiles on top of foundation (Floor 0 only).
            var tileIdx = 0;
            foreach (var kv in rects)
            {
                if (kv.Key.StartsWith("l1", StringComparison.OrdinalIgnoreCase) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                var roomCol = (tileIdx++ % 2 == 0) ? slabCol.Lightened(0.06f) : slabCol.Darkened(0.06f);
                var lc = new Vector3(r.CenterX - centerXZ.X, FloorTopY + 0.015f, -(r.CenterZ - centerXZ.Y));
                EmitSlab(ref cursor, bRot, groundOrigin, lc, new Vector3(MathF.Max(1f, r.Width - 0.12f), 0.03f, MathF.Max(1f, r.Depth - 0.12f)), roomCol);
            }

            // 3. Cut-down exterior perimeter walls (1.30 m tall, warm plaster, 1.8 m front doorway gap on -Z).
            var wallCol = new Color(0.84f, 0.81f, 0.76f);
            var trimCol = new Color(0.32f, 0.33f, 0.36f);
            var wy = FloorTopY + WallCutHeight * 0.5f;
            var hw = w * 0.5f;
            var hd = d * 0.5f;
            var wt = 0.24f;
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, wy, hd - wt * 0.5f), new Vector3(w, WallCutHeight, wt), wallCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(-hw + wt * 0.5f, wy, 0f), new Vector3(wt, WallCutHeight, d), wallCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(hw - wt * 0.5f, wy, 0f), new Vector3(wt, WallCutHeight, d), wallCol);

            // Split front wall with clean 1.8 m doorway opening.
            var segW = MathF.Max(1.0f, (w - 1.8f) * 0.5f);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(-hw + segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, WallCutHeight, wt), wallCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(hw - segW * 0.5f, wy, -hd + wt * 0.5f), new Vector3(segW, WallCutHeight, wt), wallCol);

            // Dark top cut-cap along perimeter for architectural cutaway readability + 1 interior room divider wall.
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, FloorTopY + WallCutHeight + 0.03f, hd - wt * 0.5f), new Vector3(w, 0.06f, wt + 0.02f), trimCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(-hw + wt * 0.5f, FloorTopY + WallCutHeight + 0.03f, 0f), new Vector3(wt + 0.02f, 0.06f, d), trimCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(hw - wt * 0.5f, FloorTopY + WallCutHeight + 0.03f, 0f), new Vector3(wt + 0.02f, 0.06f, d), trimCol);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, FloorTopY + 0.55f, hd * 0.25f), new Vector3(w * 0.52f, 1.10f, 0.14f), wallCol.Darkened(0.05f));

            _slabMesh.VisibleInstanceCount = Math.Min(cursor, MaxRenderedRoomSlabs);
        }

        private void EmitSlab(ref int cursor, Basis bRot, Vector3 origin, Vector3 localPos, Vector3 size, Color col)
        {
            if (cursor >= MaxRenderedRoomSlabs) return;
            _slabMesh.SetInstanceTransform(cursor, new Transform3D(bRot * Basis.FromScale(size), origin + bRot * localPos));
            _slabMesh.SetInstanceColor(cursor, col);
            cursor++;
        }

        private void UploadActivePropsSocketsAndOccupants(Vector3 groundOrigin, float yawRad, float w, float d)
        {
            var invRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            var maxX = w * 0.5f - 0.36f;
            var maxZ = d * 0.5f - 0.36f;

            var pCount = 0;
            for (var i = 0; i < _activeProps.Count && pCount < MaxRenderedProps; i++)
            {
                var p = _activeProps[i];
                if (p.FloorLevel > _forcedMaxFloor) continue;
                var local = invRot * (p.WorldPosition - groundOrigin);
                var halfSpan = MathF.Max(p.EffectiveSize.X, p.EffectiveSize.Z) * 0.45f;
                if (MathF.Abs(local.X) + halfSpan > maxX || MathF.Abs(local.Z) + halfSpan > maxZ) continue;
                var centerPos = p.WorldPosition + new Vector3(0f, p.EffectiveSize.Y * 0.5f, 0f);
                _propMesh.SetInstanceTransform(pCount, new Transform3D(p.WorldBasis * Basis.FromScale(p.EffectiveSize), centerPos));
                _propMesh.SetInstanceColor(pCount, PickPropCategoryColor(p.PropKey, p.Role));
                pCount++;
            }
            _propMesh.VisibleInstanceCount = pCount;

            var sCount = 0;
            var oCount = 0;
            for (var i = 0; i < _activeSockets.Count && sCount < MaxRenderedSockets; i++)
            {
                var s = _activeSockets[i];
                if (s.FloorLevel > _forcedMaxFloor) continue;
                var local = invRot * (s.WorldPosition - groundOrigin);
                if (MathF.Abs(local.X) > maxX - 0.3f || MathF.Abs(local.Z) > maxZ - 0.3f) continue;
                _socketRingMesh.SetInstanceTransform(sCount, new Transform3D(Basis.Identity, s.WorldPosition + new Vector3(0f, 0.03f, 0f)));
                var col = _loader.InteractionKinds.TryGetValue(s.RawKind, out var kdef) ? kdef.AccentColor : new Color(0.35f, 0.80f, 0.95f);
                _socketRingMesh.SetInstanceColor(sCount, col);
                sCount++;

                if (oCount >= MaxRenderedOccupants) continue;
                var supine = s.SocketType == GodotInteriorSocketType.Sleep_Supine;
                var yOff = _occupantIsRealGlb ? (supine ? 0.16f : 0.02f) : (supine ? 0.28f : 0.76f);
                var basis = supine ? Basis.FromEuler(new Vector3(Mathf.Pi * 0.5f, 0f, 0f)) : Basis.Identity;
                _occupantMesh.SetInstanceTransform(oCount, new Transform3D(basis, s.WorldPosition + new Vector3(0f, yOff, 0f)));
                _occupantMesh.SetInstanceColor(oCount, s.Sex == "female" ? new Color(0.56f, 0.40f, 0.44f) : new Color(0.34f, 0.44f, 0.56f));
                oCount++;
            }
            _socketRingMesh.VisibleInstanceCount = sCount;
            _occupantMesh.VisibleInstanceCount = oCount;
        }

        private IReadOnlyDictionary<string, InteriorRectXZ[]> BuildRoomRectsForBuilding(
            WorldSimBuildingMeta b, string blueprintId, out Vector2 centerXZ, out float storeyH)
        {
            _roomRectBuffer.Clear();
            storeyH = 3.0f;

            var layout = b != null ? _layouts?.MatchForBuilding(b) : null;
            if (layout != null && layout.Levels.Count > 0)
            {
                storeyH = MathF.Max(2.6f, layout.StoreyHeight);
                centerXZ = new Vector2(layout.CenterX, layout.CenterZ);
                for (var li = 0; li < layout.Levels.Count; li++)
                {
                    var lvl = layout.Levels[li];
                    for (var ri = 0; ri < lvl.Rooms.Count; ri++)
                    {
                        var rm = lvl.Rooms[ri];
                        _roomRectBuffer[rm.Id] = new[] { new InteriorRectXZ(rm.MinX, rm.MinZ, rm.MaxX - rm.MinX, rm.MaxZ - rm.MinZ) };
                    }
                }
                if (_roomRectBuffer.Count > 0) return _roomRectBuffer;
            }

            var w = b != null ? Math.Clamp(b.Width, 8f, 16f) : 11f;
            var d = b != null ? Math.Clamp(b.Depth, 8f, 16f) : 10f;
            centerXZ = new Vector2(w * 0.5f, d * 0.5f);
            PopulateCanonicalRoomRects(blueprintId, w, d);
            return _roomRectBuffer;
        }

        private void PopulateCanonicalRoomRects(string blueprintId, float w, float d)
        {
            var hw = w * 0.5f;
            var hd = d * 0.5f;
            if (blueprintId == "corner-shop")
            {
                _roomRectBuffer["l0_shop_floor"] = new[] { new InteriorRectXZ(0.3f, 0.3f, w - 0.6f, d * 0.64f) };
                _roomRectBuffer["l0_back_office"] = new[] { new InteriorRectXZ(0.3f, d * 0.68f, hw - 0.4f, d * 0.28f) };
                _roomRectBuffer["l0_storage"] = new[] { new InteriorRectXZ(hw + 0.1f, d * 0.68f, hw - 0.4f, d * 0.28f) };
                return;
            }
            if (blueprintId == "clinic")
            {
                _roomRectBuffer["l0_waiting"] = new[] { new InteriorRectXZ(0.3f, 0.3f, hw - 0.4f, hd - 0.4f) };
                _roomRectBuffer["l0_exam_1"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.3f, hw - 0.4f, hd - 0.4f) };
                _roomRectBuffer["l0_consult"] = new[] { new InteriorRectXZ(0.3f, hd + 0.1f, hw - 0.4f, hd - 0.4f) };
                _roomRectBuffer["l0_ward"] = new[] { new InteriorRectXZ(hw + 0.1f, hd + 0.1f, hw - 0.4f, hd - 0.4f) };
                return;
            }
            _roomRectBuffer["l0_living"] = new[] { new InteriorRectXZ(0.3f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l0_kitchen"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l0_dining"] = new[] { new InteriorRectXZ(0.3f, hd + 0.1f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l1_bedroom_master"] = new[] { new InteriorRectXZ(0.3f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l1_bedroom_guest"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.3f, hw - 0.4f, hd - 0.4f) };
            _roomRectBuffer["l1_bathroom"] = new[] { new InteriorRectXZ(0.3f, hd + 0.1f, hw * 0.65f, hd * 0.65f) };
        }

        private void ClearCutawayIfActive()
        {
            if (ActiveCutawayBuildingIndex < 0) return;
            _world.SetBuildingRoofCutaway(ActiveCutawayBuildingIndex, -1);
            RestoreBaselineShellIfHidden();
            ActiveCutawayBuildingIndex = -1;
            if (_propMesh != null) _propMesh.VisibleInstanceCount = 0;
            if (_slabMesh != null) _slabMesh.VisibleInstanceCount = 0;
            if (_socketRingMesh != null) _socketRingMesh.VisibleInstanceCount = 0;
            if (_occupantMesh != null) _occupantMesh.VisibleInstanceCount = 0;
        }

        private void HideBaselineShellForCutaway(int idx)
        {
            if (_world == null || _world.LoadedKitCount > 0 || idx < 0 || _scene?.Buildings == null || idx >= _scene.Buildings.Count) return;
            RestoreBaselineShellIfHidden();
            var root = _interiorsRoot?.GetParent();
            var walls = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingWalls")?.Multimesh;
            var roofs = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingRoofs")?.Multimesh;
            if (walls == null || roofs == null) return;

            var b = _scene.Buildings[idx];
            var mmIdx = FindBaselineMultiMeshIndex(walls, b.X, b.Z);
            if (mmIdx < 0 || mmIdx >= roofs.InstanceCount) return;

            _savedWallXform = walls.GetInstanceTransform(mmIdx);
            _savedRoofXform = roofs.GetInstanceTransform(mmIdx);
            var collapsed = new Transform3D(Basis.FromScale(Vector3.Zero), _savedWallXform.Origin);
            walls.SetInstanceTransform(mmIdx, collapsed);
            roofs.SetInstanceTransform(mmIdx, collapsed);
            _hiddenBaselineIdx = mmIdx;
        }

        private static int FindBaselineMultiMeshIndex(MultiMesh mm, float bx, float bz)
        {
            var best = -1;
            var bestD2 = 4.0f;
            for (var i = 0; i < mm.InstanceCount; i++)
            {
                var o = mm.GetInstanceTransform(i).Origin;
                var d2 = (o.X - bx) * (o.X - bx) + (o.Z - bz) * (o.Z - bz);
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private void RestoreBaselineShellIfHidden()
        {
            if (_hiddenBaselineIdx < 0) return;
            var root = _interiorsRoot?.GetParent();
            var walls = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingWalls")?.Multimesh;
            var roofs = root?.GetNodeOrNull<MultiMeshInstance3D>("CityBuildingRoofs")?.Multimesh;
            if (walls != null && _hiddenBaselineIdx < walls.InstanceCount)
                walls.SetInstanceTransform(_hiddenBaselineIdx, _savedWallXform);
            if (roofs != null && _hiddenBaselineIdx < roofs.InstanceCount)
                roofs.SetInstanceTransform(_hiddenBaselineIdx, _savedRoofXform);
            _hiddenBaselineIdx = -1;
        }

        private int FindBuildingContainingFocus(Vector2 focusXZ)
        {
            var bestIdx = -1;
            var bestDistSq = float.MaxValue;
            var buildings = _scene.Buildings;
            for (var i = 0; i < buildings.Count; i++)
            {
                var b = buildings[i];
                var dx = b.X - focusXZ.X;
                var dz = b.Z - focusXZ.Y;
                var dSq = dx * dx + dz * dz;
                var triggerR = Math.Clamp(MathF.Min(b.Width, b.Depth) * 0.55f, 4.5f, 7.5f);
                if (dSq <= triggerR * triggerR && dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private int PickBestBuildingForArchetype(string archetype, Vector2 focus, HashSet<int> used)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0) return -1;
            var wantCommercial = archetype == "corner-shop" || archetype == "clinic";
            var bestIdx = -1;
            var bestScore = float.MaxValue;
            for (var i = 0; i < _scene.Buildings.Count; i++)
            {
                if (used.Contains(i)) continue;
                var b = _scene.Buildings[i];
                var dist = MathF.Sqrt((b.X - focus.X) * (b.X - focus.X) + (b.Z - focus.Y) * (b.Z - focus.Y));
                var isComm = (b.Use ?? "").Contains("Commercial", StringComparison.OrdinalIgnoreCase);
                var score = dist + ((isComm == wantCommercial) ? 0f : 40f);
                if (score < bestScore) { bestScore = score; bestIdx = i; }
            }
            return bestIdx;
        }

        private Vector2 ComputeSceneFocus() =>
            _world != null && _scene != null ? _world.ComputeCityFocus(_scene) : Vector2.Zero;

        private Vector3 BuildingOrigin(WorldSimBuildingMeta b) => new(b.X, SampleTerrain(b.X, b.Z), b.Z);
        private float SampleTerrain(float x, float z) => _scene?.Terrain != null ? _scene.Terrain.Sample(x, z) : 0f;

        private static Color PickPropCategoryColor(string key, string role)
        {
            var k = (key ?? "").ToLowerInvariant();
            if (k.Contains("monitor") || k.Contains("tv") || k.Contains("pos") || k.Contains("register") || k.Contains("computer"))
                return new Color(0.16f, 0.22f, 0.30f);
            if (k.Contains("hospital") || k.Contains("clinic") || k.Contains("exam") || k.Contains("fridge") || k.Contains("toilet") || k.Contains("sink"))
                return new Color(0.90f, 0.92f, 0.94f);
            if (k.Contains("bed") || k.Contains("sofa") || k.Contains("couch"))
                return new Color(0.32f, 0.46f, 0.62f);
            if (k.Contains("counter") || k.Contains("desk") || k.Contains("table") || k.Contains("shelf") || k.Contains("bookcase"))
                return new Color(0.56f, 0.39f, 0.25f);
            if (k.Contains("chair") || k.Contains("stool") || k.Contains("bench"))
                return new Color(0.46f, 0.34f, 0.26f);
            return (role ?? "").Equals("rug", StringComparison.OrdinalIgnoreCase)
                ? new Color(0.52f, 0.28f, 0.26f)
                : new Color(0.62f, 0.60f, 0.56f);
        }

        private static MultiMesh CreateMultiMeshPool(
            Node3D parent, string name, int capacity, Mesh mesh, float roughness, float metallic, bool emissive)
        {
            var mm = new MultiMesh
            {
                TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
                UseColors = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh
            };
            var mat = new StandardMaterial3D
            {
                VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic,
                EmissionEnabled = emissive,
                Emission = emissive ? new Color(0.28f, 0.72f, 0.96f) : Colors.Black,
                EmissionEnergyMultiplier = emissive ? 1.2f : 0f
            };
            parent.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat });
            return mm;
        }
    }
}
