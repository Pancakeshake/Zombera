// Turns a build site's / station's missing materials into haul jobs. Called by Base Building and
// Crafting later; P5 proves the arithmetic and the spec shape with tests only.
using System;
using System.Collections.Generic;
using Zombera.Inventory;

namespace Zombera.Jobs.Handlers
{
    public readonly struct HaulRequirement
    {
        public HaulRequirement(string defId, int quantity, float unitWeightKg)
        {
            DefId = defId ?? string.Empty;
            Quantity = quantity;
            UnitWeightKg = unitWeightKg;
        }

        public string DefId { get; }

        public int Quantity { get; }

        public float UnitWeightKg { get; }
    }

    public static class HaulDemand
    {
        // One worker slot per 25 kg of shortfall, capped so a big delivery still spreads over the squad.
        public const float KilogramsPerWorker = 25f;
        public const int MaxWorkersPerJob = 3;
        public const float ArrivalRadius = 1.5f;

        public static int WorkersFor(int shortfallQuantity, float unitWeightKg)
        {
            if (shortfallQuantity <= 0)
            {
                return 0;
            }

            if (unitWeightKg <= 0f)
            {
                return 1;
            }

            var kilograms = shortfallQuantity * unitWeightKg;
            var workers = (int)Math.Ceiling(kilograms / KilogramsPerWorker);
            if (workers < 1)
            {
                return 1;
            }

            return workers > MaxWorkersPerJob ? MaxWorkersPerJob : workers;
        }

        public static bool TryBuild(
            in HaulRequirement requirement,
            IItemStore siteStore,
            JobVec2 sitePosition,
            string sourceStoreKey,
            string destinationStoreKey,
            string filterTag,
            int priorityBias,
            out JobSpec spec)
        {
            spec = default;
            if (siteStore == null || string.IsNullOrEmpty(requirement.DefId) || requirement.Quantity <= 0)
            {
                return false;
            }

            // The site store is the consumer: count every stack, regardless of who reserved what elsewhere.
            siteStore.ReservationViewOwnerKey = 0L;
            var shortfall = requirement.Quantity - siteStore.Count(requirement.DefId);
            if (shortfall <= 0)
            {
                return false;
            }

            var workers = WorkersFor(shortfall, requirement.UnitWeightKg);
            spec = HaulJobArgs.CreateJob(
                requirement.DefId,
                shortfall,
                sitePosition,
                ArrivalRadius,
                sourceStoreKey,
                destinationStoreKey,
                filterTag,
                workers,
                priorityBias);
            return true;
        }

        // One spec per requirement that is actually short; returns how many were written.
        public static int BuildAll(
            IReadOnlyList<HaulRequirement> requirements,
            IItemStore siteStore,
            JobVec2 sitePosition,
            string sourceStoreKey,
            string destinationStoreKey,
            string filterTag,
            int priorityBias,
            JobSpec[] output)
        {
            if (requirements == null || output == null || output.Length == 0)
            {
                return 0;
            }

            var written = 0;
            for (var i = 0; i < requirements.Count && written < output.Length; i++)
            {
                var requirement = requirements[i];
                if (TryBuild(
                        in requirement,
                        siteStore,
                        sitePosition,
                        sourceStoreKey,
                        destinationStoreKey,
                        filterTag,
                        priorityBias,
                        out var spec))
                {
                    output[written++] = spec;
                }
            }

            return written;
        }
    }
}
