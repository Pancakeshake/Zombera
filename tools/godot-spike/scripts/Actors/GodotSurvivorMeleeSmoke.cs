// Exercises the shipped combat tracks on both survivor rigs and the lead actor's attack handback.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class GodotSurvivorMeleeSmoke
    {
        private const double Tick = 1d / 60d;

        internal static bool Run(Node3D host, GodotRealActorSystem actors)
        {
            try
            {
                Require(actors?.Characters.PlayerLocomotion.Animator != null, "missing lead survivor animator");
                CheckRig(host, actors.Characters, false);
                CheckRig(host, actors.Characters, true);
                CheckAttackHandback(actors);
                GD.Print("[SurvivorMelee] SelfTest=PASS Rigs=2 GuardOnIdleAndWalk=True WalkingGuardContact=True AttackHandback=True");
                return true;
            }
            catch (Exception error)
            {
                GD.Print($"[SurvivorMelee] SelfTest=FAIL {error.Message}");
                return false;
            }
        }

        private static void CheckRig(Node3D host, GodotCharacterRigPool pool, bool female)
        {
            var rig = pool.InstantiateDressedShowcaseRig(Array.Empty<string>(), false, null, out var anim, female);
            Require(rig != null, "missing survivor rig");
            try
            {
                rig.Visible = false;
                host.AddChild(rig);
                var skeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(rig);
                Require(skeleton != null && anim != null, "missing combat skeleton or animator");
                Require(skeleton.GetParent().Name.ToString().Contains("Female", StringComparison.OrdinalIgnoreCase) == female,
                    "showcase loaded the wrong survivor skeleton");
                foreach (var key in new[] { "", "sword_1h", "fire_axe", "polearm", "shield" })
                {
                    Require(anim.HasAnimation(GodotSurvivorMeleeClips.Attack(key, 1)), $"missing attack for '{key}' on {rig.Name}");
                    Require(anim.HasAnimation(GodotSurvivorMeleeClips.Guard(key)), $"missing guard for '{key}' on {rig.Name}");
                    var hit = GodotSurvivorMeleeClips.GuardHit(key);
                    if (hit != null) Require(anim.HasAnimation(hit), $"missing {hit} on {rig.Name}");
                }
                var guard = new GodotSurvivorGuardModifier();
                skeleton.AddChild(guard);
                CheckGuard(anim, skeleton, guard, "Idle", "shield");
                CheckGuard(anim, skeleton, guard, "Walk", "fire_axe");
                CheckWalkingGuardContact(anim, skeleton, guard);
            }
            finally { rig.Free(); }
        }

        private static void CheckGuard(AnimationPlayer anim, Skeleton3D skeleton, GodotSurvivorGuardModifier guard,
            string gait, string weapon)
        {
            int leftArm = skeleton.FindBone("LeftForeArm"), rightArm = skeleton.FindBone("RightForeArm");
            int leftFoot = skeleton.FindBone("LeftFoot"), rightFoot = skeleton.FindBone("RightFoot"), hips = skeleton.FindBone("Hips");
            var hold = GodotSurvivorMeleeClips.Guard(weapon);
            guard.Suspend();
            anim.Play(gait, 0);
            Vector3 Position(int bone) => skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(bone).Origin;
            var armAngle = 0f;
            for (int i = 0; i < 20; i++)
            {
                anim.Seek(0.1 + i * Tick, true);
                var lowerLeft = Position(leftFoot);
                var lowerRight = Position(rightFoot);
                var pelvis = Position(hips);
                var left = skeleton.GetBonePoseRotation(leftArm);
                var right = skeleton.GetBonePoseRotation(rightArm);
                guard.SetGuard(anim, hold);
                guard.ApplyPose(skeleton, Tick);
                Require(lowerLeft.DistanceTo(Position(leftFoot)) < 0.001f && lowerRight.DistanceTo(Position(rightFoot)) < 0.001f &&
                    pelvis.DistanceTo(Position(hips)) < 0.001f, $"{weapon} guard displaced {gait} lower body");
                armAngle = MathF.Max(left.AngleTo(skeleton.GetBonePoseRotation(leftArm)), right.AngleTo(skeleton.GetBonePoseRotation(rightArm)));
            }
            Require(Mathf.RadToDeg(armAngle) > 6f && anim.CurrentAnimation == gait, $"{weapon} guard failed to layer onto {gait}");
            guard.Suspend();
            anim.Seek(0.55, true);
            var baseLeft = skeleton.GetBonePoseRotation(leftArm);
            var baseRight = skeleton.GetBonePoseRotation(rightArm);
            guard.ApplyPose(skeleton, Tick);
            Require(baseLeft.AngleTo(skeleton.GetBonePoseRotation(leftArm)) < 0.002f &&
                baseRight.AngleTo(skeleton.GetBonePoseRotation(rightArm)) < 0.002f, "suspended guard retained an arm rotation");
        }

        private static void CheckAttackHandback(GodotRealActorSystem actors)
        {
            var playback = actors.Characters.PlayerLocomotion;
            var anim = playback.Animator;
            var previous = anim.CurrentAnimation;
            var position = anim.IsPlaying() ? anim.CurrentAnimationPosition : 0d;
            var speed = anim.SpeedScale;
            try
            {
                playback.Play(1.2f, false);
                actors.TriggerCombatOneShot("melee", "fire_axe", 0);
                var expected = GodotSurvivorMeleeClips.Attack("fire_axe", 0);
                Require(anim.CurrentAnimation == expected && actors.IsOneShotActionActive, "lead actor did not start the axe swing");
                double duration = anim.CurrentAnimationLength / anim.SpeedScale;
                Require(double.IsFinite(duration) && duration > 0.65 && duration < 5d, "unexpected axe swing duration");
                int frames = (int)Math.Ceiling(duration / Tick);
                for (int i = 0; i < frames + 2; i++)
                {
                    if (i * Tick < 0.9 * duration)
                        Require(actors.IsOneShotActionActive && anim.CurrentAnimation == expected, "axe swing lost ownership before recovery");
                    anim.Advance(Tick);
                }
                Require(!actors.IsOneShotActionActive, "axe swing retained ownership after the authored end");
                playback.Play(1.2f, false);
                anim.Advance(0);
                Require(anim.CurrentAnimation == "Walk", "movement did not regain the survivor after the attack");
            }
            finally
            {
                anim.Stop();
                anim.SpeedScale = speed;
                if (!string.IsNullOrEmpty(previous))
                {
                    anim.Play(previous, 0);
                    anim.Seek(position, true);
                }
            }
        }

        private readonly record struct GuardPose(Quaternion LeftArm, Quaternion RightArm, Vector3 LeftFoot, Vector3 RightFoot)
        {
            internal float ArmAngle(GuardPose other) =>
                Mathf.RadToDeg(MathF.Max(LeftArm.AngleTo(other.LeftArm), RightArm.AngleTo(other.RightArm)));
            internal float FootDistance(GuardPose other) =>
                MathF.Max(LeftFoot.DistanceTo(other.LeftFoot), RightFoot.DistanceTo(other.RightFoot));
        }

        private static void CheckWalkingGuardContact(AnimationPlayer anim, Skeleton3D skeleton, GodotSurvivorGuardModifier guard)
        {
            var hold = GodotSurvivorMeleeClips.Guard("fire_axe");
            var hit = GodotSurvivorMeleeClips.GuardHit("fire_axe");
            const int strike = 18;
            int recovered = strike + (int)Math.Ceiling(anim.GetAnimation(hit).Length / Tick) + 2;
            int leftArm = skeleton.FindBone("LeftForeArm"), rightArm = skeleton.FindBone("RightForeArm");
            int leftFoot = skeleton.FindBone("LeftFoot"), rightFoot = skeleton.FindBone("RightFoot");
            Quaternion Rotation(int bone) => skeleton.GetBoneGlobalPose(bone).Basis.GetRotationQuaternion();
            Vector3 Position(int bone) => skeleton.GlobalTransform * skeleton.GetBoneGlobalPose(bone).Origin;

            GuardPose[] Trace(bool contact)
            {
                var poses = new GuardPose[recovered + 8];
                guard.Suspend();
                anim.Play("Walk", 0);
                for (int i = 0; i < poses.Length; i++)
                {
                    anim.Seek(i * Tick, true);
                    guard.SetGuard(anim, hold);
                    if (contact && i == strike) guard.PlayContact(anim, hit);
                    guard.ApplyPose(skeleton, Tick);
                    Require(anim.CurrentAnimation == "Walk", "guard contact interrupted the walking clip");
                    poses[i] = new(Rotation(leftArm), Rotation(rightArm), Position(leftFoot), Position(rightFoot));
                }
                return poses;
            }

            var held = Trace(false);
            var struck = Trace(true);
            var peak = 0f;
            for (int i = strike; i < struck.Length; i++)
            {
                var angle = struck[i].ArmAngle(held[i]);
                Require(struck[i].FootDistance(held[i]) < 0.001f, "guard contact displaced the walking feet");
                if (i >= recovered) Require(angle < 1f, "guard contact failed to return to the held arm pose");
                peak = MathF.Max(peak, angle);
            }
            Require(held[strike].FootDistance(held[recovered]) > 0.08f, "guard contact fixture did not traverse a walking stride");
            Require(peak > 5f, "walking guard failed to recoil on contact");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
