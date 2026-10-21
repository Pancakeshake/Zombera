// QueueTshirtPreview.cs
// Renders the T-Shirt - the export that WORKS - and Shirt_White side by side in ONE frame.
//
// WHY THIS IS THE RIGHT COMPARISON. Everything measured so far has only told us that Shirt_White is internally
// consistent: its bind poses match the race, its weight indices resolve correctly, its authored weights are sane
// in Blender. A garment can pass every one of those checks and still be unusable, so a control that fails in
// isolation proves nothing about what is different.
//
// T-Shirt is a previous export that renders correctly on the same body through the same pipeline. Putting the two
// in ONE frame removes the confounds that have made every earlier comparison ambiguous - separate renders are
// separate poses, and separate UMA builds are separate skeletons. Here both are built by the same code, on the
// same race, at the same moment, and drawn by one camera.
//
// It uses UmaWornPreviewJob with Shirt_White passed as the "stock" control slot, so its existing three-up render
// (bare / subject / control) becomes exactly the image this needs, with no new render code.
using Zombera.Editor;

public static class QueueTshirtPreview
{
    private const string SubjectRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/T-Shirt/UMA_T-shirt/T-shirt_Recipe.asset";

    private const string ControlRecipe =
        "Assets/01_Game/03_Characters/Clothing/Chest/Shirt_White/UMA_Shirt_White/Shirt_White_Recipe.asset";

    public static string Run() => UmaWornPreviewJob.Queue(SubjectRecipe, "HumanMale", ControlRecipe);
}
