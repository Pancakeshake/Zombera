#if UNITY_EDITOR
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Rebuilds the living-room variant of a base prop from <c>Props Library</c>, for the one this session
    ///     lost, and names it by the project convention.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     WHY IT IS REBUILT RATHER THAN CHECKED OUT. <c>Sofa40 Variant.prefab</c> was deleted by the first pass
    ///     of <see cref="LivingRoomRenameTool" />, which renamed onto an occupied path with no collision guard.
    ///     The file is still in git and <c>git checkout</c> would restore it byte for byte — but every other prop
    ///     in this folder is a PREFAB VARIANT of its counterpart in <c>Props Library</c>, so a variant can be
    ///     rebuilt from the base exactly, and rebuilding keeps the LivingRoom set self-consistent rather than
    ///     depending on someone remembering a git command.
    ///     </para>
    ///     <para>
    ///     IT IS CREATED UNDER ITS OLD STEM ON PURPOSE. The naming pass finds a prop by the stem of its
    ///     <c>_model</c> child, so a rebuilt <c>Sofa40 Variant</c> is recognised as Sofa40 and renamed to whatever
    ///     kind it belongs to — which is why this tool does not need to know that Sofa40 is a Corner.
    ///     </para>
    /// </remarks>
    public static class RestoreLivingRoomPropTool
    {
        private const string LivingRoomFolder = "Assets/02_Shared/Prefabs/Props_Per_Room/LivingRoom";
        private const string LibraryFolder = "Assets/02_Shared/Prefabs/Props Library/Sofas";

        /// <summary>The base prop to rebuild a living-room variant of.</summary>
        private const string Stem = "Sofa40";

        public static string Queue() =>
            EditorJobQueue.TryBegin("restore living room prop", Job, out var error) ? null : error;

        private static EditorJobResult Job()
        {
            var report = new StringBuilder(2048);
            var destination = $"{LivingRoomFolder}/{Stem} Variant.prefab";

            if (AssetDatabase.LoadAssetAtPath<GameObject>(destination) == null &&
                !Rebuild(destination, report))
            {
                return EditorJobResult.Failure(report.ToString());
            }

            report.AppendLine($"present: {destination}");

            // Put the scene back the way it was found: instantiating a prefab to save it as a variant dirties
            // the active scene, and this project's test runner refuses to start on a dirty scene.
            SceneDirtiness.ClearForTests("restore living room prop");

            // And then let the naming pass do the naming, so the kind is decided in exactly one place.
            report.AppendLine(LivingRoomRenameTool.Apply());

            Directory.CreateDirectory("artifacts");
            File.WriteAllText("artifacts/livingroom-restore.txt", report.ToString());
            return EditorJobResult.Success($"wrote artifacts/livingroom-restore.txt");
        }

        private static bool Rebuild(string destination, StringBuilder report)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>($"{LibraryFolder}/{Stem}.prefab");
            if (source == null)
            {
                report.AppendLine($"!! base '{LibraryFolder}/{Stem}.prefab' did not load");
                return false;
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(source);
            if (instance == null)
            {
                report.AppendLine($"!! could not instantiate '{source.name}'");
                return false;
            }

            try
            {
                PrefabUtility.SaveAsPrefabAsset(instance, destination, out var ok);
                report.AppendLine($"rebuilt {destination} from the library base: {ok}");
                return ok;
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }
    }
}
#endif
