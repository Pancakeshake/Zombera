// Fading partial: fixed-capacity delayed pool returns for Release and 0.3 s LOD swaps.
using UnityEngine;

namespace Zombera.Vfx.Runtime
{
    public sealed partial class VfxDirector
    {
        private const int FadeCapacity = 128;
        private readonly VfxInstance[] _fadeInstances = new VfxInstance[FadeCapacity];
        private readonly float[] _fadeReturnTimes = new float[FadeCapacity];
        private int _fadeCount;

        private void ScheduleFade(VfxInstance instance, float seconds)
        {
            if (instance == null) return;
            instance.StopEmitting();

            if (seconds <= 0f || _fadeCount >= FadeCapacity)
            {
                ReturnFadeInstance(instance);
                return;
            }

            _fadeInstances[_fadeCount] = instance;
            _fadeReturnTimes[_fadeCount] = Time.time + seconds;
            _fadeCount++;
        }

        private void FadeOutInstance(int slot, float seconds)
        {
            var instance = _slotInstances[slot];
            if (instance == null) return;

            _slotInstances[slot] = null;
            ScheduleFade(instance, seconds);
        }

        private void DrainFades(float now)
        {
            var index = 0;
            while (index < _fadeCount)
            {
                if (_fadeReturnTimes[index] > now)
                {
                    index++;
                    continue;
                }

                var instance = _fadeInstances[index];
                _fadeCount--;
                _fadeInstances[index] = _fadeInstances[_fadeCount];
                _fadeReturnTimes[index] = _fadeReturnTimes[_fadeCount];
                _fadeInstances[_fadeCount] = null;
                ReturnFadeInstance(instance);
            }
        }

        private void FlushFades()
        {
            for (var i = 0; i < _fadeCount; i++)
            {
                var instance = _fadeInstances[i];
                _fadeInstances[i] = null;
                ReturnFadeInstance(instance);
            }

            _fadeCount = 0;
        }

        private static void ReturnFadeInstance(VfxInstance instance)
        {
            if (instance == null) return;
            if (instance.Owner != null) instance.Owner.Release(instance);
        }
    }
}
