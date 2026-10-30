// Pure decision layer for PlayerAnimationController's firearm animator bindings. Kept Unity-free so
// the offline NUnit suite can link it. The runtime reads Animator.parameters / Animator.GetLayerName
// and hands the names to Resolve; the cache holds the animator + controller IDENTITY, so swapping in
// a new controller after UMA builds (or restoring one in spawn bootstrap) forces a fresh resolve.
using System;
using System.Collections.Generic;

namespace Zombera.Combat.Firearms
{
    /// <summary>Animator parameter types the firearm layer cares about.</summary>
    public enum FirearmAnimatorParameterType
    {
        Other = 0,
        Int = 1,
        Bool = 2,
        Trigger = 3
    }

    /// <summary>One animator parameter exactly as the runtime sees it (name + type).</summary>
    public readonly struct FirearmAnimatorParameter
    {
        public readonly string Name;
        public readonly FirearmAnimatorParameterType Type;

        public FirearmAnimatorParameter(string name, FirearmAnimatorParameterType type)
        {
            Name = name;
            Type = type;
        }
    }

    /// <summary>The parameter/layer names a controller may carry, from the serialized fields.</summary>
    public readonly struct FirearmAnimatorNames
    {
        public readonly string Layer;
        public readonly string HoldStyle;
        public readonly string Aiming;
        public readonly string Fire;
        public readonly string Reload;

        public FirearmAnimatorNames(string layer, string holdStyle, string aiming, string fire, string reload)
        {
            Layer = layer;
            HoldStyle = holdStyle;
            Aiming = aiming;
            Fire = fire;
            Reload = reload;
        }
    }

    /// <summary>The bindings found on one controller. <see cref="NoLayer"/> means no Firearm layer.</summary>
    public struct FirearmAnimatorBindings
    {
        public const int NoLayer = -1;

        public int LayerIndex;
        public bool HasHoldStyle;
        public bool HasAiming;
        public bool HasFire;
        public bool HasReload;

        public bool HasLayer => LayerIndex >= 0;

        /// <summary>Layer plus the two parameters the hold/aim transitions need.</summary>
        public bool IsComplete => HasLayer && HasHoldStyle && HasAiming;

        public static FirearmAnimatorBindings Resolve(IReadOnlyList<FirearmAnimatorParameter> parameters,
            IReadOnlyList<string> layerNames, FirearmAnimatorNames names)
        {
            var bindings = new FirearmAnimatorBindings { LayerIndex = NoLayer };
            ResolveParameters(parameters, names, ref bindings);
            ResolveLayer(layerNames, names.Layer, ref bindings);
            return bindings;
        }

        private static void ResolveParameters(IReadOnlyList<FirearmAnimatorParameter> parameters,
            FirearmAnimatorNames names, ref FirearmAnimatorBindings bindings)
        {
            if (parameters == null) return;

            for (var i = 0; i < parameters.Count; i++)
            {
                var parameter = parameters[i];
                if (Matches(parameter, names.HoldStyle, FirearmAnimatorParameterType.Int)) bindings.HasHoldStyle = true;
                else if (Matches(parameter, names.Aiming, FirearmAnimatorParameterType.Bool)) bindings.HasAiming = true;
                else if (Matches(parameter, names.Fire, FirearmAnimatorParameterType.Trigger)) bindings.HasFire = true;
                else if (Matches(parameter, names.Reload, FirearmAnimatorParameterType.Trigger)) bindings.HasReload = true;
            }
        }

        private static void ResolveLayer(IReadOnlyList<string> layerNames, string layerName,
            ref FirearmAnimatorBindings bindings)
        {
            if (layerNames == null || string.IsNullOrEmpty(layerName)) return;

            for (var i = 0; i < layerNames.Count; i++)
            {
                if (!string.Equals(layerNames[i], layerName, StringComparison.Ordinal)) continue;

                bindings.LayerIndex = i;
                return;
            }
        }

        private static bool Matches(FirearmAnimatorParameter parameter, string name, FirearmAnimatorParameterType type)
        {
            return parameter.Type == type && string.Equals(parameter.Name, name, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Remembers which animator/controller pair the last resolve was made against. A negative
    ///     resolve is retried as soon as either instance changes; it is never latched for the lifetime
    ///     of the component. <c>IsCurrent</c> only does reference comparisons, so it is safe per tick.
    /// </summary>
    public struct FirearmAnimatorBindingCache
    {
        private object _animator;
        private object _controller;
        private bool _resolved;
        private FirearmAnimatorBindings _bindings;

        /// <summary>Empty bindings (LayerIndex NoLayer) until a controller has actually been resolved.</summary>
        public FirearmAnimatorBindings Bindings
        {
            get
            {
                if (_resolved) return _bindings;

                return new FirearmAnimatorBindings { LayerIndex = FirearmAnimatorBindings.NoLayer };
            }
        }

        public bool IsResolved => _resolved;

        public bool IsCurrent(object animator, object controller)
        {
            return _resolved
                   && controller != null
                   && ReferenceEquals(_animator, animator)
                   && ReferenceEquals(_controller, controller);
        }

        public void Store(object animator, object controller, FirearmAnimatorBindings bindings)
        {
            _animator = animator;
            _controller = controller;
            _bindings = bindings;
            _resolved = controller != null;
        }

        public void Clear()
        {
            _animator = null;
            _controller = null;
            _bindings = default;
            _resolved = false;
        }
    }
}
