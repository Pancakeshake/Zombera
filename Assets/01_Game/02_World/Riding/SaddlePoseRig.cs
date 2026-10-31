// Scope: the seated rider pose — knee splay from the animator's pose, then two-bone IK to tack.
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Melee;
using Zombera.Riding;

namespace Zombera.World.Riding
{
    /// <summary>
    ///     Added to the rider on enter and removed on exit. Runs after the Animator: splays each knee
    ///     forward and outward from the animator's pose, then bends each leg to its stirrup with a two-bone IK
    ///     whose pole carries the splay. Hands reach the reins only while no weapon is held. Bones are
    ///     re-resolved when the animator or avatar changes (UMA swaps them after a build); everything is cached
    ///     and the only log is one clear warning. The spine and head are never touched.
    /// </summary>
    public sealed class SaddlePoseRig : MonoBehaviour
    {
        private const float MinReach = 0.001f;
        private const float MinPoleSqr = 0.000001f;
        private const float ResolveRetrySeconds = 0.5f;

        [Header("Saddle pose (degrees, relative to the hips)")]
        [SerializeField] private float _saddleSplayDegrees = 20f;

        [Header("Couched lance (degrees)")]
        [Tooltip("Downward tilt of the lance from the horse's forward while couched.")]
        [SerializeField] private float _lanceCouchDownDegrees = 18f;

        [Tooltip("How far the resting lance rises above horizontal.")]
        [SerializeField] private float _lanceReadyUpDegrees = 25f;

        [Tooltip("How far the resting lance leans back from vertical.")]
        [SerializeField] private float _lanceReadyBackDegrees = 8f;

        [Tooltip("Hand-local axis the weapon's long axis follows; adjust if the grip socket differs.")]
        [SerializeField] private Vector3 _lanceHandAxis = Vector3.up;

        private RideableHorse _horse;
        private WeaponSystem _weapons;
        private Animator _animator;
        private Avatar _avatar;
        private bool _resolved;
        private bool _warned;
        private float _nextResolveAt;

        private Transform _hips;
        private Transform _spine;
        private Transform _chest;
        private Transform _leftUpperLeg;
        private Transform _leftLowerLeg;
        private Transform _leftFoot;
        private Transform _rightUpperLeg;
        private Transform _rightLowerLeg;
        private Transform _rightFoot;
        private Transform _leftUpperArm;
        private Transform _leftLowerArm;
        private Transform _leftHand;
        private Transform _rightUpperArm;
        private Transform _rightLowerArm;
        private Transform _rightHand;

        private float _leftLegUpperLength;
        private float _leftLegLowerLength;
        private float _rightLegUpperLength;
        private float _rightLegLowerLength;
        private float _leftArmUpperLength;
        private float _leftArmLowerLength;
        private float _rightArmUpperLength;
        private float _rightArmLowerLength;

        private float _hipsHeight;
        private bool _hipsHeightResolved;

        /// <summary>True once the hips height has been measured against the unit root for this rig.</summary>
        public bool HasHipsHeight => _hipsHeightResolved;

        /// <summary>
        ///     The hips' height above the unit root in unit-root space, measured when the bones resolve.
        ///     The seat offset is its negation, so this follows each UMA body size instead of a constant.
        /// </summary>
        public float HipsHeight => _hipsHeightResolved ? _hipsHeight : 0f;

        private void Awake()
        {
            _weapons = GetComponent<WeaponSystem>();
        }

        /// <summary>Binds the horse whose stirrups and reins the rider reaches for.</summary>
        public void Initialize(RideableHorse horse)
        {
            _horse = horse;
            if (_weapons == null) _weapons = GetComponent<WeaponSystem>();
            _resolved = false;
            _hipsHeightResolved = false;
        }

        private void LateUpdate()
        {
            if (!ResolveBones())
            {
                WarnMissingBones();
                return;
            }

            var horse = _horse;
            if (horse == null) return;

            ApplyLeg(_leftUpperLeg, _leftLowerLeg, _leftFoot, horse.StirrupLeft, -1f,
                _leftLegUpperLength, _leftLegLowerLength);
            ApplyLeg(_rightUpperLeg, _rightLowerLeg, _rightFoot, horse.StirrupRight, 1f,
                _rightLegUpperLength, _rightLegLowerLength);

            if (HasWeapon())
            {
                if (IsLanceEquipped())
                {
                    ApplyLanceHand(horse);
                    return;
                }

                ApplyAimTorso(horse);
                return;
            }

            ApplyHand(_leftUpperArm, _leftLowerArm, _leftHand, horse.ReinLeft,
                _leftArmUpperLength, _leftArmLowerLength);
            ApplyHand(_rightUpperArm, _rightLowerArm, _rightHand, horse.ReinRight,
                _rightArmUpperLength, _rightArmLowerLength);
        }

