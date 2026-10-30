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
        ///     Applies the solved grip to the freshly parented hand view. Non-catalog items (melee, bow without
        ///     an entry, holsters) keep the serialized offsets the caller already applied.
        /// </summary>
        private void ApplyGripIfAvailable(GameObject view, ItemDefinition item, WeaponSlot slot)
        {
            if (view == null || item == null || slot != WeaponSlot.Hand_R) return;

            _pendingVisualSlots.Remove(slot);
            if (_resolvedRace == null) _resolvedRace = ResolveGripRace();

            var catalog = WeaponGripCatalog.Load();
            if (catalog == null)
            {
                if (!_gripCatalogMissing)
                {
                    _gripCatalogMissing = true;
                    Debug.LogWarning("[WeaponSystem] WeaponGripCatalog resource missing; keeping serialized offsets.", this);
                }

                return;
            }

            if (!catalog.TryGet(item.name, _resolvedRace, out var entry)) return;

            var transformToPlace = view.transform;
            // The catalog pose was accepted on this same UMA hand (GripSheetRender parents the prefab to
            // RightHand and writes the entry verbatim), so it is already hand-local. p2l divided it by the
            // hand's lossyScale (1 / 0.5306 = 1.885x) and detached every long gun - do not reintroduce that.
            transformToPlace.localScale = Vector3.one;
            transformToPlace.localPosition =
                ToVector3(GripAttachMath.RuntimeHandLocalPosition(ToFloat3(entry.handLocalPosition)));
            transformToPlace.localRotation = entry.handLocalRotation;

            _hasSupportGrip = entry.hasSupport;
            _supportLocalPosition = entry.supportLocalPosition;
            if (entry.hasSupport) EnsureSupportRig(view, entry);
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
            _supportWeight = GripAttachMath.BlendWeight(_supportWeight, supportTarget, Time.deltaTime, supportBlendSeconds);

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
            _supportTarget.localPosition = _supportLocalPosition - localOffset;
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
                var delta = _poseIsLeft[i] ? _poseLeft[i] : _poseRight[i];
                bone.localRotation = weight > 0f
                    ? _poseBase[i] * Quaternion.Slerp(Quaternion.identity, delta, weight)
                    : _poseBase[i];
            }

            _poseApplied = anyWeight;
        }

        /// <summary>
        ///     Caches each finger's bind local rotation and the relative delta from the same UMABonePose assets
        ///     the renderer applies. The animator never writes UMA finger bones, so the delta is always applied to
        ///     the CACHED base - never to the previous frame's result (that would accumulate every frame).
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
