// QueueReferenceShirt.cs
// Renders UMA's three example MALE "shirt" wardrobe recipes (MaleShirt1/2/3) on a UMA HumanMale, using the same
// renderer as the fitted garment so they can be compared directly.
//
// WHY THE RECIPES AND NOT SLOTS. MaleShirt01 is not a garment mesh: its overlay is painted onto the body's MaleTorso
// slot, so there is no shirt slot to instantiate. MaleShirt1's recipeString is largely empty slot entries, while
// MaleShirt2 and MaleShirt3 both reference MaleTorso + the MaleShirt01 overlay - which is exactly the difference these
// renders are meant to show.
using Zombera.Editor;

public static class QueueReferenceShirt
{
    private const string Folder = "Assets/UMA/Content/Example/HumanMale/Recipes/WardrobeRecipes/";

    public static string Run() => UmaWornPreviewJob.Queue(Folder + "MaleShirt3.asset", "HumanMale");

    public static string Run1() => UmaWornPreviewJob.Queue(Folder + "MaleShirt1.asset", "HumanMale");

    public static string Run2() => UmaWornPreviewJob.Queue(Folder + "MaleShirt2.asset", "HumanMale");

    public static string Run3() => UmaWornPreviewJob.Queue(Folder + "MaleShirt3.asset", "HumanMale");
}