        private bool ResolveBones()
        {
            var animator = _animator;
            if (animator == null && Time.time >= _nextResolveAt)
            {
                _nextResolveAt = Time.time + ResolveRetrySeconds;
                animator = GetComponentInChildren<Animator>();
                if (animator == null) return false;
            }

            if (animator == null) return false;

            var avatar = animator.avatar;
            if (_resolved && ReferenceEquals(animator, _animator) && ReferenceEquals(avatar, _avatar))
                return _hips != null;

            _animator = animator;
            _avatar = avatar;
            CacheBones(animator);
            return _hips != null;
        }

        private void CacheBones(Animator animator)
        {
            _hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            _leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            _leftLowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            _leftFoot = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            _rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            _rightLowerLeg = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            _rightFoot = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            _leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            _leftHand = animator.GetBoneTransform(HumanBodyBones.LeftHand);
            _rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            _rightHand = animator.GetBoneTransform(HumanBodyBones.RightHand);

            _leftLegUpperLength = BoneLength(_leftUpperLeg, _leftLowerLeg);
            _leftLegLowerLength = BoneLength(_leftLowerLeg, _leftFoot);
            _rightLegUpperLength = BoneLength(_rightUpperLeg, _rightLowerLeg);
            _rightLegLowerLength = BoneLength(_rightLowerLeg, _rightFoot);
            _leftArmUpperLength = BoneLength(_leftUpperArm, _leftLowerArm);
            _leftArmLowerLength = BoneLength(_leftLowerArm, _leftHand);
            _rightArmUpperLength = BoneLength(_rightUpperArm, _rightLowerArm);
            _rightArmLowerLength = BoneLength(_rightLowerArm, _rightHand);

            // Measure once in world metres above the unit root; InverseTransformPoint would divide by the
            // unit root's scale, but the saddle this height is applied to is scale 1, so nothing is divided.
            _hipsHeightResolved = _hips != null;
            _hipsHeight = _hipsHeightResolved ? _hips.position.y - transform.position.y : 0f;

            _resolved = true;
            _warned = false;
        }

        private void ApplyLeg(
            Transform upper,
            Transform lower,
            Transform foot,
            Transform stirrup,
            float splaySign,
            float upperLength,
            float lowerLength)
        {
            if (upper == null || lower == null || stirrup == null || _hips == null) return;
            if (upperLength <= MinReach || lowerLength <= MinReach) return;

            // Keep the animator's pose as the base: the IK only rotates the bones. The splay is the pole,
            // so the knee bends forward and outward instead of twisting the thigh at its root.
            var footFromHips = foot != null ? Quaternion.Inverse(_hips.rotation) * foot.rotation : Quaternion.identity;
            var splay = _saddleSplayDegrees * splaySign * RiderRightSign();
            var pole = Quaternion.AngleAxis(splay, _hips.up) * _hips.forward;
            AimChain(upper, lower, foot, stirrup.position, pole, upperLength, lowerLength);

            // Aiming the shin must not tilt the foot, so restore its orientation relative to the hips.
            if (foot != null) foot.rotation = _hips.rotation * footFromHips;
        }

        /// <summary>
        ///     Armed: twist the torso toward the weapon's aim yaw, clamped to the firing arc. The same world-up
        ///     delta is applied to spine and chest independently (both captured first) so the chest does not
        ///     double the spine's child rotation, and no bone axis is assumed.
        /// </summary>
        private void ApplyAimTorso(RideableHorse horse)
        {
            var weapons = _weapons;
            if (horse == null || weapons == null) return;
            if (_spine == null && _chest == null) return;

            var aim = weapons.AimPoint;
            var position = transform.position;
            var deltaX = aim.x - position.x;
            var deltaZ = aim.z - position.z;
            if ((deltaX * deltaX) + (deltaZ * deltaZ) <= 0.01f) return;

            var aimYaw = Mathf.Atan2(deltaX, deltaZ) * Mathf.Rad2Deg;
            var offset = Mathf.Clamp(
                Mathf.DeltaAngle(horse.State.YawDegrees, aimYaw),
                -MountedAccuracy.FiringHalfArcDegrees,
                MountedAccuracy.FiringHalfArcDegrees);
            if (Mathf.Abs(offset) < 0.01f) return;

            var spineRotation = _spine != null ? _spine.rotation : Quaternion.identity;
            var chestRotation = _chest != null ? _chest.rotation : Quaternion.identity;
            var delta = Quaternion.AngleAxis(offset, Vector3.up);
            if (_spine != null) _spine.rotation = delta * spineRotation;
            if (_chest != null) _chest.rotation = delta * chestRotation;
        }

        /// <summary>
        ///     +1 when the hips' right is the rider's right, -1 when the rig is mirrored. A UMA rig's bone
        ///     axes are not guaranteed to agree with the unit root, so the splay sign must be checked.
        /// </summary>
        private float RiderRightSign()
        {
            return Vector3.Dot(_hips.right, transform.right) < 0f ? -1f : 1f;
        }

        private void ApplyHand(
            Transform upper,
            Transform lower,
            Transform hand,
            Transform rein,
            float upperLength,
            float lowerLength)
        {
            if (upper == null || lower == null || rein == null || _hips == null) return;

            AimChain(upper, lower, hand, rein.position, -_hips.forward, upperLength, lowerLength);
        }

