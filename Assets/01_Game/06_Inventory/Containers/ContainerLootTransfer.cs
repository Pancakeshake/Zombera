using System.Collections.Generic;

namespace Zombera.Inventory
{
    /// <summary>
    ///     The one transfer used by both loot paths: it drains an <see cref="ItemContainer" /> into the
    ///     actor's bag through <see cref="ContainerTheft" /> / <see cref="ItemTransactions" />, so the
    ///     legacy instant open and the timed search can never hold separate copies of the contents.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     "Take everything" is v1: each stack is attempted independently, so a stack the bag cannot hold
    ///     is left in the container instead of failing the whole action. Theft provenance and the single
    ///     witness report come from the core decision (<see cref="TheftRules.Decide" />); the reporter is
    ///     Stealth's seam, installed in <see cref="InventorySeams" />.
    ///     </para>
    ///     <para>
    ///     The snapshot list is reused, so a completion allocates nothing after warm-up. Main-thread only.
    ///     </para>
    /// </remarks>
    public static class ContainerLootTransfer
    {
        private static readonly List<ItemInstance> _snapshot = new(32);

        /// <summary>
        ///     Moves every stack that fits into <paramref name="to" /> and reports theft once. Returns the
        ///     number of item instances moved; whatever did not fit stays in <paramref name="from" />.
        /// </summary>
        public static int TakeAll(
            ItemContainer from,
            IItemStore to,
            ItemOwner owner,
            bool residentsAllDeadOrTurned,
            ITheftReporter reporter,
            object actor,
            WorldPoint position,
            out bool theftReported)
        {
            theftReported = false;
            if (from == null || to == null || from.Contents.Count == 0)
            {
                return 0;
            }

            var decision = TheftRules.Decide(owner, residentsAllDeadOrTurned);
            _snapshot.Clear();
            from.CopyInstances(_snapshot);

            var moved = 0;
            for (var i = 0; i < _snapshot.Count; i++)
            {
                var stack = _snapshot[i];
                if (stack == null || stack.Quantity <= 0 ||
                    !TryFindLive(from, stack.InstanceId, out var live))
                {
                    continue;
                }

                var result = ContainerTheft.Take(
                    from,
                    to,
                    live.DefId,
                    live.Quantity,
                    owner,
                    residentsAllDeadOrTurned,
                    null,
                    actor,
                    position,
                    out var takenQuantity);
                if (result == ItemTransactionResult.Ok)
                {
                    moved += takenQuantity;
                }
            }

            _snapshot.Clear();
            if (decision.IsTheft && moved > 0)
            {
                theftReported = true;
                if (reporter != null)
                {
                    reporter.ReportTheft(actor, position, decision.OwnerKey);
                }
            }

            return moved;
        }

        /// <summary>
        ///     Resolves the D4 lapse for a house container: residents exist but none is a living human.
        ///     Falls back to the per-person seam when the adapter cannot answer the aggregate query.
        /// </summary>
        public static bool ResidentsAllDeadOrTurned(ItemOwner owner)
        {
            if (owner.Kind != OwnerKind.Household || string.IsNullOrEmpty(owner.Key))
            {
                return false;
            }

            var residency = InventorySeams.HouseResidency;
            if (residency is IHouseResidencyQuery query &&
                query.TryGetResidency(owner.Key, out var residents, out var living))
            {
                return HouseResidencyRules.IsUninhabited(residents, living);
            }

            return FallbackLapsed(residency, owner.Key);
        }

        private static bool TryFindLive(ItemContainer from, long instanceId, out ItemInstance live)
        {
            var contents = from.Contents;
            for (var i = 0; i < contents.Count; i++)
            {
                if (contents[i].InstanceId == instanceId)
                {
                    live = contents[i];
                    return true;
                }
            }

            live = null;
            return false;
        }

        private static bool FallbackLapsed(IHouseResidency residency, string stableKey)
        {
            if (residency == null)
            {
                return false;
            }

            var buffer = new int[32];
            var total = residency.CopyResidentsByStableKey(stableKey, buffer);
            if (total <= 0)
            {
                return false;
            }

            var count = total < buffer.Length ? total : buffer.Length;
            var living = 0;
            for (var i = 0; i < count; i++)
            {
                if (!residency.TryGetPersonAlive(buffer[i], out var aliveHuman) || aliveHuman)
                {
                    living++;
                }
            }

            return HouseResidencyRules.IsUninhabited(total, living);
        }
    }
}
