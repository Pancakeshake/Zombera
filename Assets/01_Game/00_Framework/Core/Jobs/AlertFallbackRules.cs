// Pure Alert fall-back rules: who walks to the fall-back point, and the 4 m / 8 m hysteresis that
// keeps them from twitching on the boundary. No Unity types, so every row is a unit test.
namespace Zombera.Jobs
{
    public static class AlertFallbackRules
    {
        // Stop once inside this radius of the fall-back point.
        public const float StandRadiusMeters = 4f;

        // Start walking once farther than this; between 4 m and 8 m the current state is kept.
        public const float MoveStartMeters = 8f;

        // A re-issued MoveTo is never sent more often than this.
        public const float ReissueSeconds = 1f;

        /// <summary>
        ///     True only at Alert, for a FallBack member that is free to move: not on orders, not held for
        ///     combat and not directly controlled, and either claimless or holding a claim Alert has paused.
        /// </summary>
        /// <remarks>
        ///     A Guard or Medic claim is never paused, so a worker holding that job fails the
        ///     claimless-or-paused test and keeps working. A paused claim with response Fight is excluded by
        ///     the response test, which is what parks it in place instead of walking it to the claim.
        /// </remarks>
        public static bool ShouldFallBack(
            ThreatPosture posture,
            AlertResponse response,
            bool isOnOrders,
            bool hasClaim,
            bool claimPaused,
            bool isCombatHeld,
            bool isDirectlyControlled)
        {
            if (posture != ThreatPosture.Alert || response != AlertResponse.FallBack)
            {
                return false;
            }

            if (isOnOrders || isCombatHeld || isDirectlyControlled)
            {
                return false;
            }

            return !hasClaim || claimPaused;
        }

        /// <summary>Outside the outer ring: a stationary worker starts walking.</summary>
        public static bool ShouldStartMove(float distanceMeters) => distanceMeters > MoveStartMeters;

        /// <summary>Inside the inner ring: a walking worker stops.</summary>
        public static bool ShouldStand(float distanceMeters) => distanceMeters <= StandRadiusMeters;

        /// <summary>
        ///     Hysteresis: start beyond 8 m, keep going until inside 4 m. A worker that is not already
        ///     walking and sits between the two rings does not move.
        /// </summary>
        public static bool ShouldMove(bool alreadyWalking, float distanceMeters) =>
            ShouldStartMove(distanceMeters) || (alreadyWalking && !ShouldStand(distanceMeters));

        /// <summary>True when a second has passed since the last issue (or nothing was issued yet).</summary>
        public static bool MayReissue(float nowSeconds, float lastIssueSeconds) =>
            lastIssueSeconds < 0f || nowSeconds - lastIssueSeconds >= ReissueSeconds;
    }
}
