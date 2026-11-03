using System.Collections.Generic;
using UnityEngine;
using Zombera.Combat;
using Zombera.Data;

namespace Zombera.Characters.Animation.HandPose
{
    /// <summary>
    ///     Drives the two finger-only override layers from cached gameplay state. The clips contain both hands;
    ///     each layer's mask selects one side. Update never allocates: hashes and state sets are built once.
    /// </summary>
    public sealed partial class HandPoseDriver : MonoBehaviour
    {
        private const int OverrideCapacity = 8;

        private static readonly int[] PoseHashes =
        {
            0,
            Animator.StringToHash("Relaxed"),
            Animator.StringToHash("Fist"),
            Animator.StringToHash("Grip"),
            Animator.StringToHash("TriggerGrip"),
            Animator.StringToHash("SupportGrip"),
            Animator.StringToHash("Reins"),
            Animator.StringToHash("Open"),
            Animator.StringToHash("Point")
        };

        [Header("Layer Blending")]
        [SerializeField] [Min(0.01f)] private float _blendSeconds = 0.08f;
        [SerializeField] [Min(0.01f)] private float _weightSpeed = 10f;
        [SerializeField] [Range(0f, 1f)] private float _heavyCarryThreshold = 0.65f;

        [Header("Base States That Animate Fingers")]
        [SerializeField] private string[] _leftYieldStates = DefaultLeftYieldStates;
        [SerializeField] private string[] _rightYieldStates = DefaultYieldStates;

        [Header("Base States That Keep A Fist")]
        [SerializeField] private string[] _fistStates = DefaultFistStates;

        private readonly HashSet<int> _leftYieldHashes = new();
        private readonly HashSet<int> _rightYieldHashes = new();
        private readonly HashSet<int> _fistHashes = new();
        private readonly OverrideEntry[] _overrides = new OverrideEntry[OverrideCapacity];

        private Animator _animator;
        private RuntimeAnimatorController _controller;
        private WeaponSystem _weapon;
        private Unit _unit;
        private UnitInventory _inventory;
        private int _leftLayer = -1;
        private int _rightLayer = -1;
        private int _layerCount = -1;
        private int _overrideCount;
        private HandPoseId _leftState;
        private HandPoseId _rightState;
        private float _leftWeight;
        private float _rightWeight;
        private HandPoseResult _current;

        public HandPoseId CurrentLeft => _current.Left;
        public HandPoseId CurrentRight => _current.Right;
        public float CurrentLeftWeight => _current.LeftWeight;
        public float CurrentRightWeight => _current.RightWeight;

        private void Awake()
        {
            TryAcquireAnimator();
            _unit = GetComponentInParent<Unit>();
            _weapon = GetComponentInParent<WeaponSystem>();
            if (_weapon == null && _unit != null)
            {
                _weapon = _unit.GetComponentInChildren<WeaponSystem>(true);
            }

            _inventory = _unit != null ? _unit.Inventory : GetComponentInParent<UnitInventory>();
            if (_inventory == null)
            {
                _inventory = GetComponentInParent<UnitInventory>();
            }

            BuildYieldHashes(_leftYieldStates, _leftYieldHashes);
            BuildYieldHashes(_rightYieldStates, _rightYieldHashes);
            BuildYieldHashes(_fistStates, _fistHashes);
            ResolveLayers(_animator != null ? _animator.runtimeAnimatorController : null);
        }

        private void Update()
        {
            var animatorAlive = _animator != null;
            var controllerChanged = animatorAlive &&
                                    !ReferenceEquals(_animator.runtimeAnimatorController, _controller);
            var layersResolved = _leftLayer >= 0 && _rightLayer >= 0;
            if (HandPoseRebindPolicy.ShouldResolve(
                    animatorAlive,
                    controllerChanged,
                    layersResolved,
                    animatorAlive ? _animator.layerCount : 0,
                    _layerCount))
            {
                if (!animatorAlive && !TryAcquireAnimator())
                {
                    return;
                }

                ResolveLayers(_animator.runtimeAnimatorController);
            }

            if (_animator == null || _leftLayer < 0 || _rightLayer < 0)
            {
                return;
            }

            var input = BuildInput();
            var result = HandPoseRules.Resolve(in input);
            _current = result;
            ApplyHand(_leftLayer, result.Left, result.LeftWeight, ref _leftState, ref _leftWeight);
            ApplyHand(_rightLayer, result.Right, result.RightWeight, ref _rightState, ref _rightWeight);
        }

