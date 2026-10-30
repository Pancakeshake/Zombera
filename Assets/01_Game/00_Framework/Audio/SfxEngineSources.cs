using UnityEngine;

namespace Zombera.Audio
{
    /// <summary>
    ///     A vehicle the player drives. Implemented outside this assembly (the gameplay assemblies reference
    ///     Zombera.Audio, never the other way round), registered here so the vehicle tracker can see it.
    ///     Ids must be negative so they can never collide with a TrafficSystem car id.
    /// </summary>
    public interface ISfxEngineSource
    {
        int Id { get; }
        Transform Transform { get; }
        float SpeedMetersPerSecond { get; }
        bool IsBike { get; }
    }

    /// <summary>
    ///     Fixed-capacity registry of player-driven engine sources. Register/Unregister/Get allocate nothing:
    ///     the table is one array of <see cref="Capacity" /> slots, and Unregister compacts by moving the last
    ///     live entry into the freed slot. A subsystem-registration reset clears it for every play session.
    /// </summary>
    public static class SfxEngineSources
    {
        public const int Capacity = 8;

        private static readonly ISfxEngineSource[] _sources = new ISfxEngineSource[Capacity];
        private static int _count;

        public static int Count => _count;

        /// <summary>
        ///     False for a null source, an id that could collide with traffic (>= 0), a duplicate id or a full
        ///     table. Registering the same instance twice succeeds without adding a second slot.
        /// </summary>
        public static bool Register(ISfxEngineSource source)
        {
            if (source == null) return false;
            if (source.Id >= 0) return false;

            for (var i = 0; i < _count; i++)
            {
                var existing = _sources[i];
                if (ReferenceEquals(existing, source)) return true;
                if (existing != null && existing.Id == source.Id) return false;
            }

            if (_count >= Capacity) return false;
            _sources[_count] = source;
            _count++;
            return true;
        }

        /// <summary>No-op when the source is absent or null; otherwise the last live slot fills the gap.</summary>
        public static void Unregister(ISfxEngineSource source)
        {
            if (source == null) return;
            for (var i = 0; i < _count; i++)
            {
                if (!ReferenceEquals(_sources[i], source)) continue;
                var last = _count - 1;
                _sources[i] = _sources[last];
                _sources[last] = null;
                _count = last;
                return;
            }
        }

        /// <summary>The live source at <paramref name="index" />, or null when the index is outside the table.</summary>
        public static ISfxEngineSource Get(int index)
        {
            if (index < 0 || index >= _count) return null;
            return _sources[index];
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            for (var i = 0; i < _sources.Length; i++) _sources[i] = null;
            _count = 0;
        }
    }
}
