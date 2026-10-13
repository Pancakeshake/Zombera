// Adds an exhaust socket to every hood and every wall cabinet, so a hood hangs flush under a cupboard and lands
// on the same vertical axis as the hob below.
//
// DIRECTION IS THE OPPOSITE OF EVERYTHING SO FAR. Sinks drop down and hobs sit down; a hood fixes UP, its top
// plane meeting the cabinet's underside. Hence its own socket name rather than reusing SnapSocket_Hob, which a
// placer would otherwise try to seat downward.
//
// THE TWO SIDES MEET AT A SHARED PLANE:
//     hood top plane       local y =  0.0000   (maxY on all seven)
//     cabinet underside    local y = -0.6296   (minY on the wall cabinets)
// so the hood's socket faces up, the cabinet's faces down, and they coincide.
//
// ALIGNMENT TO THE HOB IS TAKEN FROM THE HOB, NOT DERIVED. The cabinet side copies the local X/Z of the matching
// family's base-cabinet SnapSocket_Hob. Wall and base cabinets already share identical X and Z extents, so the
// value transfers exactly and the hood lands over the hob rather than near it. Deriving it from the wall
// cabinet's own body centre would be ~15 mm out in Z, because a base cabinet's WORKTOP centre is not its body
// centre.
//
// THE HOOD SOCKET SITS AT THE CANOPY CENTRE, NOT THE ORIGIN. Six of the seven hoods have their origin on their
// BACK edge (Z spans [-depth, 0]), so a socket at the local origin would push the hood out through the front of
// the cupboard. KitchenExhaust07 is the exception at Z = [-0.2678, +0.2678]; its canopy centre is 0.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class AddExhaustSockets
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/exhaust-sockets.txt";
    private const string SocketName = "SnapSocket_Exhaust";
    private const string HobSocket = "SnapSocket_Hob";

    private const float CapsuleRadius = 0.01f;
    private const float CapsuleHeight = 0.04f;

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    public static string Run()
    {
        var report = new StringBuilder(12288);
        var hoods = 0;
        var cabinets = 0;

        report.AppendLine("══ HOODS — socket at the canopy centre of the TOP plane, facing up ══");
        for (var i = 1; i <= 7; i++)
        {
            var path = $"{K}KitchenExhaust{i:00} Variant.prefab";
            if (DoHood(path, $"KitchenExhaust{i:00}", report)) hoods++;
        }

        report.AppendLine();
        report.AppendLine("══ WALL CABINETS — socket at the underside, X/Z copied from the hob socket ══");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { K.TrimEnd('/') }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (!name.StartsWith("CabinetWall_", System.StringComparison.Ordinal)) continue;
            if (name.Contains("Corner")) continue;

            if (DoWallCabinet(path, name, report)) cabinets++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[AddExhaustSockets] {hoods} hoods and {cabinets} wall cabinets given a " +
                         $"{SocketName} socket.\nHood faces up, cabinet faces down, meeting at the cupboard " +
                         "underside.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static bool DoHood(string path, string label, StringBuilder report)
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
            var centreZ = (min.z + max.z) * 0.5f;

            Write(contents.transform, new Vector3(centreX, max.y, centreZ), true, report, label,
                $"canopy centre ({centreX:F4}, {centreZ:F4})  top y={max.y:F4}  " +
                $"Z origin offset {centreZ:F4}");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static bool DoWallCabinet(string path, string label, StringBuilder report)
    {
        // The matching family's base cabinet carries the hob socket whose X/Z this must copy.
        var family = label.Substring("CabinetWall_".Length, 1);
        var basePath = $"{K}CabinetBase_{family}01 Variant.prefab";
        var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
        if (basePrefab == null)
        {
            report.AppendLine($"  {label,-28} !! no reference {basePath}");
            return false;
        }

        var hob = basePrefab.transform.Find(HobSocket);
        if (hob == null)
        {
            report.AppendLine($"  {label,-28} !! CabinetBase_{family}01 has no {HobSocket}");
            return false;
        }

        var reference = hob.localPosition;

        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null) return false;

        try
        {
            var toRoot = contents.transform.worldToLocalMatrix;
            var minY = float.MaxValue;

            foreach (var filter in contents.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;

                var matrix = toRoot * filter.transform.localToWorldMatrix;
                foreach (var v in mesh.vertices)
                    minY = Mathf.Min(minY, matrix.MultiplyPoint3x4(v).y);
            }

            if (minY > float.MaxValue) return false;

            Write(contents.transform, new Vector3(reference.x, minY, reference.z), false, report, label,
                $"underside y={minY:F4}  X/Z from CabinetBase_{family}01 ({reference.x:F4}, {reference.z:F4})");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    private static void Write(Transform root, Vector3 position, bool up, StringBuilder report, string label,
        string detail)
    {
        var existing = root.Find(SocketName);
        var socket = existing != null ? existing : new GameObject(SocketName).transform;
        if (existing == null) socket.SetParent(root, false);

        socket.localPosition = position;
        socket.localRotation = up
            ? Quaternion.LookRotation(Vector3.up, Vector3.forward)
            : Quaternion.LookRotation(Vector3.down, Vector3.forward);
        socket.localScale = Vector3.one;

        var capsule = socket.GetComponent<CapsuleCollider>();
        if (capsule == null) capsule = socket.gameObject.AddComponent<CapsuleCollider>();
        capsule.radius = CapsuleRadius;
        capsule.height = CapsuleHeight;
        capsule.direction = 1;
        capsule.isTrigger = true;
        capsule.center = Vector3.zero;

        report.AppendLine($"  {label,-28} {position:F4}  fwd={socket.forward:F2}");
        report.AppendLine($"  {"",-28} {detail}");
    }
}
