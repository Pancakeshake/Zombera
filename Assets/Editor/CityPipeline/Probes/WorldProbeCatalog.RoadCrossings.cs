#if UNITY_EDITOR
// WorldProbeCatalog.RoadCrossings.cs
// Answers "did the river crossing scan actually produce a bridge where the road meets the river?".
//
// WHY THIS EXISTS. For a long time the water-crossing scan admitted OCEAN cells only, so a road meeting the inland
// river produced no crossing at all - and a scan that finds nothing looks identical to a scan that found the river and
// decided a bridge was unnecessary. Those are opposite problems with opposite fixes, and no report could tell them
// apart. This probe separates them by printing the SCAN's own output first (what the pipeline believes), then the
// SCENE (what was actually built), then the deck against the water surface (whether the deck is in a sane place).
//
// THE THIRD SECTION IS THE ONE A RENDER CANNOT GIVE YOU. A bridge whose deck sits BELOW the water surface renders as
// a bridge standing in a river; one far above renders as a flyover. Both are "a bridge is there" to the eye, and both
// are wrong by a measurable amount, so the number is the finding.

using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RoadCrossingsProbe = "road-crossings";

        private static EditorJobResult RunRoadCrossings(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var service = Object.FindFirstObjectByType<WorldBuilderService>(FindObjectsInactive.Include);
            if (service == null)
                return EditorJobResult.Failure("no WorldBuilderService in the open scene", builder.ToString());

            var crossings = service.Artifacts?.Crossings;
            if (crossings == null)
                return EditorJobResult.Failure(
                    "no crossings artifact: build to ResolveWaterCrossings first", builder.ToString());

            AppendScanSummary(builder, crossings);
            AppendBuiltBridges(builder);
            AppendDeckCheck(builder, service, crossings);
            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        /// <summary>
        ///     What the SCAN resolved, split by policy. A river crossing that resolved to Ford is a decision; a river
        ///     that produced no crossing at all is a missing scan, and only the per-policy split shows which happened.
        /// </summary>
        private static void AppendScanSummary(StringBuilder builder, System.Collections.Generic.IReadOnlyList<WaterCrossing> crossings)
        {
            var bridge = 0;
            var causeway = 0;
            var ford = 0;
            for (var i = 0; i < crossings.Count; i++)
            {
                switch (crossings[i].Policy)
                {
                    case WaterCrossingPolicy.Bridge: bridge++; break;
                    case WaterCrossingPolicy.Causeway: causeway++; break;
                    case WaterCrossingPolicy.Ford: ford++; break;
                }
            }

            builder.Append("SCAN crossings=").Append(crossings.Count)
                .Append(" bridge=").Append(bridge)
                .Append(" causeway=").Append(causeway)
                .Append(" ford=").Append(ford).AppendLine();

            if (bridge + causeway == 0)
                builder.AppendLine(
                    "  no span-policy crossing: either the scan found no water under a road, or every reach it " +
                    "found was shallow/short enough to resolve as a Ford");
        }

        /// <summary>
        ///     The scene side: did the bridge kit actually get instantiated, and how many spans exist? Roots are
        ///     de-duplicated because one bridge is many MeshFilters (deck, piers, gates) under a single root.
        /// </summary>
        private static void AppendBuiltBridges(StringBuilder builder)
        {
            var filters = Object.FindObjectsByType<MeshFilter>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            var roots = new System.Collections.Generic.HashSet<int>();
            for (var i = 0; i < filters.Length; i++)
            {
                var filter = filters[i];
                if (filter == null)
                    continue;

                var root = filter.transform;
                while (root.parent != null && !IsBridgeRoot(root))
                    root = root.parent;

                if (IsBridgeRoot(root))
                    roots.Add(root.GetInstanceID());
            }

            builder.Append("SCENE bridge roots=").Append(roots.Count).AppendLine();
            if (roots.Count == 0)
                builder.AppendLine(
                    "  no 'Bridge_R*' objects: the placer either ran with no Bridge-policy crossing or threw");
        }

        private static bool IsBridgeRoot(Transform transform) =>
            transform.name.StartsWith("Bridge_R", System.StringComparison.Ordinal);

        /// <summary>
        ///     Deck against the water it spans. This is the part that decides whether an inland crossing looks like a
        ///     road continuing over a channel or like a pier standing in one.
        /// </summary>
        private static void AppendDeckCheck(
            StringBuilder builder,
            WorldBuilderService service,
            System.Collections.Generic.IReadOnlyList<WaterCrossing> crossings)
        {
            var hydrology = service.HydrologyQuery;
            if (hydrology == null)
            {
                builder.AppendLine("DECK clearance: no hydrology query bound; cannot measure deck against water");
                return;
            }

            var measured = 0;
            var below = 0;
            var worstBelow = 0f;
            var minAbove = float.MaxValue;
            var maxAbove = float.MinValue;
            var worstAt = Vector2.zero;

            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                if (crossing.Policy != WaterCrossingPolicy.Bridge &&
                    crossing.Policy != WaterCrossingPolicy.Causeway)
                    continue;

                var mid = crossing.PositionXZ;
                if (!hydrology.TrySampleWater(mid, out var water))
                    continue;

                var above = crossing.DeckWorldY - water.SurfaceWorldY;
                measured++;
                if (above < 0f)
                {
                    below++;
                    if (-above > worstBelow)
                    {
                        worstBelow = -above;
                        worstAt = mid;
                    }
                }

                if (above < minAbove) minAbove = above;
                if (above > maxAbove) maxAbove = above;
            }

            builder.Append("DECK spans measured=").Append(measured).AppendLine();
            if (measured == 0)
            {
                builder.AppendLine("  no span sits over sampled water; nothing to compare");
                return;
            }

            builder.Append("  deck minus water surface: min=").Append(minAbove.ToString("F2"))
                .Append("m max=").Append(maxAbove.ToString("F2")).AppendLine();
            builder.Append("  deck BELOW water at ").Append(below).Append('/').Append(measured);
            if (below > 0)
                builder.Append("  worst=").Append(worstBelow.ToString("F2")).Append("m at ")
                    .Append(worstAt.x.ToString("F0")).Append(',').Append(worstAt.y.ToString("F0"));
            builder.Append('\n');
            builder.AppendLine(
                "  a deck below the water surface is a bridge standing in the river; a large positive min means the " +
                "carriageway steps UP at the span instead of continuing the road");
        }
    }
}
#endif
