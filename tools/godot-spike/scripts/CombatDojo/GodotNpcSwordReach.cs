// Places a mounted sword against a parry face while preserving the grip and any shield on the other arm.
using System.Collections.Generic;
using Godot;
using Arm = Zombera.GodotSpike.GodotNpcSpearReach.Arm;
using Joint = Zombera.GodotSpike.GodotNpcSpearReach.Joint;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotNpcSwordReach
    {
        private readonly Skeleton3D _rig;
        private readonly Arm _arm, _shieldArm;
        private readonly Joint _back;
        private readonly Transform3D _meshInHand;
        private readonly Vector3 _edge;
        private readonly Vector3[] _steel;
        private Vector3[] _cuttingEdge;
        private Arm _supportArm;
        private bool _supportPlaced;
        private bool _applied, _bodyTurned;
        private Transform3D MeshWorld => _rig.GlobalTransform * _rig.GetBoneGlobalPose(_arm.Wrist.Bone) * _meshInHand;
        internal Vector3 EdgeWorld => MeshWorld * _edge;
        internal Vector3 GripWorld => _arm.Wrist.Origin;
        internal Quaternion GripRotation => _arm.WorldRotation;
        internal float LastGapMeters { get; private set; }

        private GodotNpcSwordReach(Skeleton3D rig, Transform3D meshInHand, Vector3[] steel)
        {
            _rig = rig;
            _arm = new Arm(rig, "Right");
            var mount = rig.GetNodeOrNull<BoneAttachment3D>("ZomberaLeftHandWeapon");
            if (mount?.GetNodeOrNull<Node3D>("WeaponMetricScaleRoot/WeaponGripHolder/CanonWpn_shield") != null)
            {
                var support = new Arm(rig, "Left");
                if (support.Valid && support.Wrist.Bone == mount.BoneIdx) _shieldArm = support;
            }
            _back = new Joint(rig, "LowerBack");
            _meshInHand = meshInHand;
            _steel = steel;
            _edge = steel[0];
            foreach (var vertex in steel)
                if (vertex.Y > _edge.Y) _edge = vertex;
        }

        internal static GodotNpcSwordReach Bind(Skeleton3D rig)
        {
            var mount = rig?.GetNodeOrNull<BoneAttachment3D>("ZomberaRightHandWeapon");
            var mesh = mount == null ? null : GodotGlbMeshExtractor.FindFirst<MeshInstance3D>(mount);
            if (mount == null || mount.BoneIdx < 0 || mesh?.Mesh == null || mesh.Mesh.GetSurfaceCount() < 2) return null;
            // Material slot 1 is the actual steel, including the curved distal edge and guard.
            var verts = mesh.Mesh.SurfaceGetArrays(1)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (verts.Length == 0) return null;
            var steel = new HashSet<Vector3>(verts);
            var points = new Vector3[steel.Count];
            steel.CopyTo(points);
            var meshInHand = mount.GlobalTransform.AffineInverse() * mesh.GlobalTransform;
            var sword = new GodotNpcSwordReach(rig, meshInHand, points);
            sword.BindCuttingEdge(mesh.Mesh, verts);
            return sword._back.Valid && sword._arm.Valid && sword._arm.Wrist.Bone == mount.BoneIdx ? sword : null;
        }

        internal void Restore()
        {
            if (!_applied) return;
            if (_supportPlaced) { _supportArm.Restore(); _supportPlaced = false; }
            _arm.Restore();
            if (_bodyTurned)
            {
                _shieldArm?.Restore();
                _back.Restore();
                _bodyTurned = false;
            }
            _applied = false;
        }

        // After separation the held weapon follows the hand directly, free of the contact plane.
        internal void ApplyReleasedGrip(Vector3 worldWrist, Quaternion worldRotation)
        {
            Restore();
            if (!worldWrist.IsFinite() || !worldRotation.IsFinite() || worldRotation.LengthSquared() < 0.000001f) return;
            _arm.Place(worldWrist, worldRotation.Normalized());
            LastGapMeters = GripWorld.DistanceTo(worldWrist);
            _applied = true;
        }

        internal void Apply(Vector3 target, Vector3 outwardNormal, float weight, Vector3? bladeDirection = null)
        {
            Restore();
            if (!target.IsFinite() || !outwardNormal.IsFinite() || outwardNormal.IsZeroApprox()) return;
            var mesh = MeshWorld;
            var edge = mesh * _edge;
            LastGapMeters = edge.DistanceTo(target);
            weight = Mathf.Clamp(weight, 0f, 1f);
            if (weight <= 0f) return;

            var wrist = GripWorld;
            var original = _arm.WorldRotation;
            var blade = edge - wrist;
            if (blade.IsZeroApprox()) return;
            var shieldPosition = _shieldArm?.Wrist.Origin ?? Vector3.Zero;
            var shieldRotation = _shieldArm?.WorldRotation ?? Quaternion.Identity;
            var shoulder = _arm.Upper.Origin;
            float yaw = (edge - shoulder).Slide(Vector3.Up).SignedAngleTo((target - shoulder).Slide(Vector3.Up), Vector3.Up);
            // A wide upper-body turn can pull the shield wrist beyond its own arm reach.
            float torsoLimit = _shieldArm != null ? 0.30f : 0.50f;
            _back.Turn(new Quaternion(Vector3.Up, Mathf.Clamp(yaw * 0.45f, -torsoLimit, torsoLimit) * weight));
            _applied = true;
            _bodyTurned = true;
            _shieldArm?.Place(shieldPosition, shieldRotation);

            var normal = outwardNormal.Normalized();
            var hint = bladeDirection.GetValueOrDefault().Normalized();
            if (!hint.IsFinite()) hint = Vector3.Zero;
            var tangent = (hint.IsZeroApprox() ? blade : hint).Slide(normal).Normalized();
            if (tangent.IsZeroApprox()) tangent = Mathf.Abs(normal.Y) < 0.9f ? Vector3.Up.Slide(normal).Normalized() : Vector3.Right;
            // Retain a slicing silhouette. Reach constraints steepen the angle only when required.
            var inward = -normal;
            var goal = target;
            var reach = _arm.MaxReach();
            var axis = ReachableDirection(goal - _arm.Upper.Origin, blade.Length(), reach, tangent, inward, hint);
            var turn = GodotNpcShieldClash.Arc(blade, axis);
            float clearance = LeadingSteel(mesh.Basis, turn, normal);
            if (clearance > 0.0001f)
            {
                goal += normal * clearance;
                axis = ReachableDirection(goal - _arm.Upper.Origin, blade.Length(), reach, tangent, inward, hint);
                turn = GodotNpcShieldClash.Arc(blade, axis);
            }

            var grip = goal - turn * blade;
            var blended = Quaternion.Identity.Slerp(turn, weight);
            _arm.Place(wrist.Lerp(grip, weight), (blended * original).Normalized());
            LastGapMeters = EdgeWorld.DistanceTo(target);
        }

        private float LeadingSteel(Basis meshBasis, Quaternion turn, Vector3 normal)
        {
            var local = meshBasis.Transposed() * (turn.Inverse() * normal);
            float front = 0f;
            foreach (var vertex in _steel) front = Mathf.Max(front, (_edge - vertex).Dot(local));
            return front;
        }

        private static Vector3 ClosestInCone(Vector3 direction, Vector3 axis, float cosine)
        {
            if (direction.Dot(axis) >= cosine) return direction;
            var lateral = direction.Slide(axis);
            if (lateral.IsZeroApprox()) lateral = axis.Cross(Mathf.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right);
            return axis * cosine + lateral.Normalized() * Mathf.Sqrt(1f - cosine * cosine);
        }

        // The blade direction must be inside the arm's reachable cone. Use the shallowest feasible
        // angle against the face, then retain as much of the authored tangential sweep as that cone allows.
        private static Vector3 ReachableDirection(Vector3 toward, float bladeLength, float reach,
            Vector3 tangent, Vector3 inward, Vector3 hint)
        {
            const float preferredDepth = 0.23f;
            float distance = toward.Length();
            if (distance < 0.0001f) return (tangent + inward * preferredDepth).Normalized();
            var axis = toward / distance;
            float cap = Mathf.Clamp((distance * distance + bladeLength * bladeLength - reach * reach) /
                (2f * distance * bladeLength), -1f, 1f);
            if (cap >= 0.999999f) return axis;
            if (!hint.IsZeroApprox())
            {
                var nearest = ClosestInCone(hint, axis, cap);
                if (nearest.Dot(inward) >= 0.06f) return nearest;
            }
            float axial = Mathf.Clamp(axis.Dot(inward), -1f, 1f);
            var onFace = axis.Slide(inward);
            float lateral = onFace.Length();
            float spread = lateral * Mathf.Sqrt(1f - cap * cap);
            float low = -axial >= cap ? -1f : axial * cap - spread;
            float high = axial >= cap ? 1f : axial * cap + spread;
            float depth = Mathf.Clamp(preferredDepth, low, high);
            float width = Mathf.Sqrt(Mathf.Max(0f, 1f - depth * depth));
            if (lateral * width < 0.00001f) return inward * depth + tangent * width;
            onFace /= lateral;
            float threshold = Mathf.Clamp((cap - axial * depth) / (lateral * width), -1f, 1f);
            if (tangent.Dot(onFace) < threshold)
            {
                var side = inward.Cross(onFace);
                if (tangent.Dot(side) < 0f) side = -side;
                tangent = onFace * threshold + side * Mathf.Sqrt(1f - threshold * threshold);
            }
            return inward * depth + tangent * width;
        }
    }
}
