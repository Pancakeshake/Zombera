#if UNITY_EDITOR
// UmaWeaponRepair.Assets.cs
// The guarded asset operations: existence checks, folder creation, and the one move primitive.
//
// AssetDatabase.MoveAsset is the ONLY way anything in this tool changes a path, and it is wrapped here so
// that three invariants hold at every call site without each caller having to remember them:
//
//   1. GUID PRESERVED. The GUID is read before and after. MoveAsset always preserves it; if it ever stops
//      doing so then every reference to that asset is dangling, so that is reported as a FAILURE rather
//      than counted as a successful move. A silent GUID change is indistinguishable from a delete.
//   2. NEVER OVERWRITES. A destination that already exists aborts the move. Overwriting another asset is
//      the same outcome as deleting it, and this tool has no delete path on purpose.
//   3. THE .meta SIDECAR FOLLOWS. Unity moves the sidecar itself, so this normally does nothing - but if
//      it does not, the asset would be re-imported with a NEW GUID on the next refresh. The hand-off is
//      guarded on the destination, so it can never clobber an existing .meta, and a failure here is
//      reported as a note rather than failing the move that already succeeded.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;

namespace Zombera.Editor
{
    /// <summary>Guarded AssetDatabase operations shared by the planner, the sorter and the job.</summary>
    internal static class WeaponRepairAssets
    {
        /// <summary>True when an asset or folder already occupies <paramref name="path" />.</summary>
        public static bool Exists(string path) =>
            !string.IsNullOrEmpty(path) && AssetDatabase.LoadMainAssetAtPath(path) != null;

        /// <summary>True when <paramref name="path" /> is an existing project folder.</summary>
        public static bool FolderExists(string path) => AssetDatabase.IsValidFolder(path);

        /// <summary>
        ///     Every FILE directly inside <paramref name="folder" />, as asset paths. Uses
        ///     <c>AssetDatabase.FindAssets(string.Empty, folders)</c>: the glob trick used elsewhere in this
        ///     project excludes paths containing a dot, which would silently skip every <c>.prefab</c>,
        ///     <c>.asset</c> and <c>.fbx</c>. <c>.meta</c> sidecars are not assets and are not returned.
        /// </summary>
        public static List<string> EnumerateFilesInFolder(string folder)
        {
            var results = new List<string>();
            if (string.IsNullOrEmpty(folder) || !FolderExists(folder))
                return results;

            var prefix = folder + "/";
            var guids = AssetDatabase.FindAssets(string.Empty, new[] { folder });

            for (var i = 0; i < guids.Length; i++)
            {
                var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (string.IsNullOrEmpty(path) || !path.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                if (AssetDatabase.IsValidFolder(path))
                    continue;

                results.Add(path);
            }

            return results;
        }

        /// <summary>
        ///     Moves one asset, refusing if the destination is already occupied. Logs the GUID on success.
        /// </summary>
        public static bool TryMove(string source, string destination, string label, StringBuilder log)
        {
            if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            {
                log.AppendLine("  " + label + ": already at " + destination + "; nothing to do.");
                return true;
            }

            if (Exists(destination))
            {
                log.AppendLine("  REFUSED " + label + " " + source + " -> " + destination +
                               " : the destination already exists. Nothing was overwritten.");
                return false;
            }

            var targetFolder = Path.GetDirectoryName(destination)?.Replace('\\', '/');
            UmaFolderUtility.EnsureFolder(targetFolder);

            var guidBefore = AssetDatabase.AssetPathToGUID(source);
            var error = AssetDatabase.MoveAsset(source, destination);
            if (!string.IsNullOrEmpty(error))
            {
                log.AppendLine("  FAILED " + label + " " + source + " -> " + destination + " : " + error);
                return false;
            }

            var guidAfter = AssetDatabase.AssetPathToGUID(destination);
            if (!string.Equals(guidBefore, guidAfter, StringComparison.Ordinal))
            {
                log.AppendLine("  FAILED GUID CHANGED on " + label + ": " + guidBefore + " -> " + guidAfter +
                               " (every reference to this asset is now dangling)");
                return false;
            }

            TryMoveMetaSidecar(source, destination, log);
            log.AppendLine("  moved " + label + "  " + source + " -> " + destination + "  guid=" + guidAfter);
            return true;
        }

        private static void TryMoveMetaSidecar(string source, string destination, StringBuilder log)
        {
            var sourceMeta = source + ".meta";
            var destinationMeta = destination + ".meta";

            if (!File.Exists(sourceMeta) || File.Exists(destinationMeta))
                return;

            try
            {
                File.Move(sourceMeta, destinationMeta);
                log.AppendLine("        meta  " + sourceMeta + " -> " + destinationMeta);
            }
            catch (Exception exception)
            {
                log.AppendLine("        meta  NOT moved (" + exception.GetType().Name + ": " +
                               exception.Message + "); Unity regenerates it with the SAME guid on the next " +
                               "refresh, because the asset itself moved via AssetDatabase.MoveAsset.");
            }
        }
    }
}
#endif
