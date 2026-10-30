// Accumulated recoil bloom in degrees: one add per shot, linear recovery over time.
using System;

namespace Zombera.Combat.Firearms
{
    public struct RecoilBloom
    {
        private float _degrees;

        public float Degrees => _degrees;

        public void AddShot(float perShotDegrees, float maxDegrees)
        {
            if (!(perShotDegrees > 0f))
            {
                return;
            }

            var cap = maxDegrees > 0f ? maxDegrees : 0f;
            var next = _degrees + perShotDegrees;
            _degrees = next > cap ? cap : next;
        }

        public void Decay(float deltaSeconds, float recoveryDegreesPerSecond)
        {
            if (!(deltaSeconds > 0f) || !(_degrees > 0f))
            {
                return;
            }

            var next = _degrees - (recoveryDegreesPerSecond * deltaSeconds);
            _degrees = next > 0f ? next : 0f;
        }

        public void Reset()
        {
            _degrees = 0f;
        }
    }
}
