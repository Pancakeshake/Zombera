using System.Text;
using UnityEngine;
using Zombera.World.Roads;

// What material is the sidewalk ACTUALLY built from right now, and what is the concrete
// default it should fall back to?
//
// ResolveSidewalkMaterial returns settings.sidewalkMaterial first, then settings.kerbMaterial,
// then RoadKitPrefabs.DefaultLotSidewalkConcreteMaterialPath. So "change it back to concrete"
// means either clearing a serialized override or repointing the default - and which one
// applies is a fact about the scene, not something to guess at. The materials are reported
// with their asset paths and GUIDs so the value can be matched against the .mat files.
internal static class CheckSidewalkMaterial
{
    private const string SettingsPath = "Assets/01_Game/02_World/CityPipeline/Roads";

    public static string Run()
    {
        var sb = new StringBuilder();
        var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>();
        sb.Append("BUILDER=").Append(builder != null ? builder.name : "<none>").Append('\n');

        if (builder != null)
        {
            var settingsField = builder.GetType().GetField(
                "roadNetworkSettings",
                System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic |
                System.Reflection.BindingFlags.Public);
            var settings = settingsField?.GetValue(builder) as RoadNetworkSettings;
            if (settings != null)
            {
                sb.Append("SETTINGS=").Append(settings.name).Append('\n');
                sb.Append("  sidewalkMaterial=").Append(Describe(settings.sidewalkMaterial)).Append('\n');
                sb.Append("  kerbMaterial=").Append(Describe(settings.kerbMaterial)).Append('\n');
            }
            else
            {
                sb.Append("SETTINGS=<field not found or null>\n");
            }
        }

        sb.Append("DEFAULT_LOT_SIDEWALK_PATH=")
          .Append(RoadKitPrefabs.DefaultLotSidewalkConcreteMaterialPath).Append('\n');
        var def = Resources.Load<Material>(RoadKitPrefabs.DefaultLotSidewalkConcreteMaterialPath);
        sb.Append("DEFAULT_RESOLVED=").Append(Describe(def)).Append('\n');

        // Every RoadNetworkSettings asset in the project, so the override can be found even
        // if it lives on an asset the open scene does not reference.
        var guids = UnityEditor.AssetDatabase.FindAssets("t:RoadNetworkSettings");
        sb.Append("ROADNETWORKSETTINGS_ASSETS=").Append(guids.Length).Append('\n');
        foreach (var g in guids)
        {
            var p = UnityEditor.AssetDatabase.GUIDToAssetPath(g);
            var s = UnityEditor.AssetDatabase.LoadAssetAtPath<RoadNetworkSettings>(p);
            if (s == null) continue;
            sb.Append("  ").Append(p).Append('\n');
            sb.Append("     sidewalk=").Append(Describe(s.sidewalkMaterial)).Append('\n');
            sb.Append("     kerb=").Append(Describe(s.kerbMaterial)).Append('\n');
        }
        return sb.ToString();
    }

    private static string Describe(Material m)
    {
        if (m == null) return "<null>";
        var path = UnityEditor.AssetDatabase.GetAssetPath(m);
        var guid = string.IsNullOrEmpty(path) ? "" : UnityEditor.AssetDatabase.AssetPathToGUID(path);
        return m.name + "  path=" + (string.IsNullOrEmpty(path) ? "<builtin>" : path) + "  guid=" + guid;
    }
}
