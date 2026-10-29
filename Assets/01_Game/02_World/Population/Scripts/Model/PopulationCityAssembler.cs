using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Groups a flat exported house list into cities without needing the road network. Every house joins the
    ///     named settlement whose rectangle - padded by <see cref="SettlementEdgePaddingMeters" /> - contains it,
    ///     nearest centre breaking a tie. A house outside every padded rectangle then attaches to the site whose
    ///     rectangle edge is nearest when it is within <see cref="PopulationCityAssemblerOptions.StrayAttachMaxMeters" />;
    ///     only houses past that limit form a 150 m single-link cluster, and a cluster whose centroid still sits
    ///     within the padding of a settlement merges into it. A city's centre is the house-weighted centroid and
    ///     its half-extents come from the house bounding box, which is the same rule the offline city grouping
    ///     used for its bounds. Unity-free on purpose: popsim2d links this file and so does Zombera.World.
    /// </summary>
    public static partial class PopulationCityAssembler
    {
        /// <summary>Two houses up to this far apart join the same city through single-link clustering.</summary>
        public const float ClusterMeters = 150f;

        /// <summary>A city smaller than this square is padded to it, so a tiny settlement still gets a grid.</summary>
        public const float MinimumHalfExtentMeters = 50f;

        /// <summary>
        ///     Radius a settlement rectangle is grown by before a house outside it is still counted as that
        ///     city's. Measured live (seed 1): the widest row of houses lying outside a named settlement was
        ///     7.4 m out, so 25 m covers it with a wide margin without reaching a neighbouring city.
        /// </summary>
        public const float SettlementEdgePaddingMeters = 25f;

        /// <summary>
        ///     Assigns every house to a city and rewrites <see cref="HouseRecord.SettlementId" />. Named sites
        ///     are kept in their input order; clusters are ordered by house count (largest first) then by id, so
        ///     the output is deterministic for the same input. Houses outside every padded rectangle attach to the
        ///     nearest site within <see cref="PopulationCityAssemblerOptions.StrayAttachMaxMeters" />; the ones past
        ///     that limit still cluster and are returned in the report. Pass null options for the documented defaults.
        /// </summary>
        public static StrayReport Assign(List<SettlementRecord> settlements, List<HouseRecord> houses,
            PopulationCityAssemblerOptions options = null)
        {
            if (settlements == null) throw new ArgumentNullException(nameof(settlements));
            if (houses == null) throw new ArgumentNullException(nameof(houses));
            var limit = options == null
                ? PopulationCityAssemblerOptions.DefaultStrayAttachMaxMeters
                : options.StrayAttachMaxMeters;
            if (limit < 0f || float.IsNaN(limit)) limit = 0f;
            var strays = new StrayReport { AttachMaxMeters = limit };
            if (houses.Count == 0)
            {
                settlements.Clear();
                return strays;
            }

            // Generation draws one RNG stream per house, so a scene scan that returns houses in a different
            // order would regenerate different records and no saved delta could apply to them. Sort by world
            // position first (stable across sessions), then by the stable key for exact overlaps - never by the
            // live registration-order Id.
            houses.Sort(CompareHouses);
            var cityIds = new string[houses.Count];
            var clustered = AssignBySettlementRect(settlements, houses, cityIds);
            strays = AttachStrays(settlements, houses, clustered, cityIds, limit);
            AssignSpatialClusters(houses, clustered, cityIds);
            MergeClustersWithinPadding(settlements, houses, clustered, cityIds);
            RebuildSettlements(settlements, houses, cityIds);
            for (var i = 0; i < houses.Count; i++)
            {
                var house = houses[i];
                house.SettlementId = cityIds[i];
                houses[i] = house;
            }

            return strays;
        }

        /// <summary>
        ///     Assigns every house contained by a named settlement's padded rectangle, choosing the nearest centre
        ///     when several rectangles overlap. Returns the indices that no rectangle covers, in sorted house order.
        /// </summary>
        private static List<int> AssignBySettlementRect(List<SettlementRecord> settlements, List<HouseRecord> houses,
            string[] cityIds)
        {
            var clustered = new List<int>(houses.Count);
            for (var i = 0; i < houses.Count; i++)
            {
                var settlement = NearestContainingSettlement(settlements, houses[i].X, houses[i].Z);
                if (settlement < 0) clustered.Add(i);
                else cityIds[i] = settlements[settlement].Id;
            }

            return clustered;
        }

        /// <summary>Index of the padded settlement rectangle containing the point, nearest centre first.</summary>
        private static int NearestContainingSettlement(List<SettlementRecord> settlements, float x, float z)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            for (var i = 0; i < settlements.Count; i++)
            {
                var settlement = settlements[i];
                if (!settlement.Named) continue;
                if (!ContainsPadded(settlement, x, z)) continue;
                var dx = x - settlement.CenterX;
                var dz = z - settlement.CenterZ;
                var distance = dx * dx + dz * dz;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = i;
            }

            return best;
        }

        private static bool ContainsPadded(in SettlementRecord settlement, float x, float z)
        {
            // The read API's ordinal lookup answers the same question, so it owns the single implementation.
            return CityOutbreakLookup.ContainsPadded(settlement, x, z);
        }

        private static float DistanceToRect(in SettlementRecord settlement, float x, float z)
        {
            var dx = MathF.Max(0f, MathF.Abs(x - settlement.CenterX) - settlement.HalfExtentX);
            var dz = MathF.Max(0f, MathF.Abs(z - settlement.CenterZ) - settlement.HalfExtentZ);
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        private static int CompareHouses(HouseRecord a, HouseRecord b)
        {
            var byX = a.X.CompareTo(b.X);
            if (byX != 0) return byX;
            var byZ = a.Z.CompareTo(b.Z);
            if (byZ != 0) return byZ;
            var byYaw = a.YawDegrees.CompareTo(b.YawDegrees);
            if (byYaw != 0) return byYaw;
            var byArchetype = string.CompareOrdinal(a.Archetype, b.Archetype);
            if (byArchetype != 0) return byArchetype;
            // Position + archetype is the identity: the live HouseRecord.Id is a registration-order counter, so
            // using it here would reorder two coincident lots when the house registry scans in another order.
            return HouseStableKeys.Compare(a, b);
        }

        private static bool IsNamed(List<SettlementRecord> settlements, string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            for (var i = 0; i < settlements.Count; i++)
                if (settlements[i].Named && string.Equals(settlements[i].Id, id, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>
        ///     A cluster left over from houses outside every padded rectangle can still wrap around a settlement and
        ///     end up centred inside its padding. Such a cluster is an edge fragment of that settlement, not a city
        ///     of its own, so it is folded back into the nearest settlement whose padded rectangle reaches its
        ///     centroid.
        /// </summary>
        private static void MergeClustersWithinPadding(List<SettlementRecord> settlements, List<HouseRecord> houses,
            List<int> clustered, string[] cityIds)
        {
            if (clustered.Count == 0 || settlements.Count == 0) return;
            var membersById = new Dictionary<string, List<int>>(8);
            var order = new List<string>(8);
            for (var c = 0; c < clustered.Count; c++)
            {
                var index = clustered[c];
                var id = cityIds[index];
                if (id == null) continue;
                if (!membersById.TryGetValue(id, out var members))
                {
                    members = new List<int>(4);
                    membersById[id] = members;
                    order.Add(id);
                }

                members.Add(index);
            }

            for (var i = 0; i < order.Count; i++)
            {
                var members = membersById[order[i]];
                var target = FindMergeTarget(settlements, houses, members);
                if (target < 0) continue;
                for (var m = 0; m < members.Count; m++) cityIds[members[m]] = settlements[target].Id;
            }
        }

        /// <summary>Nearest settlement whose rectangle is within the padding of the cluster's centroid, or -1.</summary>
        private static int FindMergeTarget(List<SettlementRecord> settlements, List<HouseRecord> houses,
            List<int> members)
        {
            if (members.Count == 0) return -1;
            double sumX = 0d;
            double sumZ = 0d;
            for (var i = 0; i < members.Count; i++)
            {
                sumX += houses[members[i]].X;
                sumZ += houses[members[i]].Z;
            }

            var centerX = (float)(sumX / members.Count);
            var centerZ = (float)(sumZ / members.Count);
            var best = -1;
            var bestDistance = SettlementEdgePaddingMeters;
            for (var i = 0; i < settlements.Count; i++)
            {
                if (!settlements[i].Named) continue;
                var distance = DistanceToRect(settlements[i], centerX, centerZ);
                if (distance > bestDistance) continue;
                bestDistance = distance;
                best = i;
            }

            return best;
        }

        /// <summary>Union-find over a 150 m grid: a chain of houses each within 150 m forms one city.</summary>
        private static void AssignSpatialClusters(List<HouseRecord> houses, List<int> clustered, string[] cityIds)
        {
            if (clustered.Count == 0) return;
            var parent = new int[houses.Count];
            for (var i = 0; i < parent.Length; i++) parent[i] = -1;
            var grid = new Dictionary<long, List<int>>(clustered.Count);
            for (var c = 0; c < clustered.Count; c++)
            {
                var index = clustered[c];
                parent[index] = index;
                var key = Cell(houses[index].X, houses[index].Z);
                if (!grid.TryGetValue(key, out var list))
                {
                    list = new List<int>(4);
                    grid[key] = list;
                }

                list.Add(index);
            }

            LinkNeighbourCells(houses, clustered, parent, grid);

            // Ids are assigned in X-then-Z centroid order, not encounter order: FindObjectsByType does not
            // promise a stable order across sessions, and a save delta is keyed by city id.
            var roots = new List<int>();
            var boundsByRoot = new Dictionary<int, Accumulator>();
            for (var c = 0; c < clustered.Count; c++)
            {
                var index = clustered[c];
                var root = Find(parent, index);
                if (!boundsByRoot.TryGetValue(root, out var bounds))
                {
                    bounds = new Accumulator();
                    boundsByRoot[root] = bounds;
                    roots.Add(root);
                }

                bounds.Add(houses[index]);
            }

            roots.Sort((a, b) => CompareRoots(boundsByRoot[a], boundsByRoot[b], a, b));
            var idByRoot = new Dictionary<int, string>(roots.Count);
            for (var i = 0; i < roots.Count; i++) idByRoot[roots[i]] = "spatial-" + i;

            for (var c = 0; c < clustered.Count; c++)
            {
                var index = clustered[c];
                cityIds[index] = idByRoot[Find(parent, index)];
            }
        }

        private static int CompareRoots(Accumulator a, Accumulator b, int rootA, int rootB)
        {
            var byX = a.CenterX.CompareTo(b.CenterX);
            if (byX != 0) return byX;
            var byZ = a.CenterZ.CompareTo(b.CenterZ);
            if (byZ != 0) return byZ;
            var byCount = a.Count.CompareTo(b.Count);
            if (byCount != 0) return byCount;
            var byMinX = a.MinX.CompareTo(b.MinX);
            if (byMinX != 0) return byMinX;
            var byMinZ = a.MinZ.CompareTo(b.MinZ);
            return byMinZ != 0 ? byMinZ : rootA.CompareTo(rootB);
        }

        private static void LinkNeighbourCells(List<HouseRecord> houses, List<int> clustered, int[] parent,
            Dictionary<long, List<int>> grid)
        {
            var maximumSquared = ClusterMeters * ClusterMeters;
            for (var c = 0; c < clustered.Count; c++)
            {
                var index = clustered[c];
                var cx = (int)MathF.Floor(houses[index].X / ClusterMeters);
                var cz = (int)MathF.Floor(houses[index].Z / ClusterMeters);
                for (var ox = -1; ox <= 1; ox++)
                {
                    for (var oz = -1; oz <= 1; oz++)
                    {
                        if (!grid.TryGetValue(Combine(cx + ox, cz + oz), out var neighbours)) continue;
                        LinkCell(houses, parent, index, neighbours, maximumSquared);
                    }
                }
            }
        }

        private static void LinkCell(List<HouseRecord> houses, int[] parent, int index, List<int> neighbours,
            float maximumSquared)
        {
            for (var n = 0; n < neighbours.Count; n++)
            {
                var other = neighbours[n];
                if (other <= index) continue;
                var dx = houses[other].X - houses[index].X;
                var dz = houses[other].Z - houses[index].Z;
                if (dx * dx + dz * dz > maximumSquared) continue;
                Union(parent, index, other);
            }
        }

        private static void RebuildSettlements(List<SettlementRecord> settlements, List<HouseRecord> houses,
            string[] cityIds)
        {
            var named = new List<SettlementRecord>(settlements.Count);
            for (var i = 0; i < settlements.Count; i++)
                if (settlements[i].Named) named.Add(settlements[i]);

            var accumulators = new Dictionary<string, Accumulator>();
            for (var i = 0; i < houses.Count; i++)
            {
                var id = cityIds[i];
                if (id == null) continue;
                if (!accumulators.TryGetValue(id, out var accumulator))
                {
                    accumulator = new Accumulator();
                    accumulators[id] = accumulator;
                }

                accumulator.Add(houses[i]);
            }

            var ordered = new List<SettlementRecord>(named.Count + accumulators.Count);
            for (var i = 0; i < named.Count; i++)
            {
                var record = named[i];
                if (accumulators.TryGetValue(record.Id, out var accumulator))
                    ApplyBounds(ref record, accumulator);
                ordered.Add(record);
            }

            var others = new List<string>();
            foreach (var pair in accumulators)
                if (!IsNamed(named, pair.Key)) others.Add(pair.Key);
            others.Sort((a, b) =>
            {
                var byCount = accumulators[b].Count.CompareTo(accumulators[a].Count);
                return byCount != 0 ? byCount : string.CompareOrdinal(a, b);
            });

            for (var i = 0; i < others.Count; i++)
            {
                var record = new SettlementRecord
                {
                    Id = others[i],
                    Name = others[i],
                    Named = false,
                    RoadKey = -1
                };
                ApplyBounds(ref record, accumulators[others[i]]);
                ordered.Add(record);
            }

            settlements.Clear();
            settlements.AddRange(ordered);
        }

        private static void ApplyBounds(ref SettlementRecord record, Accumulator accumulator)
        {
            record.CenterX = accumulator.CenterX;
            record.CenterZ = accumulator.CenterZ;
            record.HalfExtentX = Math.Max(MinimumHalfExtentMeters, (accumulator.MaxX - accumulator.MinX) * 0.5f);
            record.HalfExtentZ = Math.Max(MinimumHalfExtentMeters, (accumulator.MaxZ - accumulator.MinZ) * 0.5f);
        }

        private static int Find(int[] parent, int index)
        {
            while (parent[index] != index)
            {
                parent[index] = parent[parent[index]];
                index = parent[index];
            }

            return index;
        }

        private static void Union(int[] parent, int a, int b)
        {
            var rootA = Find(parent, a);
            var rootB = Find(parent, b);
            if (rootA == rootB) return;
            if (rootA < rootB) parent[rootB] = rootA;
            else parent[rootA] = rootB;
        }

        private static long Cell(float x, float z)
        {
            return Combine((int)MathF.Floor(x / ClusterMeters), (int)MathF.Floor(z / ClusterMeters));
        }

        private static long Combine(int x, int z)
        {
            return ((long)x << 32) ^ (uint)z;
        }

        /// <summary>House-weighted centroid and bounding box; each house counts once, whatever its footprint.</summary>
        private sealed class Accumulator
        {
            public float MinX = float.MaxValue;
            public float MaxX = float.MinValue;
            public float MinZ = float.MaxValue;
            public float MaxZ = float.MinValue;
            public double SumX;
            public double SumZ;
            public int Count;

            public float CenterX => Count == 0 ? 0f : (float)(SumX / Count);
            public float CenterZ => Count == 0 ? 0f : (float)(SumZ / Count);

            public void Add(in HouseRecord house)
            {
                SumX += house.X;
                SumZ += house.Z;
                Count++;
                if (house.X < MinX) MinX = house.X;
                if (house.X > MaxX) MaxX = house.X;
                if (house.Z < MinZ) MinZ = house.Z;
                if (house.Z > MaxZ) MaxZ = house.Z;
            }
        }
    }
}
