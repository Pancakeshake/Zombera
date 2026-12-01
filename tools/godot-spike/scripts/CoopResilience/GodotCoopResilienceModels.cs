// GodotCoopResilienceModels.cs — G57 data models for authoritative co-op direct-control leases,
// resource locks, reconnect grace sessions, AOI zombie relevancy tiers, speed/pause voting,
// and customizable keybind remapping entries. Pure C# + Godot.Key/Vector2 (zero GPU).
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public enum ResourceLockKind : byte
    {
        Container = 0,
        Vehicle = 1,
        Workbench = 2
    }

    public enum AoiRelevancyTier : byte
    {
        Near = 0,   // 0..40 m  (high tick rate)
        Mid = 1,    // 40..90 m (medium tick rate)
        Far = 2,    // 90..140 m (low tick rate)
        Culled = 3  // > 140 m  (pruned from peer replication)
    }

    public sealed class DirectControlLease
    {
        public string UnitId = string.Empty;
        public int OwnerPeerId;
        public float ExpiresAtSec;
        public float HeartbeatSec;
    }

    public sealed class ResourceLock
    {
        public string ResourceId = string.Empty;
        public ResourceLockKind LockKind;
        public int HolderPeerId;
        public float AcquiredAtSec;
    }

    public sealed class PeerReconnectSession
    {
        public const float DefaultGraceWindowSec = 45.0f;

        public int PeerId;
        public string ReconnectToken = string.Empty;
        public float DisconnectedAtSec;
        public float GraceWindowSec = DefaultGraceWindowSec;
        public Vector2 LastAoiCenterXZ;
        public string ReservedUnitId = string.Empty;
        public bool IsDisconnected;

        public bool IsGraceExpired(float nowSec) =>
            IsDisconnected && (nowSec - DisconnectedAtSec) >= GraceWindowSec;

        public float RemainingGraceSec(float nowSec) =>
            IsDisconnected ? Mathf.Max(0f, GraceWindowSec - (nowSec - DisconnectedAtSec)) : 0f;
    }

    public sealed class SimSpeedVote
    {
        public float ProposedScale = 1.0f;
        public readonly Dictionary<int, float> VotesByPeer = new();
        public bool UnanimousRequired;
    }

    public sealed class KeybindActionEntry
    {
        public string ActionId = string.Empty;
        public Key DefaultKey;
        public Key BoundKey;
        public KeyModifierMask Modifiers;

        public KeybindActionEntry(string actionId, Key defaultKey, KeyModifierMask modifiers = 0)
        {
            ActionId = actionId ?? string.Empty;
            DefaultKey = defaultKey;
            BoundKey = defaultKey;
            Modifiers = modifiers;
        }
    }

    public readonly struct AoiFilterResult
    {
        public readonly int TotalZombies;
        public readonly int RelevantZombies;
        public readonly int NearCount;
        public readonly int MidCount;
        public readonly int FarCount;
        public readonly int CulledCount;

        public AoiFilterResult(int total, int near, int mid, int far, int culled)
        {
            TotalZombies = total;
            NearCount = near;
            MidCount = mid;
            FarCount = far;
            CulledCount = culled;
            RelevantZombies = near + mid + far;
        }

        public float PrunedPct => TotalZombies > 0 ? (CulledCount * 100f / TotalZombies) : 0f;
    }

    public readonly struct CoopResilienceSelfTestResult
    {
        public readonly bool Ok;
        public readonly bool LeasesLocksOk;
        public readonly bool ReconnectOk;
        public readonly bool AoiFilterOk;
        public readonly bool SpeedVoteOk;
        public readonly int Keybinds;
        public readonly bool RemapSaveOk;
        public readonly bool HudWidgetsOk;

        public CoopResilienceSelfTestResult(
            bool ok, bool leasesLocksOk, bool reconnectOk, bool aoiFilterOk,
            bool speedVoteOk, int keybinds, bool remapSaveOk, bool hudWidgetsOk = true)
        {
            Ok = ok;
            LeasesLocksOk = leasesLocksOk;
            ReconnectOk = reconnectOk;
            AoiFilterOk = aoiFilterOk;
            SpeedVoteOk = speedVoteOk;
            Keybinds = keybinds;
            RemapSaveOk = remapSaveOk;
            HudWidgetsOk = hudWidgetsOk;
        }

        public string FormatSmokeLine() =>
            $"[CoopResilience] SelfTest={(Ok ? "PASS" : "FAIL")} LeasesLocksOk={LeasesLocksOk} " +
            $"ReconnectOk={ReconnectOk} AoiFilterOk={AoiFilterOk} SpeedVoteOk={SpeedVoteOk} " +
            $"Keybinds={Keybinds} RemapSaveOk={RemapSaveOk} HudWidgetsOk={HudWidgetsOk}";
    }
}
