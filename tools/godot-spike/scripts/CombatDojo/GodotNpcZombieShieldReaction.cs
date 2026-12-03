// Layers the authored shield impact over the defender's current upper-body pose.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcZombieShieldReaction
    {
        private const string HitClip = "combat/KI_Shield_Block_Hit";
        private const float PlaybackSpeed = 2.25f, Strength = 0.67f, CounterHandoffSeconds = 0.075f;
        private struct Joint
        {
            internal int Bone, Track;
            internal Quaternion InverseStart, PreviousDelta, Carry, Base, Written;
        }

        private readonly Skeleton3D _rig;
        private readonly Animation _clip;
        private readonly Joint[] _joints = Array.Empty<Joint>();
        private double _start, _exit = double.PositiveInfinity;
        private long _lastTick = -1;
        private bool _active, _applied, _overlap;

        internal GodotNpcZombieShieldReaction(Skeleton3D rig, AnimationPlayer animator)
        {
            _rig = rig;
            if (rig == null || animator == null || !animator.HasAnimation(HitClip)) return;
            _clip = animator.GetAnimation(HitClip);
            var joints = new List<Joint>(7);
            for (int t = 0; t < _clip.GetTrackCount(); t++)
            {
                if (!_clip.TrackIsEnabled(t) || _clip.TrackGetType(t) != Animation.TrackType.Rotation3D ||
                    _clip.TrackGetKeyCount(t) == 0) continue;
                using var path = _clip.TrackGetPath(t);
                if (path.GetSubNameCount() != 1) continue;
                var name = path.GetSubName(0).ToString();
                if (GodotCharacterRigPool.CanonicalizeUmaBoneName(name) is not
                    ("LowerBack" or "Spine" or "LeftShoulder" or "LeftArm" or "LeftForeArm" or "LeftHand" or "Neck")) continue;
                if (!GodotCharacterRigPool.TryResolveUmaBoneName(rig, name, out var resolved)) continue;
                joints.Add(new Joint { Bone = rig.FindBone(resolved), Track = t,
                    InverseStart = _clip.RotationTrackInterpolate(t, 0, false).Normalized().Inverse() });
            }
            _joints = joints.ToArray();
        }

        internal void Capture(double eventTime, long tick)
        {
            if (_joints.Length == 0 || tick == _lastTick) return;
            _overlap = _active;
            for (int i = 0; i < _joints.Length; i++)
            {
                if (!_overlap) _joints[i].PreviousDelta = Quaternion.Identity;
                _joints[i].Carry = _joints[i].PreviousDelta;
            }
            _lastTick = tick;
            _start = eventTime;
            _exit = double.PositiveInfinity;
            _active = true;
        }

        internal void Restore()
        {
            if (!_applied) return;
            foreach (var joint in _joints)
                if (Mathf.Abs(_rig.GetBonePoseRotation(joint.Bone).Dot(joint.Written)) > 0.999999f)
                    _rig.SetBonePoseRotation(joint.Bone, joint.Base);
            _applied = false;
        }

        internal void Cancel()
        {
            Restore();
            _active = false;
        }

        internal void Apply(ArenaFighterState state, double renderTime)
        {
            if (!_active) return;
            var elapsed = (float)Math.Max(0.0, renderTime - _start);
            var duration = (float)_clip.Length / PlaybackSpeed;
            if (state?.Phase is MeleePhase.Windup or MeleePhase.Release or MeleePhase.Recovery)
                _exit = Math.Min(_exit, renderTime);
            else if (state?.Phase is not (MeleePhase.Guard or MeleePhase.Ready))
            {
                Cancel();
                return;
            }
            float handoff = (float)Math.Max(0.0, renderTime - _exit);
            if (elapsed >= duration || handoff >= CounterHandoffSeconds) { Cancel(); return; }
            float weight = Strength * (1f - Mathf.SmoothStep(0f, CounterHandoffSeconds, handoff)) *
                (1f - Mathf.SmoothStep(0.8f * duration, duration, elapsed));
            float blend = _overlap ? Mathf.SmoothStep(0f, 0.04f, elapsed) : 1f;
            for (int i = 0; i < _joints.Length; i++)
            {
                ref var joint = ref _joints[i];
                var sample = _clip.RotationTrackInterpolate(joint.Track, elapsed * PlaybackSpeed, false).Normalized();
                var relative = (joint.InverseStart * sample).Normalized();
                joint.PreviousDelta = joint.Carry.Slerp(Quaternion.Identity.Slerp(relative, weight), blend);
                joint.Base = _rig.GetBonePoseRotation(joint.Bone);
                joint.Written = (joint.Base * joint.PreviousDelta).Normalized();
                _rig.SetBonePoseRotation(joint.Bone, joint.Written);
            }
            _applied = true;
        }
    }
}
