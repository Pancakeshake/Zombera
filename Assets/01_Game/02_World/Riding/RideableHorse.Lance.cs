// Scope: the horse-side seams the couched lance needs — speed loss after a hit and the seated pose flag.
using UnityEngine;
using Zombera.Riding;

namespace Zombera.World.Riding
{
    public sealed partial class RideableHorse
    {
        /// <summary>
        ///     Set by <see cref="RidingService" /> each frame. The saddle pose reads it; it never changes the
        ///     model itself, so a couched rider still moves exactly as the horse model says.
        /// </summary>
        public bool LanceCouched { get; private set; }

        /// <summary>Called by the riding host when the couch latch opens or drops.</summary>
        internal void SetLanceCouched(bool couched)
        {
            LanceCouched = couched;
        }

        /// <summary>The rider's skill effects, already re-read on every paid Riding XP flush.</summary>
        public RidingSkillEffects Effects => _effects;

        /// <summary>Planar velocity from the model's yaw and speed, used for knockback along the charge.</summary>
        public Vector3 VelocityXZ
        {
            get
            {
                var radians = _state.YawDegrees * Mathf.Deg2Rad;
                return new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians)) * _state.Speed;
            }
        }

        /// <summary>Lance hit: the horse keeps 85% of its speed and never breaks or crashes.</summary>
        public void ApplyLanceSpeedLoss()
        {
            _state.Speed = LanceModel.SpeedAfterHit(_state.Speed, _tuning);
        }
    }
}
