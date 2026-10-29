// Scope: routes the interact key to the newest claimant (e.g. a vehicle seat) before world interactions.

#region

using System;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Characters.DirectControl
{
    /// <summary>
    ///     Lets a system claim the interact key before doors and other world interactions. Handlers are
    ///     asked newest-first; the first one that returns true consumes the press.
    /// </summary>
    public static class DirectControlInteractRouter
    {
        private static readonly OwnerKeyedStack<Func<Unit, bool>> _handlers = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _handlers.Clear();
        }

        /// <summary>
        ///     Registers <paramref name="handler" /> for <paramref name="owner" />, replacing any existing
        ///     handler for that owner. A null owner or handler is ignored.
        /// </summary>
        public static void Register(object owner, Func<Unit, bool> handler)
        {
            if (ReferenceEquals(owner, null) || handler == null) return;

            _handlers.Set(owner, handler);
        }

        /// <summary>Removes <paramref name="owner" />'s handler; an unknown or null owner is a no-op.</summary>
        public static void Unregister(object owner)
        {
            _handlers.Remove(owner);
        }

        /// <summary>
        ///     Asks handlers newest-first and consumes the press on the first true result. A throwing handler
        ///     is logged and skipped. The loop tolerates a handler unregistering itself during the call.
        /// </summary>
        public static bool TryRoute(Unit actor)
        {
            for (var index = 0; index < _handlers.Count;)
            {
                var handler = _handlers.GetFromTop(index);
                var countBefore = _handlers.Count;

                if (TryInvoke(handler, actor)) return true;

                index = AdvanceIndex(index, countBefore, handler);
            }

            return false;
        }

        private static bool TryInvoke(Func<Unit, bool> handler, Unit actor)
        {
            try
            {
                return handler(actor);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        private static int AdvanceIndex(int index, int countBefore, Func<Unit, bool> handler)
        {
            if (_handlers.Count == countBefore) return index + 1;
            if (index >= _handlers.Count) return index + 1;

            // A self-unregister shifts the next handler into this slot, so ask that slot again.
            return ReferenceEquals(_handlers.GetFromTop(index), handler) ? index + 1 : index;
        }
    }
}
