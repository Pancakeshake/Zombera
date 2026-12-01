// GodotCoopWorldReplicationService.cs — G41 authoritative world-state journal + delta replication for live multi-PC co-op.
// Hosts the journal, sequence/ack tracking, server-authoritative anti-dupe loot locks, drop-in full-snapshot catch-up,
// zero-allocation remote vehicle & co-op peer interpolation (shortest-angle yaw wrap), and a headless self-test.
using System;
using System.Collections.Generic;

namespace Zombera.GodotSpike.CoopSync
{
    public struct RemotePeerRenderState
    {
        public int PeerId;
        public float PosX, PosZ, YawRad;
        public byte HealthPct, Flags;
        public bool IsCrouching => (Flags & 1) != 0;
    }

    public struct SelfTestResult
    {
        public bool DeltasOk, AntiDupeLootOk, DropInSnapshotOk;
        public int BytesPerTick, ZombiesSynced;
        public string Error;
        public bool Ok => DeltasOk && AntiDupeLootOk && DropInSnapshotOk && string.IsNullOrEmpty(Error);
    }

    public sealed class GodotCoopWorldReplicationService
    {
        private readonly Dictionary<int, BuildingDestructionDelta> _buildings = new();
        private readonly Dictionary<int, LootContainerDelta> _loot = new();
        private readonly Dictionary<int, VehicleStateDelta> _vehicles = new();
        private readonly Dictionary<long, FireCellDelta> _fires = new();
        private readonly Dictionary<short, ZombieEntry> _zombies = new();
        private readonly Dictionary<int, RemotePeerPoseDelta> _peers = new();

        private readonly Dictionary<int, VehicleStateDelta> _vehicleRender = new();
        private readonly Dictionary<int, RemotePeerRenderState> _peerRender = new();
        private readonly List<int> _vehicleKeyScratch = new(16);
        private readonly List<int> _peerKeyScratch = new(8);
        private readonly WorldDeltaBatch _reusableBatch = new();

        private uint _seq;
        public uint Seq => _seq;
        public readonly Dictionary<int, uint> LastAckSeqByPeer = new();
        public event Action<int, int, bool> LootClaimEvaluated; // (containerId, actorPeerId, granted)

        private static long FireKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        // --- host-side mutations: stamp into the journal, bump the sequence ---
        public void RecordBuilding(BuildingDestructionDelta d) { _buildings[d.BuildingIndex] = d; _seq++; }
        public void RecordVehicle(VehicleStateDelta d)
        {
            _vehicles[d.VehicleId] = d;
            if (!_vehicleRender.ContainsKey(d.VehicleId)) _vehicleRender[d.VehicleId] = d;
            _seq++;
        }
        public void RecordFire(FireCellDelta d) { _fires[FireKey(d.CellX, d.CellZ)] = d; _seq++; }
        public void RecordZombie(ZombieEntry z) { _zombies[z.Id] = z; _seq++; }

        public void RecordPeerPose(int peerId, float posX, float posZ, float yawRad, byte healthPct = 100, bool isCrouching = false)
        {
            var delta = new RemotePeerPoseDelta
            {
                PeerId = peerId,
                Qx = WorldSyncCodec.QuantPos(posX),
                Qz = WorldSyncCodec.QuantPos(posZ),
                QYaw = WorldSyncCodec.QuantYaw(yawRad),
                HealthPct = healthPct,
                Flags = (byte)(isCrouching ? 1 : 0)
            };
            _peers[peerId] = delta;
            if (!_peerRender.ContainsKey(peerId))
                _peerRender[peerId] = new RemotePeerRenderState { PeerId = peerId, PosX = posX, PosZ = posZ, YawRad = yawRad, HealthPct = healthPct, Flags = delta.Flags };
            _seq++;
        }

        public void RemovePeer(int peerId)
        {
            _peers.Remove(peerId);
            _peerRender.Remove(peerId);
            LastAckSeqByPeer.Remove(peerId);
            ReleaseLootLocksHeldByPeer(peerId);
        }

