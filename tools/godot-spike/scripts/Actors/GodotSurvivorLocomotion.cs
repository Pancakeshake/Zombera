// Playback of the lead survivor's authored ground gaits and stationary poses.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotSurvivorLocomotion
    {
        internal AnimationPlayer Animator { get; private set; }
        private string _walk, _jog, _sprint, _idle, _crouchWalk, _crouchIdle;
        private bool _female;

        internal void Bind(AnimationPlayer animator, bool female = false)
        {
            Animator = animator;
            _female = female;
            if (animator == null) return;
            _idle = GodotCharacterRigPool.ResolveAvailableClip(animator, "Idle");
            _walk = GodotCharacterRigPool.ResolveAvailableClip(animator, "Walk");
            _jog = GodotCharacterRigPool.ResolveAvailableClip(animator, "Jog");
            _sprint = GodotCharacterRigPool.ResolveAvailableClip(animator, "Sprint");
            _crouchWalk = GodotStealthAndAdaptiveAudioSystem.FindCrouchAnimClip(animator, true);
            _crouchIdle = GodotStealthAndAdaptiveAudioSystem.FindCrouchAnimClip(animator, false);
        }

        // Returns true when a crouched survivor needs the procedural fallback.
        internal bool Play(float speed, bool crouched, string aimClip = null, float actorScale = 1f, float? gaitSpeed = null)
        {
            if (Animator == null) return crouched;
            var strideSpeed = speed / actorScale;
            var moving = speed >= 0.15f;
            var crouchClip = crouched ? (moving ? _crouchWalk : _crouchIdle) : null;
            var previous = Animator.CurrentAnimation;
            var clip = crouchClip ?? (moving ? MovingClip((gaitSpeed ?? speed) / actorScale, previous) : aimClip ?? _idle);
            if (!string.IsNullOrEmpty(clip)) PlayLoop(clip, previous, strideSpeed);
            return crouched && crouchClip == null;
        }

        private string MovingClip(float speed, string previous)
        {
            if (speed >= (previous == _sprint ? 5.5f : 5.8f)) return _sprint;
            return speed >= (previous == _jog ? 2.0f : 2.2f) ? _jog : _walk;
        }

        // Median backwards speed of a low toe on each exported rig, in metres per second.
        private float ReferenceSpeed(string clip) => clip switch
        {
            "Walk" => _female ? 0.92f : 0.94f,
            "Jog" or "Run" => _female ? 5.61f : 5.72f,
            "Sprint" => _female ? 6.49f : 6.80f,
            "CrouchWalk" => _female ? 0.72f : 0.69f,
            _ => 0f
        };

        // Normalized time at the left foot's furthest lead over the right.
        private static double LeftFootLead(string clip) => clip switch
        {
            "Walk" or "Jog" => 0.0,
            "Sprint" => 0.900,
            "CrouchWalk" => 0.148,
            _ => -1.0
        };

        private void PlayLoop(string clip, string previous, float speed)
        {
            var reference = ReferenceSpeed(clip);
            Animator.SpeedScale = reference > 0f ? Math.Clamp(speed / reference, 0.2f, 2.6f) : 1f;
            var playing = Animator.IsPlaying();
            if (playing && previous == clip) return;
            var resource = Animator.GetAnimation(clip);
            if (resource.LoopMode == Animation.LoopModeEnum.None)
                resource.LoopMode = Animation.LoopModeEnum.Linear;

            var start = playing ? StartPhase(previous, clip) : -1.0;
            var phase = start >= 0.0 ? start : playing ? TransferPhase(previous, clip) : -1.0;
            var fade = start >= 0.0 && (clip == _jog || clip == _sprint) ? 0.08 : 0.16;
            Animator.Play(clip, playing ? fade : 0.0);
            if (phase >= 0.0) Animator.Seek(phase * resource.Length);
        }

        private double StartPhase(string previous, string next)
        {
            if (previous == _crouchIdle && next == _crouchWalk) return 0.014;
            if (previous != _idle) return -1.0;
            // Both rigs can push off the left forefoot here as the stationary pose blends away.
            if (next == _jog) return 0.095;
            if (next == _sprint) return 0.105;
            return next == _walk ? 0.12 : -1.0;
        }

        private double TransferPhase(string previous, string next)
        {
            var from = LeftFootLead(previous);
            var to = LeftFootLead(next);
            if (from < 0.0 || to < 0.0 || Animator.CurrentAnimationLength <= 0.0) return -1.0;
            var phase = Animator.CurrentAnimationPosition / Animator.CurrentAnimationLength + to - from;
            return phase - Math.Floor(phase);
        }
    }
}
