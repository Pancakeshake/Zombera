// MeasureGarmentOffset.cs - the translation that puts the garment back ON the body.
//
// The measurements so far say the fit error is a pure translation, not a rotation or a scale: the garment's
// depth extent differs from the body's torso by only 12 mm while its CENTRE is 31 mm off. Rather than guess a
// correction, this computes it: pair every garment vertex with its nearest body vertex and average the delta.
// Because the garment is a closed shell, the outward clearance contributes equally in every surface direction
// and cancels in the mean, leaving the rigid offset.
//
// The residual is reported before and after applying the estimate, so the correction is verified rather than
// assumed - a wrong space shows up as a residual that does not improve.

using System;
using System.Globalization;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;

public static class MeasureGarmentOffset
{
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const string ReportRelative = "artifacts/uma-export/garment-offset.txt";
    private const int GarmentVertexCount = 6327;

    public static string Run()
    {
        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return "no recipe";
        var generator = UnityEngine.Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        if (generator == null) return "no generator";

        var root = new GameObject("~MeasureOffset");
        root.hideFlags = HideFlags.DontSave;
        var lines = new StringBuilder();

        void Say(string text)
        {
            lines.AppendLine(text);
            Debug.Log("[offset] " + text);
            Write(lines.ToString());
        }

        try
        {
            root.AddComponent<Animator>();
            var avatar = root.AddComponent<DynamicCharacterAvatar>();
            avatar.markNotReadable = false;
            avatar.keepAvatar = true;
            avatar.RecreateAnimatorOnRaceChange = false;
            UmaGlobalLibraryService.TryBindAvatarLibrary(avatar, allowGlobalFallback: true);
            UmaAnimationControllerUtility.EnsureAnimationController(avatar);
            avatar.ChangeRace("HumanMale");
            avatar.SetSlot(recipe.wardrobeSlot, recipe.name);
            avatar.BuildCharacter();
            if (avatar.umaData == null) return "umaData null";
            generator.GenerateSingleUMA(avatar.umaData, true);
            var animator = root.GetComponent<Animator>();
            if (animator != null) animator.enabled = false;

            var renderer = avatar.umaData.GetRenderers()[0];
            var mesh = renderer.sharedMesh;
            var vertices = mesh.vertices;
            var materials = renderer.sharedMaterials;

            var body = new System.Collections.Generic.List<Vector3>();
            var garment = new System.Collections.Generic.List<Vector3>();
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var indices = mesh.GetTriangles(s);
                var used = new bool[vertices.Length];
                for (var i = 0; i < indices.Length; i++) used[indices[i]] = true;
                var material = s < materials.Length && materials[s] != null ? materials[s].name : "";
                var isBody = material.IndexOf("Skin", StringComparison.OrdinalIgnoreCase) >= 0
                             || material.IndexOf("SSS", StringComparison.OrdinalIgnoreCase) >= 0;
                var count = 0;
                for (var i = 0; i < vertices.Length; i++) if (used[i]) count++;
                var isGarment = !isBody && count == GarmentVertexCount;
                if (!isBody && !isGarment) continue;
                for (var i = 0; i < vertices.Length; i++)
                {
                    if (!used[i]) continue;
                    var world = renderer.transform.TransformPoint(vertices[i]);
                    (isBody ? body : garment).Add(world);
                }
            }

            Say("body verts=" + body.Count + " garment verts=" + garment.Count);
            if (body.Count == 0 || garment.Count == 0) return "could not separate body from garment";

            // nearest body vertex for each garment vertex, in the garment's own frame
            var deltas = new Vector3[garment.Count];
            var nearestDistances = new float[garment.Count];
            for (var i = 0; i < garment.Count; i++)
            {
                var best = float.MaxValue;
                var bestPoint = Vector3.zero;
                for (var j = 0; j < body.Count; j++)
                {
                    var d = (garment[i] - body[j]).sqrMagnitude;
                    if (d >= best) continue;
                    best = d;
                    bestPoint = body[j];
                }

                nearestDistances[i] = Mathf.Sqrt(best);
                deltas[i] = bestPoint - garment[i];
            }

            Array.Sort(nearestDistances);
            Say(string.Format(CultureInfo.InvariantCulture,
                "nearest-body distance: median={0:F4} p90={1:F4} m",
                nearestDistances[nearestDistances.Length / 2],
                nearestDistances[(int)(nearestDistances.Length * 0.9f)]));

            var mean = Vector3.zero;
            for (var i = 0; i < deltas.Length; i++) mean += deltas[i];
            mean /= deltas.Length;
            Say(string.Format(CultureInfo.InvariantCulture,
                "MEAN DELTA (body - garment): x {0:+0.0000;-0.0000}  y {1:+0.0000;-0.0000}  z {2:+0.0000;-0.0000} m",
                mean.x, mean.y, mean.z));

            // per-axis medians, robust against the few armpit vertices that pair wrongly
            var xs = new float[deltas.Length];
            var ys = new float[deltas.Length];
            var zs = new float[deltas.Length];
            for (var i = 0; i < deltas.Length; i++)
            {
                xs[i] = deltas[i].x;
                ys[i] = deltas[i].y;
                zs[i] = deltas[i].z;
            }

            Array.Sort(xs);
            Array.Sort(ys);
            Array.Sort(zs);
            var median = new Vector3(xs[xs.Length / 2], ys[ys.Length / 2], zs[zs.Length / 2]);
            Say(string.Format(CultureInfo.InvariantCulture,
                "MEDIAN DELTA                x {0:+0.0000;-0.0000}  y {1:+0.0000;-0.0000}  z {2:+0.0000;-0.0000} m",
                median.x, median.y, median.z));

            // residual after applying the shift: move the garment by the estimate and recompute the pairing
            var shifted = new float[garment.Count];
            for (var i = 0; i < garment.Count; i++)
            {
                var moved = garment[i] + mean;
                var best = float.MaxValue;
                for (var j = 0; j < body.Count; j++)
                {
                    var d = (moved - body[j]).sqrMagnitude;
                    if (d < best) best = d;
                }

                shifted[i] = Mathf.Sqrt(best);
            }

            Array.Sort(shifted);
            Say(string.Format(CultureInfo.InvariantCulture,
                "residual median: {0:F4} -> {1:F4} m  (p90 {2:F4} -> {3:F4})",
                nearestDistances[nearestDistances.Length / 2], shifted[shifted.Length / 2],
                nearestDistances[(int)(nearestDistances.Length * 0.9f)],
                shifted[(int)(shifted.Length * 0.9f)]));

            Say(string.Format(CultureInfo.InvariantCulture,
                "APPLY AT EXPORT: --offset {0:F4},{1:F4},{2:F4}  (add this to every garment vertex, metres)",
                mean.x, mean.y, mean.z));
            Say("DONE_OFFSET");
            return lines.ToString();
        }
        catch (Exception exception)
        {
            Say("FAILED " + exception.GetType().Name + ": " + exception.Message);
            return lines.ToString();
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static void Write(string text)
    {
        var root = Path.GetDirectoryName(Application.dataPath) ?? Application.dataPath;
        var path = Path.Combine(root, ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root);
        File.WriteAllText(path, text);
    }
}
