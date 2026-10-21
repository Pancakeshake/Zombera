// EquipShirtShellInFitting.cs
// Equip the rebuilt Shirt_Shell recipe on a male UMA avatar in the Clothes Fitting scene and render it worn.
//
// WHY THE SCENE HAS TO BE OPENED FIRST.
//   UmaWornPreviewJob builds a real UMA avatar, so it needs a UMAGeneratorBuiltin IN THE OPEN SCENE - the
//   Clothes Fitting scene carries one (copied from Quick Play) and refuses otherwise. Opening is guarded on
//   "no scene is dirty", because opening in Single mode would discard unsaved edits; saving instead is not an
//   option here (this project has a ~1.7 GB generated scene it must never write).
//
// WHY A STOCK GARMENT IS PASSED AS THE CONTROL.
//   UmaWornPreviewJob builds the bare body, our worn garment and UMA's own garment through the SAME code path
//   in the SAME frame, so the only remaining variable is the garment. If the stock hoodie renders correctly
//   beside our shirt, any tearing is inside our slot; if the stock one tears too, the scene is at fault.
//
// Run AFTER the item build job has finished (EditorJobQueue refuses a second job while one runs):
//   unity command run_script --file AgentScripts/EquipShirtShellInFitting.cs --entry EquipShirtShellInFitting.Run --project-path A:\Zombera

using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class EquipShirtShellInFitting
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private const string ShirtRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_Shell/UMA_Shirt_Shell/Shirt_Shell_Recipe.asset";

    /// <summary>UMA's own male chest garment - the control that makes "wrong" and "different" distinguishable.</summary>
    private const string StockRecipe = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset";

    public static string Run()
    {
        if (AssetDatabase.LoadMainAssetAtPath(ShirtRecipe) == null)
            return "refused: recipe not found (did the item build finish?): " + ShirtRecipe;

        var active = SceneManager.GetActiveScene();
        if (active.name != SceneName)
        {
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var open = SceneManager.GetSceneAt(i);
                if (open.isLoaded && open.isDirty)
                    return "refused: scene '" + open.name + "' is dirty; not opening " + SceneName +
                           " in Single mode on top of unsaved edits.";
            }

            var projectRoot = Path.GetDirectoryName(Application.dataPath) ?? ".";
            var absolute = Path.Combine(projectRoot, ScenePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(absolute))
                return "refused: missing " + ScenePath;

            active = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!active.IsValid())
                return "refused: OpenScene failed for " + ScenePath;
        }

        var queued = UmaWornPreviewJob.Queue(ShirtRecipe, "HumanMale", StockRecipe);
        return "scene=" + active.name + "; UmaWornPreviewJob.Queue(Shirt_Shell) -> " + queued;
    }
}
