// VerifyOverlay.cs — builds the real loading overlay in EDIT MODE and drives its step API, which catches a
// broken BuildUi (the new step-list element) without spending a whole play run.
// Kept OUTSIDE Assets/ (AGENTS.md section 8, rule 2).

using System.Text;
using Zombera.UI.Menus;

public static class VerifyOverlay
{
    public static object Run()
    {
        var builder = new StringBuilder();

        try
        {
            LoadingScreenOverlay.Show("Loading world scene");
            builder.AppendLine("Show OK");
            builder.AppendLine("  VisibleStatus='" + LoadingScreenOverlay.VisibleStatus + "'");

            LoadingScreenOverlay.BeginStep("Preparing world data");
            LoadingScreenOverlay.SetStepDetail("probing overlay");

            builder.AppendLine("BeginStep OK -> VisibleStatus='" + LoadingScreenOverlay.VisibleStatus + "'");
            builder.AppendLine("  VisibleProgress01=" + LoadingScreenOverlay.VisibleProgress01);

            LoadingScreenOverlay.SetProgress(0.44f, "Activating world scene...");
            builder.AppendLine("SetProgress OK -> VisibleProgress01=" + LoadingScreenOverlay.VisibleProgress01);

            LoadingScreenOverlay.BeginStep(
                "Activating world scene (Unity activation - not interruptible)");
            builder.AppendLine("Activation label OK -> VisibleStatus='" +
                               LoadingScreenOverlay.VisibleStatus + "'");
        }
        catch (System.Exception exception)
        {
            builder.AppendLine("EXCEPTION: " + exception.GetType().Name + ": " + exception.Message);
            builder.AppendLine(exception.StackTrace);
        }
        finally
        {
            // Always tear the overlay down: it is DontDestroyOnLoad, so a leak would follow the editor session.
            LoadingScreenOverlay.Hide();
            builder.AppendLine("Hide OK (overlay torn down)");
        }

        return builder.ToString();
    }
}
