// Frames both NPCs side-on and restores the active game camera when the spectator leaves.
using Godot;
using System.Collections.Generic;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCombatDojoAndLanceSystem
    {
        private Camera3D _duelCamera, _previousCamera;
        private Vector3 _cameraSide;
        private readonly List<(Transform3D ToLocal, Aabb Bounds)> _cameraBuildings = new(), _cameraVehicles = new();
        private static readonly float[] CameraLifts = { 0f, 12f, 24f, 38f, 54f, 68f };
        private float _cameraProbeIn, _cameraLift, _wantedCameraLift;

        private void OpenDuelCamera()
        {
            _previousCamera = _duelArena.GetViewport().GetCamera3D();
            _duelCamera = new Camera3D
            {
                Name = "DuelCamera", Fov = 39f, Near = 0.10f,
                Far = _previousCamera?.Far ?? 1800f,
                Environment = _previousCamera?.Environment,
                Attributes = _previousCamera?.Attributes
            };
            _duelArena.AddChild(_duelCamera);
            CacheCameraBuildings();
            CacheCameraStreetObstacles();
            _cameraProbeIn = _cameraLift = _wantedCameraLift = 0f;
            ResetGroupCamera();
            BattleFraming(out var mid, out _, out _);
            _cameraSide = _duelArena.GlobalBasis.X.Normalized();
            var opposite = -_cameraSide;
            if (DuelViewPenalty(mid, opposite) < DuelViewPenalty(mid, _cameraSide)) _cameraSide = opposite;
            FrameDuelCamera(0, true);
            _duelCamera.MakeCurrent();
        }

        private float DuelViewPenalty(Vector3 center, Vector3 side)
        {
            var player = ResolveDojoPlayerPos() - center;
            var penalty = Mathf.Max(0f, side.Dot(player.Normalized()));
            for (int i = 1; i <= 3; i++)
            {
                var point = center + side * (2.6f * i);
                if (GodotTier1CrowdPool.IsInsideAnyBuilding(_duelBuildings, point.X, point.Z, 0.4f)) penalty += 2f;
            }
            return penalty;
        }

        private void FrameDuelCamera(double dt, bool snap = false)
        {
            if (_duelCamera == null) return;
            BattleFraming(out var mid, out var delta, out var span);
            if (delta.LengthSquared() > 0.01f)
            {
                var side = new Vector3(-delta.Z, 0f, delta.X).Normalized();
                if (_cameraSide.Dot(side) < 0f) side = -side;
                _cameraSide = _cameraSide.Slerp(side, 1f - Mathf.Exp(-2.2f * (float)dt)).Normalized();
            }
            var viewport = _duelCamera.GetViewport().GetVisibleRect().Size;
            var aspect = Mathf.Max(0.65f, viewport.X / Mathf.Max(1f, viewport.Y));
            var distance = Mathf.Max(5.85f, (span + 3.5f) * 1.02f) * Mathf.Max(1f, (16f / 9f) / aspect);
            var target = mid + Vector3.Up;
            _cameraProbeIn -= (float)dt;
            if (snap || _cameraProbeIn <= 0f)
                ProbeBattleCamera(target, distance, span, aspect, snap);
            var bearing = CameraBearing(dt, snap);
            float riseSpeed = _duelViews.Length > 2 ? 48f : 95f;
            _cameraLift = snap ? _wantedCameraLift : Mathf.MoveToward(_cameraLift, _wantedCameraLift,
                (_wantedCameraLift >= _cameraLift ? riseSpeed : 32f) * (float)dt);
            if (_duelViews.Length > 2)
                distance = GroupCameraRange(target, bearing, distance, aspect, (float)dt, snap);
            var eye = CameraEye(target, bearing, distance, _cameraLift);
            _duelCamera.GlobalPosition = snap ? eye : MoveCameraEye(_duelCamera.GlobalPosition, eye, (float)dt);
            _duelCamera.LookAt(target, Vector3.Up);
        }

        private void ProbeBattleCamera(Vector3 target, float distance, float span, float aspect, bool snap)
        {
            bool group = _duelViews.Length > 2;
            _cameraProbeIn = group ? 0.20f : 0.12f;
            float radius = distance + span * 0.5f + 6f;
            RefreshCameraStreetObstacles(target, radius);
            _duelSurface.CollectCameraVehicles(target, radius, _cameraVehicles);
            ReadCameraSubjects();
            if (group) ChooseGroupView(target, distance, aspect, snap);
            else UpdateCameraLift(target, distance, snap);
        }

        private void CacheCameraBuildings()
        {
            _cameraBuildings.Clear();
            foreach (var b in _duelBuildings)
            {
                var size = new Vector3(Mathf.Max(1f, b.Width), Mathf.Max(2.5f, b.Height), Mathf.Max(1f, b.Depth));
                var origin = new Vector3(b.X, DuelGround(b.X, b.Z), b.Z);
                var toLocal = new Transform3D(new Basis(Vector3.Up, b.YawRad), origin).Inverse();
                _cameraBuildings.Add((toLocal, new Aabb(new Vector3(-size.X * 0.5f, -0.3f, -size.Z * 0.5f), size + Vector3.Up * 0.3f).Grow(0.18f)));
            }
        }

        private void UpdateCameraLift(Vector3 target, float distance, bool snap)
        {
            var best = BestDuelView(target, _cameraSide, distance);
            if (snap && best.Score > 0f)
            {
                var other = BestDuelView(target, -_cameraSide, distance);
                if (other.Score + 2f < best.Score) { _cameraSide = -_cameraSide; best = other; }
            }
            var keep = DuelViewScore(target, _cameraSide, distance, _wantedViewYaw, _wantedCameraLift);
            if (!snap && keep <= best.Score + 4f) return;
            _wantedViewYaw = best.Yaw;
            _wantedCameraLift = best.Lift;
        }

        private CameraView BestDuelView(Vector3 target, Vector3 side, float distance)
        {
            var best = new CameraView(0f, 0f, distance, float.PositiveInfinity);
            foreach (float yaw in CameraBearings)
            {
                foreach (float lift in CameraLifts)
                {
                    if (lift + 0.26f * Mathf.Abs(yaw) >= best.Score) break;
                    float score = DuelViewScore(target, side, distance, yaw, lift);
                    if (score < best.Score) best = new CameraView(yaw, lift, distance, score);
                }
            }
            return best;
        }

        private float DuelViewScore(Vector3 target, Vector3 side, float distance, float yaw, float lift)
        {
            var eye = CameraEye(target, side.Rotated(Vector3.Up, Mathf.DegToRad(yaw)), distance, lift);
            return 100f * BlockedFighterViews(eye, target) + lift + 0.26f * Mathf.Abs(yaw);
        }

        private Vector3 CameraEye(Vector3 target, Vector3 side, float distance, float lift)
        {
            float height = 0.65f + 0.11f * distance;
            float radians = Mathf.Min(Mathf.DegToRad(83f), Mathf.Atan2(height, distance) + Mathf.DegToRad(lift));
            float radius = Mathf.Sqrt(distance * distance + height * height);
            var eye = target + radius * (side * Mathf.Cos(radians) + Vector3.Up * Mathf.Sin(radians));
            eye.Y = Mathf.Max(eye.Y, DuelGround(eye.X, eye.Z) + 1f);
            return eye;
        }

        private int BlockedFighterViews(Vector3 eye, Vector3 center)
        {
            if (BlockedCameraSegment(eye, eye)) return 1000;
            int blocked = 0;
            foreach (var actor in _subjects)
            {
                if (!actor.Visible) continue;
                if (BlockedCameraSegment(eye, actor.Chest)) blocked++;
                if (BlockedCameraSegment(eye, actor.Head)) blocked++;
            }
            for (int i = 1; i <= 3; i++)
            {
                var p = eye.Lerp(center, 0.25f * i);
                if (p.Y < DuelGround(p.X, p.Z) + 0.2f) return blocked + _duelViews.Length;
            }
            return blocked;
        }

        private Vector3 MoveCameraEye(Vector3 current, Vector3 desired, float dt)
        {
            var blend = 1f - Mathf.Exp(-10f * dt);
            var next = current.Lerp(desired, blend);
            if (!BlockedCameraSegment(current, next)) return next;
            if (BlockedCameraSegment(current, current)) return desired;
            // Rise on the current side of a wall before translating over its top.
            var rise = current + Vector3.Up * Mathf.Max(0.12f, (desired.Y + 0.5f - current.Y) * blend);
            return BlockedCameraSegment(current, rise) ? current : rise;
        }

        private bool BlockedCameraSegment(Vector3 from, Vector3 to) =>
            HitsCameraBounds(_cameraBuildings, from, to) || HitsCameraBounds(_cameraVehicles, from, to) ||
            HitsCameraBounds(_cameraStreetBounds, from, to);

        private static bool HitsCameraBounds(List<(Transform3D ToLocal, Aabb Bounds)> blockers, Vector3 from, Vector3 to)
        {
            foreach (var (toLocal, bounds) in blockers)
            {
                var start = toLocal * from;
                if (bounds.HasPoint(start) || bounds.IntersectsSegment(start, toLocal * to)) return true;
            }
            return false;
        }

        private void BattleFraming(out Vector3 center, out Vector3 acrossTeams, out float span)
        {
            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = -min;
            Vector3 friends = Vector3.Zero, foes = Vector3.Zero;
            int friendCount = 0, foeCount = 0;
            var firstSide = _duel.Fighters[0].Faction;
            for (int i = 0; i < _duelViews.Length; i++)
            {
                var fighter = _duel.Fighters[i];
                if (!fighter.IsAlive && _duelViews.Length > 2 && !_duelFinished) continue;
                var pos = _duelViews[i].Root.GlobalPosition;
                min = min.Min(pos);
                max = max.Max(pos);
                if (fighter.Faction == firstSide) { friends += pos; friendCount++; }
                else { foes += pos; foeCount++; }
            }
            center = (min + max) * 0.5f;
            span = new Vector2(max.X - min.X, max.Z - min.Z).Length();
            acrossTeams = friendCount > 0 && foeCount > 0 ? foes / foeCount - friends / friendCount : Vector3.Zero;
            acrossTeams.Y = 0f;
        }

        private void CloseDuelCamera()
        {
            if (_duelCamera?.Current == true && GodotObject.IsInstanceValid(_previousCamera) && _previousCamera.IsInsideTree())
                _previousCamera.MakeCurrent();
            _duelCamera = _previousCamera = null;
            ClearCameraStreetObstacles();
        }
    }
}
