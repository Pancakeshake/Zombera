// Frames a group from a stable bearing with clear sightlines to faces and active hands.
using System;
using Godot;
using Zombera.Combat.Melee.Actions;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private readonly record struct CameraSubject(bool Visible, bool Acting, Vector3 Root, Vector3 Head,
            Vector3 Chest, Vector3 Hips, Vector3 LeftHand, Vector3 RightHand, Vector3 BladeEnd,
            Vector3 ShieldPoint, Vector3 ShieldNormal, float WeaponPriority);
        private readonly record struct CameraView(float Yaw, float Lift, float Range, float Score);
        private static readonly float[] CameraBearings = { 0f, -16f, 16f, -32f, 32f, -56f, 56f };
        private static readonly float[] GroupLifts = { 24f, 32f, 12f, 38f, 0f, 54f, 68f };
        private CameraSubject[] _subjects = Array.Empty<CameraSubject>();
        private float _viewYaw, _wantedViewYaw, _groupRange;

        private void ResetGroupCamera()
        {
            _viewYaw = _wantedViewYaw = _groupRange = 0f;
            if (_subjects.Length != _duelViews.Length)
                _subjects = new CameraSubject[_duelViews.Length];
        }

        private void ReadCameraSubjects()
        {
            for (int i = 0; i < _subjects.Length; i++)
            {
                var view = _duelViews[i];
                var state = _duel.Fighters[i];
                bool active = state.Phase is MeleePhase.Windup or MeleePhase.Release or MeleePhase.Parry or MeleePhase.Recovery;
                bool recent = _swordStrokes[i] is { Confirmed: true } stroke && _duel.Tick - stroke.Tick <= 12;
                float weaponPriority = IsHandheldSword(state.Weapon) ? (active || recent ? 1f : 0.3f) : 0f;
                _subjects[i] = new CameraSubject(state.IsAlive || _duelFinished, active, view.Root.GlobalPosition,
                    view.HeadPosition, view.ChestFrame.Origin, view.HipPosition, view.ShieldHandPosition, view.WeaponHandPosition,
                    view.CameraBladeEnd, view.CameraShieldPoint, view.CameraShieldNormal, weaponPriority);
            }
        }

        private void ChooseGroupView(Vector3 target, float distance, float aspect, bool snap)
        {
            var keep = ScoreGroupView(target, _cameraSide, distance, aspect, _wantedViewYaw, _wantedCameraLift, float.PositiveInfinity);
            var best = BestGroupView(target, _cameraSide, distance, aspect);
            if (snap)
            {
                // Crossing the line is free before the first exposure of a new round.
                var opposite = BestGroupView(target, -_cameraSide, distance, aspect);
                if (opposite.Score + 0.40f < best.Score) { _cameraSide = -_cameraSide; best = opposite; }
            }
            else if (keep.Score <= best.Score + 1.0f)
                best = keep;
            _wantedViewYaw = best.Yaw;
            _wantedCameraLift = best.Lift;
        }

        private CameraView BestGroupView(Vector3 target, Vector3 side, float distance, float aspect)
        {
            var best = new CameraView(0f, 0f, distance, float.PositiveInfinity);
            foreach (float yaw in CameraBearings)
                foreach (float lift in GroupLifts)
                {
                    var view = ScoreGroupView(target, side, distance, aspect, yaw, lift, best.Score);
                    if (view.Score < best.Score) best = view;
                }
            return best;
        }

        private CameraView ScoreGroupView(Vector3 target, Vector3 side, float distance, float aspect, float yaw, float lift, float best)
        {
            var bearing = side.Rotated(Vector3.Up, Mathf.DegToRad(yaw));
            var range = FitGroupRange(target, CameraEye(target, bearing, distance, lift), aspect);
            var eye = CameraEye(target, bearing, range, lift);
            // Moderate elevation separates rows while retaining faces and the direction of each swing.
            float score = 0.12f * Mathf.Abs(lift - 24f) + 0.14f * Mathf.Abs(yaw - 16f);
            for (int i = 0; i < _subjects.Length; i++)
            {
                var actor = _subjects[i];
                if (!actor.Visible) continue;
                score += 2f * ActorCoverage(eye, actor.Head, i) + ActorCoverage(eye, actor.Chest, i);
                if (actor.Acting)
                    score += ActorCoverage(eye, actor.LeftHand, i) + ActorCoverage(eye, actor.RightHand, i);
                if (actor.WeaponPriority > 0f) score += actor.WeaponPriority * WeaponViewPenalty(eye, actor);
            }
            if (score < best) score += BlockedFighterViews(eye, target) * 24f;
            return new CameraView(yaw, lift, range, score);
        }

        private float WeaponViewPenalty(Vector3 eye, in CameraSubject actor)
        {
            var blade = actor.BladeEnd - actor.RightHand;
            if (blade.LengthSquared() < 0.0025f) return 0f;
            var middle = actor.RightHand + blade * 0.5f;
            float along = blade.Normalized().Dot((eye - middle).Normalized());
            float penalty = 2.2f * along * along + 1.5f * ActorCoverage(eye, middle, -1) +
                ActorCoverage(eye, actor.BladeEnd, -1);
            if (!actor.ShieldNormal.IsZeroApprox())
                penalty += 1f - Mathf.Clamp(actor.ShieldNormal.Dot((eye - actor.ShieldPoint).Normalized()), 0f, 1f);
            return penalty;
        }

        private float ActorCoverage(Vector3 eye, Vector3 landmark, int owner)
        {
            var toEye = eye - landmark;
            float length = toEye.Length();
            if (length < 0.01f) return 1f;
            var direction = toEye / length;
            float coverage = 0f;
            for (int i = 0; i < _subjects.Length; i++)
            {
                var other = _subjects[i];
                if (i == owner || !other.Visible) continue;
                float chest = CoveredBy(other.Chest - landmark, direction, length, 0.28f);
                float hips = CoveredBy(other.Hips - landmark, direction, length, 0.23f);
                float head = CoveredBy(other.Head + Vector3.Up * 0.08f - landmark, direction, length, 0.16f);
                coverage = Mathf.Max(coverage, Mathf.Max(head, Mathf.Max(chest, hips)));
            }
            return coverage;
        }

        private static float CoveredBy(Vector3 offset, Vector3 direction, float length, float radius)
        {
            var depth = offset.Dot(direction);
            if (depth <= 0.035f || depth >= length) return 0f;
            return Mathf.Max(0f, 1f - (offset - direction * depth).LengthSquared() / (radius * radius));
        }

        private Vector3 CameraBearing(double dt, bool snap)
        {
            _viewYaw = snap ? _wantedViewYaw : Mathf.MoveToward(_viewYaw, _wantedViewYaw, 40f * (float)dt);
            return _cameraSide.Rotated(Vector3.Up, Mathf.DegToRad(_viewYaw));
        }

        private float GroupCameraRange(Vector3 target, Vector3 bearing, float distance, float aspect, float dt, bool snap)
        {
            // Fit the angle actually on screen throughout an orbit, including during a change of target bearing.
            var eye = CameraEye(target, bearing, distance, _cameraLift);
            float range = FitGroupRange(target, eye, aspect);
            _groupRange = snap ? range : Mathf.MoveToward(_groupRange, range, (range > _groupRange ? 12f : 5f) * dt);
            return _groupRange;
        }

        private float FitGroupRange(Vector3 target, Vector3 eye, float aspect)
        {
            var back = (eye - target).Normalized();
            var right = Vector3.Up.Cross(back).Normalized();
            var up = back.Cross(right);
            float tanV = Mathf.Tan(Mathf.DegToRad(_duelCamera.Fov * 0.5f));
            float range = 4.55f;
            foreach (var actor in _subjects)
            {
                if (!actor.Visible) continue;
                range = Mathf.Max(range, RequiredRange(actor.Root - target));
                range = Mathf.Max(range, RequiredRange(actor.Head + Vector3.Up * 0.26f - target));
            }
            return range;

            float RequiredRange(Vector3 offset)
            {
                float width = (Mathf.Abs(offset.Dot(right)) + 0.55f) / (0.86f * tanV * aspect);
                float height = (Mathf.Abs(offset.Dot(up)) + 0.20f) / (0.84f * tanV);
                return offset.Dot(back) + Mathf.Max(width, height);
            }
        }
    }
}
