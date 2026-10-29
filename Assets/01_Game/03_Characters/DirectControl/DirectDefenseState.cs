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
        private bool _blockNeedsRelease;
        private bool _raiseAllowed;
        private bool _dodging;
        private float _dodgeStartTime;
        private float _dodgeEndTime;
        private float _cooldownEndTime;
        private float _blockStartedTime = float.NegativeInfinity;
        private float _blockLockoutEndTime = float.NegativeInfinity;
        private float _stunEndTime = float.NegativeInfinity;
        private Vector3 _dodgeDirection;

        public DirectDefenseState(DirectDefenseTuning tuning)
        {
            _tuning = tuning;
        }

        public bool IsBlocking => _blocking;
        public bool IsDodging => _dodging;

        /// <summary>Time of the last false-to-true transition of <see cref="IsBlocking" />.</summary>
        public float BlockStartedTime => _blockStartedTime;

        /// <summary>True while a block break stun is in force, measured against the last <c>now</c>.</summary>
        public bool IsStunned => _now < _stunEndTime;

        /// <summary>True while a broken block refuses to re-raise, measured against the last <c>now</c>.</summary>
        public bool IsBlockLockedOut => _now < _blockLockoutEndTime;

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

        public float MoveSpeedMultiplier =>
            IsStunned ? 0f : _blocking ? _tuning.blockMoveSpeedMultiplier : 1f;

        public bool CanAttack => !_blocking && !_dodging && !IsStunned;

        /// <summary>
        ///     Stores the held state and whether stamina currently permits the rising edge. A block that
        ///     is already up ignores <paramref name="raiseAllowed" />, so it keeps draining to 0 as before.
        /// </summary>
        public void SetBlockHeld(bool held, float now, bool raiseAllowed = true)
        {
            _now = now;
            if (!held) _blockNeedsRelease = false;
            _blockHeld = held;
            _raiseAllowed = raiseAllowed;
            RefreshBlocking(now);
        }

        /// <summary>
        ///     Drops the block now and refuses a new one for <paramref name="lockoutSeconds" /> while
        ///     stunning the unit for <paramref name="stunSeconds" />. A held button stays down: the latch
        ///     clears only on release, so a new press (release, then hold) is required after the lockout.
        /// </summary>
        public void ForceBlockBreak(float lockoutSeconds, float stunSeconds, float now)
        {
            _now = now;
            _blocking = false;
            _blockNeedsRelease = true;
            _blockLockoutEndTime = now + Mathf.Max(0f, lockoutSeconds);
            _stunEndTime = now + Mathf.Max(0f, stunSeconds);
        }

        public bool TryStartDodge(Vector3 worldDir, float now)
        {
            if (IsDodgingAt(now)) return false;
            if (now < _cooldownEndTime) return false;
            if (IsStunnedAt(now)) return false;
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

            RefreshBlocking(now);
        }

        public float CooldownRemaining(float now)
        {
            return Mathf.Max(0f, _cooldownEndTime - now);
        }

        private void RefreshBlocking(float now)
        {
            var wasBlocking = _blocking;
            var eligible = _blockHeld && !_blockNeedsRelease && !_dodging && !IsStunnedAt(now) &&
                now >= _blockLockoutEndTime;

            // Hysteresis: only a fresh raise (or an already-up block) needs raiseAllowed; a block that is
            // up stays up while eligible, which lets it drain all the way to the stamina break.
            _blocking = eligible && (wasBlocking || _raiseAllowed);

            if (_blocking && !wasBlocking) _blockStartedTime = now;
        }

        private bool IsDodgingAt(float now)
        {
            return _dodging && now < _dodgeEndTime;
        }

        private bool IsStunnedAt(float now)
        {
            return now < _stunEndTime;
        }
    }
}