        /// <summary>
        ///     Places the middle joint from the solver's bend angle and the pole plane, then rotates each bone by
        ///     the delta between its live direction and the wanted one. Rig-agnostic: no bone axis is assumed.
        /// </summary>
        private void AimChain(
            Transform upper,
            Transform lower,
            Transform end,
            Vector3 target,
            Vector3 pole,
            float upperLength,
            float lowerLength)
        {
            if (upper == null || lower == null) return;
            if (upperLength <= MinReach || lowerLength <= MinReach) return;

            var root = upper.position;
            var toTarget = target - root;
            var distance = toTarget.magnitude;
            if (distance <= MinReach) return;

            var direction = toTarget * (1f / distance);
            var bendDegrees = TwoBoneSolver.BendDegrees(upperLength, lowerLength, distance);
            var bendRadians = bendDegrees * Mathf.Deg2Rad;

            // Rebuild the reachable span from the clamped angle: c^2 = a^2 + b^2 - 2ab*cos(C).
            var span = Mathf.Sqrt(Mathf.Max(0f,
                (upperLength * upperLength) + (lowerLength * lowerLength) -
                (2f * upperLength * lowerLength * Mathf.Cos(bendRadians))));
            if (span <= MinReach) return;

            var along = ((upperLength * upperLength) - (lowerLength * lowerLength) + (span * span)) / (2f * span);
            var height = Mathf.Sqrt(Mathf.Max(0f, (upperLength * upperLength) - (along * along)));

            var poleDirection = Vector3.ProjectOnPlane(pole, direction);
            if (poleDirection.sqrMagnitude < MinPoleSqr) poleDirection = Vector3.Cross(direction, Vector3.up);
            if (poleDirection.sqrMagnitude < MinPoleSqr) return;
            poleDirection.Normalize();

            var knee = root + (direction * along) + (poleDirection * height);
            AimBone(upper, lower.position - root, knee - root);
            if (end == null) return;

            AimBone(lower, end.position - lower.position, target - lower.position);
        }

        private static void AimBone(Transform bone, Vector3 currentDirection, Vector3 wantedDirection)
        {
            if (bone == null) return;
            if (currentDirection.sqrMagnitude < MinPoleSqr) return;
            if (wantedDirection.sqrMagnitude < MinPoleSqr) return;

            bone.rotation = Quaternion.FromToRotation(currentDirection, wantedDirection) * bone.rotation;
        }

        /// <summary>
        ///     Rotates the right hand by the delta between the weapon's current long axis and the wanted one:
        ///     forward and slightly down while couched, up and slightly back while riding with a lance at rest.
        /// </summary>
        private void ApplyLanceHand(RideableHorse horse)
        {
            var hand = _rightHand;
            if (hand == null || horse == null) return;

            var forward = Quaternion.Euler(0f, horse.State.YawDegrees, 0f) * Vector3.forward;
            var wanted = horse.LanceCouched
                ? CouchDirection(forward)
                : ReadyDirection(forward);
            if (wanted.sqrMagnitude < MinPoleSqr) return;

            var axis = _lanceHandAxis.sqrMagnitude > MinPoleSqr ? _lanceHandAxis.normalized : Vector3.up;
            var current = hand.rotation * axis;
            if (current.sqrMagnitude < MinPoleSqr) return;

            hand.rotation = Quaternion.FromToRotation(current.normalized, wanted.normalized) * hand.rotation;
        }

        private Vector3 CouchDirection(Vector3 forward)
        {
            var down = Mathf.Clamp(_lanceCouchDownDegrees, 0f, 80f) * Mathf.Deg2Rad;
            return (forward * Mathf.Cos(down)) - (Vector3.up * Mathf.Sin(down));
        }

        private Vector3 ReadyDirection(Vector3 forward)
        {
            var up = Mathf.Clamp(_lanceReadyUpDegrees, 0f, 80f) * Mathf.Deg2Rad;
            var back = Mathf.Clamp(_lanceReadyBackDegrees, 0f, 80f) * Mathf.Deg2Rad;
            return (Vector3.up * Mathf.Cos(up)) - (forward * Mathf.Sin(back) * Mathf.Cos(up));
        }

        private bool IsLanceEquipped()
        {
            var weapons = _weapons;
            var data = weapons != null && weapons.EquippedWeapon != null
                ? weapons.EquippedWeapon.meleeWeaponData
                : null;
            return data != null && data.meleeClass == MeleeClass.Lance;
        }

        private bool HasWeapon()
        {
            var weapons = _weapons;
            if (weapons == null) return false;

            return weapons.EquippedWeapon != null && weapons.IsWeaponDrawn;
        }

        private void WarnMissingBones()
        {
            if (_warned) return;

            _warned = true;
            Debug.LogWarning(
                "[Riding] SaddlePoseRig found no Humanoid bones on the rider; the saddle pose is skipped (once).",
                this);
        }

        private static float BoneLength(Transform from, Transform to)
        {
            if (from == null || to == null) return 0f;

            return Vector3.Distance(from.position, to.position);
        }
    }
}
