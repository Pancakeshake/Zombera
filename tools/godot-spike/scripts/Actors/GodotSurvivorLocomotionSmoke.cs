// Headless regression checks on the loaded survivor's AnimationPlayer.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotSurvivorLocomotionSmoke
    {
        private const double Tick = 1.0 / 60.0;

        internal static bool Run(GodotRealActorSystem actors)
        {
            var playback = actors?.Characters.PlayerLocomotion;
            var animator = playback?.Animator;
            if (animator == null)
            {
                GD.Print("[SurvivorLocomotion] SelfTest=FAIL Missing survivor AnimationPlayer");
                return false;
            }
            var originalClip = animator.CurrentAnimation;
            var originalPosition = animator.IsPlaying() ? animator.CurrentAnimationPosition : 0.0;
            var originalSpeed = animator.SpeedScale;
            try
            {
                animator.Stop();
                CheckGaits(playback);
                CheckStart(playback, 1.4f, false, 0.12);
                CheckStart(playback, 4.4f, false, 0.095);
                CheckStart(playback, 7.4f, false, 0.105);
                CheckStart(playback, 0.7f, true, 0.014);
                CheckSprintOnLongFrame(playback);
                CheckHeldAim(playback, actors);
                CheckActionHandback(playback, actors);
                GD.Print("[SurvivorLocomotion] SelfTest=PASS GaitTransfers=4 GroundStarts=4 WalkCadence=PASS HeldAim=PASS ReloadHandback=PASS");
                return true;
            }
            catch (InvalidOperationException e)
            {
                GD.Print($"[SurvivorLocomotion] SelfTest=FAIL {e.Message}");
                return false;
            }
            finally
            {
                actors.ClearReloadOneShot();
                animator.Stop();
                animator.SpeedScale = originalSpeed;
                if (!string.IsNullOrEmpty(originalClip))
                {
                    animator.Play(originalClip, 0.0);
                    animator.Seek(originalPosition, true);
                }
            }
        }

        private static void CheckGaits(GodotSurvivorLocomotion playback)
        {
            var animator = playback.Animator;
            // The two exported walking clips travel 0.92–0.94 m per second at authored rate.
            playback.Play(1.4f, false);
            animator.Advance(0.0);
            Require(animator.CurrentAnimation == "Walk", $"Expected Walk, got {animator.CurrentAnimation}");
            Require(Math.Abs(animator.SpeedScale - 1.5f) < 0.025f, $"Walk cadence at 1.4 m/s was {animator.SpeedScale:F4}");
            CheckSteady(playback, 1.4f, "Walk");

            // These pairs include the measured offset between the two left-foot lead poses.
            CheckTransfer(playback, "Jog", 4.5f, false, 0.37, 0.37);
            CheckTransfer(playback, "Sprint", 6.8f, false, 0.41, 0.31);
            CheckTransfer(playback, "CrouchWalk", 0.8f, true, 0.83, 0.078);
            CheckTransfer(playback, "Walk", 1.4f, false, 0.065, 0.917);
        }

        private static void CheckStart(GodotSurvivorLocomotion playback, float speed, bool crouched, double expectedPhase)
        {
            playback.Play(0f, crouched);
            playback.Animator.Advance(0.25);
            playback.Play(speed, crouched);
            playback.Animator.Advance(0.0);
            CheckPhase(playback.Animator, expectedPhase);
        }

        private static void CheckTransfer(GodotSurvivorLocomotion playback, string next, float speed, bool crouched, double startPhase, double expectedPhase)
        {
            var animator = playback.Animator;
            animator.Seek(startPhase * animator.CurrentAnimationLength, true);
            playback.Play(speed, crouched);
            animator.Advance(0.0);
            Require(animator.CurrentAnimation == next, $"Expected {next}, got {animator.CurrentAnimation}");
            CheckPhase(animator, expectedPhase);
            var duration = animator.CurrentAnimationLength;
            var rate = animator.SpeedScale;
            animator.Advance(Tick);
            CheckPhase(animator, expectedPhase + Tick * rate / duration);
            animator.Advance(0.2);
            CheckPhase(animator, expectedPhase + (Tick + 0.2) * rate / duration);
        }

        private static void CheckHeldAim(GodotSurvivorLocomotion playback, GodotRealActorSystem actors)
        {
            var animator = playback.Animator;
            playback.Play(0f, false);
            animator.Advance(0.0);
            Require(animator.CurrentAnimation == "Idle" && animator.SpeedScale == 1f, "Idle did not resume at normal speed");
            var aim = actors.ResolveAimAnimationClip(animator, "pistol");
            Require(!string.IsNullOrEmpty(aim), "Missing standing pistol aim");
            playback.Play(1.4f, false);
            playback.Play(0f, false, aim);
            animator.Advance(0.0);
            Require(animator.SpeedScale == 1f, $"Aim retained gait cadence {animator.SpeedScale:F4}");
            CheckSteady(playback, 0f, aim, aim);
        }

        private static void CheckSprintOnLongFrame(GodotSurvivorLocomotion playback)
        {
            var animator = playback.Animator;
            playback.Play(7.4f, false, gaitSpeed: 7.4f);
            animator.Advance(Tick);
            playback.Play(4.9f, false, gaitSpeed: 7.4f);
            Require(animator.CurrentAnimation == "Sprint" && animator.SpeedScale < 1f,
                "A long sprint frame must keep the gait and slow the cadence");
            playback.Play(5.65f, false);
            Require(animator.CurrentAnimation == "Sprint", "Small speed variation broke the sprint");
        }

        private static void CheckSteady(GodotSurvivorLocomotion playback, float speed, string clip, string aim = null)
        {
            var animator = playback.Animator;
            Require(animator.CurrentAnimation == clip, $"Expected {clip}, got {animator.CurrentAnimation}");
            animator.Seek(animator.CurrentAnimationLength * 0.38, true);
            for (var i = 1; i <= 3; ++i)
            {
                playback.Play(speed, false, aim);
                animator.Advance(Tick);
                Require(animator.CurrentAnimation == clip, $"Lost {clip} on tick {i}");
                CheckPhase(animator, 0.38 + Tick * i * animator.SpeedScale / animator.CurrentAnimationLength);
            }
        }

        private static void CheckActionHandback(GodotSurvivorLocomotion playback, GodotRealActorSystem actors)
        {
            var animator = playback.Animator;
            playback.Play(1.4f, false);
            actors.TriggerOneShotActionClip(new[] { "combat/KI_Gun_Reload" });
            animator.Advance(Tick);
            Require(actors.IsOneShotActionActive && animator.CurrentAnimation == "combat/KI_Gun_Reload", "Reload did not take ownership");
            actors.ClearReloadOneShot();
            playback.Play(1.4f, false);
            animator.Advance(0.0);
            Require(!actors.IsOneShotActionActive && animator.CurrentAnimation == "Walk", "Walk did not resume after reload");
        }

        private static void CheckPhase(AnimationPlayer animator, double expected)
        {
            var phase = animator.CurrentAnimationPosition / animator.CurrentAnimationLength;
            var difference = phase - expected;
            Require(Math.Abs(difference - Math.Round(difference)) < 0.002,
                $"{animator.CurrentAnimation} phase expected {expected % 1.0:F4}, observed {phase:F4}");
        }

        private static void Require(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
        }
    }
}
