using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
///     Finds interior pieces that occupy the SAME seam and overlap each other, which is how an arch and a
///     solid wall end up doubling up on one opening.
/// </summary>
/// <remarks>
///     Written for the report "we are building arches but also building walls for the same area". Each piece
///     is reduced to a seam key — its axis plus the coordinate it runs along — and any two pieces sharing a
///     seam are then tested for footprint overlap. A wall panel and an arch kit piece on one seam is exactly
///     the duplicate this looks for.
/// </remarks>
public static class ProbeSeamOverlap
{
    private struct Piece
    {
        public string Name;
        public string Kind;
        public float X;
        public float Z;
        public bool AlongX;
        public Vector3 Size;
    }

    public static void Run()
    {
        var prefabPath = File.ReadAllText("artifacts/_last-prefab.txt").Trim().Replace('\\', '/');
        var root = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (root == null)
        {
            Debug.LogError("[SeamOverlap] cannot load " + prefabPath);
            return;
        }

        var internalT = root.transform.Find("Walls/Internal");
        if (internalT == null)
        {
            Debug.LogError("[SeamOverlap] no Walls/Internal");
            return;
        }

        var inv = CultureInfo.InvariantCulture;
        var pieces = new List<Piece>();

        for (var i = 0; i < internalT.childCount; i++)
        {
            var t = internalT.GetChild(i);

            // Only pieces that carry geometry, so a DoorFrame marker is not read as a solid panel.
            var bounds = new Bounds();
            var has = false;
            foreach (var r in t.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r == null) continue;
                if (!has) { bounds = r.bounds; has = true; }
                else bounds.Encapsulate(r.bounds);
            }

            if (!has) continue;

            var name = t.name;
            var kind = name.StartsWith("Arch", System.StringComparison.Ordinal) ? "ARCH"
                : name.Contains("DoorFrame") ? "frame"
                : name.Contains("_Door") ? "door"
                : "WALL";

            // A piece runs ALONG the axis it is long on.
            var alongX = bounds.size.x >= bounds.size.z;

            pieces.Add(new Piece
            {
                Name = name,
                Kind = kind,
                X = t.position.x,
                Z = t.position.z,
                AlongX = alongX,
                Size = bounds.size
            });
        }

        var sb = new StringBuilder();
        sb.AppendLine("prefab=" + prefabPath);
        sb.AppendLine("geometryPieces=" + pieces.Count);

        var overlaps = 0;
        for (var a = 0; a < pieces.Count; a++)
        for (var b = a + 1; b < pieces.Count; b++)
        {
            var p = pieces[a];
            var q = pieces[b];
            if (p.AlongX != q.AlongX) continue;

            // Same seam: same perpendicular coordinate (within the thickness pull) and same run.
            var perp = p.AlongX ? Mathf.Abs(p.Z - q.Z) : Mathf.Abs(p.X - q.X);
            if (perp > 0.2f) continue;

            var run = p.AlongX ? Mathf.Abs(p.X - q.X) : Mathf.Abs(p.Z - q.Z);
            var runLimit = p.AlongX
                ? (p.Size.x + q.Size.x) * 0.5f
                : (p.Size.z + q.Size.z) * 0.5f;
            if (run > runLimit) continue;

            overlaps++;
            sb.AppendLine(string.Format(inv,
                "  OVERLAP {0}({1}) and {2}({3})  seamPerpDelta={4:0.###} runDelta={5:0.###}",
                p.Name, p.Kind, q.Name, q.Kind, perp, run));
        }

        sb.AppendLine();
        sb.AppendLine("overlappingPairs=" + overlaps);
        File.WriteAllText("artifacts/seamoverlap.txt", sb.ToString());
        Debug.Log("[SeamOverlap] overlappingPairs=" + overlaps);
    }
}
