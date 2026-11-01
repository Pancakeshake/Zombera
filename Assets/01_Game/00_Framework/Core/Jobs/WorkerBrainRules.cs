// Pure decision tables for WorkerBrain: one action from the claim, position and navigation facts;
// one action while Alert pauses a claim; one action when the fall-back ends.
namespace Zombera.Jobs
{
    public enum WorkerBrainAction
    {
        None,
        Stop,
        ClearClaim,
        MoveToClaim,
        FallBack,
        HoldPosition,
        ResumeClaim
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

        /// <summary>
        ///     The Alert gate, applied before the claim monitor. Fall back when the rules say so; otherwise a
        ///     paused claim (response Fight) is held in place, and never walked to.
        /// </summary>
        public static WorkerBrainAction AlertMove(bool claimPaused, bool fallBack)
        {
            if (fallBack)
            {
                return WorkerBrainAction.FallBack;
            }

            return claimPaused ? WorkerBrainAction.HoldPosition : WorkerBrainAction.None;
        }

        /// <summary>
        ///     Leaving Alert (or leaving the fall-back for another reason). A claim resumes through the
        ///     existing resume flag; a claimless worker gets one Stop, and only when the brain itself issued
        ///     the fall-back move and Alert is really over, so a Follow or manual order is never cancelled.
        /// </summary>
        public static WorkerBrainAction AlertExit(
            bool hadClaim,
            bool hadFallBack,
            bool issuedFallbackMove,
            bool alertStillActive)
        {
            if (!hadFallBack)
            {
                return WorkerBrainAction.None;
            }

            if (hadClaim)
            {
                return WorkerBrainAction.ResumeClaim;
            }

            return !alertStillActive && issuedFallbackMove ? WorkerBrainAction.Stop : WorkerBrainAction.None;
        }
    }
}
