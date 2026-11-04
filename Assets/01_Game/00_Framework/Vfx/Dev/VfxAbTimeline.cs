#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;

namespace Zombera.Vfx.Runtime.Dev
{
    /// <summary>The three gameplay events the scripted A/B combat scene emits. VFX mode never changes this list.</summary>
    public enum VfxAbEventKind
    {
        ZombieSpawn = 0,
        SquadShot = 1,
        Explosion = 2
    }

    /// <summary>
    ///     One scheduled gameplay event. Times are seconds from the driver's capture origin. SpreadX/SpreadY are
    ///     already-derived deterministic jitter (metres for shots, normalised lane for spawns, XZ offset for blasts).
    /// </summary>
    public readonly struct VfxAbEvent
    {
        public readonly float Time;
        public readonly VfxAbEventKind Kind;
        public readonly int Index;
        public readonly int Target;
        public readonly float SpreadX;
        public readonly float SpreadY;

        public VfxAbEvent(float time, VfxAbEventKind kind, int index, int target, float spreadX, float spreadY)
        {
            Time = time;
            Kind = kind;
            Index = index;
            Target = target;
            SpreadX = spreadX;
            SpreadY = spreadY;
        }
    }

    /// <summary>A known explosion window: the spike p95 is taken from frames carrying <see cref="Marker" />.</summary>
    public readonly struct VfxAbExplosionWindow
    {
        public readonly int Index;
        public readonly float At;
        public readonly float Start;
        public readonly float End;
        public readonly string Marker;
        public readonly string Id;
        public readonly string EffectKey;

        public VfxAbExplosionWindow(
            int index, float at, float start, float end, string marker, string id, string effectKey)
        {
            Index = index;
            At = at;
            Start = start;
            End = end;
            Marker = marker;
            Id = id;
            EffectKey = effectKey;
        }
    }

    /// <summary>
    ///     Deterministic scripted combat schedule: N zombies, a four-shooter squad firing on a fixed cadence, and
    ///     explosions at known times so the spike window is knowable before the run. Same seed -> identical event
    ///     list, camera path and marker assignment; the VFX-on/off switch is deliberately NOT an input here.
    /// </summary>
    public sealed class VfxAbTimeline
    {
        public const int ZombieCount = 12;
        public const int SquadSize = 4;
        public const int ExplosionCount = 3;
        public const int SquadShotsPerSecond = 3;
        public const float WarmupSeconds = 2.5f;
        public const float SteadySeconds = 8f;
        public const float ExplosionLeadSeconds = 0.1f;
        public const float ExplosionWindowSeconds = 1.5f;
        public const float ExplosionGapSeconds = 3f;
        public const float TailSeconds = 2f;
        public const float FirstShotSeconds = 0.25f;
        public const float SpawnStaggerSeconds = 0.05f;
        public const float ShotSpreadMeters = 0.18f;
        public const float ExplosionSpreadMeters = 3.5f;
        public const string SteadyMarker = "steady";

        private readonly VfxAbEvent[] _events;
        private readonly VfxAbExplosionWindow[] _explosions;
        private readonly float _captureEnd;
        private readonly int _signature;

        private VfxAbTimeline(
            int seed, VfxAbEvent[] events, VfxAbExplosionWindow[] explosions, float captureEnd, int signature)
        {
            Seed = seed;
            _events = events;
            _explosions = explosions;
            _captureEnd = captureEnd;
            _signature = signature;
        }

        public int Seed { get; }

        public VfxAbEvent[] Events => _events;

        public VfxAbExplosionWindow[] Explosions => _explosions;

        public float SteadyStart => WarmupSeconds;

        public float SteadyEnd => WarmupSeconds + SteadySeconds;

        public float CaptureEnd => _captureEnd;

        public int Signature => _signature;

        public static VfxAbTimeline Create(int seed)
        {
            var explosions = BuildExplosions();
            var captureEnd = explosions[explosions.Length - 1].End + TailSeconds;
            var events = new List<VfxAbEvent>(ZombieCount + 1024);
            var random = new VfxAbRandom(seed);

            AppendSpawns(events, ref random);
            AppendShots(events, ref random, captureEnd);
            AppendExplosions(events, ref random, explosions);
            events.Sort(CompareEvents);

            var array = events.ToArray();
            return new VfxAbTimeline(seed, array, explosions, captureEnd, ComputeSignature(seed, array, explosions));
        }

