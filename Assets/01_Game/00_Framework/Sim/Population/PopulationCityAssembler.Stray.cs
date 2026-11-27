using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>
    ///     Scope: the stray pass that runs after the padded-rectangle pass. It keeps the main assembler file about
    ///     grouping and bounds; attachment and the <see cref="StrayReport" /> live here.
    /// </summary>
    public static partial class PopulationCityAssembler
    {
        /// <summary>
        ///     Attaches every house outside all padded rectangles to the site whose rectangle edge is nearest, when
        ///     that distance is within <paramref name="maxMeters" />. Ties go to the nearer centre. Houses past the
        ///     limit stay in <paramref name="clustered" /> so they still form spatial cities, and are recorded in the
        ///     returned report. A limit of 0 disables attachment.
        /// </summary>
        private static StrayReport AttachStrays(List<SettlementRecord> settlements, List<HouseRecord> houses,
            List<int> clustered, string[] cityIds, float maxMeters)
        {
            var report = new StrayReport { AttachMaxMeters = maxMeters };
            if (clustered.Count == 0) return report;

            var kept = 0;
            for (var c = 0; c < clustered.Count; c++)
            {
                var index = clustered[c];
                var house = houses[index];
                var site = NearestSettlementOutsideRects(settlements, house.X, house.Z, out var distance);
                if (site >= 0 && maxMeters > 0f && distance <= maxMeters)
                {
                    cityIds[index] = settlements[site].Id;
                    continue;
                }

                if (site >= 0)
                {
                    report.Add(new StrayHouse
                    {
                        Id = house.Id,
                        X = house.X,
                        Z = house.Z,
                        NearestSiteId = settlements[site].Id,
                        DistanceMeters = distance
                    });
                }

                clustered[kept++] = index;
            }

            if (kept < clustered.Count) clustered.RemoveRange(kept, clustered.Count - kept);
            return report;
        }

        /// <summary>
        ///     Index of the named site whose rectangle edge is nearest to the point, ties broken by the nearer centre.
        ///     Returns -1 when no site is named; <paramref name="distance" /> is then <see cref="float.MaxValue" />.
        /// </summary>
        private static int NearestSettlementOutsideRects(List<SettlementRecord> settlements, float x, float z,
            out float distance)
        {
            var best = -1;
            var bestDistance = float.MaxValue;
            var bestCenterDistance = float.MaxValue;
            for (var i = 0; i < settlements.Count; i++)
            {
                var settlement = settlements[i];
                if (!settlement.Named) continue;
                var candidate = DistanceToRect(settlement, x, z);
                if (candidate > bestDistance) continue;

                var dx = x - settlement.CenterX;
                var dz = z - settlement.CenterZ;
                var centerDistance = dx * dx + dz * dz;
                if (candidate == bestDistance && centerDistance >= bestCenterDistance) continue;
                bestDistance = candidate;
                bestCenterDistance = centerDistance;
                best = i;
            }

            distance = best < 0 ? float.MaxValue : bestDistance;
            return best;
        }
    }
}
