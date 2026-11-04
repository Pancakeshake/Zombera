// Pre-migration safety copy. A save whose house block carries migratedFrom is about to be written for the first
// time since a key remap; the old file is copied once to <name>.sav.premigration.bak, never overwriting an
// existing copy. The copy is written to a temp file then moved into place, so a crash cannot leave a half copy.
// The existing .bak rotation is untouched: this is an extra generation, not a replacement.

using System;
using System.IO;
using UnityEngine;

namespace Zombera.Core
{
    public sealed partial class SaveSystem
    {
        internal const string PremigrationSuffix = ".premigration.bak";

        private string GetPremigrationBackupPath(string slotId) => GetSaveFilePath(slotId) + PremigrationSuffix;

        /// <summary>
        /// Makes the one-time copy before the first write of a migrated slot. Returns false only when the copy was
        /// required and failed; the caller then refuses the write so the old file survives intact.
        /// </summary>
        private bool EnsurePremigrationBackup(string slotId, GameSaveData saveData)
        {
            if (string.IsNullOrEmpty(slotId) || saveData?.houseOwnership == null) return true;
            if (string.IsNullOrEmpty(saveData.houseOwnership.migratedFrom)) return true;

            var path = GetSaveFilePath(slotId);
            var backupPath = GetPremigrationBackupPath(slotId);
            if (PremigrationBackupRules.Decide(
                    hasMarker: true, saveExists: File.Exists(path), backupExists: File.Exists(backupPath))
                != PremigrationBackupAction.Copy)
                return true;

            var tempPath = backupPath + ".tmp";
            try
            {
                File.Copy(path, tempPath, true);
                File.Move(tempPath, backupPath);
                Debug.Log("[SaveSystem] pre-migration backup written for slot '" + slotId + "'.", this);
                return true;
            }
            catch (Exception e)
            {
                TryDelete(tempPath);
                Debug.LogError("[SaveSystem] pre-migration backup failed for slot '" + slotId + "': " + e.Message, this);
                return false;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
                // Best effort only; the real save write is already reported by its own error path.
            }
        }
    }
}
