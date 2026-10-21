// RenderHoodieRtWorn.cs
// Render the newly built MaleHoodie_RT item WORN on a UMA body, with UMA's own MaleHoodie as the control -
// if the control is right and ours is not, the fault is in our garment rather than the scene.
//
// WHY A WORN PREVIEW AND NOT THE ITEM ICON. The generated icon framed the whole active scene, so the garment
// came out as an unreadable white mass near another body's feet. UmaWornPreviewJob renders on a dedicated
// layer, framed per avatar, with the caption drawn in - it is the only signal that answers "is it in the
// right place on the body".
//
// ALWAYS QUEUES, NEVER RENDERS INLINE (§9: no tool call may do real work on the Unity main thread).
//
// Run:
//   unity command run_script --file AgentScripts/RenderHoodieRtWorn.cs --entry RenderHoodieRtWorn.Run --project-path A:\Zombera

using System.IO;
using System.Text;
using UMA;
using UMA.CharacterSystem;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class RenderHoodieRtWorn
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";
    private const string RecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_RT/UMA_MaleHoodie_RT/MaleHoodie_RT_Recipe.asset";
    private const string StockRecipePath = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset";
    private const string AxisProbeFolder = "Assets/00_Inbox/Models/_AxisProbe";

    public static string Run()
    {
        var report = new StringBuilder();
        var active = SceneManager.GetActiveScene();
        report.AppendLine("active scene before: '" + active.name + "' dirty=" + active.isDirty);

        // The lineup/probe scenes here are disposable; a dirty flag must not block a read-only preview.
        var cleared = SceneDirtiness.ClearForTests("before hoodie worn preview");
        report.AppendLine("cleared dirty flags on " + cleared + " scene(s)");

        RemoveAxisProbe(report);

        if (active.name != SceneName)
        {
            active = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            report.AppendLine("opened '" + active.name + "' valid=" + active.IsValid());
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        if (generator == null)
        {
            report.AppendLine("NO UMAGeneratorBuiltin in the open scene - cannot render a worn preview.");
            return report.ToString();
        }

        var recipe = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(RecipePath);
        if (recipe == null)
        {
            report.AppendLine("MISSING recipe: " + RecipePath);
            return report.ToString();
        }

        var stock = AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(StockRecipePath);
        report.AppendLine("recipe=" + recipe.name + "  control=" + (stock != null ? stock.name : "<missing>"));

        report.AppendLine("ours  : " + UmaWornPreviewJob.Queue(RecipePath, "HumanMale", null));
        return report.ToString();
    }

    /// <summary>
    ///     The control on its own: EditorJobQueue refuses a second job, so the two previews cannot be queued
    ///     from one call.
    /// </summary>
    public static string RunStock()
    {
        var report = new StringBuilder();
        SceneDirtiness.ClearForTests("before stock hoodie worn preview");

        if (SceneManager.GetActiveScene().name != SceneName)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        report.AppendLine("generator present=" + (generator != null));
        report.AppendLine("control: " + UmaWornPreviewJob.Queue(StockRecipePath, "HumanMale", null));
        return report.ToString();
    }

    private const string ShirtRecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const string ControlRecipePath =
        "Assets/01_Game/03_Characters/Clothing/Chest/MaleHoodie_Control/UMA_MaleHoodie_Control/MaleHoodie_Control_Recipe.asset";

    /// <summary>
    ///     Worn preview of the CONTROL: UMA's own hoodie mesh rebuilt from its own slot by
    ///     AgentScripts/ExportSlotAsFbx.cs and pushed through the item pipeline as a normal item. If this renders
    ///     like UMA's stock hoodie the pipeline is sound; if it does not, the pipeline is at fault.
    /// </summary>
    public static string RunControl()
    {
        var report = new StringBuilder();
        SceneDirtiness.ClearForTests("before control worn preview");

        if (SceneManager.GetActiveScene().name != SceneName)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        report.AppendLine("generator present=" + (generator != null));

        if (AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(ControlRecipePath) == null)
        {
            report.AppendLine("MISSING recipe: " + ControlRecipePath);
            return report.ToString();
        }

        report.AppendLine("control: " + UmaWornPreviewJob.Queue(ControlRecipePath, "HumanMale", null));
        return report.ToString();
    }

    /// <summary>Worn preview of the shirt shell, the garment this whole pipeline was built for.</summary>
    public static string RunShirt()
    {
        var report = new StringBuilder();
        SceneDirtiness.ClearForTests("before shirt worn preview");

        if (SceneManager.GetActiveScene().name != SceneName)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        report.AppendLine("generator present=" + (generator != null));

        if (AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(ShirtRecipePath) == null)
        {
            report.AppendLine("MISSING recipe: " + ShirtRecipePath);
            return report.ToString();
        }

        report.AppendLine("shirt: " + UmaWornPreviewJob.Queue(ShirtRecipePath, "HumanMale", null));
        return report.ToString();
    }

    private const string PantsRecipePath =
        "Assets/01_Game/03_Characters/Clothing/Legs/Pants_Shell/UMA_Pants_Shell/Pants_Shell_Recipe.asset";

    /// <summary>
    ///     Worn preview of the trousers. Same four views and the same bare-body reference as the shirt, so
    ///     a PNG sheet of the Legs garment can be compared with the Chest one directly.
    /// </summary>
    public static string RunPants()
    {
        var report = new StringBuilder();
        SceneDirtiness.ClearForTests("before pants worn preview");

        if (SceneManager.GetActiveScene().name != SceneName)
        {
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        var generator = Object.FindFirstObjectByType<UMAGeneratorBase>(FindObjectsInactive.Include)
            as UMAGeneratorBuiltin;
        report.AppendLine("generator present=" + (generator != null));

        if (AssetDatabase.LoadAssetAtPath<UMAWardrobeRecipe>(PantsRecipePath) == null)
        {
            report.AppendLine("MISSING recipe: " + PantsRecipePath);
            return report.ToString();
        }

        report.AppendLine("pants: " + UmaWornPreviewJob.Queue(PantsRecipePath, "HumanMale", null));
        return report.ToString();
    }

    /// <summary>The marker FBX was only ever a measurement fixture; leaving it would pollute the inbox.</summary>
    private static void RemoveAxisProbe(StringBuilder report)
    {
        if (AssetDatabase.IsValidFolder(AxisProbeFolder))
        {
            AssetDatabase.DeleteAsset(AxisProbeFolder);
            report.AppendLine("removed fixture folder " + AxisProbeFolder);
            return;
        }

        var projectRoot = Path.GetDirectoryName(Application.dataPath);
        if (!string.IsNullOrEmpty(projectRoot))
        {
            var absolute = Path.Combine(projectRoot, AxisProbeFolder.Replace('/', Path.DirectorySeparatorChar));
            if (Directory.Exists(absolute))
            {
                Directory.Delete(absolute, true);
                AssetDatabase.Refresh();
                report.AppendLine("removed fixture folder (on disk) " + AxisProbeFolder);
            }
        }
    }
}
