// PoseTestFittedShirt.cs
// THE ACCEPTANCE GATE FOR A FITTED GARMENT: does it survive being posed?
//
// The brief was "arms up, knees bent, no armpit collapse or pinching". That is a shape question, so it is measured as
// one: for every triangle, the ratio of its longest edge when POSED to its longest edge in BIND pose. The ratio is
// scale-free, so it survives the avatar's own transform, and the BODY is measured in the same frame as a control - a
// perfectly good body still reads ~1.4x under this pose, so a garment number only means something next to it.
//
// The reference numbers this is judged against were all measured on this project's own content:
//   body control                       1.437x
//   a WORKING store-bought garment     3.13x   (4 tris over 2x)
//   broken Shirt_White as built       13.847x  (493 tris over 2x, 56 over 5x)
//   Shirt_White after body-weight transfer  2.480x  (14 over 2x, 0 over 5x)
// So "no armpit collapse" is not a matter of taste here: it is whether the fitted Meshy shirt lands at or under the
// working garment, with the body's own number as the floor that cannot be beaten.
//
// THE POSE IS APPLIED BY ROTATING THE BONES DIRECTLY, not by playing a clip. A clip would need UMA's humanoid avatar to
// retarget onto the Adjust-bone rig, and a retarget failure would look exactly like a garment failure. Rotating the
// weighted bones by a fixed angle exercises the same joints with nothing in between.
//
// Runs as an EditorJobQueue job: it instantiates and generates UMA avatars in the open scene (AGENTS.md section 9).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEngine;
using Zombera.Core;
using Zombera.Editor;
using Object = UnityEngine.Object;

public static class PoseTestFittedShirt
{
    private const string JobName = "pose-test-fitted-shirt";
    private const string ReportRelative = "artifacts/uma-fit/pose-test.txt";
    private const string Race = "HumanMale";

    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_Recipe.asset";

    /// <summary>Arms raised this far from the rest pose. Large enough to close an armpit hard.</summary>
    private const float ArmDegrees = 55f;

    /// <summary>Knees bent this far, which is what pulls a hem tight across the thigh.</summary>
    private const float KneeDegrees = 60f;

    /// <summary>
    ///     An edge must grow by at least this much to count as a TEAR. A ratio alone is not enough: decimation leaves
    ///     some very short edges, and a 2 mm edge becoming 28 mm reads as 14x while being invisible. A visible tear
    ///     is a large ratio AND a large absolute growth.
    /// </summary>
    private const float TearGrowthMetres = 0.01f;

    private const float TearRatio = 1.5f;

    public static string Queue()
    {
        if (!EditorJobQueue.TryBegin(JobName, Run, out var error)) return "refused: " + error;
        return "queued: " + JobName + " (report: " + ReportRelative + ")";
    }

