using UnityEngine;
using Zombera.Characters.Work;
using Zombera.Core;

namespace Zombera.Systems
{
    public sealed class JobSaveProvider : MonoBehaviour, ISaveProvider
    {
        [SerializeField] private WorkManager workManager;

        public int Priority => 95;

        public void OnSave(GameSaveData saveData)
        {
            EnsureReferences();
            if (saveData == null) return;

            saveData.jobs ??= new JobSystemSaveData();
            if (workManager == null)
            {
                saveData.jobs.hasData = false;
                return;
            }

            workManager.RefreshRosterFromSquad();
            saveData.jobs.hasData = true;
            saveData.jobs.manualPrioritiesEnabled = workManager.ManualPrioritiesEnabled;
            saveData.jobs.version = 1;
            saveData.jobs.board = workManager.CaptureBoard();

            // Keep the legacy list populated so a build without the board DTO still reads its priorities.
            saveData.jobs.memberProfiles = workManager.CaptureProfiles();
        }

        public void OnLoad(GameSaveData saveData)
        {
            EnsureReferences();
            if (saveData?.jobs is not { hasData: true }) return;
            if (workManager == null) return;

            workManager.SetManualPrioritiesEnabled(saveData.jobs.manualPrioritiesEnabled);

            if (saveData.jobs.version <= 0)
            {
                // Legacy 1-9 rows: migrate once, keyed by Unit.UnitId (then MemberId), and re-post nothing.
                workManager.ImportLegacyProfiles(saveData.jobs.memberProfiles);
                workManager.RefreshRosterFromSquad();
                return;
            }

            if (saveData.jobs.board != null)
            {
                workManager.RestoreBoard(saveData.jobs.board);
            }

            workManager.RefreshRosterFromSquad();
        }

        private void EnsureReferences()
        {
            if (workManager == null) workManager = WorkManager.Instance ?? Object.FindFirstObjectByType<WorkManager>();
        }
    }
}
