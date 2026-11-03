// Scope: F1b-1 world fire - the live VfxService adapter behind IFireVisualPort.
using UnityEngine;
using Zombera.Fire;
using Zombera.Vfx;

namespace Zombera.World.Fire
{
    /// <summary>
    ///     Maps a fire's logical tier and visual priority onto the live VFX facade. Integer handles are
    ///     indices into a preallocated table, so Move/SetIntensity/IsVisible never allocate; 0 always
    ///     means "no visual right now". A missing key or an invalid VfxHandle also yields 0.
    /// </summary>
    public sealed class FireVfxAdapter : IFireVisualPort
    {
        private const int TierCount = 4;
        private const int Capacity = 64;
        private const float BaseScale = 0.6f;
        private const float IntensityScale = 0.4f;

        private static readonly IFireVfxService LiveService = new VfxServiceBridge();

        private readonly IFireVfxService _service;
        private readonly VfxKey[] _keys = new VfxKey[TierCount];
        private readonly bool[] _keyResolved = new bool[TierCount];
        private readonly VfxHandle[] _handles = new VfxHandle[Capacity];
        private readonly int[] _freeSlots = new int[Capacity];

        private int _freeCount;

        public FireVfxAdapter() : this(LiveService)
        {
        }

        internal FireVfxAdapter(IFireVfxService service)
        {
            _service = service;
            for (var i = 0; i < Capacity; i++) _freeSlots[i] = i;
            _freeCount = Capacity;
        }

        public int Acquire(FireTier tier, Vector3 pos, Quaternion rot, FireVisualPriority priority)
        {
            if (_service == null) return 0;

            var index = (int)tier;
            if ((uint)index >= TierCount) return 0;

            var key = ResolveKey(tier, index);
            var vfxPriority = ToVfxPriority(priority);
            var handle = _service.Acquire(key, pos, rot, vfxPriority);
            if (!handle.IsValid) return 0;
            if (_freeCount == 0)
            {
                _service.Release(handle, 0f);
                return 0;
            }

            var slot = _freeSlots[--_freeCount];
            _handles[slot] = handle;
            _service.RequestLight(handle, vfxPriority);
            return slot + 1;
        }

        public void Move(int h, Vector3 pos, Quaternion rot)
        {
            if (!TryGetHandle(h, out _, out var handle)) return;

            _service.Move(handle, pos, rot);
        }

        public void SetIntensity(int h, float intensity01)
        {
            if (!TryGetHandle(h, out _, out var handle)) return;

            _service.SetRate(handle, intensity01);
            _service.SetScale(handle, BaseScale + IntensityScale * intensity01);
        }

        public void Release(int h, float fadeSeconds)
        {
            if (!TryGetHandle(h, out var slot, out var handle)) return;

            _service.Release(handle, fadeSeconds);
            _handles[slot] = default;
            _freeSlots[_freeCount] = slot;
            _freeCount++;
        }

        public bool IsVisible(int h)
        {
            return TryGetHandle(h, out _, out var handle) && _service.IsVisible(handle);
        }

        private VfxKey ResolveKey(FireTier tier, int index)
        {
            if (_keyResolved[index]) return _keys[index];

            var id = KeyIdFor(tier);
            if (string.IsNullOrEmpty(id)) return default;

            _keys[index] = _service.Key(id);
            _keyResolved[index] = true;
            return _keys[index];
        }

        private bool TryGetHandle(int h, out int slot, out VfxHandle handle)
        {
            slot = h - 1;
            handle = default;
            if (_service == null || slot < 0 || slot >= Capacity) return false;

            handle = _handles[slot];
            return handle.IsValid;
        }

        private static string KeyIdFor(FireTier tier)
        {
            switch (tier)
            {
                case FireTier.Small: return "fire.small";
                case FireTier.Medium: return "fire.medium";
                case FireTier.Big: return "fire.big";
                case FireTier.Floor: return "fire.floor.01";
                default: return null;
            }
        }

        private static VfxPriority ToVfxPriority(FireVisualPriority priority)
        {
            switch (priority)
            {
                case FireVisualPriority.PlayerBase: return VfxPriority.PlayerBase;
                case FireVisualPriority.ActiveCombat: return VfxPriority.ActiveCombat;
                default: return VfxPriority.WorldDressing;
            }
        }

        internal interface IFireVfxService
        {
            VfxKey Key(string id);

            VfxHandle Acquire(VfxKey key, Vector3 position, Quaternion rotation, VfxPriority priority);

            void Move(VfxHandle handle, Vector3 position, Quaternion rotation);

            void SetScale(VfxHandle handle, float scale);

            void SetRate(VfxHandle handle, float rate01);

            void Release(VfxHandle handle, float fadeOutSeconds);

            bool IsVisible(VfxHandle handle);

            bool RequestLight(VfxHandle handle, VfxPriority priority);
        }

        private sealed class VfxServiceBridge : IFireVfxService
        {
            public VfxKey Key(string id) => VfxService.Key(id);

            public VfxHandle Acquire(VfxKey key, Vector3 position, Quaternion rotation, VfxPriority priority) =>
                VfxService.Acquire(key, position, rotation, priority);

            public void Move(VfxHandle handle, Vector3 position, Quaternion rotation) =>
                VfxService.Move(handle, position, rotation);

            public void SetScale(VfxHandle handle, float scale) => VfxService.SetScale(handle, scale);

            public void SetRate(VfxHandle handle, float rate01) => VfxService.SetRate(handle, rate01);

            public void Release(VfxHandle handle, float fadeOutSeconds) =>
                VfxService.Release(handle, fadeOutSeconds);

            public bool IsVisible(VfxHandle handle) => VfxService.IsVisible(handle);

            public bool RequestLight(VfxHandle handle, VfxPriority priority) =>
                VfxService.RequestLight(handle, priority);
        }
    }
}
