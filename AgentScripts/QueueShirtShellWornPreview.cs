// QueueShirtShellWornPreview.cs
// Queues the worn-preview job for the freshly built Shirt_Shell recipe: bare avatar, worn avatar, and UMA's
// own MaleShirt1 as a CONTROL in the same frame.
//
// The control is not optional. docs/uma-content-pipeline.md section 16 records that a garment can look wrong
// and be right, and that repeated investigation mistook "the two avatars are at different points in an idle
// clip" for a garment defect. Three avatars built in one frame fix the pose by construction.
//
// Reports the open scene and whether a UMAGeneratorBuiltin is present BEFORE queueing, because the job fails
// with "no UMAGeneratorBuiltin in the open scene" and that is a property of the scene, not the garment.

using UMA;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class QueueShirtShellWornPreview
{
    private const string Recipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    private const string StockRecipe =
        "Assets/UMA/Content/Example/HumanMale/Recipes/WardrobeRecipes/MaleShirt1.asset";

    public static string Queue()
    {
        var scene = SceneManager.GetActiveScene();
        var generator = Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        var queued = UmaWornPreviewJob.Queue(Recipe, "HumanMale", StockRecipe);

        return "scene=" + scene.path
               + " generator=" + (generator != null)
               + " | " + queued;
    }
}