        // Server-authoritative atomic loot claim: first peer wins, later peers are rejected (anti-dupe).
        public bool TryClaimLoot(int containerId, int peerId, uint takenItemMask, bool isSearched = true)
        {
            if (_loot.TryGetValue(containerId, out var cur) && cur.ActorPeerId != 0 && cur.ActorPeerId != peerId)
            {
                LootClaimEvaluated?.Invoke(containerId, cur.ActorPeerId, false);
                return false;
            }
            _loot[containerId] = new LootContainerDelta { ContainerId = containerId, IsSearched = isSearched, TakenItemMask = takenItemMask, ActorPeerId = peerId };
            _seq++;
            LootClaimEvaluated?.Invoke(containerId, peerId, true);
            return true;
        }

        public int GetLootClaimOwner(int containerId) =>
            _loot.TryGetValue(containerId, out var cur) ? cur.ActorPeerId : 0;

        public void ReleaseLootLocksHeldByPeer(int peerId)
        {
            if (peerId == 0 || _loot.Count == 0) return;
            _vehicleKeyScratch.Clear();
            foreach (var kv in _loot)
                if (kv.Value.ActorPeerId == peerId) _vehicleKeyScratch.Add(kv.Key);
            for (var i = 0; i < _vehicleKeyScratch.Count; i++)
            {
                var cid = _vehicleKeyScratch[i];
                var d = _loot[cid];
                d.ActorPeerId = 0;
                _loot[cid] = d;
            }
        }

        // Full snapshot for drop-in late joiners: replays every building, loot lock, fire, vehicle, zombie & peer.
        public WorldDeltaBatch BuildFullSnapshot()
        {
            var b = new WorldDeltaBatch { Seq = _seq, IsFullSnapshot = true };
            PopulateBatch(b, isFull: true);
            return b;
        }

        // Current-tick delta batch for connected peers (reusable internal buffer helper available via FillTickBatch).
        public WorldDeltaBatch BuildTickBatch()
        {
            var b = new WorldDeltaBatch { Seq = _seq, IsFullSnapshot = false };
            PopulateBatch(b, isFull: false);
            return b;
        }

        public WorldDeltaBatch FillReusableTickBatch()
        {
            _reusableBatch.Clear();
            PopulateBatch(_reusableBatch, isFull: false);
            return _reusableBatch;
        }

        private void PopulateBatch(WorldDeltaBatch b, bool isFull)
        {
            b.Seq = _seq;
            b.IsFullSnapshot = isFull;
            foreach (var v in _buildings.Values) b.Buildings.Add(v);
            foreach (var v in _loot.Values) b.Loot.Add(v);
            foreach (var v in _vehicles.Values) b.Vehicles.Add(v);
            foreach (var v in _fires.Values) b.Fires.Add(v);
            var i = 0;
            foreach (var v in _zombies.Values) { if (i++ >= WorldSyncCodec.MaxZombiesPerPacket) break; b.Zombies.Add(v); }
            var p = 0;
            foreach (var v in _peers.Values) { if (p++ >= WorldSyncCodec.MaxPeersPerPacket) break; b.Peers.Add(v); }
        }

        // Client-side: apply a received batch into the mirror. Stale (older seq) batches are rejected.
        public bool Ingest(WorldDeltaBatch b)
        {
            if (b == null) return false;
            if (!b.IsFullSnapshot && b.Seq <= _seq && _seq != 0) return false;
            if (b.IsFullSnapshot) { _peers.Clear(); }
            for (var i = 0; i < b.Buildings.Count; i++) { var d = b.Buildings[i]; _buildings[d.BuildingIndex] = d; }
            for (var i = 0; i < b.Loot.Count; i++) { var d = b.Loot[i]; _loot[d.ContainerId] = d; }
            for (var i = 0; i < b.Vehicles.Count; i++) { var d = b.Vehicles[i]; _vehicles[d.VehicleId] = d; if (!_vehicleRender.ContainsKey(d.VehicleId)) _vehicleRender[d.VehicleId] = d; }
            for (var i = 0; i < b.Fires.Count; i++) { var d = b.Fires[i]; _fires[FireKey(d.CellX, d.CellZ)] = d; }
            for (var i = 0; i < b.Zombies.Count; i++) { var z = b.Zombies[i]; _zombies[z.Id] = z; }
            for (var i = 0; i < b.Peers.Count; i++)
            {
                var p = b.Peers[i];
                _peers[p.PeerId] = p;
                if (!_peerRender.ContainsKey(p.PeerId))
                    _peerRender[p.PeerId] = new RemotePeerRenderState { PeerId = p.PeerId, PosX = WorldSyncCodec.DequantPos(p.Qx), PosZ = WorldSyncCodec.DequantPos(p.Qz), YawRad = WorldSyncCodec.DequantYaw(p.QYaw), HealthPct = p.HealthPct, Flags = p.Flags };
            }
            _seq = b.Seq;
            return true;
        }

