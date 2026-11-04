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
        private static readonly int FirearmReloadSpeedHash = Animator.StringToHash("FirearmReloadSpeed");
        // State-name hashes, not stored state: the clip's own exit goes Reload -> Empty (0.1 s) and Empty
        // picks hold/aim from the parameters, so the cut must land on Empty and let the graph choose.
        // PistolReload is the pistol-only clone that keeps the Meshy 3.3 s clip at fixed speed 1, so both
        // state names must be accepted by EndReloadClip.
        private static readonly int FirearmReloadStateHash = Animator.StringToHash("Reload");
        private static readonly int FirearmPistolReloadStateHash = Animator.StringToHash("PistolReload");
        private static readonly int FirearmEmptyStateHash = Animator.StringToHash("Empty");

        private FirearmAnimatorBindingCache _firearmBindingCache;
        private readonly List<FirearmAnimatorParameter> _firearmParameterBuffer = new();
        private readonly List<string> _firearmLayerNameBuffer = new();
        private bool _firearmMissingLogged;
        private bool _firearmEventsSubscribed;
        private Unit _firearmShooter;
        private float _firearmAimUntil;

        // Player_Default.controller authors Reload -> Empty as m_TransitionDuration 0.1 with m_HasFixedDuration 1,
        // so that 0.1 is SECONDS (fixed duration), not normalized. The cut uses the same 0.1 s through
        // CrossFadeInFixedTime; a normalized CrossFade here ran 0.1 of the 3.3 s clip, i.e. about 0.33 s.
        private const float ReloadToEmptyFadeSeconds = 0.1f;
        // HumanM@Rifle_Reload01: 51 frames at 30 fps. The Reload state runs it at FirearmReloadSpeed so
        // the authored 0.9 exit lands on the gameplay timer; this is an asset fact, not a serialized tunable.
        private const float ReloadClipSeconds = 1.7f;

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
            // The Firearm layer has no FirearmFire transition (measured, slot20 run 20261101-094819), so this
            // trigger currently drives nothing. It is kept because it costs one write and is the correct
            // signal if a fire transition is authored; it cannot move locomotion, which is the base layer.
            if (CanWriteFirearmAnimatorParameters() && _firearmBindingCache.Bindings.HasFire)
                _animator.SetTrigger(FirearmFireHash);
        }

        private void OnFirearmReload(WeaponReloadEvent evt)
        {
            if (_firearmShooter == null || !ReferenceEquals(evt.Shooter, _firearmShooter)) return;

            if (evt.Phase == WeaponReloadPhase.Completed || evt.Phase == WeaponReloadPhase.Cancelled)
            {
                EndReloadClip();
                return;
            }

            if (evt.Phase != WeaponReloadPhase.Started) return;
            if (!CanWriteFirearmAnimatorParameters() || !_firearmBindingCache.Bindings.HasReload) return;

            var data = weaponSystem != null ? weaponSystem.EquippedWeapon : null;
            // Use the SAME effective seconds TryStart received: the speciality-scaled timer, not the base
            // data.reloadTimeSeconds. The base table is only the fallback when that read is <= 0.
            var reloadSeconds = weaponSystem != null ? weaponSystem.EquippedReloadSeconds : 0f;
            if (reloadSeconds <= 0f && data != null) reloadSeconds = data.reloadTimeSeconds;
            _animator.SetFloat(FirearmReloadSpeedHash, ResolveReloadSpeed(ReloadClipSeconds, reloadSeconds));
            _animator.SetTrigger(FirearmReloadHash);
        }

        /// <summary>
        ///     Pure reload-speed arithmetic: the Kevin Reload clip is 1.7 s and its authored exit is 0.9,
        ///     so speed = 0.9 * clipSeconds / timer puts that exit on the caller's EFFECTIVE timer, not
        ///     the base table. Clamped to [0.1, 3] so a tiny/zero timer cannot stall the clip.
        /// </summary>
        public static float ResolveReloadSpeed(float clipSeconds, float reloadTimeSeconds)
        {
            var timer = Mathf.Max(0.1f, reloadTimeSeconds);
            return Mathf.Clamp(0.9f * clipSeconds / timer, 0.1f, 3f);
        }

        /// <summary>
        ///     Returns the arms from the reload clip to Empty, the same exit the clip takes on its own
        ///     (Reload -> Empty: 0.1 s fixed, m_HasFixedDuration=1, not normalized), so the authored
        ///     transitions pick hold/aim from the parameters.
        ///     Empty leaves to BOTH hold and aim for BOTH hold styles (Player_Default.controller: Empty ->
        ///     PistolHold/PistolAim for FirearmHoldStyle 1, RifleHold/RifleAim for 2).
        ///     The clip is Animation_Standing_Reload (3.3 s) and exits at 0.9, i.e. 2.97 s. The cut only helps
        ///     guns whose timer ends before that: Glock 1.4 s, Uzi 1.8, M14 2.2, Revolver 2.6. It does NOT help
        ///     Shotgun 3.0, 50_Cal 3.2, RPG 3.5 or LMG 4.5: there the clip has already exited, so the arms
        ///     return before the gun is ready - measured leftReloadAt=3.174 against the LMG's 4.5 s timer,
        ///     about 1.3 s early. Fixing that needs the clip
        ///     speed from a parameter or a controller change; not done here (known limit). Skill speciality
        ///     shortens only the timer (M14 about 1.76 s at speciality 100), which this event cut handles
        ///     because it is not keyed to a fixed time. Cancelled (gun swapped mid-reload) cuts identically.
        /// </summary>
        private void EndReloadClip()
        {
            var bindings = _firearmBindingCache.Bindings;
            if (!bindings.HasLayer || !bindings.HasReload || !CanWriteFirearmAnimatorParameters()) return;

            var layer = bindings.LayerIndex;
            // A trigger set while the layer had no transition out (in Empty, or mid-transition) would stay set
            // and fire a reload clip later, after the gun is ready. Clear it on Completed or Cancelled, gated.
            _animator.ResetTrigger(FirearmReloadHash);
            // Already out of the clip (its own 0.9 exit has fired) or mid-transition: nothing to cut.
            if (_animator.IsInTransition(layer)) return;
            var state = _animator.GetCurrentAnimatorStateInfo(layer).shortNameHash;
            if (state != FirearmReloadStateHash && state != FirearmPistolReloadStateHash) return;

            _animator.CrossFadeInFixedTime(FirearmEmptyStateHash, ReloadToEmptyFadeSeconds, layer);
        }

        /// <summary>
        ///     The firearm trigger gate. It deliberately drops the <c>!hasBoundPlayables</c> conjunct: on
        ///     Unity 6000.3.10f1, hasBoundPlayables is true for ANY Animator with a controller (the Animator's
        ///     own AnimatorControllerPlayable graph counts), so that conjunct is always false for this player
        ///     and every firearm trigger was skipped. Measured on that version only. The report read the
        ///     controller graph plus the rig outputs that layer on it (M14 and Shotgun also carry
        ///     Benjamin_Rigs with 2 outputs on PreviousInputs); no first-party code binds a graph that
        ///     REPLACES the controller (p3bv), and GetAllGraphs is editor-only, so a replacing graph cannot
        ///     be detected in a build. IsInCombat and the bow defaults stay behind the old gate.
        /// </summary>
        private bool CanWriteFirearmAnimatorParameters()
        {
            return _animator != null
                   && _animator.isActiveAndEnabled
                   && _animator.isInitialized
                   && _animator.runtimeAnimatorController != null;
        }
    }
}
