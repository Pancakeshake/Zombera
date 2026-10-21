// ProbeGarmentFit.cs
// Phase 2 validation, using the garments the project already has as GROUND TRUTH.
//
// Three things, in order of increasing value:
//
//  1. THE GRID MUST AGREE WITH BRUTE FORCE. The uniform grid is an optimisation; if it disagrees with a linear
//     scan over every triangle then every distance downstream is quietly wrong. This compares both on random
//     points and reports the worst disagreement, so the speed-up is proven rather than assumed.
//
//  2. THE SIGN MUST BE RIGHT. A pseudonormal that flips inside the armpit would make "inside the body" read as
//     "outside" exactly where clearance matters most. Checked against a point deep inside the torso.
//
//  3. THE AUTHORED GARMENTS ESTABLISH THE ACCEPTANCE BAND. The shirt, backpack, hat and boots in this project
//     are ALREADY CORRECTLY FITTED - they were placed by hand in Blender and they render correctly in game. So
//     measuring their distance to the body gives the real numbers a fitted accessory has to hit, instead of a
//     5-40 mm band inherited from a document. A fitter that scores worse than the authored shirt is wrong.
//
// Writes artifacts/uma-fit/garment-fit-probe.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Editor;

public static class ProbeGarmentFit
{
    private const string OutFile = "artifacts/uma-fit/garment-fit-probe.txt";
    private const string Race = "HumanMale";

    private static readonly string[] Garments =
    {
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/Model/Shirt_White.fbx",
        "Assets/01_Game/03_Characters/Clothing/Shoulders/Backpack/Model/Backpack.fbx",
        "Assets/01_Game/03_Characters/Clothing/Helmet/Camo_Hat/Model/Camo_Hat.fbx",
        "Assets/01_Game/03_Characters/Clothing/Feet/Boots/Model/Boots.fbx"
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var summary = "unknown";

        try
        {
            if (!UmaBodyReference.TryLoad(Race, out var body, out var bodyReason))
            {
                sb.AppendLine("FAILED body: " + bodyReason);
                Write(projectRoot, sb);
                return "body FAILED: " + bodyReason;
            }

            var query = UmaBodySurfaceQuery.Build(body);
            sb.AppendLine("=== BODY ===");
            sb.AppendLine("  " + body.Describe());
            sb.AppendLine("  grid cellSize=" + query.CellSize.ToString("F4") + " m over " + body.TriangleCount +
                          " triangles");

            var gridAgreement = ValidateGrid(sb, body, query);
            ValidateSign(sb, body, query);
            MeasureGarments(sb, query);

            summary = "grid agreement maxErr=" + gridAgreement.ToString("F5") + " m";
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            summary = "EXCEPTION: " + ex.GetType().Name + ": " + ex.Message;
        }

        Write(projectRoot, sb);
        return summary + " -> wrote " + OutFile;
    }

