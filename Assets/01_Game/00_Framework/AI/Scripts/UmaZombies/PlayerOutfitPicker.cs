#region

using System;
using System.Collections.Generic;

#endregion

namespace Zombera.AI
{
    /// <summary>
    ///     Pure selection rules for the outfit a player spawns in: at most one shipped wardrobe recipe per
    ///     wardrobe slot, filtered by race, deterministic from a seed.
    /// </summary>
    /// <remarks>
    ///     PURE AND DETERMINISTIC. No Unity object is touched and no global RNG is consumed; the only randomness
    ///     is a <see cref="System.Random" /> seeded through FNV-1a from the caller's seed plus a fixed group
    ///     name, so the same pool, race and seed always produce the same outfit. <c>string.GetHashCode</c> is
    ///     never used because it is randomised per process.
    ///
    ///     CHEST, LEGS AND FEET ARE ALWAYS PICKED WHEN AVAILABLE. Helmet and the back item (the group that holds
    ///     Cape and Shoulders, where the backpack lives) each have a 50% chance. A backpack and its straps must
    ///     never be worn together: two recipes in different wardrobe slots can add the same UMA slots, which
    ///     would draw the harness twice.
    ///
    ///     Candidates are chosen with one-pass reservoir sampling, so only one item per group is ever
    ///     considered "picked" and no per-slot candidate buffer is allocated on the spawn path. Only recipes on
    ///     the player-start allow list are candidates.
    /// </remarks>
    public static class PlayerOutfitPicker
    {
        private const uint FnvOffsetBasis = 2166136261u;
        private const uint FnvPrime = 16777619u;
        private const int OptionalChancePercent = 50;

        /// <summary>Slots that are always filled when the pool has a compatible recipe.</summary>
        private static readonly string[][] RequiredGroups =
        {
            new[] { "Chest" },
            new[] { "Legs" },
            new[] { "Feet" }
        };

        /// <summary>The optional head group.</summary>
        private static readonly string[] HelmetSlots = { "Helmet" };

        /// <summary>The optional back group: the backpack lives in Cape, its straps in Shoulders.</summary>
        private static readonly string[] BackSlots = { "Cape", "Shoulders", "Back" };

        /// <summary>Picks into <paramref name="output" /> and returns how many items were chosen.</summary>
        public static int Pick(
            IReadOnlyList<PlayerOutfitPoolEntry> entries,
            string raceName,
            int seed,
            List<PlayerOutfitPoolEntry> output)
        {
            return Pick(entries, raceName, seed, output, null);
        }

        /// <summary>
        ///     Picks into <paramref name="output" /> while skipping any slot in <paramref name="occupiedSlots" />
        ///     (a saved appearance or character-creator choice wins over the random outfit). Returns the count.
        /// </summary>
        public static int Pick(
            IReadOnlyList<PlayerOutfitPoolEntry> entries,
            string raceName,
            int seed,
            List<PlayerOutfitPoolEntry> output,
            ICollection<string> occupiedSlots)
        {
            if (output == null) return 0;

            output.Clear();
            if (entries == null || entries.Count == 0) return 0;

            for (var i = 0; i < RequiredGroups.Length; i++)
                PickOne(entries, raceName, seed, output, occupiedSlots, RequiredGroups[i][0], RequiredGroups[i]);

            if (Roll(seed, "Helmet", OptionalChancePercent))
                PickOne(entries, raceName, seed, output, occupiedSlots, "Helmet", HelmetSlots);

            if (Roll(seed, "Back", OptionalChancePercent))
                PickOne(entries, raceName, seed, output, occupiedSlots, "Back", BackSlots);

            RemovePairConflicts(output);
            return output.Count;
        }

        /// <summary>
        ///     FNV-1a mix of a seed and a string. Public so the spawner can derive one seed from the world and
        ///     the unit id without duplicating the hash.
        /// </summary>
        public static int MixSeed(int seed, string text)
        {
            unchecked
            {
                var hash = FnvOffsetBasis;
                hash = (hash ^ (uint)seed) * FnvPrime;

                if (text != null)
                    for (var i = 0; i < text.Length; i++)
                        hash = (hash ^ text[i]) * FnvPrime;

                return (int)hash;
            }
        }

        private static void PickOne(
            IReadOnlyList<PlayerOutfitPoolEntry> entries,
            string raceName,
            int seed,
            List<PlayerOutfitPoolEntry> output,
            ICollection<string> occupiedSlots,
            string groupName,
            string[] slots)
        {
            var random = new System.Random(DeriveSeed(seed, groupName));
            var seen = 0;
            var picked = -1;

            for (var i = 0; i < entries.Count; i++)
            {
                if (!IsCandidate(entries[i], raceName, output, occupiedSlots, slots)) continue;

                // Reservoir sampling: one pass, uniform, and no candidate list to allocate.
                seen++;
                if (random.Next(seen) == 0) picked = i;
            }

            if (picked >= 0) output.Add(entries[picked]);
        }

