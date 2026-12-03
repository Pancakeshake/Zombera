// GodotInteriorDresser.ActiveCollisionAndSight.cs — Interactive interior doors, 1-to-1 active cutaway
// wall collision segments (exterior + interior partitions + closed doors), and world-space sight-line
// occluder & window portal exposure for GodotTacticalLineOfSightSystem.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct InteractiveDoorInfo(
        int DoorIndex, bool IsInterior, Vector3 WorldPos, string Label,
        bool IsOpen, bool IsLocked, int BarricadePlanks,
        float YawRad = 0f, float WidthM = 1.10f, float HeightM = 2.08f, float SwingSide = 1f, float WallThickM = 0.16f);

    public sealed partial class GodotInteriorDresser
    {
        private readonly List<WallCollisionSegment> _sightIntWallScratch = new(4);
        private List<Transform3D> _selfTestBoxCapture;

        public bool TryGetActiveInteriorFloorY(float wx, float wz, out float floorTopY)
        {
            floorTopY = 0f;
            if (ActiveCutawayBuildingIndex < 0 && _activeRooms.Count == 0) return false;
            if (!_hasKitBounds && (_activeW <= 0.5f || _activeD <= 0.5f)) return false;
            WorldToActiveLocalXZ(wx, wz, out var lx, out var lz);
            if (!IsInsideActiveOuterBounds(lx, lz, 0.35f)) return false;
            floorTopY = _activeGroundOrigin.Y + GetRoomFloorSurfaceY();
            return true;
        }

        public bool TryGetActiveRoomIndexAtWorldXZ(float wx, float wz, out int roomIndex)
        {
            roomIndex = -1;
            if (!HasActiveCutawayFrame) return false;
            WorldToActiveLocalXZ(wx, wz, out var lx, out var lz);
            if (!IsInsideActiveOuterBounds(lx, lz, 0.35f)) return false;
            var idx = FindRoomContainingLocalXZ(lx, lz, 0.12f);
            if (idx < 0 && IsInsideActiveOuterBounds(lx, lz, 0.15f)) idx = FindNearestRoomLocalXZ(lx, lz);
            if (idx < 0) return false;
            roomIndex = idx;
            return true;
        }

        public bool AreWorldPointsInSameActiveRoom(float ax, float az, float bx, float bz) =>
            TryGetActiveRoomIndexAtWorldXZ(ax, az, out var ra)
            && TryGetActiveRoomIndexAtWorldXZ(bx, bz, out var rb)
            && ra == rb;

        public void CollectNearbyInteractiveDoors(Vector3 observerWorld, float maxRadiusM, List<InteractiveDoorInfo> dest)
        {
            if (dest == null || maxRadiusM <= 0f || !HasActiveCutawayFrame) return;
            var maxD2 = maxRadiusM * maxRadiusM;
            for (var i = 0; i < _activeInteriorDoors.Count; i++)
            {
                var d = _activeInteriorDoors[i];
                if (!IsDoorConnectedToAnyVisibleRoom(in d)) continue;
                float dx = d.WorldPos.X - observerWorld.X, dz = d.WorldPos.Z - observerWorld.Z;
                if (dx * dx + dz * dz > maxD2) continue;
                var yawRad = _activeYawRad + (d.AlongX ? 0f : Mathf.Pi * 0.5f);
                var widthM = Math.Clamp(d.WidthM, 0.78f, 1.80f);
                var swingSide = (d.Index & 1) == 0 ? 1f : -1f;
                dest.Add(new InteractiveDoorInfo(
                    d.Index, true, d.WorldPos, d.Label, d.IsOpen, false, 0,
                    yawRad, widthM, FullArchitecturalDoorHeightM, swingSide, 0.16f));
            }
        }

        public bool TryAutoOpenInteriorDoorOnApproach(Vector3 playerWorld, Vector2 moveDirXZ, out string toast)
        {
            toast = "";
            if (!HasActiveCutawayFrame || _activeInteriorDoors.Count == 0) return false;
            var moveLenSq = moveDirXZ.LengthSquared();
            if (moveLenSq < 1e-4f) return false;
            var dir = moveDirXZ / MathF.Sqrt(moveLenSq);
            WorldToActiveLocalXZ(playerWorld.X, playerWorld.Z, out var plx, out var plz);

            var bestIdx = -1;
            var bestD2 = 0.95f * 0.95f;
            for (var i = 0; i < _activeInteriorDoors.Count; i++)
            {
                var d = _activeInteriorDoors[i];
                if (d.IsOpen || !IsDoorConnectedToAnyVisibleRoom(in d)) continue;
                float toX = d.WorldPos.X - playerWorld.X, toZ = d.WorldPos.Z - playerWorld.Z;
                var d2 = toX * toX + toZ * toZ;
                if (d2 > bestD2) continue;
                float along = d.AlongX ? MathF.Abs(plx - d.LocalX) : MathF.Abs(plz - d.LocalZ);
                float perp = d.AlongX ? MathF.Abs(plz - d.LocalZ) : MathF.Abs(plx - d.LocalX);
                if (along > d.WidthM * 0.5f + 0.25f || perp > 0.95f) continue;
                var dist = MathF.Sqrt(MathF.Max(1e-6f, d2));
                var approachDot = (toX * dir.X + toZ * dir.Y) / dist;
                if (approachDot <= 0.25f && dist > 0.45f) continue;
                bestD2 = d2; bestIdx = i;
            }
            if (bestIdx < 0) return false;
            SetInteriorDoorOpen(bestIdx, true);
            toast = $"{_activeInteriorDoors[bestIdx].Label} opened";
            return true;
        }

        internal void ActivateCutawayForOwnedSpawnNow(int buildingIdx, Vector3? spawnPos = null)
        {
            if (buildingIdx < 0 || _scene?.Buildings == null || buildingIdx >= _scene.Buildings.Count || _world == null) return;
            _cutawaySuppressed = false; _restoreHoldSec = 0f; _restoreHoldBuildingIdx = -1;
            if (ActiveCutawayBuildingIndex != buildingIdx || !HasActiveCutawayFrame)
            {
                ClearCutawayIfActive();
                ActiveCutawayBuildingIndex = buildingIdx;
                _externalCutawayActive = false; _lastExternalCutId = 0UL;
                if (_interiorsRoot != null) _interiorsRoot.Visible = true;
                SendWorldRoofCutaway(buildingIdx, _forcedMaxFloor);
                HideBaselineShellForCutaway(buildingIdx);
                RenderActiveBuildingCutaway(buildingIdx, FindCutawayMeshNodeForBuilding(buildingIdx));
            }
            if (spawnPos.HasValue && HasActiveCutawayFrame)
            {
                WorldToActiveLocalXZ(spawnPos.Value.X, spawnPos.Value.Z, out var lx, out var lz);
                EnterableBuildingProxy proxy = null;
                _host?.EnterableBuildings?.TryGetActiveProxy(buildingIdx, out proxy);
                RecomputeRoomVisibilityFromObserverLocal(new Vector2(lx, lz), spawnPos.Value, proxy);
                SyncRoomFogShrouds();
                RefreshVisiblePropsAndOccupantsOnly();
            }
        }

        private void WorldToActiveLocalXZ(float wx, float wz, out float lx, out float lz)
        {
            float dx = wx - _activeGroundOrigin.X, dz = wz - _activeGroundOrigin.Z;
            float c = MathF.Cos(_activeYawRad), s = MathF.Sin(_activeYawRad);
            lx = c * dx - s * dz;
            lz = s * dx + c * dz;
        }

        public IReadOnlyList<SightBlockerSegment> ActiveSightBlockers
        {
            get
            {
                _dresserSightBuf.Clear();
                CollectSightBlockers(_dresserSightBuf);
                return _dresserSightBuf;
            }
        }

        public void CollectSightBlockers(List<SightBlockerSegment> dest)
        {
            if (dest == null || !HasActiveCutawayFrame) return;
            EnterableBuildingProxy proxy = null;
            _host?.EnterableBuildings?.TryGetActiveProxy(ActiveCutawayBuildingIndex, out proxy);
            PopulateActiveSightBlockers(proxy, dest);
        }

        public void CollectSightBlockers(List<(Vector2 A, Vector2 B, bool IsWindow)> dest)
        {
            if (dest == null || !HasActiveCutawayFrame) return;
            _dresserSightBuf.Clear();
            CollectSightBlockers(_dresserSightBuf);
            for (var i = 0; i < _dresserSightBuf.Count; i++)
            {
                var s = _dresserSightBuf[i];
                dest.Add((s.A, s.B, s.IsWindow));
            }
        }

        public float FindNearestInteriorDoorDistSq(Vector3 worldPos, float maxDistM)
        {
            var best = float.MaxValue;
            var maxD2 = maxDistM * maxDistM;
            for (var i = 0; i < _activeInteriorDoors.Count; i++)
            {
                var d = _activeInteriorDoors[i];
                float dx = d.WorldPos.X - worldPos.X, dz = d.WorldPos.Z - worldPos.Z, d2 = dx * dx + dz * dz;
                if (d2 <= maxD2 && d2 < best) best = d2;
            }
            return best;
        }

        public bool TryToggleNearestInteriorDoor(Vector3 worldPos, float maxDistM, out string toast)
        {
            toast = "";
            var bestIdx = -1;
            var bestD2 = maxDistM * maxDistM;
            for (var i = 0; i < _activeInteriorDoors.Count; i++)
            {
                var d = _activeInteriorDoors[i];
                float dx = d.WorldPos.X - worldPos.X, dz = d.WorldPos.Z - worldPos.Z, d2 = dx * dx + dz * dz;
                if (d2 <= bestD2) { bestD2 = d2; bestIdx = i; }
            }
            if (bestIdx < 0) return false;
            var nextOpen = !_activeInteriorDoors[bestIdx].IsOpen;
            SetInteriorDoorOpen(bestIdx, nextOpen);
            toast = $"{_activeInteriorDoors[bestIdx].Label} {(nextOpen ? "opened" : "closed")}";
            return true;
        }

        public void SetInteriorDoorOpen(int doorIndex, bool open)
        {
            if (doorIndex < 0 || doorIndex >= _activeInteriorDoors.Count) return;
            var d = _activeInteriorDoors[doorIndex];
            if (d.IsOpen == open) return;
            d.IsOpen = open;
            _activeInteriorDoors[doorIndex] = d;
            SavePersistedInteriorDoors(ActiveCutawayBuildingIndex);
            _roomVisibilityDirty = true;
            RecomputeActiveRoomVisibility(_host?.LastFrame);
            SyncRoomFogShrouds();
            RefreshVisiblePropsAndOccupantsOnly();
            _host?.EnterableBuildings?.InvalidateSightBlockers();
        }

        internal bool TryGetActiveInteriorDoor(int index, out CutawayInteriorDoor door)
        {
            if (index >= 0 && index < _activeInteriorDoors.Count) { door = _activeInteriorDoors[index]; return true; }
            door = default;
            return false;
        }

        internal bool IsRoomVisible(int roomIndex) =>
            roomIndex >= 0 && roomIndex < _activeRooms.Count && _activeRooms[roomIndex].IsVisible;

        private void SavePersistedInteriorDoors(int bIdx)
        {
            if (bIdx < 0 || _activeInteriorDoors.Count == 0) return;
            var arr = new bool[_activeInteriorDoors.Count];
            for (var i = 0; i < arr.Length; i++) arr[i] = _activeInteriorDoors[i].IsOpen;
            _persistedInteriorDoors[bIdx] = arr;
        }

        public void AppendActiveBuildingWallSegments(EnterableBuildingProxy proxy, List<WallCollisionSegment> outWalls)
        {
            if (outWalls == null || !HasActiveCutawayFrame) return;
            float minX = _hasKitBounds ? _kitMinX : -_activeW * 0.5f, maxX = _hasKitBounds ? _kitMaxX : _activeW * 0.5f;
            float minZ = _hasKitBounds ? _kitMinZ : -_activeD * 0.5f, maxZ = _hasKitBounds ? _kitMaxZ : _activeD * 0.5f;
            float c = MathF.Cos(_activeYawRad), s = MathF.Sin(_activeYawRad);
            var invRot = Basis.FromEuler(new Vector3(0f, -_activeYawRad, 0f));

            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minX, maxX, minZ, alongX: true, defaultHasDoor: true, outWalls);
            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minX, maxX, maxZ, alongX: true, defaultHasDoor: _activeD >= 7.5f, outWalls);
            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minZ, maxZ, minX, alongX: false, defaultHasDoor: false, outWalls);
            AppendActiveExteriorFaceWall(proxy, invRot, _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s, minZ, maxZ, maxX, alongX: false, defaultHasDoor: false, outWalls);

            var intDoorW = MathF.Max(1.24f, GodotResidentialLayoutScaler.ResolveInteriorDoorwayWidth(_activeBuildingIsResidential));
            for (var i = 0; i < _activeInteriorWalls.Count; i++)
            {
                var w = _activeInteriorWalls[i];
                ResolveInteriorWallDoorSplit(in w, intDoorW, out var doorPos01, out var doorW, out var isOpen);
                BuildingWallSegmentBuilder.AppendSplitWallSegment(
                    _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s,
                    w.Line.Ax, w.Line.Az, w.Line.Bx, w.Line.Bz,
                    doorPos01, doorW, BuildingWallSegmentBuilder.InteriorWallHalfThickM, isOpen, outWalls);
            }
        }

        private void ResolveInteriorWallDoorSplit(
            in CutawayInteriorWall w, float defaultDoorW, out float doorPos01, out float doorW, out bool isOpen)
        {
            doorPos01 = 0.5f; doorW = defaultDoorW; isOpen = false;
            if (w.DoorIndex < 0 || w.DoorIndex >= _activeInteriorDoors.Count) return;
            var d = _activeInteriorDoors[w.DoorIndex];
            isOpen = d.IsOpen;
            doorW = MathF.Max(defaultDoorW, d.WidthM);
            float dx = w.Line.Bx - w.Line.Ax, dz = w.Line.Bz - w.Line.Az, lenSq = dx * dx + dz * dz;
            if (lenSq > 1e-4f)
                doorPos01 = Math.Clamp(((d.LocalX - w.Line.Ax) * dx + (d.LocalZ - w.Line.Az) * dz) / lenSq, 0.10f, 0.90f);
        }

        private void AppendActiveExteriorFaceWall(
            EnterableBuildingProxy proxy, Basis invRot, float bx, float bz, float c, float s,
            float minT, float maxT, float fixedC, bool alongX, bool defaultHasDoor, List<WallCollisionSegment> dst)
        {
            var len = maxT - minT;
            if (len < 0.3f) return;
            var foundDoor = false; var doorOpen = false; var doorPos01 = 0.5f;
            var doorW = BuildingWallSegmentBuilder.ExteriorDoorwayWidthM;
            if (proxy != null)
            {
                for (var i = 0; i < proxy.Doors.Count; i++)
                {
                    var d = proxy.Doors[i];
                    var loc = invRot * (d.WorldPos - _activeGroundOrigin);
                    var perp = alongX ? MathF.Abs(loc.Z - fixedC) : MathF.Abs(loc.X - fixedC);
                    if (perp > 0.90f) continue;
                    foundDoor = true;
                    doorOpen = BuildingWallSegmentBuilder.IsDoorStatePassable(d.State);
                    doorPos01 = Math.Clamp(((alongX ? loc.X : loc.Z) - minT) / len, 0.15f, 0.85f);
                    doorW = MathF.Max(doorW, d.WidthM + 0.20f);
                    break;
                }
            }
            if (!foundDoor && !defaultHasDoor)
            {
                float ax = alongX ? minT : fixedC, az = alongX ? fixedC : minT;
                float bxL = alongX ? maxT : fixedC, bzL = alongX ? fixedC : maxT;
                dst.Add(new WallCollisionSegment(
                    bx + c * ax + s * az, bz - s * ax + c * az,
                    bx + c * bxL + s * bzL, bz - s * bxL + c * bzL,
                    BuildingWallSegmentBuilder.ExteriorWallHalfThickM, false));
                return;
            }
            if (alongX) BuildingWallSegmentBuilder.AppendSplitWallSegment(bx, bz, c, s, minT, fixedC, maxT, fixedC, doorPos01, doorW, BuildingWallSegmentBuilder.ExteriorWallHalfThickM, doorOpen, dst);
            else BuildingWallSegmentBuilder.AppendSplitWallSegment(bx, bz, c, s, fixedC, minT, fixedC, maxT, doorPos01, doorW, BuildingWallSegmentBuilder.ExteriorWallHalfThickM, doorOpen, dst);
        }

        internal void PopulateActiveSightBlockers(EnterableBuildingProxy proxy, List<SightBlockerSegment> dst)
        {
            if (dst == null || !HasActiveCutawayFrame) return;
            float minX = _hasKitBounds ? _kitMinX : -_activeW * 0.5f, maxX = _hasKitBounds ? _kitMaxX : _activeW * 0.5f;
            float minZ = _hasKitBounds ? _kitMinZ : -_activeD * 0.5f, maxZ = _hasKitBounds ? _kitMaxZ : _activeD * 0.5f;
            GodotEnterableBuildingSystem.AppendProxyExteriorSightBlockers(proxy, minX, maxX, minZ, maxZ, _activeGroundOrigin, _activeYawRad, dst);

            float c = MathF.Cos(_activeYawRad), s = MathF.Sin(_activeYawRad);
            var intDoorW = GodotResidentialLayoutScaler.ResolveInteriorDoorwayWidth(_activeBuildingIsResidential);
            for (var i = 0; i < _activeInteriorWalls.Count; i++)
            {
                _sightIntWallScratch.Clear();
                var w = _activeInteriorWalls[i];
                ResolveInteriorWallDoorSplit(in w, intDoorW, out var doorPos01, out var doorW, out var isOpen);
                BuildingWallSegmentBuilder.AppendSplitWallSegment(
                    _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s,
                    w.Line.Ax, w.Line.Az, w.Line.Bx, w.Line.Bz, doorPos01, doorW, 0.08f, isOpen, _sightIntWallScratch);
                for (var k = 0; k < _sightIntWallScratch.Count; k++)
                    if (!_sightIntWallScratch[k].IsDoorwayOpen)
                        dst.Add(new SightBlockerSegment(new Vector2(_sightIntWallScratch[k].Ax, _sightIntWallScratch[k].Az), new Vector2(_sightIntWallScratch[k].Bx, _sightIntWallScratch[k].Bz), false));
            }
        }

        private void FloodOpenPlanKitRooms(ref int tail)
        {
            if (_activeInteriorDoors.Count == 0) { for (var i = 0; i < _activeRooms.Count; i++) MarkRoomVisible(i, ref tail); return; }
            uint doorMask = 0;
            for (var i = 0; i < _activeInteriorDoors.Count; i++)
            {
                var d = _activeInteriorDoors[i];
                if ((uint)d.RoomA < 32u) doorMask |= 1u << d.RoomA;
                if ((uint)d.RoomB < 32u) doorMask |= 1u << d.RoomB;
            }
            while (TryRevealAdjacentDoorlessKitRoom(doorMask, ref tail)) { }
        }

        private bool TryRevealAdjacentDoorlessKitRoom(uint doorMask, ref int tail)
        {
            for (var i = 0; i < _activeRooms.Count; i++)
            {
                if (_activeRooms[i].IsVisible || (i < 32 && (doorMask & (1u << i)) != 0)) continue;
                for (var j = 0; j < _activeRooms.Count; j++)
                    if (_activeRooms[j].IsVisible && RoomsShareEdge(_activeRooms[i], _activeRooms[j]))
                    { MarkRoomVisible(i, ref tail); return true; }
            }
            return false;
        }

        private static bool RoomsShareEdge(in CutawayRoomInfo a, in CutawayRoomInfo b) =>
            ((MathF.Abs(a.MaxX - b.MinX) <= 0.45f || MathF.Abs(b.MaxX - a.MinX) <= 0.45f) && MathF.Min(a.MaxZ, b.MaxZ) - MathF.Max(a.MinZ, b.MinZ) >= 0.8f)
            || ((MathF.Abs(a.MaxZ - b.MinZ) <= 0.45f || MathF.Abs(b.MaxZ - a.MinZ) <= 0.45f) && MathF.Min(a.MaxX, b.MaxX) - MathF.Max(a.MinX, b.MinX) >= 0.8f);

        internal bool VerifyDoorOpeningClearSelfTest()
        {
            if (_slabMesh == null || _propMesh == null) return false;
            var capture = new List<Transform3D>(32);
            _selfTestBoxCapture = capture;
            try
            {
                var wallWideOk = CheckWallSplitApertureClear(capture, 4.0f, 1.24f, 2.95f);
                var wallNarrowOk = CheckWallSplitApertureClear(capture, 1.65f, 1.24f, 2.95f);

                capture.Clear();
                var pCur = 0;
                var det = new DetectedDoor { MinX = -0.60f, MaxX = 0.60f, MinZ = -0.08f, MaxZ = 0.08f, MinY = FloorTopY, MaxY = FloorTopY + FullArchitecturalDoorHeightM };
                EmitSingleArchitecturalDoor(ref pCur, Basis.Identity, Vector3.Zero, in det, FloorTopY, swingAjar: true, swingSide: 1f, lowerForCam: false);
                var openDoorClear = pCur >= 6 && !AnyCapturedBoxOverlaps(capture, -0.44f, 0.44f, FloorTopY + 0.05f, FloorTopY + 2.04f, -0.14f, 0.14f);
                _propMesh.VisibleInstanceCount = 0;
                _slabMesh.VisibleInstanceCount = 0;

                var kitCarveOk = CheckKitDoorwayCarveClear();
                var dirCutNoSliverOk = VerifyDirectionalCutawaySelfTest();
                if (!(wallWideOk && wallNarrowOk && openDoorClear && kitCarveOk && dirCutNoSliverOk))
                    GD.Print($"[DOOR_SELFTEST_DIAG] wide={wallWideOk} narrow={wallNarrowOk} openDoor={openDoorClear} kitCarve={kitCarveOk} dirCut={dirCutNoSliverOk}");
                return wallWideOk && wallNarrowOk && openDoorClear && kitCarveOk && dirCutNoSliverOk;
            }
            finally { _selfTestBoxCapture = null; }
        }

        private bool CheckWallSplitApertureClear(List<Transform3D> capture, float len, float doorW, float wallH)
        {
            capture.Clear();
            var cur = 0;
            var half = len * 0.5f;
            EmitWallRunWithCap(ref cur, Basis.Identity, Vector3.Zero, -half, 0f, half, 0f, 0.16f, wallH, Colors.White, new Color(0.28f, 0.30f, 0.34f), doorW);
            var effDoor = MathF.Min(doorW, MathF.Max(0.92f, len - 0.14f));
            var clearHalf = effDoor * 0.45f;
            var apertureClear = !AnyCapturedBoxOverlaps(capture, -clearHalf, clearHalf, FloorTopY + 0.02f, FloorTopY + 2.12f, -0.10f, 0.10f);
            var hasLeft = AnyCapturedBoxOverlaps(capture, -half, -effDoor * 0.5f - 0.01f, FloorTopY + 0.2f, FloorTopY + 1.5f, -0.10f, 0.10f);
            var hasRight = AnyCapturedBoxOverlaps(capture, effDoor * 0.5f + 0.01f, half, FloorTopY + 0.2f, FloorTopY + 1.5f, -0.10f, 0.10f);
            var hasLintel = AnyCapturedBoxOverlaps(capture, -clearHalf, clearHalf, FloorTopY + DoorwayLintelBottomY + 0.05f, FloorTopY + wallH - 0.02f, -0.10f, 0.10f);
            return cur >= 6 && apertureClear && hasLeft && hasRight && hasLintel;
        }

        private static bool AnyCapturedBoxOverlaps(
            List<Transform3D> boxes, float minX, float maxX, float minY, float maxY, float minZ, float maxZ)
        {
            for (var i = 0; i < boxes.Count; i++)
            {
                var xf = boxes[i];
                var b = xf.Basis;
                float hx = (MathF.Abs(b.X.X) + MathF.Abs(b.Y.X) + MathF.Abs(b.Z.X)) * 0.5f;
                float hy = (MathF.Abs(b.X.Y) + MathF.Abs(b.Y.Y) + MathF.Abs(b.Z.Y)) * 0.5f;
                float hz = (MathF.Abs(b.X.Z) + MathF.Abs(b.Y.Z) + MathF.Abs(b.Z.Z)) * 0.5f;
                var o = xf.Origin;
                if (o.X + hx > minX && o.X - hx < maxX && o.Y + hy > minY && o.Y - hy < maxY && o.Z + hz > minZ && o.Z - hz < maxZ)
                    return true;
            }
            return false;
        }

        private bool CheckKitDoorwayCarveClear()
        {
            var savedIdx = ActiveCutawayBuildingIndex;
            var savedDoors = new List<CutawayInteriorDoor>(_activeInteriorDoors);
            try
            {
                ActiveCutawayBuildingIndex = -1; _activeInteriorDoors.Clear();
                _activeInteriorDoors.Add(new CutawayInteriorDoor { Index = 0, LocalX = 0f, LocalZ = 0f, WidthM = 1.24f, AlongX = true, IsOpen = true });
                var src = new ArrayMesh();
                var verts = new Vector3[]
                {
                    new(-3f, 0f, 0f), new(3f, 0f, 0f), new(3f, 3.0f, 0f),
                    new(-3f, 0f, 0f), new(3f, 3.0f, 0f), new(-3f, 3.0f, 0f),
                    new(-0.4f, 0f, 0.30f), new(0.4f, 0f, 0.30f), new(0.4f, 2.0f, 0.30f)
                };
                var arr = new Godot.Collections.Array(); arr.Resize((int)Mesh.ArrayType.Max);
                arr[(int)Mesh.ArrayType.Vertex] = verts;
                src.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);

                var carved = BuildDirectionalCutawayArrayMesh(src, Transform3D.Identity, Vector3.Zero, Basis.Identity, -4f, 4f, -4f, 4f, 0f, ForegroundCutawaySillM, 3.0f, new Vector2(0f, 1f), 12f, Vector2.Zero, false);
                if (carved == null || carved.GetSurfaceCount() == 0) return false;
                var outVerts = carved.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                bool hasLeft = false, hasRight = false, hasLintel = false, hasAdjacentWall = false;
                for (var t = 0; t + 2 < outVerts.Length; t += 3)
                {
                    float cx = (outVerts[t].X + outVerts[t + 1].X + outVerts[t + 2].X) * (1f / 3f);
                    float cy = (outVerts[t].Y + outVerts[t + 1].Y + outVerts[t + 2].Y) * (1f / 3f);
                    float cz = (outVerts[t].Z + outVerts[t + 1].Z + outVerts[t + 2].Z) * (1f / 3f);
                    if (MathF.Abs(cx) < 0.50f && MathF.Abs(cz) < 0.25f && cy > 0.04f && cy < 2.12f) return false;
                    if (MathF.Abs(cz - 0.30f) < 0.05f && cy < 2.0f) hasAdjacentWall = true;
                    if (cx < -0.60f) hasLeft = true;
                    if (cx > 0.60f) hasRight = true;
                    if (MathF.Abs(cx) < 0.55f && cy > 2.18f) hasLintel = true;
                }
                return hasLeft && hasRight && hasLintel && hasAdjacentWall;
            }
            finally
            {
                ActiveCutawayBuildingIndex = savedIdx;
                _activeInteriorDoors.Clear(); _activeInteriorDoors.AddRange(savedDoors);
            }
        }

        internal bool VerifyInteriorFloorElevationSelfTest()
        {
            var savedIdx = ActiveCutawayBuildingIndex;
            var savedOrigin = _activeGroundOrigin; var savedYaw = _activeYawRad;
            var savedW = _activeW; var savedD = _activeD; var savedRelY = _activeFloorDeckRelY;
            var savedHasKit = _hasKitBounds;
            var savedRooms = new List<CutawayRoomInfo>(_activeRooms);
            try
            {
                ActiveCutawayBuildingIndex = 519;
                _activeGroundOrigin = new Vector3(9175f, 170.0f, 2065f);
                _activeYawRad = 0f; _activeW = 10f; _activeD = 8f;
                _activeFloorDeckRelY = FloorTopY; _hasKitBounds = false;
                _activeRooms.Clear();
                _activeRooms.Add(new CutawayRoomInfo { Index = 0, RoomId = "bedroom", MinX = -5f, MaxX = 0f, MinZ = -4f, MaxZ = 4f, IsVisible = true });
                _activeRooms.Add(new CutawayRoomInfo { Index = 1, RoomId = "living", MinX = 0f, MaxX = 5f, MinZ = -4f, MaxZ = 4f, IsVisible = true });

                const float downhillTerrainY = 168.5f;
                var insideOk = TryGetActiveInteriorFloorY(9173.95f, 2067.23f, out var floorY)
                    && floorY >= 170.10f && floorY > downhillTerrainY + 1.5f;
                var outsideFalse = !TryGetActiveInteriorFloorY(9210f, 2095f, out _);
                var roomOk = TryGetActiveRoomIndexAtWorldXZ(9173.0f, 2065.0f, out var r0) && r0 == 0
                    && TryGetActiveRoomIndexAtWorldXZ(9177.0f, 2065.0f, out var r1) && r1 == 1
                    && AreWorldPointsInSameActiveRoom(9173.0f, 2064.0f, 9173.5f, 2066.5f)
                    && !AreWorldPointsInSameActiveRoom(9173.0f, 2065.0f, 9177.0f, 2065.0f);
                return insideOk && outsideFalse && roomOk;
            }
            finally
            {
                ActiveCutawayBuildingIndex = savedIdx;
                _activeGroundOrigin = savedOrigin; _activeYawRad = savedYaw;
                _activeW = savedW; _activeD = savedD; _activeFloorDeckRelY = savedRelY;
                _hasKitBounds = savedHasKit;
                _activeRooms.Clear(); _activeRooms.AddRange(savedRooms);
            }
        }
    }
}
