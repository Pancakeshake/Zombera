using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    // Extends local streets into open land with buildable frontage on the new road.
    public static partial class CityMathRoadLayoutGenerator
    {
        private static void AddOrganicOutlyingStreets(
            OrganicStreetLayout streets, CityMathRoadLayout layout, CityMathRoadLayoutResolved resolved, float width)
        {
            var reach = new Vector2(resolved.HalfWidthMeters, resolved.HalfDepthMeters);
            if (Mathf.Min(reach.x, reach.y) < 320f)
                return;

            var bounds = new Rect(layout.centerXZ - reach, reach * 2f);
            var candidates = CollectCulDeSacCandidates(streets, ResolveOrganicApproachAnchors(layout, resolved));
            var rng = CreateDerivedRng(resolved.Seed, 991);
            var remaining = Mathf.Min(10, Mathf.Max(3, (int)(reach.x * reach.y / 800000f) + rng.Next(3, 6)));
            while (candidates.Count > 0 && remaining > 0)
            {
                var i = rng.Next(candidates.Count);
                var (start, inward) = candidates[i];
                candidates.RemoveAt(i);
                var length = Mathf.Max(85f, width * 8f) + (float)rng.NextDouble() *
                             Mathf.Clamp(Mathf.Min(reach.x, reach.y) * 0.12f, 65f, 200f);
                var end = start + (start - inward).normalized * length;
                if (TryAddOrganicOutlyingStreet(streets, bounds, start, end, width, remaining))
                    remaining--;
            }
        }

        private static bool TryAddOrganicOutlyingStreet(OrganicStreetLayout streets, Rect bounds,
            Vector2 start, Vector2 end, float width, int index)
        {
            if (!bounds.Contains(end) ||
                !OrganicSegmentClearOfDevelopment(streets, start, end, width + 2f, allowedStart: start))
                return false;

            var direction = (end - start).normalized;
            var normal = new Vector2(-direction.y, direction.x);
            var frontageStart = start + direction * Mathf.Max(24f, width * 2.5f);
            var first = BuildOrganicFrontage(streets, bounds, frontageStart, end, normal, width, index);
            var second = BuildOrganicFrontage(streets, bounds, end, frontageStart, -normal, width, -index);
            if (first == null && second == null)
                return false;

            AddOrganicOutlyingRoad(streets, bounds, start, end, normal, width, first, second);
            if (first != null)
                streets.Blocks.Add(first);
            if (second != null)
                streets.Blocks.Add(second);
            return true;
        }

        private static void AddOrganicOutlyingRoad(OrganicStreetLayout streets, Rect bounds, Vector2 start,
            Vector2 end, Vector2 normal, float width, OrganicStreetBlock first, OrganicStreetBlock second)
        {
            // Only branch toward the side that could not fit lots along the main extension.
            var hasOpenSide = first == null || second == null;
            var joint = Vector2.Lerp(start, end, 0.6f);
            var branch = joint + (first == null ? normal : -normal) * Mathf.Max(38f, width * 4f);
            if (hasOpenSide && bounds.Contains(branch) &&
                OrganicSegmentClearOfDevelopment(streets, joint, branch, width + 2f))
            {
                streets.Streets.Add((start, joint));
                streets.Streets.Add((joint, end));
                streets.Streets.Add((joint, branch));
                return;
            }

            streets.Streets.Add((start, end));
        }

        private static OrganicStreetBlock BuildOrganicFrontage(OrganicStreetLayout streets, Rect bounds,
            Vector2 from, Vector2 to, Vector2 normal, float width, int index)
        {
            var depth = Mathf.Max(36f, width * 3.5f);
            var outline = new List<Vector2> { from, from + normal * depth, to + normal * depth, to };
            for (var i = 0; i < outline.Count; i++)
            {
                var a = outline[i];
                var b = outline[(i + 1) % outline.Count];
                if (!bounds.Contains(a) || !OrganicSegmentClearOfDevelopment(streets, a, b, width))
                    return null;
            }

            var block = new OrganicStreetBlock(index, 100, outline);
            for (var i = 0; i < 3; i++)
                block.OpenEdges.Add((outline[i], outline[i + 1]));
            block.ExteriorEdges.Add((to, from));
            return block;
        }
    }
}
