using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    ///     Routes the MAIN rivers from the terrain's own drainage: a source is high dry ground, the course steps
    ///     down to the sea, and no settlement position is read. Towns are placed afterwards, against the water
    ///     this produced.
    /// </summary>
    public static partial class HydrologySolver
    {
        /// <summary>Main rivers per solve, longest course first. Round 104 had eleven settlement rivers plus outlets.</summary>
        private const int MaxDrainageRivers = 20;

        private const int MaxDrainageCells = 1400;
        private const int MinDrainageCourseCells = 30;
        private const float DrainageSourceFloorMeters = 10f;
        private const float DrainageSourceSeparationMeters = 600f;
        private const float DrainageMouthSeparationMeters = 1500f;
        private const float MinDrainageLengthMeters = 1500f;

        /// <summary>The first rivers reach the sea at separate mouths; later ones may join one as tributaries.</summary>
        private const int MinDrainageOceanTrunks = 4;

        /// <summary>A side stream that joins a main river may stop short of the main length.</summary>
        private const float MinDrainageSideLengthMeters = 450f;

        /// <summary>Deeper than this under the filled level the channel cannot be cut, so the hollow must be a lake.</summary>
        private const float MaxDrainageCarveFillMeters = 3f;

        /// <summary>R119: a hollow is filled only while its deepest fill stays under this.</summary>
        private const float ShallowHollowFillMeters = 10f;

        /// <summary>A carve through a hollow may not climb faster than this between two course cells.</summary>
        private const float MaxDrainageCarveStepRiseMeters = 0.8f;

        private const float DrainageHollowToleranceMeters = 0.5f;
        private const float DrainageFlatToleranceMeters = 0.0015f;

        /// <summary>Clockwise from north, the same table the flow solver uses.</summary>
        private static readonly int[] DrainageStepX = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] DrainageStepZ = { 1, 1, 0, -1, -1, -1, 0, 1 };

        /// <summary>One traced descent: where it started, where it reaches water, and how long it is.</summary>
        private readonly struct DrainageProbe
        {
            public readonly int Cell;
            public readonly int Mouth;
            public readonly int Length;
            public readonly float Height;

            public DrainageProbe(int cell, int mouth, int length, float height)
            {
                Cell = cell;
                Mouth = mouth;
                Length = length;
                Height = height;
            }
        }

        private enum DrainageEnd
        {
            None = 0,
            Ocean = 1,
            Lake = 2,
            River = 3
        }

        /// <summary>Stable id of a drainage main river, kept from the settlement rivers it replaces.</summary>
        private const ulong DrainageRiverStableId = 0x5249564552430000UL;

        private sealed record DrainageRiverInputs(
            LandformField Field, HydrologyProfile Profile, WorldMapBoundaryLayout Boundary, bool[] Ocean,
            bool[] PadCore, bool[] LakeCells, bool[] RiverCells, LakeRecord[] Lakes, RiverPolyline[] Rivers,
            List<string> Diagnostics, int Seed, HydrologyPlan LakePlan);

        /// <summary>What a candidate's course did at the hollows it crossed, for the round's measure line.</summary>
        private struct DrainageHollowCounts
        {
            public int LakeEnds;
            public int CarvedThrough;
            public int Dropped;
            public int LakeHollowsMet;
            public int LakeHollowsKept;
            public int LakeHollowsFilled;
            public int LakeHollowsDropped;
            public int PitsFilled;
            public float PitAreaMetersSq;
            public float DeepestFillMeters;
            public int EndLakes;
            public float EndLakeAreaMetersSq;
        }

        /// <summary>LakeBasinPlanner's smallest lake; a hollow under it is a pit, not a lake.</summary>
        private const float MinHollowLakeAreaMetersSq = 30000f;

        private static RiverPolyline[] AddDrainageRivers(float[] filled, in DrainageRiverInputs input)
        {
            var field = input.Field;
            var toOcean = BuildDrainageOceanDistance(field, input.Ocean);
            var steepest = BuildDrainageSteepest(field, filled, toOcean);
            var flatNext = BuildDrainageFlatTable(field);
            var probes = CollectDrainageCandidates(field, input.Ocean, input.PadCore, input.Profile, filled,
                steepest, flatNext);

            var results = input.Rivers == null
                ? new List<RiverPolyline>()
                : new List<RiverPolyline>(input.Rivers);
            var chosenSources = new List<Vector2>(MaxDrainageRivers);
            var chosenMouths = new List<Vector2>(MaxDrainageRivers);
            var riverCells = CopyCells(input.RiverCells, field.Width * field.Height);
            var lakeCells = CopyCells(input.LakeCells, field.Width * field.Height);
            var counts = new DrainageHollowCounts();
            var made = 0;
            for (var p = 0; p < probes.Count && made < MaxDrainageRivers; p++)
            {
                var probe = probes[p];
                var source = field.CellCenterXZ(probe.Cell % field.Width, probe.Cell / field.Width);
                if (DrainageTooClose(chosenSources, source, DrainageSourceSeparationMeters))
                    continue;
                // Until enough trunks reach the sea, a course that would only join another is passed over:
                // otherwise the first trunk takes every later candidate and the sea has one mouth.
                if (chosenMouths.Count < MinDrainageOceanTrunks && !DrainageEndsInOcean(input, probe.Mouth))
                    continue;
                var path = TrimDrainageCliffHead(field, DescendDrainagePath(field, filled, input.Ocean, steepest, flatNext, probe.Cell));
                if (path.Count < MinDrainageCourseCells)
                    continue;
                if (!TryBuildDrainageCourse(input, filled, riverCells, ref lakeCells, path, ref counts,
                        out var points, out var end, out var lakeId, out var mouth, out var lakeOutlet))
                    continue;
                // A lake the hollow created is kept even if the short river in front of it is not; its outlet
                // carries the water on and W3 needs that river in the plan.
                if (lakeOutlet != null)
                {
                    DrainageStampRiverCells(field, riverCells, lakeOutlet);
                    results.Add(lakeOutlet);
                }

                var minimum = end == DrainageEnd.River
                    ? MinDrainageSideLengthMeters
                    : MinDrainageLengthMeters;
                if (RiverRoute.MeasureLength(points) < minimum)
                    continue;
                if (end == DrainageEnd.Ocean && DrainageTooClose(chosenMouths, mouth, DrainageMouthSeparationMeters))
                    continue;

                var id = DrainageRiverStableId + (ulong)made;
                var river = BuildDrainagePolyline(input.Profile, points, id, end, lakeId);
                if (river == null)
                    continue;
                results.Add(river);
                chosenSources.Add(source);
                if (end == DrainageEnd.Ocean)
                    chosenMouths.Add(mouth);
                DrainageStampRiverCells(field, riverCells, river);

                made++;
            }

            input.Diagnostics?.Add("drainage rivers=" + made + " of " + probes.Count + " descents, " +
                                   counts.LakeEnds + " lake ends, " + counts.CarvedThrough + " carved hollows, " +
                                   counts.Dropped + " dropped at a deep hollow, " + counts.PitsFilled +
                                   " pits filled (" + counts.PitAreaMetersSq.ToString("F0") + " m2, deepest " +
                                   counts.DeepestFillMeters.ToString("F1") + " m), end lakes=" + counts.EndLakes +
                                   " (" + counts.EndLakeAreaMetersSq.ToString("F0") + " m2), lake hollows " +
                                   "met/kept/filled/dropped=" +
                                   counts.LakeHollowsMet + "/" + counts.LakeHollowsKept + "/" +
                                   counts.LakeHollowsFilled + "/" + counts.LakeHollowsDropped);
            Debug.Log("[drainage] main rivers=" + made + "/" + MaxDrainageRivers + " descents=" + probes.Count +
                      " lakes=" + (input.Lakes?.Length ?? 0) + " minCourseCells=" + MinDrainageCourseCells +
                      " floor=" + DrainageSourceFloorMeters.ToString("F0") + "m sourceSep=" +
                      DrainageSourceSeparationMeters.ToString("F0") + "m mouthSep=" +
                      DrainageMouthSeparationMeters.ToString("F0") + "m lakeEnds=" + counts.LakeEnds +
                      " carvedThrough=" + counts.CarvedThrough + " dropped=" + counts.Dropped +
                      " pitsFilled=" + counts.PitsFilled + " pitAreaM2=" + counts.PitAreaMetersSq.ToString("F0") +
                      " deepestFill=" + counts.DeepestFillMeters.ToString("F1") + " lakeMet=" +
                      counts.LakeHollowsMet + " lakeKept=" + counts.LakeHollowsKept + " lakeFilled=" +
                      counts.LakeHollowsFilled + " lakeDropped=" + counts.LakeHollowsDropped);
            if (made == 0)
                input.Diagnostics?.Add("no drainage river could be found on the filled ground");
            return results.ToArray();
        }

        /// <summary>
        ///     The longest descents on the filled ground, longest first. A source is dry high ground; its course
        ///     steps to the lowest neighbour, so it descends by construction and never climbs a ridge. No
        ///     settlement position and no dictionary order is involved.
        /// </summary>
        private static List<DrainageProbe> CollectDrainageCandidates(
            LandformField field, bool[] ocean, bool[] padCore, HydrologyProfile profile, float[] filled,
            int[] steepest, int[] flatNext)
        {
            const int stride = 4;
            var probes = new List<DrainageProbe>(4096);
            // A source is high ground, above the same 60th percentile of land the river gate calls highland;
            // a low source would make a main stem that does not count as a highland river to the sea.
            var floor = profile.SeaLevelWorldY + DrainageSourceFloorMeters;
            for (var z = 0; z < field.Height; z += stride)
            for (var x = 0; x < field.Width; x += stride)
            {
                var cell = field.Index(x, z);
                if ((ocean != null && ocean[cell]) || DrainageIsPad(padCore, cell))
                    continue;
                if (field.WorldHeights[cell] < floor)
                    continue;
                // A source already inside a hollow would drag the whole course under the ground; the walk
                // must reach the hollow and end in the lake, not be born in it.
                if (filled[cell] - field.WorldHeights[cell] > MaxDrainageCarveFillMeters)
                    continue;
                var path = DescendDrainagePath(field, filled, ocean, steepest, flatNext, cell);
                if (path.Count < MinDrainageCourseCells)
                    continue;
                probes.Add(new DrainageProbe(cell, path[path.Count - 1], path.Count, field.WorldHeights[cell]));
            }

            probes.Sort((a, b) =>
            {
                var aOcean = DrainageEndsInOceanProbe(a, ocean);
                var bOcean = DrainageEndsInOceanProbe(b, ocean);
                if (aOcean != bOcean)
                    return aOcean ? -1 : 1;
                // The first trunk mouths should come from the highest sources: that is what the gate calls a
                // highland river to the sea.
                if (aOcean)
                {
                    var height = b.Height.CompareTo(a.Height);
                    if (height != 0)
                        return height;
                }

                var length = b.Length.CompareTo(a.Length);
                return length != 0 ? length : a.Cell.CompareTo(b.Cell);
            });
            return probes;
        }

        private static bool DrainageEndsInOcean(in DrainageRiverInputs input, int cell) =>
            input.Ocean != null && cell >= 0 && cell < input.Ocean.Length && input.Ocean[cell];

        private static bool DrainageEndsInOceanProbe(DrainageProbe probe, bool[] ocean) =>
            ocean != null && probe.Mouth >= 0 && probe.Mouth < ocean.Length && ocean[probe.Mouth];

        /// <summary>
        ///     Steps down the depression-filled surface until the sea is reached. On a filled flat, where no
        ///     neighbour is lower, the nearest outlet of the same level is found once and followed; that is
        ///     what gets a course across a dammed hollow and on through its saddle.
        /// </summary>
        private static List<int> DescendDrainagePath(
            LandformField field, float[] filled, bool[] ocean, int[] steepest, int[] flatNext, int source)
        {
            var path = new List<int>(256);
            var cell = source;
            for (var step = 0; step < MaxDrainageCells; step++)
            {
                path.Add(cell);
                if (ocean != null && cell < ocean.Length && ocean[cell])
                    return path;
                var next = steepest[cell];
                if (next < 0)
                    next = DrainageFlatStep(field, filled, steepest, flatNext, cell);
                if (next < 0)
                    return new List<int>();
                cell = next;
            }

            return new List<int>();
        }

        /// <summary>
        ///     The descent itself is the course: its points are the polyline, no search is run again. A hollow
        ///     ends the course in a lake: an already planned one, or a new one the lake planner makes from the
        ///     filled ground, whose own outlet river carries the water on. Shallow hollows are cut through, and a
        ///     candidate is rejected only when no lake may be made there.
        /// </summary>
        private static bool TryBuildDrainageCourse(
            in DrainageRiverInputs input, float[] filled, bool[] riverCells, ref bool[] lakeCells, List<int> path,
            ref DrainageHollowCounts counts,
            out List<Vector2> points, out DrainageEnd end, out ulong lakeId, out Vector2 mouth,
            out RiverPolyline lakeOutlet)
        {
            points = null;
            end = DrainageEnd.None;
            lakeId = 0;
            mouth = Vector2.zero;
            lakeOutlet = null;
            var last = path.Count - 1;
            if (input.Ocean != null && path[last] < input.Ocean.Length && input.Ocean[path[last]])
                end = DrainageEnd.Ocean;
            var stop = last;
            for (var i = 1; i < path.Count; i++)
            {
                var cell = path[i];
                if (lakeCells != null && cell < lakeCells.Length && lakeCells[cell])
                {
                    end = DrainageEnd.Lake;
                    stop = i;
                    lakeId = DrainageLakeAt(CurrentLakes(input), input.Field, cell);
                    break;
                }

                if (riverCells == null || cell >= riverCells.Length || !DrainageTouchesRiver(riverCells, input.Field.Width, cell))
                    continue;
                end = DrainageEnd.River;
                stop = i;
                break;
            }

            // The hollow run that touches a lake is the lake basin itself; it is not a channel to cut and it
            // is not a reason to make a second lake.
            var scanEnd = stop;
            if (end == DrainageEnd.Lake || end == DrainageEnd.River)
                while (scanEnd > 0 && DrainageFillDepth(input.Field, filled, path[scanEnd - 1]) >
                       DrainageHollowToleranceMeters)
                    scanEnd--;

            var i0 = 0;
            while (i0 < scanEnd)
            {
                if (DrainageFillDepth(input.Field, filled, path[i0]) <= DrainageHollowToleranceMeters)
                {
                    i0++;
                    continue;
                }

                var depth = 0f;
                var deepest = path[i0];
                var j = i0;
                while (j < scanEnd)
                {
                    var runDepth = DrainageFillDepth(input.Field, filled, path[j]);
                    if (runDepth <= DrainageHollowToleranceMeters)
                        break;
                    if (runDepth > depth)
                    {
                        depth = runDepth;
                        deepest = path[j];
                    }

                    j++;
                }

                if (depth > MaxDrainageCarveFillMeters)
                {
                    // R119: a hollow is filled only while the fill stays shallow. A deeper one gets an end
                    // lake at its own floor instead, so a valley is never turned into a flat plateau.
                    if (depth > ShallowHollowFillMeters)
                    {
                        // A lake-sized hollow still joins the eight largest lakes when one is free; only
                        // the rest of the deep hollows get the small end lake at their floor.
                        if (LakeBasinPlanner.TryAddHollowLake(input.LakePlan, input.Field, input.Profile,
                                filled, deepest, input.PadCore, out var newLakeId, out var newOutlet,
                                out _, out _, out _))
                        {
                            counts.LakeHollowsMet++;
                            counts.LakeHollowsKept++;
                            end = DrainageEnd.Lake;
                            lakeId = newLakeId;
                            lakeOutlet = newOutlet;
                            lakeCells = WaterClassMask(input.LakePlan, WorldWaterClass.Lake);
                            stop = i0;
                            break;
                        }

                        counts.LakeHollowsMet++;
                        if (LakeBasinPlanner.TryAddEndLake(input.LakePlan, input.Field, input.Profile, filled,
                                deepest, input.PadCore, out var endLakeId, out var endLakeArea))
                        {
                            counts.EndLakes++;
                            counts.EndLakeAreaMetersSq += endLakeArea;
                            end = DrainageEnd.Lake;
                            lakeId = endLakeId;
                            lakeOutlet = null;
                            lakeCells = WaterClassMask(input.LakePlan, WorldWaterClass.Lake);
                            stop = i0;
                            break;
                        }

                        // No lake is possible here: the walk still crosses, and the carve follows the ground.
                        counts.LakeHollowsDropped++;
                        counts.CarvedThrough++;
                        i0 = j;
                        continue;
                    }

                    // shortcut: an over-area hollow is a mountain valley, not a pit; raising kilometres of it
                    // costs more than the map budget, so the walk crosses it as before.
                    if (LakeBasinPlanner.TryFillShallowHollow(input.Field, filled, deepest, input.PadCore,
                            input.LakePlan?.WaterClass, riverCells, ShallowHollowFillMeters,
                            out var filledArea, out var deepestFill))
                    {
                        counts.PitsFilled++;
                        counts.PitAreaMetersSq += filledArea;
                        if (deepestFill > counts.DeepestFillMeters)
                            counts.DeepestFillMeters = deepestFill;
                        counts.LakeHollowsFilled++;
                        LakeBasinPlanner.AddHollowFillFall(input.Field, filled, path, i0, j);
                        counts.CarvedThrough++;
                        i0 = j;
                        continue;
                    }

                    counts.CarvedThrough++;
                    i0 = j;
                    continue;
                }

                counts.CarvedThrough++;
                i0 = j;
            }

            if (end == DrainageEnd.Lake)
                counts.LakeEnds++;
            points = new List<Vector2>(stop + 2);
            // One control per course cell: a two-cell stride hides a metre of climb between controls and the
            // carve then reads a smoother bed than the descent actually walked.
            for (var i = 0; i <= stop; i++)
                points.Add(input.Field.CellCenterXZ(path[i] % input.Field.Width, path[i] / input.Field.Width));
            var stopPoint = input.Field.CellCenterXZ(path[stop] % input.Field.Width, path[stop] / input.Field.Width);
            if (points[points.Count - 1] != stopPoint)
                points.Add(stopPoint);
            if (end == DrainageEnd.Ocean)
                mouth = points[points.Count - 1];
            return true;
        }

        private static LakeRecord[] CurrentLakes(in DrainageRiverInputs input) =>
            input.LakePlan?.Lakes ?? input.Lakes;

        private static float DrainageFillDepth(LandformField field, float[] filled, int cell) =>
            filled[cell] - field.WorldHeights[cell];

        private static RiverPolyline BuildDrainagePolyline(
            HydrologyProfile profile, List<Vector2> points, ulong stableId, DrainageEnd end, ulong lakeId)
        {
            if (points == null || points.Count < 2)
                return null;
            var widths = new float[points.Count];
            var depths = new float[points.Count];
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] = profile.RiverWidthMeters;
                depths[i] = profile.MaxRiverDepthMeters;
            }

            return new RiverPolyline
            {
                StableId = stableId,
                RiverSystemStableId = stableId,
                Kind = end == DrainageEnd.River ? RiverKind.Tributary : RiverKind.MainStem,
                PointsXZ = points.ToArray(),
                WidthMeters = widths,
                DepthMeters = depths,
                FlowAccumulation = points.Count,
                HasOceanMouth = end == DrainageEnd.Ocean,
                OceanMouthXZ = end == DrainageEnd.Ocean ? points[points.Count - 1] : Vector2.zero,
                HasConfluence = end == DrainageEnd.River,
                ConfluenceXZ = end == DrainageEnd.River ? points[points.Count - 1] : Vector2.zero,
                JoinLakeStableId = end == DrainageEnd.Lake ? lakeId : 0UL
            };
        }

        private static ulong DrainageLakeAt(LakeRecord[] lakes, LandformField field, int cell)
        {
            if (lakes == null)
                return 0UL;
            var point = field.CellCenterXZ(cell % field.Width, cell / field.Width);
            for (var i = 0; i < lakes.Length; i++)
                if (lakes[i] != null && lakes[i].BoundsXZ.Contains(point))
                    return lakes[i].StableId;
            return 0UL;
        }

        private static bool DrainageIsPad(bool[] padCore, int cell) =>
            padCore != null && cell >= 0 && cell < padCore.Length && padCore[cell];

        // R186i: a descent beside a river one cell over never lands on its cell, so it joins on contact.
        private static bool DrainageTouchesRiver(bool[] riverCells, int width, int cell)
        {
            var x = cell % width;
            var z = cell / width;
            for (var dz = -1; dz <= 1; dz++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var n = (z + dz) * width + x + dx;
                if (x + dx >= 0 && x + dx < width && n >= 0 && n < riverCells.Length && riverCells[n])
                    return true;
            }

            return false;
        }

        private static bool DrainageTooClose(List<Vector2> centers, Vector2 candidate, float separationMeters)
        {
            for (var i = 0; i < centers.Count; i++)
                if (Vector2.Distance(centers[i], candidate) < separationMeters)
                    return true;
            return false;
        }
    }
}
