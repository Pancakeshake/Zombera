using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Crowd
{
    /// <summary>
    ///     Drives one baked civilian body's locomotion parameters by cached hash. The crowd system
    ///     pushes values every tick; this component deliberately has no Update of its own.
    /// </summary>
    /// <remarks>
    ///     The primary path is the civilian controller built by <c>CivilianLocomotionBuilder</c>:
    ///     <c>Gait</c> (int 0/1/2) and <c>AnimSpeed</c> (float cadence). When the catalog has no
    ///     controller yet, the old <c>Player_Default.controller</c> path is kept unchanged:
    ///     <c>Speed</c> (idle/locomotion gate) and <c>VelocityX</c> / <c>VelocityZ</c> (the 2D
    ///     freeform-directional axes). A civilian always faces its travel direction, so only
    ///     VelocityZ is ever non-zero.
    ///     <para>
    ///     THE CONTROLLER LOOKUP IS SHARED. <c>Animator.parameters</c> returns a freshly allocated
    ///     managed array on every call, so probing it per civilian made each first spawn allocate an
    ///     array plus its parameter objects. Every body built from the same prefab shares one
    ///     controller, so the flags are cached per controller and the array is read once.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class CivilianVisual : MonoBehaviour
    {
        private static readonly int SpeedHash = Animator.StringToHash("Speed");
        private static readonly int VelocityXHash = Animator.StringToHash("VelocityX");
        private static readonly int VelocityZHash = Animator.StringToHash("VelocityZ");
        private static readonly int GaitHash = Animator.StringToHash("Gait");
        private static readonly int AnimSpeedHash = Animator.StringToHash("AnimSpeed");
        private static readonly Dictionary<RuntimeAnimatorController, ParameterFlags> ParameterCache = new();

        private Animator _animator;
        private bool _bound;
        private bool _hasSpeed;
        private bool _hasVelocityX;
        private bool _hasVelocityZ;
        private bool _hasGait;
        private bool _hasAnimSpeed;

        private void Awake()
        {
            Bind();
        }

        /// <summary>
        ///     Switches a pooled instance to the civilian controller once per instance. A null controller
        ///     (builder not run yet) leaves the prefab's existing controller untouched.
        /// </summary>
        public void SetCivilianLocomotionController(RuntimeAnimatorController controller)
        {
            if (controller == null) return;
            if (!_bound) Bind();
            if (_animator == null) return;
            if (_animator.runtimeAnimatorController == controller) return;

            _animator.runtimeAnimatorController = controller;
            CacheParameterFlags(controller);
        }

        /// <summary>Applies the simulation's speed and gait to the bound animator.</summary>
        /// <param name="speedMetersPerSecond">Actual ground speed, 0 while idle.</param>
        /// <param name="gait">Idle / Walk / Run for this tick.</param>
        /// <param name="walkClipSpeedMetersPerSecond">Measured natural speed of the walk clip.</param>
        /// <param name="runClipSpeedMetersPerSecond">Measured natural speed of the run clip.</param>
        public void Apply(float speedMetersPerSecond, CivilianGait gait, float walkClipSpeedMetersPerSecond,
            float runClipSpeedMetersPerSecond)
        {
            if (!_bound) Bind();
            if (_animator == null) return;

            if (_hasGait && _hasAnimSpeed)
            {
                _animator.SetInteger(GaitHash, (int)gait);
                _animator.SetFloat(AnimSpeedHash, CivilianLocomotion.AnimSpeed(gait, speedMetersPerSecond,
                    walkClipSpeedMetersPerSecond, runClipSpeedMetersPerSecond));
                return;
            }

            // Fallback until the locomotion builder has filled the catalog: the old Player_Default path.
            var moving = gait != CivilianGait.Idle;
            if (_hasSpeed) _animator.SetFloat(SpeedHash, moving ? 1f : 0f);
            if (_hasVelocityX) _animator.SetFloat(VelocityXHash, 0f);
            if (_hasVelocityZ) _animator.SetFloat(VelocityZHash, moving ? 1f : 0f);
        }

        private void Bind()
        {
            _bound = true;
            _animator = GetComponent<Animator>();
            if (_animator == null) return;

            CacheParameterFlags(_animator.runtimeAnimatorController);
        }

        private void CacheParameterFlags(RuntimeAnimatorController controller)
        {
            if (controller != null && ParameterCache.TryGetValue(controller, out var cached))
            {
                ApplyFlags(cached);
                return;
            }

            _hasSpeed = false;
            _hasVelocityX = false;
            _hasVelocityZ = false;
            _hasGait = false;
            _hasAnimSpeed = false;

            var parameters = _animator.parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                if (parameter.type == AnimatorControllerParameterType.Float)
                {
                    if (parameter.nameHash == SpeedHash) _hasSpeed = true;
                    else if (parameter.nameHash == VelocityXHash) _hasVelocityX = true;
                    else if (parameter.nameHash == VelocityZHash) _hasVelocityZ = true;
                    else if (parameter.nameHash == AnimSpeedHash) _hasAnimSpeed = true;
                }
                else if (parameter.type == AnimatorControllerParameterType.Int && parameter.nameHash == GaitHash)
                {
                    _hasGait = true;
                }
            }

            if (controller == null) return;

            ParameterCache[controller] = new ParameterFlags(_hasSpeed, _hasVelocityX, _hasVelocityZ,
                _hasGait, _hasAnimSpeed);
        }

        private void ApplyFlags(in ParameterFlags flags)
        {
            _hasSpeed = flags.HasSpeed;
            _hasVelocityX = flags.HasVelocityX;
            _hasVelocityZ = flags.HasVelocityZ;
            _hasGait = flags.HasGait;
            _hasAnimSpeed = flags.HasAnimSpeed;
        }

        private readonly struct ParameterFlags
        {
            public ParameterFlags(bool hasSpeed, bool hasVelocityX, bool hasVelocityZ, bool hasGait,
                bool hasAnimSpeed)
            {
                HasSpeed = hasSpeed;
                HasVelocityX = hasVelocityX;
                HasVelocityZ = hasVelocityZ;
                HasGait = hasGait;
                HasAnimSpeed = hasAnimSpeed;
            }

            public bool HasSpeed { get; }
            public bool HasVelocityX { get; }
            public bool HasVelocityZ { get; }
            public bool HasGait { get; }
            public bool HasAnimSpeed { get; }
        }
    }
}
