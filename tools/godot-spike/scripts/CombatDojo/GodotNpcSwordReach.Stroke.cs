// Maps the simulated sweep onto the cutting span of the equipped mesh, with both hand grips attached.
using Godot;
using Arm = Zombera.GodotSpike.GodotNpcSpearReach.Arm;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotNpcSwordReach
    {
        private const int Stations = 17;
        private const float BladeStart = 0.18f;

        private void BindCuttingEdge(Mesh mesh, Vector3[] vertices)
        {
            using var arrays = mesh.SurfaceGetArrays(1);
            var buffer = arrays[(int)Mesh.ArrayType.Index];
            var indices = buffer.VariantType == Variant.Type.Nil ? System.Array.Empty<int>() : buffer.AsInt32Array();
            float minY = vertices[0].Y;
            foreach (var v in vertices) minY = Mathf.Min(minY, v.Y);
            _cuttingEdge = new Vector3[Stations];
            for (int i = 0; i < Stations; i++)
            {
                var fraction = Mathf.Lerp(BladeStart, 0.999f, i / (Stations - 1f));
                _cuttingEdge[i] = SectionCentre(vertices, indices, Mathf.Lerp(minY, _edge.Y, fraction));
            }
            if (_shieldArm == null)
            {
                var left = new Arm(_rig, "Left");
                if (left.Valid) _supportArm = left;
            }
        }

        private Vector3 SectionCentre(Vector3[] vertices, int[] indices, float y)
        {
            var lo = new Vector3(float.PositiveInfinity, y, float.PositiveInfinity);
            var hi = new Vector3(float.NegativeInfinity, y, float.NegativeInfinity);
            int count = indices.Length == 0 ? vertices.Length : indices.Length;
            for (int i = 0; i + 2 < count; i += 3)
            {
                var a = Vertex(i); var b = Vertex(i + 1); var c = Vertex(i + 2);
                Include(a, b); Include(b, c); Include(c, a);
            }
            return float.IsFinite(lo.X) ? (lo + hi) * 0.5f : _edge;

            Vector3 Vertex(int i) => vertices[indices.Length == 0 ? i : indices[i]];
            void Include(Vector3 a, Vector3 b)
            {
                if ((a.Y < y) == (b.Y < y)) return;
                var intersection = a.Lerp(b, (y - a.Y) / (b.Y - a.Y));
                lo = lo.Min(intersection); hi = hi.Max(intersection);
            }
        }

        private Vector3 Station(float fraction)
        {
            float station = Mathf.Clamp((fraction - BladeStart) / (1f - BladeStart), 0f, 1f) * (Stations - 1);
            int i = Mathf.Min((int)station, Stations - 2);
            return _cuttingEdge[i].Lerp(_cuttingEdge[i + 1], station - i);
        }

        internal Vector3 ShoulderWorld => _arm.Upper.Origin;
        private double _lastCutTime = double.NegativeInfinity;
        private Vector3 _lastCutGrip;
        private Quaternion _lastCutRotation;

        internal void ApproachCut(Vector3 direction, float fraction, Vector3 point, Vector3 inward,
            Vector3 start, Quaternion startRotation, float progress, float weight, double time, Vector3 front)
        {
            Restore();
            var (grip, rotation) = SolveCut(direction, fraction, point, inward);
            grip = GripWorld.Lerp(start.Lerp(grip, progress), weight);
            rotation = GripRotation.Slerp(startRotation.Slerp(rotation, progress), weight);
            PlaceCut(grip, rotation, time, true, front, inward);
        }

        internal void FinishCut(Vector3 direction, float fraction, Vector3 point, Vector3 inward, double time, float age)
        {
            Restore();
            var (grip, rotation) = SolveCut(direction, fraction, point, inward);
            float release = Mathf.SmoothStep(0.025f, 0.24f, age);
            PlaceCut(grip.Lerp(GripWorld, release), rotation.Slerp(GripRotation, release), time, age > 0.034f);
            LastGapMeters = (MeshWorld * Station(CutStation(fraction))).DistanceTo(point);
        }

        // Keep the handle outside the recipient, including when the simulation's capsule catches the base.
        private static float CutStation(float fraction) => Mathf.Lerp(0.88f, 1f, fraction);

        private (Vector3 Grip, Quaternion Rotation) SolveCut(Vector3 direction, float fraction, Vector3 point, Vector3 inward)
        {
            var mesh = MeshWorld;
            var wrist = GripWorld;
            var axis = mesh.Basis * (_cuttingEdge[^1] - _cuttingEdge[0]);
            var aim = direction.Normalized();
            if (aim.Dot(inward) < 0.25f) aim = (aim.Slide(inward).Normalized() + inward * 0.26f).Normalized();
            var turn = GodotNpcShieldClash.Arc(axis, aim);
            var lever = turn * (mesh * Station(CutStation(fraction)) - wrist);
            var wanted = FeasibleLever(lever, point - ShoulderWorld, _arm.MaxReach());
            turn = GodotNpcShieldClash.Arc(lever, wanted) * turn;
            return (point - wanted, (turn * GripRotation).Normalized());
        }

        private void PlaceCut(Vector3 grip, Quaternion rotation, double time, bool limitSpeed,
            Vector3? front = null, Vector3 inward = default)
        {
            float dt = (float)(time - _lastCutTime);
            if (limitSpeed && dt > 0f && dt < 0.08f)
            {
                grip = _lastCutGrip.MoveToward(grip, 5.5f * dt);
                float angle = _lastCutRotation.AngleTo(rotation);
                if (angle > 0.0001f) rotation = _lastCutRotation.Slerp(rotation, Mathf.Min(1f, 12f * dt / angle));
            }
            var wrist = GripWorld;
            var original = GripRotation;
            if (front.HasValue)
                grip -= inward * ApproachOverlap(grip, rotation * original.Inverse(), front.Value, inward);
            var left = _supportArm?.Wrist.Origin ?? wrist;
            var leftRotation = _supportArm?.WorldRotation ?? original;
            _arm.Place(grip, rotation.Normalized());
            _applied = true;
            _lastCutTime = time;
            _lastCutGrip = GripWorld;
            _lastCutRotation = GripRotation;
            CarrySupport(wrist, left, leftRotation, (_lastCutRotation * original.Inverse()).Normalized());
        }

        private float ApproachOverlap(Vector3 grip, Quaternion turn, Vector3 front, Vector3 inward)
        {
            var mesh = MeshWorld;
            var wrist = GripWorld;
            float depth = 0f;
            foreach (var station in _cuttingEdge)
            {
                var toEdge = grip - front + turn * (mesh * station - wrist);
                depth = Mathf.Max(depth, toEdge.Dot(inward) + 0.012f);
            }
            return depth;
        }

        private static Vector3 FeasibleLever(Vector3 lever, Vector3 toward, float reach)
        {
            float length = lever.Length(), distance = toward.Length();
            if (length < 0.0001f || distance < 0.0001f) return lever;
            float cosine = (distance * distance + length * length - reach * reach) / (2f * distance * length);
            return ClosestInCone(lever / length, toward / distance, Mathf.Clamp(cosine, -1f, 1f)) * length;
        }

        private void CarrySupport(Vector3 wrist, Vector3 left, Quaternion rotation, Quaternion turn)
        {
            if (_supportArm == null) return;
            float hold = 1f - Mathf.SmoothStep(0.24f, 0.39f, left.DistanceTo(wrist));
            if (hold <= 0f) return;
            var target = GripWorld + turn * (left - wrist);
            _supportArm.Place(left.Lerp(target, hold), rotation.Slerp((turn * rotation).Normalized(), hold));
            _supportPlaced = true;
        }
    }
}
