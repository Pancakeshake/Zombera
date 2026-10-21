// QueueShirtShellFittedPreview.cs
// Worn preview for the FITTED result, with UMA's own MaleShirt1 as the control in the same frame.
// Separate from the rigid-path preview so the two garments can be compared without editing code between runs.

using UMA;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class QueueShirtShellFittedPreview
{
    private const string Recipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell_Fit/UMA_Shirt_Shell_Fit/Shirt_Shell_Fit_Recipe.asset";

    private const string StockRecipe =
        "Assets/UMA/Content/Example/HumanMale/Recipes/WardrobeRecipes/MaleShirt1.asset";

    public static string Queue()
    {
        var scene = SceneManager.GetActiveScene();
        var generator = Object.FindFirstObjectByType<UMAGeneratorBuiltin>();
        return "scene=" + scene.path + " generator=" + (generator != null) + " | "
               + UmaWornPreviewJob.Queue(Recipe, "HumanMale", StockRecipe);
    }
}
