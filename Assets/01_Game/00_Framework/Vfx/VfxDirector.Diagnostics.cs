// Diagnostics partial: allocation-free counters for the play-mode slot probe.
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        private int _budgetRejects;
        private int _budgetEvictions;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private long _devTickAllocBytes;
        private int _devPoolGrowths;
        private int _devFootstepsPlayed;
        private float _devRainOverride = -1f;

        public static float DevRainOverride
        {
            get { return _instance != null ? _instance._devRainOverride : -1f; }
            set
            {
                if (_instance != null) _instance._devRainOverride = value;
            }
        }

        public static bool DevPushRipple(Vector3 position, float strength)
        {
            var director = _instance;
            if (director == null) return false;
            director._ripples.Push(position, Time.time, strength);
            return true;
        }

        public static void DevClearRipples()
        {
            var director = _instance;
            if (director != null) director._ripples.Clear();
        }

        public static int DevRippleLiveCount
        {
            get
            {
                var director = _instance;
                return director != null ? director._ripples.CountLive(Time.time, VfxRippleRules.Lifetime) : 0;
            }
        }

        public static long DevTickAllocBytes
        {
            get { return _instance != null ? _instance._devTickAllocBytes : 0L; }
        }

        public static int DevPoolGrowths
        {
            get { return _instance != null ? _instance._devPoolGrowths : 0; }
        }

        public static int DevFootstepsPlayed
        {
            get { return _instance != null ? _instance._devFootstepsPlayed : 0; }
        }

        public static bool DevDustMotesHeld
        {
            get { return _instance != null && _instance._dustMotesHandle.IsValid; }
        }

        public static float DevCameraHeightAboveGround
        {
            get { return _instance != null ? _instance._dustMotesHeight : -1f; }
        }

        /// <summary>Per-handle band, live screen fill and grant for the slot probe's per-key report.</summary>
        public static bool DevTryGetKeyState(
            VfxHandle handle,
            out VfxLodBand band,
            out float screenFill,
            out VfxGrant grant)
        {
            band = VfxLodBand.Cull;
            screenFill = 0f;
            grant = VfxGrant.None;
            var director = _instance;
            if (director == null || !director.TryGetSlot(handle, out var slot)) return false;

            band = director._slotBands[slot];
            screenFill = director._budget.GetScreenFill(slot);
            grant = director._budget.GetGrant(slot);
            return true;
        }

        /// <summary>Accumulates allocations made by one per-frame director body.</summary>
        private struct DevTickScope : System.IDisposable
        {
            private readonly VfxDirector _owner;
            private readonly long _start;

            public DevTickScope(VfxDirector owner)
            {
                _owner = owner;
                _start = System.GC.GetAllocatedBytesForCurrentThread();
            }

            public void Dispose()
            {
                if (_owner != null)
                    _owner._devTickAllocBytes += System.GC.GetAllocatedBytesForCurrentThread() - _start;
            }
        }
#endif

        public static bool TryGetDiagnostics(out VfxDiagnostics diagnostics)
        {
            var director = _instance;
            if (director == null)
            {
                diagnostics = default;
                return false;
            }

            director.FillDiagnostics(out diagnostics);
            return true;
        }

        public static void CopyCategoryActive(int[] into)
        {
            var director = _instance;
            if (director != null) director._budget.CopyCategoryActive(into);
        }

        private void FillDiagnostics(out VfxDiagnostics diagnostics)
        {
            var oneShots = 0;
            var longLived = 0;
            var visibleLongLived = 0;
            var lights = 0;

            for (var slot = 0; slot < _handleTable.Capacity; slot++)
            {
                if (!_liveHandles[slot].IsValid) continue;

                if (_budget.HasLight(slot)) lights++;

                if (!_slotLongLived[slot])
                {
                    oneShots++;
                    continue;
                }

                longLived++;
                if (_slotInstances[slot] != null) visibleLongLived++;
            }

            var pooled = 0;
            foreach (var pair in _pools) pooled += pair.Value.Created;
            foreach (var pair in _strippedPools) pooled += pair.Value.Created;

            diagnostics = new VfxDiagnostics(
                oneShots,
                longLived,
                visibleLongLived,
                lights,
                _pools.Count + _strippedPools.Count,
                pooled,
                _budgetRejects,
                _budgetEvictions);
        }
    }
}
