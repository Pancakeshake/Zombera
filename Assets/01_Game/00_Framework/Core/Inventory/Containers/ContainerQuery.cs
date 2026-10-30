using System;
using System.Collections.Generic;

namespace Zombera.Inventory
{
    public static class ContainerQuery
    {
        public static int StoresNear(
            IContainerRegistry registry,
            in WorldPoint position,
            float radiusM,
            Func<ContainerCandidate, bool> filter,
            List<ContainerCandidate> results)
        {
            return StoresNear(
                registry,
                in position,
                radiusM,
                filter,
                results,
                new List<ContainerRecord>(16));
        }

        public static int StoresNear(
            IContainerRegistry registry,
            in WorldPoint position,
            float radiusM,
            Func<ContainerCandidate, bool> filter,
            List<ContainerCandidate> results,
            List<ContainerRecord> scratch)
        {
            if (registry == null || results == null)
            {
                return 0;
            }

            if (scratch == null)
            {
                scratch = new List<ContainerRecord>(16);
            }

            registry.CopyNear(in position, radiusM, scratch);
            results.Clear();
            for (var i = 0; i < scratch.Count; i++)
            {
                var record = scratch[i];
                var candidate = new ContainerCandidate(
                    record.Store,
                    record.ContainerId,
                    record.Kind,
                    record.Owner,
                    record.Position.DistanceTo(position));
                if (filter == null || filter(candidate))
                {
                    results.Add(candidate);
                }
            }

            Sort(results);
            return results.Count;
        }

        private static void Sort(List<ContainerCandidate> results)
        {
            for (var i = 1; i < results.Count; i++)
            {
                var item = results[i];
                var j = i - 1;
                while (j >= 0 && Compare(results[j], item) > 0)
                {
                    results[j + 1] = results[j];
                    j--;
                }

                results[j + 1] = item;
            }
        }

        private static int Compare(in ContainerCandidate left, in ContainerCandidate right)
        {
            var distance = left.DistanceM.CompareTo(right.DistanceM);
            return distance != 0
                ? distance
                : string.CompareOrdinal(left.ContainerId, right.ContainerId);
        }
    }
}
