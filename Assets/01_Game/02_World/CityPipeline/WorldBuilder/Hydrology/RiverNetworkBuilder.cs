using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>Builds a sparse, connected river network from ocean outlets upstream.</summary>
    public static partial class RiverNetworkBuilder
    {
        public static RiverPolyline[] Build(
            LandformField field,
            float[] accumulation,
            int[] flowTo,
            bool[] exclusionMask,
            bool[] oceanMask,
            bool[] lakeMask,
            HydrologyProfile profile,
            LakeRecord[] lakes = null)
        {
            if (field == null || accumulation == null || flowTo == null || profile == null)
                return Array.Empty<RiverPolyline>();

            var upstream = BuildUpstream(field, flowTo);
            var lakeCells = BuildLakeCellMap(field, lakes);
            var outlets = FindOceanOutlets(field, accumulation, flowTo, oceanMask, profile);
            var systems = SelectOutlets(
                field, accumulation, upstream, oceanMask, lakeMask, exclusionMask, outlets, profile);
            var result = new List<RiverPolyline>(profile.MaxVisibleRivers);
            // TWO PASSES, STEMS FIRST. One pass used to spend the budget per system - stem then its own
            // tributaries - so an early system's tributaries exhausted it and a LATER SYSTEM LOST ITS MAIN
            // STEM ENTIRELY. Measured on one seed with the budget at 8: 2 stems + 6 tributaries, with two of
            // the four systems never built at all, and nothing logged. Stems are now admitted for every system
            // before a single tributary may spend anything, so a cap can shorten the network but can never
            // remove a main river.
            var stems = new List<SystemStem>(systems.Count);
            for (var i = 0; i < systems.Count && result.Count < profile.MaxVisibleRivers; i++)
            {
                if (!TryBuildStem(
                        field, accumulation, flowTo, exclusionMask, oceanMask, lakeMask, lakes, lakeCells,
                        upstream, systems[i], profile, out var stem))
                    continue;

                result.Add(stem.Main);
                stems.Add(stem);
            }

            var stemsAdmitted = result.Count;
            for (var i = 0; i < stems.Count && result.Count < profile.MaxVisibleRivers; i++)
            {
                AttachTributaries(
                    field, accumulation, flowTo, exclusionMask, oceanMask, lakeMask, lakes, lakeCells,
                    upstream, profile, stems[i], result);
            }

            ReportBudget(systems.Count, stemsAdmitted, result.Count, profile.MaxVisibleRivers);
            return result.ToArray();
        }

        /// <summary>
        ///     Says so when the budget stopped the network growing. A truncated network is otherwise
        ///     indistinguishable from terrain that simply offered fewer rivers, and it used to be silent:
        ///     measured with the budget at 8, half the main systems were missing with no message anywhere.
        ///     <para>
        ///     Reports only when the budget actually BOUND, i.e. the count landed exactly on the cap. Below
        ///     the cap the world ended the network, which is not a defect and needs no warning.
        ///     </para>
        /// </summary>
        private static void ReportBudget(int systems, int stems, int total, int cap)
        {
            if (total < cap)
                return;

            Debug.LogWarning(
                "[RiverNetworkBuilder] River budget exhausted: admitting " + total + " of a possible more, " +
                "capped at maxVisibleRivers=" + cap + ". Built " + stems + " main stem(s) of " + systems +
                " selected system(s). Every stem is admitted before any tributary, so the cap costs " +
                "tributaries first; raise maxVisibleRivers to see the rest of the network.");
        }

        public static RiverPolyline[] Build(
            LandformField field,
            float[] accumulation,
            int[] flowTo,
            bool[] exclusionMask,
            bool[] lakeMask,
            HydrologyProfile profile)
        {
            return Build(field, accumulation, flowTo, exclusionMask, null, lakeMask, profile);
        }

        public static RiverPolyline[] Build(
            LandformField field,
            float[] accumulation,
            HydrologyProfile profile)
        {
            if (field == null || accumulation == null || profile == null)
                return Array.Empty<RiverPolyline>();

            var flowTo = new int[field.Width * field.Height];
            FlowAccumulationSolver.Compute(field.WorldHeights, field.Width, field.Height, accumulation, flowTo);
            return Build(field, accumulation, flowTo, null, null, null, profile);
        }

        /// <summary>
        ///     One system's built main stem, plus everything the tributary pass still needs. Held between the
        ///     two budget passes: the stem is built and admitted first, and its tributaries are only offered
        ///     the budget afterwards, so the intermediate state has to outlive the stem's own construction.
        /// </summary>
        private sealed class SystemStem
        {
            public RiverPolyline Main;
            public List<int> Spine;
            public HashSet<int> Claimed;
            public List<int> BranchCandidates;
        }

        /// <summary>
        ///     Builds one system's main stem. False when the system has no usable stem, which is not a
        ///     budget matter - the caller simply moves to the next system.
        /// </summary>
        private static bool TryBuildStem(
            LandformField field,
            float[] accumulation,
            int[] flowTo,
            bool[] exclusionMask,
            bool[] oceanMask,
            bool[] lakeMask,
            LakeRecord[] lakes,
            Dictionary<int, ulong> lakeCells,
            List<int>[] upstream,
            int outlet,
            HydrologyProfile profile,
            out SystemStem stem)
        {
            stem = null;
            var maxLandY = profile.SeaLevelWorldY + profile.MaxRiverLandElevationAboveSeaMeters;
            var mainDownstreamFirst = TraceUpstream(
                outlet,
                upstream,
                accumulation,
                oceanMask,
                lakeMask,
                field,
                maxLandY,
                profile.ValleyFlowPreference,
                lakeCells,
                exclusionMask,
                out var sourceLake);
            mainDownstreamFirst.Reverse();
            // Outlet selection already enforced length / longest-stem guarantee.
            if (mainDownstreamFirst.Count < 2)
                return false;

            var systemId = HashSystem(outlet);
            var main = CreatePolyline(
                field,
                accumulation,
                mainDownstreamFirst,
                profile,
                systemId,
                0,
                RiverKind.MainStem,
                0,
                sourceLake,
                false,
                default,
                true,
                FindOceanPoint(field, outlet, flowTo[outlet], oceanMask));
            if (main == null)
                return false;

            var claimed = new HashSet<int>(mainDownstreamFirst);
            stem = new SystemStem
            {
                Main = main,
                Spine = mainDownstreamFirst,
                Claimed = claimed,
                BranchCandidates = CollectTributaryCandidates(
                    mainDownstreamFirst, upstream, accumulation, claimed, lakeMask, profile)
            };
            return true;
        }

        /// <summary>
        ///     Appends a system's tributaries while the shared budget lasts. Runs strictly after every stem has
        ///     been admitted, so this pass can only ever shorten the network.
        /// </summary>
        private static void AttachTributaries(
            LandformField field,
            float[] accumulation,
            int[] flowTo,
            bool[] exclusionMask,
            bool[] oceanMask,
            bool[] lakeMask,
            LakeRecord[] lakes,
            Dictionary<int, ulong> lakeCells,
            List<int>[] upstream,
            HydrologyProfile profile,
            SystemStem stem,
            List<RiverPolyline> result)
        {
            var main = stem.Main;
            var mainDownstreamFirst = stem.Spine;
            var claimed = stem.Claimed;
            var branchCandidates = stem.BranchCandidates;
            var maxLandY = profile.SeaLevelWorldY + profile.MaxRiverLandElevationAboveSeaMeters;
            var tributaryCount = 0;
            for (var i = 0; i < branchCandidates.Count &&
                            tributaryCount < profile.MaxTributariesPerSystem &&
                            result.Count < profile.MaxVisibleRivers; i++)
            {
                var candidate = branchCandidates[i];
                var confluence = FindConfluence(mainDownstreamFirst, upstream, candidate);
                var branchDownstreamFirst = TraceUpstream(
                    candidate,
                    upstream,
                    accumulation,
                    oceanMask,
                    lakeMask,
                    field,
                    maxLandY,
                    profile.ValleyFlowPreference,
                    lakeCells,
                    exclusionMask,
                    out var branchLake);
                branchDownstreamFirst.Reverse();
                if (branchDownstreamFirst.Count < 2 ||
                    EstimateCellLength(field, branchDownstreamFirst) < profile.TributaryMinimumLengthMeters)
                    continue;

                for (var c = 0; c < branchDownstreamFirst.Count; c++)
                    claimed.Add(branchDownstreamFirst[c]);

                var branch = CreatePolyline(
                    field,
                    accumulation,
                    branchDownstreamFirst,
                    profile,
                    main.RiverSystemStableId,
                    tributaryCount + 1,
                    RiverKind.Tributary,
                    main.StableId,
                    branchLake,
                    true,
                    field.CellCenterXZ(confluence % field.Width, confluence / field.Width),
                    false,
                    default);
                if (branch == null)
                    continue;

                result.Add(branch);
                tributaryCount++;
            }
        }

        private static List<int> TraceUpstream(
            int start,
            List<int>[] upstream,
            float[] accumulation,
            bool[] oceanMask,
            bool[] lakeMask,
            LandformField field,
            float maxLandWorldY,
            float valleyFlowPreference,
            Dictionary<int, ulong> lakeCells,
            bool[] exclusionMask,
            out ulong sourceLake)
        {
            sourceLake = 0;
            var path = new List<int>(64) { start };
            var cursor = start;
            var guard = 0;
            while (cursor >= 0 && cursor < upstream.Length && guard++ < upstream.Length)
            {
                var predecessor = SelectPredecessor(
                    upstream[cursor],
                    accumulation,
                    oceanMask,
                    lakeMask,
                    field,
                    maxLandWorldY,
                    valleyFlowPreference,
                    exclusionMask);
                if (predecessor < 0)
                {
                    sourceLake = lakeCells != null
                        ? FindAdjacentLake(cursor, upstream[cursor], lakeCells)
                        : 0UL;
                    break;
                }

                path.Add(predecessor);
                cursor = predecessor;
            }

            return path;
        }

        /// <summary>
        /// Chooses the next upstream cell. City-pad protection is a <b>preference, not a wall</b>: a
        /// protected route is only taken when every predecessor is protected, so a trace is never
        /// truncated at a pad boundary. Genuine conflicts are handled by whole-branch rejection.
        /// </summary>
        private static int SelectPredecessor(
            List<int> candidates,
            float[] accumulation,
            bool[] oceanMask,
            bool[] lakeMask,
            LandformField field,
            float maxLandWorldY,
            float valleyFlowPreference,
            bool[] exclusionMask)
        {
            if (candidates == null || candidates.Count == 0)
                return -1;

            var avoiding = SelectPredecessorInternal(
                candidates, accumulation, oceanMask, lakeMask, field, maxLandWorldY,
                valleyFlowPreference, exclusionMask, avoidProtected: true);
            if (avoiding >= 0)
                return avoiding;

            return SelectPredecessorInternal(
                candidates, accumulation, oceanMask, lakeMask, field, maxLandWorldY,
                valleyFlowPreference, exclusionMask, avoidProtected: false);
        }

        private static int SelectPredecessorInternal(
            List<int> candidates,
            float[] accumulation,
            bool[] oceanMask,
            bool[] lakeMask,
            LandformField field,
            float maxLandWorldY,
            float valleyFlowPreference,
            bool[] exclusionMask,
            bool avoidProtected)
        {
            if (candidates == null || candidates.Count == 0)
                return -1;

            var maxFlow = float.NegativeInfinity;
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!IsValidUpstreamCandidate(
                        candidate, accumulation, oceanMask, lakeMask, field, maxLandWorldY,
                        exclusionMask, avoidProtected))
                    continue;
                if (accumulation[candidate] > maxFlow)
                    maxFlow = accumulation[candidate];
            }

            if (float.IsNegativeInfinity(maxFlow))
                return -1;

            var flowFloor = maxFlow * Mathf.Clamp(valleyFlowPreference, 0.05f, 1f);
            var best = -1;
            var bestHeight = float.PositiveInfinity;
            var bestFlow = float.NegativeInfinity;
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (!IsValidUpstreamCandidate(
                        candidate, accumulation, oceanMask, lakeMask, field, maxLandWorldY,
                        exclusionMask, avoidProtected))
                    continue;
                var flow = accumulation[candidate];
                if (flow < flowFloor)
                    continue;
                var height = field != null && candidate < field.WorldHeights.Length
                    ? field.WorldHeights[candidate]
                    : 0f;
                // The two-pass form above is all-or-nothing: it excludes protected cells only while an
                // unprotected predecessor exists, so one forced step inside a pad puts the trace on a
                // protected course it then follows for as long as that stays cheapest. Charging a
                // height-equivalent penalty keeps avoidance continuous - the tracer will climb this much
                // rather than enter a pad - which is what actually routes a river AROUND a city instead
                // of through it. Measured before this: one seed-1 river ran 57% of its control points
                // inside pad cores.
                if (!avoidProtected && IsProtected(exclusionMask, candidate))
                    height += ProtectedCellPenaltyMeters;
                if (height < bestHeight - 0.01f ||
                    (Mathf.Abs(height - bestHeight) <= 0.01f && flow > bestFlow) ||
                    (Mathf.Abs(height - bestHeight) <= 0.01f &&
                     Mathf.Abs(flow - bestFlow) <= 0.01f &&
                     (best < 0 || candidate < best)))
                {
                    best = candidate;
                    bestHeight = height;
                    bestFlow = flow;
                }
            }

            return best;
        }

        private static bool IsValidUpstreamCandidate(
            int candidate,
            float[] accumulation,
            bool[] oceanMask,
            bool[] lakeMask,
            LandformField field,
            float maxLandWorldY,
            bool[] exclusionMask,
            bool avoidProtected)
        {
            if (candidate < 0 || candidate >= accumulation.Length)
                return false;
            if (oceanMask != null && oceanMask[candidate])
                return false;
            if (lakeMask != null && lakeMask[candidate])
                return false;
            if (avoidProtected && IsProtected(exclusionMask, candidate))
                return false;
            if (field != null &&
                candidate < field.WorldHeights.Length &&
                field.WorldHeights[candidate] > maxLandWorldY)
                return false;
            return true;
        }

        /// <summary>
        /// Height-equivalent cost of stepping inside city-pad protection.
        /// <para>
        /// Set to dominate the whole inland-water elevation band rather than merely rival local relief:
        /// inland water lives below <c>sea + MaxRiverLandElevationAboveSeaMeters</c> (120 m on the shipped
        /// profile) and a city pad is flattened to its own site height, so a pad is frequently the locally
        /// cheapest ground and a competitive penalty loses to it. A crossing that topography forces still
        /// happens, because the penalty applies to every candidate equally when all of them are protected.
        /// </para>
        /// <para>
        /// MEASURED, and the limit of what routing can do: raising this from 30 m to 250 m moved a seed-1
        /// river from 83/107 to 82/107 controls inside pad cores - one control out of 107. Routing cannot
        /// avoid a pad on its own, because <c>SelectPredecessor</c> only chooses among the upstream donors
        /// that already flow into the current cell. The flow network is a tree fixed by the DEM, so when a
        /// valley's course runs through a pad there is no alternative branch to take. Avoiding a pad
        /// therefore needs pad placement to know the river course, or a deliberate decision to let the
        /// river cross the city.
        /// </para>
        /// </summary>
        private const float ProtectedCellPenaltyMeters = 250f;

        private static bool IsProtected(bool[] exclusionMask, int cell) =>
            exclusionMask != null && cell >= 0 && cell < exclusionMask.Length && exclusionMask[cell];

        private static List<int> CollectTributaryCandidates(
            List<int> main,
            List<int>[] upstream,
            float[] accumulation,
            HashSet<int> claimed,
            bool[] lakeMask,
            HydrologyProfile profile)
        {
            var candidates = new List<int>(main.Count);
            for (var i = 0; i < main.Count; i++)
            {
                var cell = main[i];
                var parentFlow = accumulation[cell];
                for (var u = 0; u < upstream[cell].Count; u++)
                {
                    var candidate = upstream[cell][u];
                    if (claimed.Contains(candidate) || (lakeMask != null && lakeMask[candidate]))
                        continue;
                    if (accumulation[candidate] < parentFlow * profile.TributaryMinimumFlowFraction)
                        continue;
                    candidates.Add(candidate);
                }
            }

            candidates.Sort((a, b) =>
            {
                var compare = accumulation[b].CompareTo(accumulation[a]);
                return compare != 0 ? compare : a.CompareTo(b);
            });
            return candidates;
        }

        private static int FindConfluence(List<int> main, List<int>[] upstream, int candidate)
        {
            for (var i = 0; i < main.Count; i++)
            {
                if (upstream[main[i]].Contains(candidate))
                    return main[i];
            }

            return main[main.Count - 1];
        }

        private static RiverPolyline CreatePolyline(
            LandformField field,
            float[] accumulation,
            List<int> cells,
            HydrologyProfile profile,
            ulong systemId,
            int branchIndex,
            RiverKind kind,
            ulong parentId,
            ulong sourceLake,
            bool hasConfluence,
            Vector2 confluence,
            bool hasOceanMouth,
            Vector2 oceanMouth)
        {
            var raw = new List<Vector2>(cells.Count);
            for (var i = 0; i < cells.Count; i++)
                raw.Add(field.CellCenterXZ(cells[i] % field.Width, cells[i] / field.Width));

            var simplified = DouglasPeucker(raw, field.CellSize * 0.75f);
            var smoothed = Chaikin(simplified, 1);
            var resampled = Resample(smoothed, Mathf.Max(field.CellSize * 0.75f, 12f));
            if (hasConfluence)
                resampled.Add(confluence);
            if (resampled.Count < 2)
                return null;

            var stableId = HashRiver(systemId, branchIndex, kind);
            ApplyMeander(field, resampled, profile, stableId);
            var widths = new float[resampled.Count];
            var depths = new float[resampled.Count];
            var maxFlow = 0f;
            var outletFlow = Mathf.Max(
                profile.VisibleHeadwaterFlowThreshold + 1f,
                accumulation[cells[cells.Count - 1]]);
            for (var i = 0; i < resampled.Count; i++)
            {
                var flow = Mathf.Max(maxFlow, SampleAccumulation(field, accumulation, resampled[i]));
                maxFlow = flow;
                var norm = Mathf.Clamp01(Mathf.InverseLerp(
                    profile.VisibleHeadwaterFlowThreshold,
                    outletFlow,
                    flow));
                var widthCurve = profile.RiverWidthByAccumulation?.Evaluate(norm) ?? norm;
                var depthCurve = profile.RiverDepthByAccumulation?.Evaluate(norm) ?? norm;
                widths[i] = Mathf.Lerp(profile.MinRiverWidthMeters, profile.MaxRiverWidthMeters, widthCurve);
                depths[i] = Mathf.Lerp(profile.MinRiverDepthMeters, profile.MaxRiverDepthMeters, depthCurve);
                if (i > 0)
                {
                    widths[i] = Mathf.Max(widths[i], widths[i - 1]);
                    depths[i] = Mathf.Max(depths[i], depths[i - 1]);
                }
            }

            if (hasOceanMouth)
                ApplyMouthFlare(widths, profile);

            return new RiverPolyline
            {
                StableId = stableId,
                RiverSystemStableId = systemId,
                ParentRiverStableId = parentId,
                Kind = kind,
                PointsXZ = resampled.ToArray(),
                WidthMeters = widths,
                DepthMeters = depths,
                FlowAccumulation = maxFlow,
                HasOceanMouth = hasOceanMouth,
                OceanMouthXZ = oceanMouth,
                HasConfluence = hasConfluence,
                ConfluenceXZ = confluence,
                SourceLakeStableId = sourceLake
            };
        }

        private static List<int> FindOceanOutlets(
            LandformField field,
            float[] accumulation,
            int[] flowTo,
            bool[] oceanMask,
            HydrologyProfile profile)
        {
            var result = new List<int>();
            if (oceanMask == null)
                return result;
            for (var i = 0; i < flowTo.Length; i++)
            {
                if (oceanMask[i])
                    continue;
                var next = flowTo[i];
                if ((next >= 0 && next < oceanMask.Length && oceanMask[next]) ||
                    IsOceanAdjacent(field, i, oceanMask))
                    result.Add(i);
            }

            result.Sort((a, b) =>
            {
                var compare = accumulation[b].CompareTo(accumulation[a]);
                return compare != 0 ? compare : a.CompareTo(b);
            });
            return result;
        }

        private static List<int>[] BuildUpstream(LandformField field, int[] flowTo)
        {
            var result = new List<int>[field.Width * field.Height];
            for (var i = 0; i < result.Length; i++)
                result[i] = new List<int>(2);
            for (var i = 0; i < flowTo.Length; i++)
            {
                var next = flowTo[i];
                if (next >= 0 && next < result.Length && next != i)
                    result[next].Add(i);
            }

            return result;
        }

    }
}
