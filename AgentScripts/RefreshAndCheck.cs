using System.Text;
using UnityEditor;

/// <summary>
///     Reports whether the Quickplay trim types are compiled in, searching EVERY loaded assembly.
///     The first version hardcoded "Assembly-CSharp", which reports a false negative for anything living
///     under an asmdef - and the city pipeline does. A false negative here reads exactly like "the code
///     did not compile", which is the most misleading possible answer.
/// </summary>
public static class RefreshAndCheck
{
    private const string StageType =
        "Zombera.World.CityPipeline.WorldBuilder.Stages.TrimForQuickplayStage";

    private const string UtilityType =
        "Zombera.World.CityPipeline.WorldBuilder.Stages.QuickplayTrimUtility";

    public static string Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

        var enumCount = System.Enum
            .GetNames(typeof(Zombera.World.CityPipeline.WorldBuilder.WorldBuildStageId)).Length;

        var stage = Find(StageType, out var stageAsm);
        var utility = Find(UtilityType, out var utilityAsm);

        var sb = new StringBuilder();
        sb.Append("compiling=").Append(EditorApplication.isCompiling);
        sb.Append(" enumNames=").Append(enumCount);
        sb.Append(" stageType=").Append(stage == null ? "MISSING" : stageAsm);
        sb.Append(" utilityType=").Append(utility == null ? "MISSING" : utilityAsm);
        return sb.ToString();
    }

    private static System.Type Find(string fullName, out string assemblyName)
    {
        assemblyName = null;
        foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType(fullName, false);
            if (t == null) { continue; }
            assemblyName = asm.GetName().Name;
            return t;
        }
        return null;
    }
}
