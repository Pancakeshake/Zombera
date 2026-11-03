// In-game grip: place the view exactly as the accepted grip sheets do, keep it on the current UMA
// RightHand bone across rebuilds, and drive the fingers / support arm. Kept out of WeaponSystem.Visuals.cs
// (already 570 lines) - that file only calls three hooks: MarkVisualPending, ApplyGripIfAvailable,
// SubscribeUmaEvents/UnsubscribeUmaEvents.
using System.Collections.Generic;
using UMA;
using UMA.CharacterSystem;
using UMA.PoseTools;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Zombera.Combat.Firearms;
using Zombera.Data;
using Zombera.Gameplay;
using Zombera.Inventory;

namespace Zombera.Combat
{
    public sealed partial class WeaponSystem
    {
        // ── Tuning ─────────────────────────────────────────────────────────────────────────
        [Header("Grip / socket")]
        [SerializeField] [Min(0.05f)] private float socketRetrySeconds = 0.5f;
        [SerializeField] [Min(0f)] private float graspBlendSeconds = 0.1f;
        [SerializeField] [Min(0f)] private float supportBlendSeconds = 0.15f;

        [Tooltip("Renderer rule: mirrored right palm offset used to turn a support point into a wrist goal.")]
        [SerializeField] private Vector3 supportPalmOffsetRight = new Vector3(-0.07f, 0f, -0.02f);

        private static readonly HashSet<string> RaceFallbackLogged = new HashSet<string>();
        private static readonly HashSet<string> UmaRebuildLogged = new HashSet<string>();

        private readonly HashSet<WeaponSlot> _pendingVisualSlots = new HashSet<WeaponSlot>();
        private readonly List<WeaponSlot> _retryBuffer = new List<WeaponSlot>(4);
        private readonly Dictionary<int, int> _poseIndexByHash = new Dictionary<int, int>(64);

        private DynamicCharacterAvatar _umaAvatar;
        private bool _umaSubscribed;
        private bool _gripCatalogMissing;
        private float _socketRetryAt;
        private string _resolvedRace;

        private EquipmentSlot _activeEquipmentSlot = EquipmentSlot.RightHand;
        private Transform _supportTarget;
        private Transform _supportTargetBound;
        private Transform _supportHint;
        private Transform _supportView;
        private TwoBoneIKConstraint _supportConstraint;
        private Rig _supportRig;
        private float _supportWeight;
        private float _debugSupportWeight = -1f;
        private float _graspWeight;
        private bool _hasSupportGrip;
        private Vector3 _supportLocalPosition;

        private Transform[] _poseBones = new Transform[0];
        private Quaternion[] _poseBase = new Quaternion[0];
        private Quaternion[] _poseRight = new Quaternion[0];
        private Quaternion[] _poseLeft = new Quaternion[0];
        private bool[] _poseIsLeft = new bool[0];
        private bool _poseCached;
        private bool _poseApplied;

        // ── Called from WeaponSystem.Visuals.cs ───────────────────────────────────────────

        /// <summary>No socket yet (UMA still building): remember the slot and retry - never parent to the unit root.</summary>
        private void MarkVisualPending(WeaponSlot slot)
        {
            _pendingVisualSlots.Add(slot);
            _socketRetryAt = Time.unscaledTime + socketRetrySeconds;
        }

