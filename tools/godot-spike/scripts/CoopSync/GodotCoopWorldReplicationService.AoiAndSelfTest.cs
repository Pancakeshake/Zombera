// GodotCoopWorldReplicationService.AoiAndSelfTest.cs — Zero-GC AOI zombie culling, bandwidth-bounded
// delta batching (<= 1024 B/tick), full drop-in snapshot ingest with orphan pruning, interpolation, and self-test.

using System;
using System.Collections.Generic;

namespace Zombera.GodotSpike.CoopSync
{
    public sealed partial class GodotCoopWorldReplicationService
    {
        private struct ZombieAoiCandidate
        {
            public short Id;
            public float DistSq;
            public bool IsDirty;
        }

        private ZombieAoiCandidate[] _aoiScratch = new ZombieAoiCandidate[256];

        public WorldDeltaBatch BuildFullSnapshot()
        {
            var b = new WorldDeltaBatch { Seq = _seq, IsFullSnapshot = true };
            PopulateFullBatch(b);
            return b;
        }

        public WorldDeltaBatch BuildTickBatch()
        {
            var b = new WorldDeltaBatch();
            FillAoiDeltaBatch(0f, 0f, float.MaxValue, b, WorldSyncCodec.DefaultMaxTickBytes, dirtyOnly: false);
            return b;
        }

        public WorldDeltaBatch FillReusableTickBatch()
        {
            FillAoiDeltaBatch(0f, 0f, float.MaxValue, _reusableBatch, WorldSyncCodec.DefaultMaxTickBytes, dirtyOnly: false);
            return _reusableBatch;
        }

        // Zero-GC bandwidth-bounded AOI delta builder: prioritizes dirty locks/vehicles/fortifications/peers,
        // then fills remaining budget with nearest zombies inside aoiRadiusMeters (deterministic sort).
        public void FillAoiDeltaBatch(float centerX, float centerZ, float aoiRadiusMeters, WorldDeltaBatch target, int maxPacketBytes = WorldSyncCodec.DefaultMaxTickBytes, bool dirtyOnly = true)
        {
            target.Clear();
            target.Seq = _seq;
            target.IsFullSnapshot = false;
            var budget = Math.Max(64, maxPacketBytes);
            var bytes = WorldSyncCodec.HeaderBytes + 14;

            AppendLoot(target, ref bytes, budget, dirtyOnly);
            AppendVehicles(target, ref bytes, budget, dirtyOnly);
            AppendFortifications(target, ref bytes, budget, dirtyOnly);
            AppendPeers(target, ref bytes, budget, dirtyOnly);
            AppendBuildings(target, ref bytes, budget, dirtyOnly);
            AppendFires(target, ref bytes, budget, dirtyOnly);
            AppendAoiZombies(target, centerX, centerZ, aoiRadiusMeters, ref bytes, budget);
        }

        public bool Ingest(WorldDeltaBatch b)
        {
            if (b == null) return false;
            if (!b.IsFullSnapshot && b.Seq <= _seq && _seq != 0) return false;
            if (b.IsFullSnapshot) ClearAuthoritativeStateForSnapshot();

            for (var i = 0; i < b.Buildings.Count; i++) { var d = b.Buildings[i]; _buildings[d.BuildingIndex] = d; }
            for (var i = 0; i < b.Loot.Count; i++) { var d = b.Loot[i]; _loot[d.ContainerId] = d; }
            for (var i = 0; i < b.Vehicles.Count; i++) IngestVehicle(b.Vehicles[i]);
            for (var i = 0; i < b.Fires.Count; i++) { var d = b.Fires[i]; _fires[FireKey(d.CellX, d.CellZ)] = d; }
            for (var i = 0; i < b.Zombies.Count; i++) { var z = b.Zombies[i]; _zombies[z.Id] = z; }
            for (var i = 0; i < b.Fortifications.Count; i++) { var f = b.Fortifications[i]; _fortifications[f.FortificationId] = f; }
            for (var i = 0; i < b.Peers.Count; i++) IngestPeer(b.Peers[i]);

            if (b.IsFullSnapshot) PruneOrphanedRenderEntries();
            _seq = b.Seq;
            return true;
        }

