// Gives each fridge and oven a BACK socket on its back plane, plus LEFT and RIGHT sockets so it can sit at
// either end of a run.
//
// WHY THE BACK MATTERS. A cabinet's SnapSocket_Back sits on its back face (local max Z) and is what seats it flat
// against a wall. A fridge or oven placed by a side socket alone would be positioned along the run but have
// nothing tying its back to the same plane, so it could stand proud of or buried in the wall. Giving it the same
// Back socket means it seats on the same plane as every cabinet beside it.
//
// BOTH SIDES GET A SOCKET, so the appliance can go at EITHER end of a run. That is the answer to "choosing a side
// that wouldn't hit a wall cabinet": a tall appliance must sit where no wall cupboard is above it, and which end
// that is depends on the kitchen, so hard-coding one side would make the other end unusable.
//
// Socket positions copy the cabinet convention exactly - Back at (centre X, floor, max Z) facing +Z, Left/Right
// inset 5 mm at max Z - so an appliance chains with the existing run code and needs no special case.
//
// Read-only measurement is printed alongside so the placements are checkable.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class AddApplianceSockets
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/appliance-sockets.txt";

    private const float Inset = 0.005f;
    private const float CapsuleRadius = 0.01f;
    private const float CapsuleHeight = 0.04f;

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var done = 0;

        report.AppendLine("══ FRIDGES AND OVENS — Back, Left and Right sockets ══");
        report.AppendLine("  piece              width    depth    height    minY      backZ");
        report.AppendLine();

        for (var i = 1; i <= 7; i++)
        {
            if (Do($"{K}Refrigerator{i:00} Variant.prefab", $"Refrigerator{i:00}", "fridge", report)) done++;
        }

        report.AppendLine();
        for (var i = 1; i <= 7; i++)
        {
            if (Do($"{K}KitchenOven{i:00} Variant.prefab", $"KitchenOven{i:00}", "oven", report)) done++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[AddApplianceSockets] {done} appliances socketed (Back + Left + Right).\n" +
                         "Back faces +Z on the appliance's back plane, matching the cabinets, so it seats flat\n" +
                         "against the same wall. Left and Right mean either end of a run can take it.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool Do(string path, string label, string kind, StringBuilder report)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null)
        {
            report.AppendLine($"  {label,-16} !! could not load");
            return false;
        }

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

            if (!found)
            {
                report.AppendLine($"  {label,-16} !! no geometry");
                return false;
            }

            var centreX = (min.x + max.x) * 0.5f;

            // EACH SOCKET NEEDS ITS OWN FORWARD. A run socket faces along its own axis - Left -X, Right +X - and
            // only Back faces +Z. Sharing one flag gave Right a +Z forward, so TryMateTo rotated the appliance 90
            // degrees (rotY 270 against the cabinets 180) and nothing else could correct it.
            Write(contents.transform, "SnapSocket_Back", new Vector3(centreX, min.y, max.z), Vector3.forward);
            Write(contents.transform, "SnapSocket_Left", new Vector3(min.x + Inset, min.y, max.z), Vector3.left);
            Write(contents.transform, "SnapSocket_Right", new Vector3(max.x - Inset, min.y, max.z), Vector3.right);

            report.AppendLine($"  {label,-16} {max.x - min.x,7:F4}  {max.z - min.z,7:F4}  {max.y - min.y,7:F4}  " +
                              $"{min.y,8:F4}  {max.z,8:F4}");
            report.AppendLine($"  {"",-16} Back at ({centreX:F4}, {min.y:F4}, {max.z:F4})   side sockets at " +
                              $"X {min.x + Inset:F4} / {max.x - Inset:F4}");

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
        var existing = root.Find(name);
        var socket = existing != null ? existing : new GameObject(name).transform;
        if (existing == null) socket.SetParent(root, false);

        socket.localPosition = position;
        socket.localRotation = Quaternion.LookRotation(forward, Vector3.up);
        socket.localScale = Vector3.one;

        var capsule = socket.GetComponent<CapsuleCollider>();
        if (capsule == null) capsule = socket.gameObject.AddComponent<CapsuleCollider>();
        capsule.radius = CapsuleRadius;
        capsule.height = CapsuleHeight;
        capsule.direction = 1;
        capsule.isTrigger = true;
        capsule.center = Vector3.zero;
    }
}
