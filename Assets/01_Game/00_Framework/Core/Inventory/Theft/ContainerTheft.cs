namespace Zombera.Inventory
{
    public static class ContainerTheft
    {
        /// <summary>
        /// Takes one definition/quantity from a container, marks non-cash instances stolen when the owner
        /// has not lapsed, and reports the theft once for the action.
        /// </summary>
        public static ItemTransactionResult Take(
            IItemStore from,
            IItemStore to,
            string defId,
            int quantity,
            ItemOwner owner,
            bool residentsAllDeadOrTurned,
            ITheftReporter reporter,
            object actor,
            WorldPoint position,
            out int takenQuantity)
        {
            takenQuantity = 0;
            if (from == null || to == null || string.IsNullOrEmpty(defId) || quantity <= 0)
            {
                return ItemTransactionResult.InvalidLine;
            }

            var decision = TheftRules.Decide(owner, residentsAllDeadOrTurned);
            var tx = new ItemTransaction();
            tx.Add(
                from,
                to,
                defId,
                quantity,
                decision.IsTheft ? decision.OwnerKey : 0L);
            var result = ItemTransactions.TryApply(in tx);
            if (result != ItemTransactionResult.Ok)
            {
                return result;
            }

            takenQuantity = quantity;
            if (decision.IsTheft && reporter != null)
            {
                reporter.ReportTheft(actor, position, decision.OwnerKey);
            }

            return ItemTransactionResult.Ok;
        }
    }
}
