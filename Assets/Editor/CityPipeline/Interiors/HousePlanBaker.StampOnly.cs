// Stamp-only half of HousePlanBaker: refreshes the freshness stamp on every already-baked plan without baking,
// relinking, or writing a source prefab or chunk. The whole pass refuses unless every source has a current,
// chunked plan, so a partial stamp can never hide a bake that never ran. Assets written: plan assets only.

#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using Zombera.World.City.Interiors;

namespace Zombera.World.City.Editor.Interiors
{
    public static partial class HousePlanBaker
    {
        /// <summary>
        ///     Re-stamps every source's plan from its current dependency hash without re-baking. Refuses the whole
        ///     pass - writing nothing - when a source has no plan, no chunks, or a plan from another BakerVersion.
        /// </summary>
        public static string StampFreshnessOnly()
        {
            var sources = CollectPrefabPaths();
            var plans = new List<HousePlanAsset>(sources.Count);
            var refused = CollectStampRefusals(sources, plans);
            if (refused.Count > 0) return "REFUSED (nothing written): " + FormatRefusals(refused);

            var unchanged = StampLoadedPlans(sources, plans);
            return "stamped=" + sources.Count + "/" + sources.Count + " unchanged=" + unchanged;
        }

        private static List<KeyValuePair<string, string>> CollectStampRefusals(
            List<string> sources, List<HousePlanAsset> plans)
        {
            var refused = new List<KeyValuePair<string, string>>();
            for (var i = 0; i < sources.Count; i++)
            {
                var plan = AssetDatabase.LoadAssetAtPath<HousePlanAsset>(ResolvePlanAssetPath(sources[i]));
                var reason = StampRefusal(plan);
                if (reason != null) refused.Add(new KeyValuePair<string, string>(sources[i], reason));
                plans.Add(plan);
            }

            return refused;
        }

        private static string StampRefusal(HousePlanAsset plan)
        {
            if (plan == null) return "no plan";
            if (!HasChunks(plan)) return "no chunks";
            if (plan.BakerVersion != BakerVersion)
                return "baker version " + plan.BakerVersion + "->" + BakerVersion;
            return null;
        }

        private static int StampLoadedPlans(List<string> sources, List<HousePlanAsset> plans)
        {
            var unchanged = 0;
            for (var i = 0; i < sources.Count; i++)
            {
                var hash = ComputeSourceHash(sources[i]);
                if (string.Equals(plans[i].SourceHash, hash, StringComparison.Ordinal)) unchanged++;
                plans[i].EditorSetFreshness(hash, BakerVersion);
                EditorUtility.SetDirty(plans[i]);
                AssetDatabase.SaveAssetIfDirty(plans[i]);
            }

            return unchanged;
        }

        private static string FormatRefusals(List<KeyValuePair<string, string>> refused)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < refused.Count; i++)
            {
                if (i > 0) builder.Append("; ");
                builder.Append(refused[i].Key).Append(": ").Append(refused[i].Value);
            }

            return builder.ToString();
        }
    }
}
#endif
