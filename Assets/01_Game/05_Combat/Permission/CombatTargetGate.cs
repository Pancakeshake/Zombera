// Scope: lets other systems veto a unit as an attack target (e.g. a unit seated in a vehicle). Every attack
// gate goes through CombatPermission.CanAttack, which asks this first.

#region

using System;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;

#endregion

namespace Zombera.Combat
{
    /// <summary>
    ///     Lets a system veto a unit as an attack target. Every registered predicate must allow the target;
    ///     a single false is enough to refuse it.
    /// </summary>
    public static class CombatTargetGate
    {
        private static readonly OwnerKeyedStack<Func<Unit, bool>> _gates = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _gates.Clear();
        }

        /// <summary>
        ///     Registers <paramref name="canBeTargeted" /> for <paramref name="owner" />, replacing any existing
        ///     predicate for that owner. A null owner or predicate is ignored.
        /// </summary>
        public static void Register(object owner, Func<Unit, bool> canBeTargeted)
        {
            if (ReferenceEquals(owner, null) || canBeTargeted == null) return;

            _gates.Set(owner, canBeTargeted);
        }

        /// <summary>Removes <paramref name="owner" />'s predicate; an unknown or null owner is a no-op.</summary>
        public static void Unregister(object owner)
        {
            _gates.Remove(owner);
        }

        /// <summary>
        ///     True when every registered predicate allows <paramref name="target" />. Returns true immediately
        ///     when nothing is registered or the target is null. A throwing predicate is logged and treated as
        ///     allowing. The loop tolerates a predicate unregistering itself during the call.
        /// </summary>
        public static bool Allows(Unit target)
        {
            if (_gates.Count == 0) return true;
            if (target == null) return true;

            for (var index = 0; index < _gates.Count;)
            {
                var predicate = _gates.GetFromTop(index);
                var countBefore = _gates.Count;

                if (!Invoke(predicate, target)) return false;

                index = AdvanceIndex(index, countBefore, predicate);
            }

            return true;
        }

        private static bool Invoke(Func<Unit, bool> predicate, Unit target)
        {
            try
            {
                return predicate(target);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return true;
            }
        }

        private static int AdvanceIndex(int index, int countBefore, Func<Unit, bool> predicate)
        {
            if (_gates.Count == countBefore) return index + 1;
            if (index >= _gates.Count) return index + 1;

            // A self-unregister shifts the next predicate into this slot, so ask that slot again.
            return ReferenceEquals(_gates.GetFromTop(index), predicate) ? index + 1 : index;
        }
    }
}
