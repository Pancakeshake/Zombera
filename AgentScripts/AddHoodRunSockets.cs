// Gives each hood LEFT and RIGHT run sockets at its canopy bottom, so it joins the wall run as a member rather
// than hanging off one cupboard.
//
// WHY THIS FIXES WHAT THE CENTRE SOCKET COULD NOT. A hood is 0.5357-0.7929 wide and a wall cabinet is 0.4207, so
// every hood spans at least two cupboards. Anchoring it by a single point therefore always left it wrong
// somewhere - 393 mm out on the edge socket, 82 mm out on the mean-compensated one. TWO sockets remove the
// question: the hood's left edge meets the cabinet on its left, its right edge carries the run on, and the hood's
// width is simply the span it occupies. Nothing has to be centred because nothing is being centred on.
//
// THE SOCKETS REUSE SnapSocket_Left / SnapSocket_Right, the same names the cabinets use, so the existing chain
// code mates a hood with no special case: a cabinet's Right meets the hood's Left, and the next cabinet's Left
// meets the hood's Right.
//
// PLACEMENT MATCHES THE CABINETS' CONVENTION: 5 mm inset from each side (half the 10 mm run overlap, as every
// other run socket uses), at the canopy bottom - the plane that meets a cupboard's underside - and at the hood's
// BACK edge in Z, which is where the cabinets carry theirs.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class AddHoodRunSockets
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/hood-run-sockets.txt";

    /// <summary>Half the run overlap, matching every other run socket in the set.</summary>
    private const float Inset = 0.005f;

    public static string Run()
    {
        var report = new StringBuilder(4096);
        var done = 0;

        report.AppendLine("══ HOODS — Left/Right run sockets at the canopy bottom ══");

        for (var i = 1; i <= 7; i++)
        {
            var path = $"{K}KitchenExhaust{i:00} Variant.prefab";
            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) continue;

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

                if (!found) continue;

                var left = new Vector3(min.x + Inset, min.y, max.z);
                var right = new Vector3(max.x - Inset, min.y, max.z);

                Write(contents.transform, "SnapSocket_Left", left,
                    Quaternion.LookRotation(Vector3.left, Vector3.up));
                Write(contents.transform, "SnapSocket_Right", right,
                    Quaternion.LookRotation(Vector3.right, Vector3.up));

                report.AppendLine($"  KitchenExhaust{i:00}  width {(max.x - min.x):F4}   " +
                                  $"Left {left:F4}  Right {right:F4}   " +
                                  $"(canopy bottom y={min.y:F4}, back z={max.z:F4})");

                PrefabUtility.SaveAsPrefabAsset(contents, path, out _);
                done++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[AddHoodRunSockets] {done} hoods given Left/Right run sockets.\n" +
                         "A hood now joins the wall run: cabinet.Right -> hood.Left, hood.Right -> next.Left.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }

    private static void Write(Transform root, string name, Vector3 position, Quaternion rotation)
    {
        var existing = root.Find(name);
        var socket = existing != null ? existing : new GameObject(name).transform;
        if (existing == null) socket.SetParent(root, false);

        socket.localPosition = position;
        socket.localRotation = rotation;
        socket.localScale = Vector3.one;
    }
}
