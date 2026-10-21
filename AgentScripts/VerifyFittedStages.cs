// VerifyFittedStages.cs
// Confirms the fitted-garment stages exist in the loaded assembly and that the three stage closures resolve.
// Exists because `eval` returned HTTP 400 after a domain reload, and "the log shows no errors" is not evidence
// that the new types compiled.
using System.Text;
using Zombera.Editor;

public static class VerifyFittedStages
{
    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("decimateType=" + typeof(UmaDecimateMeshStage).Name);
        sb.AppendLine("prepType=" + typeof(UmaPrepareMeshSourceStage).Name);
        sb.AppendLine();
        sb.AppendLine(UmaContentPipelineRegistry.DescribePipeline());
        return sb.ToString();
    }
}
