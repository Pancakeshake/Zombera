using System.Text;
using UnityEditor;

/// <summary>
///     Forces an AssetDatabase refresh and reports the resulting compile state plus the stage-id count.
/// </summary>
public static class RefreshAndCheck
{
    public static string Run()
    {
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

        var enumCount = System.Enum
            .GetNames(typeof(Zombera.World.CityPipeline.WorldBuilder.WorldBuildStageId)).Length;

        var sb = new StringBuilder();
        sb.Append("compiling=").Append(EditorApplication.isCompiling);
        sb.Append(" enumNames=").Append(enumCount);
        return sb.ToString();
    }
}