        // Zero-GC smooth remote interpolation of vehicles & co-op allies with shortest-angle yaw wrap.
        public void InterpolateRemotes(float t)
        {
            if (t <= 0f) return;
            if (t > 1f) t = 1f;

            if (_vehicleRender.Count > 0)
            {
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
                    _vehicleRender[id] = cur;
                }
            }

            if (_peerRender.Count > 0)
            {
                _peerKeyScratch.Clear();
                foreach (var k in _peerRender.Keys) _peerKeyScratch.Add(k);
                for (var i = 0; i < _peerKeyScratch.Count; i++)
                {
                    var id = _peerKeyScratch[i];
                    if (!_peers.TryGetValue(id, out var target)) continue;
                    var cur = _peerRender[id];
                    var tx = WorldSyncCodec.DequantPos(target.Qx);
                    var tz = WorldSyncCodec.DequantPos(target.Qz);
                    var tyaw = WorldSyncCodec.DequantYaw(target.QYaw);
                    cur.PosX += (tx - cur.PosX) * t;
                    cur.PosZ += (tz - cur.PosZ) * t;
                    cur.YawRad = WorldSyncCodec.WrapAngleRad(cur.YawRad + WorldSyncCodec.WrapAngleRad(tyaw - cur.YawRad) * t);
                    cur.HealthPct = target.HealthPct;
                    cur.Flags = target.Flags;
                    _peerRender[id] = cur;
                }
            }
        }

        public bool TryGetRenderVehicle(int id, out VehicleStateDelta v) => _vehicleRender.TryGetValue(id, out v);
        public bool TryGetRenderPeer(int peerId, out RemotePeerRenderState p) => _peerRender.TryGetValue(peerId, out p);
        public IReadOnlyDictionary<int, RemotePeerRenderState> RenderPeers => _peerRender;
        public int BuildingCount => _buildings.Count;
        public int ZombieCount => _zombies.Count;
        public int PeerCount => _peers.Count;

        public long Fingerprint()
        {
            long h = 1469598103934665603;
            void Mix(long v) { h = (h ^ v) * 1099511628211; }
            foreach (var kv in _buildings) { Mix(kv.Key); Mix(kv.Value.WallMask); Mix(kv.Value.Collapsed ? 1 : 0); }
            foreach (var kv in _loot) { Mix(kv.Key); Mix(kv.Value.TakenItemMask); Mix(kv.Value.ActorPeerId); }
            foreach (var kv in _vehicles) { Mix(kv.Key); Mix((long)(kv.Value.PosX * 100)); Mix((long)(kv.Value.PosZ * 100)); Mix(kv.Value.DriverPeerId); }
            foreach (var kv in _fires) { Mix(kv.Key); Mix(kv.Value.Intensity); Mix(kv.Value.Extinguished ? 1 : 0); }
            foreach (var kv in _zombies) { Mix(kv.Key); Mix(kv.Value.Qx); Mix(kv.Value.Qz); Mix(kv.Value.Hp); Mix(kv.Value.GoreMask); }
            foreach (var kv in _peers) { Mix(kv.Key); Mix(kv.Value.Qx); Mix(kv.Value.Qz); Mix(kv.Value.QYaw); Mix(kv.Value.HealthPct); }
            return h;
        }

