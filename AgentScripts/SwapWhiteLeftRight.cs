// Swaps SnapSocket_Left with SnapSocket_Right (and the corner's front pair) on the WHITE range of the modular
// kit, by instruction: "for the white lounge the lefts need to be rights instead".
//
// IT SWAPS THE TWO TRANSFORMS' POSES RATHER THAN RENAMING THEM, so the socket NAMES stay a stable contract for
// every caller and only the geometry moves. Running it a second time puts the kit back exactly as it was, which
// is what makes it safe to try.
//
// SCOPE: kit kinds only (ends, run pieces, corners) whose name carries _White. Ottomans carry no run sockets, and
// the Orange range is left alone.
//
// Writes artifacts/kit-leftright-swap.txt.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.BuildingSystem;
using Zombera.Editor;

public static class SwapWhiteLeftRight
{
    private const string Folder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";

    private static readonly string[] Kinds = { "Left_End", "Right_End", "RunPiece", "Left_Corner", "Right_Corner" };

    public static string Run() => SwapRange("_White");

    /// <summary>The same swap for the BROWN range — the Orange kit.</summary>
    public static string RunOrange() => SwapRange("_Orange");

    private static string SwapRange(string colour)
    {
        var report = new StringBuilder(4096);
        report.AppendLine($"SWAP — Left/Right exchanged on the {colour} range of the modular kit.");
        report.AppendLine();

        var done = 0;

        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { Folder }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var name = Path.GetFileNameWithoutExtension(path);

            if (!IsKit(name, colour))
                continue;

            if (Swap(path, name, report))
                done++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // THE PLACER CACHES EACH PREFAB'S JOINTS BY GUID, so a swap it never hears about leaves it assembling
        // from the poses the sockets had BEFORE the change — the same class of staleness the derivation had.
        RoomPropPlacer.ForgetJoints();

        report.AppendLine();
        report.AppendLine($"  {done} prefab(s) swapped, and the placer's joint cache dropped. " +
                          "Run the same entry again to put them back.");

        Directory.CreateDirectory("artifacts");
        File.WriteAllText($"artifacts/kit-swap{colour}.txt", report.ToString());
        return $"swapped {done} {colour} kit prefab(s); wrote artifacts/kit-swap{colour}.txt";
    }

    private static bool IsKit(string name, string colour)
    {
        if (!name.Contains(colour))
            return false;

        for (var i = 0; i < Kinds.Length; i++)
            if (name.StartsWith(Kinds[i], System.StringComparison.Ordinal))
                return true;

        return false;
    }

    private static bool Swap(string path, string name, StringBuilder report)
    {
        var contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null)
            return false;

        try
        {
            var left = contents.transform.Find(PropSnapSockets.SocketLeft);
            var right = contents.transform.Find(PropSnapSockets.SocketRight);
            if (left == null || right == null)
            {
                report.AppendLine($"  {name}: no Left/Right pair — skipped");
                return false;
            }

            report.AppendLine($"  {name}");
            report.AppendLine($"      before  Left {P(left)}   Right {P(right)}");

            Exchange(left, right);
            Exchange(contents.transform.Find(PropSnapSockets.SocketFrontLeft),
                contents.transform.Find(PropSnapSockets.SocketFrontRight));

            report.AppendLine($"      after   Left {P(left)}   Right {P(right)}");

            PrefabUtility.SaveAsPrefabAsset(contents, path, out var ok);
            if (!ok)
                report.AppendLine("      !! save failed");

            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>Swaps two sockets' local poses, moving each one's position AND rotation to the other's place.</summary>
    private static void Exchange(Transform a, Transform b)
    {
        if (a == null || b == null)
            return;

        var position = a.localPosition;
        var rotation = a.localRotation;

        a.localPosition = b.localPosition;
        a.localRotation = b.localRotation;

        b.localPosition = position;
        b.localRotation = rotation;
    }

    private static string P(Transform t) => $"({t.localPosition.x:F4},{t.localPosition.z:F4})";
}
