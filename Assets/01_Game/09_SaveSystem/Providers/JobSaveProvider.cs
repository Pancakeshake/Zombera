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
            // The wrapper version moves with the DTO: every old wrapper (0/1) is upgraded on load below.
            saveData.jobs.version = JobSystemSaveData.CurrentVersion;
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

            // Capture the legacy flag before Migrate rewrites version; both 0 and 1 are old wrappers.
            var legacy = saveData.jobs.version <= 0;
            if (saveData.jobs.version < JobSystemSaveData.CurrentVersion)
            {
                saveData.jobs.Migrate();
            }

            if (legacy)
            {
                // Legacy 1-9 rows: migrate once, keyed by Unit.UnitId (then MemberId), and re-post nothing.
                // The wrapper's manualPrioritiesEnabled flag was global, so it sets every imported row's mode.
                workManager.ImportLegacyProfiles(
                    saveData.jobs.memberProfiles,
                    saveData.jobs.manualPrioritiesEnabled);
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