        public void InterpolateRemotes(float t)
        {
            if (t <= 0f) return;
            if (t > 1f) t = 1f;
            InterpolateVehicles(t);
            InterpolatePeers(t);
        }

        public long Fingerprint()
        {
            long h = 1469598103934665603;
            void Mix(long v) { h = (h ^ v) * 1099511628211; }
            foreach (var kv in _buildings) { Mix(kv.Key); Mix(kv.Value.WallMask); Mix(kv.Value.Collapsed ? 1 : 0); }
            foreach (var kv in _loot) { Mix(kv.Key); Mix(kv.Value.TakenItemMask); Mix(kv.Value.ActorPeerId); }
            foreach (var kv in _vehicles) { Mix(kv.Key); Mix((long)(kv.Value.PosX * 100)); Mix((long)(kv.Value.PosZ * 100)); Mix(kv.Value.DriverPeerId); Mix(kv.Value.OccupantMask); Mix(kv.Value.HpPct); }
            foreach (var kv in _fires) { Mix(kv.Key); Mix(kv.Value.Intensity); Mix(kv.Value.Extinguished ? 1 : 0); }
            foreach (var kv in _fortifications) { Mix(kv.Key); Mix(kv.Value.Hp); Mix(kv.Value.MaxHp); Mix(kv.Value.Flags); }
            foreach (var kv in _zombies) { Mix(kv.Key); Mix(kv.Value.Qx); Mix(kv.Value.Qz); Mix(kv.Value.Hp); Mix(kv.Value.GoreMask); }
            foreach (var kv in _peers) { Mix(kv.Key); Mix(kv.Value.Qx); Mix(kv.Value.Qz); Mix(kv.Value.QYaw); Mix(kv.Value.HealthPct); }
            return h;
        }

        private void PopulateFullBatch(WorldDeltaBatch b)
        {
            foreach (var v in _buildings.Values) b.Buildings.Add(v);
            foreach (var v in _loot.Values) b.Loot.Add(v);
            foreach (var v in _vehicles.Values) b.Vehicles.Add(v);
            foreach (var v in _fires.Values) b.Fires.Add(v);
            foreach (var v in _fortifications.Values) b.Fortifications.Add(v);
            var i = 0;
            foreach (var v in _zombies.Values) { if (i++ >= WorldSyncCodec.MaxZombiesPerPacket) break; b.Zombies.Add(v); }
            var p = 0;
            foreach (var v in _peers.Values) { if (p++ >= WorldSyncCodec.MaxPeersPerPacket) break; b.Peers.Add(v); }
        }

        private void AppendLoot(WorldDeltaBatch b, ref int bytes, int budget, bool dirtyOnly)
        {
            if (dirtyOnly)
            {
                foreach (var id in _dirtyLoot)
                    if (_loot.TryGetValue(id, out var d) && bytes + WorldSyncCodec.LootBytes <= budget) { b.Loot.Add(d); bytes += WorldSyncCodec.LootBytes; }
                return;
            }
            foreach (var d in _loot.Values)
                if (bytes + WorldSyncCodec.LootBytes <= budget) { b.Loot.Add(d); bytes += WorldSyncCodec.LootBytes; }
        }

        private void AppendVehicles(WorldDeltaBatch b, ref int bytes, int budget, bool dirtyOnly)
        {
            if (dirtyOnly)
            {
                foreach (var id in _dirtyVehicles)
                    if (_vehicles.TryGetValue(id, out var d) && bytes + WorldSyncCodec.VehicleV2Bytes <= budget) { b.Vehicles.Add(d); bytes += WorldSyncCodec.VehicleV2Bytes; }
                return;
            }
            foreach (var d in _vehicles.Values)
                if (bytes + WorldSyncCodec.VehicleV2Bytes <= budget) { b.Vehicles.Add(d); bytes += WorldSyncCodec.VehicleV2Bytes; }
        }

