using UnityEngine;
using Zombera.Vfx;

namespace Zombera.Vfx.Runtime
{
    /// <summary>Pre-resolved looping keys so the 4 Hz tick never looks up a string.</summary>
    public readonly struct VfxWheelKeys
    {
        public readonly VfxKey Dust;
        public readonly VfxKey Spray;
        public readonly VfxKey Mud;

        public VfxWheelKeys(VfxKey dust, VfxKey spray, VfxKey mud)
        {
            Dust = dust;
            Spray = spray;
            Mud = mud;
        }

        public VfxKey KeyFor(VfxWheelEffect effect)
        {
            switch (effect)
            {
                case VfxWheelEffect.Dust: return Dust;
                case VfxWheelEffect.Spray: return Spray;
                case VfxWheelEffect.Mud: return Mud;
                default: return default;
            }
        }
    }

    /// <summary>Effect operations the wheel scheduler needs; the director supplies the VfxService-backed one.</summary>
    public interface IVfxWheelEffectSink
    {
        VfxHandle Acquire(VfxKey key, Vector3 position, Quaternion rotation, bool player);

        void Move(VfxHandle handle, Vector3 position, Quaternion rotation);

        void SetRate(VfxHandle handle, float rate01);

        void Release(VfxHandle handle, float fadeOutSeconds);

        bool IsLive(VfxHandle handle);

        void PlaySplash(Vector3 position, float strength01, bool player);

        void PlaySnow(Vector3 position, float strength01, bool player);
    }

    /// <summary>Resolves the surface under a rear wheel pair, including the existing water probe.</summary>
    public interface IVfxWheelSurfaceProbe
    {
        SurfaceKind Resolve(IVfxWheelSource source, out Vector3 point);
    }

    /// <summary>
    ///     Selection and lifetime rules for vehicle wheel trails. One looping handle per rear wheel pair, at most
    ///     one player vehicle plus the nearest four others in the Near band; the tick is allocation-free.
    /// </summary>
    public sealed class VfxWheelEmitters
    {
        public const int MaxVehicles = VfxWheelRules.MaxVehicles;
        public const int MaxHandles = MaxVehicles;
        public const int MaxOneShotsPerTick = 2;
        private const float ReleaseFadeSeconds = 0.5f;

        private sealed class Slot
        {
            public IVfxWheelSource Source;
            public VfxHandle Handle;
            public VfxWheelEffect Effect;
            public bool Held;
            public bool Player;
            public float Rate;
            public float NextOneShotAt;
        }

        private readonly IVfxWheelEffectSink _sink;
        private readonly IVfxWheelSurfaceProbe _probe;
        private readonly VfxWheelKeys _keys;
        private readonly Slot[] _allSlots = new Slot[MaxVehicles];
        private readonly Slot[] _slots = new Slot[MaxVehicles];
        private readonly Slot[] _nextSlots = new Slot[MaxVehicles];
        private readonly Slot[] _freeSlots = new Slot[MaxVehicles];
        private readonly IVfxWheelSource[] _wanted = new IVfxWheelSource[MaxVehicles];
        private readonly IVfxWheelSource[] _others = new IVfxWheelSource[VfxWheelRules.MaxOthers];
        private readonly float[] _otherDistances = new float[VfxWheelRules.MaxOthers];
        private int _slotCount;
        private int _freeSlotCount;
        private int _otherCount;

        public VfxWheelEmitters(IVfxWheelEffectSink sink, IVfxWheelSurfaceProbe probe, VfxWheelKeys keys)
        {
            _sink = sink;
            _probe = probe;
            _keys = keys;
            for (var i = 0; i < MaxVehicles; i++)
            {
                var slot = new Slot();
                _allSlots[i] = slot;
                _freeSlots[i] = slot;
            }

            _freeSlotCount = MaxVehicles;
        }

        public int SelectedCount { get; private set; }

        public int ActiveHandleCount { get; private set; }

        public int OneShotsThisTick { get; private set; }

        /// <summary>Runs one director tick (4 Hz), never per frame.</summary>
        public void Tick(float now, Vector3 cameraPosition, float rain01, IVfxWheelSourceCollection sources)
        {
            OneShotsThisTick = 0;
            BuildWanted(cameraPosition, sources);
            SyncSlots();
            for (var i = 0; i < _slotCount; i++) UpdateSlot(_slots[i], now, rain01);
            RecountHandles();
        }

