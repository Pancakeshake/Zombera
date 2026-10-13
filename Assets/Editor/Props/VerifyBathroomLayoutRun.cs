#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Data;
using Zombera.World.City;

namespace Zombera.Editor
{
    /// <summary>
    ///     End-to-end check of room-layout placement: generates ONE residential building with a fixed seed,
    ///     then audits that building's bathroom with <see cref="VerifyBathroomLayouts"/> and reports.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY A GENERATION IS REQUIRED. Layout placement only runs inside a generation, and the output
    ///     prefab is named uniquely by <c>ResolveUniqueTemplateFileName</c>, so this cannot be judged by
    ///     inspecting the layouts in isolation — the wiring, the room-volume lookup, the door-wall
    ///     resolution and the stamp all have to agree at once.
    ///     </para>
    ///     <para>
    ///     SAFE TO REPEAT. It never overwrites an existing prefab: the generator resolves a unique file
    ///     name, so each run adds one building. Delete the generated prefab afterwards if it is not wanted.
    ///     </para>
    ///     <para>
    ///     Runs as an <see cref="EditorJobQueue"/> job: a generation plus a prefab save exceeds the
    ///     Pipeline's 30 s main-thread limit.
    ///     </para>
    /// </remarks>
    public static class VerifyBathroomLayoutRun
    {
        private const string RoomSettingsPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Rooms/RoomSettings.asset";

        private const string ArchetypeLibraryPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Building_Types/BuildingArchetypeLibrary.asset";

        private const string SkinTablePath =
            "Assets/02_Shared/ScriptableObjects/Buildings/Skins/BuildingSkinTable.asset";

        private const string KitConfigPath =
            "Assets/02_Shared/ScriptableObjects/Buildings/BuildingKitConfig.asset";

        private const string ReportPath = "artifacts/bathroom-layout-verify.txt";

        /// <summary>Menu entry for a human.</summary>
        [MenuItem("Tools/Build/Mod Kits/Prop Tables/Verify Bathroom Layouts (generate one)", priority = -495)]
        private static void VerifyFromMenu()
        {
            if (EditorJobQueue.TryBeginImmediate("verify bathroom layouts", Run, out var error))
                return;

            EditorUtility.DisplayDialog("Verify Bathroom Layouts", "Refused: " + error, "OK");
        }

        /// <summary>Queues the verification. Returns the queueing error, or null when accepted.</summary>
        public static string Queue()
        {
            return EditorJobQueue.TryBegin("verify bathroom layouts", Run, out var error) ? null : error;
        }

        /// <summary>The job body.</summary>
        public static EditorJobResult Run()
        {
            var report = new StringBuilder();

            var settings = BuildSettings(out var setupError);
            if (settings == null)
                return EditorJobResult.Failure(setupError);

            report.AppendLine("Generated with seed " + settings.RandomSeed +
                              ", footprint " + settings.FixedWidthCells + "x" + settings.FixedDepthCells +
                              " cells, forced 'Bathroom' room type present.");

            var assetPath = ModularSingleLevelHouseGeneratorTool.Generate(settings);
            if (string.IsNullOrEmpty(assetPath))
            {
                WriteReport(report);
                return EditorJobResult.Failure(
                    "Generation returned no asset path — see the console for the generator's own error.");
            }

            report.AppendLine("Generated: " + assetPath);
            report.AppendLine();

            AssetDatabase.SaveAssets();

            var result = new VerifyBathroomLayouts.LayoutAuditResult();
            var problems = new StringBuilder();
            VerifyBathroomLayouts.AuditPrefabPath(assetPath, result, report, problems);

            report.Insert(0, result.SummaryLine() + "\n\n");
            WriteReport(report);

            if (result.BathroomsAudited == 0)
                return EditorJobResult.Failure(
                    "The generated building has no Bathroom room-volume, so nothing was verified. " +
                    "Increase the room count or lower the footprint. Report: " + ReportPath);

            if (result.BathroomsWithLayout == 0)
                return EditorJobResult.Failure(
                    "The bathroom received NO layout stamp. Check RoomSettings.LayoutSets is wired. " +
                    "Report: " + ReportPath, report.ToString());

            if (problems.Length > 0)
                return EditorJobResult.Failure("Layout geometry problems:\n" + problems, report.ToString());

            return EditorJobResult.Success(
                $"Verified: the bathroom in {System.IO.Path.GetFileNameWithoutExtension(assetPath)} " +
                $"received a layout and all its geometry is inside the room. Report: {ReportPath}");
        }

        /// <summary>
        ///     Builds generator settings from the project's shipped assets, with a small fixed footprint so
        ///     generation is quick and the room mix is likely to include a bathroom.
        /// </summary>
        private static GeneratorSettings BuildSettings(out string error)
        {
            error = null;

            var roomSettings = AssetDatabase.LoadAssetAtPath<RoomSettings>(RoomSettingsPath);
            var library = AssetDatabase.LoadAssetAtPath<BuildingArchetypeLibrary>(ArchetypeLibraryPath);
            var skins = AssetDatabase.LoadAssetAtPath<BuildingSkinTable>(SkinTablePath);
            var kit = AssetDatabase.LoadAssetAtPath<BuildingKitConfig>(KitConfigPath);

            if (roomSettings == null) { error = "Missing " + RoomSettingsPath; return null; }
            if (library == null) { error = "Missing " + ArchetypeLibraryPath; return null; }
            if (kit == null) { error = "Missing " + KitConfigPath; return null; }

            if (roomSettings.LayoutSets == null || roomSettings.LayoutSets.Length == 0)
            {
                error = "RoomSettings.LayoutSets is EMPTY — run 'Wire Room Layouts Into RoomSettings' first.";
                return null;
            }

            var templates = library.GetTemplatesForLotType(CityDistrictType.Residential);
            if (templates == null || templates.Length == 0)
            {
                error = "No Residential templates in " + ArchetypeLibraryPath;
                return null;
            }

            return new GeneratorSettings
            {
                KitConfig = kit,
                RoomSettings = roomSettings,
                ArchetypeLibrary = library,
                SkinTable = skins,
                BuildingCategoryOverride = CityDistrictType.Residential,
                SelectedTemplateIndex = 0,
                UseManualGeneration = true,
                FloorCount = 1,
                GroundDoorCount = 1,
                MinRoomsPerFloor = 3,
                MaxRoomsPerFloor = 3,
                FixedWidthCells = 4,
                FixedDepthCells = 4,
                UseFixedRandomSeed = true,
                RandomSeed = 20261012,
                // FALSE means the roof assembly, parapet and ceilings ARE generated. Set true, nothing
                // above the top floor's walls is built at all — which is fine for reading a floor plan but
                // is not the shape a modular building ships in, so a layout judged against it is judged
                // against the wrong building.
                SkipRoofAndCeiling = false,
                // The generator still SWITCHES OFF the Ceilings and Roof groups in the saved prefab for
                // authoring convenience; that is a visibility flag, not a generation flag. The preview
                // re-enables them so the room is seen lit as a player would find it.
                CreateRoomFloorVisuals = false,
            };
        }

        private static void WriteReport(StringBuilder report)
        {
            var root = System.IO.Directory.GetParent(Application.dataPath);
            if (root == null)
                return;

            var path = System.IO.Path.Combine(root.FullName, ReportPath);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            System.IO.File.WriteAllText(path, report.ToString());
        }
    }
}
#endif
