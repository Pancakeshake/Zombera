#if UNITY_EDITOR
// WorldProbeCatalog.RiverCarve.cs
// The river carve's acceptance test, written to the owner's spec:
//
//   CENTRELINE, 200 stations: how many have the water at least `MinCentreClearanceMeters` above the terrain? That is
//   the minimum depth the channel is allowed to have, so this is the count that says whether the river is a river or
//   a wet smear.
//
//   EDGES, 400 stations (200 a side): how many have the terrain MEETING the water - between 0 and
//   `MaxEdgeMeetingMeters` above it? The edge is the ribbon's outermost sliver, and the contract is that ground rises
//   to meet the water there. Below zero means the water is standing proud of its bank (clipping into air); well above
//   zero means the ground is walling the water in and the visible channel is narrower than the ribbon drawn.
//
// WHY A PROBE. 600 terrain samples against the live world is exactly the kind of question WorldProbeCatalog exists for:
// bounded inside TerrainGridSampler, run on EditorApplication.update with no MCP request in flight, and written to a
// file. The two counts are the numbers to watch between carve changes; before this they were estimated by eye from
// screenshots, which is how a carve that digs the wrong shape survives a review.

using System.Text;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.Editor
{
    public static partial class WorldProbeCatalog
    {
        public const string RiverCarveProbe = "river-carve";

        /// <summary>Stations along the channel centreline. The owner asked for 200.</summary>
        private const int RiverCarveCentreStations = 200;

        /// <summary>Stations along the EDGES, split evenly between the two sides. The owner asked for 400.</summary>
        private const int RiverCarveEdgeStations = 400;

        /// <summary>
        ///     Fallback minimum water-above-terrain for the centreline, in metres, used only when a station carries no
        ///     requested clearance of its own.
        /// </summary>
        /// <remarks>
        ///     THE REQUIREMENT IS READ FROM THE STATION, NOT FIXED HERE. It was a hard-coded 5 m from the owner's first
        ///     spec, and when the target later became 1.75-2 m the test kept reporting failures against a requirement
        ///     nothing was trying to meet - 34 of 200 passing while the carve was in fact hitting its target. A test
        ///     that measures a stale number is worse than no test, because it looks like a result.
        /// </remarks>
        private const float RiverCarveFallbackCentreClearanceMeters = 1.75f;

        /// <summary>
        ///     How far above the water an edge sample may sit and still count as MEETING it, in metres. The owner's
        ///     number: "meet exactly at the same height or 0.1 y above it to not clip".
        /// </summary>
        private const float RiverCarveMaxEdgeMeetingMeters = 0.1f;

        /// <summary>
        ///     How far past its own required clearance the water may sit above the terrain and still count as SEATED.
        /// </summary>
        /// <remarks>
        ///     The bed is meant to be exactly <c>RequiredBedClearanceMeters</c> below the surface. A sample deeper than
        ///     that is ground the carve did not put back under the water: the channel is <c>Min(profile, natural)</c>, so
        ///     where the profile is ABOVE the natural ground nothing is written and the surface spans the gap. That is
        ///     the owner's *"it's floating in the air"*, and it is invisible to a clearance test that only checks a floor.
        /// </remarks>
        private const float RiverCarveFloatToleranceMeters = 0.5f;

        private static EditorJobResult RunRiverCarve(int sampleBudget)
        {
            var sampler = new TerrainGridSampler(sampleBudget);
            var builder = new StringBuilder();
            builder.AppendLine(sampler.Describe());
            if (!sampler.Supported)
                return EditorJobResult.Failure("sampler unsupported: " + sampler.UnsupportedReason, builder.ToString());

            var service = UnityEngine.Object.FindFirstObjectByType<WorldBuilderService>(
                UnityEngine.FindObjectsInactive.Include);
            var plan = service != null && service.Artifacts != null ? service.Artifacts.Hydrology : null;
            var footprint = plan?.FootprintPlan;
            if (footprint == null)
                return EditorJobResult.Failure(
                    "no footprint plan: build the world to CarveWaterFeatures first", builder.ToString());

            var rivers = 0;
            for (var f = 0; f < footprint.Features.Count; f++)
            {
                var feature = footprint.Features[f];
                if (feature == null || !feature.IsRiver || feature.Points.Count < 2)
                    continue;

                rivers++;
                AppendRiverCarve(builder, sampler, feature);
            }

            if (rivers == 0)
                builder.AppendLine("no river features in the footprint plan");

            builder.AppendLine(sampler.Describe());
            return EditorJobResult.Success(builder.ToString());
        }

        private static void AppendRiverCarve(
            StringBuilder builder, TerrainGridSampler sampler, InlandWaterFootprintPlan.Feature feature)
        {
            var points = feature.Points;
            var centre = SampleCentreline(sampler, points);
            var edges = SampleEdges(sampler, points);
            var curve = SampleRenderedCurve(sampler, feature);

            // Where the failures sit tells two very different stories apart: a bank that is not being built anywhere,
            // versus the mouth, where the reach is inside the ocean and a designed bank is deliberately suppressed.
            var mouth = points[points.Count - 1].CenterXZ;
            var nearMouth = 0;
            for (var i = 0; i < edges.ProudAt.Count; i++)
            {
                if (Vector2.Distance(edges.ProudAt[i], mouth) < 250f)
                    nearMouth++;
            }

            builder.Append("  EDGE failure spread: ").Append(nearMouth).Append(" of ").Append(edges.Proud)
                .Append(" proud stations are within 250m of the mouth at ").Append(mouth.ToString("F0"))
                .AppendLine();

            builder.Append("river stableId=").Append(feature.StableId)
                .Append(" controls=").Append(points.Count)
                .Append(" surfaceY=").Append(feature.SurfaceWorldY.ToString("F2"))
                .AppendLine();

            builder.Append("  CENTRELINE ").Append(RiverCarveCentreStations).Append(" stations: ")
                .Append(centre.AtLeast).Append(" at or above the station's own required clearance")
                .Append("  (worst=").Append(centre.Worst.ToString("F2")).Append("m at ")
                .Append(centre.WorstAt.ToString("F0")).Append(')')
                .AppendLine();
            builder.Append("    min=").Append(centre.Min.ToString("F2"))
                .Append("m  mean=").Append(centre.Mean.ToString("F2"))
                .Append("m  max=").Append(centre.Max.ToString("F2")).Append('m')
                .AppendLine();
            // Below zero means the WATER IS UNDER THE GROUND at the centre - a clip, not a shallow channel.
            builder.Append("    buried (clearance < 0): ").Append(centre.Buried).AppendLine();
            builder.Append("    in the lake (water over the lake's own bed - not judged): ")
                .Append(centre.InLake).AppendLine();

            builder.Append("  EDGES ").Append(RiverCarveEdgeStations).Append(" stations: ")
                .Append(edges.Meeting).Append(" meeting the water (0..")
                .Append(RiverCarveMaxEdgeMeetingMeters.ToString("F1")).Append("m above)")
                .AppendLine();
            builder.Append("    proud (water above ground, clipping into air): ").Append(edges.Proud)
                .Append("   worst proud=").Append(edges.WorstProud.ToString("F2")).Append("m at ")
                .Append(edges.WorstAt.ToString("F0"))
                .AppendLine();
            builder.Append("    walled (ground more than ")
                .Append(RiverCarveMaxEdgeMeetingMeters.ToString("F1")).Append("m above water): ").Append(edges.Walled)
                .Append("   worst wall=").Append(edges.WorstAbove.ToString("F2")).Append('m')
                .AppendLine();
            builder.Append("    in the lake (not judged): ").Append(edges.InLake).AppendLine();

            AppendRenderedCurve(builder, curve);
            AppendDrawnMesh(builder, feature);
        }

        /// <summary>
        ///     The DRAWN water mesh against the plan: the one measurement that says whether what is on screen is what the
        ///     plan describes.
        /// </summary>
        /// <remarks>
        ///     Every other number in this file is derived from the PLAN. A render of a slab hanging in the air next to a
        ///     plan that reports the water two metres above its bed can only mean one of two things - the mesh was built
        ///     from other levels, or the levels it was built from are not the ones being reported - and neither is
        ///     distinguishable from the plan alone. So read the mesh.
        /// </remarks>
        private static void AppendDrawnMesh(StringBuilder builder, InlandWaterFootprintPlan.Feature feature)
        {
            // THE RICHEST SYSTEM, NOT THE FIRST ONE FOUND. `FindFirstObjectByType` returned an instance with an empty
            // registry on a world that was visibly rendering water - which is a probe reporting "nothing is drawn" about
            // a frame full of water. Whether that is a second component or an instance whose build was skipped does not
            // matter here: a measurement that can silently pick the wrong subject is the defect this whole section is
            // about, so pick the subject that actually holds the bodies.
            var systems = UnityEngine.Object.FindObjectsByType<Zombera.World.Ocean.WorldWaterSystem>(
                UnityEngine.FindObjectsInactive.Include, UnityEngine.FindObjectsSortMode.None);
            var best = default(System.Collections.Generic.IReadOnlyList<Zombera.World.Ocean.WaterBodyRuntime>);
            for (var i = 0; i < systems.Length; i++)
            {
                var candidate = systems[i] != null ? systems[i].Bodies : null;
                if (candidate != null && (best == null || candidate.Count > best.Count))
                    best = candidate;
            }

            if (best == null || best.Count == 0)
            {
                // AN EMPTY REGISTRY IS NOT AN EMPTY SCREEN. This block reads the RUNTIME REGISTRY, and on the seed-1
                // world that registry is empty while `River_<id>` meshes are visibly rendering - so this line says the
                // registry and the drawn meshes can disagree, which is a live-query defect to chase separately. It does
                // NOT say the river is not drawn. For what is on screen, render it.
                builder.Append("  DRAWN MESH: the runtime registry holds no bodies (")
                    .Append(systems.Length)
                    .AppendLine(" WorldWaterSystem instance(s) examined) - this says nothing about what is rendered)");
                return;
            }

            var meshes = 0;
            float minY = float.MaxValue, maxY = float.MinValue;
            for (var b = 0; b < best.Count; b++)
            {
                var body = best[b];
                if (body == null || body.Kind != Zombera.World.Ocean.WaterBodyKind.River || body.MeshHost == null)
                    continue;

                var filter = body.MeshHost.GetComponent<MeshFilter>();
                var mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null)
                {
                    builder.Append("  DRAWN MESH: '").Append(body.MeshHost.name).AppendLine("' has no mesh");
                    continue;
                }

                meshes++;
                var vertices = mesh.vertices;
                for (var v = 0; v < vertices.Length; v++)
                {
                    if (vertices[v].y < minY) minY = vertices[v].y;
                    if (vertices[v].y > maxY) maxY = vertices[v].y;
                }

                builder.Append("  DRAWN MESH '").Append(body.MeshHost.name).Append("' verts=").Append(vertices.Length)
                    .Append(" baseSurfaceY=").Append(body.BaseSurfaceY.ToString("F2"))
                    .Append(" meshY=").Append(minY.ToString("F2")).Append("..").Append(maxY.ToString("F2"))
                    .Append(" vs plan surfaceY=").Append(feature.SurfaceWorldY.ToString("F2"))
                    .AppendLine();
            }

            if (meshes == 0)
            {
                builder.Append("  DRAWN MESH: ").Append(best.Count)
                    .AppendLine(" bodies registered, none of them a river with a mesh");
            }
        }

        /// <summary>The rendered ribbon's own numbers: the curve that is DRAWN, against the terrain.</summary>
        private static void AppendRenderedCurve(
            StringBuilder builder,
            (int Samples, int Buried, int Floating, float Min, float Mean, float Max, float WorstFloat, Vector2 FloatAt,
                float WorstOverLine, Vector2 OverLineAt) curve)
        {
            builder.Append("  RIBBON (rendered Catmull-Rom, ").Append(curve.Samples)
                .AppendLine(" samples) - the curve the mesh builder walks, NOT the chord between controls:");
            if (curve.Samples == 0)
            {
                builder.AppendLine("    no samples");
                return;
            }

            builder.Append("    centre clearance min=").Append(curve.Min.ToString("F2"))
                .Append("m  mean=").Append(curve.Mean.ToString("F2"))
                .Append("m  max=").Append(curve.Max.ToString("F2")).Append('m')
                .AppendLine();
            builder.Append("    buried (water under the ground): ").Append(curve.Buried)
                .Append(" of ").Append(curve.Samples).AppendLine();
            // WATER DEPTH, NOT "FLOATING" - and the label matters, because this number was read as floating water through
            // four rounds of tuning on a river whose mesh was never being rebuilt. Clearance here is `surface - ground`
            // at the ribbon's CENTRE, which is the channel's depth: a river is supposed to be above its bed. Exceeding
            // the design clearance means the bed came out deeper than asked - the carve takes the deepest claim where
            // two segments cover one cell, and passes after the carve dig again. Water actually hanging in the AIR is a
            // different measurement: the EDGES block above (ground short of the water at the ribbon's edge) and, above
            // all, whether the DRAWN mesh is under the terrain at all.
            builder.Append("    deeper than designed (depth > required + ")
                .Append(RiverCarveFloatToleranceMeters.ToString("F1")).Append("m): ")
                .Append(curve.Floating).Append(" of ").Append(curve.Samples)
                .Append("   worst=").Append(curve.WorstFloat.ToString("F2")).Append("m at ")
                .Append(curve.FloatAt.ToString("F0")).AppendLine();
            // If this is large the curve has left the line the carve was validated against, and every linear reading
            // above is describing a shape that is not on screen.
            builder.Append("    curve ABOVE its own chord by up to ").Append(curve.WorstOverLine.ToString("F2"))
                .Append("m at ").Append(curve.OverLineAt.ToString("F0")).AppendLine();
        }

        /// <summary>
        ///     Walks the ribbon the mesh builder walks and measures it against the terrain.
        /// </summary>
        /// <remarks>
        ///     Everything else in this file interpolates the control polyline. The render does not: it walks a
        ///     Catmull-Rom hull, so on the same reach the two disagree wherever the controls bend - which is exactly
        ///     where the water was reported floating. Measuring the chord and reporting on the curve is how a carve that
        ///     passes its own test still looks wrong on screen.
        /// </remarks>
        private static (int Samples, int Buried, int Floating, float Min, float Mean, float Max, float WorstFloat,
            Vector2 FloatAt, float WorstOverLine, Vector2 OverLineAt) SampleRenderedCurve(
                TerrainGridSampler sampler, InlandWaterFootprintPlan.Feature feature)
        {
            var ribbon = new WaterRibbonSampler();
            if (!InlandWaterFootprintPlan.TrySampleRenderedRibbon(
                    feature, WaterRibbonValidationSettings.Default, ribbon))
                return (0, 0, 0, 0f, 0f, 0f, 0f, Vector2.zero, 0f, Vector2.zero);

            var samples = 0;
            var buried = 0;
            var floating = 0;
            var min = float.MaxValue;
            var max = float.MinValue;
            var sum = 0f;
            var worstFloat = 0f;
            var floatAt = Vector2.zero;
            var worstOverLine = 0f;
            var overLineAt = Vector2.zero;

            for (var i = 0; i < ribbon.Count; i++)
            {
                var centre = ribbon.Center(i);
                var xz = new Vector2(centre.x, centre.z);
                if (!sampler.TrySampleHeight(xz.x, xz.y, out var ground))
                    continue;

                samples++;
                var clearance = centre.y - ground;
                sum += clearance;
                if (clearance < min) min = clearance;
                if (clearance > max) max = clearance;
                if (clearance < 0f) buried++;

                if (clearance > RequiredClearanceAt(feature, xz) + RiverCarveFloatToleranceMeters)
                {
                    floating++;
                    if (clearance > worstFloat)
                    {
                        worstFloat = clearance;
                        floatAt = xz;
                    }
                }

                var chord = ChordSurfaceAt(feature, xz);
                if (!float.IsNaN(chord) && centre.y - chord > worstOverLine)
                {
                    worstOverLine = centre.y - chord;
                    overLineAt = xz;
                }
            }

            return (samples, buried, floating, samples > 0 ? min : 0f, samples > 0 ? sum / samples : 0f, max,
                worstFloat, floatAt, worstOverLine, overLineAt);
        }

        /// <summary>Clearance the control nearest this XZ was built to, or the fallback when there is none.</summary>
        private static float RequiredClearanceAt(
            InlandWaterFootprintPlan.Feature feature, Vector2 xz)
        {
            var nearest = 0f;
            var best = float.MaxValue;
            var points = feature.Points;
            for (var i = 0; i < points.Count; i++)
            {
                var distance = (points[i].CenterXZ - xz).sqrMagnitude;
                if (distance >= best)
                    continue;
                best = distance;
                nearest = points[i].RequestedBedClearanceMeters;
            }

            return Mathf.Max(RiverCarveFallbackCentreClearanceMeters, nearest);
        }

        /// <summary>
        ///     The surface the CHORD between the two nearest controls describes at this XZ, or NaN when the polyline
        ///     cannot be projected onto.
        /// </summary>
        private static float ChordSurfaceAt(InlandWaterFootprintPlan.Feature feature, Vector2 xz)
        {
            var points = feature.Points;
            var best = float.MaxValue;
            var surface = float.NaN;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var t = InlandWaterFootprintPlan.ProjectOnto(points[i], points[i + 1], xz);
                var onSegment = Vector2.Lerp(points[i].CenterXZ, points[i + 1].CenterXZ, t);
                var distance = (onSegment - xz).sqrMagnitude;
                if (distance >= best)
                    continue;
                best = distance;
                surface = Mathf.Lerp(points[i].SurfaceWorldY, points[i + 1].SurfaceWorldY, t);
            }

            return surface;
        }

        /// <summary>Stations along the spine, each measuring water-above-terrain.</summary>
        /// <remarks>
        ///     STATIONS INSIDE THE LAKE ARE COUNTED SEPARATELY, NOT AS FAILURES. Once the course is carried into the
        ///     lake (§7.85), part of the reach is standing water over the lake's own bed, and this test's rule - water
        ///     above ground means the water is clipping into air - is a statement about a CHANNEL. Over a lake bed it
        ///     is simply what a lake is.
        ///     <para>
        ///     The count is reported rather than skipped silently, because a test that quietly drops the stations it
        ///     would fail is the §7.79 failure mode with better manners.
        ///     </para>
        /// </remarks>
        private static (int AtLeast, int Buried, int InLake, float Min, float Mean, float Max, float Worst,
            Vector2 WorstAt)
            SampleCentreline(TerrainGridSampler sampler, System.Collections.Generic.List<InlandWaterFootprintPlan.Point> points)
        {
            var atLeast = 0;
            var buried = 0;
            var inLake = 0;
            var samples = 0;
            var min = float.MaxValue;
            var max = float.MinValue;
            var sum = 0f;
            var worst = float.MaxValue;
            var worstAt = Vector2.zero;

            for (var s = 0; s < RiverCarveCentreStations; s++)
            {
                var along = s / (float)(RiverCarveCentreStations - 1) * (points.Count - 1);
                var i = Mathf.Clamp(Mathf.FloorToInt(along), 0, points.Count - 2);
                var t = along - i;
                if (points[i].InLakeOverlap || points[i + 1].InLakeOverlap)
                {
                    inLake++;
                    continue;
                }

                var xz = Vector2.Lerp(points[i].CenterXZ, points[i + 1].CenterXZ, t);
                var surface = Mathf.Lerp(points[i].SurfaceWorldY, points[i + 1].SurfaceWorldY, t);
                // The requirement is the station's own, so the test tracks the spec instead of a constant.
                var required = Mathf.Max(RiverCarveFallbackCentreClearanceMeters,
                    Mathf.Lerp(points[i].RequestedBedClearanceMeters, points[i + 1].RequestedBedClearanceMeters, t));

                if (!sampler.TrySampleHeight(xz.x, xz.y, out var ground))
                    continue;

                samples++;
                var clearance = surface - ground;
                sum += clearance;
                if (clearance < min) { min = clearance; worst = clearance; worstAt = xz; }
                if (clearance > max) max = clearance;
                if (clearance >= required) atLeast++;
                if (clearance < 0f) buried++;
            }

            return (atLeast, buried, inLake, min, samples > 0 ? sum / samples : 0f, max, worst, worstAt);
        }

        /// <summary>Stations along both rendered edges, each measuring terrain-above-water.</summary>
        /// <remarks>As <see cref="SampleCentreline" />: stations inside the lake are counted, not judged.</remarks>
        private static (int Meeting, int Proud, int Walled, int InLake, float WorstProud, float WorstAbove,
            Vector2 WorstAt, System.Collections.Generic.List<Vector2> ProudAt) SampleEdges(
            TerrainGridSampler sampler, System.Collections.Generic.List<InlandWaterFootprintPlan.Point> points)
        {
            var meeting = 0;
            var proud = 0;
            var walled = 0;
            var inLake = 0;
            var worstProud = 0f;
            var worstAbove = 0f;
            var worstAt = Vector2.zero;
            var proudAt = new System.Collections.Generic.List<Vector2>();
            var perSide = RiverCarveEdgeStations / 2;

            for (var side = -1; side <= 1; side += 2)
            {
                for (var s = 0; s < perSide; s++)
                {
                    var along = s / (float)(perSide - 1) * (points.Count - 1);
                    var i = Mathf.Clamp(Mathf.FloorToInt(along), 0, points.Count - 2);
                    var t = along - i;
                    if (points[i].InLakeOverlap || points[i + 1].InLakeOverlap)
                    {
                        inLake++;
                        continue;
                    }

                    var a = points[i];
                    var b = points[i + 1];
                    var xz = Vector2.Lerp(a.CenterXZ, b.CenterXZ, t);
                    var surface = Mathf.Lerp(a.SurfaceWorldY, b.SurfaceWorldY, t);
                    var halfWidth = Mathf.Lerp(a.TargetWetHalfWidthMeters, b.TargetWetHalfWidthMeters, t);

                    var tangent = (b.CenterXZ - a.CenterXZ).normalized;
                    var normal = new Vector2(-tangent.y, tangent.x) * side;
                    // Sample just OUTSIDE the rendered edge: that is where the ground has to have risen to the water.
                    var edge = xz + normal * (halfWidth + 0.5f);

                    if (!sampler.TrySampleHeight(edge.x, edge.y, out var ground))
                        continue;

                    var above = ground - surface;
                    if (above < 0f)
                    {
                        proud++;
                        proudAt.Add(edge);
                        if (-above > worstProud)
                        {
                            worstProud = -above;
                            worstAt = xz;
                        }
                    }
                    else if (above <= RiverCarveMaxEdgeMeetingMeters)
                    {
                        meeting++;
                    }
                    else
                    {
                        walled++;
                        if (above > worstAbove) worstAbove = above;
                    }
                }
            }

            return (meeting, proud, walled, inLake, worstProud, worstAbove, worstAt, proudAt);
        }
    }
}
#endif