        /// <summary>Releases every handle and forgets the selected set (world-session end).</summary>
        public void Reset()
        {
            for (var i = 0; i < _slotCount; i++)
            {
                ReleaseSlot(_slots[i], 0f);
                ClearSlot(_slots[i]);
                _slots[i] = null;
            }

            _slotCount = 0;
            _freeSlotCount = 0;
            for (var i = 0; i < _allSlots.Length; i++) _freeSlots[_freeSlotCount++] = _allSlots[i];
            SelectedCount = 0;
            ActiveHandleCount = 0;
            OneShotsThisTick = 0;
        }

        public bool IsSelected(IVfxWheelSource source)
        {
            if (source == null) return false;
            for (var i = 0; i < SelectedCount; i++)
            {
                if (ReferenceEquals(_wanted[i], source)) return true;
            }

            return false;
        }

        /// <summary>Returns the live looping handle for a selected vehicle, or default when it has none.</summary>
        public VfxHandle HandleFor(IVfxWheelSource source)
        {
            if (source == null) return default;
            for (var i = 0; i < _slotCount; i++)
            {
                if (!ReferenceEquals(_slots[i].Source, source)) continue;
                return _slots[i].Held ? _slots[i].Handle : default;
            }

            return default;
        }

        private void BuildWanted(Vector3 camera, IVfxWheelSourceCollection sources)
        {
            var wanted = 0;
            var player = FindPlayer(sources);
            if (player != null) _wanted[wanted++] = player;

            _otherCount = 0;
            var count = sources != null ? sources.Count : 0;
            var nearSquared = VfxWheelRules.NearBandMeters * VfxWheelRules.NearBandMeters;
            for (var i = 0; i < count; i++)
            {
                var candidate = sources.Get(i);
                if (!IsAlive(candidate) || ReferenceEquals(candidate, player) || candidate.IsPlayerVehicle) continue;
                var offset = candidate.RearWheelCenter - camera;
                var distanceSquared = offset.sqrMagnitude;
                if (distanceSquared > nearSquared) continue;
                AddOther(candidate, distanceSquared);
            }

            for (var i = 0; i < _otherCount && wanted < MaxVehicles; i++) _wanted[wanted++] = _others[i];
            for (var i = wanted; i < _wanted.Length; i++) _wanted[i] = null;
            SelectedCount = wanted;
        }

        private void AddOther(IVfxWheelSource source, float distanceSquared)
        {
            var last = VfxWheelRules.MaxOthers - 1;
            if (_otherCount == VfxWheelRules.MaxOthers && distanceSquared >= _otherDistances[last]) return;
            if (_otherCount < VfxWheelRules.MaxOthers) _otherCount++;

            var index = _otherCount - 1;
            while (index > 0 && _otherDistances[index - 1] > distanceSquared)
            {
                _otherDistances[index] = _otherDistances[index - 1];
                _others[index] = _others[index - 1];
                index--;
            }

            _otherDistances[index] = distanceSquared;
            _others[index] = source;
        }

        private void SyncSlots()
        {
            var write = 0;
            for (var read = 0; read < _slotCount; read++)
            {
                var slot = _slots[read];
                if (slot.Source != null && IsSelected(slot.Source))
                {
                    _nextSlots[write++] = slot;
                    continue;
                }

                ReleaseSlot(slot, ReleaseFadeSeconds);
                ClearSlot(slot);
                ReturnFreeSlot(slot);
            }

            for (var i = 0; i < SelectedCount; i++) write = AddNewSlot(_wanted[i], write);
            for (var i = 0; i < write; i++) _slots[i] = _nextSlots[i];
            for (var i = write; i < _slots.Length; i++) _slots[i] = null;
            _slotCount = write;
        }

        private int AddNewSlot(IVfxWheelSource source, int write)
        {
            if (IndexOfSource(_nextSlots, write, source) >= 0) return write;
            var slot = TakeFreeSlot();
            if (slot == null) return write;

            slot.Source = source;
            slot.Handle = default;
            slot.Effect = VfxWheelEffect.None;
            slot.Held = false;
            slot.Player = source.IsPlayerVehicle;
            slot.Rate = 0f;
            slot.NextOneShotAt = 0f;
            _nextSlots[write] = slot;
            return write + 1;
        }