    /// <summary>
    ///     Compares the grid against a linear scan over every triangle. Any disagreement is a bug in the grid or
    ///     the early-out, not a rounding difference, so it reports the worst case and the count.
    /// </summary>
    private static float ValidateGrid(StringBuilder sb, UmaBodyReference body, UmaBodySurfaceQuery query)
    {
        sb.AppendLine();
        sb.AppendLine("=== 1. GRID vs BRUTE FORCE ===");

        const int samples = 200;
        var random = new System.Random(20261017);
        var bounds = body.Bounds;
        var size = bounds.size * 1.2f;
        var min = bounds.center - size * 0.5f;

        var worstError = 0f;
        var mismatches = 0;
        var gridTotal = 0;
        var bruteTotal = 0;

        for (var s = 0; s < samples; s++)
        {
            var point = new Vector3(
                min.x + (float)random.NextDouble() * size.x,
                min.y + (float)random.NextDouble() * size.y,
                min.z + (float)random.NextDouble() * size.z);

            if (!query.TryClosest(point, out var hit))
            {
                mismatches++;
                continue;
            }

            var brute = BruteForceDistanceSq(body, point, out _);
            var grid = hit.Distance * hit.Distance;

            gridTotal++;
            if (brute < float.MaxValue)
                bruteTotal++;

            var error = Mathf.Abs(Mathf.Sqrt(grid) - Mathf.Sqrt(brute));
            if (error > worstError)
                worstError = error;

            if (error > 0.001f)
            {
                mismatches++;
                if (mismatches <= 5)
                {
                    sb.AppendLine("  MISMATCH at " + F3(point) + "  grid=" + F(hit.Distance) +
                                  "  brute=" + F(Mathf.Sqrt(brute)));
                }
            }
        }

        sb.AppendLine("  samples=" + samples + " gridHits=" + gridTotal + " bruteHits=" + bruteTotal);
        sb.AppendLine("  worst |grid-brute| = " + F(worstError) + " m   mismatches(>1mm)=" + mismatches);

        if (mismatches == 0 && worstError < 0.001f)
            sb.AppendLine("  PASS - the grid reproduces brute force exactly");
        else
            sb.AppendLine("  FAIL - the grid disagrees with brute force");

        return worstError;
    }

    /// <summary>Checks the pseudonormal produces a negative signed distance inside the body and positive outside.</summary>
    private static void ValidateSign(StringBuilder sb, UmaBodyReference body, UmaBodySurfaceQuery query)
    {
        sb.AppendLine();
        sb.AppendLine("=== 2. SIGNED DISTANCE ===");

        // The torso centroid is unambiguously inside; a point well clear of the body is unambiguously outside.
        var inside = body.Bounds.center;

        if (query.TryClosest(inside, out var insideHit))
        {
            sb.AppendLine("  centre " + F3(inside) + " -> signed=" + F(insideHit.SignedDistance) +
                          " normal=" + F3(insideHit.Normal) +
                          (insideHit.SignedDistance < 0f ? "  PASS (inside)" : "  FAIL (should be negative)"));
        }

        var outside = body.Bounds.center + new Vector3(0f, 0f, 3f);
        if (query.TryClosest(outside, out var outsideHit))
        {
            sb.AppendLine("  +3m Z " + F3(outside) + " -> signed=" + F(outsideHit.SignedDistance) +
                          (outsideHit.SignedDistance > 0f ? "  PASS (outside)" : "  FAIL (should be positive)"));
        }

        // WHICH WAY DO THE BODY'S TRIANGLES ACTUALLY WIND? Signed volume settles it globally and cheaply:
        // V = 1/6 * sum over triangles of (a x b) . c. A correctly outward-wound closed mesh gives a POSITIVE
        // volume; reversed winding gives a negative one, which would invert EVERY signed distance in this file.
        // A 70 kg human is about 0.07 cubic metres, so the magnitude is a sanity check on the unit scale too.
        var volume = 0.0;
        for (var t = 0; t < body.TriangleCount; t++)
        {
            var a = body.Vertices[body.Triangles[t * 3]];
            var b = body.Vertices[body.Triangles[t * 3 + 1]];
            var c = body.Vertices[body.Triangles[t * 3 + 2]];
            volume += Vector3.Dot(Vector3.Cross(a, b), c) / 6.0;
        }

        sb.AppendLine("  signed volume of the union = " + volume.ToString("F4") + " m^3" +
                      (volume > 0 ? "  (outward winding)" : "  (INWARD winding - every sign above is inverted)"));
        sb.AppendLine("  expected ~0.07 m^3 for a human; the union of 9 OVERLAPPING slots inflates it, which");
        sb.AppendLine("  is itself a caveat: where two shells overlap, 'inside' is ambiguous.");
    }

