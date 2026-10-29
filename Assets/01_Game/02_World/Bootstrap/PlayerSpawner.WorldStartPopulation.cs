#region

using UnityEngine;
using Zombera.Core;

#endregion

namespace Zombera.Characters
{
    /// <summary>
    ///     Owns the one world-start population decision: it publishes the authored switch to
    ///     <see cref="WorldStartPopulation" /> and applies it to the startup-squad switch.
    /// </summary>
    /// <remarks>
    ///     Kept out of the primary file (which is already close to the 500-line limit) and out of
    ///     <c>PlayerSpawner.Bootstrap.cs</c>, which owns the loading gate that consumes the squad switch.
    /// </remarks>
    public sealed partial class PlayerSpawner
    {
        private bool _authoredSpawnStartupSquadOnWorldStart;
        private bool _capturedAuthoredStartupSquadFlag;
        private bool _isLoadingSaveSession;

        private static bool s_loggedMainCharacterOnlyWorldStart;

        /// <summary>
        ///     Set from <c>GameManager</c> before the world session's spawn stages run. Published through
        ///     <see cref="PublishWorldStartPopulation" /> so a save load re-enables the saved population.
        /// </summary>
        public bool isLoadingSaveSession
        {
            get => _isLoadingSaveSession;
            set
            {
                _isLoadingSaveSession = value;
                PublishWorldStartPopulation();
            }
        }

        /// <summary>
        ///     Publishes the one world-start population decision and applies it to the startup-squad switch.
        /// </summary>
        /// <remarks>
        ///     Called from <see cref="Start" />, from the <see cref="isLoadingSaveSession" /> setter, and by
        ///     <c>SurvivorSpawner</c> through a cached lookup when it is provisioned. That lookup only succeeds if a
        ///     <c>PlayerSpawner</c> already exists: the runtime provisioner creates the survivor graph before it
        ///     creates a missing spawner, so the spawner's own <see cref="Start" /> is what publishes first in that
        ///     order (the survivor spawner defers its pool prewarm until then).
        ///     <para>
        ///         WHY THE SERIALIZED SWITCH IS REASSIGNED HERE. The loading gate asks
        ///         <c>GetExpectedStartupSquadTotalRosterCount()</c> (in PlayerSpawner.Bootstrap.cs) which reads
        ///         <c>spawnStartupSquadOnWorldStart</c> directly. That file is outside this change's scope, so
        ///         the squad has to read as disabled through the field itself - otherwise the gate waits out its
        ///         timeout for members that will never spawn. The authored value is captured once and restored on
        ///         a save load.
        ///     </para>
        /// </remarks>
        public void PublishWorldStartPopulation()
        {
            var isLoadingSave = _isLoadingSaveSession ||
                                (GameManager.Instance != null && GameManager.Instance.IsLoadingSession);

            var onlyMainCharacter =
                WorldStartPopulation.ShouldSpawnOnlyMainCharacter(spawnOnlyMainCharacterAtWorldStart, isLoadingSave);

            if (!_capturedAuthoredStartupSquadFlag)
            {
                _authoredSpawnStartupSquadOnWorldStart = spawnStartupSquadOnWorldStart;
                _capturedAuthoredStartupSquadFlag = true;
            }

            spawnStartupSquadOnWorldStart = _authoredSpawnStartupSquadOnWorldStart && !onlyMainCharacter;

            WorldStartPopulation.OnlyMainCharacter = onlyMainCharacter;

            if (!onlyMainCharacter || s_loggedMainCharacterOnlyWorldStart) return;

            s_loggedMainCharacterOnlyWorldStart = true;
            Debug.Log(
                "[PlayerSpawner] World start population: main character only (startup squad + survivors off)",
                this);
        }

        /// <summary>
        ///     Clears the publish log-once latch when the domain is not reloaded between play sessions.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetWorldStartPopulationLog()
        {
            s_loggedMainCharacterOnlyWorldStart = false;
        }
    }
}
