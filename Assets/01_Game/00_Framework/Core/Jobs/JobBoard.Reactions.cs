// Reaction seam: the host forwards Stealth's awareness pushes/encounters here. Suspicious routes a
// guard to an investigate point, Alerted raises Alert and republishes an event. Nothing makes a
// priority 1; posture steps clamp at 2 and this file never writes a priority cell.
using System;
using Zombera.Jobs.Handlers;

namespace Zombera.Jobs
{
    public sealed partial class JobBoard
    {
        public const float DefaultInvestigateGraceHours = 0.25f;

        // The host republishes this as SquadThreatSpotted; the board never resolves combat itself.
        public event Action<AwarenessKind, long, JobVec2, ThreatPosture> SquadThreatSpotted;

        public bool ReportSpotted(
            AwarenessKind kind,
            long workerId,
            JobVec2 point,
            float gameHourNow,
            string reason = null)
        {
            switch (kind)
            {
                case AwarenessKind.Suspicious:
                    return TryInvestigate(workerId, point, gameHourNow);
                case AwarenessKind.Alerted:
                    RaisePosture(ThreatPosture.Alert, gameHourNow, reason ?? "spotted");
                    SquadThreatSpotted?.Invoke(kind, workerId, point, _posture.Posture);
                    return true;
                default:
                    return false;
            }
        }

        // A nearby encounter or noise raises Wary; this never reaches Alert and never touches a claim.
        public bool ReportNoise(float gameHourNow, string reason)
        {
            var before = _posture.Posture;
            RaisePosture(ThreatPosture.Wary, gameHourNow, reason ?? "noise");
            return _posture.Posture != before;
        }

        public bool ReportEncounter(float gameHourNow, string reason) => ReportNoise(gameHourNow, reason);

        private bool TryInvestigate(long workerId, JobVec2 point, float gameHourNow)
        {
            if (!TryGetCurrentJob(workerId, out var record) ||
                !TryGetHandler(record.Spec.TypeId, out var handler) ||
                handler is not GuardJobHandler guard)
            {
                return false;
            }

            guard.GameHourNow = gameHourNow;
            var expires = gameHourNow + DefaultInvestigateGraceHours;
            if (!guard.SetInvestigatePoint(workerId, point.X, point.Z, expires))
            {
                return false;
            }

            MarkDirty(workerId);
            SquadThreatSpotted?.Invoke(AwarenessKind.Suspicious, workerId, point, _posture.Posture);
            return true;
        }
    }
}
