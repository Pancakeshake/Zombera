// Seats an authored fall on the walkable surface by rotating and lifting its posed hips.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcFallGround
    {
        private const float MaxTilt = 0.52f;
        private readonly Skeleton3D _rig;
        private readonly int _hips;
        private readonly Func<float, float, float> _ground;
        private readonly GodotNpcFallContacts _contacts;
        private readonly Vector3[] _points;
        private readonly float[] _heights;
        private readonly Vector3[] _fitOffsets;
        private readonly float[] _fitHeights;
        private Vector2 _wantedTilt;
        private float _fitScale = -1f;
        private Vector2 _tilt;
        private float _rise;
        private Transform3D _before, _after;
        private bool _applied;

        internal GodotNpcFallGround(Skeleton3D rig, Func<float, float, float> ground, bool female)
        {
            _rig = rig;
            _ground = ground;
            _hips = rig.FindBone("Hips");
            _contacts = new GodotNpcFallContacts(rig, female);
            _points = new Vector3[_contacts.Count];
            _heights = new float[_points.Length];
            _fitHeights = new float[_points.Length];
            _fitOffsets = new Vector3[_points.Length];
        }

        internal void Restore()
        {
            if (!_applied) return;
            if (_rig.GetBonePose(_hips).IsEqualApprox(_after))
                _rig.SetBonePose(_hips, _before);
            _applied = false;
        }

        internal void Apply(float dt, float scale)
        {
            if (_hips < 0 || _points.Length == 0) return;
            var rigWorld = _rig.GlobalTransform;
            var hips = rigWorld * _rig.GetBoneGlobalPose(_hips);
            _contacts.Pose(_points);
            SampleHeights(hips.Origin, TiltBasis(_tilt));
            float unturnedRise = RequiredRise(hips.Origin, Basis.Identity);
            if (unturnedRise <= 0f && _tilt.IsZeroApprox() && _rise == 0f) return;
            var wanted = ChooseTilt(hips.Origin, scale);
            var next = _tilt.MoveToward(wanted, 2.8f * dt);
            var turn = TiltBasis(next);
            if (!next.IsEqualApprox(_tilt)) SampleHeights(hips.Origin, turn);
            _tilt = next;
            float needed = Mathf.Clamp(RequiredRise(hips.Origin, turn), 0f, 0.40f * scale);
            _rise = Mathf.Max(needed, _rise - 1.8f * scale * dt);
            _before = _rig.GetBonePose(_hips);
            var placed = new Transform3D(turn * hips.Basis, hips.Origin + Vector3.Up * _rise);
            _rig.SetBoneGlobalPose(_hips, rigWorld.AffineInverse() * placed);
            _after = _rig.GetBonePose(_hips);
            _applied = true;
        }

        private void SampleHeights(Vector3 pivot, Basis turn)
        {
            for (int i = 0; i < _points.Length; i++)
            {
                var point = pivot + turn * (_points[i] - pivot);
                float height = _ground(point.X, point.Z);
                _heights[i] = float.IsFinite(height) ? height : float.NegativeInfinity;
            }
        }

        private Vector2 ChooseTilt(Vector3 pivot, float scale)
        {
            // A held pose can reuse its fit until the animation, surface or actor scale changes.
            bool changed = _fitScale != scale;
            for (int i = 0; i < _points.Length; i++)
            {
                var offset = _points[i] - pivot;
                float height = _heights[i] - pivot.Y;
                changed |= _fitOffsets[i] != offset || _fitHeights[i] != height;
                _fitOffsets[i] = offset;
                _fitHeights[i] = height;
            }
            if (!changed) return _wantedTilt;
            _fitScale = scale;
            _wantedTilt = FitTilt(scale);
            return _wantedTilt;
        }

        private Vector2 FitTilt(float scale)
        {
            var best = Vector2.Zero;
            float score = Score(best, scale);
            // Evaluate small turns against cached surface samples and refine around the best.
            for (float step = 0.26f; step >= 0.016f; step *= 0.5f)
            {
                var center = best;
                for (int i = 0; i < 8; i++)
                {
                    var tilt = (center + Vector2.FromAngle(i * Mathf.Tau / 8f) * step).LimitLength(MaxTilt);
                    float trial = Score(tilt, scale);
                    if (trial >= score) continue;
                    score = trial;
                    best = tilt;
                }
            }
            return best;
        }

        private float Score(Vector2 tilt, float scale)
        {
            var vertical = TiltBasis(tilt).Row1;
            float rise = 0f;
            for (int i = 0; i < _fitOffsets.Length; i++)
                rise = Mathf.Max(rise, _fitHeights[i] - vertical.Dot(_fitOffsets[i]));
            float turnCost = 0.34f * scale;
            return rise * rise + tilt.LengthSquared() * turnCost * turnCost;
        }

        private float RequiredRise(Vector3 pivot, Basis turn)
        {
            float needed = 0f;
            var vertical = turn.Row1;
            for (int i = 0; i < _points.Length; i++)
                needed = Mathf.Max(needed, _heights[i] - pivot.Y - vertical.Dot(_points[i] - pivot));
            return needed;
        }

        private static Basis TiltBasis(Vector2 tilt)
        {
            float angle = tilt.Length();
            return angle < 0.00001f ? Basis.Identity : new Basis(new Vector3(tilt.X, 0f, tilt.Y) / angle, angle);
        }
    }
}
