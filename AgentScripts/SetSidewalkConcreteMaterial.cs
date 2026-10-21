using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Points RoadNetworkSettings.sidewalkMaterial at the general-materials concrete.
///
///     WHY A SCRIPT AND NOT A YAML EDIT: assigning through the typed API means Unity writes the
///     {fileID, guid} pair itself. Hand-writing one is exactly how the parked-car prefab list acquired a
///     dangling GUID once already, and a dangling material reference renders as magenta rather than failing
///     loudly. Both on-disk copies are written, for the same reason as everywhere else in this project -
///     the authored source under 02_Shared and the Resources copy are separate assets and which one a given
///     code path reads depends on execution order.
/// </summary>
public static class SetSidewalkConcreteMaterial
{
    private const string ConcretePath = "Assets/02_Shared/Materials/Generic/Concrete/Fresh_Concrete.mat";

    private static readonly string[] SettingsPaths =
    {
        "Assets/02_Shared/ScriptableObjects/World/City/CItygen/RoadNetworkSettings.asset",
        "Assets/Resources/RoadNetworkSettings.asset"
    };

    public static string Run()
    {
        var concrete = AssetDatabase.LoadAssetAtPath<Material>(ConcretePath);
        if (concrete == null) { return "MISSING " + ConcretePath; }

        var sb = new StringBuilder();
        sb.Append("material=").Append(concrete.name)
          .Append(" shader=").Append(concrete.shader != null ? concrete.shader.name : "<none>")
          .Append(" hasBaseMap=").Append(concrete.HasProperty("_BaseMap") && concrete.GetTexture("_BaseMap") != null)
          .Append('\n');

        foreach (var path in SettingsPaths)
        {
            var settings = AssetDatabase.LoadAssetAtPath<Zombera.World.Roads.RoadNetworkSettings>(path);
            if (settings == null) { sb.Append("skip (absent): ").Append(path).Append('\n'); continue; }

            var before = settings.sidewalkMaterial;
            settings.sidewalkMaterial = concrete;
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();

            var reread = AssetDatabase.LoadAssetAtPath<Zombera.World.Roads.RoadNetworkSettings>(path);
            sb.Append(System.IO.Path.GetFileName(System.IO.Directory.GetParent(path).Name)).Append('/')
              .Append(System.IO.Path.GetFileName(path))
              .Append(" : ").Append(before != null ? before.name : "<null>")
              .Append(" -> ").Append(reread != null && reread.sidewalkMaterial != null
                  ? reread.sidewalkMaterial.name : "<NULL - FAILED>")
              .Append('\n');
        }

        return sb.ToString();
    }
}
