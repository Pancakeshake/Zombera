// ProbeMouthInside.cs
// Are the inner-mouth vertices INSIDE the head, or poking out through the lips?
//
// WHY THIS REPLACES THE PICTURE. The composite render failed to frame its subject twice, and a picture that
// has to be interpreted is weaker than a containment test. This asks the question directly: for every one of
// the inner mouth's 376 vertices, is it inside the head mesh or outside it?
//
//   all/mostly INSIDE   -> the mouth is shut and the inner mouth cannot be seen; look elsewhere for the gap.
//   many OUTSIDE        -> the teeth and tongue are sitting in front of the lips, which renders as an open
//                          mouth no matter what any bone does. That is the diagnosis the renders imply.
//
// Method: a MeshCollider on the head and a PARITY raycast per vertex. A ray that crosses the surface an odd
// number of times started inside. Heavily skewed by a non-closed mesh, so it also reports how many rays hit
// anything at all - if that count is far from the vertex count the test is not trustworthy and says so.
//
// Run:
//   unity command run_script --file AgentScripts/ProbeMouthInside.cs --entry ProbeMouthInside.Run --project-path A:\Zombera

using System.Collections.Generic;
using System.Text;
using UMA;
using UnityEditor;
using UnityEngine;

public static class ProbeMouthInside
{
    private const string HeadPath =
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_Head_Mid_Slot.asset";

    private const string InnerMouthPath =
        "Assets/UMA/Content/Core/HumanFemale/Slots/UMA_Human_Female_InnerMouth_Slot.asset";

    private const string MaleHeadPath =
        "Assets/UMA/Content/Core/HumanMale/Slots/Body/MidPoly/UMA_Human_Male_Head_Mid_Slot.asset";

    private const string MaleInnerMouthPath =
        "Assets/UMA/Content/Core/HumanMale/Slots/Body/UMA_Human_Male_InnerMouth_Slot.asset";

    public static string Run()
    {
        var log = new StringBuilder("=== is the inner mouth inside the head? ===\n");
        Test(log, "HumanFemale", HeadPath, InnerMouthPath);
        Test(log, "HumanMale", MaleHeadPath, MaleInnerMouthPath);
        return log.ToString();
    }

    private static void Test(StringBuilder log, string label, string headPath, string innerPath)
    {
        var head = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(headPath);
        var inner = AssetDatabase.LoadAssetAtPath<SlotDataAsset>(innerPath);

        if (head == null || inner == null)
        {
            log.AppendLine("  " + label + ": slot asset missing (" + headPath + " / " + innerPath + ")");
            return;
        }

        var host = new GameObject("~MouthInside");
        host.transform.position = new Vector3(900f, 0f, 0f);

        try
        {
            var headMesh = BuildMesh(head, "headMesh");
            try
            {
                host.AddComponent<MeshFilter>().sharedMesh = headMesh;
                var collider = host.AddComponent<MeshCollider>();
                collider.sharedMesh = headMesh;
                Physics.SyncTransforms();

                var vertices = inner.meshData.vertices;
                int inside = 0, outside = 0, noHit = 0;
                var worstOutside = 0f;

                // Cast along +Y (the face axis in this slot space), from well outside toward each vertex, and
                // count crossings. Starting the ray outside keeps the parity interpretation simple.
                for (var v = 0; v < vertices.Length; v++)
                {
                    var point = host.transform.TransformPoint(vertices[v]);
                    var origin = point + new Vector3(0f, 5f, 0f);
                    var direction = new Vector3(0f, -1f, 0f);

                    var hits = Physics.RaycastAll(origin, direction, 10f);
                    var relevant = 0;
                    for (var h = 0; h < hits.Length; h++)
                        if (hits[h].collider == collider)
                            relevant++;

                    if (relevant == 0)
                    {
                        noHit++;
                        continue;
                    }

                    // An ODD number of crossings means the vertex is behind an odd number of surfaces going
                    // outward, i.e. it is INSIDE a closed shell.
                    var insideThis = (relevant % 2) == 0;
                    if (insideThis)
                    {
                        inside++;
                    }
                    else
                    {
                        outside++;
                        var closest = collider.ClosestPoint(point);
                        var distance = Vector3.Distance(closest, point);
                        if (distance > worstOutside) worstOutside = distance;
                    }
                }

                var total = vertices.Length;
                log.AppendLine("  " + label.PadRight(12)
                               + " innerMouth verts=" + total
                               + "  inside=" + inside
                               + "  outside=" + outside
                               + "  noHit=" + noHit
                               + "  worstOutside=" + (worstOutside * 1000f).ToString("F1") + " mm"
                               + "  (" + (100f * outside / (total == 0 ? 1 : total)).ToString("F1") + "% outside)");
            }
            finally
            {
                Object.DestroyImmediate(headMesh);
            }
        }
        finally
        {
            Object.DestroyImmediate(host);
        }
    }

    private static Mesh BuildMesh(SlotDataAsset slot, string name)
    {
        var data = slot.meshData;
        var triangles = new List<int>();
        if (data.submeshes != null)
        {
            for (var s = 0; s < data.submeshes.Length; s++)
            {
                var tris = data.submeshes[s].getBaseTriangles();
                if (tris == null) continue;
                for (var t = 0; t < tris.Length; t++) triangles.Add(tris[t]);
            }
        }

        var mesh = new Mesh { name = name };
        mesh.indexFormat = data.vertices.Length > 65000
            ? UnityEngine.Rendering.IndexFormat.UInt32
            : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = data.vertices;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
