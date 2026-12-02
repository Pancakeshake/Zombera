// GodotInteriorDresser.cs — Track D Walkable Interiors & Typed NPC Sockets renderer for Godot 4.7.2.
// Validates canonical v22 bindings (171 props, 11 typed NPC sockets) at startup, triggers roof/shell
// cutaway strictly when camera focuses inside a building's footprint (< 55 m), and renders ONLY the
// active building's grounded Floor-0 architectural slab (0.32 m graded / 0.36 m max skirt, <= 0.45 m
// corner lift cap), cut-down walls, doorway, furniture props, NPC sockets, and grounded occupants.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser : IGodotInteriorSystem
    {
        private const float CutawayTriggerDistanceM = 55f, CutawayMinPitchDeg = 35f, FloorTopY = 0.14f;
        private const float GradedSlabHeight = 0.32f, MaxSlopeSkirtHeight = 0.36f, MaxCornerLiftM = 0.45f, WallCutHeight = 1.30f;
        private const int MaxRenderedProps = 1536, MaxRenderedRoomSlabs = 256, MaxRenderedSockets = 32, MaxRenderedOccupants = 16;
        private static readonly Aabb WorldBoundsAabb = new(new Vector3(-20000f, -500f, -20000f), new Vector3(40000f, 3000f, 40000f));

        private static readonly string[] CanonicalArchetypes = { "corner-shop", "house-two-storey", "clinic" };

        private readonly List<GodotResolvedInteriorProp> _catalogProps = new(256);
        private readonly List<GodotResolvedNpcSocket> _catalogSockets = new(32);
        private readonly List<GodotResolvedInteriorProp> _activeProps = new(96);
        private readonly List<GodotResolvedNpcSocket> _activeSockets = new(16);
        private sealed class BuildingCutCache
        {
            public float RelY, W, D, StoreyH, MinX, MaxX, MinZ, MaxZ;
            public bool HasBounds, HasDoors;
            public Vector3 GroundOrigin, FloorOrigin; public Vector2 CenterXZ;
            public Transform3D LoweredXform; public ArrayMesh LoweredMesh;
            public List<(Vector2 A, Vector2 B, Vector2 C)> FloorTris;
            public List<DetectedDoor> Doors;
            public List<GodotResolvedInteriorProp> Props; public List<GodotResolvedNpcSocket> Sockets;
        }
        // Per-building cutaway cache (max 8): preserves floor/door mesh scans, props, and lowered ArrayMesh across toggles.
        private readonly Dictionary<int, BuildingCutCache> _cutCache = new(8);
        private readonly Dictionary<string, InteriorRectXZ[]> _roomRectBuffer = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<InteriorRectXZ> _partRoomBuf = new(12);
        private readonly List<BuildingWallSegmentBuilder.LocalWallLine> _partLineBuf = new(16);
        private readonly Vector2[] _placedPropLocalXZ = new Vector2[MaxRenderedProps];
        private readonly GodotIndoorNpcController _indoorNpcs = new();
        private ZomberaMain _host; private LoadedWorldSimScene _scene; private ZomberaAssetPaths _paths;
        private IGodotWorldBuilder _world; private GodotInteriorBindingsLoader _loader; private IndoorLayoutLibrary _layouts;
        private Node3D _interiorsRoot; private MultiMesh _propMesh, _slabMesh, _socketRingMesh, _occupantMesh; private MultiMeshInstance3D _propMeshNode;
        private bool _forceCutaway, _cutawaySuppressed, _externalCutawayActive, _pendingExternalRetry, _hasKitBounds;
        private int _forcedMaxFloor, _hiddenBaselineIdx = -1, _lastSentCutIdx = -1, _lastSentCutFloor = int.MaxValue, _pinnedExternalBuildingIdx = -1, _restoreHoldBuildingIdx = -1;
        private ulong _lastExternalCutId;
        private float _activeFloorDeckRelY = FloorTopY, _kitMinX, _kitMaxX, _kitMinZ, _kitMaxZ, _restoreHoldSec;
        private Transform3D _savedWallXform, _savedRoofXform;

        public int ResolvedPropCount { get; private set; }
        public int ActiveSocketCount { get; private set; }
        public int ActiveCutawayBuildingIndex { get; private set; } = -1;
        public int ActiveIndoorNpcCount => _indoorNpcs.ActiveIndoorNpcCount;
        public bool ShowCutawayOccupants { get; set; }
        public IReadOnlyList<GodotResolvedInteriorProp> ActiveProps => _activeProps;

        public void Initialize(Node3D parent, LoadedWorldSimScene scene, ZomberaAssetPaths paths, IGodotWorldBuilder world)
        {
            _host = parent as ZomberaMain; _scene = scene; _paths = paths; _world = world; _layouts = IndoorLayoutLibrary.Shared;
            _loader = GodotInteriorBindingsLoader.LoadFromFile(paths?.InteriorBindingsPath);
            _interiorsRoot = new Node3D { Name = "ZomberaWalkableInteriors", Visible = false };
            _interiorsRoot.TreeExiting += Dispose; parent.AddChild(_interiorsRoot);
            BuildBatchedPools(); _indoorNpcs.Initialize(_interiorsRoot, _paths, _host); ValidateCanonicalCatalog();
        }

        public void SetCutawayOverride(bool enabled, int maxVisibleFloor = 0)
        { if (enabled) { _cutawaySuppressed = false; _restoreHoldSec = 0f; _restoreHoldBuildingIdx = -1; } _forceCutaway = enabled; _forcedMaxFloor = Math.Max(0, maxVisibleFloor); }

        public void SetCutawaySuppressed(bool suppressed)
        {
            _cutawaySuppressed = suppressed; if (!suppressed) return;
            _pinnedExternalBuildingIdx = -1; _pendingExternalRetry = false; _forceCutaway = false;
            if (_interiorsRoot != null) _interiorsRoot.Visible = false; ClearCutawayIfActive();
        }

        public void ReleaseCutawayForDestruction(int buildingIdx)
        {
            _cutCache.Remove(buildingIdx);
            if (_pinnedExternalBuildingIdx == buildingIdx) { _pinnedExternalBuildingIdx = -1; _pendingExternalRetry = false; }
            if (ActiveCutawayBuildingIndex != buildingIdx) return;
            if (_interiorsRoot != null) _interiorsRoot.Visible = false; ClearCutawayIfActive();
        }

        public void SyncExternalCutawayNow(int buildingIdx, int floor)
        {
            var isRestore = buildingIdx < 0 || floor < 0 || floor >= 90 || floor == int.MaxValue;
            if (isRestore)
            {
                var holdIdx = buildingIdx >= 0 ? buildingIdx : (_pinnedExternalBuildingIdx >= 0 ? _pinnedExternalBuildingIdx : ActiveCutawayBuildingIndex);
                _restoreHoldBuildingIdx = holdIdx; _restoreHoldSec = 1.5f;
                if (holdIdx >= 0) _world?.SetBuildingRoofCutaway(holdIdx, int.MaxValue);
                if ((buildingIdx >= 0 && _pinnedExternalBuildingIdx >= 0 && _pinnedExternalBuildingIdx != buildingIdx)
                    || (ActiveCutawayBuildingIndex < 0 && _pinnedExternalBuildingIdx < 0 && !_forceCutaway)) return;
                _pinnedExternalBuildingIdx = -1; _pendingExternalRetry = false; _forceCutaway = false;
                if (_interiorsRoot != null) _interiorsRoot.Visible = false; _externalCutawayActive = true; ClearCutawayIfActive(); return;
            }
            if (_scene?.Buildings == null || buildingIdx >= _scene.Buildings.Count) return;
            var reqFloor = Math.Max(0, floor); var cut = FindCutawayMeshNodeForBuilding(buildingIdx);
            _pinnedExternalBuildingIdx = buildingIdx; _cutawaySuppressed = false; _restoreHoldSec = 0f; _restoreHoldBuildingIdx = -1;
            if (ActiveCutawayBuildingIndex == buildingIdx && _forcedMaxFloor == reqFloor && _realPropsMatched + _fallbackBoxProps > 0)
            {
                if (cut != null && _cutCache.TryGetValue(buildingIdx, out var cc) && cc.LoweredMesh != null && GodotObject.IsInstanceValid(cc.LoweredMesh) && !ReferenceEquals(cut.Mesh, cc.LoweredMesh))
                    cut.Mesh = cc.LoweredMesh;
                _externalCutawayActive = true; if (cut != null) _lastExternalCutId = cut.GetInstanceId(); if (_interiorsRoot != null) _interiorsRoot.Visible = true; return;
            }
            _forcedMaxFloor = reqFloor; ApplyPinnedExternalCutaway(buildingIdx, cut);
        }

        private void ApplyPinnedExternalCutaway(int buildingIdx, MeshInstance3D cut)
        {
            if (ActiveCutawayBuildingIndex >= 0) { _externalCutawayActive = true; ClearCutawayIfActive(); }
            ActiveCutawayBuildingIndex = buildingIdx; _externalCutawayActive = true;
            _lastExternalCutId = cut != null ? cut.GetInstanceId() : 0UL;
            if (_interiorsRoot != null) _interiorsRoot.Visible = true;
            HideBaselineShellForCutaway(buildingIdx);
            RenderActiveBuildingCutaway(buildingIdx, cut);
            _pendingExternalRetry = (cut == null && _world != null && _world.LoadedKitCount > 0) || (_realPropsMatched + _fallbackBoxProps == 0);
        }

        private bool UpdatePinnedExternalCutaway()
        {
            if (_pinnedExternalBuildingIdx < 0) return false;
            if (_scene?.Buildings == null || _pinnedExternalBuildingIdx >= _scene.Buildings.Count) { _pinnedExternalBuildingIdx = -1; return false; }
            var extCut = FindCutawayMeshNodeForBuilding(_pinnedExternalBuildingIdx);
            if (extCut == null && _world.LoadedKitCount > 0)
            { _world.SetBuildingRoofCutaway(_pinnedExternalBuildingIdx, _forcedMaxFloor); extCut = FindCutawayMeshNodeForBuilding(_pinnedExternalBuildingIdx); }
            var extCutId = extCut != null ? extCut.GetInstanceId() : 0UL;
            var needsRender = ActiveCutawayBuildingIndex != _pinnedExternalBuildingIdx || _pendingExternalRetry
                || (extCutId != 0UL && extCutId != _lastExternalCutId) || (_realPropsMatched + _fallbackBoxProps == 0);
            if (needsRender) ApplyPinnedExternalCutaway(_pinnedExternalBuildingIdx, extCut);
            else if (_interiorsRoot != null) _interiorsRoot.Visible = true;
            return true;
        }

        public void Update(Vector2 focusXZ, float cameraDist, GameSimFrame frame, float dt)
        {
            if (_scene?.Buildings == null || _scene.Buildings.Count == 0 || _world == null) return;
            if (_restoreHoldSec > 0f) _restoreHoldSec = MathF.Max(0f, _restoreHoldSec - Math.Clamp(dt, 0f, 0.1f));
            StepIdleCutawayWarmup();
            if (UpdatePinnedExternalCutaway()) return;
            var enterable = _host?.EnterableBuildings;
            var closestIdx = _forceCutaway
                ? FindBuildingContainingFocus(focusXZ)
                : (enterable != null ? enterable.PrimaryCutawayBuildingIndex : FindBuildingStrictlyContainingXZ(frame?.Player != null ? new Vector2(frame.Player.X, frame.Player.Z) : focusXZ));
            if (_restoreHoldSec > 0f && !_forceCutaway && closestIdx >= 0 && (_restoreHoldBuildingIdx < 0 || closestIdx == _restoreHoldBuildingIdx)) closestIdx = -1;
            if (!_forceCutaway && closestIdx >= 0 && closestIdx < _scene.Buildings.Count)
            {
                var cb = _scene.Buildings[closestIdx];
                if ((cb.X - focusXZ.X) * (cb.X - focusXZ.X) + (cb.Z - focusXZ.Y) * (cb.Z - focusXZ.Y) > 65f * 65f) closestIdx = -1;
            }
            var isExternal = false; MeshInstance3D extCut = null;
            if (closestIdx < 0 && !_forceCutaway && !_cutawaySuppressed && _restoreHoldSec <= 0f && (ActiveCutawayBuildingIndex < 0 || _externalCutawayActive)
                && TryFindExternalCutawayBuilding(out var extIdx, out extCut))
            { closestIdx = extIdx; isExternal = true; }

            var damaged = closestIdx >= 0 && _host?.DestructibleBuildings?.IsBuildingDamaged(closestIdx) == true;
            var pitchOk = _host?.CameraController == null || _host.CameraController.PitchDeg >= CutawayMinPitchDeg;
            var enterableActive = !_forceCutaway && enterable != null && closestIdx >= 0;
            var wantCutaway = !damaged && closestIdx >= 0 && (_forceCutaway || isExternal || (!_cutawaySuppressed && (enterableActive || (pitchOk && cameraDist < CutawayTriggerDistanceM))));
            if (!wantCutaway) { if (_interiorsRoot != null) _interiorsRoot.Visible = false; ClearCutawayIfActive(); return; }

            if (_interiorsRoot != null) _interiorsRoot.Visible = true;
            var extCutId = isExternal && extCut != null ? extCut.GetInstanceId() : 0UL;
            if (closestIdx != ActiveCutawayBuildingIndex || (isExternal && extCutId != _lastExternalCutId))
            {
                ClearCutawayIfActive(); ActiveCutawayBuildingIndex = closestIdx; _externalCutawayActive = isExternal; _lastExternalCutId = extCutId;
                if (!isExternal) { SendWorldRoofCutaway(closestIdx, _forcedMaxFloor); HideBaselineShellForCutaway(closestIdx); }
                RenderActiveBuildingCutaway(closestIdx, extCut);
            }
            else
            {
                if (_forceCutaway) SendWorldRoofCutaway(closestIdx, _forcedMaxFloor);
                _indoorNpcs.RefreshScheduleIfChanged(_activeSockets, ActiveCutawayBuildingIndex, ResolveActiveBuildingUse(), GodotIndoorNpcController.ResolveSimHours(_host), GodotIndoorNpcController.ResolveOutbreakLevel(_host), _forcedMaxFloor);
            }
        }

        private void SendWorldRoofCutaway(int idx, int maxFloor)
        {
            if (_world == null || (idx == _lastSentCutIdx && maxFloor == _lastSentCutFloor)) return;
            _lastSentCutIdx = idx; _lastSentCutFloor = maxFloor;
            _world.SetBuildingRoofCutaway(idx, maxFloor);
        }

        private void BuildBatchedPools()
        {
            _propMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorFurnitureProps", MaxRenderedProps, new BoxMesh { Size = Vector3.One }, 0.62f, 0.08f, false, false);
            _propMeshNode = _interiorsRoot.GetNodeOrNull<MultiMeshInstance3D>("InteriorFurnitureProps");
            _slabMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorRoomFloorsAndWalls", MaxRenderedRoomSlabs, new BoxMesh { Size = Vector3.One }, 0.90f, 0.0f, false, false);
            _socketRingMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorNpcSockets", MaxRenderedSockets, new CylinderMesh { TopRadius = 0.34f, BottomRadius = 0.34f, Height = 0.04f }, 0.85f, 0.0f, false, false);
            _occupantMesh = CreateMultiMeshPool(_interiorsRoot, "InteriorNpcOccupants", MaxRenderedOccupants, new CapsuleMesh { Radius = 0.24f, Height = 1.48f }, 0.82f, 0.0f, false, false);
            BuildCutawayLightingNodes(); InitializeRealPropLibrary();
        }

        private void ValidateCanonicalCatalog()
        {
            _catalogProps.Clear(); _catalogSockets.Clear();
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
                var mw = meta != null ? Math.Clamp(meta.Width, 4.5f, 24f) : 11f;
                var md = meta != null ? Math.Clamp(meta.Depth, 4.5f, 24f) : 10f;
                var rects = BuildRoomRectsForBuilding(meta, bp.BuildingId, mw, md, out var centerXZ, out var storeyH);
                _loader.ResolveBuilding(bp, bIdx, origin, meta?.YawRad ?? 0f, storeyH, rects, centerXZ, _catalogProps, _catalogSockets);
            }

            ResolvedPropCount = _catalogProps.Count;
            ActiveSocketCount = _catalogSockets.Count;
            if (sampleIdx >= 0 && _scene?.Buildings != null)
            {
                var b0 = _scene.Buildings[sampleIdx];
                GD.Print($"[Interiors] Props={ResolvedPropCount} Sockets={ActiveSocketCount} CityFocus=({focus.X:F1},{focus.Y:F1}) SampleBuildingXZ=({b0.X:F1},{b0.Z:F1})");
            }
            LogCatalogRealPropStatus();
            RunCutawayFurnishingSelfTest();
            var npcTest = GodotIndoorNpcController.RunSelfTest();
            GD.Print($"[IndoorNpcs] ScheduleCheck={(npcTest.Pass ? "PASS" : "FAIL")} DayHouse={npcTest.DayHouseCount} NightHouse={npcTest.NightHouseCount} DayShop={npcTest.DayShopCount} NightShop={npcTest.NightShopCount} OutbreakCrouchOk={npcTest.OutbreakCrouchOk} OwnedHomeEmptyOk={npcTest.OwnedHomeEmptyOk}");
        }

        private BuildingCutCache GetOrCreateCutCache(int idx)
        {
            if (_cutCache.TryGetValue(idx, out var c)) return c;
            if (_cutCache.Count >= 8) _cutCache.Clear();
            return _cutCache[idx] = new BuildingCutCache();
        }

        private static bool CutawayPropsMatch(BuildingCutCache c, float w, float d, Vector3 floorOrigin, float storeyH, Vector2 centerXZ) =>
            c?.Props != null && c.W == w && c.D == d && c.FloorOrigin == floorOrigin && c.StoreyH == storeyH && c.CenterXZ == centerXZ;

        private void RenderActiveBuildingCutaway(int buildingIdx, MeshInstance3D knownCutNode = null)
        {
            _activeProps.Clear(); _activeSockets.Clear();
            if (_loader == null || _scene?.Buildings == null || buildingIdx < 0 || buildingIdx >= _scene.Buildings.Count) return;

            var b = _scene.Buildings[buildingIdx];
            if (!_loader.TryResolveBlueprint(b.Use ?? b.Kind.ToString(), out var bp)) return;

            ResolveCutawayBuildingFrame(buildingIdx, b, knownCutNode, out var groundOrigin, out var yaw, out var w, out var d, out var cut);
            _activeFloorDeckRelY = ResolveActiveFloorDeckRelY(buildingIdx, groundOrigin, yaw, cut);
            if (_hasKitBounds) { w = Math.Clamp(_kitMaxX - _kitMinX, 4.5f, 24f); d = Math.Clamp(_kitMaxZ - _kitMinZ, 4.5f, 24f); }
            var floorOrigin = groundOrigin + new Vector3(0f, MathF.Max(FloorTopY, _activeFloorDeckRelY - 0.12f), 0f);
            var rects = BuildRoomRectsForBuilding(b, bp.BuildingId, w, d, out var centerXZ, out var storeyH);
            var cache = GetOrCreateCutCache(buildingIdx);
            if (CutawayPropsMatch(cache, w, d, floorOrigin, storeyH, centerXZ))
            { _activeProps.AddRange(cache.Props); _activeSockets.AddRange(cache.Sockets); }
            else
            {
                _loader.ResolveBuilding(bp, buildingIdx, floorOrigin, yaw, storeyH, rects, centerXZ, _activeProps, _activeSockets);
                cache.W = w; cache.D = d; cache.FloorOrigin = floorOrigin; cache.StoreyH = storeyH; cache.CenterXZ = centerXZ;
                cache.Props = new List<GodotResolvedInteriorProp>(_activeProps);
                cache.Sockets = new List<GodotResolvedNpcSocket>(_activeSockets);
            }

            _activeBuildingIsResidential = IsResidentialBuilding(bp.BuildingId, b.Use ?? b.Kind.ToString());
            BuildCutawayArchitecture(groundOrigin, yaw, w, d, rects, centerXZ, bp.BuildingId);
            UploadActivePropsSocketsAndOccupants(groundOrigin, yaw, w, d, rects, centerXZ, bp.BuildingId, cut);
            if (cut != null && !cache.HasDoors && _cachedDoorScanCutId == cut.GetInstanceId())
            { cache.Doors = new List<DetectedDoor>(_cachedKitDoors); cache.HasDoors = true; }
            ApplyOrCacheLoweredResidentialMesh(cache, cut, groundOrigin);
            SyncCutawayLighting(groundOrigin, yaw, w, d);
        }

        private void ApplyOrCacheLoweredResidentialMesh(BuildingCutCache cache, MeshInstance3D cut, Vector3 groundOrigin)
        {
            if (!_activeBuildingIsResidential || _forcedMaxFloor > 0 || cut == null || cut.IsQueuedForDeletion()) return;
            var xf = cut.GlobalTransform;
            if (cache.LoweredMesh != null && GodotObject.IsInstanceValid(cache.LoweredMesh)
                && cache.LoweredXform.Origin.DistanceSquaredTo(xf.Origin) <= 0.01f && cache.LoweredXform.Basis.IsEqualApprox(xf.Basis))
            { if (!ReferenceEquals(cut.Mesh, cache.LoweredMesh)) cut.Mesh = cache.LoweredMesh; return; }
            LowerResidentialCutawayWalls(cut, groundOrigin, _activeFloorDeckRelY);
            if (cut.Mesh is ArrayMesh am) { cache.LoweredMesh = am; cache.LoweredXform = xf; }
        }

        private float ResolveActiveFloorDeckRelY(int buildingIdx, Vector3 groundOrigin, float yawRad, MeshInstance3D knownCut = null)
        {
            if (_world == null || _world.LoadedKitCount <= 0) { _hasKitBounds = false; _kitFloorTris.Clear(); _cachedFloorScanCutId = 0UL; return FloorTopY; }
            var cut = knownCut ?? FindCutawayMeshNode(_interiorsRoot?.GetParent());
            if (cut == null || cut.Mesh == null || cut.IsQueuedForDeletion()) { _hasKitBounds = false; _kitFloorTris.Clear(); _cachedFloorScanCutId = 0UL; return FloorTopY + 0.135f; }
            var cutId = cut.GetInstanceId();
            if (_cutCache.TryGetValue(buildingIdx, out var c) && c.FloorTris != null && c.FloorTris.Count > 0
                && c.GroundOrigin.DistanceSquaredTo(groundOrigin) <= 0.04f)
            {
                _hasKitBounds = c.HasBounds; _kitMinX = c.MinX; _kitMaxX = c.MaxX; _kitMinZ = c.MinZ; _kitMaxZ = c.MaxZ;
                _kitFloorTris.Clear(); _kitFloorTris.AddRange(c.FloorTris);
                _cachedFloorScanCutId = cutId; _cachedFloorScanRelY = c.RelY;
                if (c.HasDoors && c.Doors != null) { _cachedKitDoors.Clear(); _cachedKitDoors.AddRange(c.Doors); _cachedDoorScanCutId = cutId; }
                return c.RelY;
            }
            if (cutId != _cachedFloorScanCutId) { _hasKitBounds = false; _kitFloorTris.Clear(); }
            var relY = ScanKitCutawayFloorGeometry(cut, groundOrigin, yawRad);
            var dst = GetOrCreateCutCache(buildingIdx);
            dst.RelY = relY; dst.GroundOrigin = groundOrigin; dst.HasBounds = _hasKitBounds;
            dst.MinX = _kitMinX; dst.MaxX = _kitMaxX; dst.MinZ = _kitMinZ; dst.MaxZ = _kitMaxZ;
            dst.FloorTris = _kitFloorTris.Count > 0 ? new List<(Vector2 A, Vector2 B, Vector2 C)>(_kitFloorTris) : null;
            return relY;
        }

        private static void ExpandLocalXZ(Vector3 p, ref float minX, ref float maxX, ref float minZ, ref float maxZ)
        { if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X; if (p.Z < minZ) minZ = p.Z; if (p.Z > maxZ) maxZ = p.Z; }

        private static MeshInstance3D FindCutawayMeshNode(Node node)
        {
            if (node == null) return null;
            var kitRoot = node.GetNodeOrNull<Node>("KitBuildings");
            if (kitRoot != null)
            {
                for (var i = kitRoot.GetChildCount() - 1; i >= 0; i--)
                    if (kitRoot.GetChild(i) is MeshInstance3D km && IsLiveCutawayMesh(km)) return km;
                return null;
            }
            return FindCutawayMeshNodeShallow(node, 2);
        }

        private static MeshInstance3D FindCutawayMeshNodeShallow(Node node, int depth)
        {
            if (node is MeshInstance3D mi && IsLiveCutawayMesh(mi)) return mi;
            if (depth <= 0) return null;
            for (var i = node.GetChildCount() - 1; i >= 0; i--)
                if (FindCutawayMeshNodeShallow(node.GetChild(i), depth - 1) is { } f) return f;
            return null;
        }

        private MeshInstance3D FindCutawayMeshNodeForBuilding(int buildingIdx)
        {
            if (_world == null || _world.LoadedKitCount <= 0 || _scene?.Buildings == null || buildingIdx < 0 || buildingIdx >= _scene.Buildings.Count) return null;
            var cut = FindCutawayMeshNode(_interiorsRoot?.GetParent()); if (cut == null) return null;
            var b = _scene.Buildings[buildingIdx]; var cp = cut.GlobalPosition;
            return (cp.X - b.X) * (cp.X - b.X) + (cp.Z - b.Z) * (cp.Z - b.Z) <= 144f ? cut : null;
        }

        private static bool IsLiveCutawayMesh(MeshInstance3D mi) =>
            mi != null && mi.Visible && mi.Mesh != null && !mi.IsQueuedForDeletion()
            && mi.Name.ToString().StartsWith("Cutaway", StringComparison.OrdinalIgnoreCase);

        private float SampleFootprintMaxTerrain(float cx, float cz, float hw, float hd)
        {
            var centerY = SampleTerrain(cx, cz);
            if (_world != null && _world.LoadedKitCount > 0) return centerY;
            var maxY = MathF.Max(MathF.Max(centerY, SampleTerrain(cx - hw, cz - hd)), SampleTerrain(cx + hw, cz - hd));
            maxY = MathF.Max(maxY, MathF.Max(SampleTerrain(cx - hw, cz + hd), SampleTerrain(cx + hw, cz + hd)));
            return MathF.Min(maxY, centerY + MaxCornerLiftM);
        }

        private void BuildCutawayArchitecture(
            Vector3 groundOrigin, float yawRad, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype)
        {
            var bRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f)); var cursor = 0;
            if (_world != null && _world.LoadedKitCount > 0)
            { EmitFunctionalRoomFloors(ref cursor, bRot, groundOrigin, w, d, rects, centerXZ, archetype); _slabMesh.VisibleInstanceCount = Math.Min(cursor, MaxRenderedRoomSlabs); return; }

            var slabCol = archetype == "clinic" ? new Color(0.54f, 0.53f, 0.50f) : new Color(0.48f, 0.44f, 0.39f);
            EmitSlab(ref cursor, bRot, groundOrigin, new Vector3(0f, FloorTopY - MaxSlopeSkirtHeight * 0.5f, 0f), new Vector3(MathF.Max(1f, w - 0.24f), MaxSlopeSkirtHeight, MathF.Max(1f, d - 0.24f)), slabCol);
            EmitFunctionalRoomFloors(ref cursor, bRot, groundOrigin, w, d, rects, centerXZ, archetype);

            var wallCol = archetype == "clinic" ? new Color(0.74f, 0.76f, 0.75f) : (archetype == "corner-shop" ? new Color(0.71f, 0.65f, 0.58f) : new Color(0.73f, 0.69f, 0.63f));
            var trimCol = new Color(0.30f, 0.31f, 0.34f); var hw = w * 0.5f; var hd = d * 0.5f; const float wt = 0.24f;
            float extH = _activeBuildingIsResidential ? ResidentialCutawayWallMaxM : WallCutHeight, intH = _activeBuildingIsResidential ? ResidentialCutawayDoorHeightM : 1.12f;
            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, -hw + wt * 0.5f, -hd, -hw + wt * 0.5f, hd, wt, extH, wallCol, trimCol, 0f);
            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, hw - wt * 0.5f, -hd, hw - wt * 0.5f, hd, wt, extH, wallCol, trimCol, 0f);
            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, -hw, -hd + wt * 0.5f, hw, -hd + wt * 0.5f, wt, extH, wallCol, trimCol, BuildingWallSegmentBuilder.ExteriorDoorwayWidthM);
            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, -hw, hd - wt * 0.5f, hw, hd - wt * 0.5f, wt, extH, wallCol, trimCol, d >= 7.5f ? BuildingWallSegmentBuilder.ExteriorDoorwayWidthM : 0f);

            _partRoomBuf.Clear();
            foreach (var kv in rects) if (!IsUpperFloorRoom(kv.Key) && kv.Value.Length > 0) _partRoomBuf.Add(kv.Value[0]);
            BuildingWallSegmentBuilder.ExtractSharedInteriorPartitions(_partRoomBuf, centerXZ, w, d, _partLineBuf);
            var intDoorW = GodotResidentialLayoutScaler.ResolveInteriorDoorwayWidth(_activeBuildingIsResidential);
            for (var i = 0; i < _partLineBuf.Count; i++) EmitWallRunWithCap(ref cursor, bRot, groundOrigin, _partLineBuf[i].Ax, _partLineBuf[i].Az, _partLineBuf[i].Bx, _partLineBuf[i].Bz, 0.16f, intH, wallCol.Darkened(0.06f), trimCol, intDoorW);
            _slabMesh.VisibleInstanceCount = Math.Min(cursor, MaxRenderedRoomSlabs);
        }

        private void EmitWallRunWithCap(
            ref int cursor, Basis bRot, Vector3 origin, float ax, float az, float bx, float bz,
            float thick, float height, Color wallCol, Color trimCol, float doorWidthM)
        {
            float dx = bx - ax, dz = bz - az, len = MathF.Sqrt(dx * dx + dz * dz);
            if (len < 0.22f) return;
            var alongX = MathF.Abs(dx) >= MathF.Abs(dz);
            var effDoor = doorWidthM > 0.1f ? MathF.Min(doorWidthM, MathF.Max(0.85f, len - 0.50f)) : 0f;
            if (effDoor > 0.1f && len > effDoor + 0.44f)
            {
                float t0 = (len - effDoor) * 0.5f / len, t1 = 1f - t0;
                EmitWallRunWithCap(ref cursor, bRot, origin, ax, az, ax + dx * t0, az + dz * t0, thick, height, wallCol, trimCol, 0f);
                EmitWallRunWithCap(ref cursor, bRot, origin, ax + dx * t1, az + dz * t1, bx, bz, thick, height, wallCol, trimCol, 0f);
                return;
            }
            if (effDoor > 0.1f) return;
            float mx = 0.5f * (ax + bx), mz = 0.5f * (az + bz), sx = alongX ? len : thick, sz = alongX ? thick : len;
            EmitSlab(ref cursor, bRot, origin, new Vector3(mx, FloorTopY + height * 0.5f, mz), new Vector3(sx, height, sz), wallCol);
            EmitSlab(ref cursor, bRot, origin, new Vector3(mx, FloorTopY + height + 0.03f, mz), new Vector3(sx + 0.02f, 0.06f, sz + 0.02f), trimCol);
        }

        private void EmitSlab(ref int cursor, Basis bRot, Vector3 origin, Vector3 localPos, Vector3 size, Color col)
        {
            if (cursor >= MaxRenderedRoomSlabs) return;
            _slabMesh.SetInstanceTransform(cursor, new Transform3D(bRot * Basis.FromScale(size), origin + bRot * localPos));
            _slabMesh.SetInstanceColor(cursor++, col.SrgbToLinear());
        }

        private void UploadActivePropsSocketsAndOccupants(
            Vector3 groundOrigin, float yawRad, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype, MeshInstance3D knownCut = null)
        {
            Basis invRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f)), bRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            UploadActiveRealAndFallbackProps(groundOrigin, invRot, bRot, w, d, w * 0.5f - 0.36f, d * 0.5f - 0.36f, rects, centerXZ, archetype, knownCut);
            if (_activeBuildingIsResidential)
                for (var i = _activeSockets.Count - 1; i >= 0; i--)
                    if (_activeSockets[i].SocketType is GodotInteriorSocketType.Browse_Shelf or GodotInteriorSocketType.BehindCounter_Clerk or GodotInteriorSocketType.BehindCounter_Receptionist or GodotInteriorSocketType.FrontCounter_Customer or GodotInteriorSocketType.Bank_Queue)
                        _activeSockets.RemoveAt(i);
            ClampActiveSocketsInsideFloor(groundOrigin, invRot, bRot, w, d);
            _socketRingMesh.VisibleInstanceCount = 0; _occupantMesh.VisibleInstanceCount = 0;
            _indoorNpcs.SyncSockets(_activeSockets, ActiveCutawayBuildingIndex, ResolveActiveBuildingUse(), GodotIndoorNpcController.ResolveSimHours(_host), GodotIndoorNpcController.ResolveOutbreakLevel(_host), _forcedMaxFloor);
        }

        public void AppendInteriorPartitionWalls(WorldSimBuildingMeta b, List<WallCollisionSegment> outWalls, ResolvedKitBounds? kitBounds = null)
        {
            if (b == null || outWalls == null) return;
            float bx = kitBounds.HasValue ? kitBounds.Value.Origin.X : b.X, bz = kitBounds.HasValue ? kitBounds.Value.Origin.Z : b.Z, yaw = kitBounds.HasValue ? kitBounds.Value.YawRad : b.YawRad;
            float w = Math.Clamp(kitBounds.HasValue ? kitBounds.Value.WidthM : b.Width, 4.5f, 24f), d = Math.Clamp(kitBounds.HasValue ? kitBounds.Value.DepthM : b.Depth, 4.5f, 24f);
            var bpId = _loader != null && _loader.TryResolveBlueprint(b.Use ?? b.Kind.ToString(), out var bp) ? bp.BuildingId : "house-two-storey";
            var preserveRaw = _hasKitBounds && ActiveCutawayBuildingIndex >= 0 && _scene?.Buildings != null
                && ActiveCutawayBuildingIndex < _scene.Buildings.Count && ReferenceEquals(_scene.Buildings[ActiveCutawayBuildingIndex], b);
            var matched = _layouts?.MatchForBuilding(b);
            if (!GodotResidentialLayoutScaler.TryPopulateSpaciousResidentialFloor0(b, matched, bpId, w, d, _partRoomBuf, out var centerXZ))
                BuildingWallSegmentBuilder.PopulateFloor0Rooms(matched, bpId, w, d, preserveRaw, _partRoomBuf, out centerXZ);
            BuildingWallSegmentBuilder.ExtractSharedInteriorPartitions(_partRoomBuf, centerXZ, w, d, _partLineBuf);
            BuildingWallSegmentBuilder.AppendInteriorPartitionWallSegments(bx, bz, yaw, _partLineBuf, outWalls);
        }

        private IReadOnlyDictionary<string, InteriorRectXZ[]> BuildRoomRectsForBuilding(
            WorldSimBuildingMeta b, string blueprintId, float w, float d, out Vector2 centerXZ, out float storeyH)
        {
            _roomRectBuffer.Clear(); storeyH = 3.0f;
            float kitCx = _hasKitBounds ? (_kitMinX + _kitMaxX) * 0.5f : 0f, kitCz = _hasKitBounds ? (_kitMinZ + _kitMaxZ) * 0.5f : 0f;
            var layout = b != null ? _layouts?.MatchForBuilding(b) : null;
            if (GodotResidentialLayoutScaler.TryPopulateSpaciousResidentialMap(b, layout, blueprintId, w, d, kitCx, kitCz, _roomRectBuffer, out centerXZ, out storeyH)) return _roomRectBuffer;
            if (layout != null && layout.Levels.Count > 0)
            {
                storeyH = GodotResidentialLayoutScaler.ResolveStoreyHeight(b, layout, blueprintId);
                BuildingWallSegmentBuilder.FitLayoutRoomsToFootprint(layout, w, d, out var rawMinX, out var rawMinZ, out var sx, out var sz);
                var fit = !(_hasKitBounds && sx >= 0.80f && sx <= 1.25f && sz >= 0.80f && sz <= 1.25f) && b != null;
                centerXZ = fit ? new Vector2(w * 0.5f - kitCx, d * 0.5f + kitCz) : new Vector2(layout.CenterX, layout.CenterZ);
                for (var li = 0; li < layout.Levels.Count; li++)
                    for (var ri = 0; ri < layout.Levels[li].Rooms.Count; ri++)
                    {
                        var rm = layout.Levels[li].Rooms[ri];
                        _roomRectBuffer[rm.Id] = new[] { fit ? new InteriorRectXZ(0.24f + (rm.MinX - rawMinX) * sx, 0.24f + (rm.MinZ - rawMinZ) * sz, (rm.MaxX - rm.MinX) * sx, (rm.MaxZ - rm.MinZ) * sz) : new InteriorRectXZ(rm.MinX, rm.MinZ, rm.MaxX - rm.MinX, rm.MaxZ - rm.MinZ) };
                    }
                if (_roomRectBuffer.Count > 0) return _roomRectBuffer;
            }
            centerXZ = new Vector2(w * 0.5f - kitCx, d * 0.5f + kitCz);
            BuildingWallSegmentBuilder.PopulateCanonicalRoomRects(blueprintId, w, d, _roomRectBuffer);
            return _roomRectBuffer;
        }

        private void ClearCutawayIfActive()
        {
            if (ActiveCutawayBuildingIndex < 0) return;
            if (!_externalCutawayActive) SendWorldRoofCutaway(ActiveCutawayBuildingIndex, int.MaxValue);
            _lastSentCutIdx = -1; _lastSentCutFloor = int.MaxValue; _externalCutawayActive = false; _lastExternalCutId = 0; _cachedFloorScanCutId = 0; _cachedDoorScanCutId = 0;
            RestoreBaselineShellIfHidden(); ActiveCutawayBuildingIndex = -1;
            if (_propMesh != null) _propMesh.VisibleInstanceCount = 0; ClearRealPropsVisible();
            if (_slabMesh != null) _slabMesh.VisibleInstanceCount = 0;
            if (_socketRingMesh != null) _socketRingMesh.VisibleInstanceCount = 0;
            if (_occupantMesh != null) _occupantMesh.VisibleInstanceCount = 0;
            _indoorNpcs.HideAll(); ClearCutawayLighting();
        }

        public void Dispose() { ClearCutawayIfActive(); _indoorNpcs.Dispose(); }
        private string ResolveActiveBuildingUse() => _scene?.Buildings != null && ActiveCutawayBuildingIndex >= 0 && ActiveCutawayBuildingIndex < _scene.Buildings.Count ? (_scene.Buildings[ActiveCutawayBuildingIndex].Use ?? "") : "";
        private Vector2 ComputeSceneFocus() => _world != null && _scene != null ? _world.ComputeCityFocus(_scene) : Vector2.Zero;
        private Vector3 BuildingOrigin(WorldSimBuildingMeta b) => new(b.X, SampleTerrain(b.X, b.Z), b.Z);
        private float SampleTerrain(float x, float z) => _scene?.Terrain != null ? _scene.Terrain.Sample(x, z) : 0f;

        private static MultiMesh CreateMultiMeshPool(Node3D parent, string name, int capacity, Mesh mesh, float roughness, float metallic, bool emissive, bool castShadow)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, InstanceCount = capacity, VisibleInstanceCount = 0, Mesh = mesh };
            RenderingServer.MultimeshSetCustomAabb(mm.GetRid(), WorldBoundsAabb);
            var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = roughness, Metallic = metallic, EmissionEnabled = emissive, Emission = emissive ? new Color(0.28f, 0.72f, 0.96f) : Colors.Black, EmissionEnergyMultiplier = emissive ? 1.2f : 0f };
            parent.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, MaterialOverride = mat, CustomAabb = WorldBoundsAabb, ExtraCullMargin = 16384f, IgnoreOcclusionCulling = true, CastShadow = castShadow ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off });
            return mm;
        }
    }
}
