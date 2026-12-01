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
                d.State = EnterableDoorState.Closed; d.PlankCount = 0; d.Hp = 100f;
                InteractDoor(proxy, d, false, out _); var opened = d.State == EnterableDoorState.Open;
                InteractDoor(proxy, d, false, out _); var closed = d.State == EnterableDoorState.Closed;
                InteractDoor(proxy, d, true, out _); var locked = d.State == EnterableDoorState.Locked;
                InteractDoor(proxy, d, false, out _); InteractDoor(proxy, d, false, out _);
                var unlocked = d.State == EnterableDoorState.Closed;
                doorStatesOk = opened && closed && locked && unlocked;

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

            RefreshProximity(insidePos + new Vector3(120f, 0f, 120f));
            var evictOk = _activeList.Count == 0 && ActiveCutawayCount == 0;
            _persisted.Remove(probeIdx);
            _visuals.ResetEffects();
            _visuals.SyncProxies(_activeList);

            var ok = cutawayOk && doorStatesOk && barricadeOk && windowSmashOk && evictOk && planksOk && shardBurstOk;
            return new EnterableBuildingsSelfTestResult(
                ok, buildings.Count, cutawayOk, doorStatesOk, barricadeOk, windowSmashOk, evictOk, planksOk, shardBurstOk);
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
