// Alert-response and fall-back seam on the jobs host: the per-member Fight/FallBack value the Executor
// reads, the fall-back point the host supplies, and the paused-claim fact Alert now implies.
using Zombera.Jobs;
using Zombera.Systems;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        /// <summary>
        ///     Optional safe point for Alert fall-back. Null by default: no safe point exists in this tree,
        ///     so the host falls back to the player leader's position (and stays put when there is no leader).
        /// </summary>
        public IAlertFallbackPoint AlertFallbackPoint { get; set; }

        public bool TryGetAlertFallbackPoint(out float x, out float z)
        {
            if (AlertFallbackPoint != null)
            {
                return AlertFallbackPoint.TryGetPoint(out x, out z);
            }

            // ResolveLeader reads the cached unit role, never a scene scan.
            var leader = ResolveLeader();
            if (leader == null)
            {
                x = 0f;
                z = 0f;
                return false;
            }

            var position = leader.transform.position;
            x = position.x;
            z = position.z;
            return true;
        }

        public AlertResponse GetAlertResponse(long workerId)
        {
            var profile = UiProfile(workerId);
            return profile != null ? profile.AlertResponse : AlertResponse.FallBack;
        }

        public void SetAlertResponse(long workerId, AlertResponse value)
        {
            var profile = UiProfile(workerId, true);
            if (profile == null || profile.AlertResponse == value)
            {
                return;
            }

            profile.AlertResponse = value;
            NotifyChanged();
        }

        /// <summary>Allocation-free lookup for the engagement gate; FallBack when the member is unknown.</summary>
        public AlertResponse GetAlertResponse(SquadMember member)
        {
            if (member == null || _board == null || !_factsByMember.TryGetValue(member, out var facts))
            {
                return AlertResponse.FallBack;
            }

            return _board.Profiles.TryGet(facts.WorkerId, out var profile)
                ? profile.AlertResponse
                : AlertResponse.FallBack;
        }

        /// <summary>
        ///     Ruling 2: a Fight member answers Alert even from a Passive or Defensive stance. One dictionary
        ///     lookup and no allocation, so SquadAutoEngage can ask on its scan tick.
        /// </summary>
        public bool IsAlertFightResponse(SquadMember member) =>
            Posture == ThreatPosture.Alert && GetAlertResponse(member) == AlertResponse.Fight;

        /// <summary>Keep claims: true when this worker holds a claim on a column Alert has paused.</summary>
        public bool IsWorkerClaimPaused(long workerId) => _board != null && _board.IsClaimPaused(workerId);
    }
}
