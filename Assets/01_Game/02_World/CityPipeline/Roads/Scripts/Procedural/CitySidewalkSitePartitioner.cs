using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Lays the sidewalk bands with each block tagged with the city it belongs to.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THIS EXISTS. The bands used to be built in one call spanning every city, and in combine
    ///         mode the accumulator then emitted a SINGLE sidewalk mesh for the whole world — measured at
    ///         2,001,680 vertices over a 10.25 km x 8.40 km AABB. That mesh cannot be trimmed: a later pass
    ///         that wants to drop a distant city has no object to drop, only one world-spanning renderer.
    ///         Tagging each block with its city lets the accumulator finalise per city, so the trim pass
    ///         gets one sidewalk mesh per city to work with.
    ///     </para>
    ///     <para>
    ///         BOTH PASSES COME THROUGH HERE. The bands are laid in the roads step and then REBUILT by
    ///         <see cref="CityPrefabRoadNetworkBuilder.GenerateSidewalkDrivewayCrossings" /> once the
    ///         driveways are known. A partition applied to the first pass only would be re-merged by the
    ///         second, silently, with the mesh count looking right until the crossing step ran. Routing
    ///         both through one method is what makes that impossible rather than merely unlikely.
    ///     </para>
    /// </remarks>
    internal static class CitySidewalkSitePartitioner
    {
        /// <summary>
        ///     Builds the block rings and the perimeter ring, routed per city when meshes are combined.
        /// </summary>
        /// <returns>The strip count, identical to calling the two builders directly.</returns>
        public static int Build(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roadList,
            RoadNetworkSettings settings,
            System.Func<Vector2, float> sampleHeight,
            ProceduralLayerMeshAccumulator accumulator,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings,
            float sampleLiftMeters,
            RoadJunctionPlan junctionPlan = null)
        {
            if (blocks == null || blocks.Count == 0)
                return 0;

            // Per-strip mode emits a GameObject per band, so there is nothing to group and no city folder
            // is created - that configuration's layout is unchanged.
            if (accumulator == null)
                return BuildDirect(networkRoot, blocks, roadList, settings, sampleHeight, crossings,
                    sampleLiftMeters, junctionPlan);

            var siteKeys = ResolveSiteKeys(blocks, out var distinctCount);
            if (distinctCount <= 1)
            {
                // One city (or none) already yields one mesh per layer, so partition nothing and keep the
                // single-city build byte-for-byte what it was.
                return BuildDirect(networkRoot, blocks, roadList, settings, sampleHeight, crossings,
                    sampleLiftMeters, junctionPlan);
            }

            var strips = 0;
            strips += ProceduralCityBlockSidewalkBuilder.BuildBySite(
                networkRoot, blocks, roadList, settings, sampleHeight, siteKeys, accumulator, crossings,
                sampleLiftMeters, junctionPlan);

            // The perimeter ring has no lots fronting it, so no crossing ever reaches it - it is built
            // without crossings rather than filtered, which keeps its road-facing caps untouched. It does
            // need the sample lift, because its highway-cut ends taper to the terrain.
            strips += CityPerimeterSidewalkBuilder.BuildBySite(
                networkRoot, blocks, roadList, settings, sampleHeight, siteKeys, accumulator,
                sampleLiftMeters);

            Debug.Log(
                "[CitySidewalkSitePartitioner] cities=" + distinctCount +
                " blocks=" + blocks.Count +
                " strips=" + strips);
            return strips;
        }

        private static int BuildDirect(
            Transform networkRoot,
            IReadOnlyList<CityNamedArea> blocks,
            IReadOnlyList<RoadPolyline> roadList,
            RoadNetworkSettings settings,
            System.Func<Vector2, float> sampleHeight,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings,
            float sampleLiftMeters,
            RoadJunctionPlan junctionPlan)
        {
            var strips = ProceduralCityBlockSidewalkBuilder.Build(
                networkRoot, blocks, roadList, settings, sampleHeight, null, crossings, sampleLiftMeters,
                junctionPlan);

            strips += CityPerimeterSidewalkBuilder.Build(
                networkRoot, blocks, roadList, settings, sampleHeight, null, sampleLiftMeters);
            return strips;
        }

        /// <summary>
        ///     The city of every block, in block order, plus how many DISTINCT cities there are.
        /// </summary>
        /// <remarks>
        ///     The key is the block's city centre, quantized — the identity
        ///     <see cref="CityDistrictClusterPlanner" /> already stamps on every block. Resolved once here
        ///     rather than at each of the two emit sites, because formatting a site id is the only part of
        ///     this that is not free and the band loop runs thousands of times.
        /// </remarks>
        private static ProceduralSiteKey[] ResolveSiteKeys(
            IReadOnlyList<CityNamedArea> blocks,
            out int distinctCount)
        {
            var keys = new ProceduralSiteKey[blocks.Count];
            var seen = new HashSet<string>();
            for (var i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                keys[i] = ProceduralSiteKey.Resolve(block.cityCenterXZ, block.centerXZ);
                if (keys[i].IsResolved)
                    seen.Add(keys[i].SiteId);
            }

            distinctCount = seen.Count;
            return keys;
        }
    }
}
