using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Core;
using Zombera.Perception;

namespace Zombera.Inventory.Bridges
{
    /// <summary>
    /// Reports a witnessed theft through Stealth's existing witness path
    /// (<see cref="PerceptionService.ReportWitnessableAct" />) with <see cref="WitnessKind.Theft" />.
    /// The core owns the owner/lapse decision; this adapter only forwards the actor, position and
    /// the person victim key. No-ops once when PerceptionService or the actor cannot be resolved.
    /// </summary>
    public sealed class PerceptionTheftReporter : ITheftReporter
    {
        private bool _loggedMissingService;
        private bool _loggedMissingActor;

        public int ReportTheft(object actor, WorldPoint p, long ownerStolenKey)
        {
            var service = PerceptionService.Instance;
            if (service == null)
            {
                if (!_loggedMissingService)
                {
                    _loggedMissingService = true;
                    Debug.Log("[PerceptionTheftReporter] PerceptionService is absent; theft reports are no-ops.");
                }

                return 0;
            }

            if (!InventoryActorResolver.TryResolve(actor, out var unit) || unit == null)
            {
                if (!_loggedMissingActor)
                {
                    _loggedMissingActor = true;
                    Debug.Log("[PerceptionTheftReporter] The theft actor did not resolve to an active Unit; " +
                              "this report is a no-op.");
                }

                return 0;
            }

            var victimKey = InventorySeamKeys.ToPerceptionVictimKey(ownerStolenKey);
            return service.ReportWitnessableAct(
                unit,
                WitnessKind.Theft,
                new Vector3(p.X, p.Y, p.Z),
                victimKey);
        }
    }
}
