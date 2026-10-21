// RenderWornTimTshirt.cs
// Renders the fitted Meshy shirt WORN using the project's own preview job, which uses a real camera and the real UMA
// materials - the same shader the item has in game - rather than a software rasteriser.
using Zombera.Editor;

public static class RenderWornTimTshirt
{
    private const string Recipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_Recipe.asset";

    public static string Run() => UmaWornPreviewJob.Queue(Recipe, "HumanMale");
}
