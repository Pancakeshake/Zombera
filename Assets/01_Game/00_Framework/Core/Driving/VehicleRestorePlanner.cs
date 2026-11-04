// Decides what each saved car becomes in the current world: claim, rebuild, respawn, drop or keep unresolved.
using System;
using System.Collections.Generic;

namespace Zombera.Driving
{
    /// <summary>One world parked car as the planner sees it: stable instance name and its home point.</summary>
    public readonly struct ParkedCarRef
    {
        public readonly string Name;
        public readonly float HomeX;
        public readonly float HomeZ;

        public ParkedCarRef(string name, float homeX, float homeZ)
        {
            Name = name ?? string.Empty;
            HomeX = homeX;
            HomeZ = homeZ;
        }
    }

    public enum VehicleRestoreAction
    {
        ClaimParked = 0,
        SpawnFromModel = 1,
        Dropped = 2,
        Unresolved = 3
    }

    /// <summary>What the host should do with one saved entry, plus why the planner chose it.</summary>
    public sealed class VehicleRestoreDecision
    {
        public VehicleRestoreRecord Entry { get; }
        public VehicleRestoreAction Action { get; }
        public int ParkedIndex { get; }
        public bool Rebuilt { get; }
        public bool Respawned { get; }

        public VehicleRestoreDecision(
            VehicleRestoreRecord entry,
            VehicleRestoreAction action,
            int parkedIndex,
            bool rebuilt,
            bool respawned)
        {
            Entry = entry;
            Action = action;
            ParkedIndex = parkedIndex;
            Rebuilt = rebuilt;
            Respawned = respawned;
        }
    }

    /// <summary>One decision per entry plus the totals the host logs, and the entries kept unapplied.</summary>
    public sealed class VehicleRestorePlan
    {
        private readonly List<VehicleRestoreDecision> _decisions;
        private readonly List<VehicleRestoreRecord> _unresolved;

        public VehicleRestorePlan(
            List<VehicleRestoreDecision> decisions,
            List<VehicleRestoreRecord> unresolved)
        {
            _decisions = decisions ?? new List<VehicleRestoreDecision>();
            _unresolved = unresolved ?? new List<VehicleRestoreRecord>();

            for (var i = 0; i < _decisions.Count; i++)
            {
                var decision = _decisions[i];
                if (decision.Action is VehicleRestoreAction.ClaimParked or VehicleRestoreAction.SpawnFromModel)
                    RestoredCount++;
                if (decision.Rebuilt) RebuiltCount++;
                if (decision.Respawned) RespawnedCount++;
                if (decision.Action == VehicleRestoreAction.Dropped) DroppedCount++;
                if (decision.Action == VehicleRestoreAction.Unresolved) UnresolvedCount++;
            }
        }

        public IReadOnlyList<VehicleRestoreDecision> Decisions => _decisions;
        public IReadOnlyList<VehicleRestoreRecord> Unresolved => _unresolved;
        public int RestoredCount { get; }
        public int RebuiltCount { get; }
        public int RespawnedCount { get; }
        public int DroppedCount { get; }
        public int UnresolvedCount { get; }
    }

    /// <summary>
    ///     Pure planner for restoring saved cars. Rules are applied in order; a world parked car is claimed at
    ///     most once, and an entry captured in another world stays unresolved so it is never applied here.
    /// </summary>
    public static class VehicleRestorePlanner
    {
        public static VehicleRestorePlan Plan(
            IReadOnlyList<VehicleRestoreRecord> entries,
            int currentSeed,
            IReadOnlyList<ParkedCarRef> parkedCars,
            IReadOnlyCollection<string> knownModelKeys,
            float homeToleranceMeters)
        {
            var decisions = new List<VehicleRestoreDecision>(entries != null ? entries.Count : 0);
            var unresolved = new List<VehicleRestoreRecord>();
            if (entries == null || entries.Count == 0)
                return new VehicleRestorePlan(decisions, unresolved);

            var parked = parkedCars ?? Array.Empty<ParkedCarRef>();
            var claimed = new bool[parked.Count];
            var known = BuildKnownSet(knownModelKeys);
            var tolerance = homeToleranceMeters > 0f ? homeToleranceMeters : 0f;
            var toleranceSquared = tolerance * tolerance;

            for (var i = 0; i < entries.Count; i++)
                Decide(entries[i], currentSeed, parked, claimed, known, toleranceSquared, decisions, unresolved);

            return new VehicleRestorePlan(decisions, unresolved);
        }