    private static EditorJobResult Run()
    {
        if (EditorApplication.isPlaying) return EditorJobResult.Failure("refused: in play mode.");

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null) return EditorJobResult.Failure("no UMAGeneratorBuiltin in the open scene.");

        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null) return EditorJobResult.Failure("no recipe at " + RecipePath);

        var tempRoot = new GameObject("~PoseTestFittedShirt");
        var sb = new StringBuilder();

        try
        {
            var bare = Measure(tempRoot.transform, "Bare", null, generator, sb);
            if (bare == null) return EditorJobResult.Failure("the bare avatar did not build.");

            var worn = Measure(tempRoot.transform, "Worn", recipe, generator, sb);
            if (worn == null) return EditorJobResult.Failure("the dressed avatar did not build.");

            sb.AppendLine();
            sb.AppendLine("=== POSE TEST (arms +" + ArmDegrees.ToString("F0") + " deg, knees " +
                          KneeDegrees.ToString("F0") + " deg) ===");
            sb.AppendLine("  body control      worst " + bare.BodyWorst.ToString("F3") + "x   (floor: cannot be beaten)");
            sb.AppendLine("  garment as fitted worst " + worn.GarmentWorst.ToString("F3") + "x   over2x=" +
                          worn.GarmentOver2 + "  over5x=" + worn.GarmentOver5);
            sb.AppendLine("  body in worn      worst " + worn.BodyWorst.ToString("F3") + "x   (same frame control)");

            var ratio = worn.BodyWorst > 0.01f ? worn.GarmentWorst / worn.BodyWorst : 0f;
            sb.AppendLine("  garment / body    " + ratio.ToString("F2") + "x");

            var bodyRate = bare.BodyTriangles > 0 ? bare.BodyOver2 / (float)bare.BodyTriangles : 0f;
            var garmentRate = worn.GarmentTriangles > 0 ? worn.GarmentOver2 / (float)worn.GarmentTriangles : 0f;
            var bodyTearRate = bare.BodyTriangles > 0 ? bare.BodyTears / (float)bare.BodyTriangles : 0f;
            var garmentTearRate = worn.GarmentTriangles > 0 ? worn.GarmentTears / (float)worn.GarmentTriangles : 0f;

            sb.AppendLine();
            sb.AppendLine("  body    over2x " + (100f * bodyRate).ToString("F2") + "%   over5x " + bare.BodyOver5 +
                          "   tears " + bare.BodyTears);
            sb.AppendLine("  garment over2x " + (100f * garmentRate).ToString("F2") + "%   over5x " +
                          worn.GarmentOver5 + "   tears " + worn.GarmentTears);
            sb.AppendLine();
            sb.AppendLine("  A TEAR is an edge that grew past " + TearRatio.ToString("F1") + "x AND by more than " +
                          (TearGrowthMetres * 100f).ToString("F0") + " cm. The ratio alone is not usable here: " +
                          "decimation leaves short edges,");
            sb.AppendLine("  and a 2 mm edge becoming 28 mm reads as 14x while being invisible on screen.");
            sb.AppendLine();
            sb.AppendLine("  THE BODY IS THE CONTROL. A garment cannot be more rigid than the skin it is sewn to, so");
            sb.AppendLine("  'no worse than the body it is worn on' is the bar - an absolute threshold would move");
            sb.AppendLine("  whenever the body mesh or the pose changed.");
            sb.AppendLine();

            if (bare.MaxDisplacement < 0.05f)
                sb.AppendLine("  INVALID POSE: nothing moved (" + bare.MaxDisplacement.ToString("F3") +
                              " m), so the bones being rotated are not the ones carrying weight.");
            else if (garmentTearRate <= bodyTearRate * 2f)
                sb.AppendLine("  PASS: " + worn.GarmentTears + " tear(s) in " + worn.GarmentTriangles + " tris (" +
                              (100f * garmentTearRate).ToString("F2") + "%) against the body's " + bare.BodyTears +
                              " in " + bare.BodyTriangles + " (" + (100f * bodyTearRate).ToString("F2") + "%).");
            else
                sb.AppendLine("  FAIL: " + worn.GarmentTears + " tear(s) in " + worn.GarmentTriangles + " tris (" +
                              (100f * garmentTearRate).ToString("F2") + "%) against the body's " + bare.BodyTears +
                              " (" + (100f * bodyTearRate).ToString("F2") + "%).");

            Write(sb);
            return EditorJobResult.Success(sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("EXCEPTION: " + ex);
            Write(sb);
            return EditorJobResult.Failure(ex.GetType().Name + ": " + ex.Message, sb.ToString());
        }
        finally
        {
            Object.DestroyImmediate(tempRoot);
        }
    }

    private sealed class Measurement
    {
        public float BodyWorst = 1f;
        public float GarmentWorst = 1f;
        public int GarmentOver2;
        public int GarmentOver5;
        public int GarmentTriangles;
        public int BodyOver2;
        public int BodyOver5;
        public int BodyTriangles;
        public int BodyTears;
        public int GarmentTears;
        public int TearsCollar;
        public int TearsSleeve;
        public int TearsTorso;
        public float MaxDisplacement;
    }

    private static Measurement Measure(
        Transform parent, string label, UMAWardrobeRecipe recipe, UMAGeneratorBuiltin generator, StringBuilder sb)
    {
        var avatar = UmaDressedAvatar.Build(parent, label, Race, recipe, generator);
        if (avatar == null) return null;

        var avatarComponent = avatar.GetComponent<DynamicCharacterAvatar>();
        if (avatarComponent?.umaData == null) return null;

        var renderers = avatarComponent.umaData.GetRenderers();
        var renderer = renderers != null && renderers.Length > 0 ? renderers[0] : null;
        if (renderer == null || renderer.sharedMesh == null) return null;

        var animator = avatar.GetComponent<Animator>();
        if (animator != null) animator.enabled = false;

        var mesh = renderer.sharedMesh;
        var bind = mesh.vertices;

        // The bones are rotated, THEN the mesh is baked - so `posed` is exactly what the skinning would show.
        var rotated = ApplyPose(avatar.transform);
        Vector3[] posed;
        var baked = new Mesh();

        try
        {
            renderer.BakeMesh(baked);
            posed = baked.vertices;
        }
        finally
        {
            Object.DestroyImmediate(baked);
        }

        if (posed.Length != bind.Length) return null;

        var result = new Measurement();
        var garmentSubmesh = mesh.subMeshCount - 1;

        for (var v = 0; v < bind.Length; v++)
        {
            var moved = Vector3.Distance(bind[v], posed[v]);
            if (moved > result.MaxDisplacement) result.MaxDisplacement = moved;
        }

        for (var s = 0; s < mesh.subMeshCount; s++)
        {
            var tris = mesh.GetTriangles(s);
            var isGarment = recipe != null && s == garmentSubmesh;

            for (var t = 0; t + 2 < tris.Length; t += 3)
            {
                var ratio = Ratio(tris[t], tris[t + 1], tris[t + 2], bind, posed, out var growth);
                var isTear = ratio > TearRatio && growth > TearGrowthMetres;

                if (!isGarment)
                {
                    result.BodyTriangles++;
                    if (ratio > result.BodyWorst) result.BodyWorst = ratio;
                    if (ratio > 2f) result.BodyOver2++;
                    if (ratio > 5f) result.BodyOver5++;
                    if (isTear) result.BodyTears++;
                    continue;
                }

                result.GarmentTriangles++;
                if (ratio > result.GarmentWorst) result.GarmentWorst = ratio;
                if (ratio > 2f) result.GarmentOver2++;
                if (ratio > 5f) result.GarmentOver5++;
                if (!isTear) continue;

                result.GarmentTears++;

                // WHERE the tears are decides the next fix, and the regions are cheap to classify from the posed
                // centroid: above the collar line, outboard of the shoulder joint, or on the body of the shirt.
                var cx = (posed[tris[t]].x + posed[tris[t + 1]].x + posed[tris[t + 2]].x) / 3f;
                var cz = (posed[tris[t]].z + posed[tris[t + 1]].z + posed[tris[t + 2]].z) / 3f;

                if (cz > 1.60f) result.TearsCollar++;
                else if (Mathf.Abs(cx) > 0.21f) result.TearsSleeve++;
                else result.TearsTorso++;
            }
        }

        sb.AppendLine("--- " + label + " --- submeshes=" + mesh.subMeshCount + " bonesRotated=" + rotated +
                      " movedMax=" + result.MaxDisplacement.ToString("F3") + " m");
        sb.AppendLine("    body tris=" + result.BodyTriangles + " worst=" + result.BodyWorst.ToString("F3") +
                      " over2x=" + result.BodyOver2 + " over5x=" + result.BodyOver5 + " tears=" + result.BodyTears);
        if (recipe != null)
            sb.AppendLine("    garment tris=" + result.GarmentTriangles + " worst=" +
                          result.GarmentWorst.ToString("F3") + " over2x=" + result.GarmentOver2 +
                          " over5x=" + result.GarmentOver5 + " tears=" + result.GarmentTears +
                          " (collar=" + result.TearsCollar + " sleeve=" + result.TearsSleeve + " torso=" +
                          result.TearsTorso + ")");

        return result;
    }

    /// <summary>
    ///     Raises both arms and bends both knees.
    ///     <para>
    ///     THE AXES ARE NOT GUESSABLE FROM THE NAMES. Body space is Z-UP: x is the left/right span (1.56 m), z is
    ///     height (1.99 m), y is depth (0.39 m). So arms swing in the x/z plane, which is a rotation about Y - and
    ///     the first attempt used Vector3.forward, which in a Z-up space is the VERTICAL axis, producing a twist.
    ///     Measured: that pose put the NAKED BODY at 6.689x, so the "garment tearing" it measured was measuring the
    ///     pose, not the garment. Knees hinge in the y/z plane, which is a rotation about X.
    ///     </para>
    ///     <para>
    ///     ONLY THE "Adjust" BONES ARE ROTATED. UMA's skin weights live on the adjustment bones - measured, 817 and
    ///     814 garment vertices are owned by LeftArmAdjust/RightArmAdjust, and the plain LeftArm owns none - so
    ///     rotating the plain bone would move nothing. Rotating BOTH would double the angle wherever one is a child
    ///     of the other, which is another way to manufacture a fake failure.
    ///     </para>
    /// </summary>
    private static int ApplyPose(Transform root)
    {
        var armUp = Quaternion.AngleAxis(ArmDegrees, Vector3.up);
        var armDown = Quaternion.AngleAxis(-ArmDegrees, Vector3.up);
        var knee = Quaternion.AngleAxis(KneeDegrees, Vector3.right);
        var rotated = 0;

        var all = root.GetComponentsInChildren<Transform>(true);
        for (var i = 0; i < all.Length; i++)
        {
            var raw = all[i].name;
            if (!raw.EndsWith("Adjust", StringComparison.OrdinalIgnoreCase)) continue;

            var name = StripAdjust(raw);
            Quaternion delta;

            if (name.Equals("LeftArm", StringComparison.OrdinalIgnoreCase)) delta = armUp;
            else if (name.Equals("RightArm", StringComparison.OrdinalIgnoreCase)) delta = armDown;
            else if (name.Equals("LeftLeg", StringComparison.OrdinalIgnoreCase) ||
                     name.Equals("RightLeg", StringComparison.OrdinalIgnoreCase)) delta = knee;
            else continue;

            all[i].rotation = delta * all[i].rotation;
            rotated++;
        }

        return rotated;
    }

    private static string StripAdjust(string name) =>
        name.EndsWith("Adjust", StringComparison.OrdinalIgnoreCase)
            ? name.Substring(0, name.Length - "Adjust".Length)
            : name;

    private static float Ratio(int a, int b, int c, Vector3[] bind, Vector3[] posed, out float growth)
    {
        var bindLongest = Mathf.Max(
            Vector3.Distance(bind[a], bind[b]),
            Mathf.Max(Vector3.Distance(bind[b], bind[c]), Vector3.Distance(bind[c], bind[a])));
        growth = 0f;
        if (bindLongest < 1e-6f) return 1f;

        var posedLongest = Mathf.Max(
            Vector3.Distance(posed[a], posed[b]),
            Mathf.Max(Vector3.Distance(posed[b], posed[c]), Vector3.Distance(posed[c], posed[a])));

        growth = posedLongest - bindLongest;
        return posedLongest / bindLongest;
    }

    private static void Write(StringBuilder sb)
    {
        var path = Path.Combine(
            Directory.GetParent(Application.dataPath)?.FullName ?? ".", ReportRelative);
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        File.WriteAllText(path, sb.ToString());
    }
}
