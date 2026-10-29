// Unity-facing force-attack intent store. Input handlers grant an intent; CombatPermission reads it.
// One table keyed by instance id, reset on play-mode start so domain-reload-disabled play begins empty.
using UnityEngine;
using Zombera.Characters;
using Zombera.Wanted;

namespace Zombera.Combat
{
    public static class ForceAttackIntents
    {
        public const float DefaultDurationSeconds = 10f;

        private static readonly ForceAttackIntentTable Table =
            new(ForceAttackIntentTable.DefaultCapacity);

        public static int Count => Table.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForPlayMode()
        {
            Table.ClearAll();
        }

        /// <summary>Grants (or replaces) this attacker's single intent. Expires after <paramref name="seconds" />.</summary>
        public static void Grant(Unit attacker, Unit target, float seconds = DefaultDurationSeconds)
        {
            if (attacker == null || target == null) return;
            Table.Grant(attacker.GetInstanceID(), target.GetInstanceID(), Time.time, seconds);
        }

        public static bool Has(Unit attacker, Unit target)
        {
            if (attacker == null || target == null) return false;
            return Table.Has(attacker.GetInstanceID(), target.GetInstanceID(), Time.time);
        }

        /// <summary>
        ///     Extends this pair's intent while the player-ordered engagement on it stands. Never grants:
        ///     false when there is no live intent for exactly this attacker and target.
        /// </summary>
        public static bool TryRefresh(Unit attacker, Unit target, float seconds = DefaultDurationSeconds)
        {
            if (attacker == null || target == null) return false;
            return Table.Refresh(attacker.GetInstanceID(), target.GetInstanceID(), Time.time, seconds);
        }

        public static void Clear(Unit attacker)
        {
            if (attacker == null) return;
            Table.Clear(attacker.GetInstanceID());
        }

        /// <summary>Drops every intent aimed at a target that died or despawned.</summary>
        public static void ClearTarget(Unit target)
        {
            if (target == null) return;
            Table.ClearTarget(target.GetInstanceID());
        }

        /// <summary>Drops every intent. Only an explicit order change or a probe reset calls this.</summary>
        public static void ClearAll()
        {
            Table.ClearAll();
        }
    }
}
