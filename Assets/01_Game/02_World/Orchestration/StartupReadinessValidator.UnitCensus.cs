#region

using System.Text;
using UnityEngine;
using Zombera.Characters;

#endregion

namespace Zombera.Core
{
    /// <summary>
    ///     Unit census reporting for <see cref="StartupReadinessValidator" />.
    /// </summary>
    public sealed partial class StartupReadinessValidator
    {
        /// <summary>
        ///     Explains a failed player-unit census: how many Units exist, whether dropping inactive objects is what
        ///     hid the player, and what roles were actually present.
        /// </summary>
        /// <remarks>
        ///     "World scene has no active Player unit" is the same words for three different faults - the player was
        ///     never spawned, it exists but is deactivated, or it exists and is active with a role other than
        ///     Player - and each one has a different owner. The unit query in
        ///     <c>ValidateWorldRuntime</c> deliberately excludes inactive objects while
        ///     <c>RequireComponent</c> includes them, so a deactivated player root passes every other check in this
        ///     validator and then reads as "never spawned". Naming the counts and the roles costs nothing on the
        ///     passing path and turns the failing path into a diagnosis instead of a guess.
        /// </remarks>
        private static string DescribeUnitCensus()
        {
            var activeUnits = FindObjectsByType<Unit>(FindObjectsSortMode.None);
            var allUnits = FindObjectsByType<Unit>(FindObjectsInactive.Include, FindObjectsSortMode.None);

            const int sampleLimit = 8;
            var roles = new StringBuilder();
            for (var i = 0; i < allUnits.Length && i < sampleLimit; i++)
            {
                var unit = allUnits[i];
                if (unit == null) continue;

                if (roles.Length > 0) roles.Append(", ");
                roles.Append(unit.name).Append('=').Append(unit.Role);
                if (!unit.gameObject.activeInHierarchy) roles.Append("(inactive)");
            }

            return " [units: active=" + activeUnits.Length
                   + ", includingInactive=" + allUnits.Length
                   + (roles.Length > 0 ? ", sample=" + roles : string.Empty)
                   + "]";
        }

        /// <summary>
        ///     Reports a missing player unit as a WARNING, and defers to the spawner as the authority.
        /// </summary>
        /// <remarks>
        ///     WHY THIS IS NOT AN ERROR ANY MORE. It used to be <c>AddError</c>, and
        ///     <c>GameManager.BeginWorldSessionRoutine</c> aborts the session on a validation error - so a role
        ///     bookkeeping fault tore down a fully loaded world and reloaded MainMenu, which a player sees as
        ///     "the camera went back to the main menu". Measured once for real: <c>SquadMember.Awake</c> demoted the
        ///     player to <see cref="UnitRole.SquadMember" /> while the spawner still reported
        ///     <c>finalized=True</c>, and the census below was the only thing that disagreed.
        ///     <para>
        ///         The census also asks the wrong question on its own: it counts ACTIVE units with a role, so a
        ///         perfectly good player that is inactive or mid-role-change reads identical to "the player was never
        ///         spawned". <c>PlayerSpawner.SpawnedPlayer</c> and <c>HasFinalizedWorldPlayerSpawn</c> are the
        ///         first-hand answers, so they are consulted first and they decide. This method exists to describe,
        ///         not to abort.
        ///     </para>
        /// </remarks>
        private void ValidateWorldPlayerUnitPresent()
        {
            var spawner = FindFirstObjectByType<PlayerSpawner>();
            if (spawner != null && (spawner.SpawnedPlayer != null || spawner.HasFinalizedWorldPlayerSpawn))
                return;

            var activeUnits = FindObjectsByType<Unit>(FindObjectsSortMode.None);
            for (var i = 0; i < activeUnits.Length; i++)
                if (activeUnits[i] != null && activeUnits[i].Role == UnitRole.Player)
                    return;

            AddWarning(
                "No unit reports UnitRole." + nameof(UnitRole.Player) + " (non-fatal; spawner is authoritative)." +
                " [spawner=" + (spawner != null ? "present" : "missing") +
                ", spawnedPlayer=" + (spawner != null && spawner.SpawnedPlayer != null) +
                ", finalized=" + (spawner != null && spawner.HasFinalizedWorldPlayerSpawn) + "]" +
                DescribeUnitCensus());
        }
    }
}
