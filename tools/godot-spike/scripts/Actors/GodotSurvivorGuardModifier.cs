// Layers authored guard and contact rotations over the survivor's current locomotion pose.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotSurvivorGuardModifier : SkeletonModifier3D
    {
        private const float RaiseSeconds = 0.16f, LowerSeconds = 0.18f, ChangeSeconds = 0.05f;
        // The guard packs animate these torso and arm joints. The grip modifier owns the fingers.
        private static readonly string[] UpperBody =
        {
            "LowerBack", "Spine", "Neck", "Head", "LeftShoulder", "RightShoulder",
            "LeftArm", "RightArm", "LeftForeArm", "RightForeArm", "LeftHand", "RightHand"
        };

        private sealed class GuardTracks
        {
            internal Animation Clip { get; private set; }
            internal readonly int[] Indices = new int[UpperBody.Length];

            internal void Bind(Animation clip)
            {
                if (Clip == clip) return;
                Clip = clip;
                Array.Fill(Indices, -1);
                for (var track = 0; track < clip.GetTrackCount(); track++)
                {
                    if (clip.TrackGetType(track) != Animation.TrackType.Rotation3D ||
                        !clip.TrackIsEnabled(track) || clip.TrackGetKeyCount(track) == 0) continue;
                    using var path = clip.TrackGetPath(track);
                    if (path.GetSubNameCount() != 1) continue;
                    var slot = Array.IndexOf(UpperBody, path.GetSubName(0).ToString());
                    if (slot >= 0) Indices[slot] = track;
                }
            }
        }

        private readonly GuardTracks _holdTracks = new(), _hitTracks = new();
        private readonly int[] _bones = new int[UpperBody.Length];
        private readonly Quaternion[] _previousPose = new Quaternion[UpperBody.Length], _pose = new Quaternion[UpperBody.Length];
        private AnimationPlayer _animator;
        private Skeleton3D _skeleton;
        private string _holdName;
        private Animation _hold, _hit, _shown;
        private double _holdTime, _hitTime;
        private float _weight, _changeTime;
        private bool _restart;

        internal void SetGuard(AnimationPlayer animator, string clipName)
        {
            if (string.IsNullOrEmpty(clipName) || !GodotObject.IsInstanceValid(animator))
            {
                _holdName = null;
                _hold = _hit = null;
                _restart = false;
                return;
            }
            UseAnimator(animator);
            if (_holdName == clipName) return;
            _holdName = clipName;
            _hold = FindClip(animator, clipName);
            _holdTime = 0.0;
        }

        internal void PlayContact(AnimationPlayer animator, string hitClip)
        {
            if (string.IsNullOrEmpty(hitClip) || !GodotObject.IsInstanceValid(animator)) return;
            UseAnimator(animator);
            var clip = FindClip(animator, hitClip);
            if (clip == null) return;
            _hit = clip;
            _hitTime = 0.0;
            _restart = true;
        }

        private static Animation FindClip(AnimationPlayer animator, string name)
        {
            var clip = animator.HasAnimation(name) ? animator.GetAnimation(name) : null;
            return clip?.Length > 0.0 ? clip : null;
        }

        private void UseAnimator(AnimationPlayer animator)
        {
            if (_animator == animator) return;
            Suspend();
            _animator = animator;
        }

        internal void Suspend()
        {
            _animator = null;
            _skeleton = null;
            _holdName = null;
            _hold = _hit = _shown = null;
            _weight = 0f;
            _restart = false;
        }

        public override void _ProcessModificationWithDelta(double delta)
        {
            if (_hold != null || _hit != null || _weight > 0f) ApplyPose(GetSkeleton(), delta);
        }

        internal void ApplyPose(Skeleton3D skeleton, double deltaSeconds)
        {
            if (_hold == null && _hit == null && _weight <= 0f) return;
            if (!UseSkeleton(skeleton)) return;

            var dt = (float)Math.Max(deltaSeconds, 0.0);
            if (_hold != null) _holdTime = (_holdTime + dt) % _hold.Length;
            var chosen = _hit ?? _hold;
            if (_shown != chosen || _restart) BeginTransition(chosen);
            _weight = Mathf.MoveToward(_weight, chosen != null ? 1f : 0f, dt / (chosen != null ? RaiseSeconds : LowerSeconds));
            _changeTime = Mathf.Min(ChangeSeconds, _changeTime + dt);
            var sample = _hit == null ? _holdTime : Math.Min(_hitTime + dt, _hit.Length);
            ApplyRotations(skeleton, _hit != null ? _hitTracks : _holdTracks, sample);
            if (_hit == null) return;
            _hitTime = sample;
            if (_hitTime >= _hit.Length) _hit = null;
        }

        private bool UseSkeleton(Skeleton3D skeleton)
        {
            if (!GodotObject.IsInstanceValid(skeleton) || !GodotObject.IsInstanceValid(_animator) ||
                (_skeleton != null && _skeleton != skeleton))
            {
                Suspend();
                return false;
            }
            if (_skeleton == skeleton) return true;
            _skeleton = skeleton;
            for (var i = 0; i < _bones.Length; i++) _bones[i] = skeleton.FindBone(UpperBody[i]);
            return true;
        }

        private void BeginTransition(Animation chosen)
        {
            _restart = false;
            _shown = chosen;
            if (chosen == null) return;
            (_hit != null ? _hitTracks : _holdTracks).Bind(chosen);
            Array.Copy(_pose, _previousPose, _pose.Length);
            _changeTime = _weight > 0f ? 0f : ChangeSeconds;
        }

        private void ApplyRotations(Skeleton3D skeleton, GuardTracks tracks, double sample)
        {
            var blend = Mathf.SmoothStep(0f, 1f, _weight);
            var change = Mathf.SmoothStep(0f, 1f, _changeTime / ChangeSeconds);
            for (var i = 0; i < _bones.Length; i++)
            {
                var bone = _bones[i];
                if (bone < 0) continue;
                var gait = skeleton.GetBonePoseRotation(bone).Normalized();
                if (_shown != null)
                {
                    var track = tracks.Indices[i];
                    var next = track < 0 ? gait : _shown.RotationTrackInterpolate(track, sample, false).Normalized();
                    _pose[i] = change < 1f && _previousPose[i] != default ? _previousPose[i].Slerp(next, change).Normalized() : next;
                }
                // During release the last visible rotation fades back into the live gait.
                if (_pose[i] != default) skeleton.SetBonePoseRotation(bone, gait.Slerp(_pose[i], blend).Normalized());
            }
        }
    }
}