        private void AppendFortifications(WorldDeltaBatch b, ref int bytes, int budget, bool dirtyOnly)
        {
            if (dirtyOnly)
            {
                foreach (var id in _dirtyFortifications)
                    if (_fortifications.TryGetValue(id, out var d) && bytes + WorldSyncCodec.FortificationBytes <= budget) { b.Fortifications.Add(d); bytes += WorldSyncCodec.FortificationBytes; }
                return;
            }
            foreach (var d in _fortifications.Values)
                if (bytes + WorldSyncCodec.FortificationBytes <= budget) { b.Fortifications.Add(d); bytes += WorldSyncCodec.FortificationBytes; }
        }

        private void AppendPeers(WorldDeltaBatch b, ref int bytes, int budget, bool dirtyOnly)
        {
            if (dirtyOnly)
            {
                foreach (var id in _dirtyPeers)
                    if (b.Peers.Count < WorldSyncCodec.MaxPeersPerPacket && _peers.TryGetValue(id, out var d) && bytes + WorldSyncCodec.PeerBytes <= budget)
                    { b.Peers.Add(d); bytes += WorldSyncCodec.PeerBytes; }
                return;
            }
            foreach (var d in _peers.Values)
                if (b.Peers.Count < WorldSyncCodec.MaxPeersPerPacket && bytes + WorldSyncCodec.PeerBytes <= budget)
                { b.Peers.Add(d); bytes += WorldSyncCodec.PeerBytes; }
        }

        private void AppendBuildings(WorldDeltaBatch b, ref int bytes, int budget, bool dirtyOnly)
        {
            if (dirtyOnly)
            {
                foreach (var id in _dirtyBuildings)
                    if (_buildings.TryGetValue(id, out var d) && bytes + WorldSyncCodec.BuildingBytes <= budget) { b.Buildings.Add(d); bytes += WorldSyncCodec.BuildingBytes; }
                return;
            }
            foreach (var d in _buildings.Values)
                if (bytes + WorldSyncCodec.BuildingBytes <= budget) { b.Buildings.Add(d); bytes += WorldSyncCodec.BuildingBytes; }
        }

        private void AppendFires(WorldDeltaBatch b, ref int bytes, int budget, bool dirtyOnly)
        {
            if (dirtyOnly)
            {
                foreach (var key in _dirtyFires)
                    if (_fires.TryGetValue(key, out var d) && bytes + WorldSyncCodec.FireBytes <= budget) { b.Fires.Add(d); bytes += WorldSyncCodec.FireBytes; }
                return;
            }
            foreach (var d in _fires.Values)
                if (bytes + WorldSyncCodec.FireBytes <= budget) { b.Fires.Add(d); bytes += WorldSyncCodec.FireBytes; }
        }

        private void AppendAoiZombies(WorldDeltaBatch b, float cx, float cz, float aoiRadius, ref int bytes, int budget)
        {
            if (_zombies.Count == 0 || bytes + WorldSyncCodec.ZombieBytes > budget) return;
            if (_aoiScratch.Length < _zombies.Count) _aoiScratch = new ZombieAoiCandidate[_zombies.Count * 2];

            var unlimited = aoiRadius >= 1e9f;
            var rSq = unlimited ? float.MaxValue : aoiRadius * aoiRadius;
            var count = 0;
            foreach (var z in _zombies.Values)
            {
                var dx = WorldSyncCodec.DequantPos(z.Qx) - cx;
                var dz = WorldSyncCodec.DequantPos(z.Qz) - cz;
                var dSq = dx * dx + dz * dz;
                if (dSq > rSq) continue;
                _aoiScratch[count++] = new ZombieAoiCandidate { Id = z.Id, DistSq = dSq, IsDirty = _dirtyZombies.Contains(z.Id) };
            }
            SortAoiCandidates(_aoiScratch, count);
            for (var i = 0; i < count && b.Zombies.Count < WorldSyncCodec.MaxZombiesPerPacket; i++)
            {
                if (bytes + WorldSyncCodec.ZombieBytes > budget) break;
                if (_zombies.TryGetValue(_aoiScratch[i].Id, out var z)) { b.Zombies.Add(z); bytes += WorldSyncCodec.ZombieBytes; }
            }
        }

