using System.Collections.Generic;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Validates the flat river/lake collections as one connected drainage graph: unique identities, resolvable
    /// references, an acyclic downstream chain, and a real destination at the end of every stem.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     <see cref="Validate" /> answers "is this graph sound?" for callers that want one verdict;
    ///     <see cref="CollectIssues" /> returns every problem at once, so a solve can report the whole set
    ///     instead of rediscovering one per rebuild.
    ///     </para>
    ///     <para>
    ///     A stem must end at an OCEAN MOUTH or at a LAKE - not at the sea specifically. Water has to arrive
    ///     somewhere it can join standing water, which is what makes a reach that simply stops an error rather
    ///     than a cosmetic question. This is the check that would have caught a pad-truncated course being
    ///     recorded as an ocean mouth.
    ///     </para>
    /// </remarks>
    public static class HydrologyTopologyValidator
    {
        public static bool Validate(
            RiverPolyline[] rivers,
            LakeRecord[] lakes,
            out string error)
        {
            var issues = CollectIssues(rivers, lakes);
            error = issues.Count > 0 ? issues[0] : string.Empty;
            return issues.Count == 0;
        }

        /// <summary>Every problem found, in discovery order. Empty means the graph is sound.</summary>
        public static List<string> CollectIssues(RiverPolyline[] rivers, LakeRecord[] lakes)
        {
            var issues = new List<string>();
            var lakeIds = ValidateLakes(lakes, issues);
            if (rivers == null)
                return issues;

            var riverById = new Dictionary<ulong, RiverPolyline>(rivers.Length);
            for (var i = 0; i < rivers.Length; i++)
                ValidateRiverIdentity(rivers[i], riverById, issues);

            for (var i = 0; i < rivers.Length; i++)
                ValidateRiverLinks(rivers[i], lakeIds, riverById, issues);

            var walked = new HashSet<ulong>();
            for (var i = 0; i < rivers.Length; i++)
                ValidateNoCycle(rivers[i], riverById, walked, issues);

            return issues;
        }

        private static HashSet<ulong> ValidateLakes(LakeRecord[] lakes, List<string> issues)
        {
            var lakeIds = new HashSet<ulong>();
            if (lakes == null)
                return lakeIds;

            for (var i = 0; i < lakes.Length; i++)
            {
                var lake = lakes[i];
                if (lake == null || lake.StableId == 0 || !lakeIds.Add(lake.StableId))
                    issues.Add("Lake stable IDs must be non-zero and unique.");
                else if (lake.OutlineXZ == null || lake.OutlineXZ.Length < 4)
                    issues.Add("Lake " + lake.StableId + " is missing a closed outline.");
            }

            return lakeIds;
        }

        private static void ValidateRiverIdentity(
            RiverPolyline river,
            Dictionary<ulong, RiverPolyline> riverById,
            List<string> issues)
        {
            if (river == null)
                return;

            if (river.StableId == 0 || !riverById.TryAdd(river.StableId, river))
            {
                issues.Add("River stable IDs must be non-zero and unique.");
                return;
            }

            if (river.PointsXZ == null || river.PointsXZ.Length < 2)
                issues.Add("Reach " + river.StableId + " must contain at least two points.");
        }

        private static void ValidateRiverLinks(
            RiverPolyline river,
            HashSet<ulong> lakeIds,
            Dictionary<ulong, RiverPolyline> riverById,
            List<string> issues)
        {
            if (river == null)
                return;

            if (river.ParentRiverStableId != 0 && !riverById.ContainsKey(river.ParentRiverStableId))
                issues.Add("Reach " + river.StableId + " has a missing parent reach.");

            if (river.SourceLakeStableId != 0 && !lakeIds.Contains(river.SourceLakeStableId))
                issues.Add("Reach " + river.StableId + " references a missing source lake.");
            if (river.JoinLakeStableId != 0 && !lakeIds.Contains(river.JoinLakeStableId))
                issues.Add("Reach " + river.StableId + " references a missing joined lake.");

            if (river.Kind != RiverKind.MainStem)
                return;
            if (river.HasOceanMouth || river.JoinLakeStableId != 0)
                return;

            issues.Add(
                "Main stem " + river.StableId + " has no downstream destination: it neither reaches an ocean " +
                "mouth nor joins a lake, so its water stops in open terrain.");
        }

        /// <summary>
        ///     Walks each reach's parent chain looking for a repeat. A repeat is only reachable by cycling, so
        ///     the first stable id seen twice is the cycle. Chain members are marked so a cycle is reported once.
        /// </summary>
        private static void ValidateNoCycle(
            RiverPolyline river,
            Dictionary<ulong, RiverPolyline> riverById,
            HashSet<ulong> walked,
            List<string> issues)
        {
            if (river == null)
                return;

            var chain = new HashSet<ulong>();
            var current = river;
            while (current != null && !walked.Contains(current.StableId))
            {
                if (!chain.Add(current.StableId))
                {
                    issues.Add("River graph has a cycle through reach " + current.StableId + ".");
                    break;
                }

                if (current.ParentRiverStableId == current.StableId)
                {
                    issues.Add("Reach " + current.StableId + " is its own downstream parent.");
                    break;
                }

                if (current.ParentRiverStableId == 0 ||
                    !riverById.TryGetValue(current.ParentRiverStableId, out current))
                    break;
            }

            walked.UnionWith(chain);
        }
    }
}
