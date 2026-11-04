using System;
using UnityEngine;
using Zombera.Data;

namespace Zombera.Editor
{
    /// <summary>
    /// Off-plan members the compiler needs because the real partials are linked. Every method that
    /// could touch Unity throws, so an offline run can never silently follow an editor path.
    /// </summary>
    public static partial class ModularSingleLevelHouseGeneratorTool
    {
        private static void BeginGenerationTimings() => throw Stub(nameof(BeginGenerationTimings));
        private static void EndGenerationTimings(string assetPath) => throw Stub(nameof(EndGenerationTimings));

        private static IDisposable Step(string label) => throw Stub(nameof(Step));

        private static bool TryResolvePrefabDependencies(GenerationContext context, out string errorMessage) =>
            throw Stub(nameof(TryResolvePrefabDependencies));

        private static string BuildHierarchyAndSavePrefab(GenerationContext context) =>
            throw Stub(nameof(BuildHierarchyAndSavePrefab));

        private static bool TryApplyOverwritePath(GenerationContext context, string categoryOutputFolder,
            out string errorMessage) => throw Stub(nameof(TryApplyOverwritePath));

        private static int ApplyRoomFloorMaterials(GameObject root, GenerationContext context,
            RoomFloorSkinConfig config) => throw Stub(nameof(ApplyRoomFloorMaterials));

        private static bool ApplyRoomInteriorWallMaterials(GameObject root, GenerationContext context,
            RoomFloorSkinConfig config) => throw Stub(nameof(ApplyRoomInteriorWallMaterials));

        private static bool ApplyRoomCeilingMaterials(GameObject root, GenerationContext context,
            RoomFloorSkinConfig config) => throw Stub(nameof(ApplyRoomCeilingMaterials));

        private static void RunPostGenerateFreshness(GeneratorSettings settings) =>
            throw Stub(nameof(RunPostGenerateFreshness));

        /// <summary>Folder creation is harmless in the lab and is reached before planning.</summary>
        private static void EnsureFolderExists(string folder)
        {
        }

        /// <summary>
        /// The lab never writes a prefab, but the planner still resolves a legacy name. This runs after
        /// every planning decision, so returning 1 cannot affect the plan.
        /// </summary>
        private static int NextRandomBuildingNumber(string outputFolder, string category, string footprint,
            GenerationRandom random) => 1;

        private static NotSupportedException Stub(string member) =>
            new("Offline lab stub reached: " + member);
    }
}