        /// <summary>Pushes an override that wins until pop or until a newer owner pushes.</summary>
        public void PushOverride(object owner, HandPoseId left, HandPoseId right, float weight = 1f)
        {
            if (owner == null)
            {
                return;
            }

            if (_overrideCount == OverrideCapacity)
            {
                for (var i = 1; i < OverrideCapacity; i++)
                {
                    _overrides[i - 1] = _overrides[i];
                }

                _overrideCount--;
            }

            _overrides[_overrideCount] = new OverrideEntry(owner, left, right, weight);
            _overrideCount++;
        }

        /// <summary>Removes the newest override owned by <paramref name="owner" />.</summary>
        public void PopOverride(object owner)
        {
            if (owner == null)
            {
                return;
            }

            for (var i = _overrideCount - 1; i >= 0; i--)
            {
                if (!ReferenceEquals(_overrides[i].Owner, owner))
                {
                    continue;
                }

                for (var j = i; j < _overrideCount - 1; j++)
                {
                    _overrides[j] = _overrides[j + 1];
                }

                _overrideCount--;
                _overrides[_overrideCount] = default;
                return;
            }
        }

        private bool TryAcquireAnimator()
        {
            // UMA's DynamicCharacterAvatar.SetAnimatorController destroys and re-adds the Animator when
            // RecreateAnimatorOnRaceChange is set (the Player prefab sets it). The driver survives on the
            // same GameObject, but its cached Animator is destroyed, so look it up again on demand.
            var animator = GetComponent<Animator>();
            if (animator == null)
            {
                animator = GetComponentInParent<Animator>();
            }

            _animator = animator;
            _controller = null;
            _leftLayer = -1;
            _rightLayer = -1;
            _layerCount = -1;
            return animator != null;
        }

        private void ResolveLayers(RuntimeAnimatorController controller)
        {
            _controller = controller;
            _layerCount = _animator != null ? _animator.layerCount : 0;
            _leftLayer = FindLayer("HandPose L");
            _rightLayer = FindLayer("HandPose R");
            _leftState = HandPoseId.None;
            _rightState = HandPoseId.None;
            _leftWeight = _leftLayer >= 0 ? _animator.GetLayerWeight(_leftLayer) : 0f;
            _rightWeight = _rightLayer >= 0 ? _animator.GetLayerWeight(_rightLayer) : 0f;
        }

        private int FindLayer(string layerName)
        {
            if (_animator == null)
            {
                return -1;
            }

            for (var i = 0; i < _animator.layerCount; i++)
            {
                if (_animator.GetLayerName(i) == layerName)
                {
                    return i;
                }
            }

            return -1;
        }

        private void ApplyHand(
            int layer,
            HandPoseId targetPose,
            float targetWeight,
            ref HandPoseId state,
            ref float weight)
        {
            if (targetPose != HandPoseId.None &&
                ((int)targetPose < 1 || (int)targetPose >= PoseHashes.Length))
            {
                targetPose = HandPoseId.Relaxed;
            }

            if (targetPose != HandPoseId.None && state != targetPose)
            {
                _animator.CrossFadeInFixedTime(PoseHashes[(int)targetPose], _blendSeconds, layer);
                state = targetPose;
            }
            else if (targetPose == HandPoseId.None)
            {
                state = HandPoseId.None;
            }
            else if (!_animator.IsInTransition(layer) &&
                     _animator.GetCurrentAnimatorStateInfo(layer).shortNameHash != PoseHashes[(int)targetPose])
            {
                _animator.CrossFadeInFixedTime(PoseHashes[(int)targetPose], _blendSeconds, layer);
            }

            var next = Mathf.MoveTowards(weight, Mathf.Clamp01(targetWeight), _weightSpeed * Time.deltaTime);
            if (!Mathf.Approximately(next, weight))
            {
                weight = next;
            }

            if (Mathf.Abs(_animator.GetLayerWeight(layer) - weight) > 0.001f)
            {
                _animator.SetLayerWeight(layer, weight);
            }
        }

        private readonly struct OverrideEntry
        {
            public readonly object Owner;
            public readonly HandPoseId Left;
            public readonly HandPoseId Right;
            public readonly float Weight;

            public OverrideEntry(object owner, HandPoseId left, HandPoseId right, float weight)
            {
                Owner = owner;
                Left = left;
                Right = right;
                Weight = weight;
            }
        }
    }
}