        /// <summary>
        ///     Applies the solved grip to the freshly parented view and gives it its ONE world-true size.
        ///     Every slot gets the size (hand, holster, sheath, offhand); only the hand pins the grip.
        /// </summary>
        private void ApplyGripIfAvailable(GameObject view, ItemDefinition item, WeaponSlot slot, WeaponVisualOffset authored)
        {
            if (view == null || item == null) return;

            _pendingVisualSlots.Remove(slot);

            if (slot != WeaponSlot.Hand_R)
            {
                // A stowed weapon / offhand / saya is not in the palm, so its authored attachment point IS
                // the pin: keep that point and only cancel the socket bone's scale.
                ApplyWorldTrueScale(view.transform, authored.scale);
                return;
            }

            if (_resolvedRace == null) _resolvedRace = ResolveGripRace();

            var catalog = WeaponGripCatalog.Load();
            if (catalog == null)
            {
                if (!_gripCatalogMissing)
                {
                    _gripCatalogMissing = true;
                    Debug.LogWarning("[WeaponSystem] WeaponGripCatalog resource missing; keeping serialized offsets.", this);
                }

                PinAuthoredHand(view.transform, authored);
                return;
            }

            if (!catalog.TryGet(item.name, _resolvedRace, out var entry))
            {
                // No catalog entry (the frying pan). Same world-true size, but the view origin is NOT the
                // grip: the pan's origin is its bowl rim and its handle is 0.19-0.30 m along mesh x. Scaling
                // about the origin moves whatever point is in the palm today by (newScale - 1) x its distance
                // from the origin, so that point is what is pinned.
                PinAuthoredHand(view.transform, authored);
                return;
            }

            var transformToPlace = view.transform;
            // ONE TRUE SIZE: cancel the hand's lossy scale per axis, so the prefab draws at its model size.
            // The catalog pose is hand-local and was accepted with the grip in the palm; scaling about the
            // prefab root would move the M14 grip 326 mm out of the palm (its grip is 0.694 m from the root),
            // so the GRIP POINT is re-pinned, not the root. The grip point is derived from the catalog pose
            // itself (see TrueSizeGripMath): no new catalog field and no asset edit.
            var parentLossy = transformToPlace.parent != null ? transformToPlace.parent.lossyScale : Vector3.one;
            var trueLocalScale = ToVector3(TrueSizeGripMath.WorldTrueLocalScale(ToFloat3(parentLossy)));
            // The palm is the one the CATALOG was solved with, never supportPalmOffsetRight: that field is
            // per-instance and may legitimately be retuned for the support wrist goal, which would otherwise
            // move every entry's derived grip point.
            var gripLocal = TrueSizeGripMath.GripLocalFromCatalog(
                ToFloat3(entry.handLocalPosition), ToQuat4(entry.handLocalRotation), TrueSizeGripMath.CatalogPalmOffset);
            transformToPlace.localScale = trueLocalScale;
            transformToPlace.localPosition = ToVector3(TrueSizeGripMath.PinnedHandLocalPosition(
                ToFloat3(entry.handLocalPosition), ToQuat4(entry.handLocalRotation),
                ToFloat3(trueLocalScale), gripLocal));
            transformToPlace.localRotation = entry.handLocalRotation;

            _hasSupportGrip = entry.hasSupport;
            _supportLocalPosition = entry.supportLocalPosition;
            _gripLocalPosition = ToVector3(gripLocal);
            _supportItemName = item.name;
            if (entry.hasSupport) EnsureSupportRig(view, entry);
        }

        /// <summary>
        ///     A Hand_R item with no catalog entry: world-true size, with the point of the weapon that sits on
        ///     the palm today pinned there. The authored offset is the whole placement, so the point is derived
        ///     from it; at hand scale 1 the solve returns the authored position exactly and nothing moves.
        /// </summary>
        private static void PinAuthoredHand(Transform target, in WeaponVisualOffset authored)
        {
            if (target == null) return;
            var lossy = target.parent != null ? target.parent.lossyScale : Vector3.one;
            var localScale = ToVector3(
                TrueSizeGripMath.AuthoredWorldTrueLocalScale(ToFloat3(authored.scale), ToFloat3(lossy)));
            var authoredRotation = Quaternion.Euler(authored.rotation);
            target.localScale = localScale;
            target.localRotation = authoredRotation;
            target.localPosition = ToVector3(TrueSizeGripMath.PinnedAuthoredHandLocalPosition(
                ToFloat3(authored.position), ToQuat4(authoredRotation), ToFloat3(authored.scale),
                ToFloat3(localScale), TrueSizeGripMath.CatalogPalmOffset));
        }

