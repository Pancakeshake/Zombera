#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Trims <see cref="InteriorPropConfig"/> down to a single room type, clearing the fallback list so
    ///     no other room is dressed at all.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     CLEARING THE FALLBACK IS THE LOAD-BEARING PART. The generator resolves a room with no matching
    ///     entry to <c>fallbackProps</c>; leaving that list populated routes every unlisted room to Storage
    ///     clutter, so trimming <c>roomEntries</c> alone would strip nothing at all.
    ///     </para>
    ///     <para>
    ///     DONE THROUGH THE API, NOT BY EDITING YAML. The shipped asset is ~774 KB of serialized prop
    ///     lists; rewriting it by hand risks a silently corrupt asset, and re-serializing through
    ///     <see cref="EditorUtility.SetDirty"/> + <c>SaveAssets</c> keeps every remaining prefab reference
    ///     intact by construction.
    ///     </para>
    ///     <para>
    ///     ALSO THE GUARD against <see cref="InteriorPropConfigPopulateTool"/>, which rebuilds
    ///     <c>roomEntries</c> for every mapped room type and would silently restore the rooms this removes.
    ///     Re-running this after that tool is cheaper than editing it.
    ///     </para>
    /// </remarks>
    public static class InteriorPropConfigRoomFilter
    {
        private const string AssetPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Props/InteriorPropConfig.asset";

        /// <summary>Menu entry: keeps only Bathroom props in the shipped config.</summary>
        [MenuItem("Tools/Build/Mod Kits/Prop Tables/Keep Only Bathroom Props", priority = -498)]
        private static void TrimFromMenu()
        {
            if (EditorJobQueue.TryBeginImmediate("keep only bathroom props", Run, out var error))
                return;

            EditorUtility.DisplayDialog("Keep Only Bathroom Props", "Refused: " + error, "OK");
        }

        /// <summary>Queues the trim. Returns the queueing error, or null when accepted.</summary>
        public static string Queue()
        {
            return EditorJobQueue.TryBegin("keep only bathroom props", Run, out var error) ? null : error;
        }

        /// <summary>
        ///     The job body. Queued rather than run inline because re-serializing the ~774 KB asset plus
        ///     <c>SaveAssets</c> exceeds the Pipeline's 30 s main-thread limit, and an inline call is then
        ///     abandoned by the client mid-save with nothing persisted.
        /// </summary>
        public static EditorJobResult Run()
        {
            var summary = Trim(RoomType.Bathroom);

            if (summary.StartsWith("No InteriorPropConfig", StringComparison.Ordinal))
                return EditorJobResult.Failure(summary);

            return EditorJobResult.Success(summary);
        }

        /// <summary>
        ///     Keeps only <paramref name="keep"/>, drops the fallback list entirely, and returns a summary.
        /// </summary>
        public static string Trim(RoomType keep)
        {
            var config = AssetDatabase.LoadAssetAtPath<InteriorPropConfig>(AssetPath);
            if (config == null)
                return "No InteriorPropConfig at " + AssetPath;

            var before = config.roomEntries?.Length ?? 0;
            var kept = new List<RoomPropEntry>(before);
            var dropped = new List<string>(before);

            if (config.roomEntries != null)
            {
                foreach (var entry in config.roomEntries)
                {
                    if (entry.roomType == keep)
                        kept.Add(entry);
                    else
                        dropped.Add(entry.roomType + $" ({entry.props?.Length ?? 0} props)");
                }
            }

            var fallbackBefore = config.fallbackProps?.Length ?? 0;

            Undo.RecordObject(config, "Keep Only Bathroom Props");
            config.roomEntries = kept.ToArray();
            config.fallbackProps = Array.Empty<PropPlacement>();
            config.fallbackSpawnAttempts = 0;
            EditorUtility.SetDirty(config);
            AssetDatabase.SaveAssets();

            var sb = new StringBuilder();
            sb.AppendLine($"Kept '{keep}': {kept.Count} entry ({(kept.Count > 0 ? (kept[0].props?.Length ?? 0) : 0)} props, " +
                          $"{(kept.Count > 0 ? kept[0].spawnAttempts : 0)} spawn attempts).");
            sb.AppendLine($"Dropped {dropped.Count} room entries:");
            foreach (var d in dropped)
                sb.AppendLine("  - " + d);
            sb.AppendLine($"Fallback props: {fallbackBefore} -> 0, spawnAttempts -> 0.");

            var summary = sb.ToString();
            Debug.Log("[InteriorPropConfigRoomFilter]\n" + summary);
            return summary;
        }
    }
}
#endif
