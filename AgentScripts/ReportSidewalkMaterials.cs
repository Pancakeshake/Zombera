using System.Text;
using UnityEngine;

/// <summary>Reports the material actually assigned to each sidewalk object in the live scene.</summary>
public static class ReportSidewalkMaterials
{
    public static string Run()
    {
        var root = GameObject.Find("ProceduralRoadNetwork");
        if (root == null) { return "ProceduralRoadNetwork NOT FOUND"; }

        var sidewalks = root.transform.Find("Sidewalks");
        if (sidewalks == null) { return "Sidewalks folder NOT FOUND"; }

        var sb = new StringBuilder();
        sb.Append("Sidewalks children=").Append(sidewalks.childCount).Append('\n');

        var missing = 0;
        for (var i = 0; i < sidewalks.childCount; i++)
        {
            var child = sidewalks.GetChild(i);
            sb.Append("  ").Append(child.name).Append(' ');
            sb.Append(child.childCount > 0 ? "(folder)" : "(mesh)");
            sb.Append('\n');
            Describe(child, sb, ref missing, "    ");
        }

        sb.Append("renderersWithNoMaterial=").Append(missing);
        return sb.ToString();
    }

    private static void Describe(Transform t, StringBuilder sb, ref int missing, string indent)
    {
        var filter = t.GetComponent<MeshFilter>();
        var renderer = t.GetComponent<MeshRenderer>();
        if (filter != null && renderer != null)
        {
            var mat = renderer.sharedMaterial;
            var verts = filter.sharedMesh != null ? filter.sharedMesh.vertexCount : 0;
            if (mat == null) { missing++; }
            sb.Append(indent).Append(t.name).Append(" verts=").Append(verts)
              .Append(" mat=").Append(mat == null ? "<NONE>" : mat.name).Append('\n');
        }

        for (var i = 0; i < t.childCount; i++) { Describe(t.GetChild(i), sb, ref missing, indent + "  "); }
    }
}
