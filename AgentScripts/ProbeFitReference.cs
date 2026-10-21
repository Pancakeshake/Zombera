// ProbeFitReference.cs
// Verifies the Phase 1 fitter core against the reference measurements taken during plan review.
//
// Checks, all read-only:
//   1. UmaBodyReference assembles HumanMale and passes its own bounds gate.
//   2. The result matches the recorded reference: Center (0,0,1.00) Extents (0.78,0.19,1.00),
//      height 2.0 on Z, 102 weighted bones.
//   3. UmaRaceBonePose accumulates origins from Position and lands them in GLOBAL space - i.e. the
//      accumulated head bone sits near the head's measured vertex cloud (z ~ 1.86), NOT at the origin.
//      This is the check that would have caught the frame error in the original plan.
//   4. The weighted-bone vocabulary, and what each candidate region fragment matches against it.
//      This produces the data UmaFitProfileLibrary's defaults need.
//
// Writes artifacts/uma-fit/body-reference-probe.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using Zombera.Editor;

public static class ProbeFitReference
{
    private const string OutFile = "artifacts/uma-fit/body-reference-probe.txt";

    // The fragments the fit profiles will be authored from.
    private static readonly string[] Fragments =
    {
        "Head", "Neck", "Spine", "LowerBack", "Shoulder", "Arm",
        "Hand", "UpLeg", "Leg", "Foot", "Toe", "Hips"
    };

    public static string Run()
    {
        var sb = new StringBuilder();
        var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
        var outPath = Path.Combine(projectRoot, OutFile.Replace('/', Path.DirectorySeparatorChar));
        var summary = "no race probed";

        try
        {
            summary = ProbeRace(sb, "HumanMale");
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            summary = "EXCEPTION: " + ex.GetType().Name + ": " + ex.Message;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(outPath) ?? ".");
        File.WriteAllText(outPath, sb.ToString());
        return summary + " -> wrote " + OutFile;
    }

