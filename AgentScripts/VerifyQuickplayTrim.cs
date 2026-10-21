using System.Text;
using UnityEditor;

/// <summary>
///     Verifies every piece of the Quickplay trim is actually compiled in.
///     Searches ALL loaded assemblies: hardcoding "Assembly-CSharp" produced a false "MISSING" earlier,
///     because the city pipeline lives in its own asmdef, and that reads exactly like a compile failure.
/// </summary>
public static class VerifyQuickplayTrim
{
    public static string Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

        var sb = new StringBuilder();
        sb.Append("compiling=").Append(EditorApplication.isCompiling).Append('\n');

        sb.Append("stageId=")
          .Append((int)Zombera.World.CityPipeline.WorldBuilder.WorldBuildStageId.TrimForQuickplay)
          .Append(" enumNames=")
          .Append(System.Enum.GetNames(
              typeof(Zombera.World.CityPipeline.WorldBuilder.WorldBuildStageId)).Length)
          .Append('\n');

        Check(sb, "Zombera.World.CityPipeline.WorldBuilder.Stages.TrimForQuickplayStage");
        Check(sb, "Zombera.World.CityPipeline.WorldBuilder.Stages.QuickplayTrimUtility");
        CheckMethod(sb, "Zombera.Editor.WorldPipelineFullRun", "QueueQuickplayTrimRun");
        CheckMethod(sb, "Zombera.Editor.CityPipelineRunnerWindow", "RequestQuickplayTrim");

        return sb.ToString();
    }

    private static void Check(StringBuilder sb, string fullName)
    {
        var t = Find(fullName);
        sb.Append(t == null ? "MISSING  " : "ok       ").Append(fullName).Append('\n');
    }

    private static void CheckMethod(StringBuilder sb, string typeName, string method)
    {
        var t = Find(typeName);
        if (t == null) { sb.Append("MISSING TYPE ").Append(typeName).Append('\n'); return; }

        var m = t.GetMethod(method, System.Reflection.BindingFlags.Public |
                                    System.Reflection.BindingFlags.Static |
                                    System.Reflection.BindingFlags.Instance);
        sb.Append(m == null ? "MISSING METHOD " : "ok       ")
          .Append(typeName).Append('.').Append(method).Append('\n');
    }

    private static System.Type Find(string fullName)
    {
        foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType(fullName, false);
            if (t != null) { return t; }
        }
        return null;
    }
}
