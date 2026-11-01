// Guard-watch surface on the jobs host: the roster view the observer policy reads, the guard facing the
// executor asks for, and the public SquadThreatSpotted republish (a C# event here, not GameEvents.cs).
using System;
using System.Collections.Generic;
using Zombera.Jobs;

namespace Zombera.Characters.Work
{
    public sealed partial class WorkManager
    {
        /// <summary>Republished from the board for any UI/AI listener; fired only for Alerted/guard pushes.</summary>
        public event Action<AwarenessKind, long, JobVec2, ThreatPosture> SquadThreatSpotted;

        internal IReadOnlyList<IJobWorker> RosterWorkers => _rosterWorkers;

        internal void PublishSquadThreatSpotted(
            AwarenessKind kind,
            long workerId,
            JobVec2 point,
            ThreatPosture posture) => SquadThreatSpotted?.Invoke(kind, workerId, point, posture);

        /// <summary>Yaw a guard at this claim should hold; false for any other kind of job.</summary>
        public bool TryGetWorkerGuardFacing(long workerId, out float yawDegrees)
        {
            yawDegrees = 0f;
            if (_guardWatchHost == null || _board == null)
            {
                return false;
            }

            return _board.TryGetClaim(workerId, out var claim) &&
                   _guardWatchHost.TryGetGuardFacing(workerId, claim.Id, out yawDegrees);
        }
    }
}
