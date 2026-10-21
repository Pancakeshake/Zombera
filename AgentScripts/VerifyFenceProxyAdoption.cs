using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

// The INTEGRATION check for generation-time fence proxies, on a synthetic container so the real
// world is untouched:
//   1. the bake creates the proxy (see VerifyFenceProxyBake.cs for its own assertions);
//   2. FenceProxyGroup.Create must count only the 3 REAL pieces - a baked proxy must not be
//      merged into a proxy of itself;
//   3. FenceProxyManager.TryAdoptBakedProxy must ADOPT that object rather than merging a second
//      one, and must leave it inactive.
//
// Run: unity command run_script --file AgentScripts/VerifyFenceProxyAdoption.cs --entry VerifyFenceProxyAdoption.Run
public static class VerifyFenceProxyAdoption
{
    private const string MeshFolder = "Assets/01_Game/02_World/Streaming/FenceProxies";

    public static string Run()
    {
        var sb = new StringBuilder();
        var folderPreexisted = AssetDatabase.IsValidFolder(MeshFolder);

        var builderType = FindType("Zombera.World.City.CityPrefabResidentialLotBuilder");
        var groupType = FindType("Zombera.World.FenceProxyGroup");
        var managerType = FindType("Zombera.World.FenceProxyManager");
        if (builderType == null || groupType == null || managerType == null)
            return "types not found (builder=" + (builderType != null) + " group=" + (groupType != null) +
                   " manager=" + (managerType != null) + ")\n";

        var begin = builderType.GetMethod("BeginFenceProxyBake", BindingFlags.NonPublic | BindingFlags.Static);
        var bake = builderType.GetMethod("BakeFenceProxy", BindingFlags.NonPublic | BindingFlags.Static);

        var area = new GameObject("Area_Adoption_Test");
        var fences = new GameObject("Fences");
        fences.transform.SetParent(area.transform, false);

        for (var i = 0; i < 3; i++)
        {
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.name = "FencePiece_" + i;
            piece.transform.SetParent(fences.transform, false);
            piece.transform.localScale = new Vector3(4f, 1.5f, 0.1f);
            piece.transform.localPosition = new Vector3(i * 4f, 0.75f, 0f);
        }

        var host = new GameObject("__FenceProxyAdoptionHost");
        var manager = host.AddComponent(managerType);

        try
        {
            begin.Invoke(null, null);
            bake.Invoke(null, new object[] { area.transform });

            // ---- 2. the group must see pieces only ------------------------------------------
            var create = groupType.GetMethod("Create", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            var renderers = new List<Renderer>();
            var colliders = new List<Collider>();
            var scripts = new List<MonoBehaviour>();
            var group = create.Invoke(null, new object[] { fences.transform, renderers, colliders, scripts });
            if (group == null) return sb.Append("FAIL: FenceProxyGroup.Create returned null\n").ToString();

            var pieces = (Renderer[])groupType.GetField("PieceRenderers").GetValue(group);
            var pieceColliders = (Collider[])groupType.GetField("PieceColliders").GetValue(group);
            sb.Append("group pieces     : ").Append(pieces.Length)
              .Append(pieces.Length == 3 ? "  PASS (proxy excluded)" : "  FAIL expected 3").Append('\n');
            sb.Append("group colliders  : ").Append(pieceColliders.Length)
              .Append(pieceColliders.Length == 3 ? "  PASS (proxy excluded)" : "  FAIL expected 3").Append('\n');

            // ---- 3. the manager must adopt --------------------------------------------------
            var adopt = managerType.GetMethod("TryAdoptBakedProxy", BindingFlags.NonPublic | BindingFlags.Instance);
            var adopted = (bool)adopt.Invoke(manager, new object[] { group });
            var proxy = (GameObject)groupType.GetField("Proxy").GetValue(group);
            var isBaked = (bool)groupType.GetField("ProxyIsBaked").GetValue(group);

            sb.Append("adopted          : ").Append(adopted).Append(adopted ? "  PASS" : "  FAIL").Append('\n');
            sb.Append("proxy object     : ").Append(proxy != null ? proxy.name : "NULL").Append('\n');
            sb.Append("proxy inactive   : ").Append(proxy != null && !proxy.activeSelf).Append('\n');
            sb.Append("ProxyIsBaked     : ").Append(isBaked).Append(isBaked ? "  PASS" : "  FAIL").Append('\n');
            sb.Append("children in use  : ").Append(fences.transform.childCount)
              .Append(" (3 pieces + 1 proxy; 5 would mean a second proxy was merged)\n");

            // A second adopt must be idempotent, not stack another proxy.
            var adoptedAgain = (bool)adopt.Invoke(manager, new object[] { group });
            sb.Append("re-adopt         : ").Append(adoptedAgain).Append(" children=")
              .Append(fences.transform.childCount).Append('\n');
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(area);
            var end = builderType.GetMethod("EndFenceProxyBake", BindingFlags.NonPublic | BindingFlags.Static);
            end?.Invoke(null, null);

            if (!folderPreexisted && AssetDatabase.IsValidFolder(MeshFolder))
            {
                AssetDatabase.DeleteAsset(MeshFolder);
                AssetDatabase.Refresh();
                sb.Append("cleanup: deleted ").Append(MeshFolder).Append('\n');
            }
        }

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
