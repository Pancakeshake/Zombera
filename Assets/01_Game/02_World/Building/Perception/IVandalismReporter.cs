// Vandalism witness port (PLAN §6.6): the host reports once per placed/completed piece inside a house footprint
// owned by anyone but the player. Stealth's real call lives behind IVandalismReporter so the host has no hard
// dependency in tests/offline hosts; WitnessKind.Vandalism (6) and PerceptionKeys.House already exist, so the
// default implementation below is the real one and the no-op exists only as the safe fallback.

using UnityEngine;
using Zombera.AI.Perception;
using Zombera.Characters;
using Zombera.Perception;

namespace Zombera.World.Building
{
    /// <summary>Reports one witnessable vandalism act and returns how many witnesses recorded it (0 = no crime).</summary>
    public interface IVandalismReporter
    {
        int Report(Unit actor, Vector3 position, int houseId);
    }

    /// <summary>The shipped reporter: Stealth's PerceptionService witness ledger, keyed to the house.</summary>
    public sealed class PerceptionVandalismReporter : IVandalismReporter
    {
        public int Report(Unit actor, Vector3 position, int houseId)
        {
            var service = PerceptionService.Instance;
            if (service == null || actor == null) return 0;

            return service.ReportWitnessableAct(
                actor,
                WitnessKind.Vandalism,
                position,
                PerceptionKeys.House(houseId));
        }
    }

    /// <summary>Fallback when no perception host exists; records nothing, so no crime can be created.</summary>
    public sealed class NoopVandalismReporter : IVandalismReporter
    {
        public int Report(Unit actor, Vector3 position, int houseId) => 0;
    }
}
