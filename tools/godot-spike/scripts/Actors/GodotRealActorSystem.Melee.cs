// Plays non-looping authored melee motions and layers the simulation's guard over locomotion.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotRealActorSystem
    {
        // The final pose crossfades into locomotion or the queued follow-up.
        private const double RecoveryBlendSeconds = 0.055;
        private AnimationPlayer _meleeAnimator;
        private string _meleeClip;
        private bool _blocking;
        internal string ActiveMeleeAttackClip => IsMeleeMotionActive ? _meleeClip : null;
        internal double MeleeAttackPhase => ActiveMeleeAttackClip == null ? 0.0
            : _meleeAnimator.CurrentAnimationPosition / _meleeAnimator.CurrentAnimationLength;

        internal bool IsMeleeMotionActive
        {
            get
            {
                if (_meleeClip == null) return false;
                if (_meleeAnimator == _characters.PlayerLocomotion.Animator && GodotObject.IsInstanceValid(_meleeAnimator)
                    && _meleeAnimator.IsPlaying() && _meleeAnimator.CurrentAnimation == _meleeClip
                    && _meleeAnimator.CurrentAnimationPosition < _meleeAnimator.CurrentAnimationLength - RecoveryBlendSeconds)
                    return true;
                _meleeClip = null;
                return false;
            }
        }

        internal string PlayMeleeAttack(string weapon, int comboIndex)
        {
            var key = string.IsNullOrEmpty(weapon) ? _activeWeaponKey : ResolveHeldWeaponKey(weapon);
            var clip = GodotSurvivorMeleeClips.Attack(key, comboIndex);
            var anim = _characters.PlayerLocomotion.Animator;
            if (anim == null || !anim.HasAnimation(clip)) return null;
            ClearOneShotAction();
            _characters.PlayerGuard?.SetGuard(anim, null);
            _meleeAnimator = anim;
            _meleeClip = clip;
            var resource = anim.GetAnimation(clip);
            resource.LoopMode = Animation.LoopModeEnum.None;
            var restart = anim.CurrentAnimation == clip;
            anim.SpeedScale = 1f;
            anim.Play(clip, 0.09);
            if (restart) anim.Seek(0.0, true);
            return clip;
        }

        private void PlayGuardContact(string key)
        {
            if (!IsOneShotActionActive)
                _characters.PlayerGuard?.PlayContact(_characters.PlayerLocomotion.Animator, GodotSurvivorMeleeClips.GuardHit(key));
        }

        internal void SetMeleeGuard(bool blocking)
        {
            _blocking = blocking;
            RefreshMeleeGuard();
        }

        private void RefreshMeleeGuard()
        {
            var guard = _characters.PlayerGuard;
            if (guard == null) return;
            var clip = _blocking && !IsOneShotActionActive ? GodotSurvivorMeleeClips.Guard(_activeWeaponKey) : null;
            guard.SetGuard(_characters.PlayerLocomotion.Animator, clip);
        }
    }
}
