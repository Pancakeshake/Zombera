using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    // Screens small infill city footprints for terrain a partial pad can follow.
    public sealed partial class WorldSitePlanner
    {
        private static DeterministicRng CompactCityStream(int seed, int retry) =>
            new DeterministicRng(seed ^ unchecked((int)0xC17E51E5)).CreateStream(unchecked((int)0xC17E5A01 + retry));

        private static bool CompactCityHasUsableTerrain(in PlaceSitesArgs args, Vector2 center, float centerHeight)
        {
            const float reasonableRelief = 180f;
            var halfWidth = CitySiteTypePresets.HalfWidth(args.SiteType) * args.FootprintScale;
            var halfDepth = CitySiteTypePresets.HalfDepth(args.SiteType) * args.FootprintScale;
            var usable = 0;
            const int samplesPerSide = 5;
            for (var offset = 0; offset < samplesPerSide * samplesPerSide; offset++)
            {
                var point = center + new Vector2((offset % samplesPerSide - 2) * halfWidth,
                    (offset / samplesPerSide - 2) * halfDepth) * 0.4f;
                if (!args.TerrainQuery.TrySample(point, out var sample) || sample.HeightWorldY < 0f)
                    continue;
                if (Mathf.Abs(sample.HeightWorldY - centerHeight) <= reasonableRelief)
                    usable++;
            }
            return usable >= 20;
        }
    }
}
