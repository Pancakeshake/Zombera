// GodotInteriorDresser.LayoutGuards.cs — Architectural furniture layout guards (Note #4):
// Enforces explicit 1.45 m x 1.45 m door clearance boxes on EVERY exterior & interior door,
// 1.10 m wide walkway corridors from every door to its room center + hallway spines,
// solid non-door wall snapping for wall furniture facing inward, and >= 0.95 m clear perimeter
// walk margin around centered tables/rugs.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static Vector2 DirectionalTestSurfaceKey(Vector3 point) =>
            MathF.Abs(point.Z) < 2f ? new(1, 2) : new(2, 1.125f);

        private static bool HasDirectionalTestSurfaceKeys(Mesh cut)
        {
            if (cut.GetSurfaceCount() == 0) return false;
            var arrays = cut.SurfaceGetArrays(0);
            var vertices = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var keys = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            if (keys.Length == 0 || keys.Length != vertices.Length) return false;
            for (int i = 0; i < keys.Length; i++)
                if (keys[i] != DirectionalTestSurfaceKey(vertices[i])) return false;
            return true;
        }

        private const float DoorClearanceHalfM = 0.725f;          // 1.45 m x 1.45 m centered on every door
        private const float WalkwayCorridorHalfWidthM = 0.55f;    // 1.10 m wide walkway spine
        private const float CenterPropMinPerimeterMarginM = 0.95f;
        private const float WallFlushGapM = 0.18f;

        private readonly List<(float MinX, float MaxX, float MinZ, float MaxZ)> _doorClearanceBoxes = new(24);
        private readonly List<(float Ax, float Az, float Bx, float Bz, float HalfW)> _walkwayCorridors = new(48);

        internal int LastDoorClearanceViolations { get; private set; }
        internal int ActiveDoorClearanceCount => _doorClearanceBoxes.Count;

        private void BuildWalkwayAndDoorClearanceZones(Vector3 groundOrigin, Basis invRot, float w, float d)
        {
            _doorClearanceBoxes.Clear();
            _walkwayCorridors.Clear();
            LastDoorClearanceViolations = 0;

            float minX = _hasKitBounds ? _kitMinX : -w * 0.5f, maxX = _hasKitBounds ? _kitMaxX : w * 0.5f;
            float minZ = _hasKitBounds ? _kitMinZ : -d * 0.5f, maxZ = _hasKitBounds ? _kitMaxZ : d * 0.5f;
            float midX = 0.5f * (minX + maxX);

            if (_selectedUpper == null && _host?.EnterableBuildings != null && ActiveCutawayBuildingIndex >= 0
                && _host.EnterableBuildings.TryGetActiveProxy(ActiveCutawayBuildingIndex, out var proxy))
            {
                for (var i = 0; i < proxy.Doors.Count; i++)
                {
                    var loc = invRot * (proxy.Doors[i].WorldPos - groundOrigin);
                    AddUniqueDoorClearance(loc.X, loc.Z);
                }
            }
            if (_authoredKitId.Length > 0)
            {
                foreach (var anchor in _authoredEntrances) AddUniqueDoorClearance(anchor.X, anchor.Y);
                foreach (var link in _authoredPassages) AddUniqueDoorClearance(link.Anchor.X, link.Anchor.Y);
            }
            else
            {
                AddUniqueDoorClearance(midX, minZ);
                if (d >= 7.5f) AddUniqueDoorClearance(midX, maxZ);
            }

            for (var i = 0; i < _activeInteriorDoors.Count; i++)
                AddUniqueDoorClearance(_activeInteriorDoors[i].LocalX, _activeInteriorDoors[i].LocalZ);
            for (var i = 0; i < _detectedDoors.Count; i++)
                AddUniqueDoorClearance(_detectedDoors[i].CenterX, _detectedDoors[i].CenterZ);

            foreach (var rect in _stairClearances) _doorClearanceBoxes.Add((rect.Position.X, rect.End.X, rect.Position.Y, rect.End.Y));
            BuildRoomWalkwayCorridors();
        }

        private void AddUniqueDoorClearance(float dx, float dz)
        {
            for (var i = 0; i < _doorClearanceBoxes.Count; i++)
            {
                var b = _doorClearanceBoxes[i];
                float bx = 0.5f * (b.MinX + b.MaxX), bz = 0.5f * (b.MinZ + b.MaxZ);
                if ((bx - dx) * (bx - dx) + (bz - dz) * (bz - dz) < 0.36f) return;
            }
            _doorClearanceBoxes.Add((dx - DoorClearanceHalfM, dx + DoorClearanceHalfM, dz - DoorClearanceHalfM, dz + DoorClearanceHalfM));
        }

        private void BuildRoomWalkwayCorridors()
        {
            if (_hasAuthoredPassages) { BuildAuthoredRoomWalkways(); return; }
            for (var r = 0; r < _activeRooms.Count; r++)
            {
                var rm = _activeRooms[r];
                var isHall = string.Equals(rm.Role, "Hallway", StringComparison.OrdinalIgnoreCase)
                    || (rm.RoomId != null && (rm.RoomId.Contains("hall", StringComparison.OrdinalIgnoreCase) || rm.RoomId.Contains("corr", StringComparison.OrdinalIgnoreCase)));
                if (isHall)
                {
                    if (rm.Width >= rm.Depth) _walkwayCorridors.Add((rm.MinX, rm.CenterZ, rm.MaxX, rm.CenterZ, WalkwayCorridorHalfWidthM));
                    else _walkwayCorridors.Add((rm.CenterX, rm.MinZ, rm.CenterX, rm.MaxZ, WalkwayCorridorHalfWidthM));
                }
                for (var i = 0; i < _doorClearanceBoxes.Count; i++)
                {
                    var d = _doorClearanceBoxes[i];
                    float dx = 0.5f * (d.MinX + d.MaxX), dz = 0.5f * (d.MinZ + d.MaxZ);
                    if (!rm.Contains(dx, dz, 0.78f)) continue;
                    if ((dx - rm.CenterX) * (dx - rm.CenterX) + (dz - rm.CenterZ) * (dz - rm.CenterZ) > 0.04f)
                        _walkwayCorridors.Add((dx, dz, rm.CenterX, rm.CenterZ, WalkwayCorridorHalfWidthM));
                }
            }
        }

        private bool OverlapsAnyDoorClearance(float cx, float cz, float halfW, float halfD)
        {
            float a0x = cx - halfW, a1x = cx + halfW, a0z = cz - halfD, a1z = cz + halfD;
            for (var i = 0; i < _doorClearanceBoxes.Count; i++)
            {
                var b = _doorClearanceBoxes[i];
                if (a0x < b.MaxX && a1x > b.MinX && a0z < b.MaxZ && a1z > b.MinZ) return true;
            }
            return false;
        }

        private bool OverlapsAnyWalkwayCorridor(float cx, float cz, float halfW, float halfD)
        {
            for (var i = 0; i < _walkwayCorridors.Count; i++)
            {
                var c = _walkwayCorridors[i];
                var closest = ClosestPointOnSegXZ(new Vector2(cx, cz), new Vector2(c.Ax, c.Az), new Vector2(c.Bx, c.Bz));
                var clampedX = Math.Clamp(closest.X, cx - halfW, cx + halfW);
                var clampedZ = Math.Clamp(closest.Y, cz - halfD, cz + halfD);
                float dx = closest.X - clampedX, dz = closest.Y - clampedZ;
                if (dx * dx + dz * dz < c.HalfW * c.HalfW) return true;
            }
            return false;
        }

        private bool IsInHallwayRoom(float lx, float lz)
        {
            var idx = FindRoomContainingLocalXZ(lx, lz, 0.05f);
            if (idx < 0) return false;
            var rm = _activeRooms[idx];
            return string.Equals(rm.Role, "Hallway", StringComparison.OrdinalIgnoreCase)
                || (rm.RoomId != null && (rm.RoomId.Contains("hall", StringComparison.OrdinalIgnoreCase) || rm.RoomId.Contains("corr", StringComparison.OrdinalIgnoreCase)));
        }

        private bool ViolatesDoorOrWalkway(float cx, float cz, float halfW, float halfD, bool allowCenterCorridor = false)
        {
            if (OverlapsAnyDoorClearance(cx, cz, halfW, halfD)) return true;
            if (!allowCenterCorridor && OverlapsAnyWalkwayCorridor(cx, cz, halfW, halfD)) return true;
            return false;
        }

        private bool TrySnapWallFurnitureToSolidWall(
            float rCx, float rCz, float rw, float rd, float itemW, float itemD,
            float bMinX, float bMaxX, float bMinZ, float bMaxZ, int preferredWall,
            out float placedX, out float placedZ, out float inwardYawDeg, out float extX, out float extZ)
        {
            placedX = rCx; placedZ = rCz; inwardYawDeg = 0f; extX = itemW * 0.5f; extZ = itemD * 0.5f;
            float rMinX = MathF.Max(rCx - rw * 0.5f + WallFlushGapM, bMinX);
            float rMaxX = MathF.Min(rCx + rw * 0.5f - WallFlushGapM, bMaxX);
            float rMinZ = MathF.Max(rCz - rd * 0.5f + WallFlushGapM, bMinZ);
            float rMaxZ = MathF.Min(rCz + rd * 0.5f - WallFlushGapM, bMaxZ);
            if (rMaxX - rMinX < 0.5f || rMaxZ - rMinZ < 0.5f) return false;

            var bestScore = float.MinValue;
            var found = false;
            Span<float> fracs = stackalloc float[] { 0.50f, 0.25f, 0.75f };

            for (var wall = 0; wall < 4; wall++)
            {
                var alongX = wall < 2; // 0: North (-Z, face +Z=0), 1: South (+Z, face -Z=180), 2: West (-X, face +X=90), 3: East (+X, face -X=270)
                float ex = alongX ? itemW * 0.5f : itemD * 0.5f;
                float ez = alongX ? itemD * 0.5f : itemW * 0.5f;
                float spanMin = alongX ? rMinX + ex : rMinZ + ez;
                float spanMax = alongX ? rMaxX - ex : rMaxZ - ez;
                if (spanMin > spanMax) continue;

                var fixedCoord = wall switch
                {
                    0 => rMinZ + ez,
                    1 => rMaxZ - ez,
                    2 => rMinX + ex,
                    _ => rMaxX - ex
                };
                var yaw = wall switch { 0 => 0f, 1 => 180f, 2 => 90f, _ => 270f };
                var wallHasDoor = DoesRoomWallHaveDoor(wall, rMinX, rMaxX, rMinZ, rMaxZ);

                for (var fi = 0; fi < fracs.Length; fi++)
                {
                    var alongCoord = Mathf.Lerp(spanMin, spanMax, fracs[fi]);
                    float cx = alongX ? alongCoord : fixedCoord;
                    float cz = alongX ? fixedCoord : alongCoord;
                    if (!TryFitPropInsideFloor(ref cx, ref cz, ex, ez, rCx, rCz, rMinX, rMaxX, rMinZ, rMaxZ, 0.25f)) continue;
                    if (ViolatesDoorOrWalkway(cx, cz, ex, ez, allowCenterCorridor: false)) continue;
                    if (OverlapsAnyOccupied(cx, cz, ex, ez, 0.14f)) continue;

                    var score = (wallHasDoor ? 0f : 10f) + (wall == preferredWall ? 4f : 0f) + (fi == 0 ? 1.5f : 0f) + (spanMax - spanMin) * 0.25f;
                    if (score > bestScore)
                    {
                        bestScore = score; found = true;
                        placedX = cx; placedZ = cz; inwardYawDeg = yaw; extX = ex; extZ = ez;
                    }
                }
            }
            return found;
        }

        private bool DoesRoomWallHaveDoor(int wall, float rMinX, float rMaxX, float rMinZ, float rMaxZ)
        {
            const float tol = 0.72f;
            for (var i = 0; i < _doorClearanceBoxes.Count; i++)
            {
                var d = _doorClearanceBoxes[i];
                float dx = 0.5f * (d.MinX + d.MaxX), dz = 0.5f * (d.MinZ + d.MaxZ);
                var hit = wall switch
                {
                    0 => MathF.Abs(dz - rMinZ) <= tol && dx >= rMinX - tol && dx <= rMaxX + tol,
                    1 => MathF.Abs(dz - rMaxZ) <= tol && dx >= rMinX - tol && dx <= rMaxX + tol,
                    2 => MathF.Abs(dx - rMinX) <= tol && dz >= rMinZ - tol && dz <= rMaxZ + tol,
                    _ => MathF.Abs(dx - rMaxX) <= tol && dz >= rMinZ - tol && dz <= rMaxZ + tol
                };
                if (hit) return true;
            }
            return false;
        }

        private bool TryPlaceCenterRoomItem(
            float rCx, float rCz, float rw, float rd, float desiredW, float desiredD,
            float bMinX, float bMaxX, float bMinZ, float bMaxZ,
            out float placedW, out float placedD)
        {
            var maxAllowW = rw - CenterPropMinPerimeterMarginM * 2f;
            var maxAllowD = rd - CenterPropMinPerimeterMarginM * 2f;
            placedW = MathF.Min(desiredW, maxAllowW);
            placedD = MathF.Min(desiredD, maxAllowD);
            if (placedW < 0.58f || placedD < 0.46f) return false;

            float x = rCx, z = rCz;
            float rMinX = MathF.Max(rCx - rw * 0.5f + CenterPropMinPerimeterMarginM, bMinX);
            float rMaxX = MathF.Min(rCx + rw * 0.5f - CenterPropMinPerimeterMarginM, bMaxX);
            float rMinZ = MathF.Max(rCz - rd * 0.5f + CenterPropMinPerimeterMarginM, bMinZ);
            float rMaxZ = MathF.Min(rCz + rd * 0.5f - CenterPropMinPerimeterMarginM, bMaxZ);
            if (rMaxX - rMinX < placedW || rMaxZ - rMinZ < placedD) return false;
            if (!TryFitPropInsideFloor(ref x, ref z, placedW * 0.5f, placedD * 0.5f, rCx, rCz, rMinX, rMaxX, rMinZ, rMaxZ, 0.20f)) return false;
            if (OverlapsAnyDoorClearance(x, z, placedW * 0.5f, placedD * 0.5f)) return false;
            return !OverlapsAnyOccupied(x, z, placedW * 0.5f, placedD * 0.5f, 0.14f);
        }

        private int AuditPlacedDoorClearanceViolations()
        {
            var hits = 0;
            for (var i = 0; i < _occupiedBoxes.Count; i++)
            {
                var a = _occupiedBoxes[i];
                for (var j = 0; j < _doorClearanceBoxes.Count; j++)
                {
                    var d = _doorClearanceBoxes[j];
                    if (a.MinX + 0.02f < d.MaxX && a.MaxX - 0.02f > d.MinX && a.MinZ + 0.02f < d.MaxZ && a.MaxZ - 0.02f > d.MinZ)
                    { hits++; break; }
                }
            }
            LastDoorClearanceViolations = hits;
            return hits;
        }

        private bool TryEmitWallSnappedRealProp(
            string propKey, Basis bRot, Vector3 origin, float baseY, Vector3 maxSize,
            float cx, float cz, float rw, float rd, float maxX, float maxZ, int prefWall,
            out float px, out float pz, out float yawDeg)
        {
            px = cx; pz = cz; yawDeg = 0f;
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            if (!TrySnapWallFurnitureToSolidWall(cx, cz, rw, rd, maxSize.X, maxSize.Z, bMinX, bMaxX, bMinZ, bMaxZ, prefWall, out px, out pz, out yawDeg, out _, out _))
                return false;
            return TryEmitRealPropInRoom(propKey, bRot, origin, px, baseY, pz, yawDeg, maxSize, cx, cz, rw, rd, maxX, maxZ);
        }

        internal bool RunHouseWalkwayAndFogAudit(out bool roomFogOk, out bool walkwayClearOk)
        {
            roomFogOk = false; walkwayClearOk = false;
            if (_loader == null || _propMesh == null || _slabMesh == null) return false;
            var houseOk = ProbeArchetypeFurnishing("house-two-storey", 11.0f, 9.5f, 0.35f, true, out _, out _, out _, out _, out _, out var doorClips);
            walkwayClearOk = houseOk && doorClips == 0;
            roomFogOk = VerifyRoomVisibilitySelfTest();
            ClearRoomVisibilityState();
            _activeProps.Clear(); _activeSockets.Clear(); _occupiedBoxes.Clear(); _ignoreRoomVisibilityForAudit = false;
            _placedFootprintCount = 0; _hasKitBounds = false; _kitFloorTris.Clear(); _activeBuildingIsResidential = false;
            _propMesh.VisibleInstanceCount = 0; _slabMesh.VisibleInstanceCount = 0; ClearRealPropsVisible();
            return roomFogOk && walkwayClearOk;
        }

        private bool VerifyRoomVisibilitySelfTest()
        {
            if (_activeRooms.Count < 2 || _activeInteriorDoors.Count == 0) return false;
            _ignoreRoomVisibilityForAudit = false;
            for (var i = 0; i < _activeInteriorDoors.Count; i++) { var d = _activeInteriorDoors[i]; d.IsOpen = false; _activeInteriorDoors[i] = d; }
            var door0 = _activeInteriorDoors[0];
            var rA = _activeRooms[door0.RoomA];
            RecomputeRoomVisibilityFromObserverLocal(new Vector2(rA.CenterX, rA.CenterZ), Vector3.Zero, null);
            var closedShroudsOther = _activeRooms[door0.RoomA].IsVisible && !_activeRooms[door0.RoomB].IsVisible;
            door0.IsOpen = true; _activeInteriorDoors[0] = door0;
            RecomputeRoomVisibilityFromObserverLocal(new Vector2(rA.CenterX, rA.CenterZ), Vector3.Zero, null);
            var openRevealsOther = _activeRooms[door0.RoomA].IsVisible && _activeRooms[door0.RoomB].IsVisible;
            return closedShroudsOther && openRevealsOther;
        }

        private void RunCutawayFurnishingSelfTest()
        {
            if (_loader == null || _propMesh == null || _slabMesh == null) return;
            var houseOk = ProbeArchetypeFurnishing("house-two-storey", 11.0f, 9.5f, 0.72f, true, out var houseCount, out var houseOverlaps, out var houseRetail, out var houseTallGrid, out var houseWallClips, out var houseDoorClips);
            var shopOk = ProbeArchetypeFurnishing("corner-shop", 13.0f, 11.0f, 0.35f, false, out var shopCount, out var shopOverlaps, out _, out _, out var shopWallClips, out var shopDoorClips);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            ProbeArchetypeFurnishing("house-two-storey", 11.0f, 9.5f, 0.72f, true, out _, out _, out _, out _, out _, out _);
            sw.Stop();
            var warmMs = sw.Elapsed.TotalMilliseconds;
            var roomFogOk = VerifyRoomVisibilitySelfTest();
            ClearRoomVisibilityState();
            _activeProps.Clear(); _activeSockets.Clear(); _occupiedBoxes.Clear(); _ignoreRoomVisibilityForAudit = false;
            _placedFootprintCount = 0; _hasKitBounds = false; _kitFloorTris.Clear(); _activeBuildingIsResidential = false;
            _propMesh.VisibleInstanceCount = 0; _slabMesh.VisibleInstanceCount = 0; ClearRealPropsVisible();

            var dirCutOk = VerifyDirectionalCutawaySelfTest();
            var walkwayClearOk = houseDoorClips == 0 && shopDoorClips == 0;
            var pass = houseOk && shopOk && dirCutOk && roomFogOk && walkwayClearOk && houseRetail == 0 && houseTallGrid == 0 && houseWallClips == 0 && shopWallClips == 0 && warmMs < 15.0;
            GD.Print($"[Interiors] CutawaySelfTest={(pass ? "PASS" : "FAIL")} HouseProps={houseCount} ShopProps={shopCount} HouseRetailProps={houseRetail} HouseTallGridProps={houseTallGrid} WallClipViolations={houseWallClips + shopWallClips} Overlaps={houseOverlaps + shopOverlaps} DirCutOk={dirCutOk} RoomFogOk={roomFogOk} WalkwayClearOk={walkwayClearOk} CutawayWarmMs={warmMs:F2}");
            if (!pass)
                GD.PushError($"[Interiors] CutawaySelfTest FAILED: house={houseCount} (ov={houseOverlaps},retail={houseRetail},grid={houseTallGrid},clips={houseWallClips},doorClips={houseDoorClips}) shop={shopCount} (ov={shopOverlaps},clips={shopWallClips},doorClips={shopDoorClips}) dirCut={dirCutOk} roomFog={roomFogOk} warmMs={warmMs:F2}");
        }

        private bool ProbeArchetypeFurnishing(
            string archetype, float w, float d, float yawRad, bool expectNoRetail,
            out int propCount, out int overlaps, out int retailProps, out int tallGridProps, out int wallClips, out int doorClips)
        {
            propCount = 0; overlaps = 0; retailProps = 0; tallGridProps = 0; wallClips = 0; doorClips = 0;
            if (!_loader.Blueprints.TryGetValue(archetype, out var bp)) return false;
            if (expectNoRetail && IsRetailArchetype(bp.BuildingId)) return false;
            _activeProps.Clear(); _activeSockets.Clear(); _ignoreRoomVisibilityForAudit = true;
            _hasKitBounds = false; _kitFloorTris.Clear(); _activeFloorDeckRelY = FloorTopY;
            _activeBuildingIsResidential = IsResidentialBuilding(bp.BuildingId, "");
            var rects = BuildRoomRectsForBuilding(null, bp.BuildingId, w, d, out var centerXZ, out var storeyH);
            BuildActiveRoomGraph(-1, Vector3.Zero, yawRad, w, d, storeyH, rects, centerXZ, bp.BuildingId, null);
            _loader.ResolveBuilding(bp, -1, new Vector3(0f, FloorTopY, 0f), yawRad, storeyH, rects, centerXZ, _activeProps, _activeSockets);
            var invRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));
            var bRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            UploadActiveRealAndFallbackProps(Vector3.Zero, invRot, bRot, w, d, w * 0.5f - 0.36f, d * 0.5f - 0.36f, rects, centerXZ, bp.BuildingId);
            propCount = _occupiedBoxes.Count;
            overlaps = CountOccupiedOverlaps();
            doorClips = AuditPlacedDoorClearanceViolations();
            retailProps = _lastHouseRetailPropsEmitted;
            tallGridProps = _lastHouseTallGridPropsEmitted;
            wallClips = _lastWallClipViolations;
            return propCount >= 6 && overlaps == 0 && doorClips == 0 && (!expectNoRetail || (retailProps == 0 && tallGridProps == 0)) && wallClips == 0;
        }

        private int CountOccupiedOverlaps()
        {
            var hits = 0;
            for (var i = 0; i < _occupiedBoxes.Count; i++)
            {
                var a = _occupiedBoxes[i];
                for (var j = i + 1; j < _occupiedBoxes.Count; j++)
                {
                    var b = _occupiedBoxes[j];
                    if (a.MinX + 0.02f < b.MaxX && a.MaxX - 0.02f > b.MinX && a.MinZ + 0.02f < b.MaxZ && a.MaxZ - 0.02f > b.MinZ) hits++;
                }
            }
            return hits;
        }
    }
}
