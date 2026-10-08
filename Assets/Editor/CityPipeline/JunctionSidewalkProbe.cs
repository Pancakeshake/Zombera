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
    ///     Bounded, read-only measurement of the reported junction faults in the junction bench.
    /// </summary>
    /// <remarks>
    ///     Queued through <see cref="EditorJobQueue"/> so no MCP request is in flight while it runs.
    ///     Writes artifacts/junction-probe/junction-probe.txt. Touches nothing.
    /// </remarks>
    public static class JunctionSidewalkProbe
    {
        private const string ArtifactRelative = "artifacts/junction-probe";

        [MenuItem("Tools/World/City Junction Bench — Probe Junction & Sidewalk")]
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

            var settingsField = typeof(CityPrefabRoadNetworkBuilder).GetField(
                "roadNetworkSettings",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            var settings = settingsField != null ? settingsField.GetValue(builder) as RoadNetworkSettings : null;

            var networkRoot = builder.transform.Find(ProceduralRoadNetworkNames.NetworkRoot);
            if (networkRoot == null)
                return EditorJobResult.Failure("No ProceduralRoadNetwork under the builder — build the bench first.");

            var sb = new StringBuilder();
            sb.AppendLine("scene  = " + UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            sb.AppendLine("settings = " + (settings != null ? settings.name : "<none>"));
            if (settings != null)
            {
                sb.AppendLine("  roadSurfaceLiftMeters              = " + settings.roadSurfaceLiftMeters);
                sb.AppendLine("  roadGroundClearanceMeters          = " + settings.roadGroundClearanceMeters);
                sb.AppendLine("  proceduralSidewalkLiftMeters       = " + settings.proceduralSidewalkLiftMeters);
                sb.AppendLine("  proceduralSidewalkBevelWidthMeters = " + settings.proceduralSidewalkBevelWidthMeters);
                sb.AppendLine("  proceduralSidewalkWidthMeters      = " + settings.proceduralSidewalkWidthMeters);
                sb.AppendLine("  kerbWidthMeters                    = " + settings.kerbWidthMeters);
                sb.AppendLine("  width Local=" + settings.ResolveWidthMeters(RoadClass.Local) +
                              " Arterial=" + settings.ResolveWidthMeters(RoadClass.Arterial) +
                              " Highway=" + settings.ResolveWidthMeters(RoadClass.Highway));
            }

            var asphalt = networkRoot.Find(ProceduralRoadNetworkNames.Asphalt);
            var sidewalks = networkRoot.Find(ProceduralRoadNetworkNames.Sidewalks);

            DumpLayer(sb, "ASPHALT", asphalt);
            DumpLayer(sb, "SIDEWALK", sidewalks);
            ReportYHistogram(sb, "ASPHALT", asphalt);
            ReportYHistogram(sb, "SIDEWALK", sidewalks);

            var asphaltVerts = CollectVertices(asphalt);
            var sidewalkVerts = CollectVertices(sidewalks);
            var roadTopY = MaxY(asphaltVerts);

            sb.AppendLine();
            sb.AppendLine("GEOMETRY  asphalt verts=" + asphaltVerts.Count + "  sidewalk verts=" + sidewalkVerts.Count +
                          "  asphalt top Y=" + F(roadTopY) + " m");

            var centres = CollectCentreline(asphaltVerts);
            sb.AppendLine("  reconstructed centreline points = " + centres.Count +
                          "  (midpoint of each left/right vertex pair)");
            sb.AppendLine("  derived road width from pair spans = " + F(MedianPairWidth(asphaltVerts)) + " m");

            ReportSidewalkOnRoad(sb, centres, sidewalkVerts, roadTopY);
            ReportAsphaltSelfOverlap(sb, networkRoot);

            var dir = Path.Combine(Application.dataPath, "..", ArtifactRelative);
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "junction-probe.txt");
            File.WriteAllText(path, sb.ToString());

            Debug.Log("[JunctionProbe] wrote " + path);
            return EditorJobResult.Success(sb.ToString());
        }

        private static string F(float v) => v.ToString("F4", CultureInfo.InvariantCulture);

        private static void DumpLayer(StringBuilder sb, string label, Transform layer)
        {
            if (layer == null)
            {
                sb.AppendLine(label + ": <missing>");
                return;
            }

            var filters = layer.GetComponentsInChildren<MeshFilter>(true);
            var total = 0;
            for (var i = 0; i < filters.Length; i++)
            {
                var mesh = filters[i].sharedMesh;
                if (mesh != null)
                    total += mesh.vertexCount;
            }

            sb.AppendLine(label + ": objects=" + filters.Length + " verts=" + total);
            for (var i = 0; i < filters.Length && i < 12; i++)
            {
                var mesh = filters[i].sharedMesh;
                var mat = filters[i].GetComponent<MeshRenderer>()?.sharedMaterial;
                sb.AppendLine("  - " + filters[i].name +
                              " verts=" + (mesh != null ? mesh.vertexCount : 0) +
                              " mat=" + (mat != null ? mat.name : "<none>"));
            }
        }

        private static void ReportYHistogram(StringBuilder sb, string label, Transform layer)
        {
            if (layer == null)
                return;

            var filters = layer.GetComponentsInChildren<MeshFilter>(true);
            var buckets = new Dictionary<int, int>();
            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                for (var v = 0; v < verts.Length; v++)
                {
                    var key = Mathf.RoundToInt(verts[v].y * 100f);
                    buckets.TryGetValue(key, out var c);
                    buckets[key] = c + 1;
                }
            }

            var ordered = new List<KeyValuePair<int, int>>(buckets);
            ordered.Sort((a, b) => b.Value.CompareTo(a.Value));
            sb.AppendLine(label + " y histogram (cm):");
            for (var i = 0; i < ordered.Count && i < 10; i++)
                sb.AppendLine("    y=" + F(ordered[i].Key / 100f) + " m  verts=" + ordered[i].Value);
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
        ///     The asphalt strip emits one LEFT/RIGHT pair per station, so a pair's midpoint is a
        ///     centreline point. Every vertex carries |uv1.x| = 1, so the centre cannot be found by
        ///     looking for a zero - it has to be reconstructed.
        /// </summary>
        private static List<Vector3> CollectCentreline(List<Vector3> asphaltVerts)
        {
            var centres = new List<Vector3>(asphaltVerts.Count / 2);
            for (var v = 0; v + 1 < asphaltVerts.Count; v += 2)
            {
                var a = asphaltVerts[v];
                var b = asphaltVerts[v + 1];
                centres.Add(new Vector3((a.x + b.x) * 0.5f, 0f, (a.z + b.z) * 0.5f));
            }

            return centres;
        }

        private static float MedianPairWidth(List<Vector3> asphaltVerts)
        {
            var widths = new List<float>(asphaltVerts.Count / 2);
            for (var v = 0; v + 1 < asphaltVerts.Count; v += 2)
            {
                var a = asphaltVerts[v];
                var b = asphaltVerts[v + 1];
                var dx = a.x - b.x;
                var dz = a.z - b.z;
                widths.Add(Mathf.Sqrt(dx * dx + dz * dz));
            }

            if (widths.Count == 0)
                return 0f;

            widths.Sort();
            return widths[widths.Count / 2];
        }

        /// <summary>
        ///     Distance from each sidewalk vertex to the nearest road centreline. The carriageway edge
        ///     is half the road width, so a raised vertex nearer than that is physically on the road.
        /// </summary>
        private static void ReportSidewalkOnRoad(
            StringBuilder sb,
            List<Vector3> centres,
            List<Vector3> sidewalkVerts,
            float roadTopY)
        {
            sb.AppendLine();
            sb.AppendLine("SIDEWALK vs ROAD (horizontal distance from nearest centreline)");

            if (centres.Count == 0)
            {
                sb.AppendLine("  no centreline points");
                return;
            }

            const float cell = 4f;
            var grid = new Dictionary<long, List<int>>(centres.Count);
            for (var i = 0; i < centres.Count; i++)
            {
                var key = PackKey(Mathf.FloorToInt(centres[i].x / cell), Mathf.FloorToInt(centres[i].z / cell));
                if (!grid.TryGetValue(key, out var list))
                {
                    list = new List<int>(4);
                    grid[key] = list;
                }

                list.Add(i);
            }

            var bins = new int[10];
            var total = 0;
            var raisedOnRoad = 0;
            var raisedTotal = 0;
            var minRaisedDist = float.MaxValue;
            var above = roadTopY + 0.02f;

            for (var v = 0; v < sidewalkVerts.Count; v++)
            {
                var p = sidewalkVerts[v];
                var d = NearestDistance(p, centres, grid, cell);
                total++;
                bins[Mathf.Clamp((int)d, 0, 9)]++;

                if (p.y <= above)
                    continue;

                raisedTotal++;
                if (d < minRaisedDist)
                    minRaisedDist = d;
                if (d < 5f)
                    raisedOnRoad++;
            }

            sb.AppendLine("  all sidewalk verts by centreline distance:");
            for (var i = 0; i < bins.Length; i++)
                sb.AppendLine("    " + i + "-" + (i + 1) + " m = " + bins[i] +
                              "  (" + (100f * bins[i] / Mathf.Max(1, total)).ToString("F1", CultureInfo.InvariantCulture) + "%)");

            sb.AppendLine("  raised verts (y > " + F(above) + ") = " + raisedTotal);
            sb.AppendLine("  raised verts within 5.0 m of a centre (ON the carriageway) = " + raisedOnRoad +
                          "  (" + (100f * raisedOnRoad / Mathf.Max(1, raisedTotal)).ToString("F2", CultureInfo.InvariantCulture) + "%)");
            sb.AppendLine("  nearest raised vertex to any centre = " +
                          (minRaisedDist == float.MaxValue ? "n/a" : F(minRaisedDist)) + " m");
        }

        /// <summary>
        ///     Counts ground covered by two or more asphalt strips, and how far apart those strips sit
        ///     vertically. Zero spread across several strips is a coplanar z-fight, not a junction.
        /// </summary>
        private static void ReportCoplanarOverlap(StringBuilder sb, List<Vector3> asphaltVerts)
        {
            sb.AppendLine();
            sb.AppendLine("COPLANAR STRIP OVERLAP (1 m cells whose verts came from 2+ strips)");

            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            var networkRoot = builder != null ? builder.transform.Find(ProceduralRoadNetworkNames.NetworkRoot) : null;
            var asphalt = networkRoot != null ? networkRoot.Find(ProceduralRoadNetworkNames.Asphalt) : null;
            if (asphalt == null)
            {
                sb.AppendLine("  <no asphalt>");
                return;
            }

            const float cell = 1f;
            var filters = asphalt.GetComponentsInChildren<MeshFilter>(true);
            var cells = new Dictionary<long, float[]>(8192);
            var stripY = new List<float>(filters.Length);

            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                if (verts.Length == 0)
                    continue;

                stripY.Add(verts[0].y);

                for (var v = 0; v < verts.Length; v++)
                {
                    var p = verts[v];
                    var key = PackKey(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
                    if (!cells.TryGetValue(key, out var rec))
                    {
                        // [minY, maxY, distinctStripMask]
                        rec = new[] { p.y, p.y, 0f };
                        cells[key] = rec;
                    }

                    if (p.y < rec[0]) rec[0] = p.y;
                    if (p.y > rec[1]) rec[1] = p.y;
                    rec[2] += 1f;
                }
            }

            // Strip membership cannot be recovered from a vertex count, so re-walk per strip and tag.
            var tags = new Dictionary<long, int>(8192);
            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                for (var v = 0; v < verts.Length; v++)
                {
                    var p = verts[v];
                    var key = PackKey(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
                    tags.TryGetValue(key, out var mask);
                    tags[key] = mask | (1 << (f & 31));
                }
            }

            var shared = 0;
            var coplanar = 0;
            var spreadSum = 0f;
            var spreadMax = 0f;
            foreach (var kv in cells)
            {
                if (!tags.TryGetValue(kv.Key, out var mask))
                    continue;

                var bits = 0;
                var m = mask;
                while (m != 0)
                {
                    bits += m & 1;
                    m >>= 1;
                }

                if (bits < 2)
                    continue;

                shared++;
                var spread = kv.Value[1] - kv.Value[0];
                spreadSum += spread;
                if (spread > spreadMax)
                    spreadMax = spread;
                if (spread < 0.001f)
                    coplanar++;
            }

            sb.AppendLine("  asphalt strips = " + filters.Length + "  occupied 1m cells = " + cells.Count);
            sb.AppendLine("  cells covered by 2+ strips = " + shared +
                          "  (" + (100f * shared / Mathf.Max(1, cells.Count)).ToString("F2", CultureInfo.InvariantCulture) + "% of occupied)");
            sb.AppendLine("  of those, EXACTLY coplanar (spread < 1 mm) = " + coplanar);
            sb.AppendLine("  mean height spread = " + F(spreadSum / Mathf.Max(1, shared)) +
                          " m   max = " + F(spreadMax) + " m");

            var sameY = 0;
            for (var i = 0; i < stripY.Count; i++)
            for (var j = i + 1; j < stripY.Count; j++)
                if (Mathf.Abs(stripY[i] - stripY[j]) < 0.0005f)
                    sameY++;

            sb.AppendLine("  strip pairs sharing an identical Y = " + sameY +
                          " of " + (stripY.Count * (stripY.Count - 1) / 2));
        }

        /// <summary>
        ///     Measures whether trimmed asphalt strips still reach into a junction's paving.
        /// </summary>
        /// <remarks>
        ///     The accumulator merges every fill into one mesh, so a merged fan is NOT one polygon and
        ///     reconstructing the individual outlines from it is guesswork. This instead compares GROUND
        ///     COVERAGE: cells occupied by a junction fill vertex versus cells occupied by an asphalt
        ///     vertex at the same height. That is the coplanar-overlap question stated directly, and it
        ///     needs no knowledge of how the fills were triangulated. A correct trim leaves asphalt
        ///     abutting the junction rather than standing on it.
        /// </remarks>
        private static void ReportJunctionPenetration(StringBuilder sb, Transform networkRoot, List<Vector3> asphaltVerts)
        {
            sb.AppendLine();
            sb.AppendLine("JUNCTION vs ASPHALT GROUND COVERAGE (1 m cells, same height)");

            var junctions = networkRoot != null ? networkRoot.Find(ProceduralRoadNetworkNames.Junctions) : null;
            if (junctions == null)
            {
                sb.AppendLine("  no Junctions folder - junction fill is not being emitted");
                return;
            }

            const float cell = 0.25f;
            var fillCells = new Dictionary<long, float[]>(8192);
            var filters = junctions.GetComponentsInChildren<MeshFilter>(true);
            var fillVerts = 0;

            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                for (var v = 0; v < verts.Length; v++)
                {
                    var p = verts[v];
                    fillVerts++;
                    var key = PackKey(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
                    if (!fillCells.TryGetValue(key, out var rec))
                    {
                        rec = new[] { p.y, p.y, 1f };
                        fillCells[key] = rec;
                        continue;
                    }

                    if (p.y < rec[0]) rec[0] = p.y;
                    if (p.y > rec[1]) rec[1] = p.y;
                    rec[2] += 1f;
                }
            }

            if (fillVerts == 0)
            {
                sb.AppendLine("  junction fill has no vertices");
                return;
            }

            var asphaltInFillCells = 0;
            var heightMismatch = 0;
            var exactOverlap = 0;
            var minDelta = float.MaxValue;
            var maxDelta = float.MinValue;

            foreach (var p in asphaltVerts)
            {
                var key = PackKey(Mathf.FloorToInt(p.x / cell), Mathf.FloorToInt(p.z / cell));
                if (!fillCells.TryGetValue(key, out var rec))
                    continue;

                asphaltInFillCells++;
                var delta = p.y - rec[0];
                if (delta < minDelta) minDelta = delta;
                if (delta > maxDelta) maxDelta = delta;

                if (p.y < rec[0] - 0.001f || p.y > rec[1] + 0.001f)
                    heightMismatch++;
                else
                    exactOverlap++;
            }

            sb.AppendLine("  junction fill verts = " + fillVerts + "  cells (0.25 m) = " + fillCells.Count);
            sb.AppendLine("  asphalt verts sharing a fill cell = " + asphaltInFillCells +
                          " of " + asphaltVerts.Count +
                          "  (" + (100f * asphaltInFillCells / Mathf.Max(1, asphaltVerts.Count)).ToString("F2", CultureInfo.InvariantCulture) + "%)");
            sb.AppendLine("  of those, COPLANAR with the fill (<1 mm) = " + exactOverlap);
            sb.AppendLine("  at a different height = " + heightMismatch);
            if (asphaltInFillCells > 0)
                sb.AppendLine("  height delta (asphalt - fill) min=" + F(minDelta) + " m  max=" + F(maxDelta) + " m");

            // Cell sharing only says two vertices are NEAR each other. Whether that is the intended seam
            // or real intrusion is a question about the fill's interior, so it is answered by depth.
            ReportFillInterior(sb, filters, asphaltVerts);
        }

        /// <summary>
        ///     How deep asphalt vertices reach INSIDE a junction polygon, versus merely touching its rim.
        /// </summary>
        /// <remarks>
        ///     Each fill is emitted as a centre fan, so every triangle is (centre, outline[i],
        ///     outline[i+1]) and the centre is recoverable as the vertex common to consecutive
        ///     triangles. That reconstructs the real individual polygons even though the accumulator has
        ///     merged all of them into one mesh. A vertex sitting ON the boundary is the seam this work
        ///     intends; a vertex 10 cm inside the fill while coplanar with it is a genuine z-fight.
        /// </remarks>
        private static void ReportFillInterior(StringBuilder sb, MeshFilter[] filters, List<Vector3> asphaltVerts)
        {
            var polygons = 0;
            var inside = 0;
            var insideBeyondSeam = 0;
            var deepest = 0f;

            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                var tris = mesh.triangles;
                if (tris.Length < 9)
                    continue;

                for (var t = 0; t + 8 < tris.Length; t += 9)
                {
                    // Triangle 0 is (c, o0, o1) - indices 0,1,2 of the fan.
                    var centre = verts[tris[t]];
                    var a = verts[tris[t + 1]];
                    var b = verts[tris[t + 2]];
                    polygons++;

                    for (var v = 0; v < asphaltVerts.Count; v++)
                    {
                        var p = asphaltVerts[v];
                        if (Mathf.Abs(p.y - centre.y) > 0.001f)
                            continue;                            // not coplanar, cannot fight

                        var depth = TriangleDepth(p, centre, a, b);
                        if (depth <= 0.001f)
                            continue;                            // on or outside the rim: the seam

                        inside++;
                        if (depth > 0.10f)
                            insideBeyondSeam++;
                        if (depth > deepest)
                            deepest = depth;
                    }
                }
            }

            sb.AppendLine();
            sb.AppendLine("  FILL INTERIOR PENETRATION");
            sb.AppendLine("    fan triangles = " + polygons);
            sb.AppendLine("    coplanar asphalt verts strictly INSIDE a fan = " + inside);
            sb.AppendLine("    of those, deeper than 10 cm inside = " + insideBeyondSeam);
            sb.AppendLine("    deepest = " + F(deepest) + " m");
            sb.AppendLine("    (rim contact is the intended seam; deep interior contact is a z-fight)");
        }

        /// <summary>
        ///     Barycentric depth of a point inside a triangle, in the XZ plane; 0 when outside.
        /// </summary>
        private static float TriangleDepth(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(d) < 1e-9f)
                return 0f;

            var w1 = ((b.z - c.z) * (p.x - c.x) + (c.x - b.x) * (p.z - c.z)) / d;
            var w2 = ((c.z - a.z) * (p.x - c.x) + (a.x - c.x) * (p.z - c.z)) / d;
            var w3 = 1f - w1 - w2;
            if (w1 < 0f || w2 < 0f || w3 < 0f)
                return 0f;

            return Mathf.Min(w1, Mathf.Min(w2, w3));
        }

        /// <summary>
        ///     Finds ground covered by more than one layer at the same height - the condition that makes
        ///     a surface fight another one, whichever layers they belong to.
        /// </summary>
        /// <remarks>
        ///     The earlier strip test bit-masked strip objects, which cannot see a crossing between two
        ///     roads that share a material: <c>combineProceduralMeshesPerLayer</c> merges those into ONE
        ///     object, so an X junction between two local roads looked like a single strip. This instead
        ///     keys on layer (Asphalt / Junctions / Sidewalks) and counts vertices that share a fine cell
        ///     AND a height, which is the actual coplanarity, independent of how meshes were batched.
        /// </remarks>
        private static void ReportLayerGroundConflict(
            StringBuilder sb,
            Transform networkRoot,
            List<Vector3> asphaltVerts,
            float roadTopY)
        {
            sb.AppendLine();
            sb.AppendLine("LAYER GROUND CONFLICT (0.5 m cells holding vertices from 2+ layers at the same height)");

            if (networkRoot == null)
            {
                sb.AppendLine("  no network root");
                return;
            }

            const float cell = 0.5f;
            var layers = new List<(string Name, List<Vector3> Verts)>();
            foreach (var name in new[] { ProceduralRoadNetworkNames.Asphalt, ProceduralRoadNetworkNames.Junctions, ProceduralRoadNetworkNames.Sidewalks })
            {
                var child = networkRoot.Find(name);
                if (child == null)
                    continue;
                var verts = CollectVertices(child);
                if (verts.Count > 0)
                    layers.Add((name, verts));
            }

            sb.AppendLine("  layers present: " + (layers.Count == 0
                ? "<none>"
                : string.Join(", ", layers.ConvertAll(l => l.Name + "(" + l.Verts.Count + ")"))));

            for (var a = 0; a < layers.Count; a++)
            for (var b = a + 1; b < layers.Count; b++)
            {
                var first = new Dictionary<long, float>(layers[a].Verts.Count);
                foreach (var v in layers[a].Verts)
                {
                    var key = PackKey(Mathf.FloorToInt(v.x / cell), Mathf.FloorToInt(v.z / cell));
                    if (!first.TryGetValue(key, out var y) || v.y > y)
                        first[key] = v.y;
                }

                var shared = 0;
                var coplanar = 0;
                var worst = 0f;
                foreach (var v in layers[b].Verts)
                {
                    var key = PackKey(Mathf.FloorToInt(v.x / cell), Mathf.FloorToInt(v.z / cell));
                    if (!first.TryGetValue(key, out var y))
                        continue;

                    shared++;
                    var delta = Mathf.Abs(v.y - y);
                    if (delta < 0.001f)
                        coplanar++;
                    if (delta > worst)
                        worst = delta;
                }

                sb.AppendLine("  " + layers[a].Name + " x " + layers[b].Name +
                              ": shared cells=" + shared +
                              "  SAME HEIGHT (<1 mm)=" + coplanar +
                              "  worst delta=" + F(worst) + " m");
            }

            // Sidewalk height is the giveaway: its slab sits ~7 cm above the road surface, so a raised
            // sidewalk vertex inside a carriageway is the sidewalk standing on the road.
            var sidewalks = networkRoot.Find(ProceduralRoadNetworkNames.Sidewalks);
            if (sidewalks != null)
            {
                var raised = 0;
                foreach (var v in CollectVertices(sidewalks))
                    if (v.y > roadTopY + 0.04f)
                        raised++;
                sb.AppendLine("  sidewalk verts the layer above road surface (y > " +
                              F(roadTopY + 0.04f) + ") = " + raised +
                              "  <-- the drains you are seeing cross the carriageway");
            }
        }

        /// <summary>
        ///     Finds asphalt strips that physically cover the same ground at the same height.
        /// </summary>
        /// <remarks>
        ///     This is the measurement every earlier attempt failed to make. Bit-masking strip objects
        ///     cannot see it because <c>combineProceduralMeshesPerLayer</c> merges every road of one
        ///     material into a SINGLE object, so an X junction between two same-class roads is one object
        ///     and its crossing is invisible at object level. Comparing triangle CENTROIDS in a cell is
        ///     too coarse: two 10 m strips crossing at an angle place their centroids far apart while
        ///     their surfaces overlap across tens of square metres.
        /// </remarks>
        /// <remarks>
        ///     So this tests containment. Every flat triangle is indexed into a coarse grid, and every
        ///     vertex is then tested against the triangles it could fall inside. A vertex lying within a
        ///     triangle of the SAME layer, at the same height, is ground covered twice - which is exactly
        ///     the condition that makes two coplanar surfaces shatter.
        /// </remarks>
        private static void ReportAsphaltSelfOverlap(StringBuilder sb, Transform networkRoot)
        {
            sb.AppendLine();
            sb.AppendLine("ASPHALT SELF-OVERLAP (vertices lying inside a coplanar triangle of the same layer)");

            var asphalt = networkRoot != null ? networkRoot.Find(ProceduralRoadNetworkNames.Asphalt) : null;
            if (asphalt == null)
            {
                sb.AppendLine("  no Asphalt layer");
                return;
            }

            const float bucket = 8f;
            var filters = asphalt.GetComponentsInChildren<MeshFilter>(true);
            var triangles = new List<(Vector3 A, Vector3 B, Vector3 C, int Layer)>(8192);
            var index = new Dictionary<long, List<int>>(8192);

            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                var tris = mesh.triangles;
                for (var t = 0; t + 2 < tris.Length; t += 3)
                {
                    var a = verts[tris[t]];
                    var b = verts[tris[t + 1]];
                    var c = verts[tris[t + 2]];
                    if (Mathf.Abs(a.y - b.y) > 0.001f || Mathf.Abs(a.y - c.y) > 0.001f)
                        continue;

                    var id = triangles.Count;
                    triangles.Add((a, b, c, f));
                    var minX = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) / bucket);
                    var maxX = Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) / bucket);
                    var minZ = Mathf.FloorToInt(Mathf.Min(a.z, Mathf.Min(b.z, c.z)) / bucket);
                    var maxZ = Mathf.FloorToInt(Mathf.Max(a.z, Mathf.Max(b.z, c.z)) / bucket);
                    for (var x = minX; x <= maxX; x++)
                    for (var z = minZ; z <= maxZ; z++)
                    {
                        var key = PackKey(x, z);
                        if (!index.TryGetValue(key, out var list))
                        {
                            list = new List<int>(8);
                            index[key] = list;
                        }

                        list.Add(id);
                    }
                }
            }

            sb.AppendLine("  flat triangles indexed = " + triangles.Count);

            var insideSame = 0;
            var insideOther = 0;
            var samples = 0;
            var deepestCell = new Dictionary<long, int>(256);
            var cellSize = 4f;

            for (var f = 0; f < filters.Length; f++)
            {
                var mesh = filters[f].sharedMesh;
                if (mesh == null)
                    continue;

                var verts = mesh.vertices;
                for (var v = 0; v < verts.Length; v++)
                {
                    var p = verts[v];
                    if (!index.TryGetValue(PackKey(Mathf.FloorToInt(p.x / bucket), Mathf.FloorToInt(p.z / bucket)), out var list))
                        continue;

                    for (var i = 0; i < list.Count; i++)
                    {
                        var t = triangles[list[i]];
                        if (Mathf.Abs(p.y - t.A.y) > 0.001f)
                            continue;                                // not coplanar, cannot fight
                        if (!PointInTriangleXZ(p, t.A, t.B, t.C))
                            continue;

                        if (t.Layer == f)
                            insideSame++;
                        else
                            insideOther++;

                        var cellKey = PackKey(Mathf.FloorToInt(p.x / cellSize), Mathf.FloorToInt(p.z / cellSize));
                        deepestCell.TryGetValue(cellKey, out var n);
                        deepestCell[cellKey] = n + 1;

                        if (samples < 6)
                        {
                            sb.AppendLine("    vertex XZ (" + F(p.x) + ", " + F(p.z) + ") y=" + F(p.y) +
                                          " m sits inside triangle of layer " + t.Layer +
                                          (t.Layer == f ? " (SAME layer)" : " (other layer)"));
                            samples++;
                        }

                        break;                                       // one containing triangle is enough
                    }
                }
            }

            sb.AppendLine("  vertices inside a SAME-layer coplanar triangle = " + insideSame);
            sb.AppendLine("  vertices inside an OTHER-layer coplanar triangle = " + insideOther);
            sb.AppendLine("  distinct " + cellSize + " m cells affected = " + deepestCell.Count);

            var top = new List<KeyValuePair<long, int>>(deepestCell);
            top.Sort((a, b) => b.Value.CompareTo(a.Value));
            sb.AppendLine("  worst cells (vertices doubled up):");
            for (var i = 0; i < top.Count && i < 8; i++)
            {
                var cx = (int)(top[i].Key >> 32);
                var cz = (int)(uint)top[i].Key;
                sb.AppendLine("    XZ ~(" + (cx * cellSize) + ", " + (cz * cellSize) + ")  count=" + top[i].Value);
            }
        }

        /// <summary>True when the point lies within the triangle, tested in XZ.</summary>
        private static bool PointInTriangleXZ(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            var d = (b.z - c.z) * (a.x - c.x) + (c.x - b.x) * (a.z - c.z);
            if (Mathf.Abs(d) < 1e-9f)
                return false;

            var w1 = ((b.z - c.z) * (p.x - c.x) + (c.x - b.x) * (p.z - c.z)) / d;
            var w2 = ((c.z - a.z) * (p.x - c.x) + (a.x - c.x) * (p.z - c.z)) / d;
            var w3 = 1f - w1 - w2;
            // Strictly inside, so a shared edge or vertex is not counted as coverage.
            return w1 > 0.001f && w2 > 0.001f && w3 > 0.001f;
        }

        /// <summary>
        ///     Regenerates the roads from the builder's own layout and reports what the junction plan
        ///     actually does, split by junction KIND.
        /// </summary>
        /// <remarks>
        ///     Kind is the whole question here. A T junction has three arms that are real polyline
        ///     ENDPOINTS, so it can be trimmed. An X junction found by axis-aligned crossing is two roads
        ///     passing through each other with NO endpoint there, so no trim can apply. Reporting them
        ///     together hides that difference, which is exactly what happened: an aggregate "arms
        ///     unattributed=64" said nothing about which junctions were affected.
        /// </remarks>
        private static void ReportJunctionPlan(StringBuilder sb, RoadNetworkSettings settings)
        {
            sb.AppendLine();
            sb.AppendLine("JUNCTION PLAN BY KIND (roads regenerated from the builder's layout)");

            var builder = UnityEngine.Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
            if (builder == null || settings == null)
            {
                sb.AppendLine("  no builder or settings");
                return;
            }

            var layout = builder.Layout;
            if (layout == null)
            {
                sb.AppendLine("  builder has no layout");
                return;
            }

            RoadNetworkRuntime network;
            try
            {
                network = CityMathRoadLayoutGenerator.Generate(layout, settings, layout.layoutSeed);
            }
            catch (System.Exception e)
            {
                sb.AppendLine("  regenerate failed: " + e.GetType().Name + ": " + e.Message);
                return;
            }

            var roads = network.Roads;
            sb.AppendLine("  layoutSeed=" + layout.layoutSeed + "  roads regenerated=" + roads.Count);

            var junctions = JunctionRegistry.Detect(roads);
            var t = 0;
            var x = 0;
            var corner = 0;
            for (var i = 0; i < junctions.Count; i++)
            {
                if (junctions[i].Kind == JunctionKind.T) t++;
                else if (junctions[i].Kind == JunctionKind.X) x++;
                else corner++;
            }

            sb.AppendLine("  detected junctions = " + junctions.Count + "  (T=" + t + " X=" + x + " Corner=" + corner + ")");
            sb.AppendLine();

            // Per-kind tally of whether every arm found a road endpoint to trim.
            var stats = new Dictionary<JunctionKind, (int Junctions, int Arms, int Attributed, int EndpointReach, float MaxTrim)>();
            var shown = 0;

            for (var i = 0; i < junctions.Count; i++)
            {
                var j = junctions[i];
                if (j.Kind == JunctionKind.Corner)
                    continue;

                if (!JunctionApproachUtility.TryGetArms(j, roads, settings, out var approaches, out var arms))
                    continue;

                stats.TryGetValue(j.Kind, out var s);
                s.Junctions++;
                for (var a = 0; a < approaches.Length && a < arms.Length; a++)
                {
                    s.Arms++;
                    var arm = arms[a];
                    if (!arm.IsValid)
                        continue;

                    s.Attributed++;
                    var points = roads[arm.RoadIndex].pointsXZ;
                    var endpoint = arm.AtEnd ? points[^1] : points[0];
                    var reach = Vector2.Distance(j.PositionXZ, endpoint);
                    if (reach < 0.01f)
                        s.EndpointReach++;

                    var polygon = RoadJunctionGeometry.TryBuildPolygon(j.PositionXZ, approaches);
                    if (polygon != null)
                    {
                        var trim = RoadJunctionGeometry.ResolveTrimDistance(
                            j.PositionXZ + approaches[a].ApproachDir * reach, approaches, a, polygon);
                        if (trim > s.MaxTrim)
                            s.MaxTrim = trim;
                    }
                }

                stats[j.Kind] = s;

                // Show the first few T junctions in detail - that is the case being worked on.
                if (j.Kind == JunctionKind.T && shown < 4)
                {
                    var polygon = RoadJunctionGeometry.TryBuildPolygon(j.PositionXZ, approaches);
                    sb.AppendLine("  T junction at (" + F(j.PositionXZ.x) + ", " + F(j.PositionXZ.y) + ")" +
                                  "  arms=" + approaches.Length +
                                  "  polygon=" + (polygon == null ? "<null>" : polygon.Count + " pts"));
                    for (var a = 0; a < approaches.Length && a < arms.Length; a++)
                    {
                        var arm = arms[a];
                        var reach = arm.IsValid
                            ? Vector2.Distance(j.PositionXZ, arm.AtEnd ? roads[arm.RoadIndex].pointsXZ[^1] : roads[arm.RoadIndex].pointsXZ[0])
                            : -1f;
                        sb.AppendLine("    arm " + a + " dir=(" + F(approaches[a].ApproachDir.x) + ", " +
                                      F(approaches[a].ApproachDir.y) + ") halfWidth=" + F(approaches[a].RoadHalfWidth) +
                                      " -> road " + (arm.IsValid ? arm.RoadIndex.ToString() : "<NONE>") +
                                      (arm.IsValid ? (arm.AtEnd ? " end" : " start") : "") +
                                      " reachFromCentre=" + F(reach));
                    }

                    shown++;
                }
            }

            sb.AppendLine();
            foreach (var kv in stats)
            {
                var s = kv.Value;
                sb.AppendLine("  " + kv.Key + ": junctions=" + s.Junctions +
                              " arms=" + s.Arms +
                              " attributed=" + s.Attributed +
                              " (endpointWithin1cm=" + s.EndpointReach + ")" +
                              " maxTrim=" + F(s.MaxTrim) + " m");
            }

            sb.AppendLine("  (an arm with no road is one no trim can reach - it will overlap the junction)");
        }

        /// <summary>
        ///     Where the raised sidewalk vertices that sit on a carriageway actually are. A tight cluster
        ///     is a localised defect; a scatter along every road is a systematic one.
        /// </summary>
        private static void ReportOffenders(
            StringBuilder sb,
            List<Vector3> centres,
            List<Vector3> sidewalkVerts,
            float roadTopY)
        {
            sb.AppendLine();
            sb.AppendLine("RAISED SIDEWALK ON CARRIAGEWAY — WHERE");

            if (centres.Count == 0)
            {
                sb.AppendLine("  no centreline points");
                return;
            }

            const float cell = 4f;
            var grid = new Dictionary<long, List<int>>(centres.Count);
            for (var i = 0; i < centres.Count; i++)
            {
                var key = PackKey(Mathf.FloorToInt(centres[i].x / cell), Mathf.FloorToInt(centres[i].z / cell));
                if (!grid.TryGetValue(key, out var list))
                {
                    list = new List<int>(4);
                    grid[key] = list;
                }

                list.Add(i);
            }

            var above = roadTopY + 0.02f;
            var offenders = new List<Vector3>(1024);
            for (var v = 0; v < sidewalkVerts.Count; v++)
            {
                var p = sidewalkVerts[v];
                if (p.y <= above)
                    continue;
                if (NearestDistance(p, centres, grid, cell) < 5f)
                    offenders.Add(p);
            }

            sb.AppendLine("  offenders = " + offenders.Count);
            if (offenders.Count == 0)
                return;

            // Cluster by 8 m so a single bad junction reads as one group, not hundreds of points.
            const float cluster = 8f;
            var groups = new Dictionary<long, int[]>(64);
            for (var i = 0; i < offenders.Count; i++)
            {
                var p = offenders[i];
                var key = PackKey(Mathf.FloorToInt(p.x / cluster), Mathf.FloorToInt(p.z / cluster));
                groups.TryGetValue(key, out var g);
                if (g == null)
                    g = new[] { 0, 0, 0 };                        // count, sumX, sumZ
                g[0]++;
                g[1] += Mathf.RoundToInt(p.x);
                g[2] += Mathf.RoundToInt(p.z);
                groups[key] = g;
            }

            var list2 = new List<KeyValuePair<long, int[]>>(groups);
            list2.Sort((a, b) => b.Value[0].CompareTo(a.Value[0]));

            sb.AppendLine("  distinct 8 m clusters = " + list2.Count + "  (top 15 by count)");
            for (var i = 0; i < list2.Count && i < 15; i++)
            {
                var g = list2[i].Value;
                sb.AppendLine("    count=" + g[0] +
                              "  near XZ (" + (g[1] / g[0]) + ", " + (g[2] / g[0]) + ")");
            }

            var raisedTotal = 0;
            for (var v = 0; v < sidewalkVerts.Count; v++)
                if (sidewalkVerts[v].y > above)
                    raisedTotal++;

            sb.AppendLine("  offenders as a share of raised verts = " +
                          (100f * offenders.Count / Mathf.Max(1, raisedTotal)).ToString("F2", CultureInfo.InvariantCulture) + "%");
        }

        private static float NearestDistance(
            Vector3 point,
            List<Vector3> points,
            Dictionary<long, List<int>> grid,
            float cell)
        {
            var best = float.MaxValue;
            var cx = Mathf.FloorToInt(point.x / cell);
            var cz = Mathf.FloorToInt(point.z / cell);

            for (var ring = 0; ring <= 4; ring++)
            {
                for (var x = cx - ring; x <= cx + ring; x++)
                for (var z = cz - ring; z <= cz + ring; z++)
                {
                    var onRing = Mathf.Abs(x - cx) == ring || Mathf.Abs(z - cz) == ring;
                    if (ring > 0 && !onRing)
                        continue;

                    if (!grid.TryGetValue(PackKey(x, z), out var list))
                        continue;

                    for (var i = 0; i < list.Count; i++)
                    {
                        var e = points[list[i]];
                        var dx = e.x - point.x;
                        var dz = e.z - point.z;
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
