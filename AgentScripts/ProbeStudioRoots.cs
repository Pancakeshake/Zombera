using System.Text;
using UnityEngine;
using Zombera.Data;
using Zombera.Editor;

/// <summary>
///     Reports what is in Prop Studio right now: every root, where it is, and how much of it there is.
/// </summary>
/// <remarks>
///     A DIAGNOSTIC THAT MOVES NOTHING. It exists because the studio holds several buildings at once — the
///     user's hand-made references and a staged copy — and two of them occupying the same space makes every
///     measurement and every screenshot a composite. Reading the positions is the only way to tell that state
///     from a correct one.
/// </remarks>
public static class ProbeStudioRoots
{
    public static string Run()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var sb = new StringBuilder(1024);
        sb.AppendLine($"scene '{scene.name}' dirty={scene.isDirty}");

        var stages = 0;
        foreach (var root in scene.GetRootGameObjects())
        {
            if (root == null)
                continue;

            var renderers = root.GetComponentsInChildren<Renderer>(true);
            var volumes = root.GetComponentsInChildren<RoomVolume>(true);
            var props = 0;
            var layouts = root.transform.Find(RoomObjectHierarchy.RootName);
            if (layouts != null)
            {
                var all = layouts.GetComponentsInChildren<Transform>(true);
                for (var i = 0; i < all.Length; i++)
                    if (all[i].parent != null && all[i].parent.name.Contains("_L"))
                        props++;
            }

            if (root.name.EndsWith("_Stage", System.StringComparison.Ordinal))
                stages++;

            sb.AppendLine($"  {root.name,-36} pos={root.transform.position} " +
                          $"active={root.activeSelf} renderers={renderers.Length} " +
                          $"volumes={volumes.Length} placedProps={props}");

            if (layouts == null)
                continue;

            foreach (Transform typeFolder in layouts.transform)
            foreach (Transform roomFolder in typeFolder)
                sb.AppendLine($"      {typeFolder.name}/{roomFolder.name} " +
                              $"world={roomFolder.position} children={roomFolder.childCount}");
        }

        sb.AppendLine($"staged buildings ('*_Stage'): {stages}");
        Debug.Log(sb.ToString());
        return sb.ToString();
    }
}
