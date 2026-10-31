// Scope: mounted combat seams — the IMountMotion every weapon reads, and the shot collider's ridden state.
using UnityEngine;
using Zombera.Characters.Riding;
using Zombera.Riding;

namespace Zombera.World.Riding
{
    public sealed partial class RideableHorse : IMountMotion
    {
        private BoxCollider _shotCollider;

        /// <summary>Mount speed over the Riding-scaled gallop top speed; zero with the agent off.</summary>
        public float SpeedRatio => MountedAccuracy.SpeedRatio(_state.Speed, _effects.GallopTopSpeed);

        /// <summary>Spread multiplier read from the horse's own speed, not the disabled rider agent.</summary>
        public float GunSpreadMultiplier => MountedAccuracy.GunSpreadMultiplier(SpeedRatio, in _effects);

        /// <summary>Horse yaw in Unity degrees, shared with the firing arc and the saddle aim pose.</summary>
        public float YawDegrees => _state.YawDegrees;

        /// <summary>
        ///     The ridden body is a contact/crash damage source only: its root box is off so it cannot block
        ///     the rider's own shots or every melee line-of-sight cast to the rider. Riderless it is shootable.
        /// </summary>
        private void SetShotColliderEnabled(bool enabled)
        {
            if (_shotCollider == null) _shotCollider = GetComponent<BoxCollider>();
            if (_shotCollider != null) _shotCollider.enabled = enabled;
        }
    }
}
