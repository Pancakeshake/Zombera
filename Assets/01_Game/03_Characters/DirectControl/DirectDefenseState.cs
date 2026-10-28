// Scope: pure block/dodge timing state with caller-injected time so it can be tested offline.

#region

using UnityEngine;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Block hold, dodge window, cooldown and i-frame bookkeeping. Nothing here reads Unity time:
    ///     every transition is driven by the <c>now</c> the caller supplies.
    /// </summary>
    public sealed class DirectDefenseState
    {
        private readonly DirectDefenseTuning _tuning;

        private float _now;
        private bool _blockHeld;
        private bool _blocking;
        private bool _dodging;
        private float _dodgeStartTime;
        private float _dodgeEndTime;
        private float _cooldownEndTime;
        private Vector3 _dodgeDirection;

        public DirectDefenseState(DirectDefenseTuning tuning)
        {
            _tuning = tuning;
        }

        public bool IsBlocking => _blocking;
        public bool IsDodging => _dodging;

        /// <summary>True from the dodge start until the i-frame window elapses (start inclusive, end exclusive).</summary>
        public bool IsInvulnerable => _dodging && _now - _dodgeStartTime < _tuning.dodgeIFrameSeconds;

        public Vector3 DodgeVelocity
        {
            get
            {
                if (!_dodging) return Vector3.zero;

                var duration = Mathf.Max(0.0001f, _tuning.dodgeDurationSeconds);
                return _dodgeDirection * (_tuning.dodgeDistance / duration);
            }
        }

        public float MoveSpeedMultiplier => _blocking ? _tuning.blockMoveSpeedMultiplier : 1f;

        public bool CanAttack => !_blocking && !_dodging;

        public void SetBlockHeld(bool held, float now)
        {
            _now = now;
            _blockHeld = held;
            _blocking = held && !_dodging;
        }

        public bool TryStartDodge(Vector3 worldDir, float now)
        {
            if (IsDodgingAt(now)) return false;
            if (now < _cooldownEndTime) return false;
            if (_tuning.dodgeDurationSeconds <= 0f) return false;

            var planar = new Vector3(worldDir.x, 0f, worldDir.z);
            if (planar.sqrMagnitude < 0.0001f) return false;

            _now = now;
            _dodging = true;
            _dodgeStartTime = now;
            _dodgeEndTime = now + _tuning.dodgeDurationSeconds;
            _cooldownEndTime = now + Mathf.Max(0f, _tuning.dodgeCooldownSeconds);
            _dodgeDirection = planar.normalized;

            // A dodge cancels a held block; the player must press block again afterwards.
            _blockHeld = false;
            _blocking = false;

            return true;
        }

        public void Tick(float now)
        {
            _now = now;

            if (_dodging && now >= _dodgeEndTime) _dodging = false;

            _blocking = _blockHeld && !_dodging;
        }

        public float CooldownRemaining(float now)
        {
            return Mathf.Max(0f, _cooldownEndTime - now);
        }

        private bool IsDodgingAt(float now)
        {
            return _dodging && now < _dodgeEndTime;
        }
    }
}
