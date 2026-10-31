// Pure monitor decision table for WorkerBrain: one action from the claim, position and navigation facts.
namespace Zombera.Jobs
{
    public enum WorkerBrainAction
    {
        None,
        Stop,
        ClearClaim,
        MoveToClaim
    }

    public static class WorkerBrainRules
    {
        public static WorkerBrainAction Monitor(
            bool boardHasClaim,
            bool brainHadClaim,
            bool insideClaim,
            bool navigationActive,
            bool resumingFromHold)
        {
            if (!boardHasClaim)
            {
                return brainHadClaim ? WorkerBrainAction.ClearClaim : WorkerBrainAction.None;
            }

            if (insideClaim)
            {
                return WorkerBrainAction.Stop;
            }

            if (resumingFromHold)
            {
                return WorkerBrainAction.MoveToClaim;
            }

            return navigationActive ? WorkerBrainAction.None : WorkerBrainAction.MoveToClaim;
        }
    }
}
