// Upper-body firearm animation layer driver. Reads the owning WeaponSystem and writes the Firearm layer's
// parameters only when the controller actually has them, so a controller without the layer is a no-op.
// The bindings are resolved against an animator/controller PAIR and re-resolved whenever either instance
// changes: the controller is swapped after UMA builds and again by spawn bootstrap (which also Rebind()s),
// so a one-shot resolve done in the first Update froze every flag false and left the layer stuck in Empty.
using System.Collections.Generic;
using UnityEngine;
using Zombera.Combat;
using Zombera.Combat.Firearms;
using Zombera.Core;
using Zombera.Data;

namespace Zombera.Characters
{
    public sealed partial class PlayerAnimationController
    {
        [Header("Firearm Animator")]
        [Tooltip("Layer name written by tools/offline-weapons/p2/unity/AddFirearmLayer.cs.")]
        [SerializeField]
        private string firearmLayerName = "Firearm";

        [SerializeField] private string firearmHoldStyleParameter = "FirearmHoldStyle";
        [SerializeField] private string firearmAimingParameter = "FirearmAiming";
        [SerializeField] private string firearmFireParameter = "FirearmFire";
        [SerializeField] private string firearmReloadParameter = "FirearmReload";

        [Tooltip("Seconds the aim pose is held after a shot, so recoil does not drop back to the hold pose first.")]
        [SerializeField]
        [Min(0f)]
        private float firearmFireAimHoldSeconds = 0.35f;

        private static readonly int FirearmHoldStyleHash = Animator.StringToHash("FirearmHoldStyle");
        private static readonly int FirearmAimingHash = Animator.StringToHash("FirearmAiming");
        private static readonly int FirearmFireHash = Animator.StringToHash("FirearmFire");
        private static readonly int FirearmReloadHash = Animator.StringToHash("FirearmReload");

        private FirearmAnimatorBindingCache _firearmBindingCache;
        private readonly List<FirearmAnimatorParameter> _firearmParameterBuffer = new();
        private readonly List<string> _firearmLayerNameBuffer = new();
        private bool _firearmMissingLogged;
        private bool _firearmEventsSubscribed;
        private Unit _firearmShooter;
        private float _firearmAimUntil;

        private void DriveFirearmParameters()
        {
            if (_animator == null || !_paramsCached) return;

            ResolveFirearmAnimatorBindings();
            var bindings = _firearmBindingCache.Bindings;
            var firearmEquipped = weaponSystem != null && weaponSystem.HasFirearmEquipped;

            if (bindings.HasLayer) _animator.SetLayerWeight(bindings.LayerIndex, firearmEquipped ? 1f : 0f);

            if (!firearmEquipped)
            {
                WriteFirearmIdleParameters(bindings);
                return;
            }

            _firearmShooter = unit;
            EnsureFirearmEventSubscription();
            LogMissingFirearmBindingsOnce(bindings);
            WriteFirearmEquippedParameters(bindings);
        }

        private void WriteFirearmIdleParameters(FirearmAnimatorBindings bindings)
        {
            if (bindings.HasAiming) _animator.SetBool(FirearmAimingHash, false);
            if (bindings.HasHoldStyle) _animator.SetInteger(FirearmHoldStyleHash, 0);
        }

        private void WriteFirearmEquippedParameters(FirearmAnimatorBindings bindings)
        {
            if (bindings.HasHoldStyle)
                _animator.SetInteger(FirearmHoldStyleHash, ResolveHoldStyle(weaponSystem.EquippedWeapon));

            if (!bindings.HasAiming) return;

            var aiming = weaponSystem.IsAiming || Time.time < _firearmAimUntil;
            _animator.SetBool(FirearmAimingHash, aiming);
        }

        /// <summary>
        ///     Resolves the layer index and the four parameters for the CURRENT animator + controller.
        ///     Reference comparison is the per-tick test; Animator.parameters and GetLayerName are only
        ///     touched when that pair changes. A controller that does not exist yet is never latched, so
        ///     a resolve done before UMA assigns it cannot leave every flag false forever.
        /// </summary>
        private void ResolveFirearmAnimatorBindings()
        {
            if (_animator == null) return;

            var controller = _animator.runtimeAnimatorController;
            // No controller, or parameters not live yet: keep the previous bindings and try next tick.
            if (controller == null || _animator.parameterCount == 0) return;
            if (_firearmBindingCache.IsCurrent(_animator, controller)) return;

            FillFirearmBindingBuffers();
            var bindings = FirearmAnimatorBindings.Resolve(
                _firearmParameterBuffer, _firearmLayerNameBuffer, FirearmNames());
            _firearmBindingCache.Store(_animator, controller, bindings);
            if (bindings.IsComplete) _firearmMissingLogged = false;
        }

