// Adds FOUR corner sockets to Sink01, each carrying a small capsule collider so the socket positions are
// visible as Scene-view gizmos.
//
// WHY FOUR AND NOT ONE. A single centre socket can only say "put my centre here". It cannot express the
// basin's FOOTPRINT, so when the basin is larger than the cutout there is nothing to align to and the centring
// has to be fudged with a hand-tuned offset — which is what the -30 mm X correction was. Four corners define
// the landing rectangle outright: each one can be checked against its own corner of the cutout, and a mismatch
// in size or rotation becomes visible instead of being absorbed by one number.
//
// The sockets sit at the DECK height measured earlier (local y = 0.0084) on the basin's footprint corners, with
// NO X correction applied — a corrected corner set would just reintroduce the fudge.
//
// The colliders are TRIGGERS: a trigger still draws the capsule gizmo, but cannot shove the cabinet or the
// player around in play mode. Uncheck isTrigger on any of them if you want real collision.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class AddSinkCornerSockets
{
    private const string Path = "Assets/02_Shared/Prefabs/Props_Per_Room/Kitchen/Sink01 Variant.prefab";
    private const string OutFile = "artifacts/sink-corner-sockets.txt";

    /// <summary>The basin's landing plane, measured from its top surface. LOCAL Y.</summary>
    private const float DeckY = 0.0084f;

    private const float CapsuleRadius = 0.008f;
    private const float CapsuleHeight = 0.03f;

    private static readonly string[] Names =
    {
        "SnapSocket_SinkFrontLeft", "SnapSocket_SinkFrontRight",
        "SnapSocket_SinkBackLeft", "SnapSocket_SinkBackRight",
    };

    public static string Run()
    {
        var report = new StringBuilder(4096);
        var contents = PrefabUtility.LoadPrefabContents(Path);
        if (contents == null) return "!! could not load " + Path;

        try
        {
            var root = contents.transform;
            if (!TryLocalBounds(root, out var min, out var max)) return "!! no renderers";

            report.AppendLine("=== " + Path);
            report.AppendLine($"footprint (root-local) X=[{min.x:F4},{max.x:F4}] Z=[{min.z:F4},{max.z:F4}]  " +
                              $"{max.x - min.x:F4} wide x {max.z - min.z:F4} deep");
            report.AppendLine($"deck Y = {DeckY:F4} (the landing plane; no X correction applied)");
            report.AppendLine();

            // Front is -Z, matching the cabinets' convention, so FL/FR are the low-Z pair.
            var corners = new[]
            {
                new Vector3(min.x, DeckY, min.z), // front left
                new Vector3(max.x, DeckY, min.z), // front right
                new Vector3(min.x, DeckY, max.z), // back left
                new Vector3(max.x, DeckY, max.z), // back right
            };

            for (var i = 0; i < Names.Length; i++)
            {
                var existing = root.Find(Names[i]);
                var socket = existing != null ? existing : new GameObject(Names[i]).transform;
                if (existing == null) socket.SetParent(root, false);

                socket.localPosition = corners[i];
                socket.localRotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
                socket.localScale = Vector3.one;

                var capsule = socket.GetComponent<CapsuleCollider>();
                if (capsule == null) capsule = socket.gameObject.AddComponent<CapsuleCollider>();
                capsule.radius = CapsuleRadius;
                capsule.height = CapsuleHeight;
                capsule.direction = 1; // Y
                capsule.isTrigger = true;
                capsule.center = Vector3.zero;

                report.AppendLine($"  {Names[i],-30} {(existing == null ? "added" : "set")} at " +
                                  $"{corners[i]:F4}  capsule r={CapsuleRadius} h={CapsuleHeight} trigger");
            }

            PrefabUtility.SaveAsPrefabAsset(contents, Path, out var ok);
            report.AppendLine();
            report.AppendLine($"saved={ok}");
            report.AppendLine();
            report.AppendLine("Rect defined by the four sockets: " +
                              $"{max.x - min.x:F4} wide x {max.z - min.z:F4} deep");
            report.AppendLine("Compare that against each cabinet's cutout (0.6311 wide). The basin is wider, ");
            report.AppendLine("so its landing rectangle overhangs the hole — which is what a drop-in rim does.");

            Directory.CreateDirectory("artifacts");
            File.WriteAllText(OutFile, report.ToString());
            return report.ToString();
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    /// <summary>Renderer bounds folded into ROOT-LOCAL space, so the sockets are independent of the root transform.</summary>
    private static bool TryLocalBounds(Transform root, out Vector3 min, out Vector3 max)
    {
        min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        max = new Vector3(float.MinValue, float.MinValue, float.MinValue);

        var toRoot = root.worldToLocalMatrix;
        var found = false;

        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var bounds = renderer.bounds;
            var matrix = toRoot;

            for (var corner = 0; corner < 8; corner++)
            {
                var world = new Vector3(
                    (corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (corner & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (corner & 4) == 0 ? bounds.min.z : bounds.max.z);

                var local = matrix.MultiplyPoint3x4(world);
                min = Vector3.Min(min, local);
                max = Vector3.Max(max, local);
                found = true;
            }
        }

        return found;
    }
}