        /// <summary>Keeps an authored attachment at its authored world size under a scaled socket bone.</summary>
        private static void ApplyWorldTrueScale(Transform target, Vector3 authoredScale)
        {
            if (target == null) return;
            var lossy = target.parent != null ? target.parent.lossyScale : Vector3.one;
            target.localScale = ToVector3(
                TrueSizeGripMath.AuthoredWorldTrueLocalScale(ToFloat3(authoredScale), ToFloat3(lossy)));
        }

        private static Quat4 ToQuat4(Quaternion value)
        {
            return new Quat4(value.x, value.y, value.z, value.w);
        }

        // ── UMA lifecycle ─────────────────────────────────────────────────────────────────

        private void SubscribeUmaEvents()
        {
            var avatar = GetComponentInChildren<DynamicCharacterAvatar>(true);
            if (avatar == null || avatar == _umaAvatar) return;

            UnsubscribeUmaEvents();
            _umaAvatar = avatar;
            avatar.CharacterCreated.AddListener(OnUmaCharacterChanged);
            avatar.CharacterUpdated.AddListener(OnUmaCharacterChanged);
            _umaSubscribed = true;
        }

        private void UnsubscribeUmaEvents()
        {
            if (!_umaSubscribed || _umaAvatar == null) return;
            _umaAvatar.CharacterCreated.RemoveListener(OnUmaCharacterChanged);
            _umaAvatar.CharacterUpdated.RemoveListener(OnUmaCharacterChanged);
            _umaSubscribed = false;
        }

        /// <summary>
        ///     The avatar rebuilt its skeleton, so the old bones (and the view parented to them) are gone or
        ///     stale: rebuild the view and re-apply the grip. Idempotent - both events can fire for one build.
        /// </summary>
        private void OnUmaCharacterChanged(UMAData data)
        {
            _resolvedRace = null;
            _poseCached = false;
            _pendingVisualSlots.Clear();
            TeardownSupportRig();

            if (UmaRebuildLogged.Add(gameObject.name))
                Debug.Log("[WeaponSystem] UMA rebuild detected; re-attaching weapon views and grip.", this);

            RefreshAllSlotVisuals();
        }

        // ── Per-frame tick (hooked from the firearm partial's LateUpdate) ─────────────────

        private void TickGripLateUpdate()
        {
            var inHand = HasFirearmEquipped && IsWeaponDrawn;
            var rightTarget = inHand ? 1f : 0f;
            var supportTarget = inHand && _hasSupportGrip && !IsReloading && _supportConstraint != null ? 1f : 0f;

            _graspWeight = GripAttachMath.BlendWeight(_graspWeight, rightTarget, Time.deltaTime, graspBlendSeconds);
            // Resolve the reach BEFORE the blend: the shortfall can only reduce the wish, and both the
            // slide and the residual weight are state carried into the next frame by the pure solver.
            ResolveSupportReach(supportTarget);
            _supportWeight = GripAttachMath.BlendWeight(_supportWeight, _supportReach.Weight, Time.deltaTime, supportBlendSeconds);

            ApplyGraspPose();
            ApplySupportWeight();
            TickSocketRetry();
        }

