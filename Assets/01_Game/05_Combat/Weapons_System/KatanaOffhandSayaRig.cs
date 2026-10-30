#region

using UnityEngine;
using UnityEngine.Animations.Rigging;
using Zombera.Combat.Firearms;
using Zombera.Inventory;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Builds a runtime Animation Rigging rig on a spawned character and solvess the OFF hand onto the weapon's
    ///     scabbard.
    /// </summary>
    /// <remarks>
    ///     WHY ONLY THE OFF HAND. Ik-ing the right hand onto the sword's hilt looks like the obvious move and is
    ///     circular: the weapon is parented to the right hand, so moving the hand moves the sword, which moves the
    ///     target the hand is solving toward. The two chase each other and the result jitters or drifts. The LEFT
    ///     hand has no such loop - the scabbard hangs from a leg bone and is not driven by any IK - so it is the
    ///     one that can be constrained cleanly, and it is also the one that sells the draw: a katana is drawn by
    ///     anchoring the saya while the right hand pulls.
    ///
    ///     WHY THE RIG IS BUILT AT RUNTIME. <c>RigBuilder</c> bakes a rig graph against a specific skeleton, and
    ///     UMA builds its skeleton after the unit is instantiated. A rig authored on a prefab would be baked
    ///     against bones that do not exist yet.
    ///
    ///     THE CONSTRAINT WEIGHT IS THE CONTROL. At zero the arms are pure FK and nothing about the character
    ///     changes; at one the left hand is held on the scabbard. Driving that between 0 and 1 across the draw is
    ///     what makes the hand take hold of the saya and let go again, rather than snapping on and off.
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class KatanaOffhandSayaRig : MonoBehaviour
    {
        [Header("Blend")]
        [SerializeField]
        [Min(0f)]
        [Tooltip("Seconds for the off hand to take hold of, or release, the scabbard.")]
        private float gripBlendSeconds = 0.2f;

        [SerializeField] private bool logRigSetup = true;

        private Animator _animator;
        private EquipmentSystem _equipment;
        private WeaponSystem _weaponSystem;
        private Rig _rig;
        private TwoBoneIKConstraint _leftArmConstraint;
        private Transform _leftHandTarget;
        private GameObject _rigRoot;

        private float _targetWeight;
        private float _currentWeight;
        private bool _built;
        private bool _buildFailed;

        /// <summary>True when the rig was built and is driving the off hand.</summary>
        public bool IsRigActive => _built && _leftArmConstraint != null;

        private void Awake()
        {
            _animator = GetComponentInChildren<Animator>();
            _equipment = GetComponent<EquipmentSystem>();
            _weaponSystem = GetComponent<WeaponSystem>();
        }

        private void Update()
        {
            // The skeleton does not exist on the first frame of a UMA character, so building is retried until it
            // does rather than attempted once and abandoned.
            if (!_built && !_buildFailed) TryBuildRig();

            if (!IsRigActive) return;

            UpdateTargetWeight();

            _currentWeight = Mathf.MoveTowards(
                _currentWeight, _targetWeight,
                Time.deltaTime / Mathf.Max(0.0001f, gripBlendSeconds));

            _leftArmConstraint.weight = _currentWeight;

            if (_currentWeight > 0.0001f) UpdateTargetPose();
        }

        /// <summary>
        ///     The off hand holds the scabbard while the sword is STOWED, and releases it once drawn so the hand is
        ///     free for the attack animation.
        /// </summary>
        private void UpdateTargetWeight()
        {
            var holding = _weaponSystem != null && _weaponSystem.IsSheathed;
            _targetWeight = holding ? 1f : 0f;
        }

        /// <summary>
        ///     Places the IK target at the scabbard's MOUTH - the end the hilt comes out of, which is where a hand
        ///     grips it.
        /// </summary>
        private void UpdateTargetPose()
        {
            if (_leftHandTarget == null) return;

            var saya = ResolveSayaTransform();
            if (saya == null) return;

            _leftHandTarget.position = saya.position;
            _leftHandTarget.rotation = saya.rotation;
        }

        /// <summary>Finds the scabbard piece on the equipped melee weapon, if it has one.</summary>
        private Transform ResolveSayaTransform()
        {
            if (_equipment == null) return null;

            var item = _equipment.GetEquippedItem(EquipmentSlot.RightHand);
            if (item?.additionalVisualPieces == null) return null;

            for (var i = 0; i < item.additionalVisualPieces.Length; i++)
            {
                var piece = item.additionalVisualPieces[i];
                if (piece?.prefab == null) continue;
                if (piece.slot != WeaponSlot.Hip_L) continue;

                return FindEquippedPiece(piece.prefab.name);
            }

            return null;
        }

        private Transform FindEquippedPiece(string prefabName)
        {
            var wanted = prefabName + "_Equipped";
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t != null && t.name == wanted) return t;

            return null;
        }

        private void TryBuildRig()
        {
            if (_animator == null || !_animator.isHuman || _animator.avatar == null) return;

            var upperArm = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            var lowerArm = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            var hand = _animator.GetBoneTransform(HumanBodyBones.LeftHand);
            var shoulder = _animator.GetBoneTransform(HumanBodyBones.LeftShoulder);

            // A strict three-bone chain is what TwoBoneIKConstraint requires; anything else leaves it inert.
            if (upperArm == null || lowerArm == null || hand == null) return;
            if (lowerArm.parent != upperArm || hand.parent != lowerArm) return;

            _rigRoot = new GameObject("KatanaOffhandRig");
            _rigRoot.transform.SetParent(transform, false);

            var rigGo = new GameObject("OffhandRig");
            rigGo.transform.SetParent(_rigRoot.transform, false);
            _rig = rigGo.AddComponent<Rig>();

            // Targets live under the rig so they are part of the rig graph rather than riding the animated
            // skeleton - a target parented to a bone would move with the arm it is supposed to be guiding.
            _leftHandTarget = new GameObject("LeftHandSayaTarget").transform;
            _leftHandTarget.SetParent(rigGo.transform, false);

            var hint = new GameObject("LeftElbowHint").transform;
            hint.SetParent(rigGo.transform, false);
            hint.position = shoulder != null
                ? shoulder.position + Vector3.down * 0.35f + Vector3.left * 0.25f
                : lowerArm.position + Vector3.down * 0.35f;

            _leftArmConstraint = upperArm.gameObject.AddComponent<TwoBoneIKConstraint>();
            var data = _leftArmConstraint.data;
            data.root = upperArm;
            data.mid = lowerArm;
            data.tip = hand;
            data.target = _leftHandTarget;
            data.hint = hint;
            data.targetPositionWeight = 1f;
            data.targetRotationWeight = 0f;   // position only: the animation should still own the wrist angle
            data.hintWeight = 1f;
            data.maintainTargetRotationOffset = false;
            _leftArmConstraint.data = data;

            // Starts at rest so nothing about the character changes until the scabbard is actually held.
            _leftArmConstraint.weight = 0f;

            // RigBuilder is the component that BAKES AND EVALUATES the rig. Without it every constraint is inert -
            // which is exactly the state this project was in: a TwoBoneIKConstraint configured correctly and doing
            // nothing, because no RigBuilder existed anywhere in the scene.
            var builder = gameObject.GetComponent<RigBuilder>();
            if (builder == null) builder = gameObject.AddComponent<RigBuilder>();

            // Never assign the whole list: the support-hand rig may have registered its layer first.
            LayerMergeRule.AppendIfMissing(builder.layers, new RigLayer(_rig), layer => layer != null ? layer.rig : null);
            builder.Build();

            _built = true;

            if (logRigSetup)
                Debug.Log($"[KatanaOffhandSayaRig] rig built on '{name}': left arm chain " +
                          $"{upperArm.name} -> {lowerArm.name} -> {hand.name}, RigBuilder active.", this);
        }
    }
}
