// Scope: deterministic ordering of save-restore candidates. A spawned squad member is always preferred
// over a population survivor; the survivor is a fallback for an existing save that enlisted one.
//
// Unity-free on purpose: the offline NUnit project links this file directly. Product code passes a Unit
// (or any source type) plus a selector, so the ordering rule is asserted without a scene.
using System;
using System.Collections.Generic;

namespace Zombera.Systems
{
    /// <summary>One possible target for a saved squad row, described without any UnityEngine type.</summary>
    public readonly struct SquadRestoreCandidate
    {
        public SquadRestoreCandidate(
            string name,
            SquadEnlistmentRole role,
            bool isSpawnedSquadMember,
            bool isPopulationSurvivor,
            bool isOfficer)
        {
            Name = name ?? string.Empty;
            Role = role;
            IsSpawnedSquadMember = isSpawnedSquadMember;
            IsPopulationSurvivor = isPopulationSurvivor;
            IsOfficer = isOfficer;
        }

        public string Name { get; }
        public SquadEnlistmentRole Role { get; }
        public bool IsSpawnedSquadMember { get; }
        public bool IsPopulationSurvivor { get; }
        public bool IsOfficer { get; }

        /// <summary>0 = a real squad member, 1 = a population-survivor fallback, 2 = not a candidate.</summary>
        public int Priority
        {
            get
            {
                if (Role == SquadEnlistmentRole.SquadMember || IsSpawnedSquadMember) return 0;
                if (Role == SquadEnlistmentRole.Survivor && IsPopulationSurvivor) return 1;

                return 2;
            }
        }

        public bool IsEligible => !IsOfficer && Priority < 2;
    }

    public readonly struct SquadRestoreAssignment<T>
    {
        public SquadRestoreAssignment(string savedUnitId, T item)
        {
            SavedUnitId = savedUnitId;
            Item = item;
        }

        public string SavedUnitId { get; }
        public T Item { get; }
    }

    public static class SquadRestoreCandidatePolicy
    {
        /// <summary>
        ///     Sorts eligible candidates by priority, then name ordinal, then role/flags so equal names still
        ///     produce a total order. Officers and non-squad roles are dropped.
        /// </summary>
        public static int Compare(in SquadRestoreCandidate a, in SquadRestoreCandidate b)
        {
            var priority = a.Priority.CompareTo(b.Priority);
            if (priority != 0) return priority;

            var name = string.CompareOrdinal(a.Name, b.Name);
            if (name != 0) return name;

            var role = ((int)a.Role).CompareTo((int)b.Role);
            if (role != 0) return role;

            var spawned = b.IsSpawnedSquadMember.CompareTo(a.IsSpawnedSquadMember);
            if (spawned != 0) return spawned;

            return b.IsPopulationSurvivor.CompareTo(a.IsPopulationSurvivor);
        }

        public static List<SquadRestoreCandidate> Order(IReadOnlyList<SquadRestoreCandidate> candidates)
        {
            return OrderEligible(candidates, static candidate => candidate);
        }

        /// <summary>Filters ineligible items and returns the survivors in the deterministic restore order.</summary>
        public static List<T> OrderEligible<T>(IEnumerable<T> items, Func<T, SquadRestoreCandidate> select)
        {
            var ordered = new List<T>();
            if (items == null || select == null) return ordered;

            foreach (var item in items)
            {
                if (ReferenceEquals(item, null)) continue;
                if (!select(item).IsEligible) continue;

                ordered.Add(item);
            }

            ordered.Sort((a, b) => Compare(select(a), select(b)));
            return ordered;
        }

        /// <summary>
        ///     Pairs saved ids with the highest-priority eligible items, one id per item. Blank ids are skipped,
        ///     so they cannot consume a candidate. The returned set is exactly the set that may be enlisted.
        /// </summary>
        public static List<SquadRestoreAssignment<T>> AssignSavedUnitIds<T>(
            IEnumerable<T> items,
            Func<T, SquadRestoreCandidate> select,
            IReadOnlyList<string> savedUnitIds)
        {
            var assignments = new List<SquadRestoreAssignment<T>>();
            if (savedUnitIds == null || savedUnitIds.Count == 0) return assignments;

            var ordered = OrderEligible(items, select);
            var used = 0;

            for (var i = 0; i < savedUnitIds.Count && used < ordered.Count; i++)
            {
                var savedUnitId = savedUnitIds[i];
                if (string.IsNullOrWhiteSpace(savedUnitId)) continue;

                assignments.Add(new SquadRestoreAssignment<T>(savedUnitId, ordered[used]));
                used++;
            }

            return assignments;
        }
    }
}
