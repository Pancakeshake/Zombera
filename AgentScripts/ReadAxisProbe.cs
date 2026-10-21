using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Copies the Blender marker FBX into the project, imports it, and reports where the markers actually
/// landed. This is the measurement that pins down the Blender -> Unity axis conversion; the Blender side
/// is created by AgentScripts/axis_probe_export.py and its own round trip is identity, so anything
/// different here is Unity's doing.
/// </summary>
public static class ReadAxisProbe
{
    private const string SourceFbx = @"A:\Zombera\hoodie-roundtrip\axis-probe.fbx";
    private const string Folder = "Assets/00_Inbox/Models/_AxisProbe";
    private const string AssetPath = Folder + "/AxisProbe.fbx";

    public static string Run()
    {
        if (!File.Exists(SourceFbx))
        {
            return "missing source fbx: " + SourceFbx;
        }

        Directory.CreateDirectory(ToAbsolute(Folder));
        File.Copy(SourceFbx, ToAbsolute(AssetPath), true);
        AssetDatabase.ImportAsset(AssetPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);

        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(AssetPath);
        if (asset == null)
        {
            return "import produced no GameObject: " + AssetPath;
        }

        var sb = new StringBuilder();
        var importer = (ModelImporter)AssetImporter.GetAtPath(AssetPath);
        sb.AppendLine("importer: globalScale=" + importer.globalScale.ToString("R", CultureInfo.InvariantCulture)
                      + " useFileScale=" + importer.useFileScale
                      + " useFileUnits=" + importer.useFileUnits
                      + " bakeAxisConversion=" + importer.bakeAxisConversion
                      + " axisConversionSetting=" + importer.importNormals);

        sb.AppendLine("exported blender markers: (0,0,0) (1,2,3) (11,2,3) (1,22,3) (1,2,33)");
        sb.AppendLine("imported transforms (localPosition = what Unity really got):");
        foreach (var t in asset.GetComponentsInChildren<Transform>(true))
        {
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  {0,-6} localPos=({1:R}, {2:R}, {3:R})  lossyScale=({4:R}, {5:R}, {6:R})  euler={7}",
                t.name, t.localPosition.x, t.localPosition.y, t.localPosition.z,
                t.lossyScale.x, t.lossyScale.y, t.lossyScale.z,
                t.localRotation.eulerAngles.ToString("F2")));
        }

        var meshFilter = asset.GetComponentInChildren<MeshFilter>(true);
        var mesh = meshFilter != null ? meshFilter.sharedMesh : null;
        if (mesh != null)
        {
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var v in mesh.vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }

            sb.AppendLine("mesh '" + mesh.name + "' verts=" + mesh.vertexCount
                          + " (each cube is 0.02 wide in blender)");
            sb.AppendLine("  vertex min=" + min.ToString("R") + "  max=" + max.ToString("R"));
        }

        return sb.ToString();
    }

    private static string ToAbsolute(string assetRelative)
    {
        var projectRoot = Directory.GetParent(Application.dataPath).FullName;
        return Path.Combine(projectRoot, assetRelative.Replace('/', Path.DirectorySeparatorChar));
    }
}
