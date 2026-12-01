// GodotCoopResilienceSystem.cs — G57 production co-op resilience: authoritative direct-control
// unit leases, container/vehicle/workbench resource locks, 45s disconnect/reconnect token grace,
// 140m AOI zombie relevancy culling, and speed/pause voting. Zero GPU, zero UnityEngine refs.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCoopResilienceSystem
    {
        public const float DefaultLeaseTimeoutSec = 15.0f;
        public const float DefaultAoiRadiusMeters = 140.0f;
        public const float NearAoiRadiusMeters = 40.0f;
        public const float MidAoiRadiusMeters = 90.0f;

        private readonly Dictionary<string, DirectControlLease> _leasesByUnit = new(StringComparer.Ordinal);
        private readonly Dictionary<int, string> _unitByPeer = new();
        private readonly Dictionary<string, ResourceLock> _locksByResource = new(StringComparer.Ordinal);
        private readonly Dictionary<int, PeerReconnectSession> _sessionsByPeer = new();
        private readonly Dictionary<string, PeerReconnectSession> _sessionsByToken = new(StringComparer.Ordinal);
        private readonly SimSpeedVote _speedVote = new();

        private readonly List<string> _scratchStrings = new(8);
        private readonly List<int> _scratchPeers = new(8);

        private float _clockSec;
        private int _tokenSeq;

        public float EffectiveSimScale { get; private set; } = 1.0f;
        public SimSpeedVote CurrentSpeedVote => _speedVote;
        public AoiFilterResult LastAoiFilter { get; private set; }
        public int ActiveLeaseCount => _leasesByUnit.Count;
        public int ActiveLockCount => _locksByResource.Count;
        public int ConnectedPeerCount => CountConnectedPeers();

        public bool TryGetActiveReconnectGrace(out int peerId, out float remainingSec, out float windowSec)
        {
            peerId = 0;
            remainingSec = 0f;
            windowSec = PeerReconnectSession.DefaultGraceWindowSec;
            bool found = false;
            float bestRemaining = float.MaxValue;
            foreach (var kv in _sessionsByPeer)
            {
                var s = kv.Value;
                if (!s.IsDisconnected || s.IsGraceExpired(_clockSec)) continue;
                float rem = s.RemainingGraceSec(_clockSec);
                if (rem < bestRemaining)
                {
                    bestRemaining = rem;
                    peerId = s.PeerId;
                    remainingSec = rem;
                    windowSec = s.GraceWindowSec;
                    found = true;
                }
            }
            return found;
        }

        public string FormatSpeedVoteChip()
        {
            if (EffectiveSimScale <= 0.01f) return "PAUSED";
            if (EffectiveSimScale >= 3.5f) return "4x";
            if (EffectiveSimScale >= 1.75f) return "2x";
            return _speedVote.UnanimousRequired ? "1x VOTE" : "1x";
        }

        public void Initialize()
        {
            Clear();
            RegisterPeer(peerId: 1, Vector2.Zero);
        }

        public void Clear()
        {
            _leasesByUnit.Clear();
            _unitByPeer.Clear();
            _locksByResource.Clear();
            _sessionsByPeer.Clear();
            _sessionsByToken.Clear();
            _speedVote.VotesByPeer.Clear();
            _speedVote.ProposedScale = 1.0f;
            _speedVote.UnanimousRequired = false;
            EffectiveSimScale = 1.0f;
            _clockSec = 0f;
            _tokenSeq = 0;
        }

        public PeerReconnectSession RegisterPeer(int peerId, Vector2 aoiCenterXZ)
        {
            if (_sessionsByPeer.TryGetValue(peerId, out var existing))
            {
                existing.LastAoiCenterXZ = aoiCenterXZ;
                existing.IsDisconnected = false;
                return existing;
            }

            _tokenSeq++;
            var session = new PeerReconnectSession
            {
                PeerId = peerId,
                ReconnectToken = $"zk-{peerId}-{_tokenSeq:D4}",
                LastAoiCenterXZ = aoiCenterXZ,
                GraceWindowSec = PeerReconnectSession.DefaultGraceWindowSec,
                IsDisconnected = false
            };
            _sessionsByPeer[peerId] = session;
            _sessionsByToken[session.ReconnectToken] = session;
            return session;
        }

        public void UpdatePeerAoiCenter(int peerId, Vector2 centerXZ)
        {
            if (_sessionsByPeer.TryGetValue(peerId, out var session))
                session.LastAoiCenterXZ = centerXZ;
        }

        // --- Direct-Control Leases (1 unit per peer, strict mutual exclusion) ---

        public bool TryAcquireDirectControlLease(
            int peerId, string unitId, out int lockedByPeerId, float durationSec = DefaultLeaseTimeoutSec)
        {
            lockedByPeerId = 0;
            if (string.IsNullOrWhiteSpace(unitId)) return false;

            if (_leasesByUnit.TryGetValue(unitId, out var current))
            {
                if (current.OwnerPeerId == peerId)
                {
                    current.HeartbeatSec = _clockSec;
                    current.ExpiresAtSec = _clockSec + Mathf.Max(2f, durationSec);
                    return true;
                }
                lockedByPeerId = current.OwnerPeerId;
                return false;
            }

            if (_unitByPeer.TryGetValue(peerId, out var previousUnit) && previousUnit != unitId)
                _leasesByUnit.Remove(previousUnit);

            _leasesByUnit[unitId] = new DirectControlLease
            {
                UnitId = unitId,
                OwnerPeerId = peerId,
                HeartbeatSec = _clockSec,
                ExpiresAtSec = _clockSec + Mathf.Max(2f, durationSec)
            };
            _unitByPeer[peerId] = unitId;

            if (_sessionsByPeer.TryGetValue(peerId, out var session))
                session.ReservedUnitId = unitId;
            return true;
        }

        public bool RenewDirectControlLease(int peerId, string unitId, float durationSec = DefaultLeaseTimeoutSec)
        {
            if (!_leasesByUnit.TryGetValue(unitId, out var lease) || lease.OwnerPeerId != peerId)
                return false;
            lease.HeartbeatSec = _clockSec;
            lease.ExpiresAtSec = _clockSec + Mathf.Max(2f, durationSec);
            return true;
        }

        public bool ReleaseDirectControlLease(int peerId, string unitId)
        {
            if (!_leasesByUnit.TryGetValue(unitId, out var lease) || lease.OwnerPeerId != peerId)
                return false;
            _leasesByUnit.Remove(unitId);
            _unitByPeer.Remove(peerId);
            if (_sessionsByPeer.TryGetValue(peerId, out var session) && session.ReservedUnitId == unitId)
                session.ReservedUnitId = string.Empty;
            return true;
        }

        public int GetLeaseOwner(string unitId) =>
            _leasesByUnit.TryGetValue(unitId, out var lease) ? lease.OwnerPeerId : 0;

        // --- Resource Locks (Container / Vehicle / Workbench mutual exclusion) ---

        public bool TryAcquireResourceLock(int peerId, string resourceId, ResourceLockKind kind, out int holderPeerId)
        {
            holderPeerId = 0;
            if (string.IsNullOrWhiteSpace(resourceId)) return false;

            if (_locksByResource.TryGetValue(resourceId, out var existing))
            {
                if (existing.HolderPeerId == peerId) return true;
                holderPeerId = existing.HolderPeerId;
                return false;
            }

            _locksByResource[resourceId] = new ResourceLock
            {
                ResourceId = resourceId,
                LockKind = kind,
                HolderPeerId = peerId,
                AcquiredAtSec = _clockSec
            };
            return true;
        }

        public bool ReleaseResourceLock(int peerId, string resourceId)
        {
            if (!_locksByResource.TryGetValue(resourceId, out var existing) || existing.HolderPeerId != peerId)
                return false;
            _locksByResource.Remove(resourceId);
            return true;
        }

        public int GetResourceLockHolder(string resourceId) =>
            _locksByResource.TryGetValue(resourceId, out var existing) ? existing.HolderPeerId : 0;

        public void ReleaseAllResourceLocksForPeer(int peerId)
        {
            _scratchStrings.Clear();
            foreach (var kv in _locksByResource)
                if (kv.Value.HolderPeerId == peerId) _scratchStrings.Add(kv.Key);
            for (int i = 0; i < _scratchStrings.Count; i++)
                _locksByResource.Remove(_scratchStrings[i]);
        }

        // --- Late-Join & 45s Reconnect Grace ---

        public bool MarkPeerDisconnected(int peerId, float graceWindowSec = PeerReconnectSession.DefaultGraceWindowSec)
        {
            if (!_sessionsByPeer.TryGetValue(peerId, out var session)) return false;
            session.IsDisconnected = true;
            session.DisconnectedAtSec = _clockSec;
            session.GraceWindowSec = Mathf.Max(1f, graceWindowSec);

            ReleaseAllResourceLocksForPeer(peerId);
            _speedVote.VotesByPeer.Remove(peerId);
            RecomputeEffectiveSimScale();

            if (_unitByPeer.TryGetValue(peerId, out var heldUnit) && _leasesByUnit.TryGetValue(heldUnit, out var lease))
            {
                session.ReservedUnitId = heldUnit;
                lease.ExpiresAtSec = _clockSec + session.GraceWindowSec;
            }
            return true;
        }

        public bool TryReconnectPeer(string reconnectToken, int newPeerId, out PeerReconnectSession restored)
        {
            restored = null;
            if (string.IsNullOrWhiteSpace(reconnectToken)) return false;
            if (!_sessionsByToken.TryGetValue(reconnectToken, out var session)) return false;
            if (!session.IsDisconnected || session.IsGraceExpired(_clockSec)) return false;

            int oldPeerId = session.PeerId;
            if (oldPeerId != newPeerId)
            {
                _sessionsByPeer.Remove(oldPeerId);
                session.PeerId = newPeerId;
                _sessionsByPeer[newPeerId] = session;
                RebindLeaseToPeer(oldPeerId, newPeerId, session.ReservedUnitId);
            }
            else if (!string.IsNullOrEmpty(session.ReservedUnitId) &&
                     _leasesByUnit.TryGetValue(session.ReservedUnitId, out var sameLease))
            {
                sameLease.HeartbeatSec = _clockSec;
                sameLease.ExpiresAtSec = _clockSec + DefaultLeaseTimeoutSec;
            }

            session.IsDisconnected = false;
            restored = session;
            RecomputeEffectiveSimScale();
            return true;
        }

        private void RebindLeaseToPeer(int oldPeerId, int newPeerId, string reservedUnitId)
        {
            _unitByPeer.Remove(oldPeerId);
            if (string.IsNullOrEmpty(reservedUnitId) || !_leasesByUnit.TryGetValue(reservedUnitId, out var lease))
                return;
            lease.OwnerPeerId = newPeerId;
            lease.HeartbeatSec = _clockSec;
            lease.ExpiresAtSec = _clockSec + DefaultLeaseTimeoutSec;
            _unitByPeer[newPeerId] = reservedUnitId;
        }

        // --- AOI Zombie Relevancy Filter (140 m per-peer cull radius) ---

        public static AoiRelevancyTier EvaluateAoiTier(float distSq, float cullRadiusM = DefaultAoiRadiusMeters)
        {
            if (distSq <= NearAoiRadiusMeters * NearAoiRadiusMeters) return AoiRelevancyTier.Near;
            if (distSq <= MidAoiRadiusMeters * MidAoiRadiusMeters) return AoiRelevancyTier.Mid;
            if (distSq <= cullRadiusM * cullRadiusM) return AoiRelevancyTier.Far;
            return AoiRelevancyTier.Culled;
        }

        public AoiFilterResult FilterZombiesForPeer(
            int peerId, ReadOnlySpan<Vector2> zombiePositionsXZ, List<int> relevantIndicesOut,
            float cullRadiusM = DefaultAoiRadiusMeters)
        {
            relevantIndicesOut?.Clear();
            Vector2 center = _sessionsByPeer.TryGetValue(peerId, out var s) ? s.LastAoiCenterXZ : Vector2.Zero;
            int near = 0, mid = 0, far = 0, culled = 0;

            for (int i = 0; i < zombiePositionsXZ.Length; i++)
            {
                float dSq = center.DistanceSquaredTo(zombiePositionsXZ[i]);
                var tier = EvaluateAoiTier(dSq, cullRadiusM);
                if (tier == AoiRelevancyTier.Culled) { culled++; continue; }

                if (tier == AoiRelevancyTier.Near) near++;
                else if (tier == AoiRelevancyTier.Mid) mid++;
                else far++;
                relevantIndicesOut?.Add(i);
            }
            var res = new AoiFilterResult(zombiePositionsXZ.Length, near, mid, far, culled);
            LastAoiFilter = res;
            return res;
        }

        // --- Co-op Speed / Pause Voting (Any-Peer Pause, Unanimous 2x/4x) ---

        public float CastSpeedVote(int peerId, float proposedScale)
        {
            float normalized = NormalizeSimScale(proposedScale);
            _speedVote.VotesByPeer[peerId] = normalized;
            _speedVote.ProposedScale = normalized;
            return RecomputeEffectiveSimScale();
        }

        public float ClearSpeedVote(int peerId)
        {
            _speedVote.VotesByPeer.Remove(peerId);
            return RecomputeEffectiveSimScale();
        }

        private float RecomputeEffectiveSimScale()
        {
            int activePeers = CountConnectedPeers();
            if (activePeers <= 0)
            {
                EffectiveSimScale = 1.0f;
                _speedVote.UnanimousRequired = false;
                return EffectiveSimScale;
            }

            bool anyPause = false;
            int fastVotes = 0;
            float minFastScale = 4.0f;

            foreach (var kv in _speedVote.VotesByPeer)
            {
                if (!_sessionsByPeer.TryGetValue(kv.Key, out var peer) || peer.IsDisconnected) continue;
                if (kv.Value <= 0.01f) { anyPause = true; break; }
                if (kv.Value >= 2.0f) { fastVotes++; if (kv.Value < minFastScale) minFastScale = kv.Value; }
            }

            if (anyPause)
            {
                _speedVote.UnanimousRequired = false;
                EffectiveSimScale = 0.0f;
            }
            else if (fastVotes >= activePeers)
            {
                _speedVote.UnanimousRequired = true;
                EffectiveSimScale = minFastScale;
            }
            else
            {
                _speedVote.UnanimousRequired = fastVotes > 0;
                EffectiveSimScale = 1.0f;
            }
            return EffectiveSimScale;
        }

        private static float NormalizeSimScale(float scale)
        {
            if (scale <= 0.01f) return 0.0f;
            if (scale >= 3.5f) return 4.0f;
            if (scale >= 1.75f) return 2.0f;
            return 1.0f;
        }

        private int CountConnectedPeers()
        {
            int count = 0;
            foreach (var kv in _sessionsByPeer)
                if (!kv.Value.IsDisconnected) count++;
            return count;
        }

        public void Tick(float dt)
        {
            _clockSec += Mathf.Max(0f, dt);
            ExpireDisconnectedGraceSessions();
            ExpireTimedOutLeases();
        }

        private void ExpireDisconnectedGraceSessions()
        {
            _scratchPeers.Clear();
            foreach (var kv in _sessionsByPeer)
                if (kv.Value.IsGraceExpired(_clockSec)) _scratchPeers.Add(kv.Key);

            for (int i = 0; i < _scratchPeers.Count; i++)
            {
                int peerId = _scratchPeers[i];
                if (!_sessionsByPeer.TryGetValue(peerId, out var session)) continue;
                if (!string.IsNullOrEmpty(session.ReservedUnitId))
                    ReleaseDirectControlLease(peerId, session.ReservedUnitId);
                ReleaseAllResourceLocksForPeer(peerId);
                _sessionsByToken.Remove(session.ReconnectToken);
                _sessionsByPeer.Remove(peerId);
            }
        }

        private void ExpireTimedOutLeases()
        {
            _scratchStrings.Clear();
            foreach (var kv in _leasesByUnit)
                if (_clockSec >= kv.Value.ExpiresAtSec) _scratchStrings.Add(kv.Key);

            for (int i = 0; i < _scratchStrings.Count; i++)
            {
                string unitId = _scratchStrings[i];
                if (!_leasesByUnit.TryGetValue(unitId, out var lease)) continue;
                _leasesByUnit.Remove(unitId);
                _unitByPeer.Remove(lease.OwnerPeerId);
            }
        }
    }
}
