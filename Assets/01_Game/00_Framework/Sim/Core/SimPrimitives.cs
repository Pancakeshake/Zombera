// SimPrimitives.cs — Deterministic identity, fixed-tick clock, accumulator, logging, and rolling state hash.

using System;

namespace Zombera.Sim
{
    [Serializable]
    public readonly struct SimId : IEquatable<SimId>, IComparable<SimId>
    {
        public readonly int Value;

        public SimId(int value)
        {
            Value = value;
        }

        public bool IsValid => Value > 0;
        public static SimId None => new SimId(0);

        public bool Equals(SimId other) => Value == other.Value;
        public override bool Equals(object obj) => obj is SimId other && Equals(other);
        public override int GetHashCode() => Value;
        public int CompareTo(SimId other) => Value.CompareTo(other.Value);
        public static bool operator ==(SimId a, SimId b) => a.Value == b.Value;
        public static bool operator !=(SimId a, SimId b) => a.Value != b.Value;
        public override string ToString() => "#" + Value;
    }

    public interface ISimClock
    {
        long Tick { get; }
        float FixedDelta { get; }
        double Now { get; }
        int Day { get; }
        float NormalizedDayTime { get; }
        float HourOfDay { get; }
    }

    /// <summary>
    ///     Pure fixed-tick simulation clock shared by Unity and offline hosts. Keeps high-precision double seconds
    ///     and derives Day / NormalizedDayTime / HourOfDay deterministically.
    /// </summary>
    public sealed class SimClock : ISimClock
    {
        public const float DefaultFixedDelta = 0.25f;
        public const float DefaultRealSecondsPerGameDay = 1440f;

        private readonly float _fixedDelta;
        private readonly float _realSecondsPerGameDay;
        private double _nowSeconds;

        public SimClock(float fixedDelta = DefaultFixedDelta, int startDay = 1, float startHour = 8f,
            float realSecondsPerGameDay = DefaultRealSecondsPerGameDay)
        {
            _fixedDelta = fixedDelta > 0.001f ? fixedDelta : DefaultFixedDelta;
            _realSecondsPerGameDay = realSecondsPerGameDay >= 1f ? realSecondsPerGameDay : DefaultRealSecondsPerGameDay;
            Reset(startDay, startHour);
        }

        public long Tick { get; private set; }
        public float FixedDelta => _fixedDelta;
        public double Now => _nowSeconds;
        public float RealSecondsPerGameDay => _realSecondsPerGameDay;

        public int Day
        {
            get
            {
                var d = (int)Math.Floor(_nowSeconds / _realSecondsPerGameDay);
                return d + 1;
            }
        }

        public float NormalizedDayTime
        {
            get
            {
                var daySec = _nowSeconds - Math.Floor(_nowSeconds / _realSecondsPerGameDay) * _realSecondsPerGameDay;
                return SimMath.Clamp01((float)(daySec / _realSecondsPerGameDay));
            }
        }

        public float HourOfDay => NormalizedDayTime * 24f;

        public void Reset(int startDay = 1, float startHour = 8f)
        {
            var safeDay = startDay < 1 ? 1 : startDay;
            var safeHour = SimMath.Repeat(startHour, 24f);
            _nowSeconds = ((safeDay - 1) + (safeHour / 24.0)) * _realSecondsPerGameDay;
            Tick = 0;
        }

        public void SetTime(int day, float hour)
        {
            var safeDay = day < 1 ? 1 : day;
            var safeHour = SimMath.Repeat(hour, 24f);
            _nowSeconds = ((safeDay - 1) + (safeHour / 24.0)) * _realSecondsPerGameDay;
        }

        public void AdvanceOneTick()
        {
            Tick++;
            _nowSeconds += _fixedDelta;
        }
    }

    /// <summary>
    ///     Fixed-tick accumulator used by Unity MonoBehaviour adapters (Step 2) so variable frame DeltaTime
    ///     always steps the pure simulation core in identical fixed increments.
    /// </summary>
    public sealed class FixedTickAccumulator
    {
        public readonly float StepSeconds;
        public readonly int MaxStepsPerFrame;
        private float _accumulated;

        public FixedTickAccumulator(float stepSeconds = 0.05f, int maxStepsPerFrame = 8)
        {
            StepSeconds = stepSeconds > 0.001f ? stepSeconds : 0.05f;
            MaxStepsPerFrame = maxStepsPerFrame < 1 ? 1 : maxStepsPerFrame;
        }

        public float Remainder => _accumulated;
        public float InterpolationAlpha => SimMath.Clamp01(_accumulated / StepSeconds);

        public int ConsumeSteps(float deltaSeconds)
        {
            if (!(deltaSeconds > 0f) || !SimMath.IsFinite(deltaSeconds)) return 0;
            var clamped = SimMath.Min(deltaSeconds, StepSeconds * MaxStepsPerFrame);
            _accumulated += clamped;
            var steps = 0;
            while (_accumulated >= StepSeconds && steps < MaxStepsPerFrame)
            {
                _accumulated -= StepSeconds;
                steps++;
            }
            return steps;
        }

        public void Reset() => _accumulated = 0f;
    }

    public interface ISimLog
    {
        void Info(string message);
        void Warn(string message);
    }

    public sealed class NullSimLog : ISimLog
    {
        public static readonly NullSimLog Instance = new NullSimLog();
        public void Info(string message) { }
        public void Warn(string message) { }
    }

    /// <summary>Deterministic rolling FNV-1a 32-bit state &amp; event hash builder (Gates G4/G5).</summary>
    public struct SimHashBuilder
    {
        private uint _hash;

        public static SimHashBuilder Create()
        {
            return new SimHashBuilder { _hash = 2166136261u };
        }

        public void AddInt(int v) => _hash = SimMath.Fnv1aStep(_hash, v);
        public void AddLong(long v)
        {
            _hash = SimMath.Fnv1aStep(_hash, (int)(v & 0xFFFFFFFFL));
            _hash = SimMath.Fnv1aStep(_hash, (int)(v >> 32));
        }

        public void AddQuantized(float v, float scale = 100f) =>
            _hash = SimMath.Fnv1aStep(_hash, SimMath.RoundToInt(v * scale));

        public void AddString(string s) => _hash = SimMath.Fnv1aString(_hash, s);
        public uint Value => _hash;
        public string Hex => _hash.ToString("x8");
    }
}
