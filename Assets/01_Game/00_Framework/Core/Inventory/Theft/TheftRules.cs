namespace Zombera.Inventory
{
    public static class TheftRules
    {
        public static TheftDecision Decide(ItemOwner owner, bool residentsAllDeadOrTurned)
        {
            var effective = LapseIfUninhabited(owner, residentsAllDeadOrTurned);
            if (effective.Kind == OwnerKind.None || effective.Kind == OwnerKind.Player)
            {
                return TheftDecision.NotTheft;
            }

            return new TheftDecision(true, effective.StolenKey, effective.Kind);
        }

        /// <summary>D4: a household with no living human residents becomes unowned.</summary>
        public static ItemOwner LapseIfUninhabited(ItemOwner owner, bool residentsAllDeadOrTurned)
        {
            if (!residentsAllDeadOrTurned)
            {
                return owner;
            }

            return owner.Kind == OwnerKind.Household ? ItemOwner.None : owner;
        }
    }
}
