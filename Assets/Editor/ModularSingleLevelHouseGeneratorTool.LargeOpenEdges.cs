#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.Editor
{
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        /// <summary>Lab-only hook: a level's open-edge pairs, null in production.</summary>
        private static Func<GenerationPlan, int, List<(Vector2Int owned, Vector2Int outside)>> LabOpenEdgesOverride;

        /// <summary>Per-type dispatcher for no-wall ring/cut edges. Default is none.</summary>
        private static List<(Vector2Int owned, Vector2Int outside)> LargeOpenEdges(GenerationPlan plan,
            ResidentialHouseTemplate template, int level)
        {
            var overridden = LabOpenEdgesOverride?.Invoke(plan, level);
            if (overridden != null)
                return overridden;
            if (UsesHardwareStoreProgram(template))
                return HardwareStoreOpenEdges(); // hardware-store dispatch
            // <chat> dispatch
            return new List<(Vector2Int owned, Vector2Int outside)>();
        }

        /// <summary>Lab-only hook: a level's room loot tags, null in production.</summary>
        private static Func<int, Dictionary<int, string>> LabLootTagsOverride;

        private static readonly HashSet<string> AllowedLootTags = new(StringComparer.Ordinal)
        {
            "industrial", "crafting", "high-value", "medical"
        };

        /// <summary>Per-type dispatcher for room loot tags. Default is none; unknown values are dropped here.</summary>
        private static Dictionary<int, string> LargeRoomLootTags(GenerationContext context, int level,
            List<RoomRegion> rooms)
        {
            var overridden = LabLootTagsOverride?.Invoke(level);
            if (overridden == null)
            {
                if (UsesFactoryProgram(context?.ActiveTemplate)) // factory dispatch
                    return FactoryLootTags(level);
                if (UsesBankProgram(context?.ActiveTemplate)) return BankLootTags(rooms, level); // bank dispatch
                if (UsesGunStoreProgram(context?.ActiveTemplate))
                    return GunStoreLootTags(rooms); // gun-store dispatch
                if (UsesHardwareStoreProgram(context?.ActiveTemplate))
                    return HardwareStoreLootTags(rooms); // hardware-store dispatch
                // <chat> dispatch
                return new Dictionary<int, string>();
            }

            var tags = new Dictionary<int, string>();
            foreach (var pair in overridden)
            {
                if (rooms == null || pair.Key < 0 || pair.Key >= rooms.Count)
                {
                    Debug.LogWarning("[Large] dropped L" + level + " loot tag for room " + pair.Key +
                                     ": no such room.");
                    continue;
                }

                if (pair.Value == null || !AllowedLootTags.Contains(pair.Value))
                {
                    Debug.LogWarning("[Large] dropped L" + level + " loot tag '" + pair.Value + "' for room " +
                                     pair.Key + ": unknown tag.");
                    continue;
                }

                tags[pair.Key] = pair.Value;
            }

            return tags;
        }
    }
}
#endif