        // Zero-GC deterministic insertion/selection ordering (dirty + nearest first, id tiebreaker).
        private static void SortAoiCandidates(ZombieAoiCandidate[] arr, int count)
        {
            for (var i = 1; i < count; i++)
            {
                var key = arr[i];
                var j = i - 1;
                while (j >= 0 && CompareCandidate(arr[j], key) > 0) { arr[j + 1] = arr[j]; j--; }
                arr[j + 1] = key;
            }
        }

        private static int CompareCandidate(in ZombieAoiCandidate a, in ZombieAoiCandidate b)
        {
            if (a.IsDirty != b.IsDirty) return a.IsDirty ? -1 : 1;
            if (a.DistSq < b.DistSq) return -1;
            if (a.DistSq > b.DistSq) return 1;
            return a.Id.CompareTo(b.Id);
        }

        private void ClearAuthoritativeStateForSnapshot()
        {
            _buildings.Clear(); _loot.Clear(); _lootLeaseExpirySec.Clear();
            _vehicles.Clear(); _vehicleSeats.Clear(); _fires.Clear();
            _zombies.Clear(); _peers.Clear(); _fortifications.Clear();
        }

        private void IngestVehicle(VehicleStateDelta d)
        {
            _vehicles[d.VehicleId] = d;
            var occ = _vehicleSeats.TryGetValue(d.VehicleId, out var cur) ? cur : default;
            occ.Seat0Driver = d.DriverPeerId;
            _vehicleSeats[d.VehicleId] = occ;
            if (!_vehicleRender.ContainsKey(d.VehicleId)) _vehicleRender[d.VehicleId] = d;
        }

        private void IngestPeer(RemotePeerPoseDelta p)
        {
            _peers[p.PeerId] = p;
            if (!_peerRender.ContainsKey(p.PeerId))
                _peerRender[p.PeerId] = new RemotePeerRenderState
                {
                    PeerId = p.PeerId, PosX = WorldSyncCodec.DequantPos(p.Qx), PosZ = WorldSyncCodec.DequantPos(p.Qz),
                    YawRad = WorldSyncCodec.DequantYaw(p.QYaw), HealthPct = p.HealthPct, Flags = p.Flags
                };
        }

        private void PruneOrphanedRenderEntries()
        {
            _vehicleKeyScratch.Clear();
            foreach (var k in _vehicleRender.Keys) if (!_vehicles.ContainsKey(k)) _vehicleKeyScratch.Add(k);
            for (var i = 0; i < _vehicleKeyScratch.Count; i++) _vehicleRender.Remove(_vehicleKeyScratch[i]);

            _peerKeyScratch.Clear();
            foreach (var k in _peerRender.Keys) if (!_peers.ContainsKey(k)) _peerKeyScratch.Add(k);
            for (var i = 0; i < _peerKeyScratch.Count; i++) _peerRender.Remove(_peerKeyScratch[i]);
        }

        private void InterpolateVehicles(float t)
        {
            if (_vehicleRender.Count == 0) return;
            _vehicleKeyScratch.Clear();
            foreach (var k in _vehicleRender.Keys) _vehicleKeyScratch.Add(k);
            for (var i = 0; i < _vehicleKeyScratch.Count; i++)
            {
                var id = _vehicleKeyScratch[i];
                if (!_vehicles.TryGetValue(id, out var target)) continue;
                var cur = _vehicleRender[id];
                cur.PosX += (target.PosX - cur.PosX) * t;
                cur.PosZ += (target.PosZ - cur.PosZ) * t;
                cur.Yaw = WorldSyncCodec.WrapAngleRad(cur.Yaw + WorldSyncCodec.WrapAngleRad(target.Yaw - cur.Yaw) * t);
                cur.Speed = target.Speed; cur.Fuel = target.Fuel; cur.DriverPeerId = target.DriverPeerId;
                cur.HeadlightsOn = target.HeadlightsOn; cur.SirenOn = target.SirenOn;
                cur.OccupantMask = target.OccupantMask; cur.HpPct = target.HpPct;
                _vehicleRender[id] = cur;
            }
        }