    private static string ProbeRace(StringBuilder sb, string race)
    {
        sb.AppendLine("=== BODY REFERENCE: " + race + " ===");

        if (!UmaBodyReference.TryLoad(race, out var body, out var bodyReason))
        {
            sb.AppendLine("  FAILED: " + bodyReason);
            return "body reference FAILED: " + bodyReason;
        }

        sb.AppendLine("  " + body.Describe());
        for (var i = 0; i < body.Diagnostics.Count; i++)
            sb.AppendLine("    diag: " + body.Diagnostics[i]);

        // --- check 2: the recorded reference numbers
        var size = body.Bounds.size;
        var center = body.Bounds.center;
        sb.AppendLine();
        sb.AppendLine("  REFERENCE CHECK (recorded: center (0.000, 0.000, 1.000) size (1.560, 0.380, 2.000)):");
        sb.AppendLine("    center=(" + F(center.x) + ", " + F(center.y) + ", " + F(center.z) + ")" +
                      "  size=(" + F(size.x) + ", " + F(size.y) + ", " + F(size.z) + ")");
        sb.AppendLine("    heightOnZ=" + F(size.z) + "  weightedBones=" + body.WeightedBoneHashes.Count);
        sb.AppendLine("    feetZ=" + F(body.Bounds.min.z) + "  headTopZ=" + F(body.Bounds.max.z));

        // --- check 3: the skeleton lands in the same space as the vertices
        sb.AppendLine();
        sb.AppendLine("=== BONE POSE: " + race + " ===");

        if (!UmaRaceBonePose.TryLoad(race, out var pose, out var poseReason))
        {
            sb.AppendLine("  FAILED: " + poseReason);
            return "bone pose FAILED: " + poseReason;
        }

        sb.AppendLine("  bones=" + pose.BoneCount + " roots=[" + string.Join(", ", pose.RootNames) + "]");
        for (var i = 0; i < pose.Diagnostics.Count; i++)
            sb.AppendLine("    diag: " + pose.Diagnostics[i]);

        // Reconcile the bone frame with the vertex frame BEFORE anything is measured against it.
        if (!pose.CalibrateTo(body, out var calibReason))
        {
            sb.AppendLine("  CALIBRATION FAILED: " + calibReason);
            return "calibration FAILED: " + calibReason;
        }

        sb.AppendLine("  calibrated: frame=" + pose.CalibrationLabel +
                      " residual=" + F(pose.CalibrationResidual) + " m");

        // If the accumulation were in the wrong space these would sit near the origin instead.
        sb.AppendLine();
        sb.AppendLine("  SPACE CHECK (origins must land on the body, not at the origin):");
        ReportOrigin(sb, pose, "Head", body);
        ReportOrigin(sb, pose, "Neck", body);
        ReportOrigin(sb, pose, "Hips", body);
        ReportOrigin(sb, pose, "Foot", body);

        // --- check 4: region fragments against the WEIGHTED vocabulary
        sb.AppendLine();
        sb.AppendLine("=== REGION FRAGMENTS vs the weighted vocabulary ===");
        sb.AppendLine("  (a fragment must match at least one bone that CARRIES WEIGHT, or its region is empty)");

        var dominant = DominantBones(body, out var dominantBounds);
        sb.AppendLine("  distinct dominant bones: " + dominant.Count + " (of " + body.WeightedBoneHashes.Count +
                      " weighted); every vertex is counted once");

        for (var f = 0; f < Fragments.Length; f++)
            ReportFragment(sb, body, pose, dominant, Fragments[f]);

        // --- check 5: region binding and weighting
        sb.AppendLine();
        sb.AppendLine("=== REGION BINDING (fragments -> bones -> weights) ===");
        sb.AppendLine("  (a usable region needs weighted bones AND body vertices; the last row is the trap)");

        ReportBinding(sb, body, pose, "Helmet", new[] { "Head" }, 0f);
        ReportBinding(sb, body, pose, "Backpack", new[] { "Spine" }, 0f);
        ReportBinding(sb, body, pose, "ChestPlate", new[] { "Spine", "LowerBack" }, 0f);
        // Paired regions are tested OFF-MIDLINE: at x=0 every left/right pair is equidistant and the resulting
        // 50/50 split is an artifact of the probe, not of the binding. Labels are by X sign, not by name,
        // because the side convention lives in the calibrated frame and is asserted by the dominance check.
        ReportBinding(sb, body, pose, "Boot (x-)", new[] { "Foot", "Toe" }, -0.15f);
        ReportBinding(sb, body, pose, "Boot (x+)", new[] { "Foot", "Toe" }, 0.15f);
        ReportBinding(sb, body, pose, "Glove (left)", new[] { "LeftHand" }, -0.40f);
        ReportBinding(sb, body, pose, "Waist", new[] { "LowerBack" }, 0f);
        ReportBinding(sb, body, pose, "TRAP (Hips)", new[] { "Hips" }, 0f);

        // --- check 6: does each bone's dominant-vertex cloud sit at that bone's own rest position?
        // This is the check that catches a bone-index mix-up: a region can look plausible by name while the
        // vertices it actually owns belong to the other side of the body.
        sb.AppendLine();
        sb.AppendLine("=== PER-BONE DOMINANCE (vertex cloud must follow the bone's own origin) ===");

        ReportDominance(sb, body, pose, dominant, "LeftFoot");
        ReportDominance(sb, body, pose, dominant, "RightFoot");
        ReportDominance(sb, body, pose, dominant, "LeftHand");
        ReportDominance(sb, body, pose, dominant, "RightHand");
        ReportDominance(sb, body, pose, dominant, "HeadAdjust");
        ReportDominance(sb, body, pose, dominant, "SpineAdjust");

        // --- check 7: what transform reconciles the BONE frame with the VERTEX frame?
        // Midline bones already agree (HeadAdjust gap 0.06), while every sided bone is mirrored in X and Y with
        // Z preserved - the signature of a 180-degree rotation about Z. Instead of assuming that, score each
        // candidate rotation on how well it makes the bone cloud match the vertex cloud.
        sb.AppendLine();
        sb.AppendLine("=== FRAME FIT (which rotation reconciles bone origins with vertex clouds?) ===");
        ReportFrameFit(sb, body, pose, dominant);

        // --- the vocabulary itself, deduplicated, so defaults can be authored from real names
        sb.AppendLine();
        sb.AppendLine("=== FULL BONE VOCABULARY (all " + pose.BoneCount + ", * = carries weight) ===");
        var names = new List<string>();
        for (var i = 0; i < pose.Hashes.Count; i++)
        {
            var hash = pose.Hashes[i];
            pose.TryGetName(hash, out var name);
            names.Add((body.WeightedBoneHashes.Contains(hash) ? "* " : "  ") + name);
        }

        names.Sort(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < names.Count; i++)
            sb.AppendLine("  " + names[i]);

        return "body verts=" + body.VertexCount + " tris=" + body.TriangleCount +
               " bones=" + pose.BoneCount + " weightedBones=" + body.WeightedBoneHashes.Count +
               " heightZ=" + F(size.z);
    }

