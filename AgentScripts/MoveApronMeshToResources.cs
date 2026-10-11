using System.Text;
using UnityEditor;
using UnityEngine;

// Move the apron mesh into Resources so both the editor pipeline and a built player can
// load it by path, then verify the whole wiring end to end.
internal static class MoveApronMeshToResources
{
    private const string From = "Assets/02_Shared/Meshes/Roads/RoadKit/Driveway/Driveway_Apron_Mesh.asset";
    private const string To = "Assets/Resources/Driveway_Apron_Mesh.asset";

    public static string Run()
    {
        var sb = new StringBuilder();
        if (!System.IO.Directory.Exists("Assets/Resources"))
            AssetDatabase.CreateFolder("Assets", "Resources");

        var err = AssetDatabase.MoveAsset(From, To);
        if (!string.IsNullOrEmpty(err))
        {
            sb.Append("MOVE_ERROR=").Append(err).Append('\n');
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var mesh = Resources.Load<Mesh>("Driveway_Apron_Mesh");
        sb.Append("RESOURCES_MESH=").Append(mesh != null ? mesh.name : "<NULL>").Append('\n');
        if (mesh != null)
        {
            var b = mesh.bounds;
            sb.Append("  size x=").Append(b.size.x.ToString("F4"))
              .Append(" y=").Append(b.size.y.ToString("F4"))
              .Append(" z=").Append(b.size.z.ToString("F4")).Append('\n');
            sb.Append("  tris=").Append(mesh.triangles.Length / 3).Append('\n');
            sb.Append("  path=").Append(AssetDatabase.GetAssetPath(mesh)).Append('\n');
        }

        // The material the aprons will use, resolved exactly as the generator resolves it.
        // ResolveSidewalkMaterial dereferences its settings argument, so it is only called
        // with a real asset - the generator always has one.
        var settings = Resources.Load<Zombera.World.Roads.RoadNetworkSettings>("RoadNetworkSettings");
        sb.Append("SETTINGS=").Append(settings != null ? settings.name : "<NULL>").Append('\n');
        if (settings != null)
        {
            var mat = Zombera.World.Roads.ProceduralCityBlockSidewalkBuilder
                .ResolveSidewalkMaterial(settings);
            sb.Append("SIDEWALK_MATERIAL=").Append(mat != null ? mat.name : "<NULL>").Append('\n');
        }

        sb.Append("DONE\n");
        return sb.ToString();
    }
}
