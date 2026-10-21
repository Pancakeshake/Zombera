// QueueWornControl.cs
// Queues UmaWornPreviewJob for our Shirt_White WITH a stock UMA garment as the control, which is the comparison
// the project's own notes say to run first and which I kept deferring.
//
// WHY IT SETTLES THE QUESTION. UmaWornPreviewJob builds the bare body, our worn garment, and UMA's own garment
// through the SAME code path in the SAME frame, so the only variable left is the garment. If the stock hoodie
// renders correctly beside our shirt, the fault is inside our slot in a way that none of the offline
// measurements caught (bones, weight indices, space, bindposes and merge all verify clean). If the stock one
// tears the same way, the scene or UMA setup is at fault and the shirt was never the problem.
//
// It also renders both in ONE frame deliberately: each avatar carries its own Animator, so two separately
// rendered avatars sit at different points in an idle clip and comparing them is meaningless.
//
// UmaWornPreviewJob needs a UMAGeneratorBuiltin in the OPEN scene, so this ensures the Clothes Fitting scene is
// active first (refusing when anything is dirty), then queues - it returns immediately by design.
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Zombera.Editor;

public static class QueueWornControl
{
    private const string SceneName = "Clothes Fitting";
    private const string ScenePath = "Assets/00_Scenes/03_Tooling Scenes/Clothes Fitting.unity";

    private const string ShirtRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset";

    /// <summary>UMA's own male chest garment - the control that makes "wrong" and "different" distinguishable.</summary>
    private const string StockRecipe =
        "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset";

    public static string Run()
    {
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

            if (!File.Exists(Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".",
                    ScenePath.Replace('/', Path.DirectorySeparatorChar))))
                return "refused: missing " + ScenePath;

            active = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            if (!active.IsValid())
                return "refused: OpenScene failed for " + ScenePath;
        }

        return UmaWornPreviewJob.Queue(ShirtRecipe, "HumanMale", StockRecipe);
    }
}