        private static bool IsCandidate(
            PlayerOutfitPoolEntry entry,
            string raceName,
            List<PlayerOutfitPoolEntry> output,
            ICollection<string> occupiedSlots,
            string[] slots)
        {
            if (entry == null || string.IsNullOrEmpty(entry.recipeName)) return false;
            if (!WardrobeRecipeRules.IsAllowedForPlayerStart(entry.recipeName)) return false;
            if (!SlotIn(entry.wardrobeSlot, slots)) return false;
            if (!RaceMatches(entry, raceName)) return false;
            if (IsOccupied(entry.wardrobeSlot, occupiedSlots)) return false;
            if (IsAlreadyWorn(entry, output)) return false;

            return !PairBlocked(entry, output);
        }

        private static bool SlotIn(string slot, string[] slots)
        {
            if (string.IsNullOrEmpty(slot)) return false;

            for (var i = 0; i < slots.Length; i++)
                if (string.Equals(slot, slots[i], StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        private static bool RaceMatches(PlayerOutfitPoolEntry entry, string raceName)
        {
            // UMA treats an empty compatibleRaces list as "no restriction".
            if (entry.races == null || entry.races.Length == 0) return true;
            if (string.IsNullOrEmpty(raceName)) return true;

            for (var i = 0; i < entry.races.Length; i++)
                if (string.Equals(entry.races[i], raceName, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        private static bool IsOccupied(string slot, ICollection<string> occupiedSlots)
        {
            if (occupiedSlots == null || occupiedSlots.Count == 0) return false;

            foreach (var occupied in occupiedSlots)
                if (string.Equals(occupied, slot, StringComparison.OrdinalIgnoreCase))
                    return true;

            return false;
        }

        private static bool IsAlreadyWorn(PlayerOutfitPoolEntry entry, List<PlayerOutfitPoolEntry> output)
        {
            for (var i = 0; i < output.Count; i++)
            {
                if (string.Equals(output[i].wardrobeSlot, entry.wardrobeSlot, StringComparison.OrdinalIgnoreCase))
                    return true;
                if (string.Equals(output[i].recipeName, entry.recipeName, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static bool PairBlocked(PlayerOutfitPoolEntry entry, List<PlayerOutfitPoolEntry> output)
        {
            for (var i = 0; i < output.Count; i++)
                if (PairConflicts(entry.recipeName, output[i].recipeName))
                    return true;

            return false;
        }

        /// <summary>A backpack includes its straps, so the two must never be selected together.</summary>
        private static bool PairConflicts(string left, string right)
        {
            return (IsBackpack(left) && IsStraps(right)) || (IsStraps(left) && IsBackpack(right));
        }

        private static bool IsStraps(string recipeName)
        {
            return !string.IsNullOrEmpty(recipeName) &&
                   recipeName.StartsWith("Backpack_Straps", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsBackpack(string recipeName)
        {
            return !string.IsNullOrEmpty(recipeName) &&
                   recipeName.StartsWith("Backpack", StringComparison.OrdinalIgnoreCase) &&
                   !IsStraps(recipeName);
        }

        private static void RemovePairConflicts(List<PlayerOutfitPoolEntry> output)
        {
            // At most one conflict can survive (the back group), but loop so the rule holds for any pool.
            var changed = true;
            while (changed)
            {
                changed = false;
                for (var i = 0; i < output.Count; i++)
                {
                    var partner = FindConflictPartner(output, i);
                    if (partner < 0) continue;

                    output.RemoveAt(IsStraps(output[i].recipeName) ? i : partner);
                    changed = true;
                    break;
                }
            }
        }

        private static int FindConflictPartner(List<PlayerOutfitPoolEntry> output, int index)
        {
            for (var i = 0; i < output.Count; i++)
            {
                if (i == index) continue;
                if (PairConflicts(output[index].recipeName, output[i].recipeName)) return i;
            }

            return -1;
        }

        private static bool Roll(int seed, string groupName, int percent)
        {
            if (percent <= 0) return false;
            if (percent >= 100) return true;

            return new System.Random(DeriveSeed(seed, groupName)).Next(100) < percent;
        }

        private static int DeriveSeed(int seed, string groupName)
        {
            return MixSeed(seed, groupName);
        }
    }
}