        /// <summary>Frame marker at a capture time. Steady and spike frames are the only ones the analyzer scores.</summary>
        public string MarkerAt(float time)
        {
            if (time < SteadyStart) return "warmup";
            if (time <= SteadyEnd) return SteadyMarker;

            for (var i = 0; i < _explosions.Length; i++)
            {
                if (time >= _explosions[i].Start && time <= _explosions[i].End) return _explosions[i].Marker;
            }

            return "recover";
        }

        private static void AppendSpawns(List<VfxAbEvent> events, ref VfxAbRandom random)
        {
            for (var i = 0; i < ZombieCount; i++)
            {
                events.Add(new VfxAbEvent(
                    SpawnStaggerSeconds * i,
                    VfxAbEventKind.ZombieSpawn,
                    i,
                    i,
                    random.NextSigned(),
                    random.Next01() * 6.2831853f));
            }
        }

        private static void AppendShots(List<VfxAbEvent> events, ref VfxAbRandom random, float captureEnd)
        {
            var perSecond = SquadShotsPerSecond * SquadSize;
            var shots = (int)((captureEnd - FirstShotSeconds) * perSecond);
            for (var i = 0; i < shots; i++)
            {
                var time = FirstShotSeconds + i / perSecond;
                events.Add(new VfxAbEvent(
                    time,
                    VfxAbEventKind.SquadShot,
                    i % SquadSize,
                    random.NextInt(ZombieCount),
                    random.NextSigned() * ShotSpreadMeters,
                    random.NextSigned() * ShotSpreadMeters));
            }
        }

        private static void AppendExplosions(
            List<VfxAbEvent> events, ref VfxAbRandom random, VfxAbExplosionWindow[] explosions)
        {
            for (var i = 0; i < explosions.Length; i++)
            {
                events.Add(new VfxAbEvent(
                    explosions[i].At,
                    VfxAbEventKind.Explosion,
                    i,
                    i,
                    random.NextSigned() * ExplosionSpreadMeters,
                    8f + random.NextSigned() * 3f));
            }
        }

        private static VfxAbExplosionWindow[] BuildExplosions()
        {
            var windows = new VfxAbExplosionWindow[ExplosionCount];
            var firstAt = WarmupSeconds + SteadySeconds + 0.5f;
            for (var i = 0; i < ExplosionCount; i++)
            {
                var at = firstAt + i * (ExplosionWindowSeconds + ExplosionGapSeconds);
                var start = at - ExplosionLeadSeconds;
                var end = start + ExplosionWindowSeconds;
                windows[i] = new VfxAbExplosionWindow(
                    i, at, start, end, "spike." + i, "explosion." + i, "explosion.large");
            }

            return windows;
        }

        private static int CompareEvents(VfxAbEvent left, VfxAbEvent right)
        {
            var byTime = left.Time.CompareTo(right.Time);
            if (byTime != 0) return byTime;
            var byKind = left.Kind.CompareTo(right.Kind);
            return byKind != 0 ? byKind : left.Index.CompareTo(right.Index);
        }

        private static int ComputeSignature(
            int seed, VfxAbEvent[] events, VfxAbExplosionWindow[] explosions)
        {
            unchecked
            {
                var hash = 2166136261u;
                hash = Mix(hash, (uint)seed);
                for (var i = 0; i < events.Length; i++)
                {
                    hash = Mix(hash, (uint)(events[i].Time * 1000f));
                    hash = Mix(hash, (uint)events[i].Kind);
                    hash = Mix(hash, (uint)events[i].Index);
                    hash = Mix(hash, (uint)events[i].Target);
                }

                for (var i = 0; i < explosions.Length; i++)
                {
                    hash = Mix(hash, (uint)(explosions[i].Start * 1000f));
                    hash = Mix(hash, (uint)(explosions[i].End * 1000f));
                }

                return (int)hash;
            }
        }

        private static uint Mix(uint hash, uint value)
        {
            unchecked
            {
                return (hash ^ value) * 16777619u;
            }
        }
    }

    /// <summary>Xorshift32. Integer-only so the same seed gives the same scene on every machine and runtime.</summary>
    public struct VfxAbRandom
    {
        private uint _state;

        public VfxAbRandom(int seed)
        {
            _state = seed == 0 ? 1u : (uint)seed;
        }

        public uint NextUInt()
        {
            var value = _state;
            value ^= value << 13;
            value ^= value >> 17;
            value ^= value << 5;
            _state = value;
            return value;
        }

        public float Next01()
        {
            return (NextUInt() & 0xFFFFFFu) / 16777216f;
        }

        public float NextSigned()
        {
            return Next01() * 2f - 1f;
        }

        public int NextInt(int exclusive)
        {
            return exclusive <= 0 ? 0 : (int)(NextUInt() % (uint)exclusive);
        }
    }
}

#endif
