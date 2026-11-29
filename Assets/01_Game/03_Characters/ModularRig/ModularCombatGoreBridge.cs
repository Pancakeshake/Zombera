using UnityEngine;
using Zombera.Combat;
using Zombera.Core;
using Zombera.Vfx;

namespace Zombera.Characters.Modular
{
    /// <summary>
    ///     Listens to confirmed <see cref="CombatTickResolvedEvent"/> combat hits and drives
    ///     <see cref="ModularCharacterRig"/> blood buildup and 5-zone lethal dismemberment.
    /// </summary>
    public static class ModularCombatGoreBridge
    {
        private static bool _subscribed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _subscribed = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Initialize()
        {
            if (_subscribed) return;
            var bus = CoreEventBus.Instance;
            if (bus == null) return;

            _subscribed = true;
            bus.Subscribe<CombatTickResolvedEvent>(OnCombatTickResolved);
        }

        private static void OnCombatTickResolved(CombatTickResolvedEvent evt)
        {
            if (!evt.DidHit || evt.Damage <= 0f || evt.Defender == null) return;

            var rig = evt.Defender.GetComponentInChildren<ModularCharacterRig>(true);
            if (rig == null) return;

            // Every landed hit increases surface blood stain via MaterialPropertyBlock
            var nextBlood = Mathf.Clamp01(rig.BloodAmount + Mathf.Clamp(evt.Damage * 0.012f, 0.08f, 0.35f));
            rig.SetBloodAmount(nextBlood);

            var dead = evt.Defender.Health != null && evt.Defender.Health.IsDead;
            if (!dead) return;

            var heavyOrEdged = evt.AttackStyle == CombatAttackStyle.Uppercut
                               || evt.AttackStyle == CombatAttackStyle.Combo
                               || evt.AttackStyle >= CombatAttackStyle.Combo;
            var roll = UnityEngine.Random.value;
            var zone = ModularCombatGoreRules.EvaluateLethalSever(
                dead, evt.IsCritical, heavyOrEdged, evt.PreferredReactionArea, VfxQualityState.GoreLevel, roll);

            if (zone == DismemberZone.None) return;

            var impulse = ComputeImpulse(evt.Attacker, evt.Defender, zone);
            rig.TrySever(zone, impulse);
        }

        private static Vector3 ComputeImpulse(Unit attacker, Unit defender, DismemberZone zone)
        {
            var away = Vector3.forward;
            if (attacker != null && defender != null)
            {
                var diff = defender.transform.position - attacker.transform.position;
                diff.y = 0f;
                if (diff.sqrMagnitude > 0.001f) away = diff.normalized;
            }

            var lift = zone == DismemberZone.Head ? 3.2f : 1.8f;
            return away * 2.4f + Vector3.up * lift;
        }
    }
}
