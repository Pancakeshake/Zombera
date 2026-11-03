using UnityEngine;

namespace Zombera.Vfx.Bridges
{
    /// <summary>
    ///     Fixed-capacity corpse-fly schedule. Pending corpses start one ambient effect once they are old and close
    ///     enough; live ones stop on distance hysteresis, lifetime or <see cref="MarkGone" />. A distance stop only
    ///     returns the entry to pending so it can restart when the camera comes back; entries are removed solely by
    ///     lifetime or <see cref="MarkGone" />. Every array is allocated once at construction and removal shifts in
    ///     place, so Tick never allocates.
    /// </summary>
    public sealed class VfxCorpseFliesTable
    {
        public const int Capacity = 16;

        private readonly int[] _ids = new int[Capacity];
        private readonly Vector3[] _positions = new Vector3[Capacity];
        private readonly float[] _times = new float[Capacity];
        private readonly bool[] _live = new bool[Capacity];
        private readonly bool[] _gone = new bool[Capacity];
        private readonly float _delay;
        private readonly float _radius;
        private readonly float _stopRadius;
        private readonly float _lifetime;
        private readonly int _maxLive;
        private int _count;
        private int _liveCount;

        public VfxCorpseFliesTable(VfxCorpseFliesConfig config = null)
        {
            if (config == null) config = new VfxCorpseFliesConfig();
            _delay = config.delay < 0f ? 0f : config.delay;
            _radius = config.radius < 0f ? 0f : config.radius;
            var hysteresis = config.hysteresis < 0f ? 0f : config.hysteresis;
            _stopRadius = _radius + hysteresis;
            _lifetime = config.lifetime < 0f ? 0f : config.lifetime;
            _maxLive = config.maxLive < 0 ? 0 : config.maxLive > Capacity ? Capacity : config.maxLive;
        }

        public int Count => _count;

        public int LiveCount => _liveCount;

        public bool Contains(int id)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_ids[i] == id) return true;
            }

            return false;
        }

        /// <summary>Schedules a corpse; a repeat id refreshes its position/clock instead of adding a duplicate.</summary>
        public void Add(int id, Vector3 position, float time)
        {
            if (WriteExisting(id, position, time)) return;

            if (_count < Capacity)
            {
                Write(_count, id, position, time);
                _count++;
                return;
            }

            var index = OldestPendingIndex();
            if (index < 0) return;
            Write(index, id, position, time);
        }

        /// <summary>Starts due corpses while live count allows, and stops live ones that left or expired.</summary>
        public void Tick(float now, Vector3 cameraPosition, IVfxCorpseFliesSink sink)
        {
            if (sink == null) return;

            var index = 0;
            while (index < _count)
            {
                if (_live[index])
                {
                    if (HasExpired(index, now))
                    {
                        sink.Stop(_ids[index]);
                        RemoveAt(index);
                        continue;
                    }

                    if (SquaredDistance(index, cameraPosition) > _stopRadius * _stopRadius)
                    {
                        sink.Stop(_ids[index]);
                        _live[index] = false;
                        _liveCount--;
                    }
                }
                else
                {
                    if (_gone[index] || now - _times[index] > _lifetime)
                    {
                        RemoveAt(index);
                        continue;
                    }

                    if (_liveCount < _maxLive && CanStart(index, now, cameraPosition))
                    {
                        _live[index] = true;
                        _liveCount++;
                        sink.Start(_ids[index], _positions[index]);
                    }
                }

                index++;
            }
        }

        /// <summary>Marks an entry; a live one is stopped by the next Tick and a pending one is dropped silently.</summary>
        public void MarkGone(int id)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_ids[i] != id) continue;
                _gone[i] = true;
                return;
            }
        }

        public void Clear(IVfxCorpseFliesSink sink)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_live[i] && sink != null) sink.Stop(_ids[i]);
            }

            _count = 0;
            _liveCount = 0;
        }

        private bool CanStart(int index, float now, Vector3 cameraPosition)
        {
            if (now - _times[index] < _delay) return false;
            return SquaredDistance(index, cameraPosition) <= _radius * _radius;
        }

        private bool HasExpired(int index, float now)
        {
            return _gone[index] || now - _times[index] > _lifetime;
        }

        private float SquaredDistance(int index, Vector3 cameraPosition)
        {
            return (_positions[index] - cameraPosition).sqrMagnitude;
        }

        private bool WriteExisting(int id, Vector3 position, float time)
        {
            for (var i = 0; i < _count; i++)
            {
                if (_ids[i] != id) continue;
                _positions[i] = position;
                _times[i] = time;
                _gone[i] = false;
                return true;
            }

            return false;
        }

        private void Write(int index, int id, Vector3 position, float time)
        {
            _ids[index] = id;
            _positions[index] = position;
            _times[index] = time;
            _live[index] = false;
            _gone[index] = false;
        }

        private int OldestPendingIndex()
        {
            var index = -1;
            var oldest = float.MaxValue;
            for (var i = 0; i < _count; i++)
            {
                if (_live[i] || _times[i] >= oldest) continue;
                oldest = _times[i];
                index = i;
            }

            return index;
        }

        private void RemoveAt(int index)
        {
            if (_live[index]) _liveCount--;
            _count--;
            for (var i = index; i < _count; i++)
            {
                _ids[i] = _ids[i + 1];
                _positions[i] = _positions[i + 1];
                _times[i] = _times[i + 1];
                _live[i] = _live[i + 1];
                _gone[i] = _gone[i + 1];
            }

            _ids[_count] = 0;
            _positions[_count] = Vector3.zero;
            _times[_count] = 0f;
            _live[_count] = false;
            _gone[_count] = false;
        }
    }
}
