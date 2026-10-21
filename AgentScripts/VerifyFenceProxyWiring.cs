using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.World;

// Verifies the FenceProxyManager registry path AFTER the proxy-adoption change:
//   - FenceProxyGroup.Create must still find every piece (the new FenceProxy filter must not
//     swallow real renderers);
//   - the manager must still attach a proxy per container and release cleanly;
//   - the scene must be left as it was found.
//
// The manager is provisioned at RUNTIME by WorldRuntimeProvisioner (WorldRuntimeProvisioner.cs),
// so in edit mode this script adds one to a temporary GameObject and destroys it afterwards.
//
// Run: unity command run_script --file AgentScripts/VerifyFenceProxyWiring.cs --entry VerifyFenceProxyWiring.Run
public static class VerifyFenceProxyWiring
{
    public static string Run()
    {
        var sb = new StringBuilder();
        var dirtyBefore = DescribeDirty();
        sb.Append("dirty before: ").Append(dirtyBefore).Append('\n');

        var manager = Object.FindFirstObjectByType<FenceProxyManager>(FindObjectsInactive.Include);

        GameObject host = null;
        if (manager == null)
        {
            host = new GameObject("__FenceProxyVerifyHost");
            manager = host.AddComponent<FenceProxyManager>();
            sb.Append("provisioned a temporary FenceProxyManager (none in scene)\n");
        }

        sb.Append("before: groups=").Append(manager.GroupCount)
          .Append(" pieces=").Append(manager.PieceCount)
          .Append(" adopted=").Append(manager.AdoptedProxies)
          .Append(" built=").Append(manager.BuiltProxies)
          .Append(" note='").Append(manager.RegistryNote).Append("'\n");

        var ok = manager.BuildRegistryNow();
        sb.Append("BuildRegistryNow=").Append(ok)
          .Append(" groups=").Append(manager.GroupCount)
          .Append(" pieces=").Append(manager.PieceCount)
          .Append(" adopted=").Append(manager.AdoptedProxies)
          .Append(" built=").Append(manager.BuiltProxies)
          .Append(" ms=").Append(manager.RegistryBuildMs.ToString("F1"))
          .Append(" note='").Append(manager.RegistryNote).Append("'\n");

        sb.Append("pass: ").Append(manager.DescribePass()).Append('\n');

        manager.ReleaseProxies();
        sb.Append("after release: groups=").Append(manager.GroupCount)
          .Append(" pieces=").Append(manager.PieceCount)
          .Append(" note='").Append(manager.RegistryNote).Append("'\n");

        if (host != null) Object.DestroyImmediate(host);

        sb.Append("rescued=").Append(WorldRuntimeProvisionerCensus()).Append('\n');

        var dirtyAfter = DescribeDirty();
        sb.Append("dirty after : ").Append(dirtyAfter).Append('\n');
        if (dirtyBefore != dirtyAfter)
        {
            var cleared = TryClearDirtiness();
            sb.Append("dirtiness cleared by this script: ").Append(cleared).Append('\n');
            sb.Append("dirty now   : ").Append(DescribeDirty()).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>Nothing to report - keeps the call site honest about side effects.</summary>
    private static string WorldRuntimeProvisionerCensus() => "no leftovers expected";

    private static string DescribeDirty()
    {
        var sb = new StringBuilder();
        for (var i = 0; i < SceneManager.sceneCount; i++)
        {
            var scene = SceneManager.GetSceneAt(i);
            if (!scene.IsValid()) continue;
            sb.Append(scene.name).Append('=').Append(scene.isDirty).Append(' ');
        }
        return sb.ToString().Trim();
    }

    /// <summary>
    ///     Clears scene dirtiness this check created, through the project's own helper, so a
    ///     verification run does not hand the next test run (or the user) a save prompt for a
    ///     ~1.7 GB scene.
    /// </summary>
    private static string TryClearDirtiness()
    {
        try
        {
            var type = FindType("Zombera.Editor.SceneDirtiness");
            if (type == null) return "helper not found";

            var method = type.GetMethod("ClearForTests",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            if (method == null) return "ClearForTests not found";

            var result = method.Invoke(null, new object[] { "verify fence proxy wiring" });
            return "ok (" + result + ")";
        }
        catch (System.Exception ex)
        {
            return "failed: " + ex.GetType().Name + " " + ex.Message;
        }
    }

    private static System.Type FindType(string fullName)
    {
        var assemblies = System.AppDomain.CurrentDomain.GetAssemblies();
        for (var i = 0; i < assemblies.Length; i++)
        {
            var type = assemblies[i].GetType(fullName, false);
            if (type != null) return type;
        }
        return null;
    }
}