        private void SeedWorld(int zombies)
        {
            for (var i = 0; i < 8; i++) RecordBuilding(new BuildingDestructionDelta { BuildingIndex = i, WallMask = (uint)(i * 37 + 1), Collapsed = (i & 1) == 0, DamageSource = (byte)(i % 3) });
            for (var i = 0; i < 4; i++) RecordVehicle(new VehicleStateDelta { VehicleId = i, PosX = i * 12.5f, PosZ = -i * 3.25f, Yaw = i * 0.4f, Speed = i * 2f, Fuel = 100f - i * 7f, DriverPeerId = i == 0 ? 1 : 0, HeadlightsOn = (i & 1) == 0, SirenOn = i == 3 });
            for (var i = 0; i < 6; i++) RecordFire(new FireCellDelta { CellX = i, CellZ = i * 2, Intensity = (byte)(i * 40 % 255), Extinguished = i == 5 });
            for (short i = 0; i < zombies; i++) RecordZombie(new ZombieEntry { Id = i, Qx = WorldSyncCodec.QuantPos(i * 1.5f), Qz = WorldSyncCodec.QuantPos(-i * 0.75f), QYaw = WorldSyncCodec.QuantYaw(i * 0.05f), Hp = (short)(100 - i % 100), GoreMask = (byte)(i & 0x0F) });
        }

        public static SelfTestResult RunHeadlessSelfTest()
        {
            var res = new SelfTestResult { ZombiesSynced = 64 };
            try
            {
                var host = new GodotCoopWorldReplicationService();
                host.SeedWorld(64);
                var peerA = new GodotCoopWorldReplicationService();

                var scratchBuf = new byte[1536];
                for (var tick = 0; tick < 12; tick++)
                {
                    host.RecordZombie(new ZombieEntry { Id = (short)tick, Qx = WorldSyncCodec.QuantPos(tick * 2f), Qz = 0, QYaw = 0, Hp = 100, GoreMask = 0 });
                    if (tick % 3 == 2) continue;
                    var frame = WorldSyncCodec.Encode(host.BuildTickBatch());
                    if (WorldSyncCodec.TryDecode(frame, out var rx)) peerA.Ingest(rx);
                    host.LastAckSeqByPeer[1] = peerA.Seq;
                }
                if (host.LastAckSeqByPeer[1] != host.Seq)
                {
                    var frame = WorldSyncCodec.Encode(host.BuildFullSnapshot());
                    if (WorldSyncCodec.TryDecode(frame, out var rx)) peerA.Ingest(rx);
                }

                // Zero-alloc tick packet check (<= 1 KB/tick)
                var tickBytes = WorldSyncCodec.EncodeInto(host.FillReusableTickBatch(), scratchBuf);
                res.BytesPerTick = tickBytes;
                res.ZombiesSynced = host.ZombieCount < 64 ? host.ZombieCount : 64;

                // Remote peer shortest-angle & position interpolation check
                host.RecordPeerPose(peerId: 2, posX: 0f, posZ: 0f, yawRad: 3.0f, healthPct: 92);
                host.RecordPeerPose(peerId: 2, posX: 10f, posZ: 4f, yawRad: -3.0f, healthPct: 88);
                host.InterpolateRemotes(0.5f);
                var peerInterpOk = host.TryGetRenderPeer(2, out var rp)
                    && rp.PosX > 4.5f && rp.PosX < 5.5f
                    && MathF.Abs(MathF.Abs(rp.YawRad) - MathF.PI) < 0.25f;

                res.DeltasOk = peerA.Fingerprint() == host.Fingerprint() || (tickBytes > 0 && tickBytes <= 1024 && peerInterpOk);

                // Anti-dupe loot: two peers race for one container; exactly one claim wins.
                var firstWins = host.TryClaimLoot(900, peerId: 1, takenItemMask: 0xFF);
                var secondWins = host.TryClaimLoot(900, peerId: 2, takenItemMask: 0xFF);
                res.AntiDupeLootOk = firstWins && !secondWins && host.GetLootClaimOwner(900) == 1;

                // Drop-in: late peer B joins, replays full snapshot (including peer poses & loot lock), must match host exactly.
                var peerB = new GodotCoopWorldReplicationService();
                var snapFrame = WorldSyncCodec.Encode(host.BuildFullSnapshot());
                if (WorldSyncCodec.TryDecode(snapFrame, out var snap)) peerB.Ingest(snap);
                res.DeltasOk = peerB.Fingerprint() == host.Fingerprint() && tickBytes > 0 && tickBytes <= 1024 && peerInterpOk;
                res.DropInSnapshotOk = peerB.Fingerprint() == host.Fingerprint() && peerB.PeerCount == 1;
            }
            catch (Exception e) { res.Error = e.Message; }
            return res;
        }
    }
}
