// ProbeFittedDecimate.cs
// Tests the ordering hypothesis: does decimating AFTER the fit produce fewer chords than decimating before it?
//
// WHY. The pipeline decimates the raw Meshy shirt to 2,000 triangles and then fits that coarse mesh, so the fitter has to
// drag 130-190 mm facets across the armpit and the shoulder - and the budget ladder proved those facets do not get
// smaller at any budget from 2,500 to 9,000. The alternative is to fit the dense mesh first, where the surface can follow
// the body everywhere, and only then spend the 2,000 triangles. A quadric-error collapse measured against an already
// fitted surface has a different set of candidates from one measured against the raw export, so this is a real
// difference, not a reordering for its own sake.
//
// The probe compares three meshes with the same acceptance gate:
//   A  the fitted 6,000-triangle mesh (control, as the pipeline produces it today)
//   B  that same mesh decimated to 2,000 in FITTED space  <- the hypothesis
//   C  the fitted mesh decimated to 2,000 with curvature-aware placement off (so the split is attributable)
using System.Text;
using UnityMeshSimplifier;
using UnityEngine;
using Zombera.Editor;

public static class ProbeFittedDecimate
{
    private const string Fitted =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/Model/Meshy_Test_TShirt_FittedAligned.asset";

    public static string Run()
    {
        var fitted = UnityEditor.AssetDatabase.LoadAssetAtPath<Mesh>(Fitted);
        if (fitted == null) return "missing " + Fitted;

        if (!UmaBodyReference.TryLoad("HumanMale", out var body, out var reason))
            return "no body: " + reason;

        var query = UmaBodySurfaceQuery.Build(body);
        var clearance = UmaFitToBodyStage.DefaultClearance("Chest");
        var text = new StringBuilder();
        text.AppendLine("clearance " + (clearance * 1000f).ToString("F1") + " mm, budget 2000");
        text.AppendLine();

        Measure(text, "A  fitted as-is (" + (fitted.triangles.Length / 3) + " tris)", fitted, body, query, clearance);

        var flat = Decimate(fitted, 2000, preserveCurvature: false);
        Measure(text, "B  fitted then decimated to 2000", flat, body, query, clearance);

        var curved = Decimate(fitted, 2000, preserveCurvature: true);
        Measure(text, "C  fitted then decimated to 2000 (curvature-aware)", curved, body, query, clearance);

        if (flat != null) Object.DestroyImmediate(flat);
        if (curved != null) Object.DestroyImmediate(curved);
        return text.ToString();
    }

    private static void Measure(
        StringBuilder text, string label, Mesh mesh, UmaBodyReference body, UmaBodySurfaceQuery query, float clearance)
    {
        if (mesh == null)
        {
            text.AppendLine(label + ": (mesh was not produced)");
            text.AppendLine();
            return;
        }

        var result = UmaFitAcceptance.Analyze(
            mesh.vertices, mesh.triangles, body, query, clearance, UmaFitQuality.Strict);

        text.AppendLine(label);
        text.AppendLine("  " + result.Describe().Replace("\n", "\n  "));
        text.AppendLine();
    }

    private static Mesh Decimate(Mesh source, int targetTriangles, bool preserveCurvature)
    {
        var triangles = source.triangles.Length / 3;
        if (triangles <= targetTriangles) return null;

        var simplifier = new MeshSimplifier();
        simplifier.Initialize(source);
        simplifier.PreserveBorderEdges = false;
        simplifier.PreserveUVSeamEdges = false;
        simplifier.PreserveUVFoldoverEdges = false;
        simplifier.PreserveSurfaceCurvature = preserveCurvature;
        simplifier.Agressiveness = 4;
        simplifier.SimplifyMesh(Mathf.Clamp((float)targetTriangles / triangles, 0.005f, 1f));
        return simplifier.ToMesh();
    }
}