        private static void Decide(
            VehicleRestoreRecord entry,
            int currentSeed,
            IReadOnlyList<ParkedCarRef> parked,
            bool[] claimed,
            HashSet<string> known,
            float toleranceSquared,
            List<VehicleRestoreDecision> decisions,
            List<VehicleRestoreRecord> unresolved)
        {
            if (entry == null) return;

            if (!SeedApplies(entry, currentSeed))
            {
                KeepUnresolved(entry, decisions, unresolved);
                return;
            }

            if (entry.IsParked)
            {
                DecideParked(entry, parked, claimed, known, toleranceSquared, decisions, unresolved);
                return;
            }

            if (string.Equals(entry.Kind, VehicleRestoreKinds.Traffic, StringComparison.Ordinal))
            {
                if (IsKnown(known, entry.ModelKey))
                {
                    decisions.Add(new VehicleRestoreDecision(
                        entry,
                        VehicleRestoreAction.SpawnFromModel,
                        -1,
                        false,
                        false));
                    return;
                }

                KeepUnresolved(entry, decisions, unresolved);
                return;
            }

            KeepUnresolved(entry, decisions, unresolved);
        }

        private static void DecideParked(
            VehicleRestoreRecord entry,
            IReadOnlyList<ParkedCarRef> parked,
            bool[] claimed,
            HashSet<string> known,
            float toleranceSquared,
            List<VehicleRestoreDecision> decisions,
            List<VehicleRestoreRecord> unresolved)
        {
            var name = entry.SourceName ?? string.Empty;
            var nearestUnclaimed = -1;
            var nearestClaimed = -1;
            var nearestUnclaimedSquared = float.PositiveInfinity;
            var nearestClaimedSquared = float.PositiveInfinity;
            var nameExists = false;

            for (var i = 0; i < parked.Count; i++)
            {
                if (!string.Equals(parked[i].Name, name, StringComparison.Ordinal)) continue;

                nameExists = true;
                var squared = HomeDistanceSquared(parked[i], entry.HomeX, entry.HomeZ);
                if (claimed[i])
                {
                    if (squared < nearestClaimedSquared)
                    {
                        nearestClaimedSquared = squared;
                        nearestClaimed = i;
                    }

                    continue;
                }

                if (squared >= nearestUnclaimedSquared) continue;

                nearestUnclaimedSquared = squared;
                nearestUnclaimed = i;
            }

            if (nearestUnclaimed >= 0)
            {
                claimed[nearestUnclaimed] = true;
                decisions.Add(new VehicleRestoreDecision(
                    entry,
                    VehicleRestoreAction.ClaimParked,
                    nearestUnclaimed,
                    nearestUnclaimedSquared > toleranceSquared,
                    false));
                return;
            }

            if (!nameExists && IsKnown(known, entry.ModelKey))
            {
                decisions.Add(new VehicleRestoreDecision(
                    entry,
                    VehicleRestoreAction.SpawnFromModel,
                    -1,
                    false,
                    true));
                return;
            }

            if (nameExists)
            {
                decisions.Add(new VehicleRestoreDecision(
                    entry,
                    VehicleRestoreAction.Dropped,
                    nearestClaimed,
                    false,
                    false));
                return;
            }

            KeepUnresolved(entry, decisions, unresolved);
        }

        /// <summary>Seed 0 on either side is unknown and applies; otherwise the entry's own world must match.</summary>
        private static bool SeedApplies(VehicleRestoreRecord entry, int currentSeed)
        {
            if (entry.WorldSeed == 0 || currentSeed == 0) return true;
            return entry.WorldSeed == currentSeed;
        }

        private static void KeepUnresolved(
            VehicleRestoreRecord entry,
            List<VehicleRestoreDecision> decisions,
            List<VehicleRestoreRecord> unresolved)
        {
            if (entry == null) return;

            decisions.Add(new VehicleRestoreDecision(entry, VehicleRestoreAction.Unresolved, -1, false, false));
            unresolved.Add(entry);
        }

        private static HashSet<string> BuildKnownSet(IReadOnlyCollection<string> knownModelKeys)
        {
            var known = new HashSet<string>(StringComparer.Ordinal);
            if (knownModelKeys == null) return known;

            foreach (var key in knownModelKeys)
            {
                if (!string.IsNullOrEmpty(key)) known.Add(key);
            }

            return known;
        }

        private static bool IsKnown(HashSet<string> known, string modelKey)
        {
            return !string.IsNullOrEmpty(modelKey) && known.Contains(modelKey);
        }

        private static float HomeDistanceSquared(in ParkedCarRef parked, float homeX, float homeZ)
        {
            var deltaX = parked.HomeX - homeX;
            var deltaZ = parked.HomeZ - homeZ;
            return (deltaX * deltaX) + (deltaZ * deltaZ);
        }
    }
}