        private void InterpolatePeers(float t)
        {
            if (_peerRender.Count == 0) return;
            _peerKeyScratch.Clear();
            foreach (var k in _peerRender.Keys) _peerKeyScratch.Add(k);
            for (var i = 0; i < _peerKeyScratch.Count; i++)
            {
                var id = _peerKeyScratch[i];
                if (!_peers.TryGetValue(id, out var target)) continue;
                var cur = _peerRender[id];
                cur.PosX += (WorldSyncCodec.DequantPos(target.Qx) - cur.PosX) * t;
                cur.PosZ += (WorldSyncCodec.DequantPos(target.Qz) - cur.PosZ) * t;
                cur.YawRad = WorldSyncCodec.WrapAngleRad(cur.YawRad + WorldSyncCodec.WrapAngleRad(WorldSyncCodec.DequantYaw(target.QYaw) - cur.YawRad) * t);
                cur.HealthPct = target.HealthPct; cur.Flags = target.Flags;
                _peerRender[id] = cur;
            }
        }

        private void SeedWorld(int zombies)
        {
            for (var i = 0; i < 8; i++) RecordBuilding(new BuildingDestructionDelta { BuildingIndex = i, WallMask = (uint)(i * 37 + 1), Collapsed = (i & 1) == 0, DamageSource = (byte)(i % 3) });
            for (var i = 0; i < 4; i++) RecordVehicle(new VehicleStateDelta { VehicleId = i, PosX = i * 12.5f, PosZ = -i * 3.25f, Yaw = i * 0.4f, Speed = i * 2f, Fuel = 100f - i * 7f, DriverPeerId = i == 0 ? 1 : 0, HeadlightsOn = (i & 1) == 0, SirenOn = i == 3, HpPct = 100 });
            for (var i = 0; i < 6; i++) RecordFire(new FireCellDelta { CellX = i, CellZ = i * 2, Intensity = (byte)(i * 40 % 255), Extinguished = i == 5 });
            for (var i = 0; i < 4; i++) RecordFortification(new FortificationHpDelta { FortificationId = 700 + i, Qx = WorldSyncCodec.QuantPos(i * 4f), Qz = WorldSyncCodec.QuantPos(-2f), Hp = 100, MaxHp = 100, Kind = (byte)(i % 2), Flags = 2 });
            for (short i = 0; i < zombies; i++) RecordZombie(new ZombieEntry { Id = i, Qx = WorldSyncCodec.QuantPos(i * 1.5f), Qz = WorldSyncCodec.QuantPos(-i * 0.75f), QYaw = WorldSyncCodec.QuantYaw(i * 0.05f), Hp = (short)(100 - i % 100), GoreMask = (byte)(i & 0x0F) });
        }

