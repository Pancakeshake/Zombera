// GodotEnterableBuildingSystem.cs — Milestone G31 seamless enterable buildings across all
// 20,539 streamed LoadedWorldSimScene.Buildings: spatial hash proximity (<= 4 active proxies
// within 32m, evicted > 42m), on-demand roof cutaway, interactive doors ([F] open/close/unlock,
// [Shift+F] lock/barricade 1-4 planks, zombie breach), interactive windows (climb/smash+noise/barricade),
// G24/G27 integration, and deterministic headless self-test.

using System;
using System.Collections.Generic;
using Godot;
using Zombera.Inventory;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotEnterableBuildingSystem
    {
        public const float ActivateRadiusM = 46f;
        public const float EvictRadiusM = 58f;
        public const float InteractRadiusM = 2.65f;
        public const int MaxActiveProxies = 12;
        private const float CellSizeM = 48f, DoorSwingSpeedRad = 7.5f, CutawayBlendSpeed = 6.5f;
        private const float OpenDoorAngleRad = -Mathf.Pi * 0.5f, CutawaySwitchDebounceSec = 0.18f;
        private const float ProximityRefreshIntervalSec = 0.25f, ProximityMoveRefreshDistSq = 2.5f * 2.5f;
        private const float OpenDoorwayHalfGapM = 0.72f; // >= 1.44 m walkable pass-through through any open door
        private const float InteriorSpawnWallClearM = 1.8f; // keep the bedroom spawn this far clear of exterior walls

        private readonly Dictionary<long, List<int>> _spatialGrid = new(2048);
        private readonly Dictionary<int, EnterableBuildingProxy> _activeByIdx = new(16);
        private readonly List<EnterableBuildingProxy> _activeList = new(16);
        private readonly Dictionary<int, ResolvedKitBounds> _kitBoundsCache = new(128);
        private readonly Dictionary<int, EnterableBuildingSnapshot> _persisted = new(64);
        private readonly List<(int Idx, float DistSq)> _candidateBuf = new(48);
        private readonly List<int> _evictBuf = new(16);
        private readonly List<WallCollisionSegment> _wallSegScratch = new(64);
        private readonly List<WallCollisionSegment> _passGapScratch = new(16);
        private readonly GodotEnterableBuildingVisuals _visuals = new();

        private ZomberaMain _host;
        private float _scanAccum, _cutawayDebounce, _lastVisCamYaw = float.NaN;
        private int _noiseEventsEmitted, _lastDirectCutIdx = -1;
        private Vector2 _lastRefreshPosXZ;
        private bool _hasLastRefreshPos, _visualsDirty = true, _lastVisFirstPerson;

        public int IndexedBuildingCount { get; private set; }
        public int ActiveProxyCount => _activeList.Count;
        public int ActiveCutawayCount { get; private set; }
        public int PrimaryCutawayBuildingIndex { get; private set; } = -1;
        public IReadOnlyList<EnterableBuildingProxy> ActiveProxies => _activeList;
        public bool TryGetActiveProxy(int buildingIndex, out EnterableBuildingProxy proxy) => _activeByIdx.TryGetValue(buildingIndex, out proxy);

        public void Initialize(ZomberaMain host)
        {
            _host = host;
            _visuals.Initialize(host);
            BuildSpatialIndex();
        }

        public bool TryGetResolvedBuildingBounds(int buildingIndex, out ResolvedKitBounds bounds)
        {
            if (_activeByIdx.TryGetValue(buildingIndex, out var p))
            { bounds = new ResolvedKitBounds(p.Origin, p.WidthM, p.DepthM, p.YawRad); return true; }
            return _kitBoundsCache.TryGetValue(buildingIndex, out bounds);
        }

        public bool TryGetActiveBuildingFloorY(float wx, float wz, out float floorTopY)
        {
            floorTopY = 0f;
            if (_host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser
                && dresser.TryGetActiveInteriorFloorY(wx, wz, out floorTopY))
                return true;
            var pXZ = new Vector2(wx, wz);
            for (var i = 0; i < _activeList.Count; i++)
            {
                var p = _activeList[i];
                if (!p.ContainsXZ(pXZ, 0.35f)) continue;
                floorTopY = p.Origin.Y + GodotInteriorDresser.DefaultInteriorFloorTopY;
                return true;
            }
            return false;
        }

        public void Tick(float dt)
        {
            if (_host == null || IndexedBuildingCount == 0) return;
            _cutawayDebounce = MathF.Max(0f, _cutawayDebounce - dt);
            PollDoorInteractKeyE();
            var playerPos = ResolvePlayerPos();
            var pXZ = new Vector2(playerPos.X, playerPos.Z);
            _scanAccum += dt;
            if (_scanAccum >= ProximityRefreshIntervalSec || !_hasLastRefreshPos || pXZ.DistanceSquaredTo(_lastRefreshPosXZ) >= ProximityMoveRefreshDistSq)
            {
                _scanAccum = 0f; _lastRefreshPosXZ = pXZ; _hasLastRefreshPos = true;
                RefreshProximityInternal(playerPos, applyDebounce: true);
            }
            if (UpdateDoorAnimations(dt)) _visualsDirty = true;
            _visuals.TickEffects(dt);
            var camCtrl = _host.CameraController;
            var isFp = camCtrl?.ControlMode == GodotCameraControlMode.FirstPerson;
            var camYaw = camCtrl?.YawRad ?? 0f;
            if (ActiveCutawayCount > 0 && (isFp != _lastVisFirstPerson || float.IsNaN(_lastVisCamYaw) || MathF.Abs(Mathf.AngleDifference(_lastVisCamYaw, camYaw)) >= Mathf.DegToRad(15f)))
            { _lastVisCamYaw = camYaw; _lastVisFirstPerson = isFp; _visualsDirty = true; }
            if (!_visualsDirty) return;
            _visualsDirty = false;
            Vector3? camWorld = camCtrl?.Camera != null && GodotObject.IsInstanceValid(camCtrl.Camera) ? camCtrl.Camera.GlobalPosition : null;
            var visible = VisibleFloors();
            _visuals.SyncProxies(visible, (_host?.Subsystems?.WorldBuilder?.LoadedKitCount ?? 0) > 0, camWorld, isFp);
            if (_host.Subsystems?.WorldBuilder is ZomberaSceneBuilder builder) builder.UpdateActiveEntranceMasks(visible);
        }

        public void RefreshProximity(Vector3 playerPos) => RefreshProximityInternal(playerPos, applyDebounce: false);

        private void RefreshProximityInternal(Vector3 playerPos, bool applyDebounce)
        {
            if (_host?.WorldScene?.Buildings == null) return;
            _visualsDirty = true;
            var buildings = _host.WorldScene.Buildings;
            var pXZ = new Vector2(playerPos.X, playerPos.Z);
            var evictSq = EvictRadiusM * EvictRadiusM;

            _evictBuf.Clear();
            for (var i = 0; i < _activeList.Count; i++)
            {
                var p = _activeList[i];
                var dx = p.Origin.X - pXZ.X; var dz = p.Origin.Z - pXZ.Y;
                var collapsed = _host.DestructibleBuildings?.IsBuildingCollapsed(p.BuildingIndex) == true;
                if (collapsed || dx * dx + dz * dz > evictSq) _evictBuf.Add(p.BuildingIndex);
            }
            for (var i = 0; i < _evictBuf.Count; i++) EvictProxy(_evictBuf[i]);

            CollectNearestCandidates(pXZ, buildings, ActivateRadiusM * ActivateRadiusM);
            for (var i = 0; i < _candidateBuf.Count && _activeList.Count < MaxActiveProxies; i++)
            {
                var bIdx = _candidateBuf[i].Idx;
                if (!_activeByIdx.ContainsKey(bIdx)) ActivateProxy(bIdx, buildings[bIdx]);
            }

            // Roof cutaway activates inside footprint or when standing directly outside an OPEN exterior door peering in.
            int cutCount = 0, primaryCutIdx = -1;
            for (var i = 0; i < _activeList.Count; i++)
            {
                var proxy = _activeList[i];
                var shouldCut = ShouldActivateProxyCutaway(proxy, pXZ);
                if (shouldCut != proxy.RoofCutawayActive && (!applyDebounce || _cutawayDebounce <= 0f))
                {
                    SetProxyRoofCutaway(proxy, shouldCut);
                    _cutawayDebounce = CutawaySwitchDebounceSec;
                }
                if (proxy.RoofCutawayActive)
                {
                    cutCount++;
                    if (primaryCutIdx < 0) primaryCutIdx = proxy.BuildingIndex;
                    EnsureInteriorLootContainer(proxy);
                }
            }
            ActiveCutawayCount = cutCount;
            if (PrimaryCutawayBuildingIndex != primaryCutIdx) { PrimaryCutawayBuildingIndex = primaryCutIdx; InvalidateSightBlockers(); }
        }

        // Both 4-arg (direct R3-6 caller) and 3-arg signatures supply kit-aligned exterior + interior wall segments.
        public void CollectNearbyWallSegments(float px, float pz, float radiusM, List<WallCollisionSegment> outWalls)
        {
            if (outWalls == null) return;
            var buildings = _host?.WorldScene?.Buildings;
            if (buildings == null || buildings.Count == 0 || radiusM <= 0f) return;
            var cellSpan = Math.Max(1, (int)MathF.Ceiling((radiusM + 14f) / CellSizeM));
            int cx = (int)MathF.Floor(px / CellSizeM), cz = (int)MathF.Floor(pz / CellSizeM);
            var dresser = _host?.Subsystems?.InteriorSystem as GodotInteriorDresser;
            for (var dz = -cellSpan; dz <= cellSpan; dz++)
                for (var dx = -cellSpan; dx <= cellSpan; dx++)
                    if (_spatialGrid.TryGetValue(PackCell(cx + dx, cz + dz), out var bucket))
                        AppendBucketWallSegments(bucket, buildings, px, pz, radiusM, dresser, outWalls);
        }

        public void CollectNearbyWallSegments(Vector2 centerXZ, float radiusM, List<WorldCollisionSegment> outWalls)
        {
            if (outWalls == null) return;
            _wallSegScratch.Clear();
            CollectNearbyWallSegments(centerXZ.X, centerXZ.Y, radiusM, _wallSegScratch);
            for (var i = 0; i < _wallSegScratch.Count; i++)
                if (!_wallSegScratch[i].IsDoorwayOpen)
                    outWalls.Add(new WorldCollisionSegment(_wallSegScratch[i].Ax, _wallSegScratch[i].Az, _wallSegScratch[i].Bx, _wallSegScratch[i].Bz, 3.2f, false));
        }

        private void AppendBucketWallSegments(
            List<int> bucket, List<WorldSimBuildingMeta> buildings, float px, float pz, float radiusM,
            GodotInteriorDresser dresser, List<WallCollisionSegment> outWalls)
        {
            for (var i = 0; i < bucket.Count; i++)
            {
                var bIdx = bucket[i];
                if (_host.DestructibleBuildings?.IsBuildingCollapsed(bIdx) == true) continue;
                var b = buildings[bIdx];
                var hasProxy = _activeByIdx.TryGetValue(bIdx, out var proxy);
                var hasBounds = TryGetResolvedBuildingBounds(bIdx, out var kb);
                float bx = hasBounds ? kb.Origin.X : b.X, bz = hasBounds ? kb.Origin.Z : b.Z;
                float w = Math.Clamp(hasBounds ? kb.WidthM : b.Width, 4.5f, 24f), d = Math.Clamp(hasBounds ? kb.DepthM : b.Depth, 4.5f, 24f);
                var reach = radiusM + MathF.Max(w, d) * 0.65f;
                float rdx = bx - px, rdz = bz - pz;
                if (rdx * rdx + rdz * rdz > reach * reach) continue;

                var firstSeg = outWalls.Count;
                if (dresser != null && dresser.ActiveCutawayBuildingIndex == bIdx && dresser.HasActiveCutawayFrame)
                {
                    dresser.AppendActiveBuildingWallSegments(proxy, outWalls);
                    var physical = InteractionProxy(proxy);
                    if (physical != null) WidenOpenDoorways(physical, firstSeg, outWalls);
                    continue;
                }
                BuildingWallSegmentBuilder.AppendExteriorWallsForBuilding(b, proxy, outWalls);
                if (hasProxy) WidenOpenDoorways(proxy, firstSeg, outWalls);
                var innerReach = MathF.Max(w, d) * 0.65f + 3.0f;
                if (dresser != null && ((hasProxy && proxy.RoofCutawayActive) || rdx * rdx + rdz * rdz <= innerReach * innerReach))
                    dresser.AppendInteriorPartitionWalls(b, outWalls, hasBounds ? kb : null);
            }
        }

        private static bool ShouldActivateProxyCutaway(EnterableBuildingProxy proxy, Vector2 pXZ) =>
            proxy.ContainsXZ(pXZ, -0.05f)
            || (proxy.RoofCutawayActive && proxy.ContainsXZ(pXZ, 0.35f))
            || proxy.IsNearOpenDoorXZ(pXZ, 2.20f);

        public bool TryHandleInteractKey(bool shiftHeld, out string toast)
        {
            toast = "";
            var playerPos = ResolvePlayerPos();
            var win = FindNearestWindow(playerPos, InteractRadiusM, out var winProxy);
            if (!PreferWindowForBoarding(playerPos, shiftHeld, win) && TryInteractClosestInteriorOrExteriorDoor(playerPos, shiftHeld, out toast)) return true;
            if (win != null) { var ok = InteractWindow(winProxy, win, shiftHeld, out toast); EmitToast(toast); return ok; }
            return false;
        }

        public bool TryHandleSmashWindowKey(out string toast)
        {
            toast = "";
            var win = FindNearestWindow(ResolvePlayerPos(), InteractRadiusM, out var proxy);
            if (win == null || win.State == EnterableWindowState.Smashed) return false;
            var ok = SmashWindow(proxy, win, out toast); EmitToast(toast); return ok;
        }

        public bool InteractDoor(EnterableBuildingProxy proxy, EnterableDoorRecord door, bool shiftHeld, out string toast)
        {
            if (door == null || !CanUseOpening(proxy)) { toast = ""; return false; }
            if (shiftHeld) return HandleShiftDoorAction(proxy, door, out toast);

            switch (door.State)
            {
                case EnterableDoorState.Closed:
                    door.State = EnterableDoorState.Open; door.TargetAngleRad = OpenDoorAngleRad;
                    PlayCue("loot_open", door.WorldPos); toast = $"{door.Label} opened"; break;
                case EnterableDoorState.Open:
                    door.State = EnterableDoorState.Closed; door.TargetAngleRad = 0f;
                    PlayCue("ui_click", door.WorldPos); toast = $"{door.Label} closed"; break;
                case EnterableDoorState.Locked:
                    door.LockpickProgress = proxy.OwnedByPlayer ? 1f : Math.Clamp(door.LockpickProgress + 0.5f, 0f, 1f);
                    if (door.LockpickProgress >= 1f)
                    {
                        door.State = EnterableDoorState.Closed; door.LockpickProgress = 0f;
                        PlayCue("loot_open", door.WorldPos);
                        toast = proxy.OwnedByPlayer ? $"{door.Label} unlocked (owned key)" : $"{door.Label} lockpicked open";
                    }
                    else { PlayCue("ui_click", door.WorldPos); toast = $"Lockpicking {door.Label} ({Mathf.RoundToInt(door.LockpickProgress * 100f)}%)"; }
                    break;
                case EnterableDoorState.Barricaded:
                    toast = $"{door.Label} barricaded ({door.PlankCount}/{EnterableDoorRecord.MaxPlanks} planks)"; break;
                default:
                    toast = $"{door.Label} is broken"; break;
            }
            _visualsDirty = true; InvalidateSightBlockers(); SaveSnapshot(proxy); return true;
        }

        public bool ApplyZombieDamageToDoor(EnterableBuildingProxy proxy, EnterableDoorRecord door, float damage, out bool breached)
        {
            breached = false;
            if (proxy == null || door == null || damage <= 0f || door.State == EnterableDoorState.Broken) return false;
            door.Hp = MathF.Max(0f, door.Hp - damage);
            PlayCue("melee_hit", door.WorldPos);
            if (door.State == EnterableDoorState.Barricaded && door.PlankCount > 0)
            {
                var remainingPlanks = Math.Clamp((int)MathF.Ceiling(door.Hp / EnterableDoorRecord.HpPerPlank), 0, EnterableDoorRecord.MaxPlanks);
                if (remainingPlanks < door.PlankCount) door.PlankCount = remainingPlanks;
                if (door.PlankCount == 0) { door.State = door.Hp <= 0f ? EnterableDoorState.Broken : EnterableDoorState.Closed; door.TargetAngleRad = 0f; breached = true; }
            }
            else if (door.Hp <= 0f) { door.State = EnterableDoorState.Broken; door.TargetAngleRad = 0f; breached = true; }
            _visualsDirty = true; InvalidateSightBlockers(); SaveSnapshot(proxy); return true;
        }

        public void Dispose()
        {
            for (var i = _activeList.Count - 1; i >= 0; i--) SetProxyRoofCutaway(_activeList[i], false);
            _upperProxies.Clear(); _upperSnapshots.Clear(); _walkedUpperProxy = _shownUpperProxy = null;
            _activeList.Clear(); _activeByIdx.Clear(); _persisted.Clear(); _visuals.Dispose();
        }

        private bool HandleShiftDoorAction(EnterableBuildingProxy proxy, EnterableDoorRecord door, out string toast)
        {
            if (door.State == EnterableDoorState.Broken) { toast = $"{door.Label} frame is too broken to lock"; return true; }
            if (door.State is EnterableDoorState.Open or EnterableDoorState.Closed)
            {
                door.State = EnterableDoorState.Locked; door.TargetAngleRad = 0f;
                PlayCue("ui_click", door.WorldPos); toast = $"{door.Label} locked (Shift+F again to barricade)";
            }
            else if (door.PlankCount < EnterableDoorRecord.MaxPlanks)
            {
                door.PlankCount++; door.State = EnterableDoorState.Barricaded; door.TargetAngleRad = 0f;
                door.Hp = door.PlankCount * EnterableDoorRecord.HpPerPlank;
                PlayCue("build_place", door.WorldPos); toast = $"Barricaded {door.Label} ({door.PlankCount}/{EnterableDoorRecord.MaxPlanks} planks)";
            }
            else toast = $"{door.Label} already at max barricade (4/4 planks)";
            _visualsDirty = true; InvalidateSightBlockers(); SaveSnapshot(proxy); return true;
        }

        private void BuildSpatialIndex()
        {
            _spatialGrid.Clear();
            var buildings = _host?.WorldScene?.Buildings;
            IndexedBuildingCount = buildings?.Count ?? 0;
            if (buildings == null) return;
            for (var i = 0; i < buildings.Count; i++)
            {
                var key = CellKey(buildings[i].X, buildings[i].Z);
                if (!_spatialGrid.TryGetValue(key, out var list)) { list = new List<int>(8); _spatialGrid[key] = list; }
                list.Add(i);
            }
        }

        private void CollectNearestCandidates(Vector2 pXZ, List<WorldSimBuildingMeta> buildings, float maxDistSq)
        {
            _candidateBuf.Clear();
            var span = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(maxDistSq) / CellSizeM));
            int cx = (int)MathF.Floor(pXZ.X / CellSizeM), cz = (int)MathF.Floor(pXZ.Y / CellSizeM);
            for (var dz = -span; dz <= span; dz++)
                for (var dx = -span; dx <= span; dx++)
                {
                    if (!_spatialGrid.TryGetValue(PackCell(cx + dx, cz + dz), out var bucket)) continue;
                    for (var i = 0; i < bucket.Count; i++)
                    {
                        var bIdx = bucket[i];
                        if (_host.DestructibleBuildings?.IsBuildingCollapsed(bIdx) == true) continue;
                        var b = buildings[bIdx];
                        float rx = b.X - pXZ.X, rz = b.Z - pXZ.Y, d2 = rx * rx + rz * rz;
                        if (d2 <= maxDistSq) _candidateBuf.Add((bIdx, d2));
                    }
                }
            _candidateBuf.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
        }

        private void ActivateProxy(int bIdx, WorldSimBuildingMeta b)
        {
            if (!_kitBoundsCache.TryGetValue(bIdx, out var kb)
                && BuildingWallSegmentBuilder.TryResolveKitBounds(_host, _host?.Subsystems?.WorldBuilder, bIdx, b, out kb))
                _kitBoundsCache[bIdx] = kb;
            var hasKit = _kitBoundsCache.TryGetValue(bIdx, out kb);
            float bx = hasKit ? kb.Origin.X : b.X, bz = hasKit ? kb.Origin.Z : b.Z, yaw = hasKit ? kb.YawRad : b.YawRad;
            float gy = hasKit ? kb.Origin.Y : (_host?.WorldScene?.Terrain?.Sample(bx, bz) ?? b.Y);
            float w = Math.Clamp(hasKit ? kb.WidthM : b.Width, 4.5f, 24f), d = Math.Clamp(hasKit ? kb.DepthM : b.Depth, 4.5f, 24f);
            var owned = _host?.GameStartApplier?.ActiveGameStart is { OwnsHome: true } st && st.OwnedBuildingIndex == bIdx;
            var proxy = new EnterableBuildingProxy
            {
                BuildingIndex = bIdx, BuildingUse = b.Use ?? "", Origin = new Vector3(bx, gy, bz),
                YawRad = yaw, WidthM = w, DepthM = d, HeightM = MathF.Max(3.2f, b.Height), OwnedByPlayer = owned
            };

            if (_host?.Subsystems?.WorldBuilder is not ZomberaSceneBuilder builder || !builder.FitAuthoredEntrances(proxy))
                AddFallbackEntrances(proxy, d);
            if (proxy.Perimeter?.HasWindowAnchors != true) AddFallbackWindows(proxy, w, d);
            RestoreSnapshotIfAny(proxy);
            ApplyWindowStates(proxy);
            _activeByIdx[bIdx] = proxy; _activeList.Add(proxy);
        }

        private void EvictProxy(int bIdx)
        {
            if (!_activeByIdx.Remove(bIdx, out var proxy)) return;
            ForgetStoreyProxies(proxy.BuildingIndex);
            SetProxyRoofCutaway(proxy, false); SaveSnapshot(proxy); _activeList.Remove(proxy);
        }

        private void SetProxyRoofCutaway(EnterableBuildingProxy proxy, bool active)
        {
            proxy.RoofCutawayActive = active;
            InvalidateSightBlockers();
            if (_host?.IsQaHudHidden == true || _host?.Subsystems?.InteriorSystem is GodotInteriorDresser) return;
            var targetIdx = active ? proxy.BuildingIndex : -1;
            if (targetIdx == _lastDirectCutIdx) return;
            _lastDirectCutIdx = targetIdx;
            _host?.Subsystems?.WorldBuilder?.SetBuildingRoofCutaway(proxy.BuildingIndex, active ? 0 : int.MaxValue);
        }

        private void EnsureInteriorLootContainer(EnterableBuildingProxy proxy)
        {
            if (proxy.InteriorLootSeeded || _host?.WorldLoot == null) return;
            proxy.InteriorLootSeeded = true;
            var pos = proxy.LocalToWorld(new Vector3(0f, 0.2f, 0.6f));
            if (_host.WorldLoot.FindNearestContainer(pos, 3.2f) != null) return;
            _host.WorldLoot.RestoreSaveData(new List<LootContainerSaveDataV1> { new() { containerId = $"enterable:{proxy.BuildingIndex}:interior_stash", position = new V1Position { x = pos.X, y = pos.Y, z = pos.Z }, lootGenerated = false } });
            SaveSnapshot(proxy);
        }

        private bool UpdateDoorAnimations(float dt)
        {
            var clampedDt = Math.Clamp(dt, 0f, 0.1f);
            float step = clampedDt * DoorSwingSpeedRad, cutStep = clampedDt * CutawayBlendSpeed;
            var moved = false;
            int count = _activeList.Count;
            for (var i = 0; i < count + (_shownUpperProxy != null ? 1 : 0); i++)
            {
                var p = i < count ? _activeList[i] : _shownUpperProxy;
                var nextCut = Mathf.MoveToward(p.CutawayBlend, p.RoofCutawayActive ? 1f : 0f, cutStep);
                if (MathF.Abs(nextCut - p.CutawayBlend) > 1e-4f) { p.CutawayBlend = nextCut; moved = true; }
                for (var j = 0; j < p.Doors.Count; j++)
                {
                    var d = p.Doors[j];
                    var target = d.State == EnterableDoorState.Open ? OpenDoorAngleRad : 0f;
                    d.TargetAngleRad = target;
                    var nextAng = Mathf.MoveToward(d.CurrentAngleRad, target, step);
                    if (MathF.Abs(nextAng - d.CurrentAngleRad) > 1e-4f) { d.CurrentAngleRad = nextAng; moved = true; }
                }
            }
            return moved;
        }

        private static void AddDoor(EnterableBuildingProxy p, int idx, string label, Vector3 localPos, float yaw) =>
            p.Doors.Add(new EnterableDoorRecord { DoorIndex = idx, Label = label, LocalPos = localPos, WorldPos = p.LocalToWorld(localPos), LocalYawRad = yaw });

        private static void AddFallbackEntrances(EnterableBuildingProxy proxy, float depth)
        {
            AddDoor(proxy, 0, "Front Door", new Vector3(0f, 0f, -depth * 0.5f), 0f);
            if (depth >= 7.5f) AddDoor(proxy, 1, "Back Door", new Vector3(0f, 0f, depth * 0.5f), Mathf.Pi);
        }

        private static void AddWindow(EnterableBuildingProxy p, int idx, Vector3 localPos, float yaw) =>
            p.Windows.Add(new EnterableWindowRecord { WindowIndex = idx, LocalPos = localPos, WorldPos = p.LocalToWorld(localPos), LocalYawRad = yaw });

        private Vector3 ResolvePlayerPos() => ResolveActiveObserverPos(_host);

        private void PlayCue(string cue, Vector3 pos) => (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.AudioBridge?.PlaySpatialCue(cue, pos);
        private void EmitToast(string msg) { if (!string.IsNullOrWhiteSpace(msg)) (_host?.Subsystems?.GameplaySystem as GodotPlaytestController)?.CombatFeedback?.SpawnLootOrCraft(ResolvePlayerPos() + new Vector3(0f, 1.8f, 0f), msg); }
        private static long CellKey(float x, float z) => PackCell((int)MathF.Floor(x / CellSizeM), (int)MathF.Floor(z / CellSizeM));
        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;
    }
}
