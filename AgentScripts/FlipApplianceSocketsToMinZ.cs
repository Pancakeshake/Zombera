// Moves the appliance sockets from the appliances' +Z face to their -Z face.
//
// WHY. The appliances are rotated -180 in Y so they face into the room, which is what the geometry needs - but
// their sockets were authored on +Z. Rotating about a socket ON the back plane swings the body to the far side of
// that plane, so the appliances ended up buried in the wall with only slivers showing.
//
// Moving the sockets to -Z puts the reference on the face that ends up against the wall once the -180 is applied.
// The X convention is unchanged: Back at the centre, Left inset 5 mm from min X facing -X, Right inset 5 mm from
// max X facing +X.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class FlipApplianceSocketsToMinZ
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/appliance-sockets-flip.txt";

    private const float Inset = 0.005f;

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var moved = 0;

        report.AppendLine("══ APPLIANCES — sockets moved from +Z to -Z ══");

        for (var i = 1; i <= 7; i++)
        {
            if (Do($"{K}Refrigerator{i:00} Variant.prefab", $"Refrigerator{i:00}", report)) moved++;
        }

        for (var i = 1; i <= 7; i++)
        {
            if (Do($"{K}KitchenOven{i:00} Variant.prefab", $"KitchenOven{i:00}", report)) moved++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[FlipApplianceSocketsToMinZ] {moved} appliances moved to their -Z face.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool Do(string path, string label, StringBuilder report)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null) return false;

        try
        {
            var toRoot = contents.transform.worldToLocalMatrix;
            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var found = false;

            foreach (var filter in contents.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                foreach (var v in mesh.vertices)
                {
                    var p = matrix.MultiplyPoint3x4(v);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                    found = true;
                }
            }

            if (!found) return false;

            var centreX = (min.x + max.x) * 0.5f;

            Write(contents.transform, "SnapSocket_Back", new Vector3(centreX, min.y, min.z), Vector3.back);
            Write(contents.transform, "SnapSocket_Left", new Vector3(min.x + Inset, min.y, min.z), Vector3.left);
            Write(contents.transform, "SnapSocket_Right", new Vector3(max.x - Inset, min.y, min.z), Vector3.right);

            report.AppendLine($"  {label,-16} back Z {max.z:F4} -> {min.z:F4}   " +
                              $"Back at ({centreX:F4}, {min.y:F4}, {min.z:F4})");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void Write(Transform root, string name, Vector3 position, Vector3 forward)
    {
        var socket = root.Find(name);
        if (socket == null)
        {
            socket = new GameObject(name).transform;
            socket.SetParent(root, false);
        }

        socket.localPosition = position;
        socket.localRotation = Quaternion.LookRotation(forward, Vector3.up);
        socket.localScale = Vector3.one;
    }
}