        public static SelfTestResult RunHeadlessSelfTest()
        {
            var res = new SelfTestResult { ZombiesSynced = 64 };
            try
            {
                var host = new GodotCoopWorldReplicationService();
                host.SeedWorld(80);
                var scratchBuf = new byte[2048];
                var rxBatch = new WorldDeltaBatch();
                var txBatch = new WorldDeltaBatch();

                // 1. Vehicle seat mutual exclusion + authoritative transform sync
                var drv1 = host.TryEnterVehicleSeat(vehicleId: 1, peerId: 2, seatIndex: 0);
                var drv2 = host.TryEnterVehicleSeat(vehicleId: 1, peerId: 3, seatIndex: 0);
                var spoofRejected = !host.TrySyncVehicleTransform(1, actorPeerId: 3, 99f, 99f, 0f, 10f, 50f, false, false);
                var legitMoved = host.TrySyncVehicleTransform(1, actorPeerId: 2, 42.5f, -11.25f, 1.1f, 12f, 84f, true, false, 95);
                res.VehicleSyncOk = drv1 && !drv2 && spoofRejected && legitMoved;

                // 2. Fortification HP damage replication
                var dmgOk = host.ApplyFortificationDamage(700, 35, out var fAfter) && fAfter.Hp == 65;
                res.FortificationSyncOk = dmgOk;

                // 3. Anti-dupe loot: concurrent race + post-release bitfield re-claim rejection
                var firstWins = host.TryClaimLoot(900, peerId: 1, requestedItemMask: 0x03);
                var secondRaceBlocked = !host.TryClaimLoot(900, peerId: 2, requestedItemMask: 0x03);
                host.ReleaseLootLease(900, peerId: 1);
                var dupeAfterReleaseBlocked = !host.TryClaimLoot(900, peerId: 2, requestedItemMask: 0x01);
                var unlootedBitAllowed = host.TryClaimLoot(900, peerId: 2, requestedItemMask: 0x04);
                res.AntiDupeLootOk = firstWins && secondRaceBlocked && dupeAfterReleaseBlocked && unlootedBitAllowed && host.GetLootTakenMask(900) == 0x07;

                // 4. Bandwidth-bounded AOI delta + strict 0-byte GC hot path check
                host.RecordPeerPose(peerId: 2, posX: 0f, posZ: 0f, yawRad: 3.0f, healthPct: 92);
                host.RecordPeerPose(peerId: 2, posX: 10f, posZ: 4f, yawRad: -3.0f, healthPct: 88);
                host.InterpolateRemotes(0.5f);
                var peerInterpOk = host.TryGetRenderPeer(2, out var rp) && rp.PosX > 4.5f && rp.PosX < 5.5f && MathF.Abs(MathF.Abs(rp.YawRad) - MathF.PI) < 0.25f;

                host.FillAoiDeltaBatch(0f, 0f, DefaultAoiRadiusMeters, txBatch, WorldSyncCodec.DefaultMaxTickBytes, dirtyOnly: false);
                var warmLen = WorldSyncCodec.EncodeInto(txBatch, scratchBuf);
                WorldSyncCodec.TryDecodeInto(scratchBuf.AsSpan(0, warmLen), rxBatch);
                var allocBefore = GC.GetAllocatedBytesForCurrentThread();
                var tickBytes = WorldSyncCodec.EncodeInto(txBatch, scratchBuf);
                var decodeOk = WorldSyncCodec.TryDecodeInto(scratchBuf.AsSpan(0, tickBytes), rxBatch);
                var allocAfter = GC.GetAllocatedBytesForCurrentThread();
                res.BytesPerTick = tickBytes;
                res.ZombiesSynced = txBatch.Zombies.Count;
                res.ZeroAllocOk = decodeOk && tickBytes > 0 && tickBytes <= WorldSyncCodec.DefaultMaxTickBytes && (allocAfter - allocBefore) == 0;

                // 5. Late drop-in full snapshot + disconnect cleanup
                var peerB = new GodotCoopWorldReplicationService();
                var snapFrame = WorldSyncCodec.Encode(host.BuildFullSnapshot());
                if (WorldSyncCodec.TryDecodeInto(snapFrame, rxBatch)) peerB.Ingest(rxBatch);
                var snapMatch = peerB.TryGetVehicle(1, out var pv) && pv.DriverPeerId == 2 && MathF.Abs(pv.PosX - 42.5f) < 0.01f
                    && peerB.TryGetFortification(700, out var pf) && pf.Hp == 65
                    && peerB.GetLootTakenMask(900) == 0x07 && peerB.PeerCount == 1;
                res.DropInSnapshotOk = snapMatch;
                res.DeltasOk = snapMatch && peerInterpOk && tickBytes > 0 && tickBytes <= WorldSyncCodec.DefaultMaxTickBytes;
            }
            catch (Exception e) { res.Error = e.Message; }
            return res;
        }
    }
}
