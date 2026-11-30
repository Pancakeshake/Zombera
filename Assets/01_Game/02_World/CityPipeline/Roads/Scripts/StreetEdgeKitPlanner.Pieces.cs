// StreetEdgeKitPlanner pieces: which modules of each leg are kerb + footpath runs, kerb ramps or a corner pair.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>A continuous kerb + footpath run on the road-edge line: <see cref="Count"/> straight modules laid from
    /// Start to End, each (End - Start).magnitude / Count long. Broken at corners, ramps and gaps.</summary>
    public readonly struct StreetEdgeRun
    {
        public Vector2 Start { get; }
        public Vector2 End { get; }
        public int Count { get; }

        internal StreetEdgeRun(Vector2 start, Vector2 end, int count)
        {
            Start = start;
            End = end;
            Count = count;
        }
    }

    /// <summary>One block's street edge: linear runs plus the discrete pieces (ramps, corners).</summary>
    public sealed class StreetEdgePlan
    {
        public List<StreetEdgeRun> Runs { get; } = new();
        public List<StreetEdgePiece> Pieces { get; } = new();
    }

    public static partial class StreetEdgeKitPlanner
    {
        public const string KerbStraight = "SM_Kerb_Straight_02";
        public const string FootpathStraight = "SM_Footpath_Straight_02";
        public const string KerbRamp = "SM_KerbRamp_04";

        /// <summary>Kerb runs, ramps and corners for one block. A module is kerbed where a non-highway town street
        /// runs along it; a corner pair goes where both neighbouring modules are kerbed, and each leg end at a
        /// corner pair gets a kerb ramp. <paramref name="skipModule"/>(leg, k) leaves module k of a leg unkerbed
        /// (a driveway apron), which breaks the run there.</summary>
        public static StreetEdgePlan Plan(IReadOnlyList<Vector2> outline, float edgeOffsetMeters, StreetEdgeRoadIndex roads,
            System.Func<int, int, bool> skipModule = null)
        {
            var plan = new StreetEdgePlan();
            var legs = Legs(outline, edgeOffsetMeters);
            var kerbed = new List<bool[]>(legs.Count);
            for (var i = 0; i < legs.Count; i++)
                kerbed.Add(KerbedModules(legs[i], roads, i, skipModule));
            for (var i = 0; i < legs.Count; i++)
            {
                var cornerAtEnd = HasCorner(legs, kerbed, i);
                AddLeg(plan, legs[i], kerbed[i], HasCorner(legs, kerbed, (i + legs.Count - 1) % legs.Count), cornerAtEnd);
                if (cornerAtEnd)
                    AddCorner(plan.Pieces, legs[i]);
            }
            return plan;
        }

        private static bool[] KerbedModules(StreetEdgeLeg leg, StreetEdgeRoadIndex roads, int legIndex, System.Func<int, int, bool> skipModule)
        {
            var kerbed = new bool[leg.Count];
            for (var k = 0; k < leg.Count; k++)
                kerbed[k] = (skipModule == null || !skipModule(legIndex, k))
                            && roads.IsStreetEdge(leg.ModuleStart(k) + leg.Forward * (leg.Module * 0.5f));
            return kerbed;
        }

        // The corner pair at the end of leg i, joining it to leg i + 1.
        private static bool HasCorner(List<StreetEdgeLeg> legs, List<bool[]> kerbed, int i)
        {
            var next = (i + 1) % legs.Count;
            return legs[i].EndTurn != 0 && legs[i].Count > 0 && legs[next].Count > 0
                && kerbed[i][legs[i].Count - 1] && kerbed[next][0];
        }

        private static void AddLeg(StreetEdgePlan plan, StreetEdgeLeg leg, bool[] kerbed, bool cornerAtStart, bool cornerAtEnd)
        {
            var (rampStart, rampEnd) = Ramps(leg.Count, kerbed, cornerAtStart, cornerAtEnd);
            var runStart = -1;
            for (var k = 0; k <= leg.Count; k++)
            {
                var ramp = (k == 0 && rampStart) || (k == leg.Count - 2 && rampEnd);
                if (k < leg.Count && kerbed[k] && !ramp)
                {
                    runStart = runStart < 0 ? k : runStart;
                    continue;
                }
                CloseRun(plan, leg, ref runStart, k);
                if (!ramp)
                    continue;
                plan.Pieces.Add(new StreetEdgePiece(KerbRamp, leg.ModuleStart(k), YawDeg(leg.Forward), leg.Module / ModuleMeters));
                k++;
            }
        }

        // A ramp needs two kerbed modules at a corner end; at the start it also needs room left after an end ramp.
        private static (bool Start, bool End) Ramps(int count, bool[] kerbed, bool cornerAtStart, bool cornerAtEnd)
        {
            var end = cornerAtEnd && count >= 2 && kerbed[count - 2];
            return (cornerAtStart && count >= (end ? 4 : 2) && kerbed[1], end);
        }

        private static void CloseRun(StreetEdgePlan plan, StreetEdgeLeg leg, ref int runStart, int end)
        {
            if (runStart < 0)
                return;
            plan.Runs.Add(new StreetEdgeRun(leg.ModuleStart(runStart), leg.ModuleStart(end), end - runStart));
            runStart = -1;
        }

        private static void AddCorner(List<StreetEdgePiece> pieces, StreetEdgeLeg leg)
        {
            var shape = (leg.EndTurn > 0 ? "CornerOut_R" : "CornerIn_R") + (leg.EndRadius > 6f ? "12" : "06");
            var yaw = YawDeg(leg.Forward);
            pieces.Add(new StreetEdgePiece("SM_Kerb_" + shape, leg.End, yaw, 1f));
            pieces.Add(new StreetEdgePiece("SM_Footpath_" + shape, leg.End, yaw, 1f));
        }

        /// <summary>
        ///     Plans sub-segment roadside guardrail runs along eligible <see cref="StreetEdgeRun"/>s,
        ///     clipping every run and its tapered end terminals cleanly clear (&gt;= 1.5 m) past every
        ///     residential or commercial driveway crossing mouth.
        /// </summary>
        public static List<ClippedGuardrailSpan> PlanClippedGuardrailSpans(
            IReadOnlyList<StreetEdgeRun> runs,
            IReadOnlyList<Zombera.World.City.SidewalkDrivewayCrossing> crossings,
            System.Func<Vector2, Vector2, bool> needsGuardrail,
            float flareClearanceMeters = RoadMeshBuilder.GuardrailEntranceFlareClearanceMeters)
        {
            var spans = new List<ClippedGuardrailSpan>(8);
            if (runs == null || runs.Count == 0)
                return spans;

            var openings = new List<RoadsideEntranceOpening>(crossings != null ? crossings.Count : 0);
            if (crossings != null)
            {
                for (var c = 0; c < crossings.Count; c++)
                    openings.Add(RoadsideEntranceOpening.FromDrivewayCrossing(crossings[c], crossings[c].IsCommercial));
            }

            var edge = new Vector2[2];
            for (var r = 0; r < runs.Count; r++)
            {
                var run = runs[r];
                var len = Vector2.Distance(run.Start, run.End);
                if (len < 2.5f)
                    continue;
                if (needsGuardrail != null && !needsGuardrail(run.Start, run.End))
                    continue;

                edge[0] = run.Start;
                edge[1] = run.End;
                spans.AddRange(RoadMeshBuilder.ClipGuardrailRunAroundEntrances(
                    edge, 0f, len, openings, flareClearanceMeters));
            }
            return spans;
        }
    }
}
