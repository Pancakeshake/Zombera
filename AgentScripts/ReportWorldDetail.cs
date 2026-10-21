using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Drills into [SYSTEMS] and reports the Spawn marker - the two things a quickplay trim needs.</summary>
public static class ReportWorldDetail
{
    public static string Run()
    {
        var sb = new StringBuilder();

        var spawn = GameObject.Find("Spawn");
        sb.Append("Spawn: ")
          .Append(spawn == null ? "NOT FOUND" : spawn.transform.position.ToString("F1"))
          .Append('\n');

        var systems = GameObject.Find("[SYSTEMS]");
        if (systems == null) { sb.Append("[SYSTEMS] NOT FOUND\n"); return sb.ToString(); }

        var worldBuilder = systems.transform.Find("WorldBuilder");
        if (worldBuilder == null) { sb.Append("WorldBuilder NOT FOUND\n"); return sb.ToString(); }

        sb.Append("WorldBuilder children=").Append(worldBuilder.childCount).Append('\n');
        for (var i = 0; i < worldBuilder.childCount; i++)
        {
            var c = worldBuilder.GetChild(i);
            var renderers = c.GetComponentsInChildren<Renderer>(true).Length;
            var terrains = c.GetComponentsInChildren<Terrain>(true).Length;

            sb.Append("  ").Append(c.name)
              .Append(" children=").Append(c.childCount)
              .Append(" renderers=").Append(renderers);
            if (terrains > 0) { sb.Append(" terrains=").Append(terrains); }

            var b = Bounds(c.gameObject);
            if (b.HasValue)
                sb.Append(" bounds=").Append(b.Value.min.ToString("F0")).Append("..")
                  .Append(b.Value.max.ToString("F0"));
            sb.Append('\n');
        }

        return sb.ToString();
    }

    private static Bounds? Bounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>(true);
        if (rs.Length == 0) { return null; }
        var b = rs[0].bounds;
        for (var i = 1; i < rs.Length; i++) { b.Encapsulate(rs[i].bounds); }
        return b;
    }
}
