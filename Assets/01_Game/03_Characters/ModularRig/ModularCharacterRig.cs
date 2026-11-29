using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Core owned modular character controller replacing UMA's DynamicCharacterAvatar.
    ///     Owns skeleton bone lookup, body-part renderers, gore stumps, and shared shader property pushes.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed partial class ModularCharacterRig : MonoBehaviour
    {
        internal static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        internal static readonly int BodyHideMaskId = Shader.PropertyToID("_BodyHideMask");
        internal static readonly int SeveredZoneMaskId = Shader.PropertyToID("_SeveredZoneMask");
        internal static readonly int BloodAmountId = Shader.PropertyToID("_BloodAmount");
        internal static readonly int InfectedProgressId = Shader.PropertyToID("_InfectedProgress");
        internal static readonly int WetnessId = Shader.PropertyToID("_Wetness");

        [Header("Identity & Skeleton")]
        [SerializeField] private ModularGender _gender = ModularGender.Male;
        [SerializeField] private Animator _animator;
        [SerializeField] private Transform _skeletonRoot;
        [SerializeField] private Transform _garmentContainer;

        [Header("Split Body Parts (6 SkinnedMeshRenderers)")]
        [SerializeField] private SkinnedMeshRenderer _bodyTorso;
        [SerializeField] private SkinnedMeshRenderer _bodyHead;
        [SerializeField] private SkinnedMeshRenderer _bodyLeftArm;
        [SerializeField] private SkinnedMeshRenderer _bodyRightArm;
        [SerializeField] private SkinnedMeshRenderer _bodyLeftLeg;
        [SerializeField] private SkinnedMeshRenderer _bodyRightLeg;

        [Header("Gore Stump Caps (5 SkinnedMeshRenderers, disabled while intact)")]
        [SerializeField] private SkinnedMeshRenderer _stumpHead;
        [SerializeField] private SkinnedMeshRenderer _stumpLeftArm;
        [SerializeField] private SkinnedMeshRenderer _stumpRightArm;
        [SerializeField] private SkinnedMeshRenderer _stumpLeftLeg;
        [SerializeField] private SkinnedMeshRenderer _stumpRightLeg;

        [Header("Severed Limb Physics Prefabs")]
        [SerializeField] private GameObject _severedHeadPrefab;
        [SerializeField] private GameObject _severedLeftArmPrefab;
        [SerializeField] private GameObject _severedRightArmPrefab;
        [SerializeField] private GameObject _severedLeftLegPrefab;
        [SerializeField] private GameObject _severedRightLegPrefab;

        [Header("Optional VFX")]
        [SerializeField] private GameObject _severBloodBurstPrefab;

        private readonly Dictionary<string, Transform> _boneMap =
            new Dictionary<string, Transform>(160, StringComparer.Ordinal);
        private readonly List<SkinnedMeshRenderer> _allBodyParts = new(6);
        private readonly List<SkinnedMeshRenderer> _allStumps = new(5);

        private MaterialPropertyBlock _bodyPropBlock;
        private MaterialPropertyBlock _eyePropBlock;
        private MaterialPropertyBlock _mouthPropBlock;
        private MaterialPropertyBlock _garmentPropBlock;
        private bool _initialized;

        public ModularGender Gender => _gender;
        public Animator Animator => _animator;
        public Transform SkeletonRoot => _skeletonRoot;
        public IReadOnlyDictionary<string, Transform> BoneMap
        {
            get
            {
                EnsureInitialized();
                return _boneMap;
            }
        }

        public void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;

            _bodyPropBlock ??= new MaterialPropertyBlock();
            _eyePropBlock ??= new MaterialPropertyBlock();
            _mouthPropBlock ??= new MaterialPropertyBlock();
            _garmentPropBlock ??= new MaterialPropertyBlock();

            if (_animator == null) _animator = GetComponent<Animator>();
            if (_skeletonRoot == null) _skeletonRoot = FindFallbackSkeletonRoot();
            if (_garmentContainer == null) _garmentContainer = CreateGarmentContainer();

            ModularBoneBinder.BuildBoneMap(_skeletonRoot, _boneMap);
            CacheBodyAndStumpLists();
            SetAllStumpsVisible(false);
            PushBodyShaderProperties();
        }

        public bool TryGetBone(string boneName, out Transform bone)
        {
            EnsureInitialized();
            bone = null;
            return !string.IsNullOrEmpty(boneName) && _boneMap.TryGetValue(boneName, out bone) && bone != null;
        }

        public void ConfigureRigReferences(
            ModularGender gender,
            Animator animator,
            Transform skeletonRoot,
            SkinnedMeshRenderer torso,
            SkinnedMeshRenderer head,
            SkinnedMeshRenderer leftArm,
            SkinnedMeshRenderer rightArm,
            SkinnedMeshRenderer leftLeg,
            SkinnedMeshRenderer rightLeg,
            SkinnedMeshRenderer stumpHead,
            SkinnedMeshRenderer stumpLeftArm,
            SkinnedMeshRenderer stumpRightArm,
            SkinnedMeshRenderer stumpLeftLeg,
            SkinnedMeshRenderer stumpRightLeg)
        {
            _gender = gender;
            _animator = animator;
            _skeletonRoot = skeletonRoot;
            _bodyTorso = torso;
            _bodyHead = head;
            _bodyLeftArm = leftArm;
            _bodyRightArm = rightArm;
            _bodyLeftLeg = leftLeg;
            _bodyRightLeg = rightLeg;
            _stumpHead = stumpHead;
            _stumpLeftArm = stumpLeftArm;
            _stumpRightArm = stumpRightArm;
            _stumpLeftLeg = stumpLeftLeg;
            _stumpRightLeg = stumpRightLeg;
            _initialized = false;
        }

        public void ConfigureSeveredPrefabs(
            GameObject head,
            GameObject leftArm,
            GameObject rightArm,
            GameObject leftLeg,
            GameObject rightLeg)
        {
            _severedHeadPrefab = head;
            _severedLeftArmPrefab = leftArm;
            _severedRightArmPrefab = rightArm;
            _severedLeftLegPrefab = leftLeg;
            _severedRightLegPrefab = rightLeg;
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        private void CacheBodyAndStumpLists()
        {
            _allBodyParts.Clear();
            AddIfValid(_allBodyParts, _bodyTorso);
            AddIfValid(_allBodyParts, _bodyHead);
            AddIfValid(_allBodyParts, _bodyLeftArm);
            AddIfValid(_allBodyParts, _bodyRightArm);
            AddIfValid(_allBodyParts, _bodyLeftLeg);
            AddIfValid(_allBodyParts, _bodyRightLeg);

            _allStumps.Clear();
            AddIfValid(_allStumps, _stumpHead);
            AddIfValid(_allStumps, _stumpLeftArm);
            AddIfValid(_allStumps, _stumpRightArm);
            AddIfValid(_allStumps, _stumpLeftLeg);
            AddIfValid(_allStumps, _stumpRightLeg);
        }

        private void SetAllStumpsVisible(bool visible)
        {
            for (var i = 0; i < _allStumps.Count; i++)
                _allStumps[i].enabled = visible;
        }

        private Transform FindFallbackSkeletonRoot()
        {
            var found = transform.Find("Hips");
            if (found != null) return found;
            return _bodyTorso != null && _bodyTorso.rootBone != null ? _bodyTorso.rootBone : transform;
        }

        private Transform CreateGarmentContainer()
        {
            var existing = transform.Find("Garments");
            if (existing != null) return existing;

            var go = new GameObject("Garments");
            go.transform.SetParent(transform, false);
            return go.transform;
        }

        private static void AddIfValid(List<SkinnedMeshRenderer> list, SkinnedMeshRenderer smr)
        {
            if (smr != null) list.Add(smr);
        }
    }
}

