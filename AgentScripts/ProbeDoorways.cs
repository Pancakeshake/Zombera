using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Prints the doorways <c>RoomScan</c> found for each room, next to the geometry each one came from.
/// </summary>
/// <remarks>
///     <para>
///     THE QUESTION IS WHETHER A RECORDED DOORWAY IS A DOOR. The scan matches on the transform PATH, so a
///     parent group called <c>Doorways</c> matches exactly like a leaf frame does — and its bounds are the
///     union of every door under it, which puts the "doorway" wherever the middle of that union happens to
///     fall rather than at a door. Six doorways for a bathroom with one door is that smell.
///     </para>
///     <para>
///     Read-only, and nothing is instantiated: it adopts the building already in the studio.
///     </para>
/// </remarks>
public static class ProbeDoorways
{
    private const string RoomType = "Bathroom";

    public static string Run()
    {
        if (!PropStudioScene.IsOpen)
            return "REFUSED: the active scene is not Prop Studio; nothing was touched";

        GameObject staged = null;
        foreach (var root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (root != null && root.name.EndsWith("_Stage", System.StringComparison.Ordinal))
            {
                staged = root;
                break;
            }
        }

        if (staged == null)
            return "no staged building ('*_Stage') in Prop Studio";

        var session = RoomPropPlacementTool.Adopt(staged, RoomPropPlacementTool.DefaultCellSize);
        var sb = new StringBuilder(4096);

        foreach (var room in session.Rooms)
        {
            if (!string.Equals(room.RoomName, RoomType, System.StringComparison.OrdinalIgnoreCase))
                continue;

            sb.AppendLine($"{room.Label}  doorways={room.Doorways.Count}  " +
                          $"interior x=[{room.Interior.xMin:F2}..{room.Interior.xMax:F2}] " +
                          $"z=[{room.Interior.yMin:F2}..{room.Interior.yMax:F2}]");

            for (var i = 0; i < room.Doorways.Count; i++)
                sb.AppendLine($"    doorway {i}: room-local " +
                              $"({room.Doorways[i].Position.x:F3}, {room.Doorways[i].Position.y:F3})");

            sb.AppendLine("  geometry whose path matches a door token:");
            AppendMatches(sb, staged.transform, room);
        }

        Debug.Log(sb.ToString());
        return sb.ToString();
    }

    /// <summary>Every transform in the building whose path matches, with its footprint in room-local space.</summary>
    private static void AppendMatches(StringBuilder sb, Transform building, RoomScan.RoomCandidate room)
    {
        var origin = new Vector2(room.Interior.xMin, room.Interior.yMin);
        var renderers = building.GetComponentsInChildren<Renderer>(true);
        var seen = new HashSet<Transform>();

        for (var i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer)
                continue;

            for (var t = r.transform; t != null && t != building; t = t.parent)
            {
                var path = Path(t).ToLowerInvariant();
                if (path.IndexOf("door", System.StringComparison.Ordinal) < 0 &&
                    path.IndexOf("opening", System.StringComparison.Ordinal) < 0 &&
                    path.IndexOf("arch", System.StringComparison.Ordinal) < 0 &&
                    path.IndexOf("entry", System.StringComparison.Ordinal) < 0)
                    continue;

                if (!seen.Add(t))
                    continue;

                var b = Bounds(t);
                var local = building.InverseTransformPoint(b.center);
                sb.AppendLine($"    '{t.name}' path='{path}' depth={Depth(t, building)} " +
                              $"centre room-local ({(local.x - origin.x):F3}, {(local.z - origin.y):F3}) " +
                              $"x[{b.min.x - building.position.x:F2}..{b.max.x - building.position.x:F2}]");
                break;
            }
        }
    }

    private static Bounds Bounds(Transform t)
    {
        var renderers = t.GetComponentsInChildren<Renderer>(true);
        var bounds = renderers[0].bounds;
        for (var i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        return bounds;
    }

    private static int Depth(Transform t, Transform stop)
    {
        var depth = 0;
        while (t != null && t != stop)
        {
            depth++;
            t = t.parent;
        }

        return depth;
    }

    private static string Path(Transform t)
    {
        var sb = new StringBuilder(64);
        var depth = 0;
        while (t != null && depth < 6)
        {
            if (sb.Length > 0)
                sb.Insert(0, '/');
            sb.Insert(0, t.name);
            t = t.parent;
            depth++;
        }

        return sb.ToString();
    }
}
