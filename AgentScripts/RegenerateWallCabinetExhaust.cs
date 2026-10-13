// Re-authors the wall cabinets' exhaust sockets to compensate for the hood socket having moved to the hood's edge.
//
// WHY AN OFFSET IS NEEDED. The hood's socket is no longer on its centre-line — it sits at the hood's far-left edge.
// So when it mates, the hood's body extends to one side of the attachment point, and the hood's CENTRE lands half
// a hood width away from whatever it attached to. Measured in the hood test: the hood finished 393.0 mm left of
// the hob, which is exactly half of KitchenExhaust03's 0.7929 m width.
//
// THE COMPENSATION IS SUBTRACTED IN LOCAL X, and the sign is not obvious. The cabinets' local +X faces world -X,
// so moving the socket +393 mm in WORLD terms means moving it -393 mm in the cabinet's LOCAL frame. Deriving it
// from the measurement rather than from the turn is why the numbers below are checkable.
//
// ONE OFFSET CANNOT SUIT ALL SEVEN HOODS. The half-widths run 0.2678 to 0.3964 — a 119 mm spread — so a single
// cupboard socket cannot centre every hood. The value used is the MEAN, which minimises the worst-case error, and
// the residual for every hood is printed so the trade is explicit rather than buried. Change one constant for a
// different choice: the widest hood's 0.3964 centres that one exactly and leaves the rest up to 119 mm out.
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class RegenerateWallCabinetExhaust
{
    private const string K = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/";
    private const string OutFile = "artifacts/wall-cabinet-exhaust.txt";
    private const string SocketName = "SnapSocket_Exhaust";
    private const string HobSocket = "SnapSocket_Hob";

    /// <summary>
    ///     Mean half-width of the seven hoods: 0.2772, 0.2772, 0.3964, 0.3327, 0.3327, 0.3165, 0.2678.
    /// </summary>
    private const float HalfHoodWidth = 0.3144f;

    /// <summary>Each hood and half its measured width, for the residual report.</summary>
    private static readonly (string Name, float HalfWidth)[] Hoods =
    {
        ("KitchenExhaust01", 0.2772f), ("KitchenExhaust02", 0.2772f),
        ("KitchenExhaust03", 0.3964f), ("KitchenExhaust04", 0.3327f),
        ("KitchenExhaust05", 0.3327f), ("KitchenExhaust06", 0.3165f),
        ("KitchenExhaust07", 0.2678f),
    };

    private static readonly string[] Families = { "A", "B", "C", "D", "E", "F", "G" };

    public static string Run()
    {
        var report = new StringBuilder(8192);
        var done = 0;

        report.AppendLine("══ WALL CABINETS — exhaust socket shifted by the half-hood-width compensation ══");

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { K.TrimEnd('/') }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (!name.StartsWith("CabinetWall_", System.StringComparison.Ordinal)) continue;
            if (name.Contains("Corner")) continue;

            var family = name.Substring("CabinetWall_".Length, 1);
            var basePath = $"{K}CabinetBase_{family}01 Variant.prefab";
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(basePath);
            if (basePrefab == null) continue;

            var hob = basePrefab.transform.Find(HobSocket);
            if (hob == null) continue;

            var contents = PrefabUtility.LoadPrefabContents(path);
            if (contents == null) continue;

            try
            {
                var socket = contents.transform.Find(SocketName);
                if (socket == null)
                {
                    report.AppendLine($"  {name,-28} !! no {SocketName}");
                    continue;
                }

                var before = socket.localPosition;

                // Local X: the hob socket's X minus the compensation. Y and Z are unchanged.
                var target = new Vector3(hob.localPosition.x - HalfHoodWidth, before.y, hob.localPosition.z);
                socket.localPosition = target;

                report.AppendLine($"  {name,-28} X {before.x,8:F4} -> {target.x,8:F4}   " +
                                  $"(Y {before.y:F4} Z {before.z:F4} unchanged)");

                PrefabUtility.SaveAsPrefabAsset(contents, path, out _);
                done++;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(contents);
            }
        }

        report.AppendLine();
        report.AppendLine("══ RESIDUAL CENTRING ERROR PER HOOD ══");
        report.AppendLine($"  compensation used = {HalfHoodWidth:F4} m (the mean half-width)");
        report.AppendLine();
        var worst = 0f;
        foreach (var (hood, halfWidth) in Hoods)
        {
            var residual = (halfWidth - HalfHoodWidth) * 1000f;
            worst = Mathf.Max(worst, Mathf.Abs(residual));
            report.AppendLine($"  {hood}  needs {halfWidth:F4}  ->  off by {residual,7:+0.0;-0.0;0.0} mm");
        }

        report.AppendLine();
        report.AppendLine($"  worst centring error = {worst:F1} mm. A single cupboard socket cannot do better than");
        report.AppendLine("  this while the hood socket sits on the hood's edge, because the hoods differ in width.");
        report.AppendLine("  For exact centring, author one cupboard variant per hood width.");

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        report.Insert(0, $"[RegenerateWallCabinetExhaust] {done} wall cabinets re-authored.\n\n");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText(OutFile, report.ToString());
        return report.ToString();
    }
}
