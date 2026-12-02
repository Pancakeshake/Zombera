// GodotCoopWorldReplicationService.cs — G41/L19 authoritative world-state journal & delta replication.
// Enforces server-authoritative anti-dupe loot leases/locks, vehicle seat mutual exclusion & transform sync,
// fortification/barricade HP replication, clean disconnect/reconnect state recovery, and zero-GC interpolation.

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

    public struct VehicleOccupancy
    {
        public int Seat0Driver, Seat1, Seat2, Seat3;
        public byte Mask => (byte)((Seat0Driver > 0 ? 1 : 0) | (Seat1 > 0 ? 2 : 0) | (Seat2 > 0 ? 4 : 0) | (Seat3 > 0 ? 8 : 0));

        public int GetSeat(byte idx) => idx switch { 0 => Seat0Driver, 1 => Seat1, 2 => Seat2, 3 => Seat3, _ => 0 };

        public void SetSeat(byte idx, int peerId)
        {
            if (idx == 0) Seat0Driver = peerId;
            else if (idx == 1) Seat1 = peerId;
            else if (idx == 2) Seat2 = peerId;
            else if (idx == 3) Seat3 = peerId;
        }

        public bool RemovePeer(int peerId)
        {
            var removed = false;
            if (Seat0Driver == peerId) { Seat0Driver = 0; removed = true; }
            if (Seat1 == peerId) { Seat1 = 0; removed = true; }
            if (Seat2 == peerId) { Seat2 = 0; removed = true; }
            if (Seat3 == peerId) { Seat3 = 0; removed = true; }
            return removed;
        }
    }

    public struct SelfTestResult
    {
        public bool DeltasOk, AntiDupeLootOk, DropInSnapshotOk, VehicleSyncOk, FortificationSyncOk, ZeroAllocOk;
        public int BytesPerTick, ZombiesSynced;
        public string Error;
        public bool Ok => DeltasOk && AntiDupeLootOk && DropInSnapshotOk && VehicleSyncOk && FortificationSyncOk && ZeroAllocOk && string.IsNullOrEmpty(Error);
    }

    public sealed partial class GodotCoopWorldReplicationService
    {
        public const float DefaultLootLeaseSec = 12f;
        public const float DefaultAoiRadiusMeters = 140f;

        private readonly Dictionary<int, BuildingDestructionDelta> _buildings = new();
        private readonly Dictionary<int, LootContainerDelta> _loot = new();
        private readonly Dictionary<int, float> _lootLeaseExpirySec = new();
        private readonly Dictionary<int, VehicleStateDelta> _vehicles = new();
        private readonly Dictionary<int, VehicleOccupancy> _vehicleSeats = new();
        private readonly Dictionary<long, FireCellDelta> _fires = new();
        private readonly Dictionary<short, ZombieEntry> _zombies = new();
        private readonly Dictionary<int, RemotePeerPoseDelta> _peers = new();
        private readonly Dictionary<int, FortificationHpDelta> _fortifications = new();

        private readonly HashSet<int> _dirtyBuildings = new();
        private readonly HashSet<int> _dirtyLoot = new();
        private readonly HashSet<int> _dirtyVehicles = new();
        private readonly HashSet<long> _dirtyFires = new();
        private readonly HashSet<short> _dirtyZombies = new();
        private readonly HashSet<int> _dirtyPeers = new();
        private readonly HashSet<int> _dirtyFortifications = new();

        private readonly Dictionary<int, VehicleStateDelta> _vehicleRender = new();
        private readonly Dictionary<int, RemotePeerRenderState> _peerRender = new();
        private readonly List<int> _vehicleKeyScratch = new(16);
        private readonly List<int> _lootKeyScratch = new(16);
        private readonly List<int> _peerKeyScratch = new(8);
        private readonly WorldDeltaBatch _reusableBatch = new();
        private readonly Dictionary<int, uint> _lastAckSeqByPeer = new();

        private uint _seq;
        private float _clockSec;

        public uint Seq => _seq;
        public float ClockSec => _clockSec;
        public Dictionary<int, uint> LastAckSeqByPeer => _lastAckSeqByPeer;
        public event Action<int, int, bool> LootClaimEvaluated;

        private static long FireKey(int x, int z) => ((long)x << 32) ^ (uint)z;

        // --- Host-side authoritative mutations ---
        public void RecordBuilding(BuildingDestructionDelta d) { _buildings[d.BuildingIndex] = d; _dirtyBuildings.Add(d.BuildingIndex); _seq++; }
        public void RecordFire(FireCellDelta d) { var k = FireKey(d.CellX, d.CellZ); _fires[k] = d; _dirtyFires.Add(k); _seq++; }
        public void RecordZombie(ZombieEntry z) { _zombies[z.Id] = z; _dirtyZombies.Add(z.Id); _seq++; }

        public void RecordFortification(FortificationHpDelta d)
        {
            if (d.MaxHp <= 0) d.MaxHp = 100;
            d.Hp = (short)Math.Clamp((int)d.Hp, 0, d.MaxHp);
            if (d.Hp == 0) d.Flags |= 1;
            else d.Flags &= unchecked((byte)~1);
            _fortifications[d.FortificationId] = d;
            _dirtyFortifications.Add(d.FortificationId);
            _seq++;
        }

        public bool ApplyFortificationDamage(int fortificationId, short damage, out FortificationHpDelta updated)
        {
            updated = default;
            if (damage < 0 || !_fortifications.TryGetValue(fortificationId, out var cur)) return false;
            cur.Hp = (short)Math.Max(0, cur.Hp - damage);
            if (cur.Hp == 0) cur.Flags |= 1;
            _fortifications[fortificationId] = cur;
            _dirtyFortifications.Add(fortificationId);
            _seq++;
            updated = cur;
            return true;
        }

        public bool RepairFortification(int fortificationId, short amount, out FortificationHpDelta updated)
        {
            updated = default;
            if (amount <= 0 || !_fortifications.TryGetValue(fortificationId, out var cur)) return false;
            var maxHp = cur.MaxHp > 0 ? cur.MaxHp : (short)100;
            cur.Hp = (short)Math.Min(maxHp, cur.Hp + amount);
            if (cur.Hp > 0) cur.Flags &= unchecked((byte)~1);
            _fortifications[fortificationId] = cur;
            _dirtyFortifications.Add(fortificationId);
            _seq++;
            updated = cur;
            return true;
        }

        public void RecordVehicle(VehicleStateDelta d)
        {
            if (d.HpPct == 0) d.HpPct = 100;
            var occ = _vehicleSeats.TryGetValue(d.VehicleId, out var existing) ? existing : default;
            occ.Seat0Driver = d.DriverPeerId;
            d.OccupantMask = occ.Mask;
            _vehicleSeats[d.VehicleId] = occ;
            _vehicles[d.VehicleId] = d;
            _dirtyVehicles.Add(d.VehicleId);
            if (!_vehicleRender.ContainsKey(d.VehicleId)) _vehicleRender[d.VehicleId] = d;
            _seq++;
        }

        // Strict seat mutual exclusion: first peer claiming a seat wins; second peer is rejected cleanly.
        public bool TryEnterVehicleSeat(int vehicleId, int peerId, byte seatIndex = 0)
        {
            if (peerId <= 0 || seatIndex > 3 || !_vehicles.TryGetValue(vehicleId, out var v)) return false;
            var occ = _vehicleSeats.TryGetValue(vehicleId, out var existing) ? existing : default;
            var currentHolder = occ.GetSeat(seatIndex);
            if (currentHolder != 0 && currentHolder != peerId) return false;

            ReleaseVehicleSeatsForPeer(peerId);
            occ = _vehicleSeats.TryGetValue(vehicleId, out existing) ? existing : default;
            occ.SetSeat(seatIndex, peerId);
            _vehicleSeats[vehicleId] = occ;
            v.DriverPeerId = occ.Seat0Driver;
            v.OccupantMask = occ.Mask;
            _vehicles[vehicleId] = v;
            _dirtyVehicles.Add(vehicleId);
            _seq++;
            return true;
        }

        public bool TryExitVehicle(int vehicleId, int peerId)
        {
            if (peerId <= 0 || !_vehicleSeats.TryGetValue(vehicleId, out var occ) || !occ.RemovePeer(peerId)) return false;
            _vehicleSeats[vehicleId] = occ;
            if (_vehicles.TryGetValue(vehicleId, out var v))
            {
                v.DriverPeerId = occ.Seat0Driver;
                v.OccupantMask = occ.Mask;
                if (v.DriverPeerId == 0) v.Speed = 0f;
                _vehicles[vehicleId] = v;
                _dirtyVehicles.Add(vehicleId);
                _seq++;
            }
            return true;
        }

        // Authoritative transform update: only host (actor 0/1) or active driver may move the vehicle.
        public bool TrySyncVehicleTransform(int vehicleId, int actorPeerId, float posX, float posZ, float yaw, float speed, float fuel, bool headlightsOn, bool sirenOn, byte hpPct = 100)
        {
            if (!_vehicles.TryGetValue(vehicleId, out var v)) return false;
            if (actorPeerId > 1 && v.DriverPeerId != actorPeerId) return false;
            v.PosX = posX;
            v.PosZ = posZ;
            v.Yaw = WorldSyncCodec.WrapAngleRad(yaw);
            v.Speed = Math.Clamp(speed, -30f, 65f);
            v.Fuel = Math.Clamp(fuel, 0f, 100f);
            v.HeadlightsOn = headlightsOn;
            v.SirenOn = sirenOn;
            v.HpPct = (byte)Math.Clamp((int)hpPct, 0, 100);
            _vehicles[vehicleId] = v;
            _dirtyVehicles.Add(vehicleId);
            _seq++;
            return true;
        }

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
            _dirtyPeers.Add(peerId);
            if (!_peerRender.ContainsKey(peerId))
                _peerRender[peerId] = new RemotePeerRenderState { PeerId = peerId, PosX = posX, PosZ = posZ, YawRad = yawRad, HealthPct = healthPct, Flags = delta.Flags };
            _seq++;
        }

        public void RemovePeer(int peerId)
        {
            if (peerId <= 0) return;
            _peers.Remove(peerId);
            _peerRender.Remove(peerId);
            _dirtyPeers.Remove(peerId);
            _lastAckSeqByPeer.Remove(peerId);
            ReleaseLootLocksHeldByPeer(peerId);
            ReleaseVehicleSeatsForPeer(peerId);
        }

        // Clean client/host disconnect recovery: wipes mirrored entities, locks, seats & render caches with zero orphans.
        public void ResetForDisconnect()
        {
            _buildings.Clear(); _loot.Clear(); _lootLeaseExpirySec.Clear();
            _vehicles.Clear(); _vehicleSeats.Clear(); _fires.Clear();
            _zombies.Clear(); _peers.Clear(); _fortifications.Clear();
            _vehicleRender.Clear(); _peerRender.Clear(); _lastAckSeqByPeer.Clear();
            ClearDirtyFlags();
            _seq = 0;
        }

        // Server-authoritative exclusive lease + non-overlapping TakenItemMask bitfield (zero item duplication).
        public bool TryAcquireLootLease(int containerId, int peerId, float? nowSec = null)
        {
            if (peerId <= 0) return false;
            var t = nowSec ?? _clockSec;
            if (_loot.TryGetValue(containerId, out var cur) && cur.ActorPeerId != 0 && cur.ActorPeerId != peerId && !IsLeaseExpired(containerId, t))
            {
                LootClaimEvaluated?.Invoke(containerId, cur.ActorPeerId, false);
                return false;
            }
            cur.ContainerId = containerId;
            cur.ActorPeerId = peerId;
            _loot[containerId] = cur;
            _lootLeaseExpirySec[containerId] = t + DefaultLootLeaseSec;
            _dirtyLoot.Add(containerId);
            _seq++;
            LootClaimEvaluated?.Invoke(containerId, peerId, true);
            return true;
        }

        public bool TryClaimLoot(int containerId, int peerId, uint requestedItemMask, bool isSearched = true, float? nowSec = null)
        {
            if (peerId <= 0) return false;
            var t = nowSec ?? _clockSec;
            var hasCur = _loot.TryGetValue(containerId, out var cur);
            if (hasCur && cur.ActorPeerId != 0 && cur.ActorPeerId != peerId && !IsLeaseExpired(containerId, t))
            {
                LootClaimEvaluated?.Invoke(containerId, cur.ActorPeerId, false);
                return false;
            }
            if (hasCur && requestedItemMask != 0u && (cur.TakenItemMask & requestedItemMask) != 0u)
            {
                LootClaimEvaluated?.Invoke(containerId, cur.ActorPeerId != 0 ? cur.ActorPeerId : peerId, false);
                return false;
            }
            _loot[containerId] = new LootContainerDelta
            {
                ContainerId = containerId,
                IsSearched = (hasCur && cur.IsSearched) || isSearched,
                TakenItemMask = (hasCur ? cur.TakenItemMask : 0u) | requestedItemMask,
                ActorPeerId = peerId
            };
            _lootLeaseExpirySec[containerId] = t + DefaultLootLeaseSec;
            _dirtyLoot.Add(containerId);
            _seq++;
            LootClaimEvaluated?.Invoke(containerId, peerId, true);
            return true;
        }

        public bool ReleaseLootLease(int containerId, int peerId)
        {
            if (!_loot.TryGetValue(containerId, out var cur) || cur.ActorPeerId != peerId) return false;
            cur.ActorPeerId = 0;
            _loot[containerId] = cur;
            _lootLeaseExpirySec.Remove(containerId);
            _dirtyLoot.Add(containerId);
            _seq++;
            return true;
        }

        public void TickLeases(float dt)
        {
            if (dt > 0f) _clockSec += Math.Min(dt, 1f);
            if (_lootLeaseExpirySec.Count == 0) return;
            _lootKeyScratch.Clear();
            foreach (var kv in _lootLeaseExpirySec)
                if (_clockSec >= kv.Value) _lootKeyScratch.Add(kv.Key);
            for (var i = 0; i < _lootKeyScratch.Count; i++)
            {
                var cid = _lootKeyScratch[i];
                _lootLeaseExpirySec.Remove(cid);
                if (_loot.TryGetValue(cid, out var cur) && cur.ActorPeerId != 0)
                {
                    cur.ActorPeerId = 0;
                    _loot[cid] = cur;
                    _dirtyLoot.Add(cid);
                    _seq++;
                }
            }
        }

        public void ReleaseLootLocksHeldByPeer(int peerId)
        {
            if (peerId <= 0 || _loot.Count == 0) return;
            _lootKeyScratch.Clear();
            foreach (var kv in _loot)
                if (kv.Value.ActorPeerId == peerId) _lootKeyScratch.Add(kv.Key);
            for (var i = 0; i < _lootKeyScratch.Count; i++)
            {
                var cid = _lootKeyScratch[i];
                var d = _loot[cid];
                d.ActorPeerId = 0;
                _loot[cid] = d;
                _lootLeaseExpirySec.Remove(cid);
                _dirtyLoot.Add(cid);
                _seq++;
            }
        }

        public void ReleaseVehicleSeatsForPeer(int peerId)
        {
            if (peerId <= 0 || _vehicleSeats.Count == 0) return;
            _vehicleKeyScratch.Clear();
            foreach (var kv in _vehicleSeats) _vehicleKeyScratch.Add(kv.Key);
            for (var i = 0; i < _vehicleKeyScratch.Count; i++)
            {
                var vid = _vehicleKeyScratch[i];
                var occ = _vehicleSeats[vid];
                if (!occ.RemovePeer(peerId)) continue;
                _vehicleSeats[vid] = occ;
                if (_vehicles.TryGetValue(vid, out var v))
                {
                    v.DriverPeerId = occ.Seat0Driver;
                    v.OccupantMask = occ.Mask;
                    if (v.DriverPeerId == 0) v.Speed = 0f;
                    _vehicles[vid] = v;
                    _dirtyVehicles.Add(vid);
                    _seq++;
                }
            }
        }

        public void ClearDirtyFlags()
        {
            _dirtyBuildings.Clear(); _dirtyLoot.Clear(); _dirtyVehicles.Clear();
            _dirtyFires.Clear(); _dirtyZombies.Clear(); _dirtyPeers.Clear(); _dirtyFortifications.Clear();
        }

        public bool HasDirtyState =>
            _dirtyBuildings.Count > 0 || _dirtyLoot.Count > 0 || _dirtyVehicles.Count > 0 ||
            _dirtyFires.Count > 0 || _dirtyZombies.Count > 0 || _dirtyPeers.Count > 0 || _dirtyFortifications.Count > 0;

        public int GetLootClaimOwner(int containerId) => _loot.TryGetValue(containerId, out var cur) ? cur.ActorPeerId : 0;
        public uint GetLootTakenMask(int containerId) => _loot.TryGetValue(containerId, out var cur) ? cur.TakenItemMask : 0u;
        public bool TryGetVehicle(int vehicleId, out VehicleStateDelta v) => _vehicles.TryGetValue(vehicleId, out v);
        public bool TryGetFortification(int fortificationId, out FortificationHpDelta f) => _fortifications.TryGetValue(fortificationId, out f);
        public bool TryGetRenderVehicle(int id, out VehicleStateDelta v) => _vehicleRender.TryGetValue(id, out v);
        public bool TryGetRenderPeer(int peerId, out RemotePeerRenderState p) => _peerRender.TryGetValue(peerId, out p);
        public IReadOnlyDictionary<int, RemotePeerRenderState> RenderPeers => _peerRender;
        public IReadOnlyDictionary<int, VehicleStateDelta> Vehicles => _vehicles;
        public IReadOnlyDictionary<int, FortificationHpDelta> Fortifications => _fortifications;
        public int BuildingCount => _buildings.Count;
        public int VehicleCount => _vehicles.Count;
        public int FortificationCount => _fortifications.Count;
        public int ZombieCount => _zombies.Count;
        public int PeerCount => _peers.Count;
        public int ActiveLootLockCount { get { var n = 0; foreach (var kv in _loot) if (kv.Value.ActorPeerId > 0) n++; return n; } }

        private bool IsLeaseExpired(int containerId, float nowSec) =>
            _lootLeaseExpirySec.TryGetValue(containerId, out var exp) && nowSec >= exp;
    }
}
