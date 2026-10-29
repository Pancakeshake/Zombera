// WorldManager.OutbreakSchedule.cs
// Scope: choosing the outbreak start day for a world session. A new session rolls 7-14 calm days from the
// session seed; a loaded session restores the saved day (or the legacy day-2 start when the save predates the
// field). The gate remains the only clock; this partial only decides the value it starts from.

using UnityEngine;
using Zombera.Core;
using Zombera.Systems;

namespace Zombera.World
{
    public partial class WorldManager
    {
        // Set during the save's pre-world preparation, before InitializeWorld runs, so a load never rolls first.
        private int _pendingLoadedOutbreakStartDay;
        private bool _hasPendingLoadedOutbreakStartDay;

        /// <summary>Captures a loaded save's start day; 0 means the save predates the field.</summary>
        internal void CaptureSavedOutbreakStartDay(int startDay)
        {
            _pendingLoadedOutbreakStartDay = startDay;
            _hasPendingLoadedOutbreakStartDay = true;
        }

        /// <summary>
        ///     Rolls for a fresh session or restores a loaded one. Called once from InitializeWorld with the
        ///     session seed that was just resolved, so the roll is stable for the whole world.
        /// </summary>
        private void ApplyOutbreakScheduleForSession(int sessionSeed)
        {
            var loadingSavedSession = IsLoadingSavedSession();

            if (loadingSavedSession)
            {
                ApplyLoadedOutbreakSchedule();
                return;
            }

            // A new session must never reuse a load's captured day, even if that load aborted before it applied.
            _pendingLoadedOutbreakStartDay = 0;
            _hasPendingLoadedOutbreakStartDay = false;

            var settings = outbreakSchedule ?? new OutbreakScheduleSettings();
            settings.ResolveRange(out var min, out var max);
            var graceDays = OutbreakSchedule.RollGraceDays(sessionSeed, min, max);
            OutbreakGate.ApplySchedule(OutbreakSchedule.StartDayForGrace(graceDays), OutbreakScheduleSource.Rolled);

            Debug.Log("[WorldManager] outbreak seed=" + sessionSeed + " graceDays=" + graceDays +
                      " startDay=" + OutbreakGate.OutbreakStartDay + " source=" + OutbreakGate.ScheduleSource + ".");
        }

        private void ApplyLoadedOutbreakSchedule()
        {
            var savedDay = _pendingLoadedOutbreakStartDay;
            var hasSavedValue = _hasPendingLoadedOutbreakStartDay;
            _pendingLoadedOutbreakStartDay = 0;
            _hasPendingLoadedOutbreakStartDay = false;

            var startDay = hasSavedValue
                ? OutbreakSchedule.ResolveSavedStartDay(savedDay, OutbreakGate.DefaultOutbreakStartDay)
                : OutbreakGate.DefaultOutbreakStartDay;
            var source = hasSavedValue
                ? OutbreakSchedule.ResolveSavedSource(savedDay)
                : OutbreakScheduleSource.Legacy;

            OutbreakGate.ApplySchedule(startDay, source);

            Debug.Log("[WorldManager] outbreak restore savedDay=" + savedDay + " startDay=" +
                      OutbreakGate.OutbreakStartDay + " source=" + OutbreakGate.ScheduleSource + ".");
        }

        private static bool IsLoadingSavedSession()
        {
            var gameManager = GameManager.Instance;
            return gameManager != null && gameManager.IsLoadingSession;
        }
    }
}
