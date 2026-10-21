// QueueWornPreview.cs
// Renders the fitted T-shirt worn, with the project's own materials, and writes the captioned contact sheet.
// Kept as a file rather than an `eval` one-liner because PowerShell strips embedded double quotes from a command
// argument before Unity sees it, and the recipe path is a string literal.
using Zombera.Editor;

public static class QueueWornPreview
{
    private const string Recipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Meshy_Test_TShirt/UMA_Meshy_Test_TShirt/" +
        "Meshy_Test_TShirt_Recipe.asset";

    public static string Run() => UmaWornPreviewJob.Queue(Recipe, "HumanMale");
}