        private void ApplySupportWeight()
        {
            if (_supportConstraint == null) return;

            EnsureRigGraphCurrent();
            // Slot-6 probe hook: a forced weight drives one frame at 0 and one at 1 so the A/B can separate
            // "the clip already puts the hand there" from "the IK moved it". Negative = the live blend.
            var weight = _debugSupportWeight >= 0f ? Mathf.Clamp01(_debugSupportWeight) : _supportWeight;
            _supportConstraint.weight = weight;
            if (weight <= 0f || _supportTarget == null || _supportView == null) return;

            var leftHand = ResolveLeftHand();
            var palm = new Vector3(supportPalmOffsetRight.x, -supportPalmOffsetRight.y, -supportPalmOffsetRight.z);
            var handRotation = leftHand != null ? leftHand.rotation : _supportView.rotation;
            var localOffset = _supportView.InverseTransformVector(handRotation * palm);
            // SupportPointNow is the authored forend point, slid back along the weapon's axis this frame if
            // the arm could not reach it. When the arm reaches, keep the authored local value verbatim:
            // no TransformPoint/InverseTransformPoint round-trip, so the reach-fine path is byte-identical.
            var supportLocal = _supportReachEngaged
                ? _supportView.InverseTransformPoint(SupportPointNow())
                : _supportLocalPosition;
            _supportTarget.localPosition = supportLocal - localOffset;
            _supportTarget.rotation = handRotation;
        }

        /// <summary>Slot-6 IK A/B probe hook; -1 restores the live weight blend.</summary>
        public void SetDebugSupportWeight(float weight)
        {
            _debugSupportWeight = weight;
        }

        private Transform ResolveLeftHand()
        {
            if (_supportConstraint == null) return null;
            return _supportConstraint.data.tip;
        }

        // ── Finger grasp ──────────────────────────────────────────────────────────────────

        private void ApplyGraspPose()
        {
            if (!_poseCached) EnsureGraspCache();

            var anyWeight = _graspWeight > 0f || _supportWeight > 0f;
            if (!anyWeight && !_poseApplied) return;

            var count = _poseBones.Length;
            for (var i = 0; i < count; i++)
            {
                var bone = _poseBones[i];
                if (bone == null) continue;

                var weight = _poseIsLeft[i] ? _supportWeight : _graspWeight;
                if (weight <= 0f) continue;

                var delta = _poseIsLeft[i] ? _poseLeft[i] : _poseRight[i];
                bone.localRotation = _poseBase[i] * Quaternion.Slerp(Quaternion.identity, delta, weight);
            }

            _poseApplied = anyWeight;
        }

        /// <summary>
        ///     Caches each finger's base local rotation and the relative delta from the same UMABonePose assets
        ///     the renderer applies. The UMA avatar maps all 30 Humanoid finger slots, so clips DO write the
        ///     fingers; the delta is always applied to the CACHED base - never to the previous frame's result
        ///     (that would accumulate every frame). A side at weight 0 is left to the Animator.
        /// </summary>
        private void EnsureGraspCache()
        {
            _poseCached = true;
            _poseBones = new Transform[0];
            _poseBase = new Quaternion[0];
            _poseRight = new Quaternion[0];
            _poseLeft = new Quaternion[0];
            _poseIsLeft = new bool[0];

            if (_resolvedRace == null) _resolvedRace = ResolveGripRace();
            var catalog = WeaponGripCatalog.Load();
            if (catalog == null || !catalog.TryGetGraspPoses(_resolvedRace, out var rightPose, out var leftPose)) return;
            if (rightPose == null && leftPose == null) return;

            var transforms = GetComponentsInChildren<Transform>(true);
            _poseIndexByHash.Clear();
            for (var i = 0; i < transforms.Length; i++)
            {
                var hash = Animator.StringToHash(transforms[i].name);
                if (!_poseIndexByHash.ContainsKey(hash)) _poseIndexByHash.Add(hash, i);
            }

            var total = PoseCount(rightPose) + PoseCount(leftPose);
            var bones = new Transform[total];
            var baseRotations = new Quaternion[total];
            var rightDeltas = new Quaternion[total];
            var leftDeltas = new Quaternion[total];
            var isLeft = new bool[total];
            var cursor = 0;

            CollectPose(rightPose, false, transforms, bones, baseRotations, rightDeltas, leftDeltas, isLeft, ref cursor);
            CollectPose(leftPose, true, transforms, bones, baseRotations, rightDeltas, leftDeltas, isLeft, ref cursor);

            _poseBones = bones;
            _poseBase = baseRotations;
            _poseRight = rightDeltas;
            _poseLeft = leftDeltas;
            _poseIsLeft = isLeft;
        }

