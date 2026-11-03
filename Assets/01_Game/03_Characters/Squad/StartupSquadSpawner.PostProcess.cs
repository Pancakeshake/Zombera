#region

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Zombera.Core.Population;
using Zombera.Systems;

#endregion

namespace Zombera.Characters
{
    public sealed partial class StartupSquadSpawner
    {
        // ── Visual Variants ───────────────────────────────────────────

        private static void ApplyRandomizedVisualVariantsToStartupSquad(List<Unit> squadUnits, bool enabled)
        {
            if (!enabled || squadUnits == null) return;

            foreach (var squadUnit in squadUnits) ApplyRandomizedVisualVariant(squadUnit);
        }

        private static void ApplyRandomizedVisualVariant(Unit unit)
        {
            if (unit == null) return;

                var visualSpawner = unit.GetComponent<NpcAppearanceVariantSpawner>();
                if (visualSpawner == null) visualSpawner = unit.gameObject.AddComponent<NpcAppearanceVariantSpawner>();
            visualSpawner.ApplyRandomAppearanceNow(true);
            ForceEnableRenderers(unit.gameObject);
        }

        private static void DisableRenderers(GameObject root)
        {
            if (root == null) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (r == null) continue;

                if (r.enabled) r.enabled = false;
            }
        }

        private static void ForceEnableRenderers(GameObject root)
        {
            if (root == null) return;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            foreach (var r in renderers)
            {
                if (r == null) continue;

                if (!r.enabled) r.enabled = true;
            }

            var skinned = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var s in skinned)
            {
                if (s == null) continue;

                // Helps prevent skinned meshes from being culled incorrectly during initial spawn.
                if (!s.updateWhenOffscreen) s.updateWhenOffscreen = true;
            }
        }

        // ── Skill Tiers ───────────────────────────────────────────────

        private static void ApplyStartupSquadSkillTiers(Unit playerUnit, List<Unit> squadUnits, int[] tiers,
            int[] defaultTiers)
        {
            if (playerUnit == null) return;

            // PLAN.md §9: the player starts at 1 in every stat; roster tiers apply to squad members only.
            ApplyUniformSkillTier(playerUnit, UnitStats.MinSkillLevel);
            var rosterIndex = 1;

            if (squadUnits == null) return;

            foreach (var unit in squadUnits.Where(unit => unit != null))
            {
                var rosterTier = ResolveStartupSkillTierForRosterIndex(rosterIndex, tiers, defaultTiers);
                ApplyUniformSkillTier(unit, Mathf.Min(rosterTier, PersonSkills.MaxSpecialtyLevel));
                rosterIndex++;
            }
        }

        private static int ResolveStartupSkillTierForRosterIndex(int rosterIndex, int[] tiers, int[] defaultTiers)
        {
            var resolved = tiers;
            if (resolved == null || resolved.Length == 0) resolved = defaultTiers;

            if (resolved == null || resolved.Length == 0) return UnitStats.MinSkillLevel;

            var safeIndex = Mathf.Clamp(rosterIndex, 0, resolved.Length - 1);
            var rawTier = resolved[safeIndex];
            return Mathf.Clamp(rawTier, UnitStats.MinSkillLevel, UnitStats.MaxSkillLevel);
        }

        /// <summary>
        ///     Applies a uniform starting tier to every trainable stat on a freshly spawned unit.
        /// </summary>
        /// <remarks>
        ///     Iterates <see cref="UnitStatCatalog.TrainableStatKeys" />, which spans BOTH tiers. The
        ///     previous implementation looped <c>Enum.GetValues(typeof(UnitSkillType))</c>; after the
        ///     tier split that would have quietly stopped covering the five attributes, so spawn tiers
        ///     would have applied to skills only and every squad member would have started at level 1
        ///     in Strength, Agility, Constitution, Endurance and Perception regardless of config.
        /// </remarks>
        private static void ApplyUniformSkillTier(Unit unit, int tier)
        {
            if (unit == null || unit.Stats == null) return;

            var clampedTier = Mathf.Clamp(tier, UnitStats.MinSkillLevel, UnitStats.MaxSkillLevel);
            var stats = unit.Stats;
            var keys = UnitStatCatalog.TrainableStatKeys;
            for (var i = 0; i < keys.Length; i++)
            {
                // A speciality starts at 1; a tier-40 start would stack speciality 40 on base 40.
                if (UnitStatCatalog.HasBase(keys[i])) continue;

                stats.SetStat(keys[i], clampedTier);
            }

            unit.Health?.ResetHealthToMax();
        }
    }
}
