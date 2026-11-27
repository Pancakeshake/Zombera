// Scope: decides which active unit owns a restored squad UnitId. The saved row ids, the preassigned
// row -> candidate map and the current ids all come in as plain data, so the offline suite links this file
// without a scene. The player is skipped in every mode; production already filters the player out of the
// restore candidate list, and the flag keeps that rule testable.
using System;
using System.Collections.Generic;

namespace Zombera.Systems
{
    /// <summary>One active unit, described without any UnityEngine type.</summary>
    public readonly struct SquadRestoreIdUnit<T>
    {
        public SquadRestoreIdUnit(T key, string currentUnitId, bool isPlayer = false)
        {
            Key = key;
            CurrentUnitId = currentUnitId;
            IsPlayer = isPlayer;
        }

        public T Key { get; }
        public string CurrentUnitId { get; }
        public bool IsPlayer { get; }
    }

    /// <summary>One saved squad row: its target key, plus the other units that must be re-identified.</summary>
    public readonly struct SquadRestoreIdDecision<T>
    {
        internal SquadRestoreIdDecision(
            string savedUnitId,
            bool hasTarget,
            T targetKey,
            IReadOnlyList<T> evictedKeys)
        {
            SavedUnitId = savedUnitId;
            HasTarget = hasTarget;
            TargetKey = targetKey;
            EvictedKeys = evictedKeys ?? Array.Empty<T>();
        }

        public string SavedUnitId { get; }
        public bool HasTarget { get; }
        public T TargetKey { get; }
        public IReadOnlyList<T> EvictedKeys { get; }
    }

    public static class SquadRestoreIdClaims<T>
    {
        /// <summary>
        ///     Resolves one decision per saved row, in save order. A row with a preassigned candidate targets
        ///     that candidate and evicts every other active unit holding the id. A row without one keeps the
        ///     first-holder fallback and evicts nobody.
        /// </summary>
        public static List<SquadRestoreIdDecision<T>> Resolve(
            IReadOnlyList<SquadRestoreIdUnit<T>> activeUnits,
            IReadOnlyList<string> savedRowIds,
            IReadOnlyDictionary<string, T> preassignedTargets)
        {
            var decisions = new List<SquadRestoreIdDecision<T>>();
            if (savedRowIds == null) return decisions;

            var units = activeUnits ?? Array.Empty<SquadRestoreIdUnit<T>>();
            var protectedTargets = BuildProtectedTargets(preassignedTargets);

            for (var i = 0; i < savedRowIds.Count; i++)
                decisions.Add(ResolveRow(units, savedRowIds[i], preassignedTargets, protectedTargets));

            return decisions;
        }

        private static SquadRestoreIdDecision<T> ResolveRow(
            IReadOnlyList<SquadRestoreIdUnit<T>> units,
            string savedUnitId,
            IReadOnlyDictionary<string, T> preassignedTargets,
            HashSet<T> protectedTargets)
        {
            if (string.IsNullOrWhiteSpace(savedUnitId))
                return new SquadRestoreIdDecision<T>(savedUnitId, false, default, Array.Empty<T>());

            if (preassignedTargets != null
                && preassignedTargets.TryGetValue(savedUnitId, out var preassigned)
                && !IsPlayer(units, preassigned))
            {
                return new SquadRestoreIdDecision<T>(
                    savedUnitId,
                    true,
                    preassigned,
                    CollectEvictedKeys(units, savedUnitId, preassigned, protectedTargets));
            }

            if (TryFindFirstHolder(units, savedUnitId, out var fallback))
                return new SquadRestoreIdDecision<T>(savedUnitId, true, fallback, Array.Empty<T>());

            return new SquadRestoreIdDecision<T>(savedUnitId, false, default, Array.Empty<T>());
        }

        private static HashSet<T> BuildProtectedTargets(IReadOnlyDictionary<string, T> preassignedTargets)
        {
            var protectedTargets = new HashSet<T>();
            if (preassignedTargets == null) return protectedTargets;

            foreach (var pair in preassignedTargets)
                protectedTargets.Add(pair.Value);

            return protectedTargets;
        }

        private static List<T> CollectEvictedKeys(
            IReadOnlyList<SquadRestoreIdUnit<T>> units,
            string savedUnitId,
            T targetKey,
            HashSet<T> protectedTargets)
        {
            var evicted = new List<T>();
            var comparer = EqualityComparer<T>.Default;

            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (unit.IsPlayer) continue;
                if (!string.Equals(unit.CurrentUnitId, savedUnitId, StringComparison.Ordinal)) continue;
                if (comparer.Equals(unit.Key, targetKey)) continue;
                if (protectedTargets.Contains(unit.Key)) continue;

                evicted.Add(unit.Key);
            }

            return evicted;
        }

        private static bool IsPlayer(IReadOnlyList<SquadRestoreIdUnit<T>> units, T key)
        {
            var comparer = EqualityComparer<T>.Default;

            for (var i = 0; i < units.Count; i++)
                if (comparer.Equals(units[i].Key, key)) return units[i].IsPlayer;

            return false;
        }

        private static bool TryFindFirstHolder(
            IReadOnlyList<SquadRestoreIdUnit<T>> units,
            string savedUnitId,
            out T key)
        {
            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (unit.IsPlayer) continue;
                if (string.IsNullOrWhiteSpace(savedUnitId)) continue;
                if (!string.Equals(unit.CurrentUnitId, savedUnitId, StringComparison.Ordinal)) continue;

                key = unit.Key;
                return true;
            }

            key = default;
            return false;
        }
    }
}
