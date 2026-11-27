// SimPorts.cs — Canonical engine-free port contracts + Gate G5 recorded-port replay wrappers.

using System;
using System.Collections.Generic;

namespace Zombera.Sim
{
    public interface INavQuery
    {
        bool TrySample(SimVec3 pos, float radius, int areaMask, out SimVec3 sampled);
        bool TryPath(SimVec3 from, SimVec3 to, int areaMask, List<SimVec3> corners);
        float PathLength(SimVec3 from, SimVec3 to, int areaMask);
        bool Raycast(SimVec3 from, SimVec3 to, int areaMask, out SimVec3 hitPos);
    }

    public interface ILineOfSight
    {
        bool Blocked(SimVec3 from, SimVec3 to);
        float SightTransmission(SimVec3 from, SimVec3 to);
    }

    public readonly struct SimEntitySnapshot
    {
        public readonly SimId Id;
        public readonly SimVec3 Position;
        public readonly bool IsAlive;
        public readonly int Faction;

        public SimEntitySnapshot(SimId id, SimVec3 position, bool isAlive, int faction)
        {
            Id = id;
            Position = position;
            IsAlive = isAlive;
            Faction = faction;
        }
    }

    public interface IEntityQuery
    {
        SimVec3 Position(SimId id);
        bool IsAlive(SimId id);
        int Faction(SimId id);
        int FindNear(SimVec3 pos, float radius, List<SimId> buffer);
    }

    public interface ICombatantView
    {
        SimId Id { get; }
        bool IsAlive { get; }
        bool IsKnockedOut { get; }
        float Health { get; }
        float MaxHealth { get; }
        int Accuracy { get; }
        int Evasion { get; }
        float MeleeLevel { get; }
        float StrengthLevel { get; }
        float AgilityLevel { get; }
        float WeaponBaseDamage { get; }
    }

    public interface IAttackSlotPort
    {
        bool TryAcquire(SimId attacker, SimId target, int maxSlots);
        void Release(SimId attacker);
    }

    public interface ITrafficGraphPort
    {
        bool IsReady { get; }
        float SampleGroundY(float x, float z);
    }

    public interface IFocusSource
    {
        bool HasFocus { get; }
        SimVec2 FocusXZ { get; }
    }

    public interface IWorldBlockQuery
    {
        bool BoxBlocked(SimVec3 center, SimVec3 halfExtents, float yawDeg);
        bool NavWallAt(SimVec3 from, SimVec3 to);
    }

    public enum SimIntentKind
    {
        MoveTo = 0,
        Attack = 1,
        Spawn = 2,
        Despawn = 3,
        DoorToggle = 4,
        DoorBreach = 5,
        SquadOrder = 6,
        Event = 7
    }

    public readonly struct SimIntent
    {
        public readonly long Tick;
        public readonly SimIntentKind Kind;
        public readonly SimId ActorId;
        public readonly SimId TargetId;
        public readonly SimVec3 Position;
        public readonly float Scalar;
        public readonly string Tag;

        public SimIntent(long tick, SimIntentKind kind, SimId actorId, SimId targetId, SimVec3 position, float scalar, string tag)
        {
            Tick = tick;
            Kind = kind;
            ActorId = actorId;
            TargetId = targetId;
            Position = position;
            Scalar = scalar;
            Tag = tag ?? string.Empty;
        }
    }

    public interface ISimIntentSink
    {
        void Emit(in SimIntent intent);
    }

    /// <summary>In-memory intent collector that computes a deterministic FNV-1a digest for Gates G4/G5.</summary>
    public sealed class RecordingIntentSink : ISimIntentSink
    {
        private readonly List<SimIntent> _intents = new List<SimIntent>(128);
        private SimHashBuilder _hash = SimHashBuilder.Create();

        public IReadOnlyList<SimIntent> Intents => _intents;
        public uint Digest => _hash.Value;
        public string DigestHex => _hash.Hex;

        public void Clear()
        {
            _intents.Clear();
            _hash = SimHashBuilder.Create();
        }

        public void Emit(in SimIntent intent)
        {
            _intents.Add(intent);
            _hash.AddLong(intent.Tick);
            _hash.AddInt((int)intent.Kind);
            _hash.AddInt(intent.ActorId.Value);
            _hash.AddInt(intent.TargetId.Value);
            _hash.AddQuantized(intent.Position.x, 10f);
            _hash.AddQuantized(intent.Position.z, 10f);
            _hash.AddQuantized(intent.Scalar, 100f);
            _hash.AddString(intent.Tag);
        }
    }

    /// <summary>Gate G5 recorded-port answer entry so Unity playtests can be replayed byte-identically offline.</summary>
    [Serializable]
    public struct RecordedPortAnswer
    {
        public long tick;
        public string portName;
        public bool boolResult;
        public float floatResult;
        public SimVec3 vecResult;
    }

    /// <summary>Gate G5 port recorder / replayer for deterministic decision verification between Unity and offline.</summary>
    public sealed class RecordedPortTrace
    {
        private readonly List<RecordedPortAnswer> _entries = new List<RecordedPortAnswer>(256);
        private int _cursor;

        public IReadOnlyList<RecordedPortAnswer> Entries => _entries;
        public int Count => _entries.Count;
        public int Cursor => _cursor;

        public void Record(long tick, string portName, bool boolResult, float floatResult = 0f, SimVec3 vecResult = default)
        {
            _entries.Add(new RecordedPortAnswer
            {
                tick = tick,
                portName = portName ?? string.Empty,
                boolResult = boolResult,
                floatResult = floatResult,
                vecResult = vecResult
            });
        }

        public void Rewind() => _cursor = 0;

        public bool TryConsume(string expectedPort, out RecordedPortAnswer answer)
        {
            if (_cursor < _entries.Count && _entries[_cursor].portName == expectedPort)
            {
                answer = _entries[_cursor++];
                return true;
            }
            answer = default;
            return false;
        }

        public string ComputeHashHex()
        {
            var h = SimHashBuilder.Create();
            for (var i = 0; i < _entries.Count; i++)
            {
                var e = _entries[i];
                h.AddLong(e.tick);
                h.AddString(e.portName);
                h.AddInt(e.boolResult ? 1 : 0);
                h.AddQuantized(e.floatResult, 100f);
                h.AddQuantized(e.vecResult.x, 10f);
                h.AddQuantized(e.vecResult.z, 10f);
            }
            return h.Hex;
        }
    }
}