        private void CollectPose(
            UMABonePose pose,
            bool left,
            Transform[] transforms,
            Transform[] bones,
            Quaternion[] baseRotations,
            Quaternion[] rightDeltas,
            Quaternion[] leftDeltas,
            bool[] isLeft,
            ref int cursor)
        {
            if (pose == null || pose.poses == null) return;

            for (var i = 0; i < pose.poses.Length; i++)
            {
                var entry = pose.poses[i];
                if (entry == null || string.IsNullOrEmpty(entry.bone)) continue;
                if (!_poseIndexByHash.TryGetValue(Animator.StringToHash(entry.bone), out var index)) continue;

                bones[cursor] = transforms[index];
                baseRotations[cursor] = transforms[index].localRotation;
                rightDeltas[cursor] = left ? Quaternion.identity : entry.rotation;
                leftDeltas[cursor] = left ? entry.rotation : Quaternion.identity;
                isLeft[cursor] = left;
                cursor++;
            }
        }

        private static int PoseCount(UMABonePose pose)
        {
            return pose != null && pose.poses != null ? pose.poses.Length : 0;
        }

        // ── Socket retry ─────────────────────────────────────────────────────────────────

        private void TickSocketRetry()
        {
            if (_pendingVisualSlots.Count == 0) return;
            if (Time.unscaledTime < _socketRetryAt) return;

            _socketRetryAt = Time.unscaledTime + socketRetrySeconds;
            _retryBuffer.Clear();
            foreach (var slot in _pendingVisualSlots) _retryBuffer.Add(slot);

            for (var i = 0; i < _retryBuffer.Count; i++)
            {
                if (!TryMapToEquipmentSlot(_retryBuffer[i], out var equipmentSlot)) continue;
                RefreshSlotVisual(equipmentSlot);
            }
        }

        private static bool TryMapToEquipmentSlot(WeaponSlot slot, out EquipmentSlot equipmentSlot)
        {
            switch (slot)
            {
                case WeaponSlot.Hand_R: equipmentSlot = EquipmentSlot.RightHand; return true;
                case WeaponSlot.Hand_L: equipmentSlot = EquipmentSlot.LeftHand; return true;
                case WeaponSlot.Back: equipmentSlot = EquipmentSlot.Back; return true;
                case WeaponSlot.Hip_R: equipmentSlot = EquipmentSlot.Belt; return true;
                case WeaponSlot.Chest: equipmentSlot = EquipmentSlot.Chest; return true;
                case WeaponSlot.Hip_L: equipmentSlot = EquipmentSlot.LeftHip; return true;
                default: equipmentSlot = default; return false;
            }
        }

        private string ResolveGripRace()
        {
            if (_umaAvatar == null) _umaAvatar = GetComponentInChildren<DynamicCharacterAvatar>(true);
            var race = _umaAvatar != null && _umaAvatar.activeRace != null ? _umaAvatar.activeRace.name : null;
            if (!string.IsNullOrEmpty(race)) return race;

            if (RaceFallbackLogged.Add(gameObject.name))
                Debug.Log($"[WeaponSystem] '{gameObject.name}' has no DynamicCharacterAvatar; grip uses HumanMale.", this);
            return GripAttachMath.RaceFallback(race);
        }

        // ── Active slot (promised to the inventory chat) ───────────────────────────────

        /// <summary>Records which equipped slot is in hand, refreshes both views, and follows the in-hand firearm.</summary>
        public void SetActiveSlot(EquipmentSlot slot)
        {
            if (_activeEquipmentSlot == slot) return;

            var previous = _activeEquipmentSlot;
            _activeEquipmentSlot = slot;
            RefreshSlotVisual(previous);
            RefreshSlotVisual(slot);

            var item = ResolveEquippedItem(slot);
            EquipWeapon(item != null ? item.equippedWeaponData : null);
        }
    }
}
