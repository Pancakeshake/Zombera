// QueueFittedTest.cs
// Drives the fitted-garment pipeline on a real textured Meshy T-shirt export.
//
// Stages: EnsureFolderLayout -> PrepMeshSource -> DecimateMesh -> FitToBody -> TransferWeights -> BuildFittedSlot
//         -> BuildOverlay -> BuildRecipe -> BuildItem -> IconCapture -> Register -> Verify
//
// Earlier subjects were correctly REFUSED for having no UV0 (Meshy_AI_Futuristic_Platform: 224 verts,
// NPC_LOD0_3790: 3993 verts), so this textured garment is the first that reaches the decimator at all.
using Zombera.Editor;

public static class QueueFittedTest
{
    private const string Mesh =
        "Assets/00_Inbox/Meshy/Meshy_AI_White_T_Shirt_1017133504_texture 1.fbx";

    public static string Run() => UmaContentPipelineRunner.QueueFittedGarment(
        Mesh, "Chest", "Meshy_Test_TShirt", "HumanMale", 6000, "Verify");
}






















