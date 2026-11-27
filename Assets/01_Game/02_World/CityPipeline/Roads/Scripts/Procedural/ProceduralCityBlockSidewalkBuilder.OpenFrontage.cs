using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    // Emits sidewalk only along the built street frontage of a block at the edge of town.
    public static partial class ProceduralCityBlockSidewalkBuilder
    {
        private static int PlaceOpenFrontageBands(
            Transform parent, CityNamedArea block, Material material, Func<Vector2, float> resolveHeight,
            ProceduralLayerMeshAccumulator accumulator, in BandBuildParams band,
            IReadOnlyList<SidewalkDrivewayCrossing> crossings, ProceduralSiteKey siteKey,
            RoadJunctionPlan junctionPlan)
        {
            var placed = 0;
            var outline = block.outlineXZ;
            var offsetOutline = CityNamedAreaOutlineBuilder.OffsetOutlineUniform(outline, band.BandWidth);
            for (var i = 0; i < outline.Length; i++)
            {
                var j = (i + 1) % outline.Length;
                var start = outline[i];
                var end = outline[j];
                var outward = (end - start).normalized;
                var offset = new Vector2(-outward.y, outward.x) * band.BandWidth;
                foreach (var (enter, exit) in ResolveStreetFrontageSpans(start, end, block.OpenFrontage))
                {
                    var innerStart = Vector2.Lerp(start, end, enter);
                    var innerEnd = Vector2.Lerp(start, end, exit);
                    var outerStart = ResolveBandEnd(innerStart, offsetOutline, i, offset, enter == 0f);
                    var outerEnd = ResolveBandEnd(innerEnd, offsetOutline, j, offset, exit == 1f);
                    var outer = new List<Vector2> { outerStart, outerEnd };
                    var inner = new List<Vector2> { innerStart, innerEnd };
                    placed += FlushClippedObliqueRun(parent, block.id, outer, inner, material, resolveHeight,
                        accumulator, in band, crossings, siteKey, junctionPlan, closed: false);
                }
            }
            return placed;
        }

        private static Vector2 ResolveBandEnd(Vector2 point, List<Vector2> offsetOutline,
            int vertex, Vector2 offset, bool atVertex) =>
            atVertex && vertex < offsetOutline.Count ? offsetOutline[vertex] : point + offset;

        private static IEnumerable<(float Enter, float Exit)> ResolveStreetFrontageSpans(
            Vector2 start, Vector2 end, IReadOnlyList<Vector2> openFrontage)
        {
            var gaps = new List<(float Enter, float Exit)>();
            for (var i = 0; i < openFrontage.Count; i += 2)
                if (CityPolygonMath.TryGetCollinearOverlap(start, end, openFrontage[i], openFrontage[i + 1],
                        out var enter, out var exit))
                    gaps.Add((enter, exit));

            gaps.Sort((a, b) => a.Enter.CompareTo(b.Enter));
            var cursor = 0f;
            foreach (var (enter, exit) in gaps)
            {
                if (enter > cursor)
                    yield return (cursor, enter);
                cursor = Mathf.Max(cursor, exit);
            }
            if (cursor < 1f)
                yield return (cursor, 1f);
        }
    }
}