    /// <summary>
    ///     Distance from each authored garment to the body. These garments are already correctly fitted, so the
    ///     numbers they produce are the target a fitter has to beat.
    /// </summary>
    private static void MeasureGarments(StringBuilder sb, UmaBodySurfaceQuery query)
    {
        sb.AppendLine();
        sb.AppendLine("=== 3. AUTHORED GARMENTS vs THE BODY (the acceptance band) ===");
        sb.AppendLine("  these were fitted by hand in Blender and render correctly, so these numbers are the target");

        for (var g = 0; g < Garments.Length; g++)
        {
            var path = Garments[g];
            var name = Path.GetFileNameWithoutExtension(path);

            if (!File.Exists(Absolute(path)))
            {
                sb.AppendLine("  " + name + ": MISSING " + path);
                continue;
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var renderer = prefab != null ? prefab.GetComponentInChildren<SkinnedMeshRenderer>(true) : null;
            var mesh = renderer != null ? renderer.sharedMesh : null;
            if (mesh == null)
            {
                sb.AppendLine("  " + name + ": no skinned mesh in the prefab");
                continue;
            }

            var vertices = mesh.vertices;
            if (vertices == null || vertices.Length == 0)
            {
                sb.AppendLine("  " + name + ": empty mesh");
                continue;
            }

            var distances = new List<float>(vertices.Length);
            var insideCount = 0;

            for (var v = 0; v < vertices.Length; v++)
            {
                if (!query.TryClosest(vertices[v], out var hit))
                    continue;

                distances.Add(hit.Distance);
                if (hit.SignedDistance < 0f)
                    insideCount++;
            }

            if (distances.Count == 0)
            {
                sb.AppendLine("  " + name + ": no vertices could be measured");
                continue;
            }

            distances.Sort();
            var median = distances[distances.Count / 2];
            var p90 = distances[Mathf.Min(distances.Count - 1, Mathf.RoundToInt(distances.Count * 0.9f))];
            var p99 = distances[Mathf.Min(distances.Count - 1, Mathf.RoundToInt(distances.Count * 0.99f))];
            var max = distances[distances.Count - 1];

            // Bounds prove the garment is in the SAME SPACE as the body; a garment in the wrong space reports
            // a plausible median while sitting metres away.
            var bmin = vertices[0];
            var bmax = vertices[0];
            for (var v = 1; v < vertices.Length; v++)
            {
                bmin = Vector3.Min(bmin, vertices[v]);
                bmax = Vector3.Max(bmax, vertices[v]);
            }

            sb.AppendLine();
            sb.AppendLine("  " + name + "  verts=" + vertices.Length);
            sb.AppendLine("    bounds centre=" + F3((bmin + bmax) * 0.5f) + " size=" + F3(bmax - bmin));
            sb.AppendLine("    distance to body: median=" + F(median) + " p90=" + F(p90) + " p99=" + F(p99) +
                          " max=" + F(max) + " m");
            sb.AppendLine("    vertices INSIDE the body: " + insideCount + " of " + distances.Count +
                          " (" + (100f * insideCount / distances.Count).ToString("F1") + "%)");
        }
    }

    private static float BruteForceDistanceSq(UmaBodyReference body, Vector3 point, out int triangle)
    {
        triangle = -1;
        var best = float.MaxValue;
        var triangleCount = body.TriangleCount;

        for (var t = 0; t < triangleCount; t++)
        {
            var a = body.Vertices[body.Triangles[t * 3]];
            var b = body.Vertices[body.Triangles[t * 3 + 1]];
            var c = body.Vertices[body.Triangles[t * 3 + 2]];

            var closest = UmaBodySurfaceQuery.ClosestPointOnTriangle(point, a, b, c);
            var distanceSq = (closest - point).sqrMagnitude;
            if (distanceSq >= best)
                continue;

            best = distanceSq;
            triangle = t;
        }

        return best;
    }

    private static string Absolute(string assetPath) =>
        Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".",
            assetPath.Replace('/', Path.DirectorySeparatorChar));

    private static void Write(string projectRoot, StringBuilder sb)
    {
        var path = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }

    private static string F(float v) => v.ToString("F4");
    private static string F3(Vector3 v) => "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
}