        private void UpdateSlot(Slot slot, float now, float rain01)
        {
            var source = slot.Source;
            if (!IsAlive(source))
            {
                ReleaseSlot(slot, ReleaseFadeSeconds);
                ClearSlot(slot);
                return;
            }

            var surface = _probe.Resolve(source, out var point);
            var speed = source.IsGrounded ? source.ForwardSpeed : 0f;
            var rate = VfxWheelRules.RateFor(surface, speed, rain01);
            var effect = VfxWheelRules.EffectFor(surface, rain01);
            slot.Rate = rate;

            if (effect == VfxWheelEffect.Snow || effect == VfxWheelEffect.Splash)
            {
                ReleaseSlot(slot, ReleaseFadeSeconds);
                TryOneShot(slot, effect, point, speed, rate, now);
                return;
            }

            var position = WheelPosition(source, point, surface);
            var rotation = source.Rotation;
            if (slot.Held && (slot.Effect != effect || !VfxWheelRules.ShouldHold(true, rate)))
            {
                ReleaseSlot(slot, ReleaseFadeSeconds);
            }

            if (!slot.Held && effect != VfxWheelEffect.None && VfxWheelRules.ShouldHold(false, rate))
            {
                var handle = _sink.Acquire(_keys.KeyFor(effect), position, rotation, slot.Player);
                if (handle.IsValid)
                {
                    slot.Handle = handle;
                    slot.Held = true;
                    slot.Effect = effect;
                }
            }

            if (!slot.Held) return;
            if (!_sink.IsLive(slot.Handle))
            {
                slot.Handle = default;
                slot.Held = false;
                slot.Effect = VfxWheelEffect.None;
                return;
            }

            _sink.Move(slot.Handle, position, rotation);
            _sink.SetRate(slot.Handle, rate);
        }

        private void TryOneShot(Slot slot, VfxWheelEffect effect, Vector3 point, float speed, float rate, float now)
        {
            if (OneShotsThisTick >= MaxOneShotsPerTick) return;
            if (now < slot.NextOneShotAt) return;
            if (!VfxWheelRules.ShouldHold(false, rate)) return;

            if (effect == VfxWheelEffect.Splash) _sink.PlaySplash(point, VfxWheelRules.StrengthFor(speed), slot.Player);
            else _sink.PlaySnow(point, VfxWheelRules.StrengthFor(speed), slot.Player);
            OneShotsThisTick++;
            slot.NextOneShotAt = now + VfxWheelRules.OneShotIntervalSeconds;
        }

        private void ReleaseSlot(Slot slot, float fadeOutSeconds)
        {
            if (slot.Held && slot.Handle.IsValid && _sink.IsLive(slot.Handle)) _sink.Release(slot.Handle, fadeOutSeconds);
            slot.Handle = default;
            slot.Held = false;
            slot.Effect = VfxWheelEffect.None;
        }

        private void RecountHandles()
        {
            var count = 0;
            for (var i = 0; i < _slotCount; i++)
            {
                if (_slots[i].Held && _slots[i].Handle.IsValid) count++;
            }

            ActiveHandleCount = count;
        }

        private Slot TakeFreeSlot()
        {
            if (_freeSlotCount <= 0) return null;
            _freeSlotCount--;
            return _freeSlots[_freeSlotCount];
        }

        private void ReturnFreeSlot(Slot slot)
        {
            if (_freeSlotCount >= _freeSlots.Length) return;
            _freeSlots[_freeSlotCount] = slot;
            _freeSlotCount++;
        }

        private static int IndexOfSource(Slot[] slots, int count, IVfxWheelSource source)
        {
            for (var i = 0; i < count; i++)
            {
                if (ReferenceEquals(slots[i].Source, source)) return i;
            }

            return -1;
        }

        private static IVfxWheelSource FindPlayer(IVfxWheelSourceCollection sources)
        {
            if (sources == null) return null;
            var count = sources.Count;
            for (var i = 0; i < count; i++)
            {
                var source = sources.Get(i);
                if (IsAlive(source) && source.IsPlayerVehicle) return source;
            }

            return null;
        }

        private static Vector3 WheelPosition(IVfxWheelSource source, Vector3 point, SurfaceKind surface)
        {
            if (surface == SurfaceKind.Water) return point;
            return source.RearWheelCenter;
        }

        private static void ClearSlot(Slot slot)
        {
            slot.Source = null;
            slot.Handle = default;
            slot.Effect = VfxWheelEffect.None;
            slot.Held = false;
            slot.Player = false;
            slot.Rate = 0f;
            slot.NextOneShotAt = 0f;
        }

        private static bool IsAlive(IVfxWheelSource source)
        {
            if (source == null) return false;
            return !(source is Object unityObject) || unityObject != null;
        }
    }
}
