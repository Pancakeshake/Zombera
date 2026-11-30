// GodotInteriorDresser.cs — Track D Walkable Interiors & Typed NPC Sockets renderer for Godot 4.7.2.
// Loads canonical v22 bindings (171 props, 11 typed NPC sockets across corner-shop, house-two-storey,
// clinic), triggers roof/upper-storey cutaway at cameraDist < 55m, and renders room slabs/walls,
// category-coded furniture props, and live NPC socket occupants via batched MultiMeshInstance3D pools.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotInteriorDresser : IGodotInteriorSystem
    {
        private const float CutawayTriggerDistanceM = 55f;
        private const int MaxRenderedProps = 256;
        private const int MaxRenderedRoomSlabs = 64;
        private const int MaxRenderedSockets = 32;
        private const int MaxRenderedOccupants = 32;

        private static readonly string[] CanonicalArchetypes = { "corner-shop", "house-two-storey", "clinic" };

        private readonly List<GodotResolvedInteriorProp> _resolvedProps = new(256);
        private readonly List<GodotResolvedNpcSocket> _resolvedSockets = new(32);
        private readonly List<GodotResolvedInteriorProp> _extraPropsBuffer = new(72);
        private readonly List<GodotResolvedNpcSocket> _extraSocketsBuffer = new(8);
        private readonly List<int> _archetypeBuildingIndices = new(3);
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
            ResolveCanonicalBuildings();
            UploadBatchedPropsAndSockets();
            var focus = ComputeSceneFocus();
            if (_archetypeBuildingIndices.Count > 0 && _archetypeBuildingIndices[0] >= 0 && _scene?.Buildings != null)
            {
                var b0 = _scene.Buildings[_archetypeBuildingIndices[0]];
                GD.Print($"[Interiors] Props={ResolvedPropCount} Sockets={ActiveSocketCount} CityFocus=({focus.X:F1},{focus.Y:F1}) SampleBuildingXZ=({b0.X:F1},{b0.Z:F1})");
            }
        }

        public void SetCutawayOverride(bool enabled, int maxVisibleFloor = 0)
        {
            _forceCutaway = enabled;
            _forcedMaxFloor = Math.Max(0, maxVisibleFloor);
        }

        public void Update(Vector2 focusXZ, float cameraDist, GameSimFrame frame, float dt)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0 || _world == null) return;

            var closestIdx = FindClosestBuildingIndex(focusXZ);
            var wantCutaway = _forceCutaway || (cameraDist < CutawayTriggerDistanceM && closestIdx >= 0);
            if (!wantCutaway)
            {
                if (_interiorsRoot != null) _interiorsRoot.Visible = false;
                ClearCutawayIfActive();
                SyncOccupants(frame, -1);
                return;
            }
            if (_interiorsRoot != null) _interiorsRoot.Visible = true;

            if (closestIdx != ActiveCutawayBuildingIndex)
            {
                if (ActiveCutawayBuildingIndex >= 0)
                {
                    _world.SetBuildingRoofCutaway(ActiveCutawayBuildingIndex, -1);
                    RestoreBaselineShellIfHidden();
                }
                ActiveCutawayBuildingIndex = closestIdx;
                if (closestIdx >= 0)
                {
                    _world.SetBuildingRoofCutaway(closestIdx, _forcedMaxFloor);
                    HideBaselineShellForCutaway(closestIdx);
                    EnsureBuildingDressedForCutaway(closestIdx);
                }
            }

            SyncOccupants(frame, ActiveCutawayBuildingIndex);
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

        private void ResolveCanonicalBuildings()
        {
            _resolvedProps.Clear();
            _resolvedSockets.Clear();
            _archetypeBuildingIndices.Clear();
            if (_loader == null || _loader.Blueprints.Count == 0) return;

            var focus = ComputeSceneFocus();
            var usedIndices = new HashSet<int>();
            var slabCursor = 0;

            for (var a = 0; a < CanonicalArchetypes.Length; a++)
            {
                var archetypeId = CanonicalArchetypes[a];
                if (!_loader.Blueprints.TryGetValue(archetypeId, out var bp)) continue;

                var bIdx = PickBestBuildingForArchetype(archetypeId, focus, usedIndices);
                if (bIdx >= 0) usedIndices.Add(bIdx);
                _archetypeBuildingIndices.Add(bIdx);
                ResolveOneBuildingIntoPools(bp, bIdx, a, ref slabCursor);
            }

            _slabMesh.VisibleInstanceCount = Math.Min(slabCursor, MaxRenderedRoomSlabs);
            ResolvedPropCount = _resolvedProps.Count;
            ActiveSocketCount = _resolvedSockets.Count;
        }

        private void EnsureBuildingDressedForCutaway(int buildingIdx)
        {
            if (buildingIdx < 0 || _archetypeBuildingIndices.Contains(buildingIdx)) return;
            if (_loader == null || _scene?.Buildings == null || buildingIdx >= _scene.Buildings.Count) return;

            var b = _scene.Buildings[buildingIdx];
            if (!_loader.TryResolveBlueprint(b.Use ?? b.Kind.ToString(), out var bp)) return;

            _extraPropsBuffer.Clear();
            _extraSocketsBuffer.Clear();
            var rects = BuildRoomRectsForBuilding(b, bp.BuildingId, out var centerXZ, out var storeyH);
            _loader.ResolveBuilding(bp, buildingIdx, BuildingOrigin(b), b.YawRad, storeyH, rects, centerXZ, _extraPropsBuffer, _extraSocketsBuffer);
            UploadExtraPropsToTail(_extraPropsBuffer);
        }

        private void ResolveOneBuildingIntoPools(GodotBuildingBlueprintDef bp, int bIdx, int slotOrdinal, ref int slabCursor)
        {
            WorldSimBuildingMeta meta = null;
            Vector3 origin;
            float yawRad;
            if (bIdx >= 0 && _scene?.Buildings != null && bIdx < _scene.Buildings.Count)
            {
                meta = _scene.Buildings[bIdx];
                origin = BuildingOrigin(meta);
                yawRad = meta.YawRad;
            }
            else
            {
                var focus = ComputeSceneFocus();
                origin = new Vector3(focus.X + (slotOrdinal - 1) * 18f, SampleTerrain(focus.X, focus.Y), focus.Y);
                yawRad = 0f;
            }

            var rects = BuildRoomRectsForBuilding(meta, bp.BuildingId, out var centerXZ, out var storeyH);
            _loader.ResolveBuilding(bp, bIdx, origin, yawRad, storeyH, rects, centerXZ, _resolvedProps, _resolvedSockets);
            AddFloorSlabVisuals(origin, yawRad, rects, centerXZ, bp.BuildingId, ref slabCursor);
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
                _roomRectBuffer["l0_shop_floor"] = new[] { new InteriorRectXZ(0.2f, 0.2f, w - 0.4f, d * 0.68f) };
                _roomRectBuffer["l0_back_office"] = new[] { new InteriorRectXZ(0.2f, d * 0.70f, hw - 0.3f, d * 0.28f) };
                _roomRectBuffer["l0_storage"] = new[] { new InteriorRectXZ(hw + 0.1f, d * 0.70f, hw - 0.3f, d * 0.28f) };
                return;
            }
            if (blueprintId == "clinic")
            {
                _roomRectBuffer["l0_waiting"] = new[] { new InteriorRectXZ(0.2f, 0.2f, hw - 0.3f, hd - 0.3f) };
                _roomRectBuffer["l0_exam_1"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.2f, hw - 0.3f, hd - 0.3f) };
                _roomRectBuffer["l0_consult"] = new[] { new InteriorRectXZ(0.2f, hd + 0.1f, hw - 0.3f, hd - 0.3f) };
                _roomRectBuffer["l0_ward"] = new[] { new InteriorRectXZ(hw + 0.1f, hd + 0.1f, hw - 0.3f, hd - 0.3f) };
                return;
            }
            _roomRectBuffer["l0_living"] = new[] { new InteriorRectXZ(0.2f, 0.2f, hw - 0.3f, hd - 0.3f) };
            _roomRectBuffer["l0_kitchen"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.2f, hw - 0.3f, hd - 0.3f) };
            _roomRectBuffer["l0_dining"] = new[] { new InteriorRectXZ(0.2f, hd + 0.1f, hw - 0.3f, hd - 0.3f) };
            _roomRectBuffer["l1_bedroom_master"] = new[] { new InteriorRectXZ(0.2f, 0.2f, hw - 0.3f, hd - 0.3f) };
            _roomRectBuffer["l1_bedroom_guest"] = new[] { new InteriorRectXZ(hw + 0.1f, 0.2f, hw - 0.3f, hd - 0.3f) };
            _roomRectBuffer["l1_bathroom"] = new[] { new InteriorRectXZ(0.2f, hd + 0.1f, hw * 0.65f, hd * 0.7f) };
        }

        private void AddFloorSlabVisuals(
            Vector3 origin, float yawRad, IReadOnlyDictionary<string, InteriorRectXZ[]> rects,
            Vector2 centerXZ, string archetype, ref int slabCursor)
        {
            var bRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var floorCol = archetype == "clinic"
                ? new Color(0.84f, 0.88f, 0.90f)
                : (archetype == "corner-shop" ? new Color(0.76f, 0.74f, 0.70f) : new Color(0.66f, 0.54f, 0.40f));

            foreach (var kv in rects)
            {
                if (slabCursor >= MaxRenderedRoomSlabs || kv.Value.Length == 0) break;
                var r = kv.Value[0];
                var floorIdx = kv.Key.StartsWith("l1", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
                var localCenter = new Vector3(r.CenterX - centerXZ.X, floorIdx * 3.0f + 0.06f, -(r.CenterZ - centerXZ.Y));
                _slabMesh.SetInstanceTransform(slabCursor, new Transform3D(bRot * Basis.FromScale(new Vector3(r.Width, 0.10f, r.Depth)), origin + bRot * localCenter));
                _slabMesh.SetInstanceColor(slabCursor, floorCol);
                slabCursor++;
            }
        }

        private void UploadBatchedPropsAndSockets()
        {
            var propCount = Math.Min(_resolvedProps.Count, MaxRenderedProps);
            _propMesh.VisibleInstanceCount = propCount;
            for (var i = 0; i < propCount; i++) WritePropInstance(i, _resolvedProps[i]);

            var sockCount = Math.Min(_resolvedSockets.Count, MaxRenderedSockets);
            _socketRingMesh.VisibleInstanceCount = sockCount;
            for (var i = 0; i < sockCount; i++)
            {
                var s = _resolvedSockets[i];
                _socketRingMesh.SetInstanceTransform(i, new Transform3D(Basis.Identity, s.WorldPosition + new Vector3(0f, 0.03f, 0f)));
                var col = _loader.InteractionKinds.TryGetValue(s.RawKind, out var kdef) ? kdef.AccentColor : new Color(0.35f, 0.80f, 0.95f);
                _socketRingMesh.SetInstanceColor(i, col);
            }
        }

        private void UploadExtraPropsToTail(List<GodotResolvedInteriorProp> extra)
        {
            var write = Math.Min(_resolvedProps.Count, MaxRenderedProps);
            for (var i = 0; i < extra.Count && write < MaxRenderedProps; i++, write++) WritePropInstance(write, extra[i]);
            _propMesh.VisibleInstanceCount = write;
        }

        private void WritePropInstance(int index, GodotResolvedInteriorProp p)
        {
            var centerPos = p.WorldPosition + new Vector3(0f, p.EffectiveSize.Y * 0.5f, 0f);
            _propMesh.SetInstanceTransform(index, new Transform3D(p.WorldBasis * Basis.FromScale(p.EffectiveSize), centerPos));
            _propMesh.SetInstanceColor(index, PickPropCategoryColor(p.PropKey, p.Role));
        }

        private void SyncOccupants(GameSimFrame frame, int activeBuildingIdx)
        {
            var count = PopulatePeekResidents(frame);
            if (count == 0 && activeBuildingIdx >= 0) count = PopulateSocketFallbackOccupants();
            _occupantMesh.VisibleInstanceCount = count;
        }

        private int PopulatePeekResidents(GameSimFrame frame)
        {
            if (frame?.PeekBuildings == null) return 0;
            var count = 0;
            for (var bi = 0; bi < frame.PeekBuildings.Count && count < MaxRenderedOccupants; bi++)
            {
                var b = frame.PeekBuildings[bi];
                if (b.Residents == null) continue;
                var bRot = Basis.FromEuler(new Vector3(0f, -b.Yaw, 0f));
                var origin = new Vector3(b.X, b.Y, b.Z);
                for (var ri = 0; ri < b.Residents.Count && count < MaxRenderedOccupants; ri++)
                {
                    var r = b.Residents[ri];
                    var yOff = _occupantIsRealGlb ? 0.04f : 0.74f;
                    var wPos = origin + bRot * new Vector3(r.LocalX, r.LocalY + yOff, r.LocalZ);
                    _occupantMesh.SetInstanceTransform(count, new Transform3D(bRot * Basis.FromEuler(new Vector3(0f, -r.LocalYaw, 0f)), wPos));
                    _occupantMesh.SetInstanceColor(count, r.Sex == "female" ? new Color(0.84f, 0.52f, 0.62f) : new Color(0.36f, 0.62f, 0.86f));
                    count++;
                }
            }
            return count;
        }

        private int PopulateSocketFallbackOccupants()
        {
            var count = 0;
            for (var i = 0; i < _resolvedSockets.Count && count < MaxRenderedOccupants; i++)
            {
                var s = _resolvedSockets[i];
                var seated = s.SocketType is GodotInteriorSocketType.Sit_Eat or GodotInteriorSocketType.Sit_WatchTV
                    or GodotInteriorSocketType.Sit_DeskWork or GodotInteriorSocketType.Waiting_Seated;
                var supine = s.SocketType == GodotInteriorSocketType.Sleep_Supine;
                var yOff = _occupantIsRealGlb
                    ? (supine ? 0.16f : 0.04f)
                    : (supine ? 0.28f : (seated ? 0.56f : 0.76f));
                var basis = supine ? Basis.FromEuler(new Vector3(Mathf.Pi * 0.5f, 0f, 0f)) : Basis.Identity;
                _occupantMesh.SetInstanceTransform(count, new Transform3D(basis, s.WorldPosition + new Vector3(0f, yOff, 0f)));
                _occupantMesh.SetInstanceColor(count, s.Sex == "female" ? new Color(0.84f, 0.54f, 0.64f) : new Color(0.34f, 0.64f, 0.88f));
                count++;
            }
            return count;
        }

        private void ClearCutawayIfActive()
        {
            if (ActiveCutawayBuildingIndex < 0) return;
            _world.SetBuildingRoofCutaway(ActiveCutawayBuildingIndex, -1);
            RestoreBaselineShellIfHidden();
            ActiveCutawayBuildingIndex = -1;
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

        private int FindClosestBuildingIndex(Vector2 focusXZ)
        {
            var bestIdx = -1;
            const float focusRadiusSq = 22f * 22f;
            var bestDistSq = focusRadiusSq;
            var buildings = _scene.Buildings;
            for (var i = 0; i < buildings.Count; i++)
            {
                var dx = buildings[i].X - focusXZ.X;
                var dz = buildings[i].Z - focusXZ.Y;
                var dSq = dx * dx + dz * dz;
                if (dSq < bestDistSq) { bestDistSq = dSq; bestIdx = i; }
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
            _world != null && _scene != null
                ? _world.ComputeCityFocus(_scene)
                : Vector2.Zero;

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