        private void FillFirearmBindingBuffers()
        {
            _firearmParameterBuffer.Clear();
            var parameters = _animator.parameters;
            for (var i = 0; i < parameters.Length; i++)
            {
                var parameter = parameters[i];
                _firearmParameterBuffer.Add(new FirearmAnimatorParameter(parameter.name,
                    ToFirearmParameterType(parameter.type)));
            }

            _firearmLayerNameBuffer.Clear();
            for (var i = 0; i < _animator.layerCount; i++)
                _firearmLayerNameBuffer.Add(_animator.GetLayerName(i));
        }

        private FirearmAnimatorNames FirearmNames()
        {
            return new FirearmAnimatorNames(firearmLayerName, firearmHoldStyleParameter,
                firearmAimingParameter, firearmFireParameter, firearmReloadParameter);
        }

        private void LogMissingFirearmBindingsOnce(FirearmAnimatorBindings bindings)
        {
            if (_firearmMissingLogged || bindings.IsComplete) return;

            _firearmMissingLogged = true;
            var controller = _animator.runtimeAnimatorController;
            Debug.LogWarning("[PlayerAnimationController] firearm equipped but the animator bindings are " +
                             "missing: layer='" + firearmLayerName + "' index=" + bindings.LayerIndex +
                             " holdStyle=" + bindings.HasHoldStyle + " aiming=" + bindings.HasAiming +
                             " controller='" + (controller != null ? controller.name : "<none>") +
                             "' layers=" + _animator.layerCount + " parameters=" + _animator.parameterCount +
                             ". The arms keep the base-layer pose until the animator/controller changes.");
        }

        private static FirearmAnimatorParameterType ToFirearmParameterType(AnimatorControllerParameterType type)
        {
            if (type == AnimatorControllerParameterType.Int) return FirearmAnimatorParameterType.Int;
            if (type == AnimatorControllerParameterType.Bool) return FirearmAnimatorParameterType.Bool;
            if (type == AnimatorControllerParameterType.Trigger) return FirearmAnimatorParameterType.Trigger;
            return FirearmAnimatorParameterType.Other;
        }

        private static int ResolveHoldStyle(WeaponData data)
        {
            if (data == null || !data.IsFirearm) return 0;

            return data.firearmClass switch
            {
                FirearmClass.Pistol => 1,
                FirearmClass.SMG => 1,
                FirearmClass.Rifle => 2,
                FirearmClass.Shotgun => 2,
                _ => 1
            };
        }

        private void EnsureFirearmEventSubscription()
        {
            if (_firearmEventsSubscribed || !CoreEventBus.HasInstance) return;

            CoreEventBus.Instance.Subscribe<WeaponFiredEvent>(OnFirearmFired);
            CoreEventBus.Instance.Subscribe<WeaponReloadEvent>(OnFirearmReload);
            _firearmEventsSubscribed = true;
        }

        private void OnFirearmFired(WeaponFiredEvent evt)
        {
            if (_firearmShooter == null || !ReferenceEquals(evt.Shooter, _firearmShooter)) return;

            _firearmAimUntil = Time.time + Mathf.Max(0f, firearmFireAimHoldSeconds);
            if (CanWriteAnimatorParameters() && _firearmBindingCache.Bindings.HasFire)
                _animator.SetTrigger(FirearmFireHash);
        }

        private void OnFirearmReload(WeaponReloadEvent evt)
        {
            if (_firearmShooter == null || !ReferenceEquals(evt.Shooter, _firearmShooter)) return;
            if (evt.Phase != WeaponReloadPhase.Started) return;

            if (CanWriteAnimatorParameters() && _firearmBindingCache.Bindings.HasReload)
                _animator.SetTrigger(FirearmReloadHash);
        }
    }
}
