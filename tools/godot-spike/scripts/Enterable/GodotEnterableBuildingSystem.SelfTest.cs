// GodotEnterableBuildingSystem.SelfTest.cs — Persistence snapshots & headless self-test
// for Milestone G31 seamless enterable streamed buildings.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotEnterableBuildingSystem
    {
        public EnterableBuildingsSelfTestResult RunHeadlessSelfTest()
        {
            var buildings = _host?.WorldScene?.Buildings;
            if (buildings == null || buildings.Count == 0)
                return new EnterableBuildingsSelfTestResult(false, 0, false, false, false, false, false);

            var probeIdx = FindSelfTestBuildingIndex(buildings);
            var b = buildings[probeIdx];
            var by = _host.WorldScene.Terrain?.Sample(b.X, b.Z) ?? 0f;
            var insidePos = new Vector3(b.X, by, b.Z);

            RefreshProximity(insidePos);
            UpdateDoorAnimations(0.10f);
            var hasProxy = _activeByIdx.TryGetValue(probeIdx, out var proxy) && _activeList.Count <= MaxActiveProxies;
            var cutawayOk = hasProxy && proxy.RoofCutawayActive && proxy.CutawayBlend > 0.25f && proxy.InteriorLootSeeded;

            var doorStatesOk = false;
            var barricadeOk = false;
            var planksOk = false;
            if (hasProxy && proxy.Doors.Count > 0)
            {
                var d = proxy.Doors[0];
                d.State = EnterableDoorState.Closed; d.PlankCount = 0; d.Hp = 100f; d.CurrentAngleRad = 0f;
                _visuals.SyncProxies(_activeList, hasKitWorld: true);
                var kitNoDupFrameOk = _visuals.LastFrameCount == 0;
                InteractDoor(proxy, d, false, out _); var opened = d.State == EnterableDoorState.Open;
                InteractDoor(proxy, d, false, out _); var closed = d.State == EnterableDoorState.Closed;
                InteractDoor(proxy, d, true, out _); var locked = d.State == EnterableDoorState.Locked;
                InteractDoor(proxy, d, false, out _); InteractDoor(proxy, d, false, out _);
                var unlocked = d.State == EnterableDoorState.Closed;
                doorStatesOk = kitNoDupFrameOk && opened && closed && locked && unlocked;

                InteractDoor(proxy, d, true, out _); // Lock
                for (var k = 0; k < 4; k++) InteractDoor(proxy, d, true, out _); // 4 planks
                var fullBarricade = d.State == EnterableDoorState.Barricaded && d.PlankCount == 4;
                _visuals.SyncProxies(_activeList);
                planksOk = _visuals.LastPlankDetailCount >= 14; // 4 planks * 3 (board + 2 nails) + diagonal brace + nail
                var breached = false;
                for (var h = 0; h < 6 && !breached; h++) ApplyZombieDamageToDoor(proxy, d, 65f, out breached);
                barricadeOk = fullBarricade && breached && d.PlankCount == 0 && d.State == EnterableDoorState.Broken;
            }

            var windowSmashOk = false;
            var shardBurstOk = false;
            if (hasProxy && proxy.Windows.Count > 0)
            {
                var w = proxy.Windows[0];
                var preNoise = _noiseEventsEmitted;
                var preShards = _visuals.TotalShardsSpawned;
                SmashWindow(proxy, w, out _);
                _visuals.TickEffects(0.05f);
                shardBurstOk = _visuals.TotalShardsSpawned >= preShards + 18 && _visuals.ActiveShardCount >= 18;
                var smashed = w.State == EnterableWindowState.Smashed && w.GlassShardDanger && _noiseEventsEmitted > preNoise;
                InteractWindow(proxy, w, true, out _);
                windowSmashOk = smashed && w.State == EnterableWindowState.Barricaded && !w.GlassShardDanger && w.PlankCount == 1;
            }

            // W11-C2 + Red-Pen Notes #3/#4/#5: bedroom spawn, open-doorway pass-through, solid wall & closed-door blocking,
            // room fog-of-war shroud behind closed doors, and zero furniture overlapping door clearance zones.
            var interiorSpawnOk = false;
            var doorwayGapOk = false;
            var wallBlockOk = false;
            var doorPassOk = false;
            var roomFogOk = false;
            var walkwayClearOk = false;
            var doorOpeningClearOk = false;
            var interiorFloorElevationOk = false;
            var sightWindowSealOk = true;
            if (hasProxy && proxy.Doors.Count > 0)
            {
                interiorSpawnOk = TryResolveInteriorBedroomSpawn(probeIdx, out var bedSpawn, out var clearM)
                    && clearM >= 1.8f && proxy.ContainsXZ(new Vector2(bedSpawn.X, bedSpawn.Z), -1.8f);

                wallBlockOk = VerifyWallAndClosedDoorBlockingSelfTest(b, proxy);
                doorPassOk = VerifyOpenDoorwayPassageSelfTest(b, proxy, out doorwayGapOk);
                sightWindowSealOk = VerifySightBlockersSelfTest(proxy);
            }

            if (_host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser)
            {
                dresser.RunHouseWalkwayAndFogAudit(out roomFogOk, out walkwayClearOk);
                doorOpeningClearOk = dresser.VerifyDoorOpeningClearSelfTest();
                interiorFloorElevationOk = dresser.VerifyInteriorFloorElevationSelfTest();
            }
            else { roomFogOk = true; walkwayClearOk = true; doorOpeningClearOk = true; interiorFloorElevationOk = true; }

            RefreshProximity(insidePos + new Vector3(120f, 0f, 120f));
            var evictOk = _activeList.Count == 0 && ActiveCutawayCount == 0;
            _persisted.Remove(probeIdx);
            _visuals.ResetEffects();
            _visuals.SyncProxies(_activeList);

            var ok = cutawayOk && doorStatesOk && barricadeOk && windowSmashOk && evictOk && planksOk && shardBurstOk
                && interiorSpawnOk && doorwayGapOk && wallBlockOk && doorPassOk && roomFogOk && walkwayClearOk
                && sightWindowSealOk && doorOpeningClearOk && interiorFloorElevationOk;
            return new EnterableBuildingsSelfTestResult(
                ok, buildings.Count, cutawayOk, doorStatesOk, barricadeOk, windowSmashOk, evictOk, planksOk, shardBurstOk,
                wallBlockOk, doorPassOk, roomFogOk, walkwayClearOk, doorOpeningClearOk, interiorFloorElevationOk);
        }

        private bool VerifyWallAndClosedDoorBlockingSelfTest(WorldSimBuildingMeta b, EnterableBuildingProxy proxy)
        {
            var fd = proxy.Doors[0];
            fd.State = EnterableDoorState.Closed; fd.TargetAngleRad = 0f;
            _passGapScratch.Clear();
            BuildingWallSegmentBuilder.AppendExteriorWallsForBuilding(b, proxy, _passGapScratch);

            // 1. Solid +X exterior wall must block a 2.4 m step straight across it (zero tunneling!).
            var hw = proxy.WidthM * 0.5f; var hd = proxy.DepthM * 0.5f;
            var startSide = proxy.LocalToWorld(new Vector3(hw - 0.65f, 0f, 0f));
            var goalSide = proxy.LocalToWorld(new Vector3(hw + 1.75f, 0f, 0f));
            var resSide = ResolveSweptMovementAgainstWalls(new Vector2(startSide.X, startSide.Z), new Vector2(goalSide.X, goalSide.Z), 0.42f, _passGapScratch);
            var sideLocal = proxy.WorldToLocal(new Vector3(resSide.X, proxy.Origin.Y, resSide.Y));
            var sideWallBlocked = sideLocal.X < hw - 0.20f;

            // 2. Closed front door must block walking straight out through it.
            var startDoor = proxy.LocalToWorld(new Vector3(0f, 0f, -hd + 0.65f));
            var goalDoor = proxy.LocalToWorld(new Vector3(0f, 0f, -hd - 1.75f));
            var resDoor = ResolveSweptMovementAgainstWalls(new Vector2(startDoor.X, startDoor.Z), new Vector2(goalDoor.X, goalDoor.Z), 0.42f, _passGapScratch);
            var doorLocal = proxy.WorldToLocal(new Vector3(resDoor.X, proxy.Origin.Y, resDoor.Y));
            var closedExtBlocked = doorLocal.Z > -hd + 0.20f;

            // 3. Closed interior partition door must block crossing into the next room.
            var partWalls = new List<WallCollisionSegment>(4);
            BuildingWallSegmentBuilder.AppendSplitWallSegment(0f, 0f, 1f, 0f, 0f, -3f, 0f, 3f, 0.5f, 1.24f, 0.09f, false, partWalls);
            var resInt = ResolveSweptMovementAgainstWalls(new Vector2(-0.75f, 0f), new Vector2(1.40f, 0f), 0.42f, partWalls);
            var closedIntBlocked = resInt.X < -0.20f;

            return sideWallBlocked && closedExtBlocked && closedIntBlocked;
        }

        private bool VerifyOpenDoorwayPassageSelfTest(WorldSimBuildingMeta b, EnterableBuildingProxy proxy, out bool doorwayGapOk)
        {
            var fd = proxy.Doors[0];
            fd.State = EnterableDoorState.Open; fd.TargetAngleRad = OpenDoorAngleRad;
            _passGapScratch.Clear();
            BuildingWallSegmentBuilder.AppendExteriorWallsForBuilding(b, proxy, _passGapScratch);
            WidenOpenDoorways(proxy, 0, _passGapScratch);
            var minGap = float.MaxValue;
            for (var i = 0; i < _passGapScratch.Count; i++)
            {
                var s = _passGapScratch[i];
                if (s.IsDoorwayOpen) continue;
                var g = DistPointToSeg(fd.WorldPos.X, fd.WorldPos.Z, s);
                if (g < minGap) minGap = g;
            }
            doorwayGapOk = minGap >= 0.69f;

            var hd = proxy.DepthM * 0.5f;
            var startDoor = proxy.LocalToWorld(new Vector3(0f, 0f, -hd + 0.70f));
            var goalDoor = proxy.LocalToWorld(new Vector3(0f, 0f, -hd - 1.35f));
            var resDoor = ResolveSweptMovementAgainstWalls(new Vector2(startDoor.X, startDoor.Z), new Vector2(goalDoor.X, goalDoor.Z), 0.42f, _passGapScratch);
            var doorLocal = proxy.WorldToLocal(new Vector3(resDoor.X, proxy.Origin.Y, resDoor.Y));
            var openExtPassed = doorLocal.Z < -hd - 0.85f;

            var partWalls = new List<WallCollisionSegment>(4);
            BuildingWallSegmentBuilder.AppendSplitWallSegment(0f, 0f, 1f, 0f, 0f, -3f, 0f, 3f, 0.5f, 1.24f, 0.09f, true, partWalls);
            var resInt = ResolveSweptMovementAgainstWalls(new Vector2(-0.75f, 0f), new Vector2(1.20f, 0f), 0.42f, partWalls);
            var openIntPassed = resInt.X > 0.75f;
            return doorwayGapOk && openExtPassed && openIntPassed;
        }

        private bool VerifySightBlockersSelfTest(EnterableBuildingProxy proxy)
        {
            InvalidateSightBlockers();
            var buf = new List<SightBlockerSegment>(32);
            CollectSightBlockers(buf);
            if (buf.Count == 0 && proxy != null)
                AppendProxyExteriorSightBlockers(proxy, -proxy.WidthM * 0.5f, proxy.WidthM * 0.5f, -proxy.DepthM * 0.5f, proxy.DepthM * 0.5f, proxy.Origin, proxy.YawRad, buf);
            if (proxy == null || buf.Count == 0) return buf.Count > 0;
            // Verify windowless back wall (+Z) emits zero IsWindow=true portals.
            var invRot = Basis.FromEuler(new Vector3(0f, -proxy.YawRad, 0f));
            var backZ = proxy.DepthM * 0.5f;
            for (var i = 0; i < buf.Count; i++)
            {
                if (!buf[i].IsWindow) continue;
                var mid = 0.5f * (buf[i].A + buf[i].B);
                var loc = invRot * (new Vector3(mid.X, proxy.Origin.Y, mid.Y) - proxy.Origin);
                if (MathF.Abs(loc.Z - backZ) < 0.25f) return false;
            }
            return true;
        }

        // W11-C2: a grounded interior point in a bedroom corner, kept >= InteriorSpawnWallClearM clear of exterior walls
        // and elevated to the building's interior floor top surface (fixes Red-Pen 051409 on sloped hillside houses).
        public bool TryResolveInteriorBedroomSpawn(int buildingIndex, out Vector3 pos, out float clearanceM)
        {
            pos = Vector3.Zero; clearanceM = 0f;
            if (!TryGetResolvedBuildingBounds(buildingIndex, out var kb)) return false;
            float lx = MathF.Max(0f, kb.WidthM * 0.5f - InteriorSpawnWallClearM) * 0.6f;
            float lz = MathF.Max(0f, kb.DepthM * 0.5f - InteriorSpawnWallClearM) * 0.6f;
            float cos = MathF.Cos(kb.YawRad), sin = MathF.Sin(kb.YawRad);
            float wx = kb.Origin.X + cos * lx + sin * lz, wz = kb.Origin.Z - sin * lx + cos * lz;
            var terrainY = _host?.WorldScene?.Terrain?.Sample(wx, wz) ?? kb.Origin.Y;
            var floorY = MathF.Max(terrainY, kb.Origin.Y + GodotInteriorDresser.DefaultInteriorFloorTopY);
            if (_host?.Subsystems?.InteriorSystem is GodotInteriorDresser dresser
                && dresser.TryGetActiveInteriorFloorY(wx, wz, out var activeFloorY))
                floorY = MathF.Max(terrainY, activeFloorY);
            pos = new Vector3(wx, floorY, wz);
            clearanceM = MathF.Min(kb.WidthM * 0.5f - lx, kb.DepthM * 0.5f - lz);
            return true;
        }

        // W11-C2: an open (or broken) door carves a >= 1.44 m gap by pulling the flanking exterior wall
        // endpoints clear of the door centre, so the player can walk straight in and out.
        internal void WidenOpenDoorways(EnterableBuildingProxy proxy, int firstSeg, List<WallCollisionSegment> walls)
        {
            for (var k = 0; k < proxy.Doors.Count; k++)
            {
                var dr = proxy.Doors[k];
                if (dr.State != EnterableDoorState.Open && dr.State != EnterableDoorState.Broken) continue;
                for (var i = firstSeg; i < walls.Count; i++)
                    if (!walls[i].IsDoorwayOpen) walls[i] = TrimSegmentClearOfDoor(walls[i], dr.WorldPos.X, dr.WorldPos.Z);
            }
        }

        private static WallCollisionSegment TrimSegmentClearOfDoor(WallCollisionSegment s, float dx, float dz)
        {
            float abx = s.Bx - s.Ax, abz = s.Bz - s.Az, len2 = abx * abx + abz * abz;
            if (len2 < 1e-6f) return s;
            var inv = 1f / MathF.Sqrt(len2); float ux = abx * inv, uz = abz * inv, h = OpenDoorwayHalfGapM;
            float dA2 = (s.Ax - dx) * (s.Ax - dx) + (s.Az - dz) * (s.Az - dz);
            float dB2 = (s.Bx - dx) * (s.Bx - dx) + (s.Bz - dz) * (s.Bz - dz);
            if (dA2 <= dB2)
            {
                if (dA2 >= h * h) return s;
                var sign = (s.Ax - dx) * ux + (s.Az - dz) * uz >= 0f ? 1f : -1f;
                return new WallCollisionSegment(dx + ux * h * sign, dz + uz * h * sign, s.Bx, s.Bz, s.HalfThickness, s.IsDoorwayOpen);
            }
            if (dB2 >= h * h) return s;
            var signB = (s.Bx - dx) * ux + (s.Bz - dz) * uz >= 0f ? 1f : -1f;
            return new WallCollisionSegment(s.Ax, s.Az, dx + ux * h * signB, dz + uz * h * signB, s.HalfThickness, s.IsDoorwayOpen);
        }

        private static float DistPointToSeg(float px, float pz, WallCollisionSegment s)
        {
            float abx = s.Bx - s.Ax, abz = s.Bz - s.Az, len2 = abx * abx + abz * abz;
            if (len2 < 1e-6f) return MathF.Sqrt((px - s.Ax) * (px - s.Ax) + (pz - s.Az) * (pz - s.Az));
            var t = Math.Clamp(((px - s.Ax) * abx + (pz - s.Az) * abz) / len2, 0f, 1f);
            float cx = s.Ax + abx * t, cz = s.Az + abz * t;
            return MathF.Sqrt((px - cx) * (px - cx) + (pz - cz) * (pz - cz));
        }

        private void SaveSnapshot(EnterableBuildingProxy p)
        {
            var snap = new EnterableBuildingSnapshot
            {
                DoorStates = new EnterableDoorState[p.Doors.Count], DoorPlanks = new int[p.Doors.Count], DoorHp = new float[p.Doors.Count],
                WindowStates = new EnterableWindowState[p.Windows.Count], WindowPlanks = new int[p.Windows.Count], WindowGlassDanger = new bool[p.Windows.Count],
                InteriorLootSeeded = p.InteriorLootSeeded
            };
            for (var i = 0; i < p.Doors.Count; i++) { snap.DoorStates[i] = p.Doors[i].State; snap.DoorPlanks[i] = p.Doors[i].PlankCount; snap.DoorHp[i] = p.Doors[i].Hp; }
            for (var i = 0; i < p.Windows.Count; i++) { snap.WindowStates[i] = p.Windows[i].State; snap.WindowPlanks[i] = p.Windows[i].PlankCount; snap.WindowGlassDanger[i] = p.Windows[i].GlassShardDanger; }
            _persisted[p.BuildingIndex] = snap;
        }

        private void RestoreSnapshotIfAny(EnterableBuildingProxy p)
        {
            if (!_persisted.TryGetValue(p.BuildingIndex, out var snap)) return;
            p.InteriorLootSeeded = snap.InteriorLootSeeded;
            for (var i = 0; i < p.Doors.Count && i < snap.DoorStates.Length; i++)
            {
                p.Doors[i].State = snap.DoorStates[i]; p.Doors[i].PlankCount = snap.DoorPlanks[i]; p.Doors[i].Hp = snap.DoorHp[i];
                p.Doors[i].TargetAngleRad = p.Doors[i].State == EnterableDoorState.Open ? Mathf.Pi * 0.5f : 0f;
                p.Doors[i].CurrentAngleRad = p.Doors[i].TargetAngleRad;
            }
            for (var i = 0; i < p.Windows.Count && i < snap.WindowStates.Length; i++)
            { p.Windows[i].State = snap.WindowStates[i]; p.Windows[i].PlankCount = snap.WindowPlanks[i]; p.Windows[i].GlassShardDanger = snap.WindowGlassDanger[i]; }
        }

        private int FindSelfTestBuildingIndex(List<WorldSimBuildingMeta> buildings)
        {
            var c = _host.CityCenter;
            var bestIdx = 0; var bestD2 = float.MaxValue;
            for (var i = 0; i < buildings.Count; i++)
            {
                if (_host.DestructibleBuildings?.IsBuildingCollapsed(i) == true) continue;
                var dx = buildings[i].X - c.X; var dz = buildings[i].Z - c.Y;
                var d2 = dx * dx + dz * dz;
                if (d2 < bestD2) { bestD2 = d2; bestIdx = i; }
            }
            return bestIdx;
        }
    }
}
