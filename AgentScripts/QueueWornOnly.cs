// QueueWornOnly.cs
// Queues UmaWornPreviewJob for Shirt_White with the stock hoodie control, WITHOUT touching scenes.
//
// The scene must already be open and out of play mode: UmaWornPreviewJob needs a UMAGeneratorBuiltin in the open
// scene, and UMA's pipeline does not run in play mode at all. Opening a scene from a run_script body silently
// does nothing (and from a NewScene call it crashed the editor once), so scene handling belongs in a queued job
// - OpenFittingScene - not here.
using Zombera.Editor;

public static class QueueWornOnly
{
    private const string ShirtRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset";

    private const string StockRecipe = "Assets/UMA/Content/Contrib/MaleHoodie/MaleHoodie_Recipe.asset";

    public static string Run() => UmaWornPreviewJob.Queue(ShirtRecipe, "HumanMale", StockRecipe);
}
