using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>One river the network planner wants routed: its guide course, identity and drainage role.</summary>
    internal sealed class PlannedRiverChannel
    {
        public Vector2[] Course;
        public ulong StableId;
        public ulong SystemStableId;
        public ulong ParentStableId;
        public RiverKind Kind;
        public bool HasConfluence;
        public Vector2 ConfluenceXZ;
        public float FlowAccumulation;
        public float SourceHeightMeters;
    }

    /// <summary>The whole planned drainage network for one solve, plus the highland height its sources clear.</summary>
    internal sealed class RiverNetworkPlan
    {
        public readonly float HighlandHeightMeters;
        public readonly PlannedRiverChannel[] Rivers;

        public RiverNetworkPlan(float highlandHeightMeters, PlannedRiverChannel[] rivers)
        {
            HighlandHeightMeters = highlandHeightMeters;
            Rivers = rivers ?? System.Array.Empty<PlannedRiverChannel>();
        }
    }

    /// <summary>
    ///     Plans realistic rivers from the terrain's own drainage: trunks start in the highlands, follow the
    ///     depression-filled flow-accumulation descent to the sea, tributaries split off where side catchments
    ///     join them, and meander amplitude shrinks as the local slope steepens.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS IS THE SOURCE OF RIVERS, NOT A DECORATION. The authored splines that used to define them were
    ///     ruler-straight, had no relationship to the terrain's catchments and produced no tributaries. The
    ///     network is derived from <see cref="PriorityFloodSolver" /> and <see cref="FlowAccumulationSolver" />,
    ///     so every course descends continuously and every mouth is on the coast it actually drains to.
    ///     </para>
    ///     <para>
    ///     THE EXISTING ROUTER STILL CUTS THE CHANNEL. Each planned guide is handed to
    ///     <see cref="HydrologyRiverRouter" />, which keeps the water out of city pads, resolves the sub-cell
    ///     ocean mouth and smooths the sampled course. This planner decides where water should go; the router
    ///     decides where it may physically be carved.
    ///     </para>
    /// </remarks>
    internal static class RiverNetworkPlanner
    {
        /// <summary>Trunk mouths per solve. Five is enough drainage diversity for a 12 km map without a wall of rivers.</summary>
        private const int MaxTrunks = 5;

        /// <summary>Tributaries per solve. The gate needs two confluences; five gives room for a failed route.</summary>
        private const int MaxTributaries = 0;

        /// <summary>Minimum trunk length in cells. Shorter chains are coastal stubs, not rivers.</summary>
        private const int MinTrunkCells = 10;

        /// <summary>Minimum tributary length in cells, so a one-cell ditch is not called a river.</summary>
        private const int MinBranchCells = 10;

        /// <summary>Longest upstream walk, bounding a trace on a pathological flat.</summary>
        private const int MaxTrunkCells = 1400;

        private const int MaxBranchCells = 220;

        /// <summary>How many outlet candidates are traced before choosing the longest catchments.</summary>
        private const int MaxOutletProbes = 400;

        /// <summary>A source must sit this far from the sea to count as a mountain river, not a coastal draw.</summary>
        private const float MinSourceInlandMeters = 2500f;

        private const float SourceProbeSeparationMeters = 500f;
        private const float MinTrunkLengthMeters = 1500f;

        /// <summary>Mouths closer than this are the same river system, not two.</summary>
        private const float MouthSeparationMeters = 2000f;

        /// <summary>Confluences closer than this are one junction, not two.</summary>
        private const float ConfluenceSeparationMeters = 700f;

        /// <summary>Minimum accumulation (in cells) a trunk outlet must drain to count as a river mouth.</summary>
        private const float MinTrunkAccumulation = 48f;

        /// <summary>A side branch has to drain at least this share of its trunk's mouth to be a tributary.</summary>
        private const float MinBranchAccumulationShare = 0.06f;

        private readonly struct Outlet
        {
            public readonly int Cell;
            public readonly float Accumulation;

            public Outlet(int cell, float accumulation)
            {
                Cell = cell;
                Accumulation = accumulation;
            }
        }

        private sealed class TrunkTrace
        {
            public PlannedRiverChannel Channel;
            public List<int> Path;
            public Vector2 Center;
            public float Accumulation;
            public float LengthMeters;
        }

        public static RiverNetworkPlan Build(
            LandformField field,
            HydrologyProfile profile,
            bool[] oceanMask,
            bool[] padCore,
            WorldMapBoundaryLayout layout,
            int seed)
        {
            var flow = RiverNetworkFlow.Build(field, profile, oceanMask, layout);
            if (flow == null)
                return null;
            flow.SetPadCore(padCore);

            var padIds = BuildPadIds(flow, padCore, out var padCount);
            var usedPads = new bool[padCount + 1];
            var trunks = CollectTrunks(flow, padCore, padIds, usedPads, seed);
            var tributaries = CollectTributaries(flow, trunks, padCore, padIds, seed);
            var rivers = new List<PlannedRiverChannel>(trunks.Count + tributaries.Count);
            foreach (var trunk in trunks)
                rivers.Add(trunk.Channel);
            rivers.AddRange(tributaries);
            var plan = new RiverNetworkPlan(flow.HighlandHeightMeters, rivers.ToArray());
            RiverNetworkFeature.Write(plan, profile);
            return plan;
        }

        /// <summary>
        ///     Plans tributaries against a set of already-routed trunks (authored mountain rivers). The trunks
        ///     supply the junctions; the flow graph supplies the side catchments that join them.
        /// </summary>
        public static RiverNetworkPlan BuildForTrunks(
            LandformField field,
            HydrologyProfile profile,
            bool[] oceanMask,
            bool[] padCore,
            WorldMapBoundaryLayout layout,
            int seed,
            IReadOnlyList<RiverPolyline> trunks)
        {
            var flow = RiverNetworkFlow.Build(field, profile, oceanMask, layout);
            if (flow == null)
                return null;
            flow.SetPadCore(padCore);

            var padIds = BuildPadIds(flow, padCore, out var padCount);
            var usedPads = new bool[padCount + 1];
            var traces = new List<TrunkTrace>(trunks?.Count ?? 0);
            if (trunks != null)
            {
                for (var i = 0; i < trunks.Count; i++)
                {
                    var trunk = trunks[i];
                    if (trunk?.PointsXZ == null)
                        continue;
                    var path = CellsFromPoints(flow, trunk.PointsXZ);
                    if (path.Count < MinTrunkCells)
                        continue;
                    ClaimPads(padCore, padIds, usedPads, path);
                    traces.Add(new TrunkTrace
                    {
                        Path = path,
                        Channel = new PlannedRiverChannel
                        {
                            StableId = trunk.StableId,
                            SystemStableId = trunk.RiverSystemStableId,
                            Kind = trunk.Kind,
                            FlowAccumulation = trunk.FlowAccumulation
                        }
                    });
                }
            }

            var tributaries = CollectTributaries(flow, traces, padCore, padIds, seed);
            return new RiverNetworkPlan(flow.HighlandHeightMeters, tributaries.ToArray());
        }

        private static List<int> CellsFromPoints(RiverNetworkFlow flow, Vector2[] points)
        {
            var path = new List<int>(points.Length);
            for (var i = 0; i < points.Length; i++)
            {
                var cell = flow.CellAt(points[i]);
                if (cell < 0 || path.Count > 0 && path[path.Count - 1] == cell)
                    continue;
                path.Add(cell);
            }

            return path;
        }

        private static List<TrunkTrace> CollectTrunks(
            RiverNetworkFlow flow, bool[] padCore, int[] padIds, bool[] usedPads, int seed)
        {
            // SOURCES, NOT MOUTHS. Walking upstream from a mouth followed the widest fork to the first local
            // divide, which made every river a short coastal stub. Starting at a headwater and following the D8
            // descent to the sea gives the long mountain-to-sea course the map review asked for, and the source
            // is above the highland line by construction.
            var sources = new List<Outlet>();
            var count = flow.Width * flow.Height;
            for (var i = 0; i < count; i++)
            {
                if (flow.IsOcean(i) || (padCore != null && i < padCore.Length && padCore[i]))
                    continue;
                if (flow.Ground(i) < flow.HighlandHeightMeters || flow.UpstreamOf(i) >= 0)
                    continue;
                var distance = flow.OceanDistanceMeters(i);
                if (distance < MinSourceInlandMeters)
                    continue;
                sources.Add(new Outlet(i, distance));
            }

            sources.Sort((a, b) => a.Accumulation != b.Accumulation
                ? b.Accumulation.CompareTo(a.Accumulation)
                : a.Cell.CompareTo(b.Cell));

            var trunks = new List<TrunkTrace>(MaxTrunks);
            var chosen = new List<Vector2>(MaxTrunks);
            var probed = new List<Vector2>(256);
            var candidates = new List<TrunkTrace>(MaxOutletProbes);
            for (var s = 0; s < sources.Count && candidates.Count < MaxOutletProbes; s++)
            {
                var source = sources[s].Cell;
                var sourceCenter = flow.Field.CellCenterXZ(source % flow.Width, source / flow.Width);
                if (TooClose(probed, sourceCenter, SourceProbeSeparationMeters))
                    continue;
                probed.Add(sourceCenter);

                var path = TraceDownstream(flow, source, MaxTrunkCells);
                if (path.Count < MinTrunkCells)
                    continue;
                var mouth = path[path.Count - 1];
                if (!flow.IsOcean(mouth) && !flow.IsCoastalOutlet(mouth))
                    continue;
                var length = MeasurePathMeters(flow, path);
                if (length < MinTrunkLengthMeters)
                    continue;
                var mouthCell = flow.IsOcean(mouth) && path.Count >= 2 ? path[path.Count - 2] : mouth;
                candidates.Add(new TrunkTrace
                {
                    Path = path,
                    Center = flow.Field.CellCenterXZ(mouthCell % flow.Width, mouthCell / flow.Width),
                    Accumulation = flow.AccumulationAt(mouthCell),
                    LengthMeters = length
                });
            }

            // LONGEST CATCHMENTS, not the largest coastal discharge. Accumulation alone favours short,
            // wide deltas; the review wants the mountain-to-sea courses that run across the map.
            candidates.Sort((a, b) => a.LengthMeters != b.LengthMeters
                ? b.LengthMeters.CompareTo(a.LengthMeters)
                : b.Accumulation.CompareTo(a.Accumulation));

            foreach (var candidate in candidates)
            {
                if (trunks.Count >= MaxTrunks)
                    break;
                if (TooClose(chosen, candidate.Center, MouthSeparationMeters))
                    continue;
                if (CrossesClaimedPad(padCore, padIds, usedPads, candidate.Path))
                    continue;

                var source = candidate.Path[0];
                if (flow.Ground(source) < flow.HighlandHeightMeters)
                    continue;
                var course = BuildCourse(flow, candidate.Path, seed, trunks.Count * 131 + 17);
                if (course.Count < 2)
                    continue;

                var channel = new PlannedRiverChannel
                {
                    Course = course.ToArray(),
                    StableId = IdFor(seed, source, 0x51),
                    Kind = RiverKind.MainStem,
                    FlowAccumulation = candidate.Accumulation,
                    SourceHeightMeters = flow.Ground(source)
                };
                channel.SystemStableId = channel.StableId;
                chosen.Add(candidate.Center);
                ClaimPads(padCore, padIds, usedPads, candidate.Path);
                trunks.Add(new TrunkTrace { Channel = channel, Path = candidate.Path });
            }

            return trunks;
        }

        /// <summary>Follows the D8 flow from a headwater until it reaches the sea (or a pit, which is rejected).</summary>
        private static List<int> TraceDownstream(RiverNetworkFlow flow, int source, int maxCells)
        {
            var path = new List<int>(128);
            var cell = source;
            while (cell >= 0 && path.Count < maxCells)
            {
                path.Add(cell);
                if (flow.IsOcean(cell))
                    break;
                var next = flow.FlowTo[cell];
                if (next < 0 || next == cell)
                    break;
                cell = next;
            }

            return path;
        }

        private static List<PlannedRiverChannel> CollectTributaries(
            RiverNetworkFlow flow, List<TrunkTrace> trunks, bool[] padCore, int[] padIds, int seed)
        {
            var tributaries = new List<PlannedRiverChannel>(MaxTributaries);
            if (trunks.Count == 0)
                return tributaries;

            var trunkOf = BuildTrunkCellMap(flow, trunks);
            var claimed = new bool[flow.Width * flow.Height];
            var confluences = new List<Vector2>(MaxTributaries);

            for (var t = 0; t < trunks.Count && tributaries.Count < MaxTributaries; t++)
            {
                var trunk = trunks[t];
                var path = trunk.Path;
                var mouthAccumulation = trunk.Channel.FlowAccumulation;
                var produced = 0;
                for (var i = path.Count - 4; i >= 3 && produced < 2 && tributaries.Count < MaxTributaries; i--)
                {
                    var junction = path[i];
                    if (IsPadCell(padCore, junction))
                        continue;
                    var center = flow.Field.CellCenterXZ(junction % flow.Width, junction / flow.Width);
                    if (TooClose(confluences, center, ConfluenceSeparationMeters))
                        continue;

                    var branchCell = BestBranch(flow, junction, path[i - 1], claimed, mouthAccumulation);
                    if (branchCell < 0 || IsPadCell(padCore, branchCell))
                        continue;

                    var branch = TraceUpstream(flow, branchCell, MaxBranchCells, stopAtHighland: false);
                    if (branch.Count < MinBranchCells || branch[0] == branchCell)
                        continue;
                    if (flow.Ground(branch[0]) < flow.HighlandHeightMeters)
                        branch = TraceUpstream(flow, branchCell, MaxBranchCells, stopAtHighland: true);
                    if (branch.Count < MinBranchCells || branch[0] == branchCell)
                        continue;
                    if (CrossesAnotherTrunk(flow, branch, trunkOf, t))
                        continue;
                    if (flow.Ground(branch[0]) < flow.HighlandHeightMeters)
                        continue;
                    if (TouchesPad(padCore, branch))
                        continue;

                    var course = BuildBranchCourse(flow, branch, path, i, seed, tributaries.Count * 197 + 41);
                    if (course.Count < 2)
                        continue;

                    var channel = new PlannedRiverChannel
                    {
                        Course = course.ToArray(),
                        StableId = IdFor(seed, branch[0], 0x71 + tributaries.Count),
                        SystemStableId = trunk.Channel.StableId,
                        ParentStableId = trunk.Channel.StableId,
                        Kind = RiverKind.Tributary,
                        HasConfluence = true,
                        ConfluenceXZ = center,
                        FlowAccumulation = flow.AccumulationAt(branchCell),
                        SourceHeightMeters = flow.Ground(branch[0])
                    };
                    Claim(flow, branch, claimed);
                    confluences.Add(center);
                    tributaries.Add(channel);
                    produced++;
                }
            }

            return tributaries;
        }

        /// <summary>
        ///     Best side catchment draining into <paramref name="junction" /> that is not the trunk's own upstream
        ///     control. Accumulation-descending with a cell-index tie-break keeps the choice deterministic.
        /// </summary>
        private static int BestBranch(
            RiverNetworkFlow flow, int junction, int trunkPredecessor, bool[] claimed, float mouthAccumulation)
        {
            var x = junction % flow.Width;
            var z = junction / flow.Width;
            var best = -1;
            var bestAccumulation = 0f;
            for (var direction = 0; direction < 8; direction++)
            {
                var nx = x + RiverNetworkFlow.StepX[direction];
                var nz = z + RiverNetworkFlow.StepZ[direction];
                if (nx < 0 || nz < 0 || nx >= flow.Width || nz >= flow.Height)
                    continue;
                var next = flow.Field.Index(nx, nz);
                if (next == trunkPredecessor || flow.FlowTo[next] != junction || claimed[next])
                    continue;
                var accumulation = flow.AccumulationAt(next);
                if (accumulation < mouthAccumulation * MinBranchAccumulationShare)
                    continue;
                if (best >= 0 && (accumulation < bestAccumulation ||
                                  accumulation == bestAccumulation && next > best))
                    continue;
                best = next;
                bestAccumulation = accumulation;
            }

            return best;
        }

        /// <summary>
        ///     Walks upstream to the top of the catchment, stopping before a headwall it cannot descend and
        ///     optionally at the first highland cell when a full trace would leave the source below that line.
        /// </summary>
        /// <remarks>
        ///     STOPPING AT THE HIGHLAND LINE made every river a short coastal stub. Walking to the ridge gives the
        ///     long mountain-to-sea courses the baseline carved, but the walk stops at a headwall rather than
        ///     climbing it, because a course up a cliff becomes a gorge with bank and freeboard failures.
        /// </remarks>
        private static List<int> TraceUpstream(
            RiverNetworkFlow flow, int start, int maxCells, bool stopAtHighland)
        {
            var path = new List<int>(64);
            var cell = start;
            while (cell >= 0 && path.Count < maxCells)
            {
                path.Add(cell);
                if (stopAtHighland && flow.Ground(cell) >= flow.HighlandHeightMeters)
                    break;
                var upstream = flow.UpstreamOf(cell);
                if (upstream < 0 || upstream == cell)
                    break;
                if (!stopAtHighland && path.Count >= MinCliffGuardCells &&
                    flow.Ground(upstream) - flow.Ground(cell) > HeadwaterCliffRiseMeters)
                    break;
                cell = upstream;
            }

            path.Reverse();
            return path;
        }

        private const int MinCliffGuardCells = 6;
        private const float HeadwaterCliffRiseMeters = 40f;

        private static float MeasurePathMeters(RiverNetworkFlow flow, List<int> path)
        {
            var length = 0f;
            for (var i = 1; i < path.Count; i++)
                length += Vector2.Distance(
                    flow.Field.CellCenterXZ(path[i - 1] % flow.Width, path[i - 1] / flow.Width),
                    flow.Field.CellCenterXZ(path[i] % flow.Width, path[i] / flow.Width));
            return length;
        }

        /// <summary>Connected pad ids, 0 for non-pad. A river may claim one pad, never two rivers the same one.</summary>
        private static int[] BuildPadIds(RiverNetworkFlow flow, bool[] padCore, out int padCount)
        {
            var count = flow.Width * flow.Height;
            var ids = new int[count];
            padCount = 0;
            if (padCore == null || padCore.Length < count)
                return ids;

            var queue = new System.Collections.Generic.Queue<int>();
            for (var start = 0; start < count; start++)
            {
                if (!padCore[start] || ids[start] != 0)
                    continue;
                padCount++;
                ids[start] = padCount;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var cell = queue.Dequeue();
                    var x = cell % flow.Width;
                    var z = cell / flow.Width;
                    if (x > 0) EnqueuePad(flow, padCore, ids, queue, cell - 1, padCount);
                    if (x < flow.Width - 1) EnqueuePad(flow, padCore, ids, queue, cell + 1, padCount);
                    if (z > 0) EnqueuePad(flow, padCore, ids, queue, cell - flow.Width, padCount);
                    if (z < flow.Height - 1) EnqueuePad(flow, padCore, ids, queue, cell + flow.Width, padCount);
                }
            }

            return ids;
        }

        private static void EnqueuePad(
            RiverNetworkFlow flow, bool[] padCore, int[] ids,
            System.Collections.Generic.Queue<int> queue, int cell, int padId)
        {
            if (cell < 0 || cell >= ids.Length || ids[cell] != 0 || !padCore[cell])
                return;
            ids[cell] = padId;
            queue.Enqueue(cell);
        }

        private static bool IsPadCell(bool[] padCore, int cell) =>
            padCore != null && cell >= 0 && cell < padCore.Length && padCore[cell];

        private static bool TouchesPad(bool[] padCore, List<int> path)
        {
            for (var i = 0; i < path.Count; i++)
                if (IsPadCell(padCore, path[i]))
                    return true;
            return false;
        }

        private static bool CrossesClaimedPad(bool[] padCore, int[] padIds, bool[] usedPads, List<int> path)
        {
            for (var i = 0; i < path.Count; i++)
            {
                if (!IsPadCell(padCore, path[i]))
                    continue;
                var padId = padIds[path[i]];
                if (padId > 0 && padId < usedPads.Length && usedPads[padId])
                    return true;
            }

            return false;
        }

        private static void ClaimPads(bool[] padCore, int[] padIds, bool[] usedPads, List<int> path)
        {
            for (var i = 0; i < path.Count; i++)
            {
                if (!IsPadCell(padCore, path[i]))
                    continue;
                var padId = padIds[path[i]];
                if (padId > 0 && padId < usedPads.Length)
                    usedPads[padId] = true;
            }
        }

        private static List<Vector2> BuildCourse(RiverNetworkFlow flow, List<int> path, int seed, int phase)
        {
            var points = new List<Vector2>(path.Count);
            for (var i = 0; i < path.Count; i++)
                points.Add(CellCenter(flow, path[i]));
            return RiverNetworkCourse.MeanderRiver(points, flow, seed, phase);
        }

        /// <summary>
        ///     A tributary guide: its own meandered branch, then the trunk's sampled tail from the junction to the
        ///     sea. The router follows the tail only so it can resolve the mouth the usual way; the routed result
        ///     is trimmed back to the confluence.
        /// </summary>
        private static List<Vector2> BuildBranchCourse(
            RiverNetworkFlow flow, List<int> branch, List<int> trunkPath, int junctionIndex, int seed, int phase)
        {
            var points = new List<Vector2>(branch.Count + trunkPath.Count);
            for (var i = 0; i < branch.Count; i++)
                points.Add(CellCenter(flow, branch[i]));
            var branchCourse = RiverNetworkCourse.MeanderRiver(points, flow, seed, phase);

            var course = new List<Vector2>(branchCourse.Count + (trunkPath.Count - junctionIndex));
            course.AddRange(branchCourse);
            for (var i = junctionIndex + 1; i < trunkPath.Count; i++)
                course.Add(CellCenter(flow, trunkPath[i]));
            return course;
        }

        private static Vector2 CellCenter(RiverNetworkFlow flow, int cell) =>
            flow.Field.CellCenterXZ(cell % flow.Width, cell / flow.Width);

        private static int[] BuildTrunkCellMap(RiverNetworkFlow flow, List<TrunkTrace> trunks)
        {
            var map = new int[flow.Width * flow.Height];
            for (var i = 0; i < map.Length; i++)
                map[i] = -1;
            for (var t = 0; t < trunks.Count; t++)
            for (var i = 0; i < trunks[t].Path.Count; i++)
                map[trunks[t].Path[i]] = t;
            return map;
        }

        private static bool CrossesAnotherTrunk(RiverNetworkFlow flow, List<int> branch, int[] trunkOf, int ownTrunk)
        {
            for (var i = 0; i < branch.Count; i++)
            {
                var owner = trunkOf[branch[i]];
                if (owner >= 0 && owner != ownTrunk)
                    return true;
            }

            return false;
        }

        private static void Claim(RiverNetworkFlow flow, List<int> branch, bool[] claimed)
        {
            for (var i = 0; i < branch.Count; i++)
                claimed[branch[i]] = true;
        }

        private static bool TooClose(List<Vector2> centers, Vector2 candidate, float separationMeters)
        {
            for (var i = 0; i < centers.Count; i++)
                if (Vector2.Distance(centers[i], candidate) < separationMeters)
                    return true;
            return false;
        }

        private static ulong IdFor(int seed, int cell, int salt)
        {
            unchecked
            {
                var hash = 1469598103934665603UL;
                hash = (hash ^ (uint)seed) * 1099511628211UL;
                hash = (hash ^ (uint)cell) * 1099511628211UL;
                hash = (hash ^ (uint)salt) * 1099511628211UL;
                return hash | 1UL;
            }
        }
    }
}
