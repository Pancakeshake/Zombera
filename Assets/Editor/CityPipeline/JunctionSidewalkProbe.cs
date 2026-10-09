using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.Editor.CityPipeline
{
    /// <summary>
    ///     Bounded, read-only measurement of the city road network in the junction bench.
    /// </summary>
    /// <remarks>
    ///     Queued through <see cref="EditorJobQueue"/> so no MCP request is in flight while it runs.
    ///     Writes artifacts/junction-probe/junction-probe.txt. Touches nothing.
    ///
    ///     Every section here is REACHABLE. An earlier revision accumulated five uncalled measurement
    ///     methods, which is worse than no measurement: it reads as coverage that does not exist.
    /// </remarks>
    public static class JunctionSidewalkProbe
    {
        private const string ArtifactRelative = "artifacts/junction-probe";

        [MenuItem("Tools/World/City Junction Bench \u2014 Probe Junction & Sidewalk")]
        private static void QueueFromMenu() => Queue();

        public static void Queue()
        {
            if (!EditorJobQueue.TryBegin("city junction probe", Run, out var error))
                Debug.LogWarning("[JunctionProbe] " + error);
        }

        private static EditorJobResult Run()
        {
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (builder == null)
                return EditorJobResult.Failure("No CityPrefabRoadNetworkBuilder in the active scene.");

            var settings = ResolveSettings(builder);
            var networkRoot = builder.transform.Find(ProceduralRoadNetworkNames.NetworkRoot);
            if (networkRoot == null)
                return EditorJobResult.Failure("No ProceduralRoadNetwork under the builder \u2014 build the bench first.");

            var sb = new StringBuilder();
            sb.AppendLine("scene    = " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            sb.AppendLine("settings = " + (settings != null ? settings.name : "<none>"));

            DumpLayer(sb, ProceduralRoadNetworkNames.Asphalt, networkRoot);
            DumpLayer(sb, ProceduralRoadNetworkNames.Junctions, networkRoot);
            DumpLayer(sb, ProceduralRoadNetworkNames.Sidewalks, networkRoot);

            var asphaltVerts = CollectVertices(networkRoot.Find(ProceduralRoadNetworkNames.Asphalt));
            var roadTopY = MaxY(asphaltVerts);
            sb.AppendLine();
            sb.AppendLine("GEOMETRY  asphaltVerts=" + asphaltVerts.Count + "  roadTopY=" + F(roadTopY) + " m");

            ReportRoadLayer(sb, networkRoot, asphaltVerts, roadTopY);

            var dir = Path.Combine(Application.dataPath, "..", ArtifactRelative);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "junction-probe.txt");
            File.WriteAllText(path, sb.ToString());

            Debug.Log("[JunctionProbe] wrote " + path);
            return EditorJobResult.Success(sb.ToString());
        }

        private static RoadNetworkSettings ResolveSettings(CityPrefabRoadNetworkBuilder builder)
        {
            var field = typeof(CityPrefabRoadNetworkBuilder).GetField(
                "roadNetworkSettings",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return field != null ? field.GetValue(builder) as RoadNetworkSettings : null;
        }

        private static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

        private static void DumpLayer(StringBuilder sb, string name, Transform root)
        {
            var layer = root != null ? root.Find(name) : null;
            if (layer == null)
            {
                sb.AppendLine(name + ": <absent>");
                return;
            }

            var filters = layer.GetComponentsInChildren<MeshFilter>(true);
            var total = 0;
            for (var i = 0; i < filters.Length; i++)
                if (filters[i].sharedMesh != null)
                    total += filters[i].sharedMesh.vertexCount;

            sb.AppendLine(name + ": objects=" + filters.Length + " verts=" + total);
            for (var i = 0; i < filters.Length && i < 8; i++)
            {
                var mr = filters[i].GetComponent<MeshRenderer>();
                sb.AppendLine("  - " + filters[i].name +
                              " verts=" + (filters[i].sharedMesh != null ? filters[i].sharedMesh.vertexCount : 0) +
                              " mat=" + (mr != null && mr.sharedMaterial != null ? mr.sharedMaterial.name : "<none>"));
            }
        }

        private static List<Vector3> CollectVertices(Transform layer)
        {
            var result = new List<Vector3>(8192);
            if (layer == null)
                return result;

            var filters = layer.GetComponentsInChildren<MeshFilter>(true);
            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                for (var v = 0; v < verts.Length; v++)
                    result.Add(verts[v]);
            }

            return result;
        }

        private static float MaxY(List<Vector3> verts)
        {
            var max = float.MinValue;
            for (var i = 0; i < verts.Count; i++)
                if (verts[i].y > max)
                    max = verts[i].y;
            return max;
        }

        /// <summary>
        ///     The one measurement that matters for junctions: do two road strips occupy the same ground
        ///     at the same height, and does the paving cover what it is supposed to?
        /// </summary>
        /// <remarks>
        ///     Strip identity cannot come from the mesh - <c>combineProceduralMeshesPerLayer</c> merges
        ///     every road of one material into a single object, so an X crossing between two same-class
        ///     roads is one object. It comes from the polylines instead, which the plan rebuilds.
        /// </remarks>
        private static void ReportRoadLayer(
            StringBuilder sb,
            Transform networkRoot,
            List<Vector3> asphaltVerts,
            float roadTopY)
        {
            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            var settings = ResolveSettings(builder);
            if (builder == null || settings == null || builder.Layout == null)
            {
                sb.AppendLine("no builder/settings/layout");
                return;
            }

            RoadNetworkRuntime network;
            try
            {
                network = CityMathRoadLayoutGenerator.Generate(
                    builder.Layout, settings, builder.Layout.layoutSeed);
            }
            catch (System.Exception e)
            {
                sb.AppendLine("regenerate failed: " + e.Message);
                return;
            }

            var roads = network.Roads;
            var plan = settings.spawnJunctionFills
                ? RoadJunctionPlan.Build(roads, settings)
                : null;

            sb.AppendLine();
            sb.AppendLine("PLAN  roads=" + roads.Count +
                          "  fills=" + (plan != null ? plan.Fills.Count : 0) +
                          "  unattributedArms=" + (plan != null ? plan.UnattributedArms : 0) +
                          "  spawnJunctionFills=" + settings.spawnJunctionFills);

            // ── 1. Do two carriageways share ground? That is the coplanar condition. ──
            // ENDPOINT vertices are excluded. A road that ends at a junction legitimately has its last
            // vertex ON the other road's centreline, which reads as a full half-width of "penetration"
            // and is not overlap at all - it produced a misleading deepest=5.0000 m reading, i.e.
            // exactly one half-width, at an axis-aligned junction coordinate. Only INTERIOR vertices
            // passing through another carriageway are genuine crossings.
            var overlapping = 0;
            var endpointContacts = 0;
            var deepest = 0f;
            var worstAt = Vector2.zero;

            for (var a = 0; a < roads.Count; a++)
            {
                var pa = roads[a]?.pointsXZ;
                if (pa == null || pa.Count < 2)
                    continue;

                var halfA = Mathf.Max(0.5f, (roads[a].widthMeters > 0f
                    ? roads[a].widthMeters
                    : settings.ResolveWidthMeters(roads[a].roadClass)) * 0.5f);

                for (var b = 0; b < roads.Count; b++)
                {
                    if (a == b)
                        continue;

                    var pb = roads[b]?.pointsXZ;
                    if (pb == null || pb.Count < 2)
                        continue;

                    for (var i = 0; i < pb.Count; i++)
                    {
                        var d = DistanceToPolylineXZ(pb[i], pa);
                        if (d >= halfA || d == float.MaxValue)
                            continue;

                        if (i == 0 || i == pb.Count - 1)
                        {
                            endpointContacts++;
                            continue;
                        }

                        overlapping++;
                        var depth = halfA - d;
                        if (depth > deepest)
                        {
                            deepest = depth;
                            worstAt = pb[i];
                        }
                    }
                }
            }

            sb.AppendLine();
            sb.AppendLine("CARRIAGEWAY OVERLAP (INTERIOR vertices of one road inside another's carriageway)");
            sb.AppendLine("  interior overlapping vertices = " + overlapping);
            sb.AppendLine("  deepest = " + F(deepest) + " m at XZ (" + F(worstAt.x) + ", " + F(worstAt.y) + ")");
            sb.AppendLine("  endpoint contacts excluded = " + endpointContacts +
                          "  (a road ENDING at a junction, which is not overlap)");
            sb.AppendLine("  (each interior overlap is two strips on the same ground at the same height)");

            if (plan == null || plan.Fills.Count == 0)
                return;

            // ── 2. Does the paving reach the arms, and does any asphalt sit inside it? ──
            var road = new List<Vector3>(asphaltVerts.Count);
            for (var i = 0; i < asphaltVerts.Count; i++)
                if (Mathf.Abs(asphaltVerts[i].y - roadTopY) < 0.02f)
                    road.Add(asphaltVerts[i]);

            const float cell = 4f;
            var grid = new Dictionary<long, List<int>>(road.Count);
            for (var i = 0; i < road.Count; i++)
            {
                var key = PackKey(Mathf.FloorToInt(road[i].x / cell), Mathf.FloorToInt(road[i].z / cell));
                if (!grid.TryGetValue(key, out var list))
                {
                    list = new List<int>(8);
                    grid[key] = list;
                }

                list.Add(i);
            }

            var gapSum = 0f;
            var gapProbes = 0;
            var worstGap = 0f;
            var insideCount = 0;
            var maxInside = 0f;
            var trimmedJunctions = 0;
            var untrimmedJunctions = 0;
            var outline3 = new List<Vector3>(8);
            var corridorGapSum = 0f;
            var corridorProbes = 0;
            var corridorWorst = 0f;
            var corridorWorstAt = Vector2.zero;
            var overhangGapSum = 0f;
            var overhangProbes = 0;
            var armCache = new Dictionary<long, JunctionApproach[]>(64);
            var junctionList = JunctionRegistry.Detect(roads);

            // Arm-tip corners for the whole plan, computed once. A hull edge that JOINS TWO TIP CORNERS
            // and is not itself inside a corridor is an overhang spanning a corner notch - no road can
            // exist along it, so a gap there is the shape working as intended. Every other edge lies
            // along a carriageway and a gap there is a real shortfall. Reporting one averaged number
            // mixed the two, which is what hid the distinction.
            var tips = new List<Vector2>(plan.Fills.Count * 8);
            var tipJunctions = new List<int>(plan.Fills.Count);
            for (var f = 0; f < plan.Fills.Count; f++)
            {
                var fill = plan.Fills[f];
                var arms = ArmApproaches(fill.CentreXZ, junctionList, roads, settings, armCache);
                var reach = arms != null ? RoadJunctionGeometry.ResolveReach(arms) : 0f;
                if (arms == null || reach <= 0f)
                    continue;

                for (var i = 0; i < arms.Length; i++)
                {
                    var dir = arms[i].ApproachDir;
                    if (dir.sqrMagnitude < 1e-6f)
                        continue;
                    dir.Normalize();
                    var tip = fill.CentreXZ + dir * reach;
                    var normal = new Vector2(-dir.y, dir.x) * arms[i].RoadHalfWidth;
                    tips.Add(tip + normal);
                    tips.Add(tip - normal);
                    tipJunctions.Add(f);
                    tipJunctions.Add(f);
                }
            }

            for (var f = 0; f < plan.Fills.Count; f++)
            {
                var fill = plan.Fills[f];
                var outline = fill.Outline;
                if (outline == null || outline.Count < 3)
                    continue;

                var arms = ArmApproaches(fill.CentreXZ, junctionList, roads, settings, armCache);

                for (var e = 0; e < outline.Count; e++)
                {
                    var a = outline[e];
                    var b = outline[(e + 1) % outline.Count];

                    // An overhang edge joins two tip corners of THIS junction.
                    var aIsTip = IsTipOf(a, f, tips, tipJunctions);
                    var bIsTip = IsTipOf(b, f, tips, tipJunctions);
                    var overhang = aIsTip && bIsTip
                                   && arms != null
                                   && !MidpointInCorridor(a, b, fill.CentreXZ, arms);

                    for (var s = 0; s <= 4; s++)
                    {
                        var t = s / 4f;
                        var probe = new Vector3(Mathf.Lerp(a.x, b.x, t), roadTopY, Mathf.Lerp(a.y, b.y, t));
                        var d = NearestDistanceXZ(probe, road, grid, cell);
                        gapSum += d;
                        gapProbes++;
                        if (d > worstGap)
                            worstGap = d;

                        if (overhang)
                        {
                            overhangGapSum += d;
                            overhangProbes++;
                        }
                        else
                        {
                            corridorGapSum += d;
                            corridorProbes++;
                            if (d > corridorWorst)
                            {
                                corridorWorst = d;
                                corridorWorstAt = new Vector2(probe.x, probe.z);
                            }
                        }
                    }
                }

                outline3.Clear();
                for (var i = 0; i < outline.Count; i++)
                    outline3.Add(new Vector3(outline[i].x, roadTopY, outline[i].y));

                for (var i = 0; i < road.Count; i++)
                {
                    var d = PolygonDepthXZ(road[i], outline3);
                    if (d <= 0.02f)
                        continue;
                    insideCount++;
                    if (d > maxInside)
                        maxInside = d;
                }

                // A junction with no trimmed arm has no hole, so its paving only masks markings.
                var cuts = 0;
                for (var r = 0; r < roads.Count; r++)
                {
                    var pts = roads[r]?.pointsXZ;
                    if (pts == null || pts.Count < 2)
                        continue;
                    if (Vector2.Distance(pts[0], fill.CentreXZ) < 8f && plan.TrimDistance(r, atEnd: false) > 0.01f)
                        cuts++;
                    if (Vector2.Distance(pts[^1], fill.CentreXZ) < 8f && plan.TrimDistance(r, atEnd: true) > 0.01f)
                        cuts++;
                }

                if (cuts > 0)
                    trimmedJunctions++;
                else
                    untrimmedJunctions++;
            }

            sb.AppendLine();
            sb.AppendLine("PAVING vs ARMS");
            sb.AppendLine("  polygon-edge probes = " + gapProbes);
            sb.AppendLine("  mean gap from a polygon edge to nearest asphalt = " +
                          F(gapProbes == 0 ? 0f : gapSum / gapProbes) + " m");
            sb.AppendLine("  worst gap = " + F(worstGap) + " m");
            sb.AppendLine("  asphalt verts INSIDE a polygon by >2 cm = " + insideCount +
                          "  deepest=" + F(maxInside) + " m");
            sb.AppendLine("  NOTE: distances above are to mesh VERTICES. Strips are resampled at ~3.5 m, so a");
            sb.AppendLine("        large gap can be a sparse-sampling artifact rather than a hole - the worst");
            sb.AppendLine("        case was measured at exactly one reach from the centre with a road running");
            sb.AppendLine("        straight through it. Treat these numbers as indicative only.");
            sb.AppendLine("  NOTE: the polygon is a convex hull, so it legitimately overhangs the corner");
            sb.AppendLine("        notches where no road exists. Part of the mean gap is that overhang, not a shortfall.");
            // ── 2b. COVERAGE, tested against the polylines rather than mesh vertices. ──
            // A strip is resampled at roughly 3.5 m, so "distance to nearest mesh vertex" reports gaps
            // that no road actually leaves. This asks the question the mesh cannot: is there a road
            // carriageway covering this ground?
            sb.AppendLine();
            sb.AppendLine("COVERAGE BY CARRIAGEWAY (polyline test, not vertex distance)");
            var uncovered = 0;
            var uncoveredWorst = 0f;
            var uncoveredAt = Vector2.zero;
            var minMargin = float.MaxValue;

            if (plan != null)
            {
                for (var f = 0; f < plan.Fills.Count; f++)
                {
                    var fill = plan.Fills[f];
                    var outline = fill.Outline;
                    if (outline == null || outline.Count < 3)
                        continue;

                    for (var e = 0; e < outline.Count; e++)
                    {
                        var a = outline[e];
                        var b = outline[(e + 1) % outline.Count];
                        for (var s = 0; s <= 8; s++)
                        {
                            var t = s / 8f;
                            var probe = Vector2.Lerp(a, b, t);
                            var margin = float.MaxValue;
                            for (var r = 0; r < roads.Count; r++)
                            {
                                var pts = roads[r]?.pointsXZ;
                                if (pts == null || pts.Count < 2)
                                    continue;

                                var half = Mathf.Max(0.5f, (roads[r].widthMeters > 0f
                                    ? roads[r].widthMeters
                                    : settings.ResolveWidthMeters(roads[r].roadClass)) * 0.5f);
                                var d = DistanceToPolylineXZ(probe, pts);
                                if (d == float.MaxValue)
                                    continue;
                                margin = Mathf.Min(margin, d - half);
                            }

                            if (margin == float.MaxValue)
                                continue;

                            minMargin = Mathf.Min(minMargin, margin);
                            if (margin <= 0f)
                                continue;                        // covered by some carriageway

                            uncovered++;
                            if (margin > uncoveredWorst)
                            {
                                uncoveredWorst = margin;
                                uncoveredAt = probe;
                            }
                        }
                    }
                }
            }

            sb.AppendLine("  polygon boundary probes not covered by any carriageway = " + uncovered);
            sb.AppendLine("  worst uncovered margin = " + F(uncoveredWorst) + " m at XZ (" +
                          F(uncoveredAt.x) + ", " + F(uncoveredAt.y) + ")");
            sb.AppendLine("  (these are the convex-hull corner notches: the hull deliberately spans them)");
            sb.AppendLine();
            sb.AppendLine("  FILL NECESSITY: junctions with a trimmed arm (paving closes a hole) = " + trimmedJunctions);
            sb.AppendLine("                  junctions with no trimmed arm (paving only masks markings) = " + untrimmedJunctions);

            ReportSidewalkCut(sb, plan, junctionList, roads, settings, roadTopY);
            ReportHighwayExitGaps(sb, roads, settings);

            ReportWorstGap(sb, plan, junctionList, roads, settings, road, grid, cell, roadTopY);
            ReportCornerArcAgreement(sb, roads, networkRoot);
        }

        /// <summary>
        ///     Compares the road's corner arc with the sidewalk's corner edge at the same corner.
        /// </summary>
        /// <remarks>
        ///     The road's corner and the sidewalk's corner are generated separately - the road's from the
        ///     arterial ring's arc spec, the sidewalk's from the block cell rect's fillet - so they are
        ///     concentric only when the two agree on a centre AND a radius. This fits a circle to each and
        ///     reports both, because "the road is a bit off the sidewalk" is exactly the case where they do
        ///     not, and neither number is visible from the other.
        /// </remarks>
        private static void ReportCornerArcAgreement(
            StringBuilder sb,
            IReadOnlyList<RoadPolyline> roads,
            Transform networkRoot)
        {
            sb.AppendLine();
            sb.AppendLine("CORNER ARC AGREEMENT (road arc vs sidewalk edge)");

            // The ring corner with the most road vertices near it is the rounded one worth measuring.
            var bestCorner = Vector2.zero;
            var bestCount = 0;
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r]?.pointsXZ;
                if (pts == null || pts.Count < 4)
                    continue;

                for (var i = 0; i < pts.Count; i++)
                {
                    var near = 0;
                    for (var j = 0; j < roads.Count; j++)
                    {
                        var other = roads[j]?.pointsXZ;
                        if (other == null)
                            continue;

                        for (var k = 0; k < other.Count && near <= bestCount; k++)
                            if ((other[k] - pts[i]).sqrMagnitude < 400f)
                                near++;
                    }

                    if (near <= bestCount)
                        continue;

                    bestCount = near;
                    bestCorner = pts[i];
                }
            }

            if (bestCount == 0)
            {
                sb.AppendLine("  no corner with a rounded road arc found");
                return;
            }

            sb.AppendLine("  densest corner at (" + F(bestCorner.x) + ", " + F(bestCorner.y) + ")  road pts within 20 m = " +
                          bestCount);

            var roadPts = new List<Vector2>();
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r]?.pointsXZ;
                if (pts == null)
                    continue;
                for (var i = 0; i < pts.Count; i++)
                    roadPts.Add(pts[i]);
            }

            var roadArc = CollectNear(roadPts, bestCorner, 25f);
            var sidewalkLayer = networkRoot != null
                ? networkRoot.Find(ProceduralRoadNetworkNames.Sidewalks)
                : null;
            var sidewalkPts = new List<Vector2>();
            if (sidewalkLayer != null)
            {
                var verts = CollectVertices(sidewalkLayer);
                for (var i = 0; i < verts.Count; i++)
                {
                    var v = verts[i];
                    if (v.y < 0.05f)
                        continue;                              // slab underside, not the paved edge
                    sidewalkPts.Add(new Vector2(v.x, v.z));
                }
            }

            var sidewalkArc = CollectNear(sidewalkPts, bestCorner, 25f);

            if (!TryFitCircle(roadArc, out var roadCentre, out var roadRadius))
            {
                sb.AppendLine("  road arc: not enough points to fit (" + roadArc.Count + ")");
                return;
            }

            sb.AppendLine("  road arc      : " + roadArc.Count + " pts  centre (" + F(roadCentre.x) + ", " +
                          F(roadCentre.y) + ")  radius " + F(roadRadius) + " m");

            if (!TryFitCircle(sidewalkArc, out var walkCentre, out var walkRadius))
            {
                sb.AppendLine("  sidewalk edge : not enough points to fit (" + sidewalkArc.Count + ")");
                return;
            }

            sb.AppendLine("  sidewalk edge : " + sidewalkArc.Count + " pts  centre (" + F(walkCentre.x) + ", " +
                          F(walkCentre.y) + ")  radius " + F(walkRadius) + " m");
            sb.AppendLine("  centre offset = " + F(Vector2.Distance(roadCentre, walkCentre)) +
                          " m    radius difference = " + F(walkRadius - roadRadius) + " m");
            sb.AppendLine("  (for a kerb that hugs the road these should share a centre, and the radius");
            sb.AppendLine("   difference should be the road half-width, since the outer ring is the road edge)");
            sb.AppendLine();
            sb.AppendLine("  DIRECT GAP CHECK (nearest sidewalk vertex to each road arc vertex)");
            if (sidewalkPts.Count == 0)
            {
                sb.AppendLine("    no sidewalk vertices");
                return;
            }

            var worst = 0f;
            var sum = 0f;
            var counted = 0;
            for (var i = 0; i < roadArc.Count; i++)
            {
                var best = float.MaxValue;
                for (var j = 0; j < sidewalkPts.Count; j++)
                {
                    var d = (sidewalkPts[j] - roadArc[i]).sqrMagnitude;
                    if (d < best)
                        best = d;
                }

                if (best == float.MaxValue)
                    continue;

                var dist = Mathf.Sqrt(best);
                worst = Mathf.Max(worst, dist);
                sum += dist;
                counted++;
                if (i < 6)
                {
                    sb.AppendLine("    road vertex (" + F(roadArc[i].x) + ", " + F(roadArc[i].y) +
                                  ")  nearest sidewalk = " + F(dist) + " m");
                }
            }

            if (counted == 0)
            {
                sb.AppendLine("    nothing to compare");
                return;
            }

            sb.AppendLine("    mean gap = " + F(sum / counted) + " m   worst = " + F(worst) + " m");
            sb.AppendLine("    (the road edge and the sidewalk outer edge are the same boundary, so a");
            sb.AppendLine("     correct build reads ~0 m here; a gap is the visible mismatch)");

            // Decisive test: measure the sidewalk band's own radii from the ROAD's arc centre. The outer
            // ring is supposed to BE the road edge, so its radius must equal roadRadius - halfWidth, and the
            // inner ring must sit a band width further out. Comparing radii rather than nearest-vertex
            // distances removes the ambiguity of which edge a nearby vertex belongs to.
            var roadHalf = Mathf.Max(1f, WidestRoadWidth(roads, roadCentre) * 0.5f);
            var nearRoad = CollectNear(sidewalkPts, roadCentre, roadRadius + 12f);
            var minR = float.MaxValue;
            var maxR = 0f;
            var nearArc = 0;
            for (var i = 0; i < nearRoad.Count; i++)
            {
                var d = Vector2.Distance(nearRoad[i], roadCentre);
                if (d < roadRadius - 12f)
                    continue;                                  // belongs to another corner
                nearArc++;
                minR = Mathf.Min(minR, d);
                maxR = Mathf.Max(maxR, d);
            }

            sb.AppendLine("    sidewalk radii from the road arc centre: " + nearArc + " pts, " +
                          (nearArc > 0 ? F(minR) + " .. " + F(maxR) : "none"));
            sb.AppendLine("    road centreline radius = " + F(roadRadius) +
                          ", so the road EDGE is at " + F(roadRadius - roadHalf));
            sb.AppendLine("    an outer ring that is the road edge should report ~" +
                          F(roadRadius - roadHalf) + " m as its MINIMUM radius here");
        }

        private static float WidestRoadWidth(IReadOnlyList<RoadPolyline> roads, Vector2 near)
        {
            var widest = 0f;
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r]?.pointsXZ;
                if (pts == null || pts.Count < 2)
                    continue;

                for (var i = 0; i < pts.Count; i++)
                {
                    if ((pts[i] - near).sqrMagnitude > 1600f)
                        continue;

                    widest = Mathf.Max(widest, roads[r].widthMeters > 0f ? roads[r].widthMeters : 10f);
                    break;
                }
            }

            return widest;
        }

        private static List<Vector2> CollectNear(IEnumerable<Vector2> points, Vector2 centre, float radius)
        {
            var rSq = radius * radius;
            var result = new List<Vector2>();
            foreach (var p in points)
                if ((p - centre).sqrMagnitude <= rSq)
                    result.Add(p);
            return result;
        }

        /// <summary>Algebraic (Kasa) circle fit. Returns false when the points are collinear or too few.</summary>
        private static bool TryFitCircle(IReadOnlyList<Vector2> points, out Vector2 centre, out float radius)
        {
            centre = Vector2.zero;
            radius = 0f;
            if (points == null || points.Count < 6)
                return false;

            double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0, sxz = 0, syz = 0, sz = 0;
            var n = points.Count;
            for (var i = 0; i < n; i++)
            {
                double x = points[i].x, y = points[i].y;
                var z = x * x + y * y;
                sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y;
                sxz += x * z; syz += y * z; sz += z;
            }

            var a11 = 2.0 * (sxx - sx * sx / n);
            var a12 = 2.0 * (sxy - sx * sy / n);
            var a22 = 2.0 * (syy - sy * sy / n);
            var b1 = sxz - sx * sz / n;
            var b2 = syz - sy * sz / n;

            var det = a11 * a22 - a12 * a12;
            if (System.Math.Abs(det) < 1e-9)
                return false;                                  // collinear

            var cx = (b1 * a22 - b2 * a12) / det;
            var cy = (a11 * b2 - a12 * b1) / det;
            centre = new Vector2((float)cx, (float)cy);

            double sum = 0;
            for (var i = 0; i < n; i++)
                sum += Vector2.Distance(points[i], centre);
            radius = (float)(sum / n);
            return true;
        }

        /// <summary>
        ///     Whether each highway that crosses the city perimeter actually gets a sidewalk gap, and where
        ///     that gap lands relative to the crossing.
        /// </summary>
        /// <remarks>
        ///     The band is built by offsetting the block cell outline (the road CENTRELINE) outward by the
        ///     road half-width and again by half-width + band width, so the sidewalk occupies a 4.85-7.4 m
        ///     annulus around the centreline. A gap anchored to the highway's ENDPOINT, matched to the
        ///     nearest span within 8 m, therefore need not land on the crossing at all. This compares the
        ///     two directly instead of assuming.
        /// </remarks>
        private static void ReportHighwayExitGaps(
            StringBuilder sb,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings)
        {
            sb.AppendLine();
            sb.AppendLine("HIGHWAY PERIMETER EXIT GAPS");

            var highways = 0;
            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                highways++;
                var width = road.widthMeters > 0f
                    ? road.widthMeters
                    : settings.ResolveWidthMeters(RoadClass.Highway);
                var start = road.pointsXZ[0];
                var end = road.pointsXZ[^1];
                var length = 0f;
                for (var p = 1; p < road.pointsXZ.Count; p++)
                    length += Vector2.Distance(road.pointsXZ[p - 1], road.pointsXZ[p]);

                sb.AppendLine("  highway road " + i +
                              "  width=" + F(width) +
                              "  length=" + F(length) +
                              "  start=(" + F(start.x) + ", " + F(start.y) + ")" +
                              "  end=(" + F(end.x) + ", " + F(end.y) + ")");

                // Where does the highway's CARRIAGEWAY overlap the sidewalk annulus? Sampling the
                // carriageway edge lines against every other road tells us whether the band is likely to
                // be crossed here without needing the block layout.
                var crossings = 0;
                for (var j = 0; j < roads.Count; j++)
                {
                    if (j == i)
                        continue;

                    var other = roads[j]?.pointsXZ;
                    if (other == null || other.Count < 2)
                        continue;
                    if (roads[j].roadClass == RoadClass.Highway)
                        continue;

                    // Only roads the highway actually meets, within a carriageway width.
                    var d = DistanceToPolylineXZ(start, other);
                    var d2 = DistanceToPolylineXZ(end, other);
                    var nearest = Mathf.Min(d, d2);
                    if (nearest == float.MaxValue || nearest > width)
                        continue;

                    crossings++;
                    sb.AppendLine("      meets road " + j + " (" + roads[j].roadClass + ") at " +
                                  F(nearest) + " m from its nearest endpoint - the sidewalk band there needs a " +
                                  F(width) + " m gap");
                }

                if (crossings == 0)
                    sb.AppendLine("      no perimeter road met within one carriageway width");
            }

            sb.AppendLine("  highways = " + highways);
            sb.AppendLine();

            // The decisive test. The band sits at a known annulus around the perimeter, so where the
            // highway's CARRIAGEWAY crosses the band's own polyline is computable. The builder anchors
            // its gap to a highway ENDPOINT instead, so this compares the crossing against the endpoint
            // the gap would actually be centred on.
            var sidewalk = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            var sideTransform = sidewalk != null
                ? sidewalk.transform.Find(ProceduralRoadNetworkNames.NetworkRoot + "/" + ProceduralRoadNetworkNames.Sidewalks)
                : null;
            if (sideTransform == null)
            {
                sb.AppendLine("  no Sidewalks layer to compare against");
                return;
            }

            var sidewalkVerts = CollectVertices(sideTransform);

            // Raised well above the road surface. A small tolerance would also catch kerb verts that sit
            // beside a carriageway by design; the band actually crossing a road clears 15 cm easily.
            const float bandLift = 0.15f;
            var raised = new List<Vector3>(sidewalkVerts.Count);
            for (var v = 0; v < sidewalkVerts.Count; v++)
                if (sidewalkVerts[v].y > bandLift)
                    raised.Add(sidewalkVerts[v]);

            const float gridCell = 4f;
            var grid = new Dictionary<long, List<int>>(raised.Count);
            for (var v = 0; v < raised.Count; v++)
            {
                var key = PackKey(Mathf.FloorToInt(raised[v].x / gridCell), Mathf.FloorToInt(raised[v].z / gridCell));
                if (!grid.TryGetValue(key, out var list))
                {
                    list = new List<int>(8);
                    grid[key] = list;
                }

                list.Add(v);
            }

            sb.AppendLine("  sidewalk verts = " + sidewalkVerts.Count +
                          "  raised above " + F(bandLift) + " m = " + raised.Count);

            for (var i = 0; i < roads.Count; i++)
            {
                var road = roads[i];
                if (road?.roadClass != RoadClass.Highway || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                var width = road.widthMeters > 0f
                    ? road.widthMeters
                    : settings.ResolveWidthMeters(RoadClass.Highway);
                var half = width * 0.5f;

                var inside = 0;
                var deepest = 0f;
                var deepestAt = Vector3.zero;
                var alongStart = 0f;
                var alongEnd = 0f;
                var haveRange = false;
                var travelled = 0f;
                var pts = road.pointsXZ;

                for (var s = 0; s < pts.Count - 1; s++)
                {
                    var a = pts[s];
                    var b = pts[s + 1];
                    var seg = Vector2.Distance(a, b);
                    var steps = Mathf.Max(1, Mathf.CeilToInt(seg / 2f));
                    for (var k = 0; k <= steps; k++)
                    {
                        var t = k / (float)steps;
                        var p = Vector2.Lerp(a, b, t);
                        var along = travelled + seg * t;

                        var cx = Mathf.FloorToInt(p.x / gridCell);
                        var cz = Mathf.FloorToInt(p.y / gridCell);
                        var reach = Mathf.CeilToInt(half / gridCell);

                        for (var gx = cx - reach; gx <= cx + reach; gx++)
                        for (var gz = cz - reach; gz <= cz + reach; gz++)
                        {
                            if (!grid.TryGetValue(PackKey(gx, gz), out var list))
                                continue;

                            for (var v = 0; v < list.Count; v++)
                            {
                                var sv = raised[list[v]];
                                var d = Vector2.Distance(new Vector2(sv.x, sv.z), p);
                                if (d >= half)
                                    continue;

                                inside++;
                                var depth = half - d;
                                if (depth > deepest)
                                {
                                    deepest = depth;
                                    deepestAt = sv;
                                }

                                if (!haveRange)
                                {
                                    alongStart = along;
                                    haveRange = true;
                                }

                                alongEnd = along;
                            }
                        }
                    }

                    travelled += seg;
                }

                sb.AppendLine("  highway road " + i + " (" + F(width) + " m wide): raised sidewalk verts inside " +
                              "its carriageway = " + inside);
                if (inside > 0)
                {
                    sb.AppendLine("      deepest = " + F(deepest) + " m at XZ (" +
                                  F(deepestAt.x) + ", " + F(deepestAt.z) + ")");
                    sb.AppendLine("      along the highway from " + F(alongStart) + " m to " + F(alongEnd) +
                                  " m of " + F(travelled) + " m");
                }
                else
                {
                    sb.AppendLine("      none - the band is correctly cut at this highway");
                }
            }

            sb.AppendLine("  (raised verts inside the carriageway are the sidewalk running ACROSS the road)");
        }

        /// <summary>
        ///     Does any sidewalk stand inside a carriageway, and if so, how far along the road does it
        ///     reach? A sidewalk band that crosses a road mouth shows up as raised geometry sitting
        ///     within the carriageway's width, past the point where it should have been cut.
        /// </summary>
        /// <remarks>
        ///     This measures SURFACE against SURFACE - sidewalk vertices against road half-widths - so it
        ///     is not vulnerable to the sparse-vertex artifact that made the paving gap metric wrong.
        ///     Every sidewalk vertex either is or is not inside a carriageway; there is no interpolation
        ///     to get wrong.
        /// </remarks>
        private static void ReportSidewalkCut(
            StringBuilder sb,
            RoadJunctionPlan plan,
            IReadOnlyList<JunctionRecord> junctions,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            float roadTopY)
        {
            sb.AppendLine();
            sb.AppendLine("SIDEWALK INSIDE CARRIAGEWAY (raised sidewalk vertices within a road's half-width)");

            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            var root = builder != null ? builder.transform.Find(ProceduralRoadNetworkNames.NetworkRoot) : null;
            var sidewalks = root != null ? root.Find(ProceduralRoadNetworkNames.Sidewalks) : null;
            if (sidewalks == null)
            {
                sb.AppendLine("  no Sidewalks layer");
                return;
            }

            var all = CollectVertices(sidewalks);
            // The band's flat slab sits above the road surface; the buried road-edge base does not count.
            var raised = new List<Vector3>(all.Count);
            for (var i = 0; i < all.Count; i++)
                if (all[i].y > roadTopY + 0.04f)
                    raised.Add(all[i]);

            sb.AppendLine("  sidewalk verts = " + all.Count + "  raised above road (y > " +
                          F(roadTopY + 0.04f) + ") = " + raised.Count);
            if (raised.Count == 0)
                return;

            const float cell = 4f;
            var grid = new Dictionary<long, List<int>>(raised.Count);
            for (var i = 0; i < raised.Count; i++)
            {
                var key = PackKey(Mathf.FloorToInt(raised[i].x / cell), Mathf.FloorToInt(raised[i].z / cell));
                if (!grid.TryGetValue(key, out var list))
                {
                    list = new List<int>(8);
                    grid[key] = list;
                }

                list.Add(i);
            }

            // Per road: the deepest intrusion of a raised sidewalk vertex into the carriageway, and how
            // far along the road the intrusions extend. A band crossing a mouth intrudes near the
            // junction; a band merely hugging the kerb intrudes nowhere.
            var intrusions = 0;
            var worstDepth = 0f;
            var worstRoad = -1;
            var worstAt = Vector3.zero;
            var roadsAffected = 0;

            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r]?.pointsXZ;
                if (pts == null || pts.Count < 2)
                    continue;

                var half = Mathf.Max(0.5f, (roads[r].widthMeters > 0f
                    ? roads[r].widthMeters
                    : settings.ResolveWidthMeters(roads[r].roadClass)) * 0.5f);

                var minX = float.MaxValue;
                var maxX = float.MinValue;
                var minZ = float.MaxValue;
                var maxZ = float.MinValue;
                for (var i = 0; i < pts.Count; i++)
                {
                    minX = Mathf.Min(minX, pts[i].x);
                    maxX = Mathf.Max(maxX, pts[i].x);
                    minZ = Mathf.Min(minZ, pts[i].y);
                    maxZ = Mathf.Max(maxZ, pts[i].y);
                }

                var pad = half + 2f;
                var roadHits = 0;
                for (var x = Mathf.FloorToInt((minX - pad) / cell); x <= Mathf.FloorToInt((maxX + pad) / cell); x++)
                for (var z = Mathf.FloorToInt((minZ - pad) / cell); z <= Mathf.FloorToInt((maxZ + pad) / cell); z++)
                {
                    if (!grid.TryGetValue(PackKey(x, z), out var list))
                        continue;

                    for (var i = 0; i < list.Count; i++)
                    {
                        var v = raised[list[i]];
                        var d = DistanceToPolylineXZ(new Vector2(v.x, v.z), pts);
                        if (d == float.MaxValue || d >= half)
                            continue;

                        roadHits++;
                        intrusions++;
                        var depth = half - d;
                        if (depth > worstDepth)
                        {
                            worstDepth = depth;
                            worstRoad = r;
                            worstAt = v;
                        }
                    }
                }

                if (roadHits > 0)
                    roadsAffected++;
            }

            sb.AppendLine("  raised sidewalk verts INSIDE a carriageway = " + intrusions);
            sb.AppendLine("  roads affected = " + roadsAffected + " of " + roads.Count);
            sb.AppendLine("  deepest intrusion = " + F(worstDepth) + " m" +
                          (worstRoad >= 0
                              ? " on road " + worstRoad + " (" + roads[worstRoad].roadClass +
                                ", width " + F(roads[worstRoad].widthMeters) + ")" +
                                " at XZ (" + F(worstAt.x) + ", " + F(worstAt.z) + ")"
                              : string.Empty));
            sb.AppendLine("  (a band that CUTS at a road mouth intrudes nowhere; one that crosses it intrudes");
            sb.AppendLine("   by up to the band's width, and the intrusion depth says how far past the edge it sits)");
        }

        /// <summary>
        ///     Dumps the junction whose paving edge is furthest from any asphalt, with its arms and the
        ///     trims that were applied. The aggregate gap number says something is wrong; this says where
        ///     and, by showing the trims beside the geometry, which one is the wrong length.
        /// </summary>
        private static void ReportWorstGap(
            StringBuilder sb,
            RoadJunctionPlan plan,
            IReadOnlyList<JunctionRecord> junctions,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            List<Vector3> road,
            Dictionary<long, List<int>> grid,
            float cell,
            float roadTopY)
        {
            sb.AppendLine();
            sb.AppendLine("WORST-GAP JUNCTION IN DETAIL");

            var worstJunction = -1;
            var worstValue = 0f;
            var worstEdgeMid = Vector3.zero;

            for (var f = 0; f < plan.Fills.Count; f++)
            {
                var outline = plan.Fills[f].Outline;
                if (outline == null || outline.Count < 3)
                    continue;

                for (var e = 0; e < outline.Count; e++)
                {
                    var a = outline[e];
                    var b = outline[(e + 1) % outline.Count];
                    var mid = new Vector3((a.x + b.x) * 0.5f, roadTopY, (a.y + b.y) * 0.5f);
                    var d = NearestDistanceXZ(mid, road, grid, cell);
                    if (d > worstValue)
                    {
                        worstValue = d;
                        worstJunction = f;
                        worstEdgeMid = mid;
                    }
                }
            }

            if (worstJunction < 0)
            {
                sb.AppendLine("  none");
                return;
            }

            var fill = plan.Fills[worstJunction];
            sb.AppendLine("  junction centre = (" + F(fill.CentreXZ.x) + ", " + F(fill.CentreXZ.y) +
                          ")  kind=" + fill.Kind + "  outline=" + fill.Outline.Count + " pts");
            sb.AppendLine("  furthest edge midpoint = (" + F(worstEdgeMid.x) + ", " + F(worstEdgeMid.z) +
                          ")  distance to nearest asphalt = " + F(worstValue) + " m");

            var arms = ArmApproaches(fill.CentreXZ, junctions, roads, settings,
                new Dictionary<long, JunctionApproach[]>(4));
            if (arms == null)
            {
                sb.AppendLine("  no approach data");
                return;
            }

            sb.AppendLine("  arms = " + arms.Length + "  reach = " + F(RoadJunctionGeometry.ResolveReach(arms)) + " m");
            for (var i = 0; i < arms.Length; i++)
            {
                sb.AppendLine("    arm " + i +
                              " dir=(" + F(arms[i].ApproachDir.x) + ", " + F(arms[i].ApproachDir.y) + ")" +
                              " halfWidth=" + F(arms[i].RoadHalfWidth));
            }

            // Which roads terminate here, and what trim did each got?
            sb.AppendLine("  roads with an endpoint near this junction:");
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r]?.pointsXZ;
                if (pts == null || pts.Count < 2)
                    continue;

                for (var end = 0; end < 2; end++)
                {
                    var endpoint = end == 0 ? pts[0] : pts[^1];
                    var dist = Vector2.Distance(endpoint, fill.CentreXZ);
                    if (dist > 25f)
                        continue;

                    var trim = plan.TrimDistance(r, atEnd: end == 1);
                    sb.AppendLine("    road " + r + " " + (end == 1 ? "end" : "start") +
                                  "  endpointDist=" + F(dist) +
                                  "  width=" + F(roads[r].widthMeters) +
                                  "  class=" + roads[r].roadClass +
                                  "  TRIM=" + F(trim) + " m" +
                                  "  endpointXZ=(" + F(endpoint.x) + ", " + F(endpoint.y) + ")");
                }
            }

            // Which road, if any, actually reaches the gap? A west-pointing arm whose ground belongs to
            // no road is the defect; naming the road that DOES stop there, and how far short, is the fix.
            sb.AppendLine("  nearest road polyline to the gap point:");
            var gapXZ = new Vector2(worstEdgeMid.x, worstEdgeMid.z);
            var nearestRoad = -1;
            var nearestDist = float.MaxValue;
            var nearestEnd = 0;
            for (var r = 0; r < roads.Count; r++)
            {
                var pts = roads[r]?.pointsXZ;
                if (pts == null || pts.Count < 2)
                    continue;

                var d = DistanceToPolylineXZ(gapXZ, pts);
                if (d >= nearestDist)
                    continue;

                nearestDist = d;
                nearestRoad = r;
                var d0 = Vector2.Distance(pts[0], gapXZ);
                var d1 = Vector2.Distance(pts[^1], gapXZ);
                nearestEnd = d0 <= d1 ? 0 : 1;
            }

            if (nearestRoad >= 0)
            {
                var pts = roads[nearestRoad].pointsXZ;
                var endpoint = nearestEnd == 0 ? pts[0] : pts[^1];
                sb.AppendLine("    road " + nearestRoad + " class=" + roads[nearestRoad].roadClass +
                              " width=" + F(roads[nearestRoad].widthMeters) +
                              "  distance to gap = " + F(nearestDist) + " m");
                sb.AppendLine("      its " + (nearestEnd == 1 ? "end" : "start") + " endpoint = (" +
                              F(endpoint.x) + ", " + F(endpoint.y) + ")");
                sb.AppendLine("      gap is " + F(Vector2.Distance(endpoint, gapXZ)) +
                              " m from that endpoint, and its TRIM = " +
                              F(plan.TrimDistance(nearestRoad, atEnd: nearestEnd == 1)) + " m");
            }
        }

        /// <summary>
        ///     Arm approaches for a junction at the given centre, cached. The fill stores its outline but
        ///     not its arms, so they are reconstructed from the same detector that produced them.
        /// </summary>
        private static JunctionApproach[] ArmApproaches(
            Vector2 centre,
            IReadOnlyList<JunctionRecord> junctions,
            IReadOnlyList<RoadPolyline> roads,
            RoadNetworkSettings settings,
            Dictionary<long, JunctionApproach[]> cache)
        {
            var key = ((long)Mathf.RoundToInt(centre.x * 100f) << 32) ^ (uint)Mathf.RoundToInt(centre.y * 100f);
            if (cache.TryGetValue(key, out var cached))
                return cached;

            JunctionApproach[] result = null;
            for (var i = 0; i < junctions.Count; i++)
            {
                if ((junctions[i].PositionXZ - centre).sqrMagnitude > 0.01f)
                    continue;
                if (JunctionApproachUtility.TryGetApproaches(junctions[i], roads, settings, out var a))
                    result = a;
                break;
            }

            cache[key] = result;
            return result;
        }

        private static bool IsTipOf(Vector2 point, int junctionIndex, List<Vector2> tips, List<int> junctions)
        {
            for (var i = 0; i < tips.Count; i++)
            {
                if (junctions[i] != junctionIndex)
                    continue;
                if ((tips[i] - point).sqrMagnitude < 0.01f)
                    return true;
            }

            return false;
        }

        /// <summary>True when the midpoint of an edge lies inside one of the junction's arm corridors.</summary>
        private static bool MidpointInCorridor(
            Vector2 a,
            Vector2 b,
            Vector2 centre,
            IReadOnlyList<JunctionApproach> arms)
        {
            var mid = (a + b) * 0.5f;
            for (var i = 0; i < arms.Count; i++)
            {
                var dir = arms[i].ApproachDir;
                if (dir.sqrMagnitude < 1e-6f)
                    continue;

                dir.Normalize();
                var offset = mid - centre;
                var across = Mathf.Abs(offset.x * -dir.y + offset.y * dir.x);
                if (across <= arms[i].RoadHalfWidth + 1f)
                    return true;
            }

            return false;
        }

        private static float DistanceToPolylineXZ(Vector2 p, IReadOnlyList<Vector2> poly)
        {
            var best = float.MaxValue;
            for (var i = 0; i < poly.Count - 1; i++)
            {
                var a = poly[i];
                var b = poly[i + 1];
                var ab = b - a;
                var lenSq = ab.sqrMagnitude;
                if (lenSq < 1e-6f)
                    continue;
                var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
                var d = (p - (a + ab * t)).sqrMagnitude;
                if (d < best)
                    best = d;
            }

            return best == float.MaxValue ? float.MaxValue : Mathf.Sqrt(best);
        }

        private static float PolygonDepthXZ(Vector3 point, List<Vector3> polygon)
        {
            var nearest = float.MaxValue;
            var sign = 0;

            for (var i = 0; i < polygon.Count; i++)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Count];
                var abx = b.x - a.x;
                var abz = b.z - a.z;
                var length = Mathf.Sqrt(abx * abx + abz * abz);
                if (length < 1e-5f)
                    continue;

                var cross = abx * (point.z - a.z) - abz * (point.x - a.x);
                var edgeSign = cross >= 0f ? 1 : -1;
                if (sign == 0)
                    sign = edgeSign;
                else if (edgeSign != sign)
                    return 0f;

                var distance = Mathf.Abs(cross) / length;
                if (distance < nearest)
                    nearest = distance;
            }

            return nearest == float.MaxValue ? 0f : nearest;
        }

        private static float NearestDistanceXZ(
            Vector3 point,
            List<Vector3> points,
            Dictionary<long, List<int>> grid,
            float cell)
        {
            var best = float.MaxValue;
            var cx = Mathf.FloorToInt(point.x / cell);
            var cz = Mathf.FloorToInt(point.z / cell);

            for (var ring = 0; ring <= 6; ring++)
            {
                for (var x = cx - ring; x <= cx + ring; x++)
                for (var z = cz - ring; z <= cz + ring; z++)
                {
                    if (ring > 0 && Mathf.Abs(x - cx) != ring && Mathf.Abs(z - cz) != ring)
                        continue;

                    if (!grid.TryGetValue(PackKey(x, z), out var list))
                        continue;

                    for (var i = 0; i < list.Count; i++)
                    {
                        var dx = points[list[i]].x - point.x;
                        var dz = points[list[i]].z - point.z;
                        var d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d < best)
                            best = d;
                    }
                }

                if (best < float.MaxValue)
                    return best;
            }

            return best;
        }

        private static long PackKey(int x, int z) => ((long)x << 32) ^ (uint)z;
    }
}
