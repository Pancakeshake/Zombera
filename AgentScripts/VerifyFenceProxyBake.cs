using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

// Exercises the GENERATION-TIME fence proxy bake (CityPrefabResidentialLotBuilder.FenceProxies.cs)
// against a synthetic 3-piece container, so the real bake path is proven without regenerating the
// world's 127 fence containers:
//   - a FenceProxy child is created and starts inactive;
//   - its mesh is a real ASSET (a scene-only mesh would not survive the save);
//   - its material is a real ASSET and is the opaque _Proxy copy;
//   - the pieces are excluded from the merge (no proxy-of-proxy);
//   - the lifecycle leaves no asset behind that was not there before.
//
// Run: unity command run_script --file AgentScripts/VerifyFenceProxyBake.cs --entry VerifyFenceProxyBake.Run
public static class VerifyFenceProxyBake
{
    private const string MeshFolder = "Assets/01_Game/02_World/Streaming/FenceProxies";
    private const string MeshBundle = MeshFolder + "/FenceProxyMeshes.asset";

    public static string Run()
    {
        var sb = new StringBuilder();
        var folderPreexisted = AssetDatabase.IsValidFolder(MeshFolder);
        sb.Append("asset folder pre-existed: ").Append(folderPreexisted).Append('\n');

        var builderType = FindType("Zombera.World.City.CityPrefabResidentialLotBuilder");
        if (builderType == null) return sb.Append("builder type NOT FOUND\n").ToString();

        var begin = builderType.GetMethod("BeginFenceProxyBake", BindingFlags.NonPublic | BindingFlags.Static);
        var bake = builderType.GetMethod("BakeFenceProxy", BindingFlags.NonPublic | BindingFlags.Static);
        var end = builderType.GetMethod("EndFenceProxyBake", BindingFlags.NonPublic | BindingFlags.Static);
        if (begin == null || bake == null || end == null)
            return sb.Append("bake methods NOT FOUND\n").ToString();

        // --- synthetic area: Area_Test / Fences / three cubes --------------------------------
        var area = new GameObject("Area_Test_FenceProxy");
        var fences = new GameObject("Fences");
        fences.transform.SetParent(area.transform, false);

        var pieces = new List<GameObject>(3);
        for (var i = 0; i < 3; i++)
        {
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.name = "FencePiece_" + i;
            piece.transform.SetParent(fences.transform, false);
            // 4 m long, 1.5 m tall, 0.1 m thick, laid out end to end along +X.
            piece.transform.localScale = new Vector3(4f, 1.5f, 0.1f);
            piece.transform.localPosition = new Vector3(i * 4f, 0.75f, 0f);
            pieces.Add(piece);
        }

        var pieceBounds = pieces[0].GetComponent<Renderer>().bounds;
        for (var i = 1; i < pieces.Count; i++) pieceBounds.Encapsulate(pieces[i].GetComponent<Renderer>().bounds);

        string outcome;
        try
        {
            begin.Invoke(null, null);
            bake.Invoke(null, new object[] { area.transform });
            outcome = Describe(fences.transform, pieceBounds, new StringBuilder());
            end.Invoke(null, null);
        }
        finally
        {
            Object.DestroyImmediate(area);
            if (!folderPreexisted && AssetDatabase.IsValidFolder(MeshFolder))
            {
                AssetDatabase.DeleteAsset(MeshFolder);
                AssetDatabase.Refresh();
                sb.Append("cleanup: deleted ").Append(MeshFolder)
                  .Append(" (existed now: ").Append(AssetDatabase.IsValidFolder(MeshFolder))
                  .Append(")\n");
            }
        }

        return sb.Append(outcome).ToString();
    }

    private static string Describe(Transform fences, Bounds pieceBounds, StringBuilder sb)
    {
        var proxy = fences.Find("FenceProxy");
        if (proxy == null) return "FAIL: no FenceProxy child was created\n";

        sb.Append("proxy child      : ").Append(proxy.name)
          .Append(" activeSelf=").Append(proxy.gameObject.activeSelf).Append('\n');

        var filter = proxy.GetComponent<MeshFilter>();
        var mesh = filter != null ? filter.sharedMesh : null;
        if (mesh == null) return sb.Append("FAIL: proxy has no mesh\n").ToString();

        sb.Append("mesh             : ").Append(mesh.name)
          .Append(" verts=").Append(mesh.vertexCount)
          .Append(" tris=").Append(mesh.triangles.Length / 3)
          .Append(" isAsset=").Append(AssetDatabase.Contains(mesh)).Append('\n');
        sb.Append("bundle on disk   : ").Append(AssetDatabase.LoadAssetAtPath<Mesh>(MeshBundle) != null)
          .Append('\n');

        var renderer = proxy.GetComponent<MeshRenderer>();
        var material = renderer != null ? renderer.sharedMaterial : null;
        if (material == null) return sb.Append("FAIL: proxy has no material\n").ToString();

        sb.Append("material         : ").Append(material.name)
          .Append(" isAsset=").Append(AssetDatabase.Contains(material))
          .Append(" shader=").Append(material.shader != null ? material.shader.name : "NULL")
          .Append(" alphaClip=").Append(material.HasProperty("_AlphaClip")
              ? material.GetFloat("_AlphaClip").ToString("F0") : "n/a")
          .Append('\n');

        sb.Append("shadows off      : ").Append(renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off)
          .Append(" layer=").Append(proxy.gameObject.layer).Append('\n');

        sb.Append("bounds piece     : ").Append(pieceBounds.size.ToString("F2")).Append('\n');
        sb.Append("bounds proxy mesh: ").Append(mesh.bounds.size.ToString("F2")).Append('\n');

        // 3 boxes * 8 verts = 24. More means the proxy merged itself, or the pieces twice.
        var expected = 24;
        sb.Append("vertex check     : ").Append(mesh.vertexCount == expected
            ? "PASS (3 boxes x 8)"
            : "FAIL expected " + expected + " got " + mesh.vertexCount).Append('\n');

        var children = fences.childCount;
        sb.Append("container children: ").Append(children).Append(" (3 pieces + 1 proxy)\n");

        return sb.ToString();
    }

    private static System.Type FindType(string fullName)
    {
        var assemblies = System.AppDomain.CurrentDomain.GetAssemblies();
        for (var i = 0; i < assemblies.Length; i++)
        {
            var type = assemblies[i].GetType(fullName, false);
            if (type != null) return type;
        }
        return null;
    }
}
