// Places the sampled props together on a confirmed arena contact, then releases into the authored reactions.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class GodotNpcShieldClash
    {
        private const float HoldSeconds = 0.065f, ReleaseSeconds = 0.25f;
        private readonly Mount _shield, _sword, _pole;
        private readonly Joint _poleBack, _shieldBack, _shieldArm, _swordArm, _shieldElbow, _shieldHand, _poleWrist;
        private readonly UpperPose _polePose, _shieldPose;
        private readonly int _middle, _thumb;
        private Joint _otherPivot;
        private Mount _other;
        private Vector3 _polePoint, _otherPoint;
        private Quaternion _poleTurn, _otherTurn, _lean;
        private bool _shieldDefends, _parried, _queued;
        private bool _tipPinned;
        private float _faceSide;
        private float _age;
        private Quaternion _trackingPole = Quaternion.Identity, _trackingBack = Quaternion.Identity, _trackingArm = Quaternion.Identity;
        private bool _tracking, _trackingRequested;
        private float _trackingWeight, _untilReselect;

        internal bool Active { get; private set; }
        internal float LastContactGapMeters { get; private set; }
        internal Vector3 LastContactWorld { get; private set; }
        internal float ReactionRadians { get; private set; }

        private GodotNpcShieldClash(Mount shield, Mount sword, Mount pole)
        {
            _shield = shield; _sword = sword; _pole = pole;
            _poleBack = new Joint(pole.Rig, "LowerBack");
            _shieldBack = new Joint(shield.Rig, "LowerBack");
            _shieldArm = new Joint(shield.Rig, "LeftArm");
            _swordArm = new Joint(sword.Rig, "RightArm");
            _shieldElbow = new Joint(shield.Rig, "LeftForeArm"); _shieldHand = new Joint(shield.Rig, "LeftHand");
            _poleWrist = new Joint(pole.Rig, "RightHand");
            _polePose = new UpperPose(pole.Rig); _shieldPose = new UpperPose(shield.Rig);
            _middle = pole.Rig.FindBone("LeftHandFinger03_01"); _thumb = pole.Rig.FindBone("LeftHandFinger05_01");
        }

        internal static GodotNpcShieldClash Bind(Node3D shieldFighter, Node3D poleFighter)
        {
            if (shieldFighter == null || poleFighter == null) return null;
            var a = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(shieldFighter);
            var b = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(poleFighter);
            var shield = Mount.Bind(a, true);
            var sword = Mount.Bind(a, false);
            var pole = Mount.Bind(b, false);
            if (shield == null || sword == null || pole == null) return null;
            var clash = new GodotNpcShieldClash(shield, sword, pole);
            return clash._poleBack.Valid && clash._shieldBack.Valid && clash._shieldArm.Valid && clash._swordArm.Valid
                && clash._shieldElbow.Valid && clash._shieldHand.Valid && clash._poleWrist.Valid
                ? clash : null;
        }

        internal void QueueContact(bool shieldDefends, bool parried)
        {
            Cancel();
            _shieldDefends = shieldDefends;
            _parried = parried;
            _other = shieldDefends ? _shield : _sword;
            _queued = Active = true;
            _tipPinned = false;
            _age = 0f;
        }

        internal void TrackGuard(float clipNormTime, double dt)
        {
            if (Active || dt <= 0.0) return;
            // The pole strike enters release at about 0.22 on the shipped clip. Leave clearance until confirmed.
            _trackingWeight = Mathf.SmoothStep(0.085f, 0.205f, clipNormTime)
                * (1f - Mathf.SmoothStep(0.28f, 0.42f, clipNormTime));
            _trackingRequested = _trackingWeight > 0.001f;
            _tracking |= _trackingRequested;
        }

        internal void Cancel()
        {
            if (Active || _tracking) RestorePose();
            _queued = Active = _tracking = _trackingRequested = false;
            _trackingPole = _trackingBack = _trackingArm = Quaternion.Identity;
            _untilReselect = 0f;
            ReactionRadians = 0f;
        }

        internal void Apply(double dt)
        {
            if (!Active)
            {
                if (_tracking) ApplyTracking((float)Math.Max(0.0, dt));
                return;
            }
            RestorePose();
            if (_age >= HoldSeconds + ReleaseSeconds) { Cancel(); return; }
            if (_queued)
            {
                _polePose.Capture(); _shieldPose.Capture();
            }
            float fade = 1f - Mathf.SmoothStep(0f, ReleaseSeconds, _age - HoldSeconds);
            // Retain the contact posture while the animation player enters recovery underneath it.
            if (_age > 0f)
            {
                _polePose.Apply(fade); _shieldPose.Apply(fade);
                KeepSupportHand(fade);
            }
            Compress();
            if (_queued)
            {
                SelectContact();
                _faceSide = Mathf.Sign((_shield.World.AffineInverse() * (_pole.World * _pole.GripLocal)).Z);
            }
            _queued = false;
            if (_lean != Quaternion.Identity) _shieldBack.Turn(Quaternion.Identity.Slerp(_lean, fade));
            if (_age <= HoldSeconds) SolveHeldContact();
            _poleBack.Turn(Quaternion.Identity.Slerp(_poleTurn, fade));
            _otherPivot.Turn(Quaternion.Identity.Slerp(_otherTurn, fade));
            if (_age <= HoldSeconds)
            {
                var pole = _pole.World * _polePoint;
                var other = _other.World * _otherPoint;
                if (_shieldDefends && pole.DistanceSquaredTo(other) > 0.000004f)
                {
                    ReachWithShieldArm(pole - other);
                    other = _other.World * _otherPoint;
                }
                LastContactWorld = (pole + other) * 0.5f;
                LastContactGapMeters = pole.DistanceTo(other);
            }
            _age += (float)Math.Max(0.0, dt);
        }

        private void ApplyTracking(float dt)
        {
            RestorePose();
            var poleTarget = Quaternion.Identity; var backTarget = Quaternion.Identity; var armTarget = Quaternion.Identity;
            if (_trackingRequested) TrackingTargets(dt, out poleTarget, out backTarget, out armTarget);
            var blend = 1f - MathF.Exp(-34f * dt);
            _trackingPole = _trackingPole.Slerp(poleTarget, blend);
            _trackingBack = _trackingBack.Slerp(backTarget, blend);
            _trackingArm = _trackingArm.Slerp(armTarget, blend);
            bool settled = MathF.Abs(_trackingPole.W) > 0.999999f && MathF.Abs(_trackingBack.W) > 0.999999f
                && MathF.Abs(_trackingArm.W) > 0.999999f;
            if (settled && !_trackingRequested) { Cancel(); return; }
            _poleBack.Turn(_trackingPole); _shieldBack.Turn(_trackingBack); _shieldArm.Turn(_trackingArm);
            _trackingRequested = false;
        }

        private void TrackingTargets(float dt, out Quaternion pole, out Quaternion back, out Quaternion arm)
        {
            _other = _shield;
            _shieldDefends = true;
            _untilReselect -= dt;
            if (_untilReselect <= 0f)
            {
                SelectContact();
                _untilReselect = 1f / 30f;
            }
            float separation = (_pole.World * _polePoint).DistanceTo(_other.World * _otherPoint);
            float weight = MathF.Min(_trackingWeight, Mathf.Clamp(1f - 0.09f / MathF.Max(0.09f, separation), 0f, 0.87f));
            if (_lean != Quaternion.Identity) _shieldBack.Turn(_lean);
            SolveContact();
            if (_lean != Quaternion.Identity) _shieldBack.Restore();
            pole = Quaternion.Identity.Slerp(_poleTurn, weight);
            back = Quaternion.Identity.Slerp(_otherPivot == _shieldBack ? _otherTurn : _lean, weight);
            arm = _otherPivot == _shieldArm ? Quaternion.Identity.Slerp(_otherTurn, weight) : Quaternion.Identity;
        }

        private void RestorePose()
        {
            _shieldArm.Restore(); _swordArm.Restore();
            _shieldElbow.Restore(); _shieldHand.Restore(); _poleWrist.Restore();
            _shieldBack.Restore(); _poleBack.Restore();
            _shieldPose.Restore(); _polePose.Restore();
        }

        private void KeepSupportHand(float weight)
        {
            if (_middle < 0 || _thumb < 0) return;
            var rig = _pole.Rig;
            var palm = rig.ToGlobal((rig.GetBoneGlobalPose(_middle).Origin + rig.GetBoneGlobalPose(_thumb).Origin) * 0.5f);
            var world = _pole.World;
            var wrist = _poleWrist.Origin;
            var grip = world * _pole.GripLocal - wrist;
            var axis = (world * _pole.Tip - world * _pole.GripEnd).Normalized();
            var along = grip.Dot(axis);
            var reach = palm - wrist;
            var station = MathF.Sqrt(MathF.Max(0f, reach.LengthSquared() - grip.LengthSquared() + along * along)) - along;
            var turn = Arc(grip + axis * station, reach);
            _poleWrist.Turn(Quaternion.Identity.Slerp(turn, weight));
        }

        private void Compress()
        {
            var attack = 0.14f + 0.86f * Mathf.SmoothStep(0f, HoldSeconds, _age);
            var release = 1f - Mathf.SmoothStep(0f, ReleaseSeconds, _age - HoldSeconds);
            var load = attack * release;
            ReactionRadians = (_parried ? 0.15f : 0.12f) * load;
            var apart = _poleBack.Origin - _shieldBack.Origin;
            var axis = Vector3.Up.Cross(apart).Normalized();
            if (axis.IsZeroApprox()) return;
            _poleBack.Turn(new Quaternion(axis, ReactionRadians * 0.52f));
            _shieldBack.Turn(new Quaternion(axis, -ReactionRadians));
            if (!_shieldDefends) return;
            var elbow = _shieldElbow.Origin;
            var wrist = _shield.HandOrigin;
            var give = (Vector3.Up * 0.018f - apart.Normalized() * 0.085f) * load;
            _shieldElbow.Turn(Arc(wrist - elbow, wrist + give - elbow));
        }

        private void SelectContact()
        {
            var poleWorld = _pole.World;
            var otherWorld = _other.World;
            var arm = _shieldDefends ? _shieldArm : _swordArm;
            arm.CacheOrigin(); _shieldBack.CacheOrigin(); _poleBack.CacheOrigin();
            float best = float.PositiveInfinity;
            var poleBase = _shieldDefends ? _pole.EdgeBase : _pole.GripEnd;
            var start = poleWorld * poleBase;
            var end = poleWorld * _pole.Tip;
            var back = _shieldBack.CachedOrigin;
            var axis = Vector3.Up.Cross(_poleBack.CachedOrigin - back).Normalized();
            var lean = axis.IsZeroApprox() ? Quaternion.Identity : new Quaternion(axis, 0.16f + ReactionRadians);
            var leaningArm = back + lean * (arm.CachedOrigin - back);
            var incomingDepth = (otherWorld.AffineInverse() * (poleWorld * _pole.GripEnd)).Z;
            // Sample on the physical head during a shield block, and along the shaft when it guards the sword.
            foreach (var local in _other.Samples)
            {
                // Shield thickness is along mesh-local Z. Prefer contact on the face approached by the shaft.
                var rearFace = _shieldDefends && MathF.Abs(incomingDepth) > 0.04f && local.Z * MathF.Sign(incomingDepth) < 0.012f;
                float surfaceCost = Active && rearFace ? 0.08f : 0f;
                var other = otherWorld * local;
                var leaningPoint = back + lean * (other - back);
                for (int i = 0; i <= 12; i++)
                {
                    var poleLocal = poleBase.Lerp(_pole.Tip, i / 12f);
                    var pole = start.Lerp(end, i / 12f);
                    Score(arm, arm.CachedOrigin, poleLocal, local, pole, other, Quaternion.Identity, surfaceCost, ref best);
                    Score(_shieldBack, back, poleLocal, local, pole, other, Quaternion.Identity, surfaceCost, ref best);
                    Score(arm, leaningArm, poleLocal, local, pole, leaningPoint, lean, surfaceCost, ref best);
                }
            }
        }

        private void Score(Joint pivot, Vector3 q, Vector3 poleLocal, Vector3 otherLocal, Vector3 pole, Vector3 other,
            Quaternion lean, float surfaceCost, ref float best)
        {
            var p = _poleBack.CachedOrigin;
            var meet = MeetingPoint(p, pole, q, other, out var miss);
            var cost = pole.DistanceSquaredTo(meet) + 1.3f * other.DistanceSquaredTo(meet) + 60f * miss * miss + surfaceCost;
            if (miss > 0.002f) cost += 4f;
            if (pivot == _shieldBack) cost += 0.0025f;
            if (lean != Quaternion.Identity) cost += 0.006f;
            if (cost >= best) return;
            best = cost;
            _polePoint = poleLocal; _otherPoint = otherLocal; _otherPivot = pivot; _lean = lean;
        }

        private void SolveHeldContact()
        {
            if (_shieldDefends && !_tipPinned && _age > 0f) KeepShieldAnchor();
            SolveContact();
            if (!_shieldDefends || _tipPinned) return;
            var pivot = _otherPivot.Origin;
            var predicted = _poleBack.Origin + _poleTurn * (_pole.World * _pole.MetalTip - _poleBack.Origin);
            var localTip = _shield.World.AffineInverse() * (pivot + _otherTurn.Inverse() * (predicted - pivot));
            if (!_shield.Surface.TryLimitTip(localTip, _faceSide, out var front)) return;
            _polePoint = _pole.MetalTip; _otherPoint = front; _tipPinned = true;
            SolveContact();
        }

        private void KeepShieldAnchor()
        {
            var p = _poleBack.Origin; var q = _otherPivot.Origin;
            var world = _pole.World; var other = _other.World * _otherPoint;
            float b = q.DistanceTo(other), d = p.DistanceTo(q);
            float min = Mathf.Abs(d - b), max = d + b;
            var radius = p.DistanceTo(world * _polePoint);
            if (radius >= min - 0.001f && radius <= max + 0.001f) return;
            var current = _polePoint;
            float best = float.PositiveInfinity;
            foreach (var candidate in _pole.Samples)
            {
                var a = p.DistanceTo(world * candidate);
                var miss = Mathf.Max(0f, Mathf.Max(min - a, a - max));
                var cost = 80f * miss * miss + candidate.DistanceSquaredTo(current);
                if (cost < best) { best = cost; _polePoint = candidate; }
            }
        }

        private void ReachWithShieldArm(Vector3 delta)
        {
            var rig = _shield.Rig;
            var a = rig.GetBoneGlobalPose(_shieldArm.Bone).Origin;
            var b = rig.GetBoneGlobalPose(_shieldElbow.Bone).Origin;
            var hand = rig.GetBoneGlobalPose(_shieldHand.Bone);
            var bend = (b - a).Slide((hand.Origin - a).Normalized());
            _shieldArm.BeginEdit(); _shieldElbow.BeginEdit(); _shieldHand.BeginEdit();
            GodotSurvivorLegIk.Apply(rig, _shieldArm.Bone, _shieldElbow.Bone, _shieldHand.Bone,
                hand.Origin + rig.GlobalBasis.Inverse() * delta, bend, hand.Basis.GetRotationQuaternion());
            _shieldArm.EndEdit(); _shieldElbow.EndEdit(); _shieldHand.EndEdit();
        }

        private void SolveContact()
        {
            Vector3 p = _poleBack.Origin, q = _otherPivot.Origin;
            Vector3 pole = _pole.World * _polePoint, other = _other.World * _otherPoint;
            var meet = MeetingPoint(p, pole, q, other, out _);
            _poleTurn = Arc(pole - p, meet - p);
            _otherTurn = Arc(other - q, meet - q);
        }

        // Rigid rotations about these two animated joints preserve the displayed mounts and both pole hands.
        // Their reachable points lie on two spheres. Choose the point on their intersection nearest the incoming poses.
        internal static Vector3 MeetingPoint(Vector3 p, Vector3 pole, Vector3 q, Vector3 other, out float miss)
        {
            var delta = q - p;
            var d = MathF.Max(delta.Length(), 0.0001f);
            var axis = delta / d;
            var a = p.DistanceTo(pole); var b = q.DistanceTo(other);
            miss = MathF.Max(0f, MathF.Max(d - a - b, MathF.Abs(a - b) - d));
            var along = Mathf.Clamp((a * a - b * b + d * d) / (2f * d), -a, a);
            var center = p + axis * along;
            var radial = (other.Lerp(pole, 0.44f) - center).Slide(axis);
            if (radial.IsZeroApprox()) radial = (MathF.Abs(axis.Y) < 0.9f ? Vector3.Up : Vector3.Right).Slide(axis);
            return center + radial.Normalized() * MathF.Sqrt(MathF.Max(0f, a * a - along * along));
        }

        internal static Quaternion Arc(Vector3 from, Vector3 to)
        {
            from = from.Normalized(); to = to.Normalized();
            var cross = from.Cross(to);
            var w = 1f + Mathf.Clamp(from.Dot(to), -1f, 1f);
            if (w > 0.00001f) return new Quaternion(cross.X, cross.Y, cross.Z, w).Normalized();
            var ortho = MathF.Abs(from.Y) < 0.9f ? Vector3.Up : Vector3.Right;
            return new Quaternion(from.Cross(ortho).Normalized(), Mathf.Pi);
        }

        private sealed class Joint
        {
            private readonly Skeleton3D _rig;
            private readonly int _bone, _parent;
            private bool _applied;
            private Quaternion _before, _after;
            internal bool Valid => _parent >= 0;
            internal int Bone => _bone;
            internal Vector3 Origin => _rig.ToGlobal(_rig.GetBoneGlobalPose(_bone).Origin);
            internal Vector3 CachedOrigin { get; private set; }
            internal Joint(Skeleton3D rig, string name)
            {
                _rig = rig; _bone = rig.FindBone(name); _parent = _bone < 0 ? -1 : rig.GetBoneParent(_bone);
            }

            internal void Restore()
            {
                if (_applied && MathF.Abs(_rig.GetBonePoseRotation(_bone).Dot(_after)) > 0.9999999f)
                    _rig.SetBonePoseRotation(_bone, _before);
                _applied = false;
                CacheOrigin();
            }

            internal void CacheOrigin() => CachedOrigin = Origin;
            internal void BeginEdit() { if (!_applied) _before = _rig.GetBonePoseRotation(_bone); }
            internal void EndEdit() { _after = _rig.GetBonePoseRotation(_bone); _applied = true; }

            internal void Turn(Quaternion worldDelta)
            {
                var parentWorld = (_rig.GlobalBasis * _rig.GetBoneGlobalPose(_parent).Basis).Orthonormalized().GetRotationQuaternion();
                var pose = _rig.GetBonePoseRotation(_bone);
                if (!_applied) _before = pose;
                _after = (parentWorld.Inverse() * worldDelta * parentWorld * pose).Normalized();
                _rig.SetBonePoseRotation(_bone, _after);
                _applied = true;
            }
        }

        private sealed class UpperPose
        {
            private static readonly string[] Names =
            {
                "LowerBack", "Spine", "Spine1", "LeftShoulder", "RightShoulder", "LeftArm", "RightArm",
                "LeftForeArm", "RightForeArm", "LeftHand", "RightHand"
            };
            private readonly Skeleton3D _rig;
            private readonly int[] _bones = new int[Names.Length];
            private readonly Quaternion[] _anchor = new Quaternion[Names.Length], _authored = new Quaternion[Names.Length],
                _last = new Quaternion[Names.Length];
            private bool _applied;

            internal UpperPose(Skeleton3D rig)
            {
                _rig = rig;
                for (int i = 0; i < Names.Length; i++) _bones[i] = rig.FindBone(Names[i]);
            }

            internal void Capture()
            {
                for (int i = 0; i < _bones.Length; i++)
                    if (_bones[i] >= 0) _anchor[i] = _rig.GetBonePoseRotation(_bones[i]);
            }

            internal void Apply(float weight)
            {
                for (int i = 0; i < _bones.Length; i++)
                {
                    int bone = _bones[i];
                    if (bone < 0) continue;
                    _authored[i] = _rig.GetBonePoseRotation(bone);
                    _last[i] = _authored[i].Slerp(_anchor[i], weight);
                    _rig.SetBonePoseRotation(bone, _last[i]);
                }
                _applied = true;
            }

            internal void Restore()
            {
                if (!_applied) return;
                for (int i = 0; i < _bones.Length; i++)
                {
                    int bone = _bones[i];
                    if (bone >= 0 && MathF.Abs(_rig.GetBonePoseRotation(bone).Dot(_last[i])) > 0.9999999f)
                        _rig.SetBonePoseRotation(bone, _authored[i]);
                }
                _applied = false;
            }
        }

        internal sealed class Mount
        {
            internal readonly Skeleton3D Rig;
            private readonly int _bone;
            private readonly Node3D _holder;
            private readonly Transform3D _metric, _meshInHolder;
            internal readonly Vector3 Tip, EdgeBase, GripEnd, GripLocal, MetalTip;
            internal readonly GodotNpcShieldSurface Surface;
            internal readonly Vector3[] Samples;
            internal Vector3 HandOrigin => Rig.ToGlobal(Rig.GetBoneGlobalPose(_bone).Origin);
            internal Transform3D World => Rig.GlobalTransform * Rig.GetBoneGlobalPose(_bone) * _metric * _holder.Transform * _meshInHolder;

            private Mount(Skeleton3D rig, BoneAttachment3D mount, Node3D holder, MeshInstance3D mesh, bool shield)
            {
                Rig = rig; _bone = mount.BoneIdx; _holder = holder;
                _metric = ((Node3D)holder.GetParent()).Transform;
                _meshInHolder = holder.GlobalTransform.AffineInverse() * mesh.GlobalTransform;
                GripLocal = _meshInHolder.AffineInverse().Origin;
                if (shield)
                {
                    var faces = mesh.Mesh.GetFaces();
                    Surface = new GodotNpcShieldSurface(faces);
                    Samples = new Vector3[2 * (faces.Length / 3)];
                    for (int i = 0; i < faces.Length / 3; i++)
                    {
                        Samples[i * 2] = faces[3 * i];
                        Samples[i * 2 + 1] = (faces[3 * i] + faces[3 * i + 1] + faces[3 * i + 2]) / 3f;
                    }
                    return;
                }
                var box = mesh.GetAabb();
                var axis = (int)box.Size.MaxAxisIndex();
                var delta = Vector3.Zero; delta[axis] = box.Size[axis] * 0.5f;
                var a = box.GetCenter() - delta; var b = box.GetCenter() + delta;
                Tip = (_meshInHolder * a).LengthSquared() > (_meshInHolder * b).LengthSquared() ? a : b;
                var towardGrip = (box.GetCenter() - Tip).Normalized();
                // The physical spearhead is 44 cm long; the sword's visible blade occupies its final 63 cm.
                var pole = box.Size[axis] > 1.3f;
                MetalTip = pole ? GodotNpcShieldSurface.SpearTip(mesh.Mesh, Tip, axis, towardGrip[axis]) : Tip;
                EdgeBase = Tip + towardGrip * (pole ? 0.44f : 0.63f);
                GripEnd = Tip + towardGrip * (box.Size[axis] * 0.80f);
                Samples = new Vector3[13];
                for (int i = 0; i < Samples.Length; i++) Samples[i] = EdgeBase.Lerp(Tip, i / 12f);
            }

            internal static Mount Bind(Skeleton3D rig, bool shield)
            {
                var mount = rig?.GetNodeOrNull<BoneAttachment3D>(shield ? "ZomberaLeftHandWeapon" : "ZomberaRightHandWeapon");
                var holder = mount?.GetNodeOrNull<Node3D>("WeaponMetricScaleRoot/WeaponGripHolder");
                if (holder == null || mount.BoneIdx < 0) return null;
                var mesh = GodotGlbMeshExtractor.FindFirst<MeshInstance3D>(holder);
                if (mesh?.Mesh == null) return null;
                var result = new Mount(rig, mount, holder, mesh, shield);
                return result.Samples.Length > 0 ? result : null;
            }
        }
    }
}