    private static void ReportOrigin(StringBuilder sb, UmaRaceBonePose pose, string fragment, UmaBodyReference body)
    {
        for (var i = 0; i < pose.Hashes.Count; i++)
        {
            var hash = pose.Hashes[i];
            pose.TryGetName(hash, out var name);
            if (name == null || name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            pose.TryGetOrigin(hash, out var origin);
            sb.AppendLine("    " + Pad(name) + " origin=(" + F(origin.x) + ", " + F(origin.y) + ", " + F(origin.z) +
                          ")" + (body.WeightedBoneHashes.Contains(hash) ? "  [weighted]" : "  [no weight]"));
        }
    }

    /// <summary>Per-vertex dominant bone (largest single influence) - the region selector's basis.</summary>
    private static Dictionary<int, List<int>> DominantBones(UmaBodyReference body, out Bounds bounds)
    {
        var byBone = new Dictionary<int, List<int>>();
        var has = false;
        var min = Vector3.zero;
        var max = Vector3.zero;

        for (var v = 0; v < body.VertexCount; v++)
        {
            var start = body.InfluenceOffset[v];
            var count = body.InfluenceCount[v];
            if (count == 0)
                continue;

            var bestWeight = -1f;
            var bestHash = 0;
            for (var i = 0; i < count; i++)
            {
                var w = body.InfluenceWeight[start + i];
                if (w <= bestWeight)
                    continue;
                bestWeight = w;
                bestHash = body.InfluenceBoneHash[start + i];
            }

            if (!byBone.TryGetValue(bestHash, out var list))
            {
                list = new List<int>();
                byBone[bestHash] = list;
            }

            list.Add(v);

            var p = body.Vertices[v];
            if (!has) { min = p; max = p; has = true; }
            else
            {
                if (p.x < min.x) min.x = p.x;
                if (p.y < min.y) min.y = p.y;
                if (p.z < min.z) min.z = p.z;
                if (p.x > max.x) max.x = p.x;
                if (p.y > max.y) max.y = p.y;
                if (p.z > max.z) max.z = p.z;
            }
        }

        bounds = has ? new Bounds((min + max) * 0.5f, max - min) : new Bounds();
        return byBone;
    }

    private static void ReportFragment(
        StringBuilder sb, UmaBodyReference body, UmaRaceBonePose pose,
        Dictionary<int, List<int>> dominant, string fragment)
    {
        var matchedBones = new List<string>();
        var weightedBones = new List<string>();
        var vertexCount = 0;
        var has = false;
        var min = Vector3.zero;
        var max = Vector3.zero;
        var selectedHashes = new List<int>();

        for (var i = 0; i < pose.Hashes.Count; i++)
        {
            var hash = pose.Hashes[i];
            pose.TryGetName(hash, out var name);
            if (name == null || name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            matchedBones.Add(name);
            var weighted = body.WeightedBoneHashes.Contains(hash);
            if (weighted)
            {
                weightedBones.Add(name);
                selectedHashes.Add(hash);
            }
        }

        for (var s = 0; s < selectedHashes.Count; s++)
        {
            if (!dominant.TryGetValue(selectedHashes[s], out var verts))
                continue;

            for (var i = 0; i < verts.Count; i++)
            {
                var p = body.Vertices[verts[i]];
                vertexCount++;
                if (!has) { min = p; max = p; has = true; }
                else
                {
                    if (p.x < min.x) min.x = p.x;
                    if (p.y < min.y) min.y = p.y;
                    if (p.z < min.z) min.z = p.z;
                    if (p.x > max.x) max.x = p.x;
                    if (p.y > max.y) max.y = p.y;
                    if (p.z > max.z) max.z = p.z;
                }
            }
        }

        var regionBounds = has ? new Bounds((min + max) * 0.5f, max - min) : new Bounds();
        var verdict = selectedHashes.Count == 0
            ? "  <-- EMPTY REGION: matches no weighted bone"
            : (vertexCount == 0 ? "  <-- EMPTY REGION: matched bones own no vertices" : string.Empty);

        sb.AppendLine();
        sb.AppendLine("  '" + fragment + "': matched " + matchedBones.Count + " name(s), " +
                      weightedBones.Count + " weighted, " + vertexCount + " dominant vertices" + verdict);
        sb.AppendLine("      weighted matches: " + (weightedBones.Count == 0
            ? "(none)"
            : string.Join(", ", weightedBones)));
        if (vertexCount > 0)
        {
            sb.AppendLine("      bounds center=(" + F(regionBounds.center.x) + ", " + F(regionBounds.center.y) +
                          ", " + F(regionBounds.center.z) + ") size=(" + F(regionBounds.size.x) + ", " +
                          F(regionBounds.size.y) + ", " + F(regionBounds.size.z) + ")");
        }
    }

    private static string Pad(string value) => (value ?? "(null)").PadRight(26);

    private static void ReportBinding(
        StringBuilder sb, UmaBodyReference body, UmaRaceBonePose pose, string label, string[] fragments,
        float sideOffset)
    {
        var region = UmaBoneRegionBinding.Resolve(body, pose, fragments);
        sb.AppendLine();
        sb.AppendLine("  " + label + " <- [" + string.Join(", ", fragments) + "]");
        sb.AppendLine("    " + region.Describe());

        if (region.UnweightedMatches.Count > 0)
            sb.AppendLine("    matched a real bone but no weight: " + string.Join(", ", region.UnweightedMatches));
        if (region.UnmatchedFragments.Count > 0)
            sb.AppendLine("    fragments matching nothing: " + string.Join(", ", region.UnmatchedFragments));

        if (!region.IsUsable)
            return;

        // The bones' actual rest positions, so a weighting can be checked against geometry rather than trusted.
        var origins = new List<string>();
        for (var i = 0; i < region.BoneHashes.Count && i < 8; i++)
        {
            pose.TryGetOrigin(region.BoneHashes[i], out var origin);
            origins.Add(region.BoneNames[i] + "@" + F3(origin));
        }

        if (origins.Count > 0)
        {
            sb.AppendLine("    bone origins: " + string.Join("  ", origins) +
                          (region.BoneHashes.Count > 8 ? "  (+" + (region.BoneHashes.Count - 8) + " more)" : ""));
        }

        // Weight the region centre (optionally shifted to one side), then points offset along Z so an
        // inter-bone blend is visible.
        var centre = region.Bounds.center + new Vector3(sideOffset, 0f, 0f);
        var lift = region.Bounds.size.z * 0.5f;
        ReportWeights(sb, region, pose, "centre", centre);
        ReportWeights(sb, region, pose, "top+", centre + new Vector3(0f, 0f, lift));
        ReportWeights(sb, region, pose, "bottom-", centre - new Vector3(0f, 0f, lift));
    }

    private static void ReportWeights(
        StringBuilder sb, UmaBoneRegionBinding region, UmaRaceBonePose pose, string label, Vector3 point)
    {
        if (!region.TryWeigh(point, pose, 4, UmaBoneRegionBinding.DefaultPower,
                UmaBoneRegionBinding.DefaultDistanceFloor, out var hashes, out var weights))
        {
            sb.AppendLine("    weigh " + label + ": FAILED");
            return;
        }

        var sum = 0f;
        var parts = new List<string>();
        for (var i = 0; i < hashes.Length; i++)
        {
            pose.TryGetName(hashes[i], out var name);
            parts.Add((name ?? hashes[i].ToString()) + "=" + weights[i].ToString("F3"));
            sum += weights[i];
        }

        sb.AppendLine("    weigh " + label + " " + F3(point) + ": " + string.Join(", ", parts) +
                      "  sum=" + sum.ToString("F6") + " n=" + hashes.Length);
    }

    private static string F3(Vector3 v) => "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";

    /// <summary>
    ///     Scores candidate rotations by how well they make bone origins match the centroids of the vertices
    ///     they dominate. Both sets are mean-centred first, so this isolates ROTATION from translation - a pure
    ///     offset cannot flatter a candidate.
    /// </summary>
    private static void ReportFrameFit(
        StringBuilder sb, UmaBodyReference body, UmaRaceBonePose pose, Dictionary<int, List<int>> dominant)
    {
        var bones = new List<Vector3>();
        var clouds = new List<Vector3>();
        var labels = new List<string>();

        for (var i = 0; i < pose.Hashes.Count; i++)
        {
            var hash = pose.Hashes[i];
            if (!dominant.TryGetValue(hash, out var verts) || verts.Count < 5)
                continue;

            pose.TryGetOrigin(hash, out var origin);
            var sum = Vector3.zero;
            for (var v = 0; v < verts.Count; v++)
                sum += body.Vertices[verts[v]];

            bones.Add(origin);
            clouds.Add(sum / verts.Count);
            pose.TryGetName(hash, out var name);
            labels.Add(name);
        }

        if (bones.Count < 6)
        {
            sb.AppendLine("  too few bones with dominant vertices to fit (" + bones.Count + ")");
            return;
        }

        var meanBone = Vector3.zero;
        var meanCloud = Vector3.zero;
        for (var i = 0; i < bones.Count; i++)
        {
            meanBone += bones[i];
            meanCloud += clouds[i];
        }

        meanBone /= bones.Count;
        meanCloud /= clouds.Count;

        sb.AppendLine("  pairs=" + bones.Count + "  meanBone=" + F3(meanBone) + "  meanCloud=" + F3(meanCloud));

        var candidates = new (string label, Vector3 euler)[]
        {
            ("identity", new Vector3(0f, 0f, 0f)),
            ("rotZ180", new Vector3(0f, 0f, 180f)),
            ("rotY180", new Vector3(0f, 180f, 0f)),
            ("rotX180", new Vector3(180f, 0f, 0f)),
            ("rotY+90", new Vector3(0f, 90f, 0f)),
            ("rotY-90", new Vector3(0f, -90f, 0f)),
            ("rotX+90", new Vector3(90f, 0f, 0f)),
            ("rotX-90", new Vector3(-90f, 0f, 0f))
        };

        var best = -1;
        var bestRms = float.MaxValue;

        for (var c = 0; c < candidates.Length; c++)
        {
            var rotation = Quaternion.Euler(candidates[c].euler);
            var total = 0f;

            for (var i = 0; i < bones.Count; i++)
            {
                var rotated = rotation * (bones[i] - meanBone);
                var target = clouds[i] - meanCloud;
                total += (rotated - target).sqrMagnitude;
            }

            var rms = Mathf.Sqrt(total / bones.Count);
            sb.AppendLine("    " + candidates[c].label.PadRight(10) + " rms=" + F(rms));

            if (rms < bestRms)
            {
                bestRms = rms;
                best = c;
            }
        }

        if (best < 0)
            return;

        sb.AppendLine("  BEST = " + candidates[best].label + " (rms " + F(bestRms) + ")");
        sb.AppendLine("  worst-case-pair detail under BEST:");

        // Show the largest residuals, so a candidate that wins on average but fails somewhere is visible.
        var rotation2 = Quaternion.Euler(candidates[best].euler);
        var residuals = new List<(float err, string text)>();
        for (var i = 0; i < bones.Count; i++)
        {
            var rotated = rotation2 * (bones[i] - meanBone) + meanCloud;
            var err = Vector3.Distance(rotated, clouds[i]);
            residuals.Add((err, labels[i] + " bone->" + F3(rotated) + " cloud->" + F3(clouds[i]) +
                                " err=" + F(err)));
        }

        residuals.Sort((a, b) => b.err.CompareTo(a.err));
        for (var i = 0; i < Mathf.Min(6, residuals.Count); i++)
            sb.AppendLine("    " + residuals[i].text);
    }

    /// <summary>
    ///     For each bone matching `fragment`, prints the bone's rest origin next to the centroid of the vertices
    ///     it dominates. If the two disagree, the weights are being attributed to the wrong bone.
    /// </summary>
    private static void ReportDominance(
        StringBuilder sb, UmaBodyReference body, UmaRaceBonePose pose,
        Dictionary<int, List<int>> dominant, string fragment)
    {
        for (var i = 0; i < pose.Hashes.Count; i++)
        {
            var hash = pose.Hashes[i];
            pose.TryGetName(hash, out var name);
            if (name == null || name.IndexOf(fragment, StringComparison.Ordinal) < 0)
                continue;

            pose.TryGetOrigin(hash, out var origin);

            if (!dominant.TryGetValue(hash, out var verts) || verts.Count == 0)
            {
                sb.AppendLine("  " + Pad(name) + " bone@" + F3(origin) + "  owns 0 vertices");
                continue;
            }

            var sum = Vector3.zero;
            var min = body.Vertices[verts[0]];
            var max = min;
            for (var v = 0; v < verts.Count; v++)
            {
                var p = body.Vertices[verts[v]];
                sum += p;
                if (p.x < min.x) min.x = p.x;
                if (p.y < min.y) min.y = p.y;
                if (p.z < min.z) min.z = p.z;
                if (p.x > max.x) max.x = p.x;
                if (p.y > max.y) max.y = p.y;
                if (p.z > max.z) max.z = p.z;
            }

            var cloudCentre = sum / verts.Count;
            var gap = Vector3.Distance(origin, cloudCentre);
            sb.AppendLine("  " + Pad(name) + " bone@" + F3(origin) + "  owns " + verts.Count +
                          " verts, cloud@" + F3(cloudCentre) + "  gap=" + F(gap) +
                          (gap > 0.35f ? "   <-- SUSPICIOUS: cloud is far from its own bone" : string.Empty));
        }
    }

    private static string F(float value) => value.ToString("F3");
}
