// Blends from the displayed pose as an impact reaction starts or ends.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcImpactTransition
    {
        internal const double Duration = 0.20;
        private readonly Skeleton3D _rig;
        private readonly Transform3D[] _entry, _authored;
        private readonly int[] _joints;
        private double _startTime, _age, _duration;
        private int _count;
        private bool _bindEntry, _applied;
        internal bool Active { get; private set; }

        internal GodotNpcImpactTransition(Skeleton3D rig)
        {
            _rig = rig;
            int bones = rig?.GetBoneCount() ?? 0;
            _entry = new Transform3D[bones];
            _authored = new Transform3D[bones];
            _joints = new int[bones];
        }

        internal void Capture(double eventTime, bool restart = false, double duration = Duration)
        {
            if ((Active && !restart) || _entry.Length == 0) return;
            for (int b = 0; b < _entry.Length; b++)
                _entry[b] = _rig.GetBonePose(b);
            _startTime = eventTime;
            _duration = duration;
            _age = 0;
            _bindEntry = true;
            Active = true;
        }

        internal void Cancel() => Active = false;

        internal void Restore()
        {
            if (!_applied) return;
            for (int i = 0; i < _count; i++)
                _rig.SetBonePose(_joints[i], _authored[i]);
            _applied = false;
        }

        internal void Apply(double renderTime, double dt)
        {
            if (!Active) return;
            _age = double.IsFinite(renderTime)
                ? Math.Max(_age, renderTime - _startTime)
                : _age + Math.Max(0.0, dt);
            if (_age >= _duration) { Active = false; return; }
            if (_bindEntry) BindChangedJoints();
            var blend = Mathf.SmoothStep(0f, (float)_duration, (float)_age);
            for (int i = 0; i < _count; i++)
            {
                var bone = _joints[i];
                _authored[i] = _rig.GetBonePose(bone);
                _rig.SetBonePose(bone, _entry[bone].InterpolateWith(_authored[i], blend));
            }
            _applied = true;
        }

        private void BindChangedJoints()
        {
            _count = 0;
            for (int b = 0; b < _entry.Length; b++)
                if (!_entry[b].IsEqualApprox(_rig.GetBonePose(b)))
                    _joints[_count++] = b;
            _bindEntry = false;
        }
    }
}
