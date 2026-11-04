// Pure decision for the one-time pre-migration copy: copy only when a migration marker exists, the save is on
// disk and no copy exists yet; a failed copy refuses the write so the old file is never overwritten.
namespace Zombera.Core
{
    public enum PremigrationBackupAction
    {
        None = 0,
        Copy = 1,
        RefuseWrite = 2,
    }

    public static class PremigrationBackupRules
    {
        /// <summary>Decides before the copy runs.</summary>
        public static PremigrationBackupAction Decide(bool hasMarker, bool saveExists, bool backupExists)
        {
            if (!hasMarker || !saveExists) return PremigrationBackupAction.None;
            return backupExists ? PremigrationBackupAction.None : PremigrationBackupAction.Copy;
        }

        /// <summary>Decides after the copy attempt: a failed copy must not let the write proceed.</summary>
        public static PremigrationBackupAction AfterCopy(bool copySucceeded) =>
            copySucceeded ? PremigrationBackupAction.None : PremigrationBackupAction.RefuseWrite;
    }
}
