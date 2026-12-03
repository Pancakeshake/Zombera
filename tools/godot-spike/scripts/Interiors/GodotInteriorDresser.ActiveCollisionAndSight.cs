// GodotInteriorDresser.ActiveCollisionAndSight.cs — Interactive interior doors, 1-to-1 active cutaway
// wall collision segments (exterior + interior partitions + closed doors), and world-space sight-line
// occluder & window portal exposure for GodotTacticalLineOfSightSystem.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private readonly List<WallCollisionSegment> _sightIntWallScratch = new(4);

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
                var isOpen = w.DoorIndex >= 0 && w.DoorIndex < _activeInteriorDoors.Count && _activeInteriorDoors[w.DoorIndex].IsOpen;
                BuildingWallSegmentBuilder.AppendSplitWallSegment(
                    _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s,
                    w.Line.Ax, w.Line.Az, w.Line.Bx, w.Line.Bz,
                    0.5f, intDoorW, BuildingWallSegmentBuilder.InteriorWallHalfThickM, isOpen, outWalls);
            }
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
                var isOpen = w.DoorIndex >= 0 && w.DoorIndex < _activeInteriorDoors.Count && _activeInteriorDoors[w.DoorIndex].IsOpen;
                BuildingWallSegmentBuilder.AppendSplitWallSegment(
                    _activeGroundOrigin.X, _activeGroundOrigin.Z, c, s,
                    w.Line.Ax, w.Line.Az, w.Line.Bx, w.Line.Bz, 0.5f, intDoorW, 0.08f, isOpen, _sightIntWallScratch);
                for (var k = 0; k < _sightIntWallScratch.Count; k++)
                    if (!_sightIntWallScratch[k].IsDoorwayOpen)
                        dst.Add(new SightBlockerSegment(new Vector2(_sightIntWallScratch[k].Ax, _sightIntWallScratch[k].Az), new Vector2(_sightIntWallScratch[k].Bx, _sightIntWallScratch[k].Bz), false));
            }
        }
    }
}
